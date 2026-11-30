using System.Runtime.Versioning;
using AnderUninstaller.Core.Abstractions;
using AnderUninstaller.Core.Cleaners;
using AnderUninstaller.Core.Security;
using AnderUninstaller.Core.Services;
using AnderUninstaller.Infrastructure.FileSystem;
using AnderUninstaller.Infrastructure.Logging;
using AnderUninstaller.Infrastructure.Processes;
using AnderUninstaller.Infrastructure.Registry;
using AnderUninstaller.Infrastructure.System;
using Microsoft.Extensions.DependencyInjection;

namespace AnderUninstaller.Infrastructure;

[SupportedOSPlatform("windows")]
public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddAnderUninstallerCoreAndInfrastructure(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        var logDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AnderUninstaller",
            "Logs");

        // Logging & Environment
        services.AddSingleton<IAppLogger>(_ => new SerilogAppLogger(logDir));
        services.AddSingleton<IEnvironmentProvider, WindowsEnvironmentProvider>();
        services.AddSingleton<ISafetyWhitelistGuard, SafetyWhitelistGuard>();

        // OS Providers
        services.AddSingleton<IRegistryProvider, WindowsRegistryProvider>();
        services.AddSingleton<IFileSystemProvider, WindowsFileSystemProvider>();
        services.AddSingleton<IProcessProvider, WindowsProcessProvider>();
        services.AddSingleton<ISystemRestoreProvider, WmiSystemRestoreProvider>();
        services.AddSingleton<IServiceControllerProvider, WindowsServiceProvider>();
        services.AddSingleton<IScheduledTaskProvider, WindowsScheduledTaskProvider>();
        services.AddSingleton<IStoreAppProvider, PowerShellStoreAppProvider>();
        services.AddSingleton<IUacElevationService, WindowsUacElevationService>();

        // Core Domain Services
        services.AddSingleton<UninstallRegistryParser>();
        services.AddSingleton<BackupManager>();
        services.AddSingleton<LeftoverScanner>();
        services.AddSingleton<UninstallOrchestrator>();
        services.AddSingleton<SecureFileShredder>();

        // 8 Cleaning Tools
        services.AddSingleton<AutorunManagerService>();
        services.AddSingleton<JunkFilesCleaner>();
        services.AddSingleton<BrowserCleaner>();
        services.AddSingleton<OfficeCleaner>();
        services.AddSingleton<WindowsCleaner>();
        services.AddSingleton<UsageTraceCleaner>();
        services.AddSingleton<WindowsQuickToolsCatalog>();

        services.AddSingleton<ICleanerModule>(sp => sp.GetRequiredService<JunkFilesCleaner>());
        services.AddSingleton<ICleanerModule>(sp => sp.GetRequiredService<BrowserCleaner>());
        services.AddSingleton<ICleanerModule>(sp => sp.GetRequiredService<OfficeCleaner>());
        services.AddSingleton<ICleanerModule>(sp => sp.GetRequiredService<WindowsCleaner>());
        services.AddSingleton<ICleanerModule>(sp => sp.GetRequiredService<UsageTraceCleaner>());

        return services;
    }
}
