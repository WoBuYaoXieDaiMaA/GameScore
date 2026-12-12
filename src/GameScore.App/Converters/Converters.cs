using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GameScore.App.Converters;

public class NullOrEmptyToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool isEmpty = value is null || (value is string s && string.IsNullOrWhiteSpace(s));
        if (Invert) isEmpty = !isEmpty;
        return isEmpty ? Visibility.Collapsed : Visibility.Visible;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public class BoolToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool flag = value is bool b && b;
        if (Invert) flag = !flag;
        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public class ScoreToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush DarkGold = new(Color.FromRgb(245, 183, 79));
    private static readonly SolidColorBrush DarkGreen = new(Color.FromRgb(74, 210, 149));
    private static readonly SolidColorBrush DarkBlue = new(Color.FromRgb(96, 165, 250));
    private static readonly SolidColorBrush DarkOrange = new(Color.FromRgb(240, 128, 100));
    private static readonly SolidColorBrush DarkMuted = new(Color.FromRgb(120, 136, 160));

    private static readonly SolidColorBrush LightGold = new(Color.FromRgb(217, 119, 6));
    private static readonly SolidColorBrush LightGreen = new(Color.FromRgb(5, 150, 105));
    private static readonly SolidColorBrush LightBlue = new(Color.FromRgb(37, 99, 235));
    private static readonly SolidColorBrush LightOrange = new(Color.FromRgb(234, 88, 12));
    private static readonly SolidColorBrush LightMuted = new(Color.FromRgb(100, 116, 139));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool forceDarkSurface = parameter is string s &&
                                string.Equals(s, "DarkSurface", StringComparison.OrdinalIgnoreCase);
        bool light = !forceDarkSurface && Helpers.ThemeManager.IsLightTheme;
        if (value is double score)
        {
            if (score >= 90) return light ? LightGold : DarkGold;
            if (score >= 80) return light ? LightGreen : DarkGreen;
            if (score >= 70) return light ? LightBlue : DarkBlue;
            return light ? LightOrange : DarkOrange;
        }
        return light ? LightMuted : DarkMuted;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public class CoverPathToImageSourceConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string path || string.IsNullOrWhiteSpace(path))
            return null;

        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 360;
            if (Uri.TryCreate(path, UriKind.Absolute, out var uri) && (uri.Scheme == "http" || uri.Scheme == "https"))
            {
                bmp.UriSource = uri;
            }
            else if (File.Exists(path))
            {
                bmp.UriSource = new Uri(path, UriKind.Absolute);
            }
            else
            {
                return null;
            }
            bmp.EndInit();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
