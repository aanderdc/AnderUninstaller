using AnderUninstaller.Core.Models;
using AnderUninstaller.Core.Services;
using AnderUninstaller.Tests.Fakes;
using Xunit;

namespace AnderUninstaller.Tests.Services;

public sealed class UninstallRegistryParserTests
{
    [Fact]
    public void LoadInstalledPrograms_Reads64And32BitHklmAndHkcuAndSkipsSystemComponents()
    {
        var registry = new InMemoryRegistryProvider();

        // HKLM 64-bit program
        var key64 = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\AcmeEditor";
        registry.SetValue(RegistryHiveType.LocalMachine, RegistryViewType.Registry64, key64, new("DisplayName", RegistryValueKindType.RegSz, "Acme Code Editor"));
        registry.SetValue(RegistryHiveType.LocalMachine, RegistryViewType.Registry64, key64, new("DisplayVersion", RegistryValueKindType.RegSz, "2.4.1"));
        registry.SetValue(RegistryHiveType.LocalMachine, RegistryViewType.Registry64, key64, new("Publisher", RegistryValueKindType.RegSz, "Acme Labs"));
        registry.SetValue(RegistryHiveType.LocalMachine, RegistryViewType.Registry64, key64, new("EstimatedSize", RegistryValueKindType.RegDWord, 51200));
        registry.SetValue(RegistryHiveType.LocalMachine, RegistryViewType.Registry64, key64, new("InstallDate", RegistryValueKindType.RegSz, "20260415"));
        registry.SetValue(RegistryHiveType.LocalMachine, RegistryViewType.Registry64, key64, new("InstallLocation", RegistryValueKindType.RegSz, @"C:\Program Files\AcmeEditor"));
        registry.SetValue(RegistryHiveType.LocalMachine, RegistryViewType.Registry64, key64, new("UninstallString", RegistryValueKindType.RegSz, "\"C:\\Program Files\\AcmeEditor\\unins000.exe\" /SILENT"));

        // HKLM 32-bit MSI program
        var key32 = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{11111111-2222-3333-4444-555555555555}";
        registry.SetValue(RegistryHiveType.LocalMachine, RegistryViewType.Registry32, key32, new("DisplayName", RegistryValueKindType.RegSz, "Legacy Tool 32"));
        registry.SetValue(RegistryHiveType.LocalMachine, RegistryViewType.Registry32, key32, new("UninstallString", RegistryValueKindType.RegSz, "MsiExec.exe /I{11111111-2222-3333-4444-555555555555}"));
        registry.SetValue(RegistryHiveType.LocalMachine, RegistryViewType.Registry32, key32, new("DisplayIcon", RegistryValueKindType.RegSz, @"C:\Program Files (x86)\LegacyTool\app.exe,0"));

        // HKCU user program
        var keyUser = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\UserNotes";
        registry.SetValue(RegistryHiveType.CurrentUser, RegistryViewType.Registry64, keyUser, new("DisplayName", RegistryValueKindType.RegSz, "User Notes"));
        registry.SetValue(RegistryHiveType.CurrentUser, RegistryViewType.Registry64, keyUser, new("UninstallString", RegistryValueKindType.RegSz, @"C:\Users\Ander\AppData\Local\UserNotes\uninst.exe"));

        // Hidden SystemComponent (should be filtered out by default)
        var sysKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\HiddenRuntime";
        registry.SetValue(RegistryHiveType.LocalMachine, RegistryViewType.Registry64, sysKey, new("DisplayName", RegistryValueKindType.RegSz, "Hidden Runtime"));
        registry.SetValue(RegistryHiveType.LocalMachine, RegistryViewType.Registry64, sysKey, new("SystemComponent", RegistryValueKindType.RegDWord, 1));
        registry.SetValue(RegistryHiveType.LocalMachine, RegistryViewType.Registry64, sysKey, new("UninstallString", RegistryValueKindType.RegSz, "msiexec /x {00000000-0000-0000-0000-000000000000}"));

        var parser = new UninstallRegistryParser(registry);
        var programs = parser.LoadInstalledPrograms(includeSystemComponents: false);

        Assert.Equal(3, programs.Count);
        var acme = Assert.Single(programs, p => p.DisplayName == "Acme Code Editor");
        Assert.Equal("2.4.1", acme.Version);
        Assert.Equal("Acme Labs", acme.Publisher);
        Assert.Equal(51200L * 1024L, acme.EstimatedSizeBytes);
        Assert.Equal(new DateTime(2026, 4, 15), acme.InstallDate);
        Assert.Equal(ProgramSource.RegistryMachine64, acme.Source);

        var legacy = Assert.Single(programs, p => p.DisplayName == "Legacy Tool 32");
        Assert.Equal(@"{11111111-2222-3333-4444-555555555555}", legacy.ProductCode);
        Assert.Equal(@"C:\Program Files (x86)\LegacyTool", legacy.InstallLocation);
        Assert.Equal(ProgramSource.RegistryMachine32, legacy.Source);

        var allIncludingSystem = parser.LoadInstalledPrograms(includeSystemComponents: true);
        Assert.Equal(4, allIncludingSystem.Count);
    }

    [Theory]
    [InlineData("\"C:\\Program Files\\My App\\unins000.exe\" /VERYSILENT", @"C:\Program Files\My App\unins000.exe", "/VERYSILENT", false)]
    [InlineData(@"C:\Program Files\My App\uninstall.exe /S", @"C:\Program Files\My App\uninstall.exe", "/S", false)]
    [InlineData("MsiExec.exe /I{AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE}", "msiexec.exe", "/X{AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE}", true)]
    [InlineData("msiexec /x {AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE} /qn", "msiexec.exe", "/X{AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE} /qn /norestart", true)]
    public void ParseUninstallCommand_HandlesQuotedUnquotedAndMsiCommands(
        string raw,
        string expectedExe,
        string expectedArgs,
        bool expectedIsMsi)
    {
        var cmd = UninstallRegistryParser.ParseUninstallCommand(raw);
        Assert.NotNull(cmd);
        Assert.Equal(expectedExe, cmd!.Executable);
        Assert.Equal(expectedArgs, cmd.Arguments);
        Assert.Equal(expectedIsMsi, cmd.IsMsiExec);
    }

    [Fact]
    public void ParseInstallDate_ParsesCompactAndInvalidDates()
    {
        Assert.Equal(new DateTime(2025, 12, 31), UninstallRegistryParser.ParseInstallDate("20251231"));
        Assert.Null(UninstallRegistryParser.ParseInstallDate("not-a-date"));
        Assert.Null(UninstallRegistryParser.ParseInstallDate(null));
    }
}
