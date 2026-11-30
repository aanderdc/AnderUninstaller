namespace AnderUninstaller.Core.Models;

public enum CleanerToolKind
{
    AutorunManager,
    JunkFilesCleaner,
    BrowserCleaner,
    MicrosoftOfficeCleaner,
    WindowsCleaner,
    UsageTraceCleaner,
    SecureFileShredder,
    WindowsQuickTools
}

public enum AutorunSourceKind
{
    RegistryCurrentUserRun,
    RegistryLocalMachineRun,
    RegistryLocalMachineRun32,
    UserStartupFolder,
    CommonStartupFolder,
    ScheduledTask,
    WindowsService
}

public sealed record AutorunEntry
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Command { get; init; }
    public required AutorunSourceKind Source { get; init; }
    public required string Location { get; init; }
    public string Publisher { get; init; } = string.Empty;
    public bool IsEnabled { get; init; } = true;
}

public sealed class CleanerItem
{
    public required string Id { get; init; }
    public required CleanerToolKind Tool { get; init; }
    public required string Category { get; init; }
    public required string DisplayName { get; init; }
    public required string TargetPath { get; init; }
    public bool IsDirectory { get; init; }
    public bool IsRegistryEntry { get; init; }
    public RegistryHiveType? RegistryHive { get; init; }
    public RegistryViewType? RegistryView { get; init; }
    public string? RegistryValueName { get; init; }
    public long SizeBytes { get; init; }
    public bool RequiresExplicitConfirmation { get; init; }
    public bool IsSelected { get; set; } = true;
}

public sealed record CleanerScanResult(
    CleanerToolKind Tool,
    IReadOnlyList<CleanerItem> Items,
    long TotalBytes,
    IReadOnlyList<string> Warnings);

public sealed record CleanerExecutionResult(
    CleanerToolKind Tool,
    int ItemsProcessed,
    int ItemsSkipped,
    int ItemsFailed,
    long BytesReclaimed,
    string? BackupId,
    bool WasDryRun,
    IReadOnlyList<string> PlannedActions,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> Errors);

public enum SecureDeletePasses
{
    OnePass = 1,
    ThreePass = 3,
    SevenPass = 7
}

public sealed record WindowsQuickTool(
    string Id,
    string NameKey,
    string DescriptionKey,
    string Command,
    string Arguments,
    bool RequiresAdmin);
