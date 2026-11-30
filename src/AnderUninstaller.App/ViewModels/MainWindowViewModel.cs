using AnderUninstaller.App.Localization;
using AnderUninstaller.App.Services;
using AnderUninstaller.Core.Abstractions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AnderUninstaller.App.ViewModels;

public sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly IThemeService _themeService;
    private readonly IUacElevationService _uacService;

    public MainWindowViewModel(
        AppSessionState session,
        UninstallerViewModel uninstaller,
        ToolsHubViewModel tools,
        RestoreCenterViewModel restoreCenter,
        SettingsViewModel settings,
        HunterViewModel hunter,
        IThemeService themeService,
        IUacElevationService uacService)
    {
        Session = session ?? throw new ArgumentNullException(nameof(session));
        Uninstaller = uninstaller ?? throw new ArgumentNullException(nameof(uninstaller));
        Tools = tools ?? throw new ArgumentNullException(nameof(tools));
        RestoreCenter = restoreCenter ?? throw new ArgumentNullException(nameof(restoreCenter));
        Settings = settings ?? throw new ArgumentNullException(nameof(settings));
        Hunter = hunter ?? throw new ArgumentNullException(nameof(hunter));
        _themeService = themeService ?? throw new ArgumentNullException(nameof(themeService));
        _uacService = uacService ?? throw new ArgumentNullException(nameof(uacService));

        _currentViewModel = Uninstaller;
        _isAdministrator = _uacService.IsRunningAsAdministrator();
    }

    public AppSessionState Session { get; }
    public UninstallerViewModel Uninstaller { get; }
    public ToolsHubViewModel Tools { get; }
    public RestoreCenterViewModel RestoreCenter { get; }
    public SettingsViewModel Settings { get; }
    public HunterViewModel Hunter { get; }
    public static LocalizationService Loc => LocalizationService.Instance;

    public event EventHandler? HunterOverlayRequested;

    [ObservableProperty]
    private ObservableObject _currentViewModel;

    [ObservableProperty]
    private bool _isAdministrator;

    [RelayCommand]
    private void NavigateUninstaller() => CurrentViewModel = Uninstaller;

    [RelayCommand]
    private void NavigateTools()
    {
        CurrentViewModel = Tools;
        if (Tools.AutorunEntries.Count == 0)
        {
            _ = Tools.LoadAutorunsAsync();
        }
    }

    [RelayCommand]
    private void NavigateRestore()
    {
        CurrentViewModel = RestoreCenter;
        RestoreCenter.RefreshBackups();
    }

    [RelayCommand]
    private void NavigateSettings() => CurrentViewModel = Settings;

    [RelayCommand]
    private void LaunchHunterMode() => HunterOverlayRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void ToggleTheme()
    {
        _themeService.ToggleTheme();
        Settings.IsDarkTheme = _themeService.IsDarkTheme;
    }

    [RelayCommand]
    private void ToggleLanguage()
    {
        var next = Loc.CurrentLanguageCode == "es" ? "en" : "es";
        Loc.SetLanguage(next);
        Settings.SelectedLanguage = next;
    }

    [RelayCommand]
    private void RequestElevation()
    {
        if (!IsAdministrator)
        {
            _uacService.RequestElevation();
        }
    }

    [RelayCommand]
    private void CancelOperation() => Session.CancelCurrentOperation();
}
