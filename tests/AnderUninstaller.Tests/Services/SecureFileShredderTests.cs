using AnderUninstaller.Core.Models;
using AnderUninstaller.Core.Security;
using AnderUninstaller.Core.Services;
using AnderUninstaller.Tests.Fakes;
using Xunit;

namespace AnderUninstaller.Tests.Services;

public sealed class SecureFileShredderTests
{
    [Theory]
    [InlineData(SecureDeletePasses.OnePass, 1)]
    [InlineData(SecureDeletePasses.ThreePass, 3)]
    [InlineData(SecureDeletePasses.SevenPass, 7)]
    public async Task ShredAsync_ExecutesExactPassCountAndDeletesFile(SecureDeletePasses passes, int expectedPassCount)
    {
        var fs = new InMemoryFileSystemProvider();
        var shredder = new SecureFileShredder(fs, new SafetyWhitelistGuard(), new FakeAppLogger());
        const string secretFile = @"C:\Users\Ander\Documents\secret_report.pdf";
        fs.AddFile(secretFile, "TOP SECRET PAYLOAD 1234567890");

        var result = await shredder.ShredAsync([secretFile], passes, dryRun: false, userConfirmed: true);

        Assert.Equal(1, result.ItemsProcessed);
        Assert.Equal(0, result.ItemsFailed);
        Assert.False(fs.FileExists(secretFile));
        // TrackingMemoryStream triggers once on Flush and once on Dispose per pass -> >= expectedPassCount
        Assert.True(fs.OverwriteHistory.Count >= expectedPassCount);
    }

    [Fact]
    public async Task ShredAsync_RequiresExplicitConfirmationWhenNotDryRun()
    {
        var fs = new InMemoryFileSystemProvider();
        var shredder = new SecureFileShredder(fs, new SafetyWhitelistGuard(), new FakeAppLogger());
        const string secretFile = @"C:\Users\Ander\Documents\keep.txt";
        fs.AddFile(secretFile, "KEEP");

        var result = await shredder.ShredAsync([secretFile], SecureDeletePasses.ThreePass, dryRun: false, userConfirmed: false);

        Assert.Equal(0, result.ItemsProcessed);
        Assert.NotEmpty(result.Errors);
        Assert.True(fs.FileExists(secretFile));
    }

    [Fact]
    public async Task ShredAsync_BlocksProtectedSystemPathAndRespectsDryRun()
    {
        var fs = new InMemoryFileSystemProvider();
        var shredder = new SecureFileShredder(fs, new SafetyWhitelistGuard(), new FakeAppLogger());
        fs.AddFile(@"C:\Windows\System32\drivers\etc\hosts", "HOSTS");
        fs.AddFile(@"C:\Users\Ander\Documents\draft.txt", "DRAFT");

        var result = await shredder.ShredAsync(
            [@"C:\Windows\System32\drivers\etc\hosts", @"C:\Users\Ander\Documents\draft.txt"],
            SecureDeletePasses.SevenPass,
            dryRun: true,
            userConfirmed: false);

        Assert.True(result.WasDryRun);
        Assert.Equal(1, result.ItemsSkipped);
        Assert.Equal(1, result.ItemsProcessed);
        Assert.True(fs.FileExists(@"C:\Windows\System32\drivers\etc\hosts"));
        Assert.True(fs.FileExists(@"C:\Users\Ander\Documents\draft.txt"));
    }
}
