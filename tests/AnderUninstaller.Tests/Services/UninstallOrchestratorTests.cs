using AnderUninstaller.Core.Abstractions;
using AnderUninstaller.Core.Models;
using AnderUninstaller.Core.Security;
using AnderUninstaller.Core.Services;
using AnderUninstaller.Tests.Fakes;
using NSubstitute;
using Xunit;

namespace AnderUninstaller.Tests.Services;

public sealed class UninstallOrchestratorTests
{
    [Fact]
    public async Task FullFourStepUninstall_CreatesRestorePointBackupRunsNativeAndDeletesOnlySelected()
    {
        var reg = new InMemoryRegistryProvider();
        var fs = new InMemoryFileSystemProvider();
        var env = new FakeEnvironmentProvider();
        var guard = new SafetyWhitelistGuard();
        var logger = new FakeAppLogger();

        var proc = Substitute.For<IProcessProvider>();
        proc.RunAndWaitAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(new ProcessExecutionResult(0, string.Empty, string.Empty));

        var restore = Substitute.For<ISystemRestoreProvider>();
        restore.CreateRestorePointAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns((true, "OK"));

        var svc = Substitute.For<IServiceControllerProvider>();
        svc.GetServices().Returns([]);
        var tasks = Substitute.For<IScheduledTaskProvider>();
        tasks.GetTasksAsync(Arg.Any<CancellationToken>()).Returns([]);
        var store = Substitute.For<IStoreAppProvider>();

        const string uninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\DemoApp";
        reg.SetValue(RegistryHiveType.LocalMachine, RegistryViewType.Registry64, uninstallKey, new("DisplayName", RegistryValueKindType.RegSz, "DemoApp"));
        fs.AddFile(@"C:\Program Files\DemoApp\demo.exe", "EXE");
        fs.AddFile(@"C:\Users\Ander\AppData\Local\DemoApp\user.cfg", "CFG");

        var program = new InstalledProgram
        {
            Id = "demo",
            DisplayName = "DemoApp",
            InstallLocation = @"C:\Program Files\DemoApp",
            UninstallString = "\"C:\\Program Files\\DemoApp\\uninst.exe\" /S",
            RegistryHive = RegistryHiveType.LocalMachine,
            RegistryView = RegistryViewType.Registry64,
            RegistryKeyPath = uninstallKey
        };

        var backupMgr = new BackupManager(fs, reg, env, guard, logger);
        var scanner = new LeftoverScanner(reg, fs, svc, tasks, env, guard);
        var orchestrator = new UninstallOrchestrator(reg, fs, proc, restore, svc, tasks, store, backupMgr, scanner, guard, logger);

        var prep = await orchestrator.PrepareAndRunUninstallAsync(program, new UninstallOptions
        {
            ScanMode = ScanMode.Moderate,
            CreateRestorePoint = true,
            CreateRegistryBackup = true,
            DryRun = false
        });

        Assert.True(prep.Success);
        Assert.True(prep.RestorePointCreated);
        Assert.NotNull(prep.RegistryBackupId);
        Assert.Equal(0, prep.NativeUninstallerExitCode);
        Assert.True(prep.DiscoveredLeftovers.Count >= 3);

        // Deselect the AppData folder so it must NOT be deleted
        foreach (var item in prep.DiscoveredLeftovers)
        {
            item.IsSelected = !item.Path.Contains("AppData", StringComparison.OrdinalIgnoreCase);
        }

        var deletion = await orchestrator.DeleteSelectedLeftoversAsync("DemoApp", prep.DiscoveredLeftovers, dryRun: false);
        Assert.Equal(0, deletion.FailedCount);
        Assert.False(fs.DirectoryExists(@"C:\Program Files\DemoApp"));
        Assert.False(reg.KeyExists(RegistryHiveType.LocalMachine, RegistryViewType.Registry64, uninstallKey));
        // Unchecked item MUST still exist
        Assert.True(fs.FileExists(@"C:\Users\Ander\AppData\Local\DemoApp\user.cfg"));
        Assert.NotNull(deletion.BackupId);
    }

    [Fact]
    public async Task DryRunUninstall_DoesNotExecuteUninstallerOrDeleteAnything()
    {
        var reg = new InMemoryRegistryProvider();
        var fs = new InMemoryFileSystemProvider();
        var env = new FakeEnvironmentProvider();
        var guard = new SafetyWhitelistGuard();
        var logger = new FakeAppLogger();

        var proc = Substitute.For<IProcessProvider>();
        var restore = Substitute.For<ISystemRestoreProvider>();
        var svc = Substitute.For<IServiceControllerProvider>();
        svc.GetServices().Returns([]);
        var tasks = Substitute.For<IScheduledTaskProvider>();
        tasks.GetTasksAsync(Arg.Any<CancellationToken>()).Returns([]);
        var store = Substitute.For<IStoreAppProvider>();

        fs.AddFile(@"C:\Program Files\DryApp\app.exe", "APP");

        var backupMgr = new BackupManager(fs, reg, env, guard, logger);
        var scanner = new LeftoverScanner(reg, fs, svc, tasks, env, guard);
        var orchestrator = new UninstallOrchestrator(reg, fs, proc, restore, svc, tasks, store, backupMgr, scanner, guard, logger);

        var prep = await orchestrator.RunForcedUninstallScanAsync("DryApp", @"C:\Program Files\DryApp", ScanMode.Safe, dryRun: true);
        Assert.Single(prep.DiscoveredLeftovers);

        var summary = await orchestrator.DeleteSelectedLeftoversAsync("DryApp", prep.DiscoveredLeftovers, dryRun: true);
        Assert.True(summary.WasDryRun);
        Assert.Equal(1, summary.DeletedCount);
        Assert.Single(summary.PlannedActions);
        // Must still exist on disk!
        Assert.True(fs.FileExists(@"C:\Program Files\DryApp\app.exe"));
        await proc.DidNotReceive().RunAndWaitAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DeleteSelectedLeftovers_BlocksInjectedProtectedSystemItem()
    {
        var reg = new InMemoryRegistryProvider();
        var fs = new InMemoryFileSystemProvider();
        var env = new FakeEnvironmentProvider();
        var guard = new SafetyWhitelistGuard();
        var logger = new FakeAppLogger();

        var backupMgr = new BackupManager(fs, reg, env, guard, logger);
        var svc = Substitute.For<IServiceControllerProvider>();
        var tasks = Substitute.For<IScheduledTaskProvider>();
        var scanner = new LeftoverScanner(reg, fs, svc, tasks, env, guard);
        var orchestrator = new UninstallOrchestrator(
            reg, fs, Substitute.For<IProcessProvider>(), Substitute.For<ISystemRestoreProvider>(),
            svc, tasks, Substitute.For<IStoreAppProvider>(), backupMgr, scanner, guard, logger);

        fs.AddFile(@"C:\Windows\System32\kernel32.dll", "CRITICAL");

        var maliciousItem = new LeftoverItem
        {
            Id = "bad",
            Category = LeftoverCategory.File,
            Path = @"C:\Windows\System32\kernel32.dll",
            Confidence = ConfidenceLevel.High,
            Reason = "Injected test",
            IsSelected = true
        };

        var summary = await orchestrator.DeleteSelectedLeftoversAsync("Test", [maliciousItem], dryRun: false);
        Assert.Equal(0, summary.DeletedCount);
        Assert.Equal(1, summary.SkippedProtectedCount);
        Assert.True(fs.FileExists(@"C:\Windows\System32\kernel32.dll"));
    }
}
