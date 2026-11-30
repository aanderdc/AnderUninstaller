using AnderUninstaller.Core.Abstractions;
using AnderUninstaller.Core.Models;
using AnderUninstaller.Core.Security;
using AnderUninstaller.Core.Services;

namespace AnderUninstaller.Core.Cleaners;

/// <summary>
/// Tool #2: Junk Files Cleaner (temporary files, .tmp, .bak, .old, crash dumps, stale logs).
/// </summary>
public sealed class JunkFilesCleaner : CleanerModuleBase
{
    private static readonly string[] JunkPatterns = ["*.tmp", "*.bak", "*.old", "*.dmp", "*.chk", "*.gid"];

    public JunkFilesCleaner(
        IFileSystemProvider fileSystem,
        IRegistryProvider registry,
        IEnvironmentProvider environment,
        BackupManager backupManager,
        ISafetyWhitelistGuard whitelist,
        IAppLogger logger)
        : base(fileSystem, registry, environment, backupManager, whitelist, logger)
    {
    }

    public override CleanerToolKind ToolKind => CleanerToolKind.JunkFilesCleaner;

    public override Task<CleanerScanResult> ScanAsync(
        IProgress<OperationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var items = new List<CleanerItem>();
        var warnings = new List<string>();

        progress?.Report(new OperationProgress("JunkFiles", "Scanning user temporary files...", 25));
        CollectFilesFromDirectory(Environment.TempDirectory, "User Temp Files", "*", recursive: true, items, cancellationToken);

        progress?.Report(new OperationProgress("JunkFiles", "Scanning crash dumps and junk extensions...", 65));
        var crashDumps = Combine(Environment.LocalAppDataDirectory, "CrashDumps");
        CollectFilesFromDirectory(crashDumps, "Crash Dumps", "*.dmp", recursive: true, items, cancellationToken);

        foreach (var pattern in JunkPatterns)
        {
            CollectFilesFromDirectory(Environment.LocalAppDataDirectory, "Residual Junk Files", pattern, recursive: false, items, cancellationToken);
        }

        progress?.Report(new OperationProgress("JunkFiles", "Scan complete.", 100));
        var deduped = items.DistinctBy(i => i.TargetPath, StringComparer.OrdinalIgnoreCase).ToList();
        return Task.FromResult(new CleanerScanResult(ToolKind, deduped, deduped.Sum(i => i.SizeBytes), warnings));
    }
}

/// <summary>
/// Tool #3: Browser Cleaner (Chrome, Edge, Firefox: cache, cookies, history) — strictly requires explicit user confirmation.
/// </summary>
public sealed class BrowserCleaner : CleanerModuleBase
{
    public BrowserCleaner(
        IFileSystemProvider fileSystem,
        IRegistryProvider registry,
        IEnvironmentProvider environment,
        BackupManager backupManager,
        ISafetyWhitelistGuard whitelist,
        IAppLogger logger)
        : base(fileSystem, registry, environment, backupManager, whitelist, logger)
    {
    }

    public override CleanerToolKind ToolKind => CleanerToolKind.BrowserCleaner;
    public override bool RequiresExplicitConfirmation => true;

    public override Task<CleanerScanResult> ScanAsync(
        IProgress<OperationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var items = new List<CleanerItem>();
        var warnings = new List<string>();

        progress?.Report(new OperationProgress("Browsers", "Scanning Chrome artifacts...", 25));
        ScanChromiumBrowser("Google Chrome", Combine(Environment.LocalAppDataDirectory, @"Google\Chrome\User Data\Default"), items, cancellationToken);

        progress?.Report(new OperationProgress("Browsers", "Scanning Microsoft Edge artifacts...", 55));
        ScanChromiumBrowser("Microsoft Edge", Combine(Environment.LocalAppDataDirectory, @"Microsoft\Edge\User Data\Default"), items, cancellationToken);

        progress?.Report(new OperationProgress("Browsers", "Scanning Mozilla Firefox artifacts...", 85));
        ScanFirefox(items, cancellationToken);

        progress?.Report(new OperationProgress("Browsers", "Browser scan complete.", 100));
        return Task.FromResult(new CleanerScanResult(ToolKind, items, items.Sum(i => i.SizeBytes), warnings));
    }

    private void ScanChromiumBrowser(string browserName, string defaultProfileDir, List<CleanerItem> items, CancellationToken cancellationToken)
    {
        if (!FileSystem.DirectoryExists(defaultProfileDir))
        {
            return;
        }

        CollectFilesFromDirectory(Combine(defaultProfileDir, @"Cache\Cache_Data"), $"{browserName} - Cache", "*", true, items, cancellationToken, requiresExplicitConfirmation: true);
        CollectFilesFromDirectory(Combine(defaultProfileDir, "Code Cache"), $"{browserName} - Cache", "*", true, items, cancellationToken, requiresExplicitConfirmation: true);

        AddSingleBrowserFile(Combine(defaultProfileDir, "History"), $"{browserName} - History", "History DB", items);
        AddSingleBrowserFile(Combine(defaultProfileDir, @"Network\Cookies"), $"{browserName} - Cookies", "Cookies DB", items);
        AddSingleBrowserFile(Combine(defaultProfileDir, "Cookies"), $"{browserName} - Cookies", "Cookies DB", items);
    }

    private void ScanFirefox(List<CleanerItem> items, CancellationToken cancellationToken)
    {
        var profilesRoot = Combine(Environment.RoamingAppDataDirectory, @"Mozilla\Firefox\Profiles");
        if (FileSystem.DirectoryExists(profilesRoot))
        {
            foreach (var profile in FileSystem.EnumerateDirectories(profilesRoot))
            {
                cancellationToken.ThrowIfCancellationRequested();
                AddSingleBrowserFile(Combine(profile, "cookies.sqlite"), "Firefox - Cookies", "cookies.sqlite", items);
                AddSingleBrowserFile(Combine(profile, "places.sqlite"), "Firefox - History", "places.sqlite", items);
            }
        }

        var localProfiles = Combine(Environment.LocalAppDataDirectory, @"Mozilla\Firefox\Profiles");
        if (FileSystem.DirectoryExists(localProfiles))
        {
            foreach (var profile in FileSystem.EnumerateDirectories(localProfiles))
            {
                cancellationToken.ThrowIfCancellationRequested();
                CollectFilesFromDirectory(Combine(profile, "cache2"), "Firefox - Cache", "*", true, items, cancellationToken, requiresExplicitConfirmation: true);
            }
        }
    }

    private void AddSingleBrowserFile(string path, string category, string displayName, List<CleanerItem> items)
    {
        if (!FileSystem.FileExists(path) || !Whitelist.ValidateFileSystemPath(path).IsAllowed)
        {
            return;
        }

        items.Add(new CleanerItem
        {
            Id = $"{ToolKind}:{path}",
            Tool = ToolKind,
            Category = category,
            DisplayName = displayName,
            TargetPath = path,
            SizeBytes = FileSystem.GetFileSize(path),
            RequiresExplicitConfirmation = true,
            IsSelected = false
        });
    }
}

/// <summary>
/// Tool #4: Microsoft Office Cleaner (MRU registry entries and Office temp/unsaved files).
/// </summary>
public sealed class OfficeCleaner : CleanerModuleBase
{
    private static readonly string[] OfficeVersions = ["16.0", "15.0"];
    private static readonly string[] OfficeApps = ["Word", "Excel", "PowerPoint", "Access", "Publisher"];

    public OfficeCleaner(
        IFileSystemProvider fileSystem,
        IRegistryProvider registry,
        IEnvironmentProvider environment,
        BackupManager backupManager,
        ISafetyWhitelistGuard whitelist,
        IAppLogger logger)
        : base(fileSystem, registry, environment, backupManager, whitelist, logger)
    {
    }

    public override CleanerToolKind ToolKind => CleanerToolKind.MicrosoftOfficeCleaner;

    public override Task<CleanerScanResult> ScanAsync(
        IProgress<OperationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var items = new List<CleanerItem>();
        var warnings = new List<string>();

        progress?.Report(new OperationProgress("Office", "Scanning Office MRU registry keys...", 40));
        foreach (var ver in OfficeVersions)
        {
            foreach (var app in OfficeApps)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var mruKey = $@"SOFTWARE\Microsoft\Office\{ver}\{app}\File MRU";
                if (Registry.KeyExists(RegistryHiveType.CurrentUser, RegistryViewType.Registry64, mruKey))
                {
                    items.Add(new CleanerItem
                    {
                        Id = $"{ToolKind}:REG:{mruKey}",
                        Tool = ToolKind,
                        Category = $"Office {app} MRU",
                        DisplayName = $"{app} Recent Files ({ver})",
                        TargetPath = mruKey,
                        IsRegistryEntry = true,
                        RegistryHive = RegistryHiveType.CurrentUser,
                        RegistryView = RegistryViewType.Registry64,
                        IsSelected = true
                    });
                }
            }
        }

        progress?.Report(new OperationProgress("Office", "Scanning Office temporary files...", 80));
        var unsavedDir = Combine(Environment.LocalAppDataDirectory, @"Microsoft\Office\UnsavedFiles");
        CollectFilesFromDirectory(unsavedDir, "Office Unsaved Temp", "*", true, items, cancellationToken);
        var officeCacheDir = Combine(Environment.LocalAppDataDirectory, @"Microsoft\Office\16.0\OfficeFileCache");
        CollectFilesFromDirectory(officeCacheDir, "Office File Cache", "*", true, items, cancellationToken);

        progress?.Report(new OperationProgress("Office", "Office scan complete.", 100));
        return Task.FromResult(new CleanerScanResult(ToolKind, items, items.Sum(i => i.SizeBytes), warnings));
    }
}

/// <summary>
/// Tool #5: Windows Cleaner (Windows Temp, CBS Logs, Windows Update download cache, Recycle Bin).
/// </summary>
public sealed class WindowsCleaner : CleanerModuleBase
{
    public WindowsCleaner(
        IFileSystemProvider fileSystem,
        IRegistryProvider registry,
        IEnvironmentProvider environment,
        BackupManager backupManager,
        ISafetyWhitelistGuard whitelist,
        IAppLogger logger)
        : base(fileSystem, registry, environment, backupManager, whitelist, logger)
    {
    }

    public override CleanerToolKind ToolKind => CleanerToolKind.WindowsCleaner;
    protected override bool AllowWindowsMaintenanceSubpaths => true;

    public override Task<CleanerScanResult> ScanAsync(
        IProgress<OperationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var items = new List<CleanerItem>();
        var warnings = new List<string>();

        progress?.Report(new OperationProgress("Windows", "Scanning Windows Temp and logs...", 35));
        CollectFilesFromDirectory(Combine(Environment.WindowsDirectory, "Temp"), "Windows Temp", "*", true, items, cancellationToken);
        CollectFilesFromDirectory(Combine(Environment.WindowsDirectory, @"Logs\CBS"), "Windows CBS Logs", "*.log", false, items, cancellationToken);

        progress?.Report(new OperationProgress("Windows", "Scanning Windows Update cache...", 75));
        CollectFilesFromDirectory(Combine(Environment.WindowsDirectory, @"SoftwareDistribution\Download"), "Windows Update Cache", "*", true, items, cancellationToken);

        items.Add(new CleanerItem
        {
            Id = $"{ToolKind}:RECYCLE_BIN",
            Tool = ToolKind,
            Category = "Recycle Bin",
            DisplayName = "Empty Windows Recycle Bin",
            TargetPath = "SPECIAL:RECYCLE_BIN",
            SizeBytes = 0,
            IsSelected = false
        });

        progress?.Report(new OperationProgress("Windows", "Windows scan complete.", 100));
        return Task.FromResult(new CleanerScanResult(ToolKind, items, items.Sum(i => i.SizeBytes), warnings));
    }
}

/// <summary>
/// Tool #6: Usage Trace Cleaner (Recent items, Jump Lists, Explorer RunMRU / TypedPaths).
/// </summary>
public sealed class UsageTraceCleaner : CleanerModuleBase
{
    private static readonly string[] ExplorerMruKeys =
    [
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\RunMRU",
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\TypedPaths",
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\RecentDocs"
    ];

    public UsageTraceCleaner(
        IFileSystemProvider fileSystem,
        IRegistryProvider registry,
        IEnvironmentProvider environment,
        BackupManager backupManager,
        ISafetyWhitelistGuard whitelist,
        IAppLogger logger)
        : base(fileSystem, registry, environment, backupManager, whitelist, logger)
    {
    }

    public override CleanerToolKind ToolKind => CleanerToolKind.UsageTraceCleaner;

    public override Task<CleanerScanResult> ScanAsync(
        IProgress<OperationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var items = new List<CleanerItem>();
        var warnings = new List<string>();

        progress?.Report(new OperationProgress("Traces", "Scanning Recent items and Jump Lists...", 45));
        var recentDir = Combine(Environment.RoamingAppDataDirectory, @"Microsoft\Windows\Recent");
        CollectFilesFromDirectory(recentDir, "Recent Documents", "*.lnk", false, items, cancellationToken);
        CollectFilesFromDirectory(Combine(recentDir, "AutomaticDestinations"), "Jump Lists (Automatic)", "*", false, items, cancellationToken);
        CollectFilesFromDirectory(Combine(recentDir, "CustomDestinations"), "Jump Lists (Custom)", "*", false, items, cancellationToken);

        progress?.Report(new OperationProgress("Traces", "Scanning Explorer MRU registry keys...", 85));
        foreach (var mruKey in ExplorerMruKeys)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Registry.KeyExists(RegistryHiveType.CurrentUser, RegistryViewType.Registry64, mruKey))
            {
                items.Add(new CleanerItem
                {
                    Id = $"{ToolKind}:REG:{mruKey}",
                    Tool = ToolKind,
                    Category = "Explorer History (MRU)",
                    DisplayName = mruKey[(mruKey.LastIndexOf('\\') + 1)..],
                    TargetPath = mruKey,
                    IsRegistryEntry = true,
                    RegistryHive = RegistryHiveType.CurrentUser,
                    RegistryView = RegistryViewType.Registry64,
                    IsSelected = true
                });
            }
        }

        progress?.Report(new OperationProgress("Traces", "Trace scan complete.", 100));
        return Task.FromResult(new CleanerScanResult(ToolKind, items, items.Sum(i => i.SizeBytes), warnings));
    }
}
