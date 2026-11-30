namespace AnderUninstaller.Core.Models;

public enum ProgramSource
{
    RegistryMachine64,
    RegistryMachine32,
    RegistryUser64,
    RegistryUser32,
    MicrosoftStore
}

public sealed record UninstallCommand(
    string Executable,
    string Arguments,
    bool IsMsiExec,
    string? ProductCode = null);

public sealed record InstalledProgram
{
    public required string Id { get; init; }
    public required string DisplayName { get; init; }
    public string Version { get; init; } = string.Empty;
    public string Publisher { get; init; } = string.Empty;
    public long EstimatedSizeBytes { get; init; }
    public DateTime? InstallDate { get; init; }
    public string InstallLocation { get; init; } = string.Empty;
    public string UninstallString { get; init; } = string.Empty;
    public string QuietUninstallString { get; init; } = string.Empty;
    public string DisplayIcon { get; init; } = string.Empty;
    public string RegistryKeyPath { get; init; } = string.Empty;
    public RegistryHiveType RegistryHive { get; init; } = RegistryHiveType.LocalMachine;
    public RegistryViewType RegistryView { get; init; } = RegistryViewType.Registry64;
    public ProgramSource Source { get; init; } = ProgramSource.RegistryMachine64;
    public bool IsSystemComponent { get; init; }
    public string? PackageFullName { get; init; }
    public string? ProductCode { get; init; }
}
