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

    public DarkTitleBar()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (string.IsNullOrEmpty(Title) && Window.GetWindow(this) is { } w)
                TitleText.Text = w.Title;
            UpdateButtons();
        };
    }

    private void UpdateButtons()
    {
        var vis = ShowMinMax ? Visibility.Visible : Visibility.Collapsed;
        MinBtn.Visibility = vis;
        MaxBtn.Visibility = vis;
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
