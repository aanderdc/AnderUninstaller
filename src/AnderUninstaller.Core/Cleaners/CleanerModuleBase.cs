using AnderUninstaller.Core.Abstractions;
using AnderUninstaller.Core.Models;
using AnderUninstaller.Core.Security;
using AnderUninstaller.Core.Services;

namespace AnderUninstaller.Core.Cleaners;

/// <summary>
/// Shared safe execution engine for all cleaner modules: enforces explicit confirmation,
/// safety whitelist validation, backup before deletion, dry-run mode, progress, and cancellation.
/// </summary>
public abstract class CleanerModuleBase : ICleanerModule
{
    protected CleanerModuleBase(
        IFileSystemProvider fileSystem,
        IRegistryProvider registry,
        IEnvironmentProvider environment,
        BackupManager backupManager,
        ISafetyWhitelistGuard whitelist,
        IAppLogger logger)
    {
        FileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        Registry = registry ?? throw new ArgumentNullException(nameof(registry));
        Environment = environment ?? throw new ArgumentNullException(nameof(environment));
        BackupManager = backupManager ?? throw new ArgumentNullException(nameof(backupManager));
        Whitelist = whitelist ?? throw new ArgumentNullException(nameof(whitelist));
        Logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    protected IFileSystemProvider FileSystem { get; }
    protected IRegistryProvider Registry { get; }
    protected IEnvironmentProvider Environment { get; }
    protected BackupManager BackupManager { get; }
    protected ISafetyWhitelistGuard Whitelist { get; }
    protected IAppLogger Logger { get; }

    public abstract CleanerToolKind ToolKind { get; }
    public virtual bool RequiresExplicitConfirmation => false;
    protected virtual bool AllowWindowsMaintenanceSubpaths => false;

    public abstract Task<CleanerScanResult> ScanAsync(
        IProgress<OperationProgress>? progress = null,
        CancellationToken cancellationToken = default);

    public virtual async Task<CleanerExecutionResult> CleanAsync(
        IReadOnlyList<CleanerItem> selectedItems,
        bool dryRun = false,
        bool userConfirmed = false,
        IProgress<OperationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(selectedItems);

        var targets = selectedItems.Where(i => i.IsSelected).ToList();
        var planned = new List<string>();
        var warnings = new List<string>();
        var errors = new List<string>();

        if (!dryRun && (RequiresExplicitConfirmation || targets.Any(t => t.RequiresExplicitConfirmation)) && !userConfirmed)
        {
            errors.Add($"Explicit user confirmation is required before running {ToolKind}.");
            return new CleanerExecutionResult(ToolKind, 0, targets.Count, 1, 0, null, false, planned, warnings, errors);
        }

        if (targets.Count == 0)
        {
            return new CleanerExecutionResult(ToolKind, 0, 0, 0, 0, null, dryRun, planned, warnings, errors);
        }

        // Create backup of all targeted registry keys and files before cleanup
        var regKeys = targets
            .Where(t => t.IsRegistryEntry && t.RegistryHive is not null)
            .Select(t => (t.RegistryHive!.Value, t.RegistryView ?? RegistryViewType.Registry64, t.TargetPath))
            .Distinct()
            .ToList();

        var filePaths = targets
            .Where(t => !t.IsRegistryEntry && !t.TargetPath.Equals("SPECIAL:RECYCLE_BIN", StringComparison.Ordinal))
            .Select(t => t.TargetPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var backup = await BackupManager.CreateBackupAsync(
            $"Cleaner_{ToolKind}",
            BackupOperationType.CleanerOperation,
            registryKeys: regKeys,
            fileOrDirectoryPaths: filePaths,
            dryRun: dryRun,
            cancellationToken: cancellationToken);

        var processed = 0;
        var skipped = 0;
        var failed = 0;
        long bytesReclaimed = 0;

        for (var i = 0; i < targets.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var item = targets[i];
            progress?.Report(new OperationProgress(
                ToolKind.ToString(),
                $"Cleaning {item.DisplayName}...",
                100.0 * (i + 1) / targets.Count));

            if (item.TargetPath.Equals("SPECIAL:RECYCLE_BIN", StringComparison.Ordinal))
            {
                if (dryRun)
                {
                    planned.Add("[DRY-RUN] Would empty Windows Recycle Bin");
                }
                else
                {
                    FileSystem.EmptyRecycleBin();
                    planned.Add("Emptied Windows Recycle Bin");
                }

                processed++;
                bytesReclaimed += item.SizeBytes;
                continue;
            }

            if (item.IsRegistryEntry)
            {
                var regCheck = item.RegistryHive is not null
                    ? Whitelist.ValidateRegistryKey(
                        item.RegistryHive.Value,
                        item.TargetPath,
                        isValueDeletion: !string.IsNullOrEmpty(item.RegistryValueName))
                    : SafetyCheckResult.Blocked("Missing registry hive.");

                if (!regCheck.IsAllowed)
                {
                    skipped++;
                    warnings.Add($"Blocked by whitelist: {item.TargetPath} ({regCheck.Reason})");
                    continue;
                }

                if (dryRun)
                {
                    planned.Add($"[DRY-RUN] Would clean registry entry: {item.TargetPath}");
                    processed++;
                    continue;
                }

                try
                {
                    var view = item.RegistryView ?? RegistryViewType.Registry64;
                    if (!string.IsNullOrEmpty(item.RegistryValueName))
                    {
                        Registry.DeleteValue(item.RegistryHive!.Value, view, item.TargetPath, item.RegistryValueName);
                    }
                    else
                    {
                        Registry.DeleteKeyTree(item.RegistryHive!.Value, view, item.TargetPath);
                    }

                    planned.Add($"Cleaned registry entry: {item.TargetPath}");
                    processed++;
                }
                catch (Exception ex)
                {
                    failed++;
                    errors.Add($"Failed cleaning '{item.TargetPath}': {ex.Message}");
                    Logger.LogError($"Cleaner {ToolKind} failed on registry '{item.TargetPath}'", ex);
                }

                continue;
            }

            var pathCheck = Whitelist.ValidateFileSystemPath(item.TargetPath, AllowWindowsMaintenanceSubpaths);
            if (!pathCheck.IsAllowed)
            {
                skipped++;
                warnings.Add($"Blocked by whitelist: {item.TargetPath} ({pathCheck.Reason})");
                continue;
            }

            if (dryRun)
            {
                planned.Add($"[DRY-RUN] Would delete {item.TargetPath} ({item.SizeBytes} B)");
                processed++;
                bytesReclaimed += item.SizeBytes;
                continue;
            }

            try
            {
                if (item.IsDirectory && FileSystem.DirectoryExists(item.TargetPath))
                {
                    FileSystem.DeleteDirectory(item.TargetPath, recursive: true);
                }
                else if (FileSystem.FileExists(item.TargetPath))
                {
                    FileSystem.DeleteFile(item.TargetPath);
                }

                planned.Add($"Deleted {item.TargetPath}");
                processed++;
                bytesReclaimed += item.SizeBytes;
            }
            catch (Exception ex)
            {
                failed++;
                errors.Add($"Failed deleting '{item.TargetPath}': {ex.Message}");
                Logger.LogError($"Cleaner {ToolKind} failed on path '{item.TargetPath}'", ex);
            }
        }

        return new CleanerExecutionResult(
            ToolKind,
            processed,
            skipped,
            failed,
            bytesReclaimed,
            backup.BackupId,
            dryRun,
            planned,
            warnings,
            errors);
    }

    protected void CollectFilesFromDirectory(
        string directory,
        string category,
        string searchPattern,
        bool recursive,
        List<CleanerItem> targetList,
        CancellationToken cancellationToken,
        bool requiresExplicitConfirmation = false)
    {
        if (!FileSystem.DirectoryExists(directory))
        {
            return;
        }

        foreach (var file in FileSystem.EnumerateFiles(directory, searchPattern, recursive))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Whitelist.ValidateFileSystemPath(file, AllowWindowsMaintenanceSubpaths).IsAllowed)
            {
                continue;
            }

            var size = FileSystem.GetFileSize(file);
            targetList.Add(new CleanerItem
            {
                Id = $"{ToolKind}:{file}",
                Tool = ToolKind,
                Category = category,
                DisplayName = file[(file.LastIndexOf('\\') + 1)..],
                TargetPath = file,
                IsDirectory = false,
                SizeBytes = size,
                RequiresExplicitConfirmation = requiresExplicitConfirmation,
                IsSelected = !requiresExplicitConfirmation
            });
        }
    }

    protected static string Combine(string left, string right) =>
        $"{left.TrimEnd('\\')}\\{right.TrimStart('\\')}";
}
