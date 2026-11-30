using System.Text.RegularExpressions;
using AnderUninstaller.Core.Models;

namespace AnderUninstaller.Core.Security;

public sealed record SafetyCheckResult(bool IsAllowed, string Reason)
{
    public static SafetyCheckResult Allowed() => new(true, string.Empty);
    public static SafetyCheckResult Blocked(string reason) => new(false, reason);
}

public interface ISafetyWhitelistGuard
{
    SafetyCheckResult ValidateFileSystemPath(string? rawPath, bool allowWindowsMaintenanceSubpaths = false);
    SafetyCheckResult ValidateRegistryKey(RegistryHiveType hive, string? subKeyPath, bool isValueDeletion = false);
    SafetyCheckResult ValidateServiceName(string? serviceName);
    SafetyCheckResult ValidateScheduledTaskPath(string? taskPath);
}

/// <summary>
/// Enforces an immutable protection list of critical Windows paths, registry hives/keys,
/// and core services that must never be modified or deleted by AnderUninstaller.
/// </summary>
public sealed class SafetyWhitelistGuard : ISafetyWhitelistGuard
{
    private static readonly Regex DriveRootRegex = new(@"^[A-Za-z]:\\?$", RegexOptions.Compiled);
    private static readonly Regex UncRootRegex = new(@"^\\\\[^\\]+\\[^\\]+\\?$", RegexOptions.Compiled);

    private static readonly string[] ProtectedSystemFileNames =
    [
        "ntldr", "bootmgr", "bootnxt", "pagefile.sys", "hiberfil.sys", "swapfile.sys",
        "ntoskrnl.exe", "hal.dll", "winload.exe", "winload.efi", "explorer.exe",
        "cmd.exe", "powershell.exe", "regedit.exe", "lsass.exe", "csrss.exe",
        "smss.exe", "wininit.exe", "services.exe", "svchost.exe"
    ];

    private static readonly string[] ProtectedRootRelativePaths =
    [
        "windows\\system32",
        "windows\\syswow64",
        "windows\\winsxs",
        "windows\\boot",
        "windows\\servicing",
        "windows\\assembly",
        "windows\\microsoft.net",
        "windows\\inf",
        "windows\\fonts",
        "windows\\systemapps",
        "windows\\immersivecontrolpanel",
        "boot",
        "recovery",
        "system volume information",
        "program files\\windows defender",
        "program files\\windows defender advanced threat protection",
        "program files\\windowsapps",
        "program files\\windowspowershell",
        "program files\\windows nt",
        "program files\\windows security",
        "program files\\windows mail",
        "program files\\windows multimedia platform",
        "program files\\windows portable devices",
        "program files\\windows sidebar",
        "program files\\common files\\microsoft shared",
        "program files\\common files\\system",
        "program files\\internet explorer",
        "program files\\microsoft",
        "program files (x86)\\windows defender",
        "program files (x86)\\windowspowershell",
        "program files (x86)\\windows nt",
        "program files (x86)\\common files\\microsoft shared",
        "program files (x86)\\common files\\system",
        "program files (x86)\\internet explorer",
        "program files (x86)\\microsoft",
        "programdata\\microsoft\\windows defender",
        "programdata\\microsoft\\windows\\systemdata"
    ];

    private static readonly string[] ExactProtectedDirectories =
    [
        "windows",
        "program files",
        "program files (x86)",
        "programdata",
        "users",
        "$recycle.bin",
        "perflogs"
    ];

    private static readonly string[] AllowedWindowsMaintenanceSubpaths =
    [
        "windows\\temp",
        "windows\\softwaredistribution\\download",
        "windows\\logs\\cbs",
        "windows\\minidump"
    ];

    private static readonly string[] ProtectedRegistryPrefixes =
    [
        "HKEY_LOCAL_MACHINE\\SAM",
        "HKEY_LOCAL_MACHINE\\SECURITY",
        "HKEY_LOCAL_MACHINE\\HARDWARE",
        "HKEY_LOCAL_MACHINE\\BCD00000000",
        "HKEY_LOCAL_MACHINE\\SYSTEM\\CURRENTCONTROLSET\\CONTROL",
        "HKEY_LOCAL_MACHINE\\SYSTEM\\CURRENTCONTROLSET\\ENUM",
        "HKEY_LOCAL_MACHINE\\SYSTEM\\CURRENTCONTROLSET\\HARDWARE PROFILES",
        "HKEY_LOCAL_MACHINE\\SYSTEM\\CONTROLSET001\\CONTROL",
        "HKEY_LOCAL_MACHINE\\SYSTEM\\CONTROLSET002\\CONTROL",
        "HKEY_LOCAL_MACHINE\\SOFTWARE\\MICROSOFT\\WINDOWS NT\\CURRENTVERSION",
        "HKEY_LOCAL_MACHINE\\SOFTWARE\\MICROSOFT\\WINDOWS\\CURRENTVERSION\\COMPONENT BASED SERVICING",
        "HKEY_LOCAL_MACHINE\\SOFTWARE\\MICROSOFT\\WINDOWS\\CURRENTVERSION\\SIDEBYSIDE",
        "HKEY_LOCAL_MACHINE\\SOFTWARE\\MICROSOFT\\WINDOWS DEFENDER",
        "HKEY_LOCAL_MACHINE\\SOFTWARE\\MICROSOFT\\CRYPTOGRAPHY",
        "HKEY_LOCAL_MACHINE\\SOFTWARE\\POLICIES\\MICROSOFT\\WINDOWS DEFENDER"
    ];

    private static readonly string[] ExactProtectedRegistryKeys =
    [
        "HKEY_LOCAL_MACHINE",
        "HKEY_CURRENT_USER",
        "HKEY_CLASSES_ROOT",
        "HKEY_USERS",
        "HKEY_LOCAL_MACHINE\\SOFTWARE",
        "HKEY_LOCAL_MACHINE\\SOFTWARE\\MICROSOFT",
        "HKEY_LOCAL_MACHINE\\SOFTWARE\\MICROSOFT\\WINDOWS",
        "HKEY_LOCAL_MACHINE\\SOFTWARE\\MICROSOFT\\WINDOWS\\CURRENTVERSION",
        "HKEY_LOCAL_MACHINE\\SOFTWARE\\MICROSOFT\\WINDOWS\\CURRENTVERSION\\UNINSTALL",
        "HKEY_LOCAL_MACHINE\\SOFTWARE\\MICROSOFT\\WINDOWS\\CURRENTVERSION\\RUN",
        "HKEY_LOCAL_MACHINE\\SOFTWARE\\WOW6432NODE",
        "HKEY_LOCAL_MACHINE\\SOFTWARE\\WOW6432NODE\\MICROSOFT",
        "HKEY_LOCAL_MACHINE\\SOFTWARE\\WOW6432NODE\\MICROSOFT\\WINDOWS",
        "HKEY_LOCAL_MACHINE\\SOFTWARE\\WOW6432NODE\\MICROSOFT\\WINDOWS\\CURRENTVERSION",
        "HKEY_LOCAL_MACHINE\\SOFTWARE\\WOW6432NODE\\MICROSOFT\\WINDOWS\\CURRENTVERSION\\UNINSTALL",
        "HKEY_LOCAL_MACHINE\\SOFTWARE\\WOW6432NODE\\MICROSOFT\\WINDOWS\\CURRENTVERSION\\RUN",
        "HKEY_LOCAL_MACHINE\\SOFTWARE\\CLASSES",
        "HKEY_LOCAL_MACHINE\\SYSTEM",
        "HKEY_LOCAL_MACHINE\\SYSTEM\\CURRENTCONTROLSET",
        "HKEY_LOCAL_MACHINE\\SYSTEM\\CURRENTCONTROLSET\\SERVICES",
        "HKEY_CURRENT_USER\\SOFTWARE",
        "HKEY_CURRENT_USER\\SOFTWARE\\MICROSOFT",
        "HKEY_CURRENT_USER\\SOFTWARE\\MICROSOFT\\WINDOWS",
        "HKEY_CURRENT_USER\\SOFTWARE\\MICROSOFT\\WINDOWS\\CURRENTVERSION",
        "HKEY_CURRENT_USER\\SOFTWARE\\MICROSOFT\\WINDOWS\\CURRENTVERSION\\UNINSTALL",
        "HKEY_CURRENT_USER\\SOFTWARE\\MICROSOFT\\WINDOWS\\CURRENTVERSION\\RUN",
        "HKEY_CURRENT_USER\\SOFTWARE\\CLASSES"
    ];

    private static readonly HashSet<string> ProtectedCoreServices = new(StringComparer.OrdinalIgnoreCase)
    {
        "rpcss", "dcomlaunch", "lsm", "samss", "windefend", "eventlog", "plugplay",
        "bfe", "mpssvc", "wuauserv", "trustedinstaller", "winmgmt", "dhcp", "dnscache",
        "lanmanworkstation", "lanmanserver", "profsvc", "schedule", "cryptsvc",
        "bits", "nsi", "netman", "power", "brokerinfrastructure", "systemeventsbroker",
        "coremessagingregistrar", "securityhealthservice", "wscsvc", "wdnissvc",
        "gpsvc", "userprofileservice", "audiosrv", "wininit", "lsass"
    };

    public SafetyCheckResult ValidateFileSystemPath(string? rawPath, bool allowWindowsMaintenanceSubpaths = false)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return SafetyCheckResult.Blocked("Empty or whitespace path is not allowed.");
        }

        var normalized = NormalizeWindowsPath(rawPath);

        if (ContainsTraversalSegments(rawPath))
        {
            return SafetyCheckResult.Blocked($"Path traversal segments are forbidden: {rawPath}");
        }

        if (DriveRootRegex.IsMatch(normalized) || UncRootRegex.IsMatch(normalized))
        {
            return SafetyCheckResult.Blocked($"Root drive or share cannot be modified: {normalized}");
        }

        var withoutDrive = StripDrivePrefix(normalized).TrimEnd('\\');
        if (string.IsNullOrWhiteSpace(withoutDrive))
        {
            return SafetyCheckResult.Blocked($"Empty relative path after drive normalization: {normalized}");
        }

        var lower = withoutDrive.ToLowerInvariant();
        var fileName = ExtractFileName(lower);

        if (ProtectedSystemFileNames.Contains(fileName, StringComparer.OrdinalIgnoreCase))
        {
            return SafetyCheckResult.Blocked($"Protected core Windows binary or system file: {fileName}");
        }

        if (ExactProtectedDirectories.Contains(lower, StringComparer.OrdinalIgnoreCase))
        {
            return SafetyCheckResult.Blocked($"Top-level system directory is protected: {normalized}");
        }

        // Protect direct user profile root (e.g., Users\Alice) and AppData roots
        if (IsProtectedUserProfileContainer(lower))
        {
            return SafetyCheckResult.Blocked($"User profile or AppData root container is protected: {normalized}");
        }

        // Check Windows maintenance subpaths if explicitly permitted (e.g., Windows\Temp contents)
        if (lower.StartsWith("windows\\", StringComparison.Ordinal))
        {
            if (allowWindowsMaintenanceSubpaths && IsInsideAllowedWindowsMaintenance(lower))
            {
                return SafetyCheckResult.Allowed();
            }

            return SafetyCheckResult.Blocked($"Windows directory path is strictly protected: {normalized}");
        }

        foreach (var protectedPrefix in ProtectedRootRelativePaths)
        {
            if (lower.Equals(protectedPrefix, StringComparison.Ordinal) ||
                lower.StartsWith(protectedPrefix + "\\", StringComparison.Ordinal))
            {
                return SafetyCheckResult.Blocked($"Protected system path matched rule '{protectedPrefix}': {normalized}");
            }
        }

        return SafetyCheckResult.Allowed();
    }

    public SafetyCheckResult ValidateRegistryKey(RegistryHiveType hive, string? subKeyPath, bool isValueDeletion = false)
    {
        if (string.IsNullOrWhiteSpace(subKeyPath))
        {
            return SafetyCheckResult.Blocked("Registry subkey path cannot be empty.");
        }

        var cleanSubKey = NormalizeRegistrySubKey(subKeyPath);
        if (string.IsNullOrWhiteSpace(cleanSubKey))
        {
            return SafetyCheckResult.Blocked("Normalized registry subkey path is empty.");
        }

        var fullKey = $"{RegistryKeySnapshot.HivePrefix(hive)}\\{cleanSubKey}".ToUpperInvariant();

        // Value deletion inside Run keys is permitted (for Autorun Manager), while deleting the Run key itself is blocked.
        if (isValueDeletion && IsRunKey(fullKey))
        {
            return SafetyCheckResult.Allowed();
        }

        if (ExactProtectedRegistryKeys.Contains(fullKey, StringComparer.OrdinalIgnoreCase))
        {
            return SafetyCheckResult.Blocked($"Protected root or container registry key: {fullKey}");
        }

        foreach (var prefix in ProtectedRegistryPrefixes)
        {
            if (fullKey.Equals(prefix, StringComparison.OrdinalIgnoreCase) ||
                fullKey.StartsWith(prefix + "\\", StringComparison.OrdinalIgnoreCase))
            {
                return SafetyCheckResult.Blocked($"Critical Windows registry branch is protected: {fullKey}");
            }
        }

        // Protect core Windows services under HKLM\SYSTEM\CurrentControlSet\Services\<ServiceName>
        const string servicesPrefix = "HKEY_LOCAL_MACHINE\\SYSTEM\\CURRENTCONTROLSET\\SERVICES\\";
        if (fullKey.StartsWith(servicesPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var remainder = fullKey[servicesPrefix.Length..];
            var serviceName = remainder.Split('\\', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (!string.IsNullOrEmpty(serviceName) && ProtectedCoreServices.Contains(serviceName))
            {
                return SafetyCheckResult.Blocked($"Critical Windows service registry key is protected: {serviceName}");
            }
        }

        return SafetyCheckResult.Allowed();
    }

    public SafetyCheckResult ValidateServiceName(string? serviceName)
    {
        if (string.IsNullOrWhiteSpace(serviceName))
        {
            return SafetyCheckResult.Blocked("Service name cannot be empty.");
        }

        if (ProtectedCoreServices.Contains(serviceName.Trim()))
        {
            return SafetyCheckResult.Blocked($"Protected Windows core service cannot be modified: {serviceName}");
        }

        return SafetyCheckResult.Allowed();
    }

    public SafetyCheckResult ValidateScheduledTaskPath(string? taskPath)
    {
        if (string.IsNullOrWhiteSpace(taskPath))
        {
            return SafetyCheckResult.Blocked("Scheduled task path cannot be empty.");
        }

        var normalized = taskPath.Replace('/', '\\').Trim();
        if (normalized.StartsWith("\\Microsoft\\Windows\\", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("\\Microsoft\\Windows", StringComparison.OrdinalIgnoreCase))
        {
            return SafetyCheckResult.Blocked($"Built-in Windows scheduled task is protected: {taskPath}");
        }

        return SafetyCheckResult.Allowed();
    }

    public static string NormalizeWindowsPath(string path)
    {
        var trimmed = path.Trim().Trim('"').Replace('/', '\\');
        while (trimmed.Contains("\\\\", StringComparison.Ordinal) && !trimmed.StartsWith("\\\\", StringComparison.Ordinal))
        {
            trimmed = trimmed.Replace("\\\\", "\\", StringComparison.Ordinal);
        }

        if (trimmed.StartsWith("\\\\", StringComparison.Ordinal))
        {
            var rest = trimmed[2..];
            while (rest.Contains("\\\\", StringComparison.Ordinal))
            {
                rest = rest.Replace("\\\\", "\\", StringComparison.Ordinal);
            }

            trimmed = "\\\\" + rest;
        }

        return trimmed;
    }

    public static string NormalizeRegistrySubKey(string subKeyPath)
    {
        var normalized = subKeyPath.Trim().Replace('/', '\\').Trim('\\');
        while (normalized.Contains("\\\\", StringComparison.Ordinal))
        {
            normalized = normalized.Replace("\\\\", "\\", StringComparison.Ordinal);
        }

        return normalized;
    }

    private static bool ContainsTraversalSegments(string rawPath)
    {
        var segments = rawPath.Replace('/', '\\').Split('\\', StringSplitOptions.RemoveEmptyEntries);
        return segments.Any(segment => segment.Equals("..", StringComparison.Ordinal));
    }

    private static string StripDrivePrefix(string normalizedPath)
    {
        if (normalizedPath.Length >= 2 && char.IsLetter(normalizedPath[0]) && normalizedPath[1] == ':')
        {
            return normalizedPath[2..].TrimStart('\\');
        }

        return normalizedPath.TrimStart('\\');
    }

    private static string ExtractFileName(string path)
    {
        var lastSlash = path.LastIndexOf('\\');
        return lastSlash >= 0 ? path[(lastSlash + 1)..] : path;
    }

    private static bool IsProtectedUserProfileContainer(string lowerWithoutDrive)
    {
        var parts = lowerWithoutDrive.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || !parts[0].Equals("users", StringComparison.Ordinal))
        {
            return false;
        }

        // Users\<username>
        if (parts.Length <= 2)
        {
            return true;
        }

        // Users\<username>\AppData or Users\<username>\AppData\Local|Roaming|LocalLow
        if (parts.Length == 3 && parts[2] is "appdata" or "desktop" or "documents" or "downloads" or "pictures" or "music" or "videos")
        {
            return true;
        }

        if (parts.Length == 4 && parts[2] == "appdata" && parts[3] is "local" or "roaming" or "locallow")
        {
            return true;
        }

        // Users\<username>\AppData\Local\Microsoft or Microsoft\Windows
        if (parts.Length >= 5 && parts[2] == "appdata" && parts[4] == "microsoft")
        {
            if (parts.Length == 5)
            {
                return true;
            }

            if (parts.Length == 6 && parts[5] == "windows")
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsInsideAllowedWindowsMaintenance(string lowerWithoutDrive)
    {
        foreach (var allowed in AllowedWindowsMaintenanceSubpaths)
        {
            // Only files/subfolders INSIDE these maintenance folders are allowed, never the folder itself.
            if (lowerWithoutDrive.StartsWith(allowed + "\\", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsRunKey(string upperFullKey) =>
        upperFullKey is
            "HKEY_CURRENT_USER\\SOFTWARE\\MICROSOFT\\WINDOWS\\CURRENTVERSION\\RUN" or
            "HKEY_CURRENT_USER\\SOFTWARE\\MICROSOFT\\WINDOWS\\CURRENTVERSION\\RUNONCE" or
            "HKEY_LOCAL_MACHINE\\SOFTWARE\\MICROSOFT\\WINDOWS\\CURRENTVERSION\\RUN" or
            "HKEY_LOCAL_MACHINE\\SOFTWARE\\MICROSOFT\\WINDOWS\\CURRENTVERSION\\RUNONCE" or
            "HKEY_LOCAL_MACHINE\\SOFTWARE\\WOW6432NODE\\MICROSOFT\\WINDOWS\\CURRENTVERSION\\RUN" or
            "HKEY_LOCAL_MACHINE\\SOFTWARE\\WOW6432NODE\\MICROSOFT\\WINDOWS\\CURRENTVERSION\\RUNONCE";
}
