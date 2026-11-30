namespace AnderUninstaller.Core.Models;

public enum RegistryHiveType
{
    LocalMachine,
    CurrentUser,
    ClassesRoot,
    Users
}

public enum RegistryViewType
{
    Registry64,
    Registry32
}

public enum RegistryValueKindType
{
    RegSz,
    RegExpandSz,
    RegBinary,
    RegDWord,
    RegMultiSz,
    RegQWord,
    None
}

public sealed record RegistryValueEntry(
    string Name,
    RegistryValueKindType Kind,
    object? Value);

public sealed record RegistryKeySnapshot(
    RegistryHiveType Hive,
    RegistryViewType View,
    string SubKeyPath,
    IReadOnlyList<RegistryValueEntry> Values,
    IReadOnlyList<RegistryKeySnapshot> SubKeys)
{
    public string FullPath => $"{HivePrefix(Hive)}\\{SubKeyPath.TrimStart('\\')}";

    public static string HivePrefix(RegistryHiveType hive) => hive switch
    {
        RegistryHiveType.LocalMachine => "HKEY_LOCAL_MACHINE",
        RegistryHiveType.CurrentUser => "HKEY_CURRENT_USER",
        RegistryHiveType.ClassesRoot => "HKEY_CLASSES_ROOT",
        RegistryHiveType.Users => "HKEY_USERS",
        _ => "HKEY_LOCAL_MACHINE"
    };
}
