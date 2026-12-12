using System.Windows;

namespace GameScore.App.Helpers;

public static class ThemeManager
{
    private const string DarkPaletteUri = "Styles/DarkPalette.xaml";
    private const string LightPaletteUri = "Styles/LightPalette.xaml";

    public static string CurrentTheme { get; private set; } = "Dark";
    public static bool IsLightTheme => string.Equals(CurrentTheme, "Light", StringComparison.OrdinalIgnoreCase);

    public static void ApplyTheme(string? themeName)
    {
        var normalized = string.Equals(themeName?.Trim(), "Light", StringComparison.OrdinalIgnoreCase)
            ? "Light"
            : "Dark";

        CurrentTheme = normalized;

        var app = Application.Current;
        if (app is null) return;

        var merged = app.Resources.MergedDictionaries;
        var targetUri = new Uri(normalized == "Light" ? LightPaletteUri : DarkPaletteUri, UriKind.Relative);
        var newDict = new ResourceDictionary { Source = targetUri };

        int paletteIndex = -1;
        for (int i = 0; i < merged.Count; i++)
        {
            var src = merged[i].Source?.OriginalString ?? string.Empty;
            if (src.EndsWith("DarkPalette.xaml", StringComparison.OrdinalIgnoreCase) ||
                src.EndsWith("LightPalette.xaml", StringComparison.OrdinalIgnoreCase))
            {
                paletteIndex = i;
                break;
            }
        }

        if (paletteIndex >= 0)
            merged[paletteIndex] = newDict;
        else
            merged.Insert(0, newDict);

        foreach (Window win in app.Windows)
            DarkWindowHelper.UpdateDwmTheme(win);
    }
}
