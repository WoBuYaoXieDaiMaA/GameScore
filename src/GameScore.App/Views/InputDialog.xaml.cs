using System.Windows;
using GameScore.App.Helpers;

namespace GameScore.App.Views;

public partial class InputDialog : Window
{
    public string PrimaryValue => PrimaryBox.Text.Trim();
    public string SecondaryValue => SecondaryBox.Text.Trim();

    public InputDialog(string title, string primaryPrompt, string secondaryPrompt, string initialPrimary = "", string initialSecondary = "")
    {
        InitializeComponent();
        DarkWindowHelper.ApplyDarkChrome(this, resizable: false);
        Title = title;
        TitleBar.Title = title;
        PrimaryLabel.Text = primaryPrompt;
        SecondaryLabel.Text = secondaryPrompt;
        PrimaryBox.Text = initialPrimary;
        SecondaryBox.Text = initialSecondary;
        Loaded += (_, _) =>
        {
            PrimaryBox.Focus();
            PrimaryBox.SelectAll();
        };
    }

    private void OnOkClick(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
