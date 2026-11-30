namespace AnderUninstaller.App.Services;

public interface IThemeService
{
    bool IsDarkTheme { get; }
    void ApplyTheme(bool dark);
    void ToggleTheme();
}

public interface IDialogService
{
    bool Confirm(string title, string message, bool isWarning = false);
    void ShowInfo(string title, string message);
    void ShowError(string title, string message);
    string? PickFolder(string description);
    IReadOnlyList<string> PickFiles(string title);
}
