using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Shell;

namespace GameScore.App.Helpers;

public static class DarkWindowHelper
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwcpRound = 2;

    private static BitmapFrame? _appIcon;

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public static void ApplyDarkChrome(Window window, bool resizable = true)
    {
        try
        {
            _appIcon ??= BitmapFrame.Create(new Uri("pack://application:,,,/Assets/AppIcon.ico", UriKind.Absolute));
            if (window.Icon is null)
                window.Icon = _appIcon;
        }
        catch
        {
            // Ignore if icon resource unavailable in test harness
        }

        var chrome = new WindowChrome
        {
            CaptionHeight = 36,
            CornerRadius = new CornerRadius(0),
            GlassFrameThickness = new Thickness(0),
            ResizeBorderThickness = resizable ? new Thickness(6) : new Thickness(0),
            UseAeroCaptionButtons = false
        };
        WindowChrome.SetWindowChrome(window, chrome);

        window.SourceInitialized += (_, _) =>
        {
            UpdateDwmTheme(window);
        };

        if (resizable)
        {
            window.StateChanged += (_, _) =>
            {
                window.BorderThickness = window.WindowState == WindowState.Maximized
                    ? new Thickness(7)
                    : new Thickness(0);
            };
        }
    }

    public static void UpdateDwmTheme(Window window)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            int dark = ThemeManager.IsLightTheme ? 0 : 1;
            DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int));
            int round = DwmwcpRound;
            DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref round, sizeof(int));
        }
        catch
        {
            // Safe fallback on older Windows versions
        }
    }
}
