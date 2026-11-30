using AnderUninstaller.Core.Abstractions;
using AnderUninstaller.Core.Models;
using AnderUninstaller.Core.Security;

namespace AnderUninstaller.Core.Services;

/// <summary>
/// Scans for remaining files, folders, registry keys/values, shortcuts, orphaned services,
/// and orphaned scheduled tasks across Safe, Moderate, and Advanced depth levels.
/// </summary>
public sealed class LeftoverScanner
{
    private static readonly char[] TokenSeparators = [' ', '-', '_', '.', '(', ')', '/'];

    private static readonly HashSet<string> IgnoredGenericTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "microsoft", "windows", "program", "software", "inc", "llc", "ltd", "corp",
        "corporation", "technologies", "technology", "systems", "solutions", "group",
        "setup", "installer", "app", "application", "desktop", "client", "edition",
        "free", "pro", "home", "personal", "x64", "x86", "64-bit", "32-bit", "the", "for"
    };

    private readonly IRegistryProvider _registry;
    private readonly IFileSystemProvider _fileSystem;
    private readonly IServiceControllerProvider _services;
    private readonly IScheduledTaskProvider _tasks;
    private readonly IEnvironmentProvider _environment;
    private readonly ISafetyWhitelistGuard _whitelist;

    public LeftoverScanner(
        IRegistryProvider registry,
        IFileSystemProvider fileSystem,
        IServiceControllerProvider services,
        IScheduledTaskProvider tasks,
        IEnvironmentProvider environment,
        ISafetyWhitelistGuard whitelist)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _tasks = tasks ?? throw new ArgumentNullException(nameof(tasks));
        _environment = environment ?? throw new ArgumentNullException(nameof(environment));
        _whitelist = whitelist ?? throw new ArgumentNullException(nameof(whitelist));
    }

    public async Task<IReadOnlyList<LeftoverItem>> ScanAsync(
        InstalledProgram program,
        ScanMode mode,
        IProgress<OperationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(program);

        var items = new List<LeftoverItem>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var tokens = ExtractSearchTokens(program);

        void AddIfSafeAndUnique(LeftoverItem candidate)
        {
            if (!IsCandidateSafe(candidate))
            {
                return;
            }

            if (seenIds.Add(candidate.Id))
            {
                items.Add(candidate);
            }
        }

        // 1. Safe checks: InstallLocation, Uninstall Registry Key, Direct Software keys, Broken Shortcuts
        progress?.Report(new OperationProgress("Scan", "Scanning installation directory and uninstall key...", 15));
        ScanInstallLocation(program, AddIfSafeAndUnique, cancellationToken);
        ScanPrimaryRegistryKeys(program, AddIfSafeAndUnique, cancellationToken);
        ScanShortcuts(program, tokens, mode, AddIfSafeAndUnique, cancellationToken);

        // 2. Moderate checks: AppData/ProgramData/StartMenu, Services, Scheduled Tasks, Software Registry Branches
        if (mode is ScanMode.Moderate or ScanMode.Advanced)
        {
            progress?.Report(new OperationProgress("Scan", "Scanning AppData, ProgramData, and Registry branches...", 45));
            ScanDataDirectories(program, tokens, mode, AddIfSafeAndUnique, cancellationToken);
            ScanSoftwareRegistryBranches(program, tokens, mode, AddIfSafeAndUnique, cancellationToken);

            progress?.Report(new OperationProgress("Scan", "Scanning orphaned services and scheduled tasks...", 70));
            ScanOrphanedServices(program, tokens, mode, AddIfSafeAndUnique, cancellationToken);
            await ScanOrphanedScheduledTasksAsync(program, tokens, mode, AddIfSafeAndUnique, cancellationToken);
        }

        // 3. Advanced checks: Deep Program Files, Temp artifacts, Autorun Run values, GUID references
        if (mode == ScanMode.Advanced)
        {
            progress?.Report(new OperationProgress("Scan", "Running deep advanced heuristic scan...", 90));
            ScanAdvancedLocations(program, tokens, AddIfSafeAndUnique, cancellationToken);
        }

        progress?.Report(new OperationProgress("Scan", "Leftover scan completed.", 100));

        return items
            .OrderBy(i => i.Confidence)
            .ThenBy(i => i.Category)
            .ThenBy(i => i.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private void ScanInstallLocation(
        InstalledProgram program,
        Action<LeftoverItem> add,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(program.InstallLocation))
        {
            return;
        }

        var path = SafetyWhitelistGuard.NormalizeWindowsPath(program.InstallLocation);
        if (_fileSystem.DirectoryExists(path))
        {
            var size = _fileSystem.GetDirectorySize(path, cancellationToken);
            add(new LeftoverItem
            {
                Id = $"DIR:{path}",
                Category = LeftoverCategory.Directory,
                Path = path,
                Confidence = ConfidenceLevel.High,
                Reason = "Remaining program installation directory",
                SizeBytes = size,
                PreviewText = $"Directory: {path} ({FormatSize(size)})",
                IsSelected = true
            });
        }
    }

    private void ScanPrimaryRegistryKeys(
        InstalledProgram program,
        Action<LeftoverItem> add,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!string.IsNullOrWhiteSpace(program.RegistryKeyPath) &&
            _registry.KeyExists(program.RegistryHive, program.RegistryView, program.RegistryKeyPath))
        {
            var snap = _registry.CaptureKeyTree(program.RegistryHive, program.RegistryView, program.RegistryKeyPath, maxDepth: 2);
            var fullPath = $"{RegistryKeySnapshot.HivePrefix(program.RegistryHive)}\\{program.RegistryKeyPath}";
            add(new LeftoverItem
            {
                Id = $"REGKEY:{program.RegistryHive}:{program.RegistryView}:{program.RegistryKeyPath}",
                Category = LeftoverCategory.RegistryKey,
                Path = program.RegistryKeyPath,
                RegistryHive = program.RegistryHive,
                RegistryView = program.RegistryView,
                Confidence = ConfidenceLevel.High,
                Reason = "Remaining Uninstall registry entry",
                PreviewText = snap is not null ? RegFileSerializer.Serialize([snap]) : fullPath,
                IsSelected = true
            });
        }
    }

    private void ScanShortcuts(
        InstalledProgram program,
        IReadOnlyList<string> tokens,
        ScanMode mode,
        Action<LeftoverItem> add,
        CancellationToken cancellationToken)
    {
        string[] shortcutRoots =
        [
            _environment.DesktopDirectory,
            _environment.CommonDesktopDirectory,
            _environment.StartMenuProgramsDirectory,
            _environment.CommonStartMenuProgramsDirectory
        ];

        foreach (var root in shortcutRoots)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_fileSystem.DirectoryExists(root))
            {
                continue;
            }

            foreach (var lnk in _fileSystem.EnumerateFiles(root, "*.lnk", recursive: true))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var target = _fileSystem.ResolveShortcutTarget(lnk);
                var pointsToInstallDir = !string.IsNullOrEmpty(target) &&
                                         !string.IsNullOrEmpty(program.InstallLocation) &&
                                         target.StartsWith(program.InstallLocation, StringComparison.OrdinalIgnoreCase);

                var nameMatches = MatchesExactProgramName(ExtractFileNameWithoutExtension(lnk), program.DisplayName);
                var tokenMatches = mode == ScanMode.Advanced && MatchesAnyToken(ExtractFileNameWithoutExtension(lnk), tokens);

                if (pointsToInstallDir)
                {
                    add(new LeftoverItem
                    {
                        Id = $"LNK:{lnk}",
                        Category = LeftoverCategory.Shortcut,
                        Path = lnk,
                        Confidence = ConfidenceLevel.High,
                        Reason = $"Shortcut pointing to program directory ({target})",
                        SizeBytes = _fileSystem.GetFileSize(lnk),
                        PreviewText = $"Shortcut: {lnk} -> {target}",
                        IsSelected = true
                    });
                }
                else if (nameMatches && (string.IsNullOrEmpty(target) || !_fileSystem.FileExists(target)))
                {
                    add(new LeftoverItem
                    {
                        Id = $"LNK:{lnk}",
                        Category = LeftoverCategory.Shortcut,
                        Path = lnk,
                        Confidence = ConfidenceLevel.Medium,
                        Reason = "Broken shortcut matching program name",
                        SizeBytes = _fileSystem.GetFileSize(lnk),
                        PreviewText = $"Broken Shortcut: {lnk}",
                        IsSelected = false
                    });
                }
                else if (tokenMatches && !string.IsNullOrEmpty(target) && !_fileSystem.FileExists(target))
                {
                    add(new LeftoverItem
                    {
                        Id = $"LNK:{lnk}",
                        Category = LeftoverCategory.Shortcut,
                        Path = lnk,
                        Confidence = ConfidenceLevel.Low,
                        Reason = "Broken shortcut matching heuristic keyword",
                        SizeBytes = _fileSystem.GetFileSize(lnk),
                        PreviewText = $"Broken Shortcut: {lnk} -> {target}",
                        IsSelected = false
                    });
                }
            }
        }
    }

    private void ScanDataDirectories(
        InstalledProgram program,
        IReadOnlyList<string> tokens,
        ScanMode mode,
        Action<LeftoverItem> add,
        CancellationToken cancellationToken)
    {
        string[] dataRoots =
        [
            _environment.LocalAppDataDirectory,
            _environment.RoamingAppDataDirectory,
            _environment.ProgramDataDirectory,
            _environment.StartMenuProgramsDirectory,
            _environment.CommonStartMenuProgramsDirectory
        ];

        foreach (var root in dataRoots)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_fileSystem.DirectoryExists(root))
            {
                continue;
            }

            foreach (var dir in _fileSystem.EnumerateDirectories(root))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var dirName = ExtractFolderName(dir);

                if (MatchesExactProgramName(dirName, program.DisplayName))
                {
                    var size = _fileSystem.GetDirectorySize(dir, cancellationToken);
                    add(new LeftoverItem
                    {
                        Id = $"DIR:{dir}",
                        Category = LeftoverCategory.Directory,
                        Path = dir,
                        Confidence = ConfidenceLevel.High,
                        Reason = "Application data folder matching program name",
                        SizeBytes = size,
                        PreviewText = $"Directory: {dir} ({FormatSize(size)})",
                        IsSelected = true
                    });
                }
                else if (!string.IsNullOrWhiteSpace(program.Publisher) &&
                         MatchesExactProgramName(dirName, program.Publisher))
                {
                    // Check nested subfolder under Publisher\ProgramName
                    foreach (var nested in _fileSystem.EnumerateDirectories(dir))
                    {
                        var nestedName = ExtractFolderName(nested);
                        if (MatchesExactProgramName(nestedName, program.DisplayName) || MatchesAnyToken(nestedName, tokens))
                        {
                            var size = _fileSystem.GetDirectorySize(nested, cancellationToken);
                            add(new LeftoverItem
                            {
                                Id = $"DIR:{nested}",
                                Category = LeftoverCategory.Directory,
                                Path = nested,
                                Confidence = ConfidenceLevel.High,
                                Reason = "Nested publisher/program data folder",
                                SizeBytes = size,
                                PreviewText = $"Directory: {nested} ({FormatSize(size)})",
                                IsSelected = true
                            });
                        }
                    }
                }
                else if (mode == ScanMode.Advanced && MatchesAnyToken(dirName, tokens))
                {
                    var size = _fileSystem.GetDirectorySize(dir, cancellationToken);
                    add(new LeftoverItem
                    {
                        Id = $"DIR:{dir}",
                        Category = LeftoverCategory.Directory,
                        Path = dir,
                        Confidence = ConfidenceLevel.Medium,
                        Reason = "Data folder matching program keyword",
                        SizeBytes = size,
                        PreviewText = $"Directory: {dir} ({FormatSize(size)})",
                        IsSelected = false
                    });
                }
            }
        }
    }

    private void ScanSoftwareRegistryBranches(
        InstalledProgram program,
        IReadOnlyList<string> tokens,
        ScanMode mode,
        Action<LeftoverItem> add,
        CancellationToken cancellationToken)
    {
        (RegistryHiveType Hive, RegistryViewType View)[] targets =
        [
            (RegistryHiveType.CurrentUser, RegistryViewType.Registry64),
            (RegistryHiveType.LocalMachine, RegistryViewType.Registry64),
            (RegistryHiveType.LocalMachine, RegistryViewType.Registry32)
        ];

        foreach (var (hive, view) in targets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_registry.KeyExists(hive, view, "SOFTWARE"))
            {
                continue;
            }

            foreach (var subName in _registry.GetSubKeyNames(hive, view, "SOFTWARE"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var subPath = $"SOFTWARE\\{subName}";

                if (MatchesExactProgramName(subName, program.DisplayName))
                {
                    AddRegistryKeyLeftover(hive, view, subPath, ConfidenceLevel.High, "Registry key matching program name", add);
                }
                else if (!string.IsNullOrWhiteSpace(program.Publisher) &&
                         MatchesExactProgramName(subName, program.Publisher))
                {
                    foreach (var nestedName in _registry.GetSubKeyNames(hive, view, subPath))
                    {
                        if (MatchesExactProgramName(nestedName, program.DisplayName) || MatchesAnyToken(nestedName, tokens))
                        {
                            AddRegistryKeyLeftover(
                                hive,
                                view,
                                $"{subPath}\\{nestedName}",
                                ConfidenceLevel.High,
                                "Registry key under publisher branch",
                                add);
                        }
                    }
                }
                else if (mode == ScanMode.Advanced && MatchesAnyToken(subName, tokens))
                {
                    AddRegistryKeyLeftover(
                        hive,
                        view,
                        subPath,
                        ConfidenceLevel.Medium,
                        "Registry key matching heuristic keyword",
                        add);
                }
            }
        }
    }

    private void ScanOrphanedServices(
        InstalledProgram program,
        IReadOnlyList<string> tokens,
        ScanMode mode,
        Action<LeftoverItem> add,
        CancellationToken cancellationToken)
    {
        foreach (var svc in _services.GetServices())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var binPath = svc.BinaryPath.Trim().Trim('"');
            var pointsToInstallDir = !string.IsNullOrEmpty(program.InstallLocation) &&
                                     binPath.StartsWith(program.InstallLocation, StringComparison.OrdinalIgnoreCase);

            if (pointsToInstallDir)
            {
                add(new LeftoverItem
                {
                    Id = $"SVC:{svc.ServiceName}",
                    Category = LeftoverCategory.WindowsService,
                    Path = svc.ServiceName,
                    Confidence = ConfidenceLevel.High,
                    Reason = $"Windows service pointing to uninstalled path ({svc.BinaryPath})",
                    PreviewText = $"Service: {svc.ServiceName} ({svc.DisplayName}) | Binary: {svc.BinaryPath}",
                    IsSelected = true
                });
            }
            else if (mode == ScanMode.Advanced &&
                     (MatchesAnyToken(svc.ServiceName, tokens) || MatchesAnyToken(svc.DisplayName, tokens)))
            {
                add(new LeftoverItem
                {
                    Id = $"SVC:{svc.ServiceName}",
                    Category = LeftoverCategory.WindowsService,
                    Path = svc.ServiceName,
                    Confidence = ConfidenceLevel.Low,
                    Reason = $"Windows service name matches program keyword ({svc.DisplayName})",
                    PreviewText = $"Service: {svc.ServiceName} ({svc.DisplayName}) | Binary: {svc.BinaryPath}",
                    IsSelected = false
                });
            }
        }
    }

    private async Task ScanOrphanedScheduledTasksAsync(
        InstalledProgram program,
        IReadOnlyList<string> tokens,
        ScanMode mode,
        Action<LeftoverItem> add,
        CancellationToken cancellationToken)
    {
        var tasks = await _tasks.GetTasksAsync(cancellationToken);
        foreach (var task in tasks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var execPath = task.ExecuteCommand.Trim().Trim('"');
            var pointsToInstallDir = !string.IsNullOrEmpty(program.InstallLocation) &&
                                     execPath.StartsWith(program.InstallLocation, StringComparison.OrdinalIgnoreCase);

            if (pointsToInstallDir)
            {
                add(new LeftoverItem
                {
                    Id = $"TASK:{task.TaskPath}",
                    Category = LeftoverCategory.ScheduledTask,
                    Path = task.TaskPath,
                    Confidence = ConfidenceLevel.High,
                    Reason = $"Scheduled task executing binary in uninstalled directory ({task.ExecuteCommand})",
                    PreviewText = $"Task: {task.TaskPath} -> {task.ExecuteCommand} {task.Arguments}",
                    IsSelected = true
                });
            }
            else if (mode == ScanMode.Advanced && MatchesAnyToken(task.TaskName, tokens))
            {
                add(new LeftoverItem
                {
                    Id = $"TASK:{task.TaskPath}",
                    Category = LeftoverCategory.ScheduledTask,
                    Path = task.TaskPath,
                    Confidence = ConfidenceLevel.Low,
                    Reason = "Scheduled task name matches program keyword",
                    PreviewText = $"Task: {task.TaskPath} -> {task.ExecuteCommand} {task.Arguments}",
                    IsSelected = false
                });
            }
        }
    }

    private void ScanAdvancedLocations(
        InstalledProgram program,
        IReadOnlyList<string> tokens,
        Action<LeftoverItem> add,
        CancellationToken cancellationToken)
    {
        // Check Run registry values referencing install path or program tokens
        (RegistryHiveType Hive, RegistryViewType View, string SubKey)[] runKeys =
        [
            (RegistryHiveType.CurrentUser, RegistryViewType.Registry64, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run"),
            (RegistryHiveType.LocalMachine, RegistryViewType.Registry64, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run"),
            (RegistryHiveType.LocalMachine, RegistryViewType.Registry32, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run")
        ];

        foreach (var (hive, view, subKey) in runKeys)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var val in _registry.GetValues(hive, view, subKey))
            {
                var strVal = val.Value?.ToString() ?? string.Empty;
                var matchesPath = !string.IsNullOrEmpty(program.InstallLocation) &&
                                  strVal.Contains(program.InstallLocation, StringComparison.OrdinalIgnoreCase);
                var matchesToken = MatchesAnyToken(val.Name, tokens);

                if (matchesPath || matchesToken)
                {
                    add(new LeftoverItem
                    {
                        Id = $"REGVAL:{hive}:{view}:{subKey}:{val.Name}",
                        Category = LeftoverCategory.RegistryValue,
                        Path = subKey,
                        ValueName = val.Name,
                        RegistryHive = hive,
                        RegistryView = view,
                        Confidence = matchesPath ? ConfidenceLevel.High : ConfidenceLevel.Low,
                        Reason = matchesPath
                            ? "Startup registry value pointing to uninstalled directory"
                            : "Startup registry value matching program keyword",
                        PreviewText = $"{RegistryKeySnapshot.HivePrefix(hive)}\\{subKey} -> \"{val.Name}\" = \"{strVal}\"",
                        IsSelected = matchesPath
                    });
                }
            }
        }

        // Check leftover folders in Program Files / Program Files (x86)
        string[] pfRoots = [_environment.ProgramFilesDirectory, _environment.ProgramFilesX86Directory];
        foreach (var root in pfRoots)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_fileSystem.DirectoryExists(root))
            {
                continue;
            }

            foreach (var dir in _fileSystem.EnumerateDirectories(root))
            {
                var name = ExtractFolderName(dir);
                if (MatchesExactProgramName(name, program.DisplayName) || MatchesAnyToken(name, tokens))
                {
                    var size = _fileSystem.GetDirectorySize(dir, cancellationToken);
                    add(new LeftoverItem
                    {
                        Id = $"DIR:{dir}",
                        Category = LeftoverCategory.Directory,
                        Path = dir,
                        Confidence = MatchesExactProgramName(name, program.DisplayName) ? ConfidenceLevel.Medium : ConfidenceLevel.Low,
                        Reason = "Program Files directory matching program name/keyword",
                        SizeBytes = size,
                        PreviewText = $"Directory: {dir} ({FormatSize(size)})",
                        IsSelected = false
                    });
                }
            }
        }
    }

    private void AddRegistryKeyLeftover(
        RegistryHiveType hive,
        RegistryViewType view,
        string subPath,
        ConfidenceLevel confidence,
        string reason,
        Action<LeftoverItem> add)
    {
        var snap = _registry.CaptureKeyTree(hive, view, subPath, maxDepth: 2);
        add(new LeftoverItem
        {
            Id = $"REGKEY:{hive}:{view}:{subPath}",
            Category = LeftoverCategory.RegistryKey,
            Path = subPath,
            RegistryHive = hive,
            RegistryView = view,
            Confidence = confidence,
            Reason = reason,
            PreviewText = snap is not null ? RegFileSerializer.Serialize([snap]) : $"{RegistryKeySnapshot.HivePrefix(hive)}\\{subPath}",
            IsSelected = confidence == ConfidenceLevel.High
        });
    }

    private bool IsCandidateSafe(LeftoverItem item) => item.Category switch
    {
        LeftoverCategory.File or LeftoverCategory.Directory or LeftoverCategory.Shortcut =>
            _whitelist.ValidateFileSystemPath(item.Path).IsAllowed,
        LeftoverCategory.RegistryKey =>
            item.RegistryHive is not null &&
            _whitelist.ValidateRegistryKey(item.RegistryHive.Value, item.Path, isValueDeletion: false).IsAllowed,
        LeftoverCategory.RegistryValue =>
            item.RegistryHive is not null &&
            _whitelist.ValidateRegistryKey(item.RegistryHive.Value, item.Path, isValueDeletion: true).IsAllowed,
        LeftoverCategory.WindowsService =>
            _whitelist.ValidateServiceName(item.Path).IsAllowed,
        LeftoverCategory.ScheduledTask =>
            _whitelist.ValidateScheduledTaskPath(item.Path).IsAllowed,
        _ => false
    };

    public static IReadOnlyList<string> ExtractSearchTokens(InstalledProgram program)
    {
        var tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void CollectFrom(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return;
            }

            var cleaned = NormalizeCompact(text);
            if (cleaned.Length >= 4 && !IgnoredGenericTokens.Contains(cleaned))
            {
                tokens.Add(cleaned);
            }

            var words = text.Split(TokenSeparators, StringSplitOptions.RemoveEmptyEntries);
            foreach (var word in words)
            {
                var trimmed = word.Trim();
                if (trimmed.Length >= 4 &&
                    !trimmed.All(char.IsDigit) &&
                    !IgnoredGenericTokens.Contains(trimmed))
                {
                    tokens.Add(trimmed);
                }
            }
        }

        CollectFrom(program.DisplayName);
        if (!string.IsNullOrWhiteSpace(program.ProductCode))
        {
            tokens.Add(program.ProductCode);
        }

        return tokens.ToList();
    }

    private static bool MatchesExactProgramName(string candidateName, string targetName)
    {
        if (string.IsNullOrWhiteSpace(candidateName) || string.IsNullOrWhiteSpace(targetName))
        {
            return false;
        }

        return NormalizeCompact(candidateName).Equals(NormalizeCompact(targetName), StringComparison.OrdinalIgnoreCase);
    }

    private static bool MatchesAnyToken(string candidateName, IReadOnlyList<string> tokens)
    {
        if (string.IsNullOrWhiteSpace(candidateName) || tokens.Count == 0)
        {
            return false;
        }

        var compactCandidate = NormalizeCompact(candidateName);
        return tokens.Any(t =>
            t.Length >= 4 &&
            compactCandidate.Contains(NormalizeCompact(t), StringComparison.OrdinalIgnoreCase));
    }

    private static string NormalizeCompact(string value) =>
        new(value.Where(char.IsLetterOrDigit).ToArray());

    private static string ExtractFolderName(string path)
    {
        var trimmed = path.TrimEnd('\\');
        var idx = trimmed.LastIndexOf('\\');
        return idx >= 0 ? trimmed[(idx + 1)..] : trimmed;
    }

    private static string ExtractFileNameWithoutExtension(string path)
    {
        var name = ExtractFolderName(path);
        var dot = name.LastIndexOf('.');
        return dot > 0 ? name[..dot] : name;
    }

    private static string FormatSize(long bytes)
    {
        if (bytes >= 1_048_576)
        {
            return $"{bytes / 1_048_576.0:F2} MB";
        }

        if (bytes >= 1024)
        {
            return $"{bytes / 1024.0:F1} KB";
        }

        return $"{bytes} B";
    }
}
