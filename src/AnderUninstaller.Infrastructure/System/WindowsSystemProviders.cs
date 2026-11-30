using System.Diagnostics;
using System.Globalization;
using System.Management;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text.Json;
using System.Text.RegularExpressions;
using AnderUninstaller.Core.Abstractions;
using AnderUninstaller.Core.Models;
using Microsoft.Win32;

namespace AnderUninstaller.Infrastructure.System;

[SupportedOSPlatform("windows")]
public sealed class WmiSystemRestoreProvider : ISystemRestoreProvider
{
    private readonly IAppLogger _logger;

    public WmiSystemRestoreProvider(IAppLogger logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public Task<(bool Created, string Message)> CreateRestorePointAsync(string description, CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var scope = new ManagementScope(@"\\localhost\root\default");
                scope.Connect();
                using var srClass = new ManagementClass(scope, new ManagementPath("SystemRestore"), new ObjectGetOptions());
                using var inParams = srClass.GetMethodParameters("CreateRestorePoint");
                inParams["Description"] = description;
                inParams["RestorePointType"] = 1; // APPLICATION_UNINSTALL
                inParams["EventType"] = 100;      // BEGIN_SYSTEM_CHANGE

                using var outParams = srClass.InvokeMethod("CreateRestorePoint", inParams, null);
                var retCode = Convert.ToUInt32(outParams?["ReturnValue"] ?? 1u, CultureInfo.InvariantCulture);
                if (retCode == 0)
                {
                    _logger.LogInfo($"Created Windows System Restore point: {description}");
                    return (true, "Restore point created successfully.");
                }

                return (false, $"WMI CreateRestorePoint returned error code {retCode} (ensure System Protection is enabled and running as Administrator).");
            }
            catch (Exception ex)
            {
                _logger.LogWarning($"Could not create System Restore point: {ex.Message}");
                return (false, ex.Message);
            }
        }, cancellationToken);
    }
}

[SupportedOSPlatform("windows")]
public sealed class WindowsServiceProvider : IServiceControllerProvider
{
    private readonly IProcessProvider _processProvider;
    private readonly IAppLogger _logger;

    public WindowsServiceProvider(IProcessProvider processProvider, IAppLogger logger)
    {
        _processProvider = processProvider ?? throw new ArgumentNullException(nameof(processProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public IReadOnlyList<WindowsServiceInfo> GetServices()
    {
        var results = new List<WindowsServiceInfo>();
        try
        {
            foreach (var sc in ServiceController.GetServices())
            {
                using (sc)
                {
                    var imagePath = ReadServiceImagePath(sc.ServiceName);
                    results.Add(new WindowsServiceInfo(
                        sc.ServiceName,
                        sc.DisplayName,
                        imagePath,
                        sc.Status.ToString(),
                        sc.StartType.ToString()));
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning($"Unable to enumerate Windows services: {ex.Message}");
        }

        return results;
    }

    public Task<bool> StopServiceAsync(string serviceName, CancellationToken cancellationToken = default) =>
        Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var sc = new ServiceController(serviceName);
                if (sc.Status is ServiceControllerStatus.Running or ServiceControllerStatus.StartPending)
                {
                    sc.Stop();
                    sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15));
                }

                return true;
            }
            catch (Exception ex)
            {
                _logger.LogWarning($"Failed to stop service '{serviceName}': {ex.Message}");
                return false;
            }
        }, cancellationToken);

    public async Task<bool> DeleteServiceAsync(string serviceName, CancellationToken cancellationToken = default)
    {
        var res = await _processProvider.RunAndWaitAsync("sc.exe", $"delete \"{serviceName}\"", captureOutput: true, cancellationToken);
        return res.ExitCode == 0;
    }

    public async Task<bool> SetServiceDisabledAsync(string serviceName, CancellationToken cancellationToken = default)
    {
        var res = await _processProvider.RunAndWaitAsync("sc.exe", $"config \"{serviceName}\" start= disabled", captureOutput: true, cancellationToken);
        return res.ExitCode == 0;
    }

    private static string ReadServiceImagePath(string serviceName)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{serviceName}", false);
            return key?.GetValue("ImagePath")?.ToString() ?? string.Empty;
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }
}

[SupportedOSPlatform("windows")]
public sealed class WindowsScheduledTaskProvider : IScheduledTaskProvider
{
    private readonly IProcessProvider _processProvider;
    private readonly IAppLogger _logger;

    public WindowsScheduledTaskProvider(IProcessProvider processProvider, IAppLogger logger)
    {
        _processProvider = processProvider ?? throw new ArgumentNullException(nameof(processProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<IReadOnlyList<ScheduledTaskInfo>> GetTasksAsync(CancellationToken cancellationToken = default)
    {
        var results = new List<ScheduledTaskInfo>();
        try
        {
            const string psScript =
                "Get-ScheduledTask | ForEach-Object { $a = $_.Actions | Select-Object -First 1; [PSCustomObject]@{ TaskPath = $_.TaskPath + $_.TaskName; TaskName = $_.TaskName; Execute = if ($a.Execute) { $a.Execute } else { '' }; Arguments = if ($a.Arguments) { $a.Arguments } else { '' }; Enabled = ($_.State -ne 'Disabled') } } | ConvertTo-Json -Compress";

            var exec = await _processProvider.RunAndWaitAsync(
                "powershell.exe",
                $"-NoProfile -NonInteractive -Command \"{psScript}\"",
                captureOutput: true,
                cancellationToken);

            if (exec.ExitCode != 0 || string.IsNullOrWhiteSpace(exec.StandardOutput))
            {
                return results;
            }

            using var doc = JsonDocument.Parse(exec.StandardOutput);
            var root = doc.RootElement;
            var items = root.ValueKind == JsonValueKind.Array ? root.EnumerateArray() : new[] { root }.AsEnumerable();

            foreach (var el in items)
            {
                var taskPath = el.TryGetProperty("TaskPath", out var tp) ? tp.GetString() ?? string.Empty : string.Empty;
                var taskName = el.TryGetProperty("TaskName", out var tn) ? tn.GetString() ?? string.Empty : string.Empty;
                var execute = el.TryGetProperty("Execute", out var exProp) ? exProp.GetString() ?? string.Empty : string.Empty;
                var args = el.TryGetProperty("Arguments", out var arProp) ? arProp.GetString() ?? string.Empty : string.Empty;
                var enabled = el.TryGetProperty("Enabled", out var enProp) && enProp.GetBoolean();

                if (!string.IsNullOrWhiteSpace(taskPath))
                {
                    results.Add(new ScheduledTaskInfo(taskPath, taskName, execute, args, enabled));
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning($"Unable to enumerate scheduled tasks: {ex.Message}");
        }

        return results;
    }

    public async Task<bool> DisableTaskAsync(string taskPath, CancellationToken cancellationToken = default)
    {
        var res = await _processProvider.RunAndWaitAsync("schtasks.exe", $"/Change /TN \"{taskPath}\" /DISABLE", captureOutput: true, cancellationToken);
        return res.ExitCode == 0;
    }

    public async Task<bool> DeleteTaskAsync(string taskPath, CancellationToken cancellationToken = default)
    {
        var res = await _processProvider.RunAndWaitAsync("schtasks.exe", $"/Delete /TN \"{taskPath}\" /F", captureOutput: true, cancellationToken);
        return res.ExitCode == 0;
    }
}

[SupportedOSPlatform("windows")]
public sealed partial class PowerShellStoreAppProvider : IStoreAppProvider
{
    private readonly IProcessProvider _processProvider;
    private readonly IAppLogger _logger;

    public PowerShellStoreAppProvider(IProcessProvider processProvider, IAppLogger logger)
    {
        _processProvider = processProvider ?? throw new ArgumentNullException(nameof(processProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<IReadOnlyList<InstalledProgram>> GetInstalledStoreAppsAsync(CancellationToken cancellationToken = default)
    {
        var apps = new List<InstalledProgram>();
        try
        {
            const string script =
                "Get-AppxPackage | Where-Object { -not $_.IsFramework -and -not $_.NonRemovable } | Select-Object Name, PackageFullName, Publisher, Version, InstallLocation | ConvertTo-Json -Compress";

            var exec = await _processProvider.RunAndWaitAsync(
                "powershell.exe",
                $"-NoProfile -NonInteractive -Command \"{script}\"",
                captureOutput: true,
                cancellationToken);

            if (exec.ExitCode != 0 || string.IsNullOrWhiteSpace(exec.StandardOutput))
            {
                return apps;
            }

            using var doc = JsonDocument.Parse(exec.StandardOutput);
            var root = doc.RootElement;
            var items = root.ValueKind == JsonValueKind.Array ? root.EnumerateArray() : new[] { root }.AsEnumerable();

            foreach (var el in items)
            {
                var name = el.TryGetProperty("Name", out var n) ? n.GetString() ?? string.Empty : string.Empty;
                var fullName = el.TryGetProperty("PackageFullName", out var f) ? f.GetString() ?? string.Empty : string.Empty;
                var publisher = el.TryGetProperty("Publisher", out var p) ? p.GetString() ?? string.Empty : string.Empty;
                var version = el.TryGetProperty("Version", out var v) ? v.GetString() ?? string.Empty : string.Empty;
                var location = el.TryGetProperty("InstallLocation", out var l) ? l.GetString() ?? string.Empty : string.Empty;

                if (string.IsNullOrWhiteSpace(fullName))
                {
                    continue;
                }

                apps.Add(new InstalledProgram
                {
                    Id = $"store:{fullName}",
                    DisplayName = string.IsNullOrWhiteSpace(name) ? fullName : name,
                    Version = version,
                    Publisher = CleanPublisherCn(publisher),
                    InstallLocation = location,
                    Source = ProgramSource.MicrosoftStore,
                    PackageFullName = fullName
                });
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning($"Unable to list Microsoft Store apps: {ex.Message}");
        }

        return apps.OrderBy(a => a.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<(bool Success, string Message)> UninstallStoreAppAsync(string packageFullName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(packageFullName) || !ValidPackageNameRegex().IsMatch(packageFullName))
        {
            return (false, "Invalid Microsoft Store package identifier.");
        }

        var exec = await _processProvider.RunAndWaitAsync(
            "powershell.exe",
            $"-NoProfile -NonInteractive -Command \"Remove-AppxPackage -Package '{packageFullName}' -ErrorAction Stop\"",
            captureOutput: true,
            cancellationToken);

        return exec.ExitCode == 0
            ? (true, "Microsoft Store package removed.")
            : (false, string.IsNullOrWhiteSpace(exec.StandardError) ? exec.StandardOutput : exec.StandardError);
    }

    private static string CleanPublisherCn(string publisher)
    {
        if (publisher.StartsWith("CN=", StringComparison.OrdinalIgnoreCase))
        {
            var comma = publisher.IndexOf(',', StringComparison.Ordinal);
            return comma > 3 ? publisher[3..comma] : publisher[3..];
        }

        return publisher;
    }

    [GeneratedRegex(@"^[A-Za-z0-9._\-]+$")]
    private static partial Regex ValidPackageNameRegex();
}

[SupportedOSPlatform("windows")]
public sealed class WindowsUacElevationService : IUacElevationService
{
    public bool IsRunningAsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }

    public bool RequestElevation(string? launchArguments = null)
    {
        var exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath))
        {
            return false;
        }

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = launchArguments ?? string.Empty,
                UseShellExecute = true,
                Verb = "runas"
            };
            Process.Start(startInfo);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}

public sealed class WindowsEnvironmentProvider : IEnvironmentProvider
{
    public string SystemDrive => Path.GetPathRoot(Environment.SystemDirectory)?.TrimEnd('\\') ?? "C:";
    public string WindowsDirectory => Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    public string ProgramFilesDirectory => Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
    public string ProgramFilesX86Directory => Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
    public string ProgramDataDirectory => Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
    public string UserProfileDirectory => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    public string LocalAppDataDirectory => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    public string RoamingAppDataDirectory => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    public string TempDirectory => Path.GetTempPath().TrimEnd('\\');
    public string DesktopDirectory => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    public string CommonDesktopDirectory => Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
    public string StartMenuProgramsDirectory => Environment.GetFolderPath(Environment.SpecialFolder.Programs);
    public string CommonStartMenuProgramsDirectory => Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms);
    public string UserStartupDirectory => Environment.GetFolderPath(Environment.SpecialFolder.Startup);
    public string CommonStartupDirectory => Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup);
    public string BackupRootDirectory => Path.Combine(LocalAppDataDirectory, "AnderUninstaller", "Backups");
    public DateTime UtcNow => DateTime.UtcNow;
}
