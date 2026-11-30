using AnderUninstaller.Core.Abstractions;
using AnderUninstaller.Core.Models;
using AnderUninstaller.Core.Security;
using AnderUninstaller.Core.Services;

namespace AnderUninstaller.Core.Cleaners;

/// <summary>
/// Tool #1: Manages Windows startup entries across Registry Run keys, Startup folders,
/// Scheduled Tasks, and auto-start Services, with backup and dry-run support.
/// </summary>
public sealed class AutorunManagerService
{
    public const string RunSubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";

    private readonly IRegistryProvider _registry;
    private readonly IFileSystemProvider _fileSystem;
    private readonly IServiceControllerProvider _services;
    private readonly IScheduledTaskProvider _tasks;
    private readonly IEnvironmentProvider _environment;
    private readonly BackupManager _backupManager;
    private readonly ISafetyWhitelistGuard _whitelist;
    private readonly IAppLogger _logger;

    public AutorunManagerService(
        IRegistryProvider registry,
        IFileSystemProvider fileSystem,
        IServiceControllerProvider services,
        IScheduledTaskProvider tasks,
        IEnvironmentProvider environment,
        BackupManager backupManager,
        ISafetyWhitelistGuard whitelist,
        IAppLogger logger)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _tasks = tasks ?? throw new ArgumentNullException(nameof(tasks));
        _environment = environment ?? throw new ArgumentNullException(nameof(environment));
        _backupManager = backupManager ?? throw new ArgumentNullException(nameof(backupManager));
        _whitelist = whitelist ?? throw new ArgumentNullException(nameof(whitelist));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<IReadOnlyList<AutorunEntry>> GetAutorunEntriesAsync(CancellationToken cancellationToken = default)
    {
        var entries = new List<AutorunEntry>();

        CollectRegistryRun(RegistryHiveType.CurrentUser, RegistryViewType.Registry64, AutorunSourceKind.RegistryCurrentUserRun, entries);
        CollectRegistryRun(RegistryHiveType.LocalMachine, RegistryViewType.Registry64, AutorunSourceKind.RegistryLocalMachineRun, entries);
        CollectRegistryRun(RegistryHiveType.LocalMachine, RegistryViewType.Registry32, AutorunSourceKind.RegistryLocalMachineRun32, entries);

        CollectStartupFolder(_environment.UserStartupDirectory, AutorunSourceKind.UserStartupFolder, entries);
        CollectStartupFolder(_environment.CommonStartupDirectory, AutorunSourceKind.CommonStartupFolder, entries);

        foreach (var task in await _tasks.GetTasksAsync(cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_whitelist.ValidateScheduledTaskPath(task.TaskPath).IsAllowed)
            {
                continue;
            }

            entries.Add(new AutorunEntry
            {
                Id = $"TASK:{task.TaskPath}",
                Name = task.TaskName,
                Command = $"{task.ExecuteCommand} {task.Arguments}".Trim(),
                Source = AutorunSourceKind.ScheduledTask,
                Location = task.TaskPath,
                IsEnabled = task.IsEnabled
            });
        }

        foreach (var svc in _services.GetServices())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_whitelist.ValidateServiceName(svc.ServiceName).IsAllowed)
            {
                continue;
            }

            if (!svc.StartType.Contains("Auto", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            entries.Add(new AutorunEntry
            {
                Id = $"SVC:{svc.ServiceName}",
                Name = string.IsNullOrWhiteSpace(svc.DisplayName) ? svc.ServiceName : svc.DisplayName,
                Command = svc.BinaryPath,
                Source = AutorunSourceKind.WindowsService,
                Location = svc.ServiceName,
                IsEnabled = true
            });
        }

        return entries.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<CleanerExecutionResult> DisableOrRemoveAsync(
        AutorunEntry entry,
        bool dryRun = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        cancellationToken.ThrowIfCancellationRequested();

        var planned = new List<string>();
        var warnings = new List<string>();
        var errors = new List<string>();
        string? backupId = null;

        try
        {
            switch (entry.Source)
            {
                case AutorunSourceKind.RegistryCurrentUserRun:
                case AutorunSourceKind.RegistryLocalMachineRun:
                case AutorunSourceKind.RegistryLocalMachineRun32:
                    var hive = entry.Source == AutorunSourceKind.RegistryCurrentUserRun
                        ? RegistryHiveType.CurrentUser
                        : RegistryHiveType.LocalMachine;
                    var view = entry.Source == AutorunSourceKind.RegistryLocalMachineRun32
                        ? RegistryViewType.Registry32
                        : RegistryViewType.Registry64;

                    var regCheck = _whitelist.ValidateRegistryKey(hive, RunSubKey, isValueDeletion: true);
                    if (!regCheck.IsAllowed)
                    {
                        warnings.Add(regCheck.Reason);
                        return new CleanerExecutionResult(CleanerToolKind.AutorunManager, 0, 1, 0, 0, null, dryRun, planned, warnings, errors);
                    }

                    var backup = await _backupManager.CreateBackupAsync(
                        $"Autorun_{entry.Name}",
                        BackupOperationType.AutorunChange,
                        registryKeys: [(hive, view, RunSubKey)],
                        dryRun: dryRun,
                        cancellationToken: cancellationToken);
                    backupId = backup.BackupId;

                    if (dryRun)
                    {
                        planned.Add($"[DRY-RUN] Would remove startup value '{entry.Name}' from {hive}\\{RunSubKey}");
                    }
                    else
                    {
                        _registry.DeleteValue(hive, view, RunSubKey, entry.Name);
                        planned.Add($"Removed startup value '{entry.Name}' from {hive}\\{RunSubKey}");
                    }
                    break;

                case AutorunSourceKind.UserStartupFolder:
                case AutorunSourceKind.CommonStartupFolder:
                    var pathCheck = _whitelist.ValidateFileSystemPath(entry.Location);
                    if (!pathCheck.IsAllowed)
                    {
                        warnings.Add(pathCheck.Reason);
                        return new CleanerExecutionResult(CleanerToolKind.AutorunManager, 0, 1, 0, 0, null, dryRun, planned, warnings, errors);
                    }

                    var fileBackup = await _backupManager.CreateBackupAsync(
                        $"StartupFile_{entry.Name}",
                        BackupOperationType.AutorunChange,
                        fileOrDirectoryPaths: [entry.Location],
                        dryRun: dryRun,
                        cancellationToken: cancellationToken);
                    backupId = fileBackup.BackupId;

                    if (dryRun)
                    {
                        planned.Add($"[DRY-RUN] Would remove startup shortcut '{entry.Location}'");
                    }
                    else if (_fileSystem.FileExists(entry.Location))
                    {
                        _fileSystem.DeleteFile(entry.Location);
                        planned.Add($"Removed startup shortcut '{entry.Location}'");
                    }
                    break;

                case AutorunSourceKind.ScheduledTask:
                    var taskCheck = _whitelist.ValidateScheduledTaskPath(entry.Location);
                    if (!taskCheck.IsAllowed)
                    {
                        warnings.Add(taskCheck.Reason);
                        return new CleanerExecutionResult(CleanerToolKind.AutorunManager, 0, 1, 0, 0, null, dryRun, planned, warnings, errors);
                    }

                    if (dryRun)
                    {
                        planned.Add($"[DRY-RUN] Would disable scheduled task '{entry.Location}'");
                    }
                    else
                    {
                        await _tasks.DisableTaskAsync(entry.Location, cancellationToken);
                        planned.Add($"Disabled scheduled task '{entry.Location}'");
                    }
                    break;

                case AutorunSourceKind.WindowsService:
                    var svcCheck = _whitelist.ValidateServiceName(entry.Location);
                    if (!svcCheck.IsAllowed)
                    {
                        warnings.Add(svcCheck.Reason);
                        return new CleanerExecutionResult(CleanerToolKind.AutorunManager, 0, 1, 0, 0, null, dryRun, planned, warnings, errors);
                    }

                    if (dryRun)
                    {
                        planned.Add($"[DRY-RUN] Would disable service '{entry.Location}'");
                    }
                    else
                    {
                        await _services.SetServiceDisabledAsync(entry.Location, cancellationToken);
                        planned.Add($"Disabled service '{entry.Location}'");
                    }
                    break;
            }
        }
        catch (Exception ex)
        {
            errors.Add($"Failed to disable autorun '{entry.Name}': {ex.Message}");
            _logger.LogError($"Failed to disable autorun '{entry.Name}'", ex);
            return new CleanerExecutionResult(CleanerToolKind.AutorunManager, 0, 0, 1, 0, backupId, dryRun, planned, warnings, errors);
        }

        return new CleanerExecutionResult(CleanerToolKind.AutorunManager, 1, 0, 0, 0, backupId, dryRun, planned, warnings, errors);
    }

    private void CollectRegistryRun(
        RegistryHiveType hive,
        RegistryViewType view,
        AutorunSourceKind source,
        List<AutorunEntry> entries)
    {
        if (!_registry.KeyExists(hive, view, RunSubKey))
        {
            return;
        }

        foreach (var val in _registry.GetValues(hive, view, RunSubKey))
        {
            if (string.IsNullOrWhiteSpace(val.Name))
            {
                continue;
            }

            entries.Add(new AutorunEntry
            {
                Id = $"REG:{source}:{val.Name}",
                Name = val.Name,
                Command = val.Value?.ToString() ?? string.Empty,
                Source = source,
                Location = $"{RegistryKeySnapshot.HivePrefix(hive)}\\{RunSubKey}",
                IsEnabled = true
            });
        }
    }

    private void CollectStartupFolder(string folder, AutorunSourceKind source, List<AutorunEntry> entries)
    {
        if (!_fileSystem.DirectoryExists(folder))
        {
            return;
        }

        foreach (var file in _fileSystem.EnumerateFiles(folder))
        {
            var fileName = file[(file.LastIndexOf('\\') + 1)..];
            if (fileName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var target = file.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)
                ? _fileSystem.ResolveShortcutTarget(file) ?? file
                : file;

            entries.Add(new AutorunEntry
            {
                Id = $"DIR:{source}:{file}",
                Name = fileName,
                Command = target,
                Source = source,
                Location = file,
                IsEnabled = true
            });
        }
    }
}
