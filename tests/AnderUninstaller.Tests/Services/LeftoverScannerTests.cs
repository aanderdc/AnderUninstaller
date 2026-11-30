using AnderUninstaller.Core.Abstractions;
using AnderUninstaller.Core.Models;
using AnderUninstaller.Core.Security;
using AnderUninstaller.Core.Services;
using AnderUninstaller.Tests.Fakes;
using NSubstitute;
using Xunit;

namespace AnderUninstaller.Tests.Services;

public sealed class LeftoverScannerTests
{
    [Fact]
    public async Task ScanAsync_RespectsSafeModerateAdvancedModesAndEnforcesWhitelist()
    {
        var reg = new InMemoryRegistryProvider();
        var fs = new InMemoryFileSystemProvider();
        var env = new FakeEnvironmentProvider();
        var guard = new SafetyWhitelistGuard();

        var services = Substitute.For<IServiceControllerProvider>();
        services.GetServices().Returns(
        [
            new WindowsServiceInfo("PhotonicUpdater", "Photonic Studio Updater", @"C:\Program Files\PhotonicStudio\updater.exe", "Stopped", "Automatic"),
            new WindowsServiceInfo("WinDefend", "Windows Defender", @"C:\Program Files\PhotonicStudio\fake.exe", "Running", "Automatic")
        ]);

        var tasks = Substitute.For<IScheduledTaskProvider>();
        tasks.GetTasksAsync(Arg.Any<CancellationToken>()).Returns(
        [
            new ScheduledTaskInfo(@"\Photonic\AutoCheck", "AutoCheck", @"C:\Program Files\PhotonicStudio\check.exe", "--quiet", true),
            new ScheduledTaskInfo(@"\Microsoft\Windows\SystemCheck", "SystemCheck", @"C:\Program Files\PhotonicStudio\sys.exe", "", true)
        ]);

        // Seed files, shortcuts, registry keys
        fs.AddFile(@"C:\Program Files\PhotonicStudio\app.exe", "BINARY");
        fs.AddFile(@"C:\Users\Ander\AppData\Local\PhotonicStudio\cache.dat", "CACHE");
        fs.AddShortcut(@"C:\Users\Ander\Desktop\Photonic Studio.lnk", @"C:\Program Files\PhotonicStudio\app.exe");
        fs.AddFile(@"C:\Program Files (x86)\PhotonicHelper\helper.dll", "DLL");

        const string uninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PhotonicStudio";
        reg.SetValue(RegistryHiveType.LocalMachine, RegistryViewType.Registry64, uninstallKey, new("DisplayName", RegistryValueKindType.RegSz, "Photonic Studio"));
        reg.SetValue(RegistryHiveType.CurrentUser, RegistryViewType.Registry64, @"SOFTWARE\PhotonicStudio", new("Theme", RegistryValueKindType.RegSz, "Dark"));
        reg.SetValue(RegistryHiveType.CurrentUser, RegistryViewType.Registry64, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", new("PhotonicLaunch", RegistryValueKindType.RegSz, @"C:\Program Files\PhotonicStudio\app.exe"));

        var program = new InstalledProgram
        {
            Id = "test:photonic",
            DisplayName = "Photonic Studio",
            Publisher = "Photonic Corp",
            InstallLocation = @"C:\Program Files\PhotonicStudio",
            RegistryHive = RegistryHiveType.LocalMachine,
            RegistryView = RegistryViewType.Registry64,
            RegistryKeyPath = uninstallKey
        };

        var scanner = new LeftoverScanner(reg, fs, services, tasks, env, guard);

        var safeItems = await scanner.ScanAsync(program, ScanMode.Safe);
        Assert.Contains(safeItems, i => i.Category == LeftoverCategory.Directory && i.Path == @"C:\Program Files\PhotonicStudio");
        Assert.Contains(safeItems, i => i.Category == LeftoverCategory.RegistryKey && i.Path == uninstallKey);
        Assert.Contains(safeItems, i => i.Category == LeftoverCategory.Shortcut);
        Assert.DoesNotContain(safeItems, i => i.Category == LeftoverCategory.WindowsService);

        var moderateItems = await scanner.ScanAsync(program, ScanMode.Moderate);
        Assert.True(moderateItems.Count > safeItems.Count);
        Assert.Contains(moderateItems, i => i.Path == @"C:\Users\Ander\AppData\Local\PhotonicStudio");
        Assert.Contains(moderateItems, i => i.Category == LeftoverCategory.WindowsService && i.Path == "PhotonicUpdater");
        Assert.Contains(moderateItems, i => i.Category == LeftoverCategory.ScheduledTask && i.Path == @"\Photonic\AutoCheck");
        // Protected service & Windows task must NEVER appear
        Assert.DoesNotContain(moderateItems, i => i.Path == "WinDefend");
        Assert.DoesNotContain(moderateItems, i => i.Path.StartsWith(@"\Microsoft\Windows\", StringComparison.OrdinalIgnoreCase));

        var advancedItems = await scanner.ScanAsync(program, ScanMode.Advanced);
        Assert.True(advancedItems.Count > moderateItems.Count);
        Assert.Contains(advancedItems, i => i.Category == LeftoverCategory.RegistryValue && i.ValueName == "PhotonicLaunch");
        Assert.Contains(advancedItems, i => i.Path == @"C:\Program Files (x86)\PhotonicHelper");
    }
}
