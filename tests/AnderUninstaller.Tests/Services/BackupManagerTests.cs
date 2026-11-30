using AnderUninstaller.Core.Models;
using AnderUninstaller.Core.Security;
using AnderUninstaller.Core.Services;
using AnderUninstaller.Tests.Fakes;
using Xunit;

namespace AnderUninstaller.Tests.Services;

public sealed class BackupManagerTests
{
    [Fact]
    public async Task CreateAndRestoreBackup_RestoresDeletedFilesAndRegistryKeys()
    {
        var fs = new InMemoryFileSystemProvider();
        var reg = new InMemoryRegistryProvider();
        var env = new FakeEnvironmentProvider();
        var guard = new SafetyWhitelistGuard();
        var logger = new FakeAppLogger();
        var manager = new BackupManager(fs, reg, env, guard, logger);

        const string appFile = @"C:\Users\Ander\AppData\Local\AcmeApp\settings.json";
        const string appDir = @"C:\Program Files\AcmeApp";
        const string subKey = @"SOFTWARE\AcmeVendor\AcmeApp";

        fs.AddFile(appFile, "{\"theme\":\"dark\"}");
        fs.AddFile($@"{appDir}\readme.txt", "Acme Readme");
        reg.SetValue(RegistryHiveType.CurrentUser, RegistryViewType.Registry64, subKey, new("License", RegistryValueKindType.RegSz, "VALID-123"));

        var manifest = await manager.CreateBackupAsync(
            "AcmeApp",
            BackupOperationType.UninstallLeftovers,
            registryKeys: [(RegistryHiveType.CurrentUser, RegistryViewType.Registry64, subKey)],
            fileOrDirectoryPaths: [appFile, appDir],
            dryRun: false);

        Assert.Equal(2, manifest.Files.Count);
        Assert.Single(manifest.RegistryKeysBackedUp);
        Assert.NotNull(manager.GetRegistryBackupContent(manifest.BackupId));
        Assert.Single(manager.ListBackups());

        // Simulate deletion
        fs.DeleteFile(appFile);
        fs.DeleteDirectory(appDir, recursive: true);
        reg.DeleteKeyTree(RegistryHiveType.CurrentUser, RegistryViewType.Registry64, subKey);

        Assert.False(fs.FileExists(appFile));
        Assert.False(fs.DirectoryExists(appDir));
        Assert.False(reg.KeyExists(RegistryHiveType.CurrentUser, RegistryViewType.Registry64, subKey));

        // Restore
        var restoreResult = await manager.RestoreBackupAsync(manifest.BackupId);
        Assert.True(restoreResult.Success);
        Assert.Equal(2, restoreResult.FilesRestored);
        Assert.Equal(1, restoreResult.RegistryKeysRestored);

        Assert.True(fs.FileExists(appFile));
        Assert.Equal("{\"theme\":\"dark\"}", fs.ReadAllText(appFile));
        Assert.True(fs.FileExists($@"{appDir}\readme.txt"));
        Assert.Equal("VALID-123", reg.GetValue(RegistryHiveType.CurrentUser, RegistryViewType.Registry64, subKey, "License")?.Value);
    }

    [Fact]
    public async Task CreateBackup_DryRunDoesNotWriteToFileSystem()
    {
        var fs = new InMemoryFileSystemProvider();
        var reg = new InMemoryRegistryProvider();
        var env = new FakeEnvironmentProvider();
        var manager = new BackupManager(fs, reg, env, new SafetyWhitelistGuard(), new FakeAppLogger());

        fs.AddFile(@"C:\Program Files\AcmeApp\app.exe", "BIN");

        var manifest = await manager.CreateBackupAsync(
            "AcmeApp",
            BackupOperationType.UninstallLeftovers,
            fileOrDirectoryPaths: [@"C:\Program Files\AcmeApp"],
            dryRun: true);

        Assert.True(manifest.IsDryRunSnapshot);
        Assert.Empty(manager.ListBackups());
        Assert.False(fs.DirectoryExists(env.BackupRootDirectory));
    }
}
