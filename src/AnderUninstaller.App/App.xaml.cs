using System.Windows;
using System.Windows.Threading;
using AnderUninstaller.App.Localization;
using AnderUninstaller.App.Services;
using AnderUninstaller.App.ViewModels;
using AnderUninstaller.App.Views;
using AnderUninstaller.Core.Abstractions;
using AnderUninstaller.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace AnderUninstaller.App;

public partial class App : Application
{
    private IServiceProvider? _serviceProvider;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += OnDispatcherUnhandledException;

        var services = new ServiceCollection();
        services.AddAnderUninstallerCoreAndInfrastructure();

        // UI Services & ViewModels
        services.AddSingleton<IThemeService, ThemeService>();
        services.AddSingleton<IDialogService, WpfDialogService>();
        services.AddSingleton<AppSessionState>();
        services.AddSingleton<UninstallerViewModel>();
        services.AddSingleton<ToolsHubViewModel>();
        services.AddSingleton<RestoreCenterViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<HunterViewModel>();
        services.AddSingleton<MainWindowViewModel>();
        services.AddSingleton<MainWindow>();

        _serviceProvider = services.BuildServiceProvider();

        LocalizationService.Instance.SetLanguage("es");
        _serviceProvider.GetRequiredService<IThemeService>().ApplyTheme(dark: true);

        var mainWindow = _serviceProvider.GetRequiredService<MainWindow>();
        mainWindow.Show();

        var uninstallerVm = _serviceProvider.GetRequiredService<UninstallerViewModel>();
        _ = uninstallerVm.LoadProgramsAsync();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        (_serviceProvider as IDisposable)?.Dispose();
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        var logger = _serviceProvider?.GetService<IAppLogger>();
        logger?.LogError("Unhandled UI exception", e.Exception);
        MessageBox.Show(
            $"Unexpected error: {e.Exception.Message}\nDetails were saved to the local log file.",
            "AnderUninstaller",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }
}
