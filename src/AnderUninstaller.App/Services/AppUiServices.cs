using System.Windows;

namespace AnderUninstaller.App.Services;

public sealed class ThemeService : IThemeService
{
    private static readonly Uri LightUri = new("pack://application:,,,/Themes/LightTheme.xaml", UriKind.Absolute);
    private static readonly Uri DarkUri = new("pack://application:,,,/Themes/DarkTheme.xaml", UriKind.Absolute);

    public bool IsDarkTheme { get; private set; } = true;

    public void ApplyTheme(bool dark)
    {
        IsDarkTheme = dark;
        var app = Application.Current;
        if (app is null)
        {
            return;
        }

        var merged = app.Resources.MergedDictionaries;
        var existing = merged.FirstOrDefault(d =>
            d.Source is not null &&
            (d.Source.OriginalString.Contains("LightTheme.xaml", StringComparison.OrdinalIgnoreCase) ||
             d.Source.OriginalString.Contains("DarkTheme.xaml", StringComparison.OrdinalIgnoreCase)));

        var replacement = new ResourceDictionary { Source = dark ? DarkUri : LightUri };
        if (existing is not null)
        {
            var idx = merged.IndexOf(existing);
            merged[idx] = replacement;
        }
        else
        {
            merged.Insert(0, replacement);
        }
    }

    public void ToggleTheme() => ApplyTheme(!IsDarkTheme);
}

public sealed class WpfDialogService : IDialogService
{
    public bool Confirm(string title, string message, bool isWarning = false)
    {
        var result = MessageBox.Show(
            message,
            title,
            MessageBoxButton.YesNo,
            isWarning ? MessageBoxImage.Warning : MessageBoxImage.Question,
            MessageBoxResult.No);
        return result == MessageBoxResult.Yes;
    }

    public void ShowInfo(string title, string message) =>
        MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);

    public void ShowError(string title, string message) =>
        MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Error);

    public string? PickFolder(string description)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = description
        };
        return dlg.ShowDialog() == true ? dlg.FolderName : null;
    }

    public IReadOnlyList<string> PickFiles(string title)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = title,
            Multiselect = true
        };
        return dlg.ShowDialog() == true ? dlg.FileNames : [];
    }
}
