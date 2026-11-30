using AnderUninstaller.Core.Models;
using AnderUninstaller.Core.Services;
using Xunit;

namespace AnderUninstaller.Tests.Services;

public sealed class RegFileSerializerTests
{
    private static readonly byte[] ExpectedRawBytes = [0x01, 0xAB, 0xFF];
    private static readonly string[] ExpectedSearchPaths = [@"C:\One", @"C:\Two"];

    [Fact]
    public void SerializeAndParse_RoundTripsAllRegistryValueTypes()
    {
        var snapshot = new RegistryKeySnapshot(
            RegistryHiveType.CurrentUser,
            RegistryViewType.Registry64,
            @"SOFTWARE\AcmeVendor\AcmeApp",
            [
                new RegistryValueEntry(string.Empty, RegistryValueKindType.RegSz, "Default Value"),
                new RegistryValueEntry("InstallDir", RegistryValueKindType.RegSz, @"C:\Program Files\Acme ""Pro""\"),
                new RegistryValueEntry("Flags", RegistryValueKindType.RegDWord, 42),
                new RegistryValueEntry("Timestamp", RegistryValueKindType.RegQWord, 1234567890123L),
                new RegistryValueEntry("RawBytes", RegistryValueKindType.RegBinary, ExpectedRawBytes),
                new RegistryValueEntry("EnvPath", RegistryValueKindType.RegExpandSz, @"%LOCALAPPDATA%\Acme"),
                new RegistryValueEntry("SearchPaths", RegistryValueKindType.RegMultiSz, ExpectedSearchPaths)
            ],
            [
                new RegistryKeySnapshot(
                    RegistryHiveType.CurrentUser,
                    RegistryViewType.Registry64,
                    @"SOFTWARE\AcmeVendor\AcmeApp\Plugins",
                    [new RegistryValueEntry("Enabled", RegistryValueKindType.RegDWord, 1)],
                    [])
            ]);

        var regText = RegFileSerializer.Serialize([snapshot]);
        Assert.StartsWith(RegFileSerializer.RegHeader, regText, StringComparison.Ordinal);
        Assert.Contains(@"[HKEY_CURRENT_USER\SOFTWARE\AcmeVendor\AcmeApp]", regText, StringComparison.Ordinal);
        Assert.Contains("dword:0000002a", regText, StringComparison.Ordinal);

        var parsed = RegFileSerializer.Parse(regText);
        Assert.Equal(2, parsed.Count);

        var root = parsed[0];
        Assert.Equal(RegistryHiveType.CurrentUser, root.Hive);
        Assert.Equal(@"SOFTWARE\AcmeVendor\AcmeApp", root.SubKeyPath);
        Assert.Equal("Default Value", Assert.Single(root.Values, v => v.Name == string.Empty).Value);
        Assert.Equal(@"C:\Program Files\Acme ""Pro""\", Assert.Single(root.Values, v => v.Name == "InstallDir").Value);
        Assert.Equal(42, Assert.Single(root.Values, v => v.Name == "Flags").Value);
        Assert.Equal(1234567890123L, Assert.Single(root.Values, v => v.Name == "Timestamp").Value);
        Assert.Equal(ExpectedRawBytes, Assert.Single(root.Values, v => v.Name == "RawBytes").Value);
        Assert.Equal(@"%LOCALAPPDATA%\Acme", Assert.Single(root.Values, v => v.Name == "EnvPath").Value);
        Assert.Equal(ExpectedSearchPaths, Assert.Single(root.Values, v => v.Name == "SearchPaths").Value);

        var child = parsed[1];
        Assert.Equal(@"SOFTWARE\AcmeVendor\AcmeApp\Plugins", child.SubKeyPath);
        Assert.Equal(1, Assert.Single(child.Values, v => v.Name == "Enabled").Value);
    }

    [Fact]
    public void Parse_EmptyContentReturnsEmptyList()
    {
        Assert.Empty(RegFileSerializer.Parse(string.Empty));
        Assert.Empty(RegFileSerializer.Parse("   \r\n  "));
    }
}
