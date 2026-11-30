using System.Security.Cryptography;
using AnderUninstaller.Core.Abstractions;
using AnderUninstaller.Core.Models;
using AnderUninstaller.Core.Security;

namespace AnderUninstaller.Core.Services;

/// <summary>
/// Permanently shreds files and folders using 1, 3, or 7 overwrite passes
/// (zeros, ones, and cryptographically strong random bytes) with whitelist protection and dry-run support.
/// </summary>
public sealed class SecureFileShredder
{
    private const int BufferSize = 64 * 1024;

    private readonly IFileSystemProvider _fileSystem;
    private readonly ISafetyWhitelistGuard _whitelist;
    private readonly IAppLogger _logger;

    public SecureFileShredder(
        IFileSystemProvider fileSystem,
        ISafetyWhitelistGuard whitelist,
        IAppLogger logger)
    {
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _whitelist = whitelist ?? throw new ArgumentNullException(nameof(whitelist));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public Task<CleanerExecutionResult> ShredAsync(
        IReadOnlyList<string> targetPaths,
        SecureDeletePasses passes,
        bool dryRun = false,
        bool userConfirmed = false,
        IProgress<OperationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(targetPaths);

        var planned = new List<string>();
        var warnings = new List<string>();
        var errors = new List<string>();

        if (!dryRun && !userConfirmed)
        {
            errors.Add("Explicit user confirmation is required for irrecoverable file shredding.");
            return Task.FromResult(new CleanerExecutionResult(
                CleanerToolKind.SecureFileShredder,
                0,
                targetPaths.Count,
                1,
                0,
                null,
                false,
                planned,
                warnings,
                errors));
        }

        var expandedFiles = new List<string>();
        var directoriesToRemove = new List<string>();
        var skipped = 0;

        foreach (var rawPath in targetPaths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var check = _whitelist.ValidateFileSystemPath(rawPath);
            if (!check.IsAllowed)
            {
                skipped++;
                warnings.Add($"Blocked by whitelist: {rawPath} ({check.Reason})");
                continue;
            }

            if (_fileSystem.FileExists(rawPath))
            {
                expandedFiles.Add(rawPath);
            }
            else if (_fileSystem.DirectoryExists(rawPath))
            {
                foreach (var nestedFile in _fileSystem.EnumerateFiles(rawPath, "*", recursive: true))
                {
                    var nestedCheck = _whitelist.ValidateFileSystemPath(nestedFile);
                    if (nestedCheck.IsAllowed)
                    {
                        expandedFiles.Add(nestedFile);
                    }
                    else
                    {
                        skipped++;
                        warnings.Add($"Blocked nested file: {nestedFile} ({nestedCheck.Reason})");
                    }
                }

                directoriesToRemove.Add(rawPath);
            }
            else
            {
                warnings.Add($"Target not found: {rawPath}");
            }
        }

        var processed = 0;
        var failed = 0;
        long bytesReclaimed = 0;

        for (var i = 0; i < expandedFiles.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var filePath = expandedFiles[i];
            var size = _fileSystem.GetFileSize(filePath);
            progress?.Report(new OperationProgress(
                "Shred",
                $"Shredding ({(int)passes}-pass): {filePath}",
                expandedFiles.Count > 0 ? (100.0 * (i + 1) / expandedFiles.Count) : 100));

            if (dryRun)
            {
                planned.Add($"[DRY-RUN] Would shred ({(int)passes} passes, {size} B): {filePath}");
                processed++;
                bytesReclaimed += size;
                continue;
            }

            try
            {
                OverwriteAndDeleteFile(filePath, size, passes, cancellationToken);
                planned.Add($"Shredded ({(int)passes} passes): {filePath}");
                processed++;
                bytesReclaimed += size;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                failed++;
                errors.Add($"Failed to shred '{filePath}': {ex.Message}");
                _logger.LogError($"Failed to shred '{filePath}'", ex);
            }
        }

        foreach (var dir in directoriesToRemove)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (dryRun)
            {
                planned.Add($"[DRY-RUN] Would remove shredded directory: {dir}");
            }
            else if (_fileSystem.DirectoryExists(dir))
            {
                try
                {
                    _fileSystem.DeleteDirectory(dir, recursive: true);
                }
                catch (Exception ex)
                {
                    warnings.Add($"Could not remove empty directory '{dir}': {ex.Message}");
                }
            }
        }

        return Task.FromResult(new CleanerExecutionResult(
            CleanerToolKind.SecureFileShredder,
            processed,
            skipped,
            failed,
            bytesReclaimed,
            null,
            dryRun,
            planned,
            warnings,
            errors));
    }

    private void OverwriteAndDeleteFile(string path, long fileSize, SecureDeletePasses passes, CancellationToken cancellationToken)
    {
        var passPatterns = GetPassSequence(passes);
        var effectiveLength = Math.Max(fileSize, 1L);
        var buffer = new byte[(int)Math.Min(BufferSize, effectiveLength)];

        foreach (var pattern in passPatterns)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var stream = _fileSystem.OpenWrite(path);
            long remaining = effectiveLength;
            while (remaining > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var chunk = (int)Math.Min(buffer.Length, remaining);
                if (pattern.HasValue)
                {
                    Array.Fill(buffer, pattern.Value, 0, chunk);
                }
                else
                {
                    RandomNumberGenerator.Fill(buffer.AsSpan(0, chunk));
                }

                stream.Write(buffer, 0, chunk);
                remaining -= chunk;
            }

            stream.Flush();
        }

        // Rename to a random filename in the same directory before unlinking to obscure file metadata
        var lastSlash = path.LastIndexOf('\\');
        var targetToDelete = path;
        if (lastSlash > 0)
        {
            var obfuscated = $"{path[..lastSlash]}\\shred_{Guid.NewGuid():N}.tmp";
            _fileSystem.MoveFile(path, obfuscated, overwrite: true);
            targetToDelete = obfuscated;
        }

        _fileSystem.DeleteFile(targetToDelete);
    }

    private static byte?[] GetPassSequence(SecureDeletePasses passes) => passes switch
    {
        SecureDeletePasses.OnePass => [0x00],
        SecureDeletePasses.ThreePass => [0x00, 0xFF, null],
        SecureDeletePasses.SevenPass => [0xF6, 0x00, 0xFF, null, 0x00, 0xFF, null],
        _ => [0x00]
    };
}
