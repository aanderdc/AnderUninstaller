using AnderUninstaller.Core.Abstractions;
using AnderUninstaller.Core.Models;
using AnderUninstaller.Core.Security;

namespace AnderUninstaller.Core.Services;

/// <summary>
/// Orchestrates the 4-step uninstall flow (Restore Point + Backup -> Native/Store Uninstaller ->
/// Leftover Scan -> Selective Leftover Cleanup) as well as Forced Uninstall and Dry-Run mode.
/// </summary>
public sealed class UninstallOrchestrator
{
    private readonly IRegistryProvider _registry;
    private readonly IFileSystemProvider _fileSystem;
    private readonly IProcessProvider _processProvider;
    private readonly ISystemRestoreProvider _restoreProvider;
    private readonly IServiceControllerProvider _serviceProvider;
    private readonly IScheduledTaskProvider _taskProvider;
    private readonly IStoreAppProvider _storeAppProvider;
    private readonly BackupManager _backupManager;
    private readonly LeftoverScanner _leftoverScanner;
    private readonly ISafetyWhitelistGuard _whitelist;
    private readonly IAppLogger _logger;

    public UninstallOrchestrator(
        IRegistryProvider registry,
        IFileSystemProvider fileSystem,
        IProcessProvider processProvider,
        ISystemRestoreProvider restoreProvider,
        IServiceControllerProvider serviceProvider,
        IScheduledTaskProvider taskProvider,
        IStoreAppProvider storeAppProvider,
        BackupManager backupManager,
        LeftoverScanner leftoverScanner,
        ISafetyWhitelistGuard whitelist,
        IAppLogger logger)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _processProvider = processProvider ?? throw new ArgumentNullException(nameof(processProvider));
        _restoreProvider = restoreProvider ?? throw new ArgumentNullException(nameof(restoreProvider));
        _serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
        _taskProvider = taskProvider ?? throw new ArgumentNullException(nameof(taskProvider));
        _storeAppProvider = storeAppProvider ?? throw new ArgumentNullException(nameof(storeAppProvider));
        _backupManager = backupManager ?? throw new ArgumentNullException(nameof(backupManager));
        _leftoverScanner = leftoverScanner ?? throw new ArgumentNullException(nameof(leftoverScanner));
        _whitelist = whitelist ?? throw new ArgumentNullException(nameof(whitelist));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>
    /// Executes Steps 1-3 of the uninstall workflow and returns discovered leftovers for user review.
    /// </summary>
    public async Task<UninstallPreparationResult> PrepareAndRunUninstallAsync(
        InstalledProgram program,
        UninstallOptions options,
        IProgress<OperationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(options);

        var warnings = new List<string>();
        var errors = new List<string>();
        var restorePointCreated = false;
        string? backupId = null;
        int? exitCode = null;

        // STEP 1: Restore point + Registry backup
        progress?.Report(new OperationProgress("Step 1/4", "Creating system restore point and registry backup...", 10));

        if (options.CreateRestorePoint && !options.DryRun)
        {
            var (created, message) = await _restoreProvider.CreateRestorePointAsync(
                $"AnderUninstaller: Before uninstalling {program.DisplayName}",
                cancellationToken);
            restorePointCreated = created;
            if (!created)
            {
                warnings.Add($"System restore point not created: {message}");
            }
        }

        if (options.CreateRegistryBackup && !string.IsNullOrWhiteSpace(program.RegistryKeyPath))
        {
            var regTargets = new List<(RegistryHiveType, RegistryViewType, string)>
            {
                (program.RegistryHive, program.RegistryView, program.RegistryKeyPath)
            };

            var manifest = await _backupManager.CreateBackupAsync(
                $"PreUninstall_{program.DisplayName}",
                options.ForcedUninstall ? BackupOperationType.ForcedUninstall : BackupOperationType.UninstallLeftovers,
                registryKeys: regTargets,
                dryRun: options.DryRun,
                cancellationToken: cancellationToken);
            backupId = manifest.BackupId;
        }

        // STEP 2: Run native or Microsoft Store uninstaller (skipped in Forced or Dry-Run mode)
        progress?.Report(new OperationProgress("Step 2/4", "Executing native uninstaller...", 40));

        if (!options.ForcedUninstall)
        {
            if (options.DryRun)
            {
                warnings.Add($"[DRY-RUN] Native uninstaller skipped for '{program.DisplayName}'.");
            }
            else if (program.Source == ProgramSource.MicrosoftStore)
            {
                if (string.IsNullOrWhiteSpace(program.PackageFullName))
                {
                    errors.Add("Microsoft Store package full name is missing.");
                }
                else
                {
                    var (success, msg) = await _storeAppProvider.UninstallStoreAppAsync(program.PackageFullName, cancellationToken);
                    exitCode = success ? 0 : 1;
                    if (!success)
                    {
                        warnings.Add($"Store app uninstaller returned warning: {msg}");
                    }
                }
            }
            else
            {
                var rawCmd = options.UseQuietUninstallIfAvailable && !string.IsNullOrWhiteSpace(program.QuietUninstallString)
                    ? program.QuietUninstallString
                    : program.UninstallString;

                var parsedCmd = UninstallRegistryParser.ParseUninstallCommand(rawCmd);
                if (parsedCmd is null)
                {
                    warnings.Add("No valid native uninstall command found. Continuing with leftover scan.");
                }
                else
                {
                    try
                    {
                        var exec = await _processProvider.RunAndWaitAsync(
                            parsedCmd.Executable,
                            parsedCmd.Arguments,
                            captureOutput: false,
                            cancellationToken: cancellationToken);
                        exitCode = exec.ExitCode;
                        if (exec.ExitCode != 0 && exec.ExitCode != 3010)
                        {
                            warnings.Add($"Native uninstaller exited with code {exec.ExitCode}.");
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        warnings.Add($"Failed to start native uninstaller: {ex.Message}");
                        _logger.LogWarning($"Native uninstaller failed for '{program.DisplayName}': {ex.Message}");
                    }
                }
            }
        }

        // STEP 3: Scan leftovers
        progress?.Report(new OperationProgress("Step 3/4", $"Scanning leftovers ({options.ScanMode} mode)...", 70));
        var leftovers = await _leftoverScanner.ScanAsync(program, options.ScanMode, progress, cancellationToken);

        progress?.Report(new OperationProgress("Step 3/4", $"Found {leftovers.Count} leftover items for review.", 100));

        return new UninstallPreparationResult(
            errors.Count == 0,
            restorePointCreated,
            backupId,
            exitCode,
            leftovers,
            warnings,
            errors);
    }

    public Task<UninstallPreparationResult> RunForcedUninstallScanAsync(
        string programName,
        string? installFolder,
        ScanMode scanMode = ScanMode.Moderate,
        bool dryRun = false,
        IProgress<OperationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(programName) && string.IsNullOrWhiteSpace(installFolder))
        {
            throw new ArgumentException("Either program name or install folder must be provided for forced uninstall.");
        }

        var syntheticProgram = new InstalledProgram
        {
            Id = $"forced:{programName}",
            DisplayName = string.IsNullOrWhiteSpace(programName)
                ? Path.GetFileName(installFolder!.TrimEnd('\\', '/'))
                : programName.Trim(),
            InstallLocation = installFolder?.Trim() ?? string.Empty
        };

        var options = new UninstallOptions
        {
            ScanMode = scanMode,
            CreateRestorePoint = !dryRun,
            CreateRegistryBackup = false,
            DryRun = dryRun,
            ForcedUninstall = true
        };

        return PrepareAndRunUninstallAsync(syntheticProgram, options, progress, cancellationToken);
    }

    /// <summary>
    /// Executes Step 4: creates a restorable backup of all user-selected items, enforces the safety whitelist,
    /// and deletes only the items explicitly selected by the user (or previews them in Dry-Run mode).
    /// </summary>
    public async Task<DeletionSummary> DeleteSelectedLeftoversAsync(
        string programName,
        IReadOnlyList<LeftoverItem> items,
        bool dryRun = false,
        IProgress<OperationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(items);

        var selected = items.Where(i => i.IsSelected).ToList();
        var plannedActions = new List<string>();
        var warnings = new List<string>();
        var errors = new List<string>();
        var deletedCount = 0;
        var skippedProtected = 0;
        var failedCount = 0;
        long bytesReclaimed = 0;

        if (selected.Count == 0)
        {
            return new DeletionSummary(0, 0, 0, 0, null, dryRun, plannedActions, warnings, errors);
        }

        // Pre-backup all selected registry keys and files/folders
        progress?.Report(new OperationProgress("Step 4/4", "Backing up selected leftovers before deletion...", 15));

        var regKeysToBackup = selected
            .Where(i => i.Category is LeftoverCategory.RegistryKey or LeftoverCategory.RegistryValue && i.RegistryHive is not null)
            .Select(i => (i.RegistryHive!.Value, i.RegistryView ?? RegistryViewType.Registry64, i.Path))
            .Distinct()
            .ToList();

        var pathsToBackup = selected
            .Where(i => i.Category is LeftoverCategory.File or LeftoverCategory.Directory or LeftoverCategory.Shortcut)
            .Select(i => i.Path)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var backup = await _backupManager.CreateBackupAsync(
            $"Leftovers_{programName}",
            BackupOperationType.UninstallLeftovers,
            registryKeys: regKeysToBackup,
            fileOrDirectoryPaths: pathsToBackup,
            dryRun: dryRun,
            cancellationToken: cancellationToken);

        for (var i = 0; i < selected.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var item = selected[i];
            var pct = 25 + (75.0 * (i + 1) / selected.Count);
            progress?.Report(new OperationProgress("Step 4/4", $"Processing {item.Path}...", pct));

            var safety = ValidateItem(item);
            if (!safety.IsAllowed)
            {
                skippedProtected++;
                warnings.Add($"Blocked by whitelist: {item.Path} ({safety.Reason})");
                continue;
            }

            if (dryRun)
            {
                plannedActions.Add($"[DRY-RUN] Would delete {item.Category}: {item.Path}{(item.ValueName is not null ? $" -> {item.ValueName}" : string.Empty)}");
                deletedCount++;
                bytesReclaimed += item.SizeBytes;
                continue;
            }

            try
            {
                await ExecuteSingleDeletionAsync(item, cancellationToken);
                plannedActions.Add($"Deleted {item.Category}: {item.Path}");
                deletedCount++;
                bytesReclaimed += item.SizeBytes;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                failedCount++;
                errors.Add($"Failed to delete '{item.Path}': {ex.Message}");
                _logger.LogError($"Failed to delete leftover '{item.Path}'", ex);
            }
        }

        return new DeletionSummary(
            deletedCount,
            skippedProtected,
            failedCount,
            bytesReclaimed,
            backup.BackupId,
            dryRun,
            plannedActions,
            warnings,
            errors);
    }

    private SafetyCheckResult ValidateItem(LeftoverItem item) => item.Category switch
    {
        LeftoverCategory.File or LeftoverCategory.Directory or LeftoverCategory.Shortcut =>
            _whitelist.ValidateFileSystemPath(item.Path),
        LeftoverCategory.RegistryKey =>
            item.RegistryHive is not null
                ? _whitelist.ValidateRegistryKey(item.RegistryHive.Value, item.Path, isValueDeletion: false)
                : SafetyCheckResult.Blocked("Missing registry hive."),
        LeftoverCategory.RegistryValue =>
            item.RegistryHive is not null
                ? _whitelist.ValidateRegistryKey(item.RegistryHive.Value, item.Path, isValueDeletion: true)
                : SafetyCheckResult.Blocked("Missing registry hive."),
        LeftoverCategory.WindowsService =>
            _whitelist.ValidateServiceName(item.Path),
        LeftoverCategory.ScheduledTask =>
            _whitelist.ValidateScheduledTaskPath(item.Path),
        _ => SafetyCheckResult.Blocked("Unknown leftover category.")
    };

    private async Task ExecuteSingleDeletionAsync(LeftoverItem item, CancellationToken cancellationToken)
    {
        switch (item.Category)
        {
            case LeftoverCategory.File:
            case LeftoverCategory.Shortcut:
                if (_fileSystem.FileExists(item.Path))
                {
                    _fileSystem.DeleteFile(item.Path);
                }
                break;

            case LeftoverCategory.Directory:
                if (_fileSystem.DirectoryExists(item.Path))
                {
                    _fileSystem.DeleteDirectory(item.Path, recursive: true);
                }
                break;

            case LeftoverCategory.RegistryKey:
                _registry.DeleteKeyTree(item.RegistryHive!.Value, item.RegistryView ?? RegistryViewType.Registry64, item.Path);
                break;

            case LeftoverCategory.RegistryValue:
                _registry.DeleteValue(
                    item.RegistryHive!.Value,
                    item.RegistryView ?? RegistryViewType.Registry64,
                    item.Path,
                    item.ValueName ?? string.Empty);
                break;

            case LeftoverCategory.WindowsService:
                await _serviceProvider.StopServiceAsync(item.Path, cancellationToken);
                await _serviceProvider.DeleteServiceAsync(item.Path, cancellationToken);
                break;

            case LeftoverCategory.ScheduledTask:
                await _taskProvider.DeleteTaskAsync(item.Path, cancellationToken);
                break;
        }
    }
}
