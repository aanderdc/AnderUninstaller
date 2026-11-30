using System.Text;
using System.Text.RegularExpressions;
using AnderUninstaller.Core.Abstractions;

namespace AnderUninstaller.Tests.Fakes;

public sealed class InMemoryFileSystemProvider : IFileSystemProvider
{
    private readonly Dictionary<string, byte[]> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _timestamps = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _directories = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _shortcuts = new(StringComparer.OrdinalIgnoreCase);
    public bool RecycleBinEmptied { get; private set; }
    public List<byte[]> OverwriteHistory { get; } = [];

    private static string Norm(string path) =>
        path.Trim().Replace('/', '\\').TrimEnd('\\');

    public void AddFile(string path, string content, DateTime? lastWriteUtc = null) =>
        AddFile(path, Encoding.UTF8.GetBytes(content), lastWriteUtc);

    public void AddFile(string path, byte[] bytes, DateTime? lastWriteUtc = null)
    {
        var norm = Norm(path);
        EnsureParentDirectories(norm);
        _files[norm] = bytes.ToArray();
        _timestamps[norm] = lastWriteUtc ?? DateTime.UtcNow;
    }

    public void AddShortcut(string shortcutPath, string targetPath)
    {
        AddFile(shortcutPath, "LNK");
        _shortcuts[Norm(shortcutPath)] = Norm(targetPath);
    }

    public bool FileExists(string path) => _files.ContainsKey(Norm(path));

    public bool DirectoryExists(string path) => _directories.Contains(Norm(path));

    public long GetFileSize(string path) => _files.TryGetValue(Norm(path), out var bytes) ? bytes.LongLength : 0;

    public long GetDirectorySize(string path, CancellationToken cancellationToken = default)
    {
        var prefix = Norm(path) + "\\";
        long total = 0;
        foreach (var (filePath, data) in _files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (filePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                total += data.LongLength;
            }
        }

        return total;
    }

    public DateTime GetLastWriteTimeUtc(string path) =>
        _timestamps.TryGetValue(Norm(path), out var dt) ? dt : DateTime.UtcNow;

    public IReadOnlyList<string> EnumerateFiles(string directoryPath, string searchPattern = "*", bool recursive = false)
    {
        var dir = Norm(directoryPath);
        if (!_directories.Contains(dir))
        {
            return [];
        }

        var prefix = dir + "\\";
        var regex = WildcardToRegex(searchPattern);
        var results = new List<string>();
        foreach (var file in _files.Keys)
        {
            if (!file.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var relative = file[prefix.Length..];
            if (!recursive && relative.Contains('\\', StringComparison.Ordinal))
            {
                continue;
            }

            var fileName = relative.Contains('\\', StringComparison.Ordinal)
                ? relative[(relative.LastIndexOf('\\') + 1)..]
                : relative;

            if (regex.IsMatch(fileName))
            {
                results.Add(file);
            }
        }

        results.Sort(StringComparer.OrdinalIgnoreCase);
        return results;
    }

    public IReadOnlyList<string> EnumerateDirectories(string directoryPath, string searchPattern = "*", bool recursive = false)
    {
        var dir = Norm(directoryPath);
        if (!_directories.Contains(dir))
        {
            return [];
        }

        var prefix = dir + "\\";
        var regex = WildcardToRegex(searchPattern);
        var results = new List<string>();
        foreach (var sub in _directories)
        {
            if (!sub.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var relative = sub[prefix.Length..];
            if (!recursive && relative.Contains('\\', StringComparison.Ordinal))
            {
                continue;
            }

            var name = relative.Contains('\\', StringComparison.Ordinal)
                ? relative[(relative.LastIndexOf('\\') + 1)..]
                : relative;

            if (regex.IsMatch(name))
            {
                results.Add(sub);
            }
        }

        results.Sort(StringComparer.OrdinalIgnoreCase);
        return results;
    }

    public string ReadAllText(string path) => Encoding.UTF8.GetString(ReadAllBytes(path));

    public byte[] ReadAllBytes(string path)
    {
        var norm = Norm(path);
        if (!_files.TryGetValue(norm, out var data))
        {
            throw new FileNotFoundException($"File not found: {path}", path);
        }

        return data.ToArray();
    }

    public void WriteAllText(string path, string content) => AddFile(path, content);

    public void WriteAllBytes(string path, byte[] bytes) => AddFile(path, bytes);

    public Stream OpenWrite(string path)
    {
        var norm = Norm(path);
        return new TrackingMemoryStream(bytes =>
        {
            OverwriteHistory.Add(bytes.ToArray());
            AddFile(norm, bytes);
        });
    }

    public void CreateDirectory(string path)
    {
        var norm = Norm(path);
        if (string.IsNullOrEmpty(norm))
        {
            return;
        }

        var parts = norm.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        var current = string.Empty;
        foreach (var part in parts)
        {
            current = string.IsNullOrEmpty(current) ? part : $"{current}\\{part}";
            _directories.Add(current);
        }
    }

    public void CopyFile(string sourcePath, string destinationPath, bool overwrite = true)
    {
        var destNorm = Norm(destinationPath);
        if (!overwrite && _files.ContainsKey(destNorm))
        {
            throw new IOException($"Destination already exists: {destinationPath}");
        }

        AddFile(destNorm, ReadAllBytes(sourcePath));
    }

    public void MoveFile(string sourcePath, string destinationPath, bool overwrite = true)
    {
        CopyFile(sourcePath, destinationPath, overwrite);
        DeleteFile(sourcePath);
    }

    public void DeleteFile(string path)
    {
        var norm = Norm(path);
        _files.Remove(norm);
        _timestamps.Remove(norm);
        _shortcuts.Remove(norm);
    }

    public void DeleteDirectory(string path, bool recursive = true)
    {
        var norm = Norm(path);
        var prefix = norm + "\\";
        var filesToRemove = _files.Keys.Where(f => f.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
        var dirsToRemove = _directories.Where(d => d.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();

        if (!recursive && (filesToRemove.Count > 0 || dirsToRemove.Count > 0))
        {
            throw new IOException($"Directory not empty: {path}");
        }

        foreach (var f in filesToRemove)
        {
            _files.Remove(f);
            _timestamps.Remove(f);
            _shortcuts.Remove(f);
        }

        foreach (var d in dirsToRemove)
        {
            _directories.Remove(d);
        }

        _directories.Remove(norm);
    }

    public string? ResolveShortcutTarget(string shortcutPath) =>
        _shortcuts.TryGetValue(Norm(shortcutPath), out var target) ? target : null;

    public bool EmptyRecycleBin()
    {
        RecycleBinEmptied = true;
        return true;
    }

    private void EnsureParentDirectories(string normFilePath)
    {
        var idx = normFilePath.LastIndexOf('\\');
        if (idx > 0)
        {
            CreateDirectory(normFilePath[..idx]);
        }
    }

    private static Regex WildcardToRegex(string pattern)
    {
        var escaped = Regex.Escape(pattern).Replace("\\*", ".*", StringComparison.Ordinal).Replace("\\?", ".", StringComparison.Ordinal);
        return new Regex($"^{escaped}$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    }

    private sealed class TrackingMemoryStream(Action<byte[]> onFlushOrDispose) : MemoryStream
    {
        public override void Flush()
        {
            base.Flush();
            onFlushOrDispose(ToArray());
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                onFlushOrDispose(ToArray());
            }

            base.Dispose(disposing);
        }
    }
}
