namespace AnderUninstaller.Core.Models;

public enum BackupOperationType
{
    UninstallLeftovers,
    ForcedUninstall,
    AutorunChange,
    CleanerOperation
}

public sealed record BackedUpFileEntry(
    string OriginalPath,
    string BackupRelativePath,
    bool IsDirectory,
    long SizeBytes);

public sealed record BackupManifest
{
    public required string BackupId { get; init; }
    public required string Title { get; init; }
    public required BackupOperationType OperationType { get; init; }
    public required DateTime CreatedUtc { get; init; }
    public string? RegistryBackupFile { get; init; }
    public IReadOnlyList<BackedUpFileEntry> Files { get; init; } = [];
    public IReadOnlyList<string> RegistryKeysBackedUp { get; init; } = [];
    public bool IsDryRunSnapshot { get; init; }
}

public sealed record RestoreResult(
    bool Success,
    int FilesRestored,
    int RegistryKeysRestored,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> Errors);
