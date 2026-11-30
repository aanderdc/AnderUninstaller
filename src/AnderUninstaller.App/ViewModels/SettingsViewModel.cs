using System.IO;
using AnderUninstaller.App.Localization;
using AnderUninstaller.App.Services;
using AnderUninstaller.Core.Abstractions;
using AnderUninstaller.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AnderUninstaller.App.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly IThemeService _themeService;
    private readonly IEnvironmentProvider _environment;
    private readonly IProcessProvider _processProvider;
    private readonly IUacElevationService _uacService;
    private readonly AppSessionState _session;

    public SettingsViewModel(
        IThemeService themeService,
        IEnvironmentProvider environment,
        IProcessProvider processProvider,
        IUacElevationService uacService,
        AppSessionState session)
    {
        _themeService = themeService ?? throw new ArgumentNullException(nameof(themeService));
        _environment = environment ?? throw new ArgumentNullException(nameof(environment));
        _processProvider = processProvider ?? throw new ArgumentNullException(nameof(processProvider));
        _uacService = uacService ?? throw new ArgumentNullException(nameof(uacService));
        _session = session ?? throw new ArgumentNullException(nameof(session));

        _isDarkTheme = _themeService.IsDarkTheme;
        _selectedLanguage = LocalizationService.Instance.CurrentLanguageCode;
        _defaultScanMode = _session.DefaultScanMode;
        _isAdministrator = _uacService.IsRunningAsAdministrator();
    }

    public IReadOnlyList<string> AvailableLanguages { get; } = ["es", "en"];
    public IReadOnlyList<ScanMode> ScanModes { get; } = [ScanMode.Safe, ScanMode.Moderate, ScanMode.Advanced];

    [ObservableProperty]
    private bool _isDarkTheme;

    [ObservableProperty]
    private string _selectedLanguage;

    [ObservableProperty]
    private ScanMode _defaultScanMode;

    [ObservableProperty]
    private bool _isAdministrator;

    partial void OnIsDarkThemeChanged(bool value) => _themeService.ApplyTheme(value);

    partial void OnSelectedLanguageChanged(string value) => LocalizationService.Instance.SetLanguage(value);

    partial void OnDefaultScanModeChanged(ScanMode value) => _session.DefaultScanMode = value;

    [RelayCommand]
    private void OpenLogsFolder()
    {
        var logsDir = Path.Combine(_environment.LocalAppDataDirectory, "AnderUninstaller", "Logs");
        Directory.CreateDirectory(logsDir);
        _processProvider.OpenFolderInExplorer(logsDir);
    }

    [RelayCommand]
    private void OpenBackupsFolder()
    {
        Directory.CreateDirectory(_environment.BackupRootDirectory);
        _processProvider.OpenFolderInExplorer(_environment.BackupRootDirectory);
    }

    [RelayCommand]
    private void RequestElevation() => _uacService.RequestElevation();
}
