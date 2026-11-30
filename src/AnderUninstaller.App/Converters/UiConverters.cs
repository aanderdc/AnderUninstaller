using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using AnderUninstaller.Core.Models;

namespace AnderUninstaller.App.Converters;

public sealed class BytesToHumanConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not long bytes || bytes <= 0)
        {
            return "—";
        }

        if (bytes >= 1_073_741_824L)
        {
            return string.Create(culture, $"{bytes / 1_073_741_824.0:F2} GB");
        }

        if (bytes >= 1_048_576L)
        {
            return string.Create(culture, $"{bytes / 1_048_576.0:F1} MB");
        }

        if (bytes >= 1024L)
        {
            return string.Create(culture, $"{bytes / 1024.0:F0} KB");
        }

        return string.Create(culture, $"{bytes} B");
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var flag = value is bool b && b;
        if (Invert)
        {
            flag = !flag;
        }

        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class NullToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is null ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class ConfidenceToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush HighBrush = new(Color.FromRgb(16, 185, 129));
    private static readonly SolidColorBrush MediumBrush = new(Color.FromRgb(245, 158, 11));
    private static readonly SolidColorBrush LowBrush = new(Color.FromRgb(239, 68, 68));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        ConfidenceLevel.High => HighBrush,
        ConfidenceLevel.Medium => MediumBrush,
        ConfidenceLevel.Low => LowBrush,
        _ => MediumBrush
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is bool b && !b;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is bool b && !b;
}
