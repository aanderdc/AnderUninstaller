using System.Globalization;
using System.Text.Json;
using AnderUninstaller.Core.Abstractions;
using AnderUninstaller.Core.Models;
using AnderUninstaller.Core.Security;

namespace AnderUninstaller.Core.Services;

public sealed class BackupManager
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly IFileSystemProvider _fileSystem;
    private readonly IRegistryProvider _registry;
    private readonly IEnvironmentProvider _environment;
    private readonly ISafetyWhitelistGuard _whitelist;
    private readonly IAppLogger _logger;

    public BackupManager(
        IFileSystemProvider fileSystem,
        IRegistryProvider registry,
        IEnvironmentProvider environment,
        ISafetyWhitelistGuard whitelist,
        IAppLogger logger)
    {
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _environment = environment ?? throw new ArgumentNullException(nameof(environment));
        _whitelist = whitelist ?? throw new ArgumentNullException(nameof(whitelist));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public Task<BackupManifest> CreateBackupAsync(
        string title,
        BackupOperationType operationType,
        IEnumerable<(RegistryHiveType Hive, RegistryViewType View, string SubKeyPath)>? registryKeys = null,
        IEnumerable<string>? fileOrDirectoryPaths = null,
        bool dryRun = false,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var now = _environment.UtcNow;
        var safeSlug = SanitizeSlug(title);
        var backupId = $"{now:yyyyMMdd_HHmmss}_{safeSlug}_{Guid.NewGuid().ToString("N")[..6]}";
        var backupDir = CombineWindowsPath(_environment.BackupRootDirectory, backupId);

        var backedUpFiles = new List<BackedUpFileEntry>();
        var snapshots = new List<RegistryKeySnapshot>();
        var backedUpRegPaths = new List<string>();

        if (registryKeys is not null)
        {
            foreach (var (hive, view, subKeyPath) in registryKeys)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var snap = _registry.CaptureKeyTree(hive, view, subKeyPath);
                if (snap is not null)
                {
                    snapshots.Add(snap);
                    backedUpRegPaths.Add(snap.FullPath);
                }
            }
        }

        if (!dryRun)
        {
            _fileSystem.CreateDirectory(backupDir);
        }

        string? regFileName = null;
        if (snapshots.Count > 0)
        {
            regFileName = "registry.reg";
            if (!dryRun)
            {
                var regContent = RegFileSerializer.Serialize(snapshots);
                _fileSystem.WriteAllText(CombineWindowsPath(backupDir, regFileName), regContent);
            }
        }

        if (fileOrDirectoryPaths is not null)
        {
            var index = 0;
            foreach (var targetPath in fileOrDirectoryPaths.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_fileSystem.FileExists(targetPath))
                {
                    var fileName = ExtractName(targetPath);
                    var relPath = $"files\\{index:D4}_{fileName}";
                    var size = _fileSystem.GetFileSize(targetPath);
                    if (!dryRun)
                    {
                        var destPath = CombineWindowsPath(backupDir, relPath);
                        EnsureParentDirectory(destPath);
                        _fileSystem.CopyFile(targetPath, destPath, overwrite: true);
                    }

                    backedUpFiles.Add(new BackedUpFileEntry(targetPath, relPath, IsDirectory: false, size));
                    index++;
                }
                else if (_fileSystem.DirectoryExists(targetPath))
                {
                    var dirName = ExtractName(targetPath);
                    var relDir = $"files\\{index:D4}_{dirName}";
                    var size = _fileSystem.GetDirectorySize(targetPath, cancellationToken);
                    if (!dryRun)
                    {
                        CopyDirectoryRecursive(targetPath, CombineWindowsPath(backupDir, relDir), cancellationToken);
                    }

                    backedUpFiles.Add(new BackedUpFileEntry(targetPath, relDir, IsDirectory: true, size));
                    index++;
                }
            }
        }

        var manifest = new BackupManifest
        {
            BackupId = backupId,
            Title = title,
            OperationType = operationType,
            CreatedUtc = now,
            RegistryBackupFile = regFileName,
            Files = backedUpFiles,
            RegistryKeysBackedUp = backedUpRegPaths,
            IsDryRunSnapshot = dryRun
        };

        if (!dryRun)
        {
            var json = JsonSerializer.Serialize(manifest, JsonOptions);
            _fileSystem.WriteAllText(CombineWindowsPath(backupDir, "manifest.json"), json);
            _logger.LogInfo($"Created backup '{backupId}' with {backedUpFiles.Count} file entries and {backedUpRegPaths.Count} registry trees.");
        }

        return Task.FromResult(manifest);
    }

    public IReadOnlyList<BackupManifest> ListBackups()
    {
        if (!_fileSystem.DirectoryExists(_environment.BackupRootDirectory))
        {
            return [];
        }

        var manifests = new List<BackupManifest>();
        foreach (var dir in _fileSystem.EnumerateDirectories(_environment.BackupRootDirectory))
        {
            var manifestPath = CombineWindowsPath(dir, "manifest.json");
            if (!_fileSystem.FileExists(manifestPath))
            {
                continue;
            }

            try
            {
                var json = _fileSystem.ReadAllText(manifestPath);
                var manifest = JsonSerializer.Deserialize<BackupManifest>(json, JsonOptions);
                if (manifest is not null)
                {
                    manifests.Add(manifest);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning($"Failed to parse backup manifest '{manifestPath}': {ex.Message}");
            }
        }

        return manifests.OrderByDescending(m => m.CreatedUtc).ToList();
    }

    public string? GetRegistryBackupContent(string backupId)
    {
        var regPath = CombineWindowsPath(CombineWindowsPath(_environment.BackupRootDirectory, backupId), "registry.reg");
        return _fileSystem.FileExists(regPath) ? _fileSystem.ReadAllText(regPath) : null;
    }

    public Task<RestoreResult> RestoreBackupAsync(
        string backupId,
        bool dryRun = false,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var backupDir = CombineWindowsPath(_environment.BackupRootDirectory, backupId);
        var manifestPath = CombineWindowsPath(backupDir, "manifest.json");
        var warnings = new List<string>();
        var errors = new List<string>();

        if (!_fileSystem.FileExists(manifestPath))
        {
            errors.Add($"Backup manifest not found for '{backupId}'.");
            return Task.FromResult(new RestoreResult(false, 0, 0, warnings, errors));
        }

        var manifest = JsonSerializer.Deserialize<BackupManifest>(_fileSystem.ReadAllText(manifestPath), JsonOptions);
        if (manifest is null)
        {
            errors.Add($"Backup manifest '{backupId}' is corrupted.");
            return Task.FromResult(new RestoreResult(false, 0, 0, warnings, errors));
        }

        var filesRestored = 0;
        var regKeysRestored = 0;

        // Restore registry keys from .reg file
        if (!string.IsNullOrEmpty(manifest.RegistryBackupFile))
        {
            var regPath = CombineWindowsPath(backupDir, manifest.RegistryBackupFile);
            if (_fileSystem.FileExists(regPath))
            {
                var snapshots = RegFileSerializer.Parse(_fileSystem.ReadAllText(regPath));
                foreach (var snap in snapshots)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var check = _whitelist.ValidateRegistryKey(snap.Hive, snap.SubKeyPath, isValueDeletion: true);
                    if (!check.IsAllowed)
                    {
                        warnings.Add($"Skipped protected registry key during restore: {snap.FullPath}");
                        continue;
                    }

                    if (!dryRun)
                    {
                        _registry.CreateKey(snap.Hive, snap.View, snap.SubKeyPath);
                        foreach (var val in snap.Values)
                        {
                            _registry.SetValue(snap.Hive, snap.View, snap.SubKeyPath, val);
                        }
                    }

                    regKeysRestored++;
                }
            }
        }

        // Restore backed-up files and directories
        foreach (var fileEntry in manifest.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var check = _whitelist.ValidateFileSystemPath(fileEntry.OriginalPath, allowWindowsMaintenanceSubpaths: true);
            if (!check.IsAllowed)
            {
                warnings.Add($"Skipped protected file path during restore: {fileEntry.OriginalPath}");
                continue;
            }

            var sourcePath = CombineWindowsPath(backupDir, fileEntry.BackupRelativePath);
            if (fileEntry.IsDirectory)
            {
                if (_fileSystem.DirectoryExists(sourcePath))
                {
                    if (!dryRun)
                    {
                        CopyDirectoryRecursive(sourcePath, fileEntry.OriginalPath, cancellationToken);
                    }

                    filesRestored++;
                }
                else
                {
                    warnings.Add($"Backup directory missing: {sourcePath}");
                }
            }
            else if (_fileSystem.FileExists(sourcePath))
            {
                if (!dryRun)
                {
                    EnsureParentDirectory(fileEntry.OriginalPath);
                    _fileSystem.CopyFile(sourcePath, fileEntry.OriginalPath, overwrite: true);
                }

                filesRestored++;
            }
            else
            {
                warnings.Add($"Backup file missing: {sourcePath}");
            }
        }

        _logger.LogInfo($"Restore of backup '{backupId}' completed (dryRun={dryRun}): {filesRestored} file entries, {regKeysRestored} registry keys.");
        return Task.FromResult(new RestoreResult(errors.Count == 0, filesRestored, regKeysRestored, warnings, errors));
    }

    private void CopyDirectoryRecursive(string sourceDir, string destDir, CancellationToken cancellationToken)
    {
        _fileSystem.CreateDirectory(destDir);
        foreach (var file in _fileSystem.EnumerateFiles(sourceDir))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var name = ExtractName(file);
            _fileSystem.CopyFile(file, CombineWindowsPath(destDir, name), overwrite: true);
        }

        foreach (var subDir in _fileSystem.EnumerateDirectories(sourceDir))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var name = ExtractName(subDir);
            CopyDirectoryRecursive(subDir, CombineWindowsPath(destDir, name), cancellationToken);
        }
    }

    private void EnsureParentDirectory(string fullPath)
    {
        var idx = fullPath.LastIndexOf('\\');
        if (idx > 0)
        {
            _fileSystem.CreateDirectory(fullPath[..idx]);
        }
    }

    private static string CombineWindowsPath(string left, string right) =>
        $"{left.TrimEnd('\\')}\\{right.TrimStart('\\')}";

    private static string ExtractName(string path)
    {
        var trimmed = path.TrimEnd('\\');
        var idx = trimmed.LastIndexOf('\\');
        return idx >= 0 ? trimmed[(idx + 1)..] : trimmed;
    }

    private static string SanitizeSlug(string input)
    {
        var chars = input
            .Where(c => char.IsLetterOrDigit(c) || c is '-' or '_')
            .Take(24)
            .ToArray();
        return chars.Length > 0 ? new string(chars) : "snapshot";
    }
}
