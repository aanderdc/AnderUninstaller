using AnderUninstaller.Core.Models;

namespace AnderUninstaller.Core.Abstractions;

public interface IRegistryProvider
{
    bool KeyExists(RegistryHiveType hive, RegistryViewType view, string subKeyPath);
    IReadOnlyList<string> GetSubKeyNames(RegistryHiveType hive, RegistryViewType view, string subKeyPath);
    IReadOnlyList<RegistryValueEntry> GetValues(RegistryHiveType hive, RegistryViewType view, string subKeyPath);
    RegistryValueEntry? GetValue(RegistryHiveType hive, RegistryViewType view, string subKeyPath, string valueName);
    RegistryKeySnapshot? CaptureKeyTree(RegistryHiveType hive, RegistryViewType view, string subKeyPath, int maxDepth = 16);
    void SetValue(RegistryHiveType hive, RegistryViewType view, string subKeyPath, RegistryValueEntry entry);
    void CreateKey(RegistryHiveType hive, RegistryViewType view, string subKeyPath);
    void DeleteValue(RegistryHiveType hive, RegistryViewType view, string subKeyPath, string valueName);
    void DeleteKeyTree(RegistryHiveType hive, RegistryViewType view, string subKeyPath);
}
