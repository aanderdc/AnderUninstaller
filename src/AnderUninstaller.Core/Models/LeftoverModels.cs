namespace AnderUninstaller.Core.Models;

public enum ScanMode
{
    Safe,
    Moderate,
    Advanced
}

public enum LeftoverCategory
{
    File,
    Directory,
    RegistryKey,
    RegistryValue,
    Shortcut,
    WindowsService,
    ScheduledTask
}

public enum ConfidenceLevel
{
    High,
    Medium,
    Low
}

public sealed class LeftoverItem
{
    public required string Id { get; init; }
    public required LeftoverCategory Category { get; init; }
    public required string Path { get; init; }
    public string? ValueName { get; init; }
    public RegistryHiveType? RegistryHive { get; init; }
    public RegistryViewType? RegistryView { get; init; }
    public required ConfidenceLevel Confidence { get; init; }
    public required string Reason { get; init; }
    public long SizeBytes { get; init; }
    public string PreviewText { get; init; } = string.Empty;
    public bool IsSelected { get; set; }
}
