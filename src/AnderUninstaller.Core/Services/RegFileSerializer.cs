using System.Globalization;
using System.Text;
using AnderUninstaller.Core.Models;

namespace AnderUninstaller.Core.Services;

/// <summary>
/// Serializes and parses Windows Registry Editor Version 5.00 (.reg) files cleanly
/// for restorable backups and previews.
/// </summary>
public static class RegFileSerializer
{
    public const string RegHeader = "Windows Registry Editor Version 5.00";

    public static string Serialize(IEnumerable<RegistryKeySnapshot> snapshots)
    {
        ArgumentNullException.ThrowIfNull(snapshots);

        var sb = new StringBuilder();
        sb.AppendLine(RegHeader);
        sb.AppendLine();

        foreach (var snapshot in snapshots)
        {
            WriteSnapshotRecursive(sb, snapshot);
        }

        return sb.ToString();
    }

    public static IReadOnlyList<RegistryKeySnapshot> Parse(string regContent)
    {
        if (string.IsNullOrWhiteSpace(regContent))
        {
            return [];
        }

        var result = new List<RegistryKeySnapshot>();
        var lines = UnfoldContinuationLines(regContent);

        RegistryHiveType? currentHive = null;
        string? currentSubKey = null;
        List<RegistryValueEntry>? currentValues = null;

        void FlushCurrent()
        {
            if (currentHive is not null && currentSubKey is not null && currentValues is not null)
            {
                result.Add(new RegistryKeySnapshot(
                    currentHive.Value,
                    RegistryViewType.Registry64,
                    currentSubKey,
                    currentValues,
                    []));
            }
        }

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith(';') ||
                line.Equals(RegHeader, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                FlushCurrent();
                var fullKey = line[1..^1].Trim();
                if (TryParseKeyPath(fullKey, out var hive, out var subKey))
                {
                    currentHive = hive;
                    currentSubKey = subKey;
                    currentValues = [];
                }
                else
                {
                    currentHive = null;
                    currentSubKey = null;
                    currentValues = null;
                }

                continue;
            }

            if (currentValues is not null && TryParseValueLine(line, out var entry))
            {
                currentValues.Add(entry);
            }
        }

        FlushCurrent();
        return result;
    }

    private static void WriteSnapshotRecursive(StringBuilder sb, RegistryKeySnapshot snapshot)
    {
        sb.Append('[').Append(snapshot.FullPath).AppendLine("]");
        foreach (var value in snapshot.Values)
        {
            var nameToken = string.IsNullOrEmpty(value.Name)
                ? "@"
                : $"\"{EscapeString(value.Name)}\"";
            sb.Append(nameToken).Append('=').AppendLine(FormatValue(value));
        }

        sb.AppendLine();

        foreach (var child in snapshot.SubKeys)
        {
            WriteSnapshotRecursive(sb, child);
        }
    }

    private static string FormatValue(RegistryValueEntry entry) => entry.Kind switch
    {
        RegistryValueKindType.RegSz =>
            $"\"{EscapeString(Convert.ToString(entry.Value, CultureInfo.InvariantCulture) ?? string.Empty)}\"",
        RegistryValueKindType.RegDWord =>
            $"dword:{Convert.ToUInt32(entry.Value ?? 0, CultureInfo.InvariantCulture):x8}",
        RegistryValueKindType.RegQWord =>
            $"hex(b):{FormatHexBytes(BitConverter.GetBytes(Convert.ToUInt64(entry.Value ?? 0UL, CultureInfo.InvariantCulture)))}",
        RegistryValueKindType.RegBinary =>
            $"hex:{FormatHexBytes(entry.Value as byte[] ?? [])}",
        RegistryValueKindType.RegExpandSz =>
            $"hex(2):{FormatHexBytes(Encoding.Unicode.GetBytes((Convert.ToString(entry.Value, CultureInfo.InvariantCulture) ?? string.Empty) + "\0"))}",
        RegistryValueKindType.RegMultiSz =>
            $"hex(7):{FormatHexBytes(EncodeMultiSz(entry.Value as string[] ?? []))}",
        _ => "\"\""
    };

    private static byte[] EncodeMultiSz(string[] items)
    {
        var joined = items.Length == 0 ? "\0\0" : string.Join('\0', items) + "\0\0";
        return Encoding.Unicode.GetBytes(joined);
    }

    private static string FormatHexBytes(byte[] bytes) =>
        string.Join(',', bytes.Select(b => b.ToString("x2", CultureInfo.InvariantCulture)));

    private static string EscapeString(string input) =>
        input.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);

    private static string UnescapeString(string input)
    {
        var sb = new StringBuilder(input.Length);
        for (var i = 0; i < input.Length; i++)
        {
            if (input[i] == '\\' && i + 1 < input.Length)
            {
                sb.Append(input[i + 1]);
                i++;
            }
            else
            {
                sb.Append(input[i]);
            }
        }

        return sb.ToString();
    }

    private static List<string> UnfoldContinuationLines(string content)
    {
        var rawLines = content.Split(["\r\n", "\n"], StringSplitOptions.None);
        var unfolded = new List<string>(rawLines.Length);
        var buffer = new StringBuilder();

        foreach (var raw in rawLines)
        {
            var trimmedEnd = raw.TrimEnd();
            if (trimmedEnd.EndsWith('\\') && !trimmedEnd.EndsWith("\\\\", StringComparison.Ordinal))
            {
                buffer.Append(trimmedEnd[..^1].TrimStart());
            }
            else if (buffer.Length > 0)
            {
                buffer.Append(raw.TrimStart());
                unfolded.Add(buffer.ToString());
                buffer.Clear();
            }
            else
            {
                unfolded.Add(raw);
            }
        }

        if (buffer.Length > 0)
        {
            unfolded.Add(buffer.ToString());
        }

        return unfolded;
    }

    private static bool TryParseKeyPath(string fullPath, out RegistryHiveType hive, out string subKey)
    {
        var idx = fullPath.IndexOf('\\', StringComparison.Ordinal);
        if (idx <= 0 || idx >= fullPath.Length - 1)
        {
            hive = RegistryHiveType.LocalMachine;
            subKey = string.Empty;
            return false;
        }

        var prefix = fullPath[..idx].ToUpperInvariant();
        subKey = fullPath[(idx + 1)..];
        switch (prefix)
        {
            case "HKEY_LOCAL_MACHINE":
                hive = RegistryHiveType.LocalMachine;
                return true;
            case "HKEY_CURRENT_USER":
                hive = RegistryHiveType.CurrentUser;
                return true;
            case "HKEY_CLASSES_ROOT":
                hive = RegistryHiveType.ClassesRoot;
                return true;
            case "HKEY_USERS":
                hive = RegistryHiveType.Users;
                return true;
            default:
                hive = RegistryHiveType.LocalMachine;
                return false;
        }
    }

    private static bool TryParseValueLine(string line, out RegistryValueEntry entry)
    {
        entry = new RegistryValueEntry(string.Empty, RegistryValueKindType.None, null);

        string name;
        string rawValue;

        if (line.StartsWith("@=", StringComparison.Ordinal))
        {
            name = string.Empty;
            rawValue = line[2..].Trim();
        }
        else if (line.StartsWith('"'))
        {
            var endQuote = FindUnescapedQuote(line, 1);
            if (endQuote < 0 || endQuote + 1 >= line.Length || line[endQuote + 1] != '=')
            {
                return false;
            }

            name = UnescapeString(line[1..endQuote]);
            rawValue = line[(endQuote + 2)..].Trim();
        }
        else
        {
            return false;
        }

        if (rawValue.StartsWith('"') && rawValue.EndsWith('"') && rawValue.Length >= 2)
        {
            entry = new RegistryValueEntry(name, RegistryValueKindType.RegSz, UnescapeString(rawValue[1..^1]));
            return true;
        }

        if (rawValue.StartsWith("dword:", StringComparison.OrdinalIgnoreCase))
        {
            var hex = rawValue[6..].Trim();
            if (uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var dword))
            {
                entry = new RegistryValueEntry(name, RegistryValueKindType.RegDWord, unchecked((int)dword));
                return true;
            }
        }
        else if (rawValue.StartsWith("hex(b):", StringComparison.OrdinalIgnoreCase))
        {
            var bytes = ParseHexBytes(rawValue[7..]);
            if (bytes.Length == 8)
            {
                entry = new RegistryValueEntry(name, RegistryValueKindType.RegQWord, BitConverter.ToInt64(bytes, 0));
                return true;
            }
        }
        else if (rawValue.StartsWith("hex(2):", StringComparison.OrdinalIgnoreCase))
        {
            var bytes = ParseHexBytes(rawValue[7..]);
            var text = Encoding.Unicode.GetString(bytes).TrimEnd('\0');
            entry = new RegistryValueEntry(name, RegistryValueKindType.RegExpandSz, text);
            return true;
        }
        else if (rawValue.StartsWith("hex(7):", StringComparison.OrdinalIgnoreCase))
        {
            var bytes = ParseHexBytes(rawValue[7..]);
            var text = Encoding.Unicode.GetString(bytes).TrimEnd('\0');
            var items = string.IsNullOrEmpty(text) ? [] : text.Split('\0');
            entry = new RegistryValueEntry(name, RegistryValueKindType.RegMultiSz, items);
            return true;
        }
        else if (rawValue.StartsWith("hex:", StringComparison.OrdinalIgnoreCase))
        {
            var bytes = ParseHexBytes(rawValue[4..]);
            entry = new RegistryValueEntry(name, RegistryValueKindType.RegBinary, bytes);
            return true;
        }

        return false;
    }

    private static int FindUnescapedQuote(string line, int startIndex)
    {
        for (var i = startIndex; i < line.Length; i++)
        {
            if (line[i] == '\\')
            {
                i++;
                continue;
            }

            if (line[i] == '"')
            {
                return i;
            }
        }

        return -1;
    }

    private static byte[] ParseHexBytes(string csv)
    {
        if (string.IsNullOrWhiteSpace(csv))
        {
            return [];
        }

        var parts = csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var bytes = new List<byte>(parts.Length);
        foreach (var part in parts)
        {
            if (byte.TryParse(part, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
            {
                bytes.Add(b);
            }
        }

        return bytes.ToArray();
    }
}
