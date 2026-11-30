using System.Globalization;
using System.Text.RegularExpressions;
using AnderUninstaller.Core.Abstractions;
using AnderUninstaller.Core.Models;

namespace AnderUninstaller.Core.Services;

public sealed partial class UninstallRegistryParser
{
    public const string UninstallSubKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    private static readonly (RegistryHiveType Hive, RegistryViewType View, ProgramSource Source)[] UninstallLocations =
    [
        (RegistryHiveType.LocalMachine, RegistryViewType.Registry64, ProgramSource.RegistryMachine64),
        (RegistryHiveType.LocalMachine, RegistryViewType.Registry32, ProgramSource.RegistryMachine32),
        (RegistryHiveType.CurrentUser, RegistryViewType.Registry64, ProgramSource.RegistryUser64),
        (RegistryHiveType.CurrentUser, RegistryViewType.Registry32, ProgramSource.RegistryUser32)
    ];

    private readonly IRegistryProvider _registry;

    public UninstallRegistryParser(IRegistryProvider registry)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
    }

    public IReadOnlyList<InstalledProgram> LoadInstalledPrograms(bool includeSystemComponents = false)
    {
        var programs = new List<InstalledProgram>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (hive, view, source) in UninstallLocations)
        {
            if (!_registry.KeyExists(hive, view, UninstallSubKeyPath))
            {
                continue;
            }

            foreach (var keyName in _registry.GetSubKeyNames(hive, view, UninstallSubKeyPath))
            {
                var fullSubKey = $"{UninstallSubKeyPath}\\{keyName}";
                var parsed = ParseProgramKey(hive, view, source, keyName, fullSubKey);
                if (parsed is null)
                {
                    continue;
                }

                if (!includeSystemComponents && parsed.IsSystemComponent)
                {
                    continue;
                }

                var dedupeKey = $"{parsed.DisplayName}|{parsed.Version}|{parsed.Publisher}|{parsed.Source}";
                if (seen.Add(dedupeKey))
                {
                    programs.Add(parsed);
                }
            }
        }

        return programs
            .OrderBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private InstalledProgram? ParseProgramKey(
        RegistryHiveType hive,
        RegistryViewType view,
        ProgramSource source,
        string keyName,
        string fullSubKey)
    {
        var values = _registry.GetValues(hive, view, fullSubKey)
            .ToDictionary(v => v.Name, v => v.Value, StringComparer.OrdinalIgnoreCase);

        var displayName = GetString(values, "DisplayName");
        if (string.IsNullOrWhiteSpace(displayName))
        {
            return null;
        }

        // Skip Windows patches / updates with ParentKeyName
        var parentKeyName = GetString(values, "ParentKeyName");
        var releaseType = GetString(values, "ReleaseType");
        var systemComponentFlag = GetInt(values, "SystemComponent") == 1;
        var isUpdate = !string.IsNullOrEmpty(parentKeyName) ||
                       releaseType.Contains("Update", StringComparison.OrdinalIgnoreCase) ||
                       releaseType.Contains("Hotfix", StringComparison.OrdinalIgnoreCase);

        var uninstallString = GetString(values, "UninstallString");
        var quietUninstallString = GetString(values, "QuietUninstallString");
        if (string.IsNullOrWhiteSpace(uninstallString) && string.IsNullOrWhiteSpace(quietUninstallString))
        {
            return null;
        }

        var displayIcon = GetString(values, "DisplayIcon");
        var installLocation = GetString(values, "InstallLocation");
        if (string.IsNullOrWhiteSpace(installLocation))
        {
            installLocation = InferInstallLocation(displayIcon, uninstallString);
        }

        var estimatedSizeKb = GetLong(values, "EstimatedSize");
        var installDate = ParseInstallDate(GetString(values, "InstallDate"));
        var productCode = ExtractGuid(keyName) ?? ExtractGuid(uninstallString);

        return new InstalledProgram
        {
            Id = $"{source}:{keyName}",
            DisplayName = displayName.Trim(),
            Version = GetString(values, "DisplayVersion").Trim(),
            Publisher = GetString(values, "Publisher").Trim(),
            EstimatedSizeBytes = estimatedSizeKb > 0 ? estimatedSizeKb * 1024L : 0L,
            InstallDate = installDate,
            InstallLocation = installLocation.Trim().Trim('"'),
            UninstallString = uninstallString.Trim(),
            QuietUninstallString = quietUninstallString.Trim(),
            DisplayIcon = displayIcon.Trim(),
            RegistryKeyPath = fullSubKey,
            RegistryHive = hive,
            RegistryView = view,
            Source = source,
            IsSystemComponent = systemComponentFlag || isUpdate,
            ProductCode = productCode
        };
    }

    public static UninstallCommand? ParseUninstallCommand(string? rawCommand)
    {
        if (string.IsNullOrWhiteSpace(rawCommand))
        {
            return null;
        }

        var trimmed = rawCommand.Trim();
        var guid = ExtractGuid(trimmed);

        if (trimmed.Contains("msiexec", StringComparison.OrdinalIgnoreCase))
        {
            var args = ExtractMsiUninstallArguments(trimmed, guid);
            return new UninstallCommand("msiexec.exe", args, IsMsiExec: true, ProductCode: guid);
        }

        if (trimmed.StartsWith('"'))
        {
            var closingQuote = trimmed.IndexOf('"', 1);
            if (closingQuote > 1)
            {
                var exe = trimmed[1..closingQuote];
                var args = trimmed[(closingQuote + 1)..].Trim();
                return new UninstallCommand(exe, args, IsMsiExec: false, ProductCode: guid);
            }
        }

        // Unquoted path: split right after known executable extension
        var extMatch = ExecutableBoundaryRegex().Match(trimmed);
        if (extMatch.Success)
        {
            var endIdx = extMatch.Index + extMatch.Length;
            var exe = trimmed[..endIdx].Trim();
            var args = trimmed[endIdx..].Trim();
            return new UninstallCommand(exe, args, IsMsiExec: false, ProductCode: guid);
        }

        var firstSpace = trimmed.IndexOf(' ', StringComparison.Ordinal);
        if (firstSpace > 0)
        {
            return new UninstallCommand(trimmed[..firstSpace], trimmed[(firstSpace + 1)..].Trim(), false, guid);
        }

        return new UninstallCommand(trimmed, string.Empty, false, guid);
    }

    public static DateTime? ParseInstallDate(string? rawDate)
    {
        if (string.IsNullOrWhiteSpace(rawDate))
        {
            return null;
        }

        var trimmed = rawDate.Trim();
        if (trimmed.Length == 8 &&
            DateTime.TryParseExact(trimmed, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var compact))
        {
            return compact;
        }

        if (DateTime.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            return parsed;
        }

        return null;
    }

    public static string? ExtractGuid(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return null;
        }

        var match = GuidRegex().Match(input);
        return match.Success ? match.Value : null;
    }

    private static string ExtractMsiUninstallArguments(string rawCommand, string? guid)
    {
        if (!string.IsNullOrEmpty(guid))
        {
            // Ensure /X (uninstall) instead of /I (install/modify)
            var hasQuiet = rawCommand.Contains("/qn", StringComparison.OrdinalIgnoreCase) ||
                           rawCommand.Contains("/quiet", StringComparison.OrdinalIgnoreCase) ||
                           rawCommand.Contains("/passive", StringComparison.OrdinalIgnoreCase);

            return hasQuiet ? $"/X{guid} /qn /norestart" : $"/X{guid}";
        }

        var idx = rawCommand.IndexOf("msiexec", StringComparison.OrdinalIgnoreCase);
        var rest = rawCommand[idx..];
        var spaceIdx = rest.IndexOf(' ', StringComparison.Ordinal);
        return spaceIdx > 0 ? rest[(spaceIdx + 1)..].Trim() : string.Empty;
    }

    private static string InferInstallLocation(string displayIcon, string uninstallString)
    {
        var candidate = CleanPathCandidate(displayIcon);
        if (string.IsNullOrEmpty(candidate))
        {
            var cmd = ParseUninstallCommand(uninstallString);
            if (cmd is not null && !cmd.IsMsiExec)
            {
                candidate = cmd.Executable;
            }
        }

        if (string.IsNullOrWhiteSpace(candidate))
        {
            return string.Empty;
        }

        var lastSlash = candidate.LastIndexOf('\\');
        return lastSlash > 2 ? candidate[..lastSlash] : string.Empty;
    }

    private static string CleanPathCandidate(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var cleaned = raw.Trim().Trim('"');
        var commaIdx = cleaned.LastIndexOf(',');
        if (commaIdx > 0)
        {
            cleaned = cleaned[..commaIdx].Trim().Trim('"');
        }

        return cleaned.Contains('\\', StringComparison.Ordinal) ? cleaned : string.Empty;
    }

    private static string GetString(Dictionary<string, object?> map, string key) =>
        map.TryGetValue(key, out var val) && val is not null ? Convert.ToString(val, CultureInfo.InvariantCulture) ?? string.Empty : string.Empty;

    private static int GetInt(Dictionary<string, object?> map, string key)
    {
        if (!map.TryGetValue(key, out var val) || val is null)
        {
            return 0;
        }

        return val switch
        {
            int i => i,
            long l => (int)l,
            string s when int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => 0
        };
    }

    private static long GetLong(Dictionary<string, object?> map, string key)
    {
        if (!map.TryGetValue(key, out var val) || val is null)
        {
            return 0;
        }

        return val switch
        {
            long l => l,
            int i => i,
            string s when long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => 0
        };
    }

    [GeneratedRegex(@"\{[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\}")]
    private static partial Regex GuidRegex();

    [GeneratedRegex(@"\.(exe|msi|bat|cmd|vbs)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ExecutableBoundaryRegex();
}
