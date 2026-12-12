using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using GameScore.App.Helpers;

namespace GameScore.App.Views;

public enum DarkDialogKind
{
    Info,
    Question,
    Warning,
    Error
}

public partial class DarkMessageDialog : Window
{
    public DarkMessageDialog(
        string title,
        string message,
        DarkDialogKind kind,
        bool showCancel,
        string confirmText,
        string cancelText,
        bool isDanger)
    {
        InitializeComponent();
        DarkWindowHelper.ApplyDarkChrome(this, resizable: false);

        Title = title;
        TitleBar.Title = title;
        MessageText.Text = message;
        ConfirmBtn.Content = confirmText;
        CancelBtn.Content = cancelText;
        CancelBtn.Visibility = showCancel ? Visibility.Visible : Visibility.Collapsed;

        if (isDanger)
            ConfirmBtn.Style = (Style)FindResource("MinimalDangerPillStyle");

        ApplyIconStyle(kind);
    }

    private void ApplyIconStyle(DarkDialogKind kind)
    {
        switch (kind)
        {
            case DarkDialogKind.Warning:
                IconBadge.Background = new SolidColorBrush(Color.FromRgb(48, 37, 20));
                IconPath.Stroke = new SolidColorBrush(Color.FromRgb(245, 183, 79));
                IconPath.Data = Geometry.Parse("M 10 2 L 19 17 L 1 17 Z M 10 8 L 10 12 M 10 14.5 L 10 15");
                break;

            case DarkDialogKind.Error:
                IconBadge.Background = new SolidColorBrush(Color.FromRgb(56, 28, 32));
                IconPath.Stroke = new SolidColorBrush(Color.FromRgb(235, 105, 105));
                IconPath.Data = Geometry.Parse("M 10 2 A 8 8 0 1 0 10 18 A 8 8 0 1 0 10 2 M 7 7 L 13 13 M 13 7 L 7 13");
                break;

            case DarkDialogKind.Question:
                IconBadge.Background = new SolidColorBrush(Color.FromRgb(29, 43, 66));
                IconPath.Stroke = new SolidColorBrush(Color.FromRgb(107, 160, 255));
                IconPath.Data = Geometry.Parse("M 10 2 A 8 8 0 1 0 10 18 A 8 8 0 1 0 10 2 M 7.5 7.5 C 7.5 6 8.6 5.2 10 5.2 C 11.4 5.2 12.4 6 12.4 7.3 C 12.4 8.6 11 9.2 10 10 L 10 11.2 M 10 14 L 10 14.5");
                break;

            default:
                IconBadge.Background = new SolidColorBrush(Color.FromRgb(20, 41, 33));
                IconPath.Stroke = new SolidColorBrush(Color.FromRgb(74, 210, 149));
                IconPath.Data = Geometry.Parse("M 10 2 A 8 8 0 1 0 10 18 A 8 8 0 1 0 10 2 M 6.5 10.2 L 9 12.7 L 14 7.5");
                break;
        }
    }

    public static void ShowInfo(Window? owner, string title, string message)
    {
        var dlg = new DarkMessageDialog(title, message, DarkDialogKind.Info, false, "确定", "", false);
        AttachOwner(dlg, owner);
        dlg.ShowDialog();
    }

    public static void ShowWarning(Window? owner, string title, string message)
    {
        var dlg = new DarkMessageDialog(title, message, DarkDialogKind.Warning, false, "确定", "", false);
        AttachOwner(dlg, owner);
        dlg.ShowDialog();
    }

    public static void ShowError(Window? owner, string title, string message)
    {
        var dlg = new DarkMessageDialog(title, message, DarkDialogKind.Error, false, "确定", "", false);
        AttachOwner(dlg, owner);
        dlg.ShowDialog();
    }

    public static bool Confirm(
        Window? owner,
        string title,
        string message,
        DarkDialogKind kind = DarkDialogKind.Warning,
        bool isDanger = false,
        string confirmText = "确定",
        string cancelText = "取消")
    {
        var dlg = new DarkMessageDialog(title, message, kind, true, confirmText, cancelText, isDanger);
        AttachOwner(dlg, owner);
        return dlg.ShowDialog() == true;
    }

    private static void AttachOwner(Window dlg, Window? owner)
    {
        if (owner is not null && owner.IsLoaded)
            dlg.Owner = owner;
        else
            dlg.WindowStartupLocation = WindowStartupLocation.CenterScreen;
    }

    private void OnConfirmClick(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            DialogResult = false;
            Close();
        }
        else if (e.Key == Key.Enter)
        {
            DialogResult = true;
            Close();
        }
    }
}
