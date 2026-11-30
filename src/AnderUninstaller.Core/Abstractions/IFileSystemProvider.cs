namespace AnderUninstaller.Core.Abstractions;

public interface IFileSystemProvider
{
    bool FileExists(string path);
    bool DirectoryExists(string path);
    long GetFileSize(string path);
    long GetDirectorySize(string path, CancellationToken cancellationToken = default);
    DateTime GetLastWriteTimeUtc(string path);
    IReadOnlyList<string> EnumerateFiles(string directoryPath, string searchPattern = "*", bool recursive = false);
    IReadOnlyList<string> EnumerateDirectories(string directoryPath, string searchPattern = "*", bool recursive = false);
    string ReadAllText(string path);
    byte[] ReadAllBytes(string path);
    void WriteAllText(string path, string content);
    void WriteAllBytes(string path, byte[] bytes);
    Stream OpenWrite(string path);
    void CreateDirectory(string path);
    void CopyFile(string sourcePath, string destinationPath, bool overwrite = true);
    void MoveFile(string sourcePath, string destinationPath, bool overwrite = true);
    void DeleteFile(string path);
    void DeleteDirectory(string path, bool recursive = true);
    string? ResolveShortcutTarget(string shortcutPath);
    bool EmptyRecycleBin();
}
