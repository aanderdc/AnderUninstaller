using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using AnderUninstaller.Core.Abstractions;

namespace AnderUninstaller.Infrastructure.FileSystem;

[SupportedOSPlatform("windows")]
public sealed class WindowsFileSystemProvider : IFileSystemProvider
{
    private const uint SherbNoConfirmation = 0x00000001;
    private const uint SherbNoProgressUi = 0x00000002;
    private const uint SherbNoSound = 0x00000004;

    private readonly IAppLogger _logger;

    public WindowsFileSystemProvider(IAppLogger logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public bool FileExists(string path) => File.Exists(path);

    public bool DirectoryExists(string path) => Directory.Exists(path);

    public long GetFileSize(string path)
    {
        try
        {
            return File.Exists(path) ? new FileInfo(path).Length : 0L;
        }
        catch (Exception)
        {
            return 0L;
        }
    }

    public long GetDirectorySize(string path, CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(path))
        {
            return 0L;
        }

        long total = 0;
        var pending = new Stack<string>();
        pending.Push(path);

        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var current = pending.Pop();
            try
            {
                var attrs = File.GetAttributes(current);
                if (attrs.HasFlag(FileAttributes.ReparsePoint))
                {
                    continue;
                }

                foreach (var file in Directory.EnumerateFiles(current))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        total += new FileInfo(file).Length;
                    }
                    catch (Exception)
                    {
                        // Skip locked or inaccessible files
                    }
                }

                foreach (var subDir in Directory.EnumerateDirectories(current))
                {
                    pending.Push(subDir);
                }
            }
            catch (Exception)
            {
                // Skip inaccessible directories
            }
        }

        return total;
    }

    public DateTime GetLastWriteTimeUtc(string path) => File.GetLastWriteTimeUtc(path);

    public IReadOnlyList<string> EnumerateFiles(string directoryPath, string searchPattern = "*", bool recursive = false)
    {
        if (!Directory.Exists(directoryPath))
        {
            return [];
        }

        var results = new List<string>();
        var pending = new Stack<string>();
        pending.Push(directoryPath);

        while (pending.Count > 0)
        {
            var current = pending.Pop();
            try
            {
                foreach (var file in Directory.EnumerateFiles(current, searchPattern, SearchOption.TopDirectoryOnly))
                {
                    results.Add(file);
                }

                if (recursive)
                {
                    foreach (var subDir in Directory.EnumerateDirectories(current))
                    {
                        var attrs = File.GetAttributes(subDir);
                        if (!attrs.HasFlag(FileAttributes.ReparsePoint))
                        {
                            pending.Push(subDir);
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                _logger.LogWarning($"Skipped inaccessible directory '{current}': {ex.Message}");
            }
        }

        return results;
    }

    public IReadOnlyList<string> EnumerateDirectories(string directoryPath, string searchPattern = "*", bool recursive = false)
    {
        if (!Directory.Exists(directoryPath))
        {
            return [];
        }

        try
        {
            var option = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
            return Directory.EnumerateDirectories(directoryPath, searchPattern, option).ToList();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            _logger.LogWarning($"Unable to enumerate directories in '{directoryPath}': {ex.Message}");
            return [];
        }
    }

    public string ReadAllText(string path) => File.ReadAllText(path);

    public byte[] ReadAllBytes(string path) => File.ReadAllBytes(path);

    public void WriteAllText(string path, string content) => File.WriteAllText(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

    public void WriteAllBytes(string path, byte[] bytes) => File.WriteAllBytes(path, bytes);

    public Stream OpenWrite(string path) => new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None);

    public void CreateDirectory(string path) => Directory.CreateDirectory(path);

    public void CopyFile(string sourcePath, string destinationPath, bool overwrite = true) =>
        File.Copy(sourcePath, destinationPath, overwrite);

    public void MoveFile(string sourcePath, string destinationPath, bool overwrite = true) =>
        File.Move(sourcePath, destinationPath, overwrite);

    public void DeleteFile(string path)
    {
        if (!File.Exists(path))
        {
            return;
        }

        var attrs = File.GetAttributes(path);
        if (attrs.HasFlag(FileAttributes.ReadOnly))
        {
            File.SetAttributes(path, attrs & ~FileAttributes.ReadOnly);
        }

        File.Delete(path);
    }

    public void DeleteDirectory(string path, bool recursive = true)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        if (recursive)
        {
            foreach (var file in EnumerateFiles(path, "*", recursive: true))
            {
                try
                {
                    var attrs = File.GetAttributes(file);
                    if (attrs.HasFlag(FileAttributes.ReadOnly))
                    {
                        File.SetAttributes(file, attrs & ~FileAttributes.ReadOnly);
                    }
                }
                catch (Exception)
                {
                    // Continue deletion attempt
                }
            }
        }

        Directory.Delete(path, recursive);
    }

    /// <summary>
    /// Managed MS-SHLLINK (.lnk) binary parser to extract LocalBasePath safely without COM interop hangs.
    /// </summary>
    public string? ResolveShortcutTarget(string shortcutPath)
    {
        try
        {
            if (!File.Exists(shortcutPath))
            {
                return null;
            }

            var bytes = File.ReadAllBytes(shortcutPath);
            if (bytes.Length < 0x4C || BitConverter.ToInt32(bytes, 0) != 0x0000004C)
            {
                return null;
            }

            var linkFlags = BitConverter.ToUInt32(bytes, 0x14);
            var hasLinkTargetIdList = (linkFlags & 0x01) != 0;
            var hasLinkInfo = (linkFlags & 0x02) != 0;
            if (!hasLinkInfo)
            {
                return null;
            }

            var offset = 0x4C;
            if (hasLinkTargetIdList)
            {
                if (offset + 2 > bytes.Length)
                {
                    return null;
                }

                var idListSize = BitConverter.ToUInt16(bytes, offset);
                offset += 2 + idListSize;
            }

            if (offset + 0x1C > bytes.Length)
            {
                return null;
            }

            var linkInfoFlags = BitConverter.ToUInt32(bytes, offset + 0x08);
            var volumeIdAndLocalBasePath = (linkInfoFlags & 0x01) != 0;
            if (!volumeIdAndLocalBasePath)
            {
                return null;
            }

            var localBasePathOffset = BitConverter.ToInt32(bytes, offset + 0x10);
            var start = offset + localBasePathOffset;
            if (start < 0 || start >= bytes.Length)
            {
                return null;
            }

            var end = Array.IndexOf(bytes, (byte)0, start);
            if (end <= start)
            {
                return null;
            }

            return Encoding.Default.GetString(bytes, start, end - start);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public bool EmptyRecycleBin()
    {
        try
        {
            var hr = NativeMethods.SHEmptyRecycleBin(IntPtr.Zero, null, SherbNoConfirmation | SherbNoProgressUi | SherbNoSound);
            return hr == 0 || hr == unchecked((int)0x8000FFFF);
        }
        catch (Exception ex)
        {
            _logger.LogWarning($"Failed to empty Recycle Bin: {ex.Message}");
            return false;
        }
    }

    private static class NativeMethods
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHEmptyRecycleBinW")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern int SHEmptyRecycleBin(IntPtr hwnd, string? pszRootPath, uint dwFlags);
    }
}
