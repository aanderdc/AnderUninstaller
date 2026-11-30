using AnderUninstaller.Core.Abstractions;

namespace AnderUninstaller.Tests.Fakes;

public sealed class FakeEnvironmentProvider : IEnvironmentProvider
{
    public string SystemDrive { get; set; } = "C:";
    public string WindowsDirectory { get; set; } = @"C:\Windows";
    public string ProgramFilesDirectory { get; set; } = @"C:\Program Files";
    public string ProgramFilesX86Directory { get; set; } = @"C:\Program Files (x86)";
    public string ProgramDataDirectory { get; set; } = @"C:\ProgramData";
    public string UserProfileDirectory { get; set; } = @"C:\Users\Ander";
    public string LocalAppDataDirectory { get; set; } = @"C:\Users\Ander\AppData\Local";
    public string RoamingAppDataDirectory { get; set; } = @"C:\Users\Ander\AppData\Roaming";
    public string TempDirectory { get; set; } = @"C:\Users\Ander\AppData\Local\Temp";
    public string DesktopDirectory { get; set; } = @"C:\Users\Ander\Desktop";
    public string CommonDesktopDirectory { get; set; } = @"C:\Users\Public\Desktop";
    public string StartMenuProgramsDirectory { get; set; } = @"C:\Users\Ander\AppData\Roaming\Microsoft\Windows\Start Menu\Programs";
    public string CommonStartMenuProgramsDirectory { get; set; } = @"C:\ProgramData\Microsoft\Windows\Start Menu\Programs";
    public string UserStartupDirectory { get; set; } = @"C:\Users\Ander\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Startup";
    public string CommonStartupDirectory { get; set; } = @"C:\ProgramData\Microsoft\Windows\Start Menu\Programs\Startup";
    public string BackupRootDirectory { get; set; } = @"C:\Users\Ander\AppData\Local\AnderUninstaller\Backups";
    public DateTime UtcNow { get; set; } = new(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);
}

public sealed class FakeAppLogger : IAppLogger
{
    public List<string> Infos { get; } = [];
    public List<string> Warnings { get; } = [];
    public List<string> Errors { get; } = [];

    public void LogInfo(string message) => Infos.Add(message);
    public void LogWarning(string message) => Warnings.Add(message);
    public void LogError(string message, Exception? exception = null) =>
        Errors.Add(exception is null ? message : $"{message}: {exception.Message}");
}
