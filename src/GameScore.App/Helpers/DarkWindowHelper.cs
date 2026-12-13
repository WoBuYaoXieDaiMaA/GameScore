using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;

namespace GameScore.App.Helpers;

public static class DarkWindowHelper
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwcpRound = 2;

    private static ImageSource? _darkThemeIcon;
    private static ImageSource? _lightThemeIcon;

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public static void ApplyDarkChrome(Window window, bool resizable = true)
    {
        ApplyThemeWindowIcon(window);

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
        ApplyThemeWindowIcon(window);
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

    private static void ApplyThemeWindowIcon(Window window)
    {
        try
        {
            window.Icon = ThemeManager.IsLightTheme
                ? (_lightThemeIcon ??= RenderVectorGIcon(Colors.Black))
                : (_darkThemeIcon ??= RenderVectorGIcon(Colors.White));
        }
        catch
        {
            // Ignore if graphics context unavailable
        }
    }

    private static ImageSource RenderVectorGIcon(Color strokeColor)
    {
        const int sz = 64;
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            var geo = Geometry.Parse("M 18.0 6.0 A 8.5 8.5 0 1 0 20.5 12.0 L 12.8 12.0");
            var pen = new Pen(new SolidColorBrush(strokeColor), 4.2)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
                LineJoin = PenLineJoin.Round
            };
            dc.PushTransform(new ScaleTransform(sz / 24.0, sz / 24.0));
            dc.DrawGeometry(null, pen, geo);
            dc.Pop();
        }
        var rtb = new RenderTargetBitmap(sz, sz, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }
}
