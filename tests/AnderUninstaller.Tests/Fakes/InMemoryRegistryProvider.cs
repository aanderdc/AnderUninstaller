using AnderUninstaller.Core.Abstractions;
using AnderUninstaller.Core.Models;

namespace AnderUninstaller.Tests.Fakes;

public sealed class InMemoryRegistryProvider : IRegistryProvider
{
    private sealed class KeyNode
    {
        public Dictionary<string, RegistryValueEntry> Values { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, KeyNode> SubKeys { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private readonly Dictionary<(RegistryHiveType, RegistryViewType), KeyNode> _roots = new();

    private KeyNode GetOrCreateRoot(RegistryHiveType hive, RegistryViewType view)
    {
        var key = (hive, view);
        if (!_roots.TryGetValue(key, out var root))
        {
            root = new KeyNode();
            _roots[key] = root;
        }

        return root;
    }

    private KeyNode? FindNode(RegistryHiveType hive, RegistryViewType view, string subKeyPath)
    {
        if (!_roots.TryGetValue((hive, view), out var current))
        {
            return null;
        }

        var parts = SplitPath(subKeyPath);
        foreach (var part in parts)
        {
            if (!current.SubKeys.TryGetValue(part, out var next))
            {
                return null;
            }

            current = next;
        }

        return current;
    }

    public bool KeyExists(RegistryHiveType hive, RegistryViewType view, string subKeyPath) =>
        FindNode(hive, view, subKeyPath) is not null;

    public IReadOnlyList<string> GetSubKeyNames(RegistryHiveType hive, RegistryViewType view, string subKeyPath)
    {
        var node = FindNode(hive, view, subKeyPath);
        return node is null ? [] : node.SubKeys.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public IReadOnlyList<RegistryValueEntry> GetValues(RegistryHiveType hive, RegistryViewType view, string subKeyPath)
    {
        var node = FindNode(hive, view, subKeyPath);
        return node is null ? [] : node.Values.Values.OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public RegistryValueEntry? GetValue(RegistryHiveType hive, RegistryViewType view, string subKeyPath, string valueName)
    {
        var node = FindNode(hive, view, subKeyPath);
        if (node is null)
        {
            return null;
        }

        return node.Values.TryGetValue(valueName, out var val) ? val : null;
    }

    public RegistryKeySnapshot? CaptureKeyTree(RegistryHiveType hive, RegistryViewType view, string subKeyPath, int maxDepth = 16)
    {
        var node = FindNode(hive, view, subKeyPath);
        if (node is null)
        {
            return null;
        }

        return CaptureNode(hive, view, subKeyPath.Trim('\\'), node, maxDepth);
    }

    private static RegistryKeySnapshot CaptureNode(
        RegistryHiveType hive,
        RegistryViewType view,
        string path,
        KeyNode node,
        int remainingDepth)
    {
        var subSnapshots = new List<RegistryKeySnapshot>();
        if (remainingDepth > 0)
        {
            foreach (var (name, child) in node.SubKeys.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
            {
                var childPath = string.IsNullOrEmpty(path) ? name : $"{path}\\{name}";
                subSnapshots.Add(CaptureNode(hive, view, childPath, child, remainingDepth - 1));
            }
        }

        return new RegistryKeySnapshot(
            hive,
            view,
            path,
            node.Values.Values.OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            subSnapshots);
    }

    public void CreateKey(RegistryHiveType hive, RegistryViewType view, string subKeyPath)
    {
        var current = GetOrCreateRoot(hive, view);
        foreach (var part in SplitPath(subKeyPath))
        {
            if (!current.SubKeys.TryGetValue(part, out var next))
            {
                next = new KeyNode();
                current.SubKeys[part] = next;
            }

            current = next;
        }
    }

    public void SetValue(RegistryHiveType hive, RegistryViewType view, string subKeyPath, RegistryValueEntry entry)
    {
        CreateKey(hive, view, subKeyPath);
        var node = FindNode(hive, view, subKeyPath)!;
        node.Values[entry.Name] = entry;
    }

    public void DeleteValue(RegistryHiveType hive, RegistryViewType view, string subKeyPath, string valueName)
    {
        var node = FindNode(hive, view, subKeyPath);
        node?.Values.Remove(valueName);
    }

    public void DeleteKeyTree(RegistryHiveType hive, RegistryViewType view, string subKeyPath)
    {
        var parts = SplitPath(subKeyPath);
        if (parts.Length == 0 || !_roots.TryGetValue((hive, view), out var current))
        {
            return;
        }

        for (var i = 0; i < parts.Length - 1; i++)
        {
            if (!current.SubKeys.TryGetValue(parts[i], out var next))
            {
                return;
            }

            current = next;
        }

        current.SubKeys.Remove(parts[^1]);
    }

    private static string[] SplitPath(string path) =>
        path.Replace('/', '\\').Split('\\', StringSplitOptions.RemoveEmptyEntries);
}
