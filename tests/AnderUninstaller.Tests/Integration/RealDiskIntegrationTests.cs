using AnderUninstaller.Core.Abstractions;
using AnderUninstaller.Core.Models;
using AnderUninstaller.Core.Security;
using AnderUninstaller.Core.Services;
using AnderUninstaller.Tests.Fakes;
using Xunit;

namespace AnderUninstaller.Tests.Integration;

/// <summary>
/// Integration tests exercising real disk I/O inside an isolated temporary directory.
/// </summary>
public sealed class RealDiskIntegrationTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"AnderUninstaller_IntTest_{Guid.NewGuid():N}");

    public RealDiskIntegrationTests()
    {
        Directory.CreateDirectory(_tempRoot);
    }

    [Fact]
    public async Task RealDisk_ShredderOverwritesAndDeletesFileOnDisk()
    {
        var targetFile = Path.Combine(_tempRoot, "confidential.dat");
        await File.WriteAllTextAsync(targetFile, "SENSITIVE CONTENT THAT MUST BE WIPED");

        var realFs = new SimpleTempFileSystemProvider();
        var shredder = new SecureFileShredder(realFs, new SafetyWhitelistGuard(), new FakeAppLogger());

        var res = await shredder.ShredAsync([targetFile], SecureDeletePasses.ThreePass, dryRun: false, userConfirmed: true);

        Assert.Equal(1, res.ItemsProcessed);
        Assert.Equal(0, res.ItemsFailed);
        Assert.False(File.Exists(targetFile));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    private sealed class SimpleTempFileSystemProvider : IFileSystemProvider
    {
        public bool FileExists(string path) => File.Exists(path);
        public bool DirectoryExists(string path) => Directory.Exists(path);
        public long GetFileSize(string path) => new FileInfo(path).Length;
        public long GetDirectorySize(string path, CancellationToken cancellationToken = default) => 0;
        public DateTime GetLastWriteTimeUtc(string path) => File.GetLastWriteTimeUtc(path);
        public IReadOnlyList<string> EnumerateFiles(string directoryPath, string searchPattern = "*", bool recursive = false) =>
            Directory.GetFiles(directoryPath, searchPattern, recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly);
        public IReadOnlyList<string> EnumerateDirectories(string directoryPath, string searchPattern = "*", bool recursive = false) =>
            Directory.GetDirectories(directoryPath, searchPattern, recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly);
        public string ReadAllText(string path) => File.ReadAllText(path);
        public byte[] ReadAllBytes(string path) => File.ReadAllBytes(path);
        public void WriteAllText(string path, string content) => File.WriteAllText(path, content);
        public void WriteAllBytes(string path, byte[] bytes) => File.WriteAllBytes(path, bytes);
        public Stream OpenWrite(string path) => new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None);
        public void CreateDirectory(string path) => Directory.CreateDirectory(path);
        public void CopyFile(string sourcePath, string destinationPath, bool overwrite = true) => File.Copy(sourcePath, destinationPath, overwrite);
        public void MoveFile(string sourcePath, string destinationPath, bool overwrite = true) => File.Move(sourcePath, destinationPath, overwrite);
        public void DeleteFile(string path) => File.Delete(path);
        public void DeleteDirectory(string path, bool recursive = true) => Directory.Delete(path, recursive);
        public string? ResolveShortcutTarget(string shortcutPath) => null;
        public bool EmptyRecycleBin() => true;
    }
}
