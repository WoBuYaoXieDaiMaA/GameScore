using System.Windows;
using System.Windows.Controls;

namespace GameScore.App.Views;

public partial class DarkTitleBar : UserControl
{
    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(DarkTitleBar),
            new PropertyMetadata(string.Empty, (d, e) => ((DarkTitleBar)d).TitleText.Text = e.NewValue as string ?? string.Empty));

    public static readonly DependencyProperty ShowMinMaxProperty =
        DependencyProperty.Register(nameof(ShowMinMax), typeof(bool), typeof(DarkTitleBar),
            new PropertyMetadata(true, (d, e) => ((DarkTitleBar)d).UpdateButtons()));

    public static readonly DependencyProperty ShowHeaderProperty =
        DependencyProperty.Register(nameof(ShowHeader), typeof(bool), typeof(DarkTitleBar),
            new PropertyMetadata(true, (d, e) => ((DarkTitleBar)d).UpdateHeaderVisibility()));

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public bool ShowMinMax
    {
        get => (bool)GetValue(ShowMinMaxProperty);
        set => SetValue(ShowMinMaxProperty, value);
    }

    public bool ShowHeader
    {
        get => (bool)GetValue(ShowHeaderProperty);
        set => SetValue(ShowHeaderProperty, value);
    }

    private Window? _hostWindow;

    public DarkTitleBar()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (Window.GetWindow(this) is { } w)
            {
                if (string.IsNullOrEmpty(Title))
                    TitleText.Text = w.Title;

                if (_hostWindow != w)
                {
                    if (_hostWindow is not null)
                        _hostWindow.StateChanged -= OnHostWindowStateChanged;
                    _hostWindow = w;
                    _hostWindow.StateChanged += OnHostWindowStateChanged;
                }
                UpdateMaximizeGlyph();
            }
            UpdateButtons();
            UpdateHeaderVisibility();
        };
        Unloaded += (_, _) =>
        {
            if (_hostWindow is not null)
            {
                _hostWindow.StateChanged -= OnHostWindowStateChanged;
                _hostWindow = null;
            }
        };
    }

    private void OnHostWindowStateChanged(object? sender, EventArgs e) => UpdateMaximizeGlyph();

    private void UpdateMaximizeGlyph()
    {
        bool maximized = _hostWindow?.WindowState == WindowState.Maximized;
        MaximizeIcon.Visibility = maximized ? Visibility.Collapsed : Visibility.Visible;
        RestoreIcon.Visibility = maximized ? Visibility.Visible : Visibility.Collapsed;
        MaxBtn.ToolTip = maximized ? "还原" : "最大化";
    }

    private void UpdateButtons()
    {
        var vis = ShowMinMax ? Visibility.Visible : Visibility.Collapsed;
        MinBtn.Visibility = vis;
        MaxBtn.Visibility = vis;
    }

    private void UpdateHeaderVisibility()
    {
        HeaderPanel.Visibility = ShowHeader ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is { } w)
            w.WindowState = WindowState.Minimized;
    }

    private void OnMaxRestoreClick(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is { } w)
            w.WindowState = w.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        Window.GetWindow(this)?.Close();
    }
}
