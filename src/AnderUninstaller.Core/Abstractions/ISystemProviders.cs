using AnderUninstaller.Core.Models;

namespace AnderUninstaller.Core.Abstractions;

public interface ISystemRestoreProvider
{
    Task<(bool Created, string Message)> CreateRestorePointAsync(string description, CancellationToken cancellationToken = default);
}

public sealed record WindowsServiceInfo(
    string ServiceName,
    string DisplayName,
    string BinaryPath,
    string Status,
    string StartType);

public interface IServiceControllerProvider
{
    IReadOnlyList<WindowsServiceInfo> GetServices();
    Task<bool> StopServiceAsync(string serviceName, CancellationToken cancellationToken = default);
    Task<bool> DeleteServiceAsync(string serviceName, CancellationToken cancellationToken = default);
    Task<bool> SetServiceDisabledAsync(string serviceName, CancellationToken cancellationToken = default);
}

public sealed record ScheduledTaskInfo(
    string TaskPath,
    string TaskName,
    string ExecuteCommand,
    string Arguments,
    bool IsEnabled);

public interface IScheduledTaskProvider
{
    Task<IReadOnlyList<ScheduledTaskInfo>> GetTasksAsync(CancellationToken cancellationToken = default);
    Task<bool> DisableTaskAsync(string taskPath, CancellationToken cancellationToken = default);
    Task<bool> DeleteTaskAsync(string taskPath, CancellationToken cancellationToken = default);
}

public interface IStoreAppProvider
{
    Task<IReadOnlyList<InstalledProgram>> GetInstalledStoreAppsAsync(CancellationToken cancellationToken = default);
    Task<(bool Success, string Message)> UninstallStoreAppAsync(string packageFullName, CancellationToken cancellationToken = default);
}

public interface IUacElevationService
{
    bool IsRunningAsAdministrator();
    bool RequestElevation(string? launchArguments = null);
}

public interface IEnvironmentProvider
{
    string SystemDrive { get; }
    string WindowsDirectory { get; }
    string ProgramFilesDirectory { get; }
    string ProgramFilesX86Directory { get; }
    string ProgramDataDirectory { get; }
    string UserProfileDirectory { get; }
    string LocalAppDataDirectory { get; }
    string RoamingAppDataDirectory { get; }
    string TempDirectory { get; }
    string DesktopDirectory { get; }
    string CommonDesktopDirectory { get; }
    string StartMenuProgramsDirectory { get; }
    string CommonStartMenuProgramsDirectory { get; }
    string UserStartupDirectory { get; }
    string CommonStartupDirectory { get; }
    string BackupRootDirectory { get; }
    DateTime UtcNow { get; }
}

public interface IAppLogger
{
    void LogInfo(string message);
    void LogWarning(string message);
    void LogError(string message, Exception? exception = null);
}
