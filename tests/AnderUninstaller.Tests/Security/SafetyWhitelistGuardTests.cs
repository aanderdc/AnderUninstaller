using AnderUninstaller.Core.Models;
using AnderUninstaller.Core.Security;
using Xunit;

namespace AnderUninstaller.Tests.Security;

public sealed class SafetyWhitelistGuardTests
{
    private readonly SafetyWhitelistGuard _guard = new();

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(@"C:\")]
    [InlineData(@"D:\")]
    [InlineData(@"\\server\share")]
    [InlineData(@"C:\Windows")]
    [InlineData(@"C:\Windows\System32")]
    [InlineData(@"C:\Windows\System32\kernel32.dll")]
    [InlineData(@"C:\Windows\SysWOW64\cmd.exe")]
    [InlineData(@"C:\Windows\WinSxS\something")]
    [InlineData(@"C:\Program Files")]
    [InlineData(@"C:\Program Files (x86)")]
    [InlineData(@"C:\Program Files\Windows Defender\MsMpEng.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\App1")]
    [InlineData(@"C:\Program Files\Common Files\Microsoft Shared\ink")]
    [InlineData(@"C:\Program Files\Microsoft\EdgeCore")]
    [InlineData(@"C:\ProgramData")]
    [InlineData(@"C:\Users")]
    [InlineData(@"C:\Users\Ander")]
    [InlineData(@"C:\Users\Ander\AppData")]
    [InlineData(@"C:\Users\Ander\AppData\Local")]
    [InlineData(@"C:\Users\Ander\AppData\Roaming")]
    [InlineData(@"C:\Users\Ander\AppData\Local\Microsoft\Windows")]
    [InlineData(@"C:\Program Files\MyApp\..\..\Windows\System32\drivers")]
    [InlineData(@"C:\Custom\explorer.exe")]
    [InlineData(@"C:\bootmgr")]
    public void ValidateFileSystemPath_BlocksCriticalSystemPaths(string path)
    {
        var result = _guard.ValidateFileSystemPath(path);
        Assert.False(result.IsAllowed, $"Expected path '{path}' to be blocked.");
        Assert.NotEmpty(result.Reason);
    }

    [Theory]
    [InlineData(@"C:\Program Files\AcmeApp")]
    [InlineData(@"C:\Program Files\AcmeApp\uninstall.dat")]
    [InlineData(@"C:\Users\Ander\AppData\Local\AcmeApp\cache.db")]
    [InlineData(@"C:\Users\Ander\AppData\Roaming\AcmeVendor\AcmeApp")]
    [InlineData(@"C:\ProgramData\AcmeVendor\config.json")]
    [InlineData(@"C:\Users\Ander\AppData\Local\Temp\stale_installer.tmp")]
    public void ValidateFileSystemPath_AllowsSafeApplicationPaths(string path)
    {
        var result = _guard.ValidateFileSystemPath(path);
        Assert.True(result.IsAllowed, $"Expected path '{path}' to be allowed, got: {result.Reason}");
    }

    [Fact]
    public void ValidateFileSystemPath_WindowsTempContentsAllowedOnlyWhenMaintenanceFlagSet()
    {
        const string tempFile = @"C:\Windows\Temp\old_log.tmp";
        Assert.False(_guard.ValidateFileSystemPath(tempFile, allowWindowsMaintenanceSubpaths: false).IsAllowed);
        Assert.True(_guard.ValidateFileSystemPath(tempFile, allowWindowsMaintenanceSubpaths: true).IsAllowed);

        // The Windows\Temp directory itself must remain blocked even with the flag
        Assert.False(_guard.ValidateFileSystemPath(@"C:\Windows\Temp", allowWindowsMaintenanceSubpaths: true).IsAllowed);
        // System32 remains blocked even with the flag
        Assert.False(_guard.ValidateFileSystemPath(@"C:\Windows\System32\test.tmp", allowWindowsMaintenanceSubpaths: true).IsAllowed);
    }

    [Theory]
    [InlineData(RegistryHiveType.LocalMachine, "")]
    [InlineData(RegistryHiveType.LocalMachine, @"SOFTWARE")]
    [InlineData(RegistryHiveType.LocalMachine, @"SOFTWARE\Microsoft")]
    [InlineData(RegistryHiveType.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall")]
    [InlineData(RegistryHiveType.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall")]
    [InlineData(RegistryHiveType.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager")]
    [InlineData(RegistryHiveType.LocalMachine, @"SAM\Domains")]
    [InlineData(RegistryHiveType.LocalMachine, @"SECURITY\Policy")]
    [InlineData(RegistryHiveType.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon")]
    [InlineData(RegistryHiveType.LocalMachine, @"SOFTWARE\Microsoft\Windows Defender\Exclusions")]
    [InlineData(RegistryHiveType.LocalMachine, @"SYSTEM\CurrentControlSet\Services")]
    [InlineData(RegistryHiveType.LocalMachine, @"SYSTEM\CurrentControlSet\Services\WinDefend")]
    [InlineData(RegistryHiveType.CurrentUser, @"SOFTWARE")]
    [InlineData(RegistryHiveType.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run")]
    public void ValidateRegistryKey_BlocksCriticalRegistryKeys(RegistryHiveType hive, string subKey)
    {
        var result = _guard.ValidateRegistryKey(hive, subKey);
        Assert.False(result.IsAllowed, $"Expected key '{hive}\\{subKey}' to be blocked.");
    }

    [Theory]
    [InlineData(RegistryHiveType.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\AcmeApp")]
    [InlineData(RegistryHiveType.LocalMachine, @"SOFTWARE\AcmeVendor\AcmeApp")]
    [InlineData(RegistryHiveType.CurrentUser, @"SOFTWARE\AcmeVendor\AcmeApp")]
    [InlineData(RegistryHiveType.LocalMachine, @"SYSTEM\CurrentControlSet\Services\AcmeUpdaterSvc")]
    public void ValidateRegistryKey_AllowsThirdPartyApplicationKeys(RegistryHiveType hive, string subKey)
    {
        var result = _guard.ValidateRegistryKey(hive, subKey);
        Assert.True(result.IsAllowed, $"Expected key '{hive}\\{subKey}' to be allowed, got: {result.Reason}");
    }

    [Fact]
    public void ValidateRegistryKey_AllowsValueDeletionInRunKeyButBlocksKeyDeletion()
    {
        const string runKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
        Assert.False(_guard.ValidateRegistryKey(RegistryHiveType.CurrentUser, runKey, isValueDeletion: false).IsAllowed);
        Assert.True(_guard.ValidateRegistryKey(RegistryHiveType.CurrentUser, runKey, isValueDeletion: true).IsAllowed);
    }

    [Theory]
    [InlineData("WinDefend", false)]
    [InlineData("RpcSs", false)]
    [InlineData("wuauserv", false)]
    [InlineData("AcmeUpdaterSvc", true)]
    public void ValidateServiceName_ProtectsCoreServices(string serviceName, bool expectedAllowed)
    {
        Assert.Equal(expectedAllowed, _guard.ValidateServiceName(serviceName).IsAllowed);
    }

    [Theory]
    [InlineData(@"\Microsoft\Windows\WindowsUpdate\Scheduled Start", false)]
    [InlineData(@"\AcmeVendor\AcmeAutoUpdate", true)]
    public void ValidateScheduledTaskPath_ProtectsBuiltInWindowsTasks(string taskPath, bool expectedAllowed)
    {
        Assert.Equal(expectedAllowed, _guard.ValidateScheduledTaskPath(taskPath).IsAllowed);
    }
}
