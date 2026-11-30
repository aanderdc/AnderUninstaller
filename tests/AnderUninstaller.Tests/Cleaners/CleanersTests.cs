using AnderUninstaller.Core.Abstractions;
using AnderUninstaller.Core.Cleaners;
using AnderUninstaller.Core.Models;
using AnderUninstaller.Core.Security;
using AnderUninstaller.Core.Services;
using AnderUninstaller.Tests.Fakes;
using NSubstitute;
using Xunit;

namespace AnderUninstaller.Tests.Cleaners;

public sealed class CleanersTests
{
    private readonly InMemoryFileSystemProvider _fs = new();
    private readonly InMemoryRegistryProvider _reg = new();
    private readonly FakeEnvironmentProvider _env = new();
    private readonly SafetyWhitelistGuard _guard = new();
    private readonly FakeAppLogger _logger = new();
    private readonly BackupManager _backup;

    public CleanersTests()
    {
        _backup = new BackupManager(_fs, _reg, _env, _guard, _logger);
    }

    [Fact]
    public async Task AutorunManager_ListsAndDisablesRegistryStartupAndTask()
    {
        _reg.SetValue(RegistryHiveType.CurrentUser, RegistryViewType.Registry64, AutorunManagerService.RunSubKey, new("CloudSync", RegistryValueKindType.RegSz, @"C:\Program Files\CloudSync\sync.exe"));
        _fs.AddShortcut($@"{_env.UserStartupDirectory}\ChatApp.lnk", @"C:\Program Files\ChatApp\chat.exe");

        var services = Substitute.For<IServiceControllerProvider>();
        services.GetServices().Returns(
        [
            new WindowsServiceInfo("AcmeSyncSvc", "Acme Sync Service", @"C:\Program Files\Acme\svc.exe", "Running", "Automatic"),
            new WindowsServiceInfo("WinDefend", "Windows Defender", @"C:\Windows\System32\defend.exe", "Running", "Automatic")
        ]);

        var tasks = Substitute.For<IScheduledTaskProvider>();
        tasks.GetTasksAsync(Arg.Any<CancellationToken>()).Returns(
        [
            new ScheduledTaskInfo(@"\Acme\DailyCheck", "DailyCheck", @"C:\Program Files\Acme\check.exe", "", true)
        ]);
        tasks.DisableTaskAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(true);

        var manager = new AutorunManagerService(_reg, _fs, services, tasks, _env, _backup, _guard, _logger);
        var entries = await manager.GetAutorunEntriesAsync();

        Assert.Equal(4, entries.Count);
        Assert.DoesNotContain(entries, e => e.Location == "WinDefend");

        var regEntry = Assert.Single(entries, e => e.Name == "CloudSync");
        var res = await manager.DisableOrRemoveAsync(regEntry, dryRun: false);
        Assert.Equal(1, res.ItemsProcessed);
        Assert.NotNull(res.BackupId);
        Assert.Null(_reg.GetValue(RegistryHiveType.CurrentUser, RegistryViewType.Registry64, AutorunManagerService.RunSubKey, "CloudSync"));
    }

    [Fact]
    public async Task JunkFilesCleaner_ScansAndCleansUserTempAndDumps()
    {
        _fs.AddFile($@"{_env.TempDirectory}\installer_cache.tmp", "TEMP12345");
        _fs.AddFile($@"{_env.LocalAppDataDirectory}\CrashDumps\app.exe.dmp", "DUMP");

        var cleaner = new JunkFilesCleaner(_fs, _reg, _env, _backup, _guard, _logger);
        var scan = await cleaner.ScanAsync();

        Assert.Equal(2, scan.Items.Count);
        var clean = await cleaner.CleanAsync(scan.Items, dryRun: false);
        Assert.Equal(2, clean.ItemsProcessed);
        Assert.False(_fs.FileExists($@"{_env.TempDirectory}\installer_cache.tmp"));
    }

    [Fact]
    public async Task BrowserCleaner_RequiresExplicitConfirmationBeforeCleaning()
    {
        var chromeCache = $@"{_env.LocalAppDataDirectory}\Google\Chrome\User Data\Default\Cache\Cache_Data\f_0001";
        var edgeHistory = $@"{_env.LocalAppDataDirectory}\Microsoft\Edge\User Data\Default\History";
        var ffCookies = $@"{_env.RoamingAppDataDirectory}\Mozilla\Firefox\Profiles\abc.default\cookies.sqlite";

        _fs.AddFile(chromeCache, "CACHE");
        _fs.AddFile(edgeHistory, "HISTORY");
        _fs.AddFile(ffCookies, "COOKIES");

        var cleaner = new BrowserCleaner(_fs, _reg, _env, _backup, _guard, _logger);
        var scan = await cleaner.ScanAsync();
        Assert.Equal(3, scan.Items.Count);

        foreach (var item in scan.Items)
        {
            item.IsSelected = true;
        }

        // Without confirmation -> must refuse
        var denied = await cleaner.CleanAsync(scan.Items, dryRun: false, userConfirmed: false);
        Assert.Equal(0, denied.ItemsProcessed);
        Assert.NotEmpty(denied.Errors);
        Assert.True(_fs.FileExists(chromeCache));

        // With confirmation -> cleans and creates backup
        var confirmed = await cleaner.CleanAsync(scan.Items, dryRun: false, userConfirmed: true);
        Assert.Equal(3, confirmed.ItemsProcessed);
        Assert.NotNull(confirmed.BackupId);
        Assert.False(_fs.FileExists(chromeCache));
    }

    [Fact]
    public async Task OfficeWindowsAndUsageTraceCleaners_ScanAndCleanSafely()
    {
        // Office
        _reg.SetValue(RegistryHiveType.CurrentUser, RegistryViewType.Registry64, @"SOFTWARE\Microsoft\Office\16.0\Word\File MRU", new("Item 1", RegistryValueKindType.RegSz, "doc.docx"));
        _fs.AddFile($@"{_env.LocalAppDataDirectory}\Microsoft\Office\UnsavedFiles\draft.asd", "ASD");

        var office = new OfficeCleaner(_fs, _reg, _env, _backup, _guard, _logger);
        var officeScan = await office.ScanAsync();
        Assert.Equal(2, officeScan.Items.Count);
        var officeRes = await office.CleanAsync(officeScan.Items, dryRun: false);
        Assert.Equal(2, officeRes.ItemsProcessed);

        // Windows cleaner
        _fs.AddFile($@"{_env.WindowsDirectory}\Temp\win_stale.tmp", "WINTEMP");
        _fs.AddFile($@"{_env.WindowsDirectory}\SoftwareDistribution\Download\patch.cab", "PATCH");

        var win = new WindowsCleaner(_fs, _reg, _env, _backup, _guard, _logger);
        var winScan = await win.ScanAsync();
        Assert.Equal(3, winScan.Items.Count); // 2 files + recycle bin
        foreach (var item in winScan.Items)
        {
            item.IsSelected = true;
        }

        var winRes = await win.CleanAsync(winScan.Items, dryRun: false);
        Assert.Equal(3, winRes.ItemsProcessed);
        Assert.True(_fs.RecycleBinEmptied);
        Assert.False(_fs.FileExists($@"{_env.WindowsDirectory}\Temp\win_stale.tmp"));

        // Usage traces
        _fs.AddFile($@"{_env.RoamingAppDataDirectory}\Microsoft\Windows\Recent\secret.lnk", "LNK");
        _reg.SetValue(RegistryHiveType.CurrentUser, RegistryViewType.Registry64, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\RunMRU", new("a", RegistryValueKindType.RegSz, "cmd"));

        var traces = new UsageTraceCleaner(_fs, _reg, _env, _backup, _guard, _logger);
        var traceScan = await traces.ScanAsync();
        Assert.Equal(2, traceScan.Items.Count);
        var traceRes = await traces.CleanAsync(traceScan.Items, dryRun: false);
        Assert.Equal(2, traceRes.ItemsProcessed);
    }

    [Fact]
    public void WindowsQuickToolsCatalog_LaunchesKnownToolsAndRejectsUnknown()
    {
        var proc = Substitute.For<IProcessProvider>();
        var catalog = new WindowsQuickToolsCatalog(proc);

        Assert.True(WindowsQuickToolsCatalog.GetTools().Count >= 10);
        catalog.Launch("services");
        proc.Received(1).StartDetached("services.msc", string.Empty, true);

        Assert.Throws<ArgumentException>(() => catalog.Launch("nonexistent_tool"));
    }
}
