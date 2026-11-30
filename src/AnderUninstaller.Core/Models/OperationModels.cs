namespace AnderUninstaller.Core.Models;

public sealed record OperationProgress(
    string Stage,
    string Message,
    double Percentage);

public enum UninstallStep
{
    BackupAndRestorePoint,
    NativeUninstaller,
    LeftoverScan,
    LeftoverCleanup
}

public sealed record UninstallOptions
{
    public ScanMode ScanMode { get; init; } = ScanMode.Moderate;
    public bool CreateRestorePoint { get; init; } = true;
    public bool CreateRegistryBackup { get; init; } = true;
    public bool UseQuietUninstallIfAvailable { get; init; }
    public bool DryRun { get; init; }
    public bool ForcedUninstall { get; init; }
}

public sealed record DeletionSummary(
    int DeletedCount,
    int SkippedProtectedCount,
    int FailedCount,
    long BytesReclaimed,
    string? BackupId,
    bool WasDryRun,
    IReadOnlyList<string> PlannedActions,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> Errors);

public sealed record UninstallPreparationResult(
    bool Success,
    bool RestorePointCreated,
    string? RegistryBackupId,
    int? NativeUninstallerExitCode,
    IReadOnlyList<LeftoverItem> DiscoveredLeftovers,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> Errors);

public sealed record HunterTarget(
    int ProcessId,
    string ProcessName,
    string ExecutablePath,
    string WindowTitle,
    string? ShortcutTargetPath = null);

public sealed record HunterMatchResult(
    HunterTarget Target,
    InstalledProgram? MatchedProgram,
    IReadOnlyList<AutorunEntry> MatchedAutorunEntries,
    string? InstallFolder);
