using System.ComponentModel;
using System.Globalization;
using System.Resources;

namespace AnderUninstaller.App.Localization;

public sealed class LocalizationService : INotifyPropertyChanged
{
    private readonly ResourceManager _resourceManager =
        new("AnderUninstaller.App.Localization.Strings", typeof(LocalizationService).Assembly);

    private CultureInfo _currentCulture = CultureInfo.GetCultureInfo("es");

    public event PropertyChangedEventHandler? PropertyChanged;

    public static LocalizationService Instance { get; } = new();

    public string CurrentLanguageCode => _currentCulture.TwoLetterISOLanguageName;

    public string this[string key] =>
        _resourceManager.GetString(key, _currentCulture) ?? key;

    public string Format(string key, params object[] args) =>
        string.Format(_currentCulture, this[key], args);

    public void SetLanguage(string languageCode)
    {
        var normalized = languageCode.Equals("en", StringComparison.OrdinalIgnoreCase) ? "en" : "es";
        _currentCulture = CultureInfo.GetCultureInfo(normalized);
        CultureInfo.CurrentUICulture = _currentCulture;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentLanguageCode)));
    }
}
