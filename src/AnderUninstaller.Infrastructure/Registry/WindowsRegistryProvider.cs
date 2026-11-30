using System.Runtime.Versioning;
using System.Security;
using AnderUninstaller.Core.Abstractions;
using AnderUninstaller.Core.Models;
using Microsoft.Win32;

namespace AnderUninstaller.Infrastructure.Registry;

[SupportedOSPlatform("windows")]
public sealed class WindowsRegistryProvider : IRegistryProvider
{
    private readonly IAppLogger _logger;

    public WindowsRegistryProvider(IAppLogger logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public bool KeyExists(RegistryHiveType hive, RegistryViewType view, string subKeyPath)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(MapHive(hive), MapView(view));
            using var subKey = baseKey.OpenSubKey(subKeyPath, writable: false);
            return subKey is not null;
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public IReadOnlyList<string> GetSubKeyNames(RegistryHiveType hive, RegistryViewType view, string subKeyPath)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(MapHive(hive), MapView(view));
            using var subKey = baseKey.OpenSubKey(subKeyPath, writable: false);
            return subKey?.GetSubKeyNames() ?? [];
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            _logger.LogWarning($"Unable to enumerate registry subkeys under '{hive}\\{subKeyPath}': {ex.Message}");
            return [];
        }
    }

    public IReadOnlyList<RegistryValueEntry> GetValues(RegistryHiveType hive, RegistryViewType view, string subKeyPath)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(MapHive(hive), MapView(view));
            using var subKey = baseKey.OpenSubKey(subKeyPath, writable: false);
            if (subKey is null)
            {
                return [];
            }

            var results = new List<RegistryValueEntry>();
            foreach (var name in subKey.GetValueNames())
            {
                var kind = MapKind(subKey.GetValueKind(name));
                var val = subKey.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                results.Add(new RegistryValueEntry(name, kind, val));
            }

            return results;
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            _logger.LogWarning($"Unable to read registry values under '{hive}\\{subKeyPath}': {ex.Message}");
            return [];
        }
    }

    public RegistryValueEntry? GetValue(RegistryHiveType hive, RegistryViewType view, string subKeyPath, string valueName)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(MapHive(hive), MapView(view));
            using var subKey = baseKey.OpenSubKey(subKeyPath, writable: false);
            if (subKey is null)
            {
                return null;
            }

            var val = subKey.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (val is null)
            {
                return null;
            }

            return new RegistryValueEntry(valueName, MapKind(subKey.GetValueKind(valueName)), val);
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    public RegistryKeySnapshot? CaptureKeyTree(RegistryHiveType hive, RegistryViewType view, string subKeyPath, int maxDepth = 16)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(MapHive(hive), MapView(view));
            using var subKey = baseKey.OpenSubKey(subKeyPath, writable: false);
            return subKey is null ? null : CaptureRecursive(hive, view, subKeyPath, subKey, maxDepth);
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            _logger.LogWarning($"Unable to capture registry tree '{hive}\\{subKeyPath}': {ex.Message}");
            return null;
        }
    }

    private RegistryKeySnapshot CaptureRecursive(
        RegistryHiveType hive,
        RegistryViewType view,
        string path,
        RegistryKey key,
        int remainingDepth)
    {
        var values = new List<RegistryValueEntry>();
        foreach (var name in key.GetValueNames())
        {
            var kind = MapKind(key.GetValueKind(name));
            var val = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            values.Add(new RegistryValueEntry(name, kind, val));
        }

        var children = new List<RegistryKeySnapshot>();
        if (remainingDepth > 0)
        {
            foreach (var subName in key.GetSubKeyNames())
            {
                try
                {
                    using var childKey = key.OpenSubKey(subName, writable: false);
                    if (childKey is not null)
                    {
                        children.Add(CaptureRecursive(hive, view, $"{path}\\{subName}", childKey, remainingDepth - 1));
                    }
                }
                catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
                {
                    _logger.LogWarning($"Skipped inaccessible subkey '{path}\\{subName}': {ex.Message}");
                }
            }
        }

        return new RegistryKeySnapshot(hive, view, path, values, children);
    }

    public void CreateKey(RegistryHiveType hive, RegistryViewType view, string subKeyPath)
    {
        using var baseKey = RegistryKey.OpenBaseKey(MapHive(hive), MapView(view));
        using var _ = baseKey.CreateSubKey(subKeyPath, writable: true);
    }

    public void SetValue(RegistryHiveType hive, RegistryViewType view, string subKeyPath, RegistryValueEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        using var baseKey = RegistryKey.OpenBaseKey(MapHive(hive), MapView(view));
        using var subKey = baseKey.CreateSubKey(subKeyPath, writable: true);
        if (subKey is not null && entry.Value is not null)
        {
            subKey.SetValue(entry.Name, entry.Value, MapToWin32Kind(entry.Kind));
        }
    }

    public void DeleteValue(RegistryHiveType hive, RegistryViewType view, string subKeyPath, string valueName)
    {
        using var baseKey = RegistryKey.OpenBaseKey(MapHive(hive), MapView(view));
        using var subKey = baseKey.OpenSubKey(subKeyPath, writable: true);
        subKey?.DeleteValue(valueName, throwOnMissingValue: false);
    }

    public void DeleteKeyTree(RegistryHiveType hive, RegistryViewType view, string subKeyPath)
    {
        using var baseKey = RegistryKey.OpenBaseKey(MapHive(hive), MapView(view));
        baseKey.DeleteSubKeyTree(subKeyPath, throwOnMissingSubKey: false);
    }

    private static RegistryHive MapHive(RegistryHiveType hive) => hive switch
    {
        RegistryHiveType.LocalMachine => RegistryHive.LocalMachine,
        RegistryHiveType.CurrentUser => RegistryHive.CurrentUser,
        RegistryHiveType.ClassesRoot => RegistryHive.ClassesRoot,
        RegistryHiveType.Users => RegistryHive.Users,
        _ => RegistryHive.LocalMachine
    };

    private static RegistryView MapView(RegistryViewType view) => view switch
    {
        RegistryViewType.Registry32 => RegistryView.Registry32,
        _ => RegistryView.Registry64
    };

    private static RegistryValueKindType MapKind(RegistryValueKind kind) => kind switch
    {
        RegistryValueKind.String => RegistryValueKindType.RegSz,
        RegistryValueKind.ExpandString => RegistryValueKindType.RegExpandSz,
        RegistryValueKind.Binary => RegistryValueKindType.RegBinary,
        RegistryValueKind.DWord => RegistryValueKindType.RegDWord,
        RegistryValueKind.MultiString => RegistryValueKindType.RegMultiSz,
        RegistryValueKind.QWord => RegistryValueKindType.RegQWord,
        _ => RegistryValueKindType.None
    };

    private static RegistryValueKind MapToWin32Kind(RegistryValueKindType kind) => kind switch
    {
        RegistryValueKindType.RegSz => RegistryValueKind.String,
        RegistryValueKindType.RegExpandSz => RegistryValueKind.ExpandString,
        RegistryValueKindType.RegBinary => RegistryValueKind.Binary,
        RegistryValueKindType.RegDWord => RegistryValueKind.DWord,
        RegistryValueKindType.RegMultiSz => RegistryValueKind.MultiString,
        RegistryValueKindType.RegQWord => RegistryValueKind.QWord,
        _ => RegistryValueKind.Unknown
    };
}
