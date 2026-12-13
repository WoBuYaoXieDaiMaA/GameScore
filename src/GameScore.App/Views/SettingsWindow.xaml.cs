using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Navigation;
using GameScore.App.Helpers;
using GameScore.Core.Models;
using GameScore.Infrastructure.Services;
using GameScore.Infrastructure.Settings;

namespace GameScore.App.Views;

public partial class SettingsWindow : Window
{
    private readonly JsonSettingsStore _store;
    private readonly AiGameAuditService? _aiAuditService;
    private readonly Func<Task<int>>? _clearListAction;
    private readonly AppSettings _originalSettings;
    private bool _isInitializing = true;
    private bool _saved;

    public SettingsWindow(
        JsonSettingsStore store,
        Func<Task<int>>? clearListAction = null,
        AiGameAuditService? aiAuditService = null)
    {
        InitializeComponent();
        DarkWindowHelper.ApplyDarkChrome(this, resizable: false);
        _store = store;
        _aiAuditService = aiAuditService;
        _clearListAction = clearListAction;
        _originalSettings = _store.Load();

        AiBaseUrlBox.Text = string.IsNullOrWhiteSpace(_originalSettings.AiApiBaseUrl)
            ? "https://api.deepseek.com/v1"
            : _originalSettings.AiApiBaseUrl;
        AiApiKeyBox.Text = _originalSettings.AiApiKey;
        AiModelBox.Text = string.IsNullOrWhiteSpace(_originalSettings.AiModel)
            ? "deepseek-flash"
            : _originalSettings.AiModel;
        AiThinkingEffortBox.SelectedIndex = AiGameAuditService.ParseThinkingMode(_originalSettings.AiThinkingEffort) switch
        {
            AiThinkingMode.Disabled => 0,
            AiThinkingMode.High => 2,
            AiThinkingMode.Max => 3,
            _ => 1
        };
        UseAiForMatchingCheckBox.IsChecked = _originalSettings.UseAiForMatching;

        RawgApiKeyBox.Text = _originalSettings.RawgApiKey;
        ClientIdBox.Text = _originalSettings.IgdbClientId;
        ClientSecretBox.Text = _originalSettings.IgdbClientSecret;
        ProviderBox.SelectedIndex = _originalSettings.PreferredProvider switch
        {
            "Bangumi" => 1,
            "RAWG" => 2,
            "Steam" => 3,
            "IGDB" => 4,
            _ => 0
        };
        DefaultViewModeBox.SelectedIndex = _originalSettings.ViewMode switch
        {
            "Grid" => 1,
            "Compact" => 2,
            _ => 0
        };
        ThemeBox.SelectedIndex = string.Equals(_originalSettings.Theme, "Light", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        DataPathText.Text = AppPaths.GetDataDirectory();

        if (_clearListAction is null)
            ClearListButton.Visibility = Visibility.Collapsed;

        _isInitializing = false;
        Closed += (_, _) =>
        {
            if (!_saved)
                ThemeManager.ApplyTheme(_originalSettings.Theme);
        };
    }

    private void OnThemeSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing) return;
        var theme = (ThemeBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Dark";
        ThemeManager.ApplyTheme(theme);
    }

    private void OnCategoryChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PanelApi is null || PanelData is null || PanelOther is null || PanelAbout is null)
            return;

        PanelApi.Visibility = CategoryList.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
        PanelData.Visibility = CategoryList.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        PanelOther.Visibility = CategoryList.SelectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
        PanelAbout.Visibility = CategoryList.SelectedIndex == 3 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnHyperlinkNavigate(object sender, RequestNavigateEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
            e.Handled = true;
        }
        catch (Exception ex)
        {
            DarkMessageDialog.ShowWarning(this, "提示", $"无法打开浏览器：\n{ex.Message}");
        }
    }

    private void OnOpenDataFolderClick(object sender, RoutedEventArgs e)
    {
        var dir = AppPaths.GetDataDirectory();
        Process.Start(new ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true });
    }

    private async void OnClearListClick(object sender, RoutedEventArgs e)
    {
        if (_clearListAction is null) return;
        if (!DarkMessageDialog.Confirm(this,
                "确认清空当前榜单",
                "确定要清空当前榜单中的所有游戏吗？清空后可以重新导入 Excel 并全新匹配。",
                DarkDialogKind.Warning, isDanger: true, confirmText: "确认清空"))
            return;

        ClearListButton.IsEnabled = false;
        try
        {
            var removed = await _clearListAction();
            DarkMessageDialog.ShowInfo(this, "清空完成", $"已清空 {removed} 条游戏记录。");
        }
        finally
        {
            ClearListButton.IsEnabled = true;
        }
    }

    private async void OnTestAiConnectionClick(object sender, RoutedEventArgs e)
    {
        var service = _aiAuditService ?? new AiGameAuditService(
            WindowsSystemAwareProxy.CreateConfiguredHttpClient(Timeout.InfiniteTimeSpan),
            () => _store.Load());

        TestAiBtn.IsEnabled = false;
        AiTestStatusText.Foreground = (Brush)FindResource("TextSecondaryBrush");
        AiTestStatusText.Text = "正在测试连接（12秒超时检测）...";

        try
        {
            var result = await service.TestConnectionAsync(
                AiBaseUrlBox.Text.Trim(),
                AiApiKeyBox.Text.Trim(),
                AiModelBox.Text.Trim(),
                timeoutSeconds: 12);

            if (result.Success)
            {
                AiTestStatusText.SetResourceReference(TextBlock.ForegroundProperty, "SuccessFgBrush");
                AiTestStatusText.Text = "✓ " + result.Message;
            }
            else if (result.TimedOut)
            {
                AiTestStatusText.SetResourceReference(TextBlock.ForegroundProperty, "GoldBrush");
                AiTestStatusText.Text = "⏱ " + result.Message;
            }
            else
            {
                AiTestStatusText.SetResourceReference(TextBlock.ForegroundProperty, "DangerFgBrush");
                AiTestStatusText.Text = "✕ " + result.Message;
            }
        }
        finally
        {
            TestAiBtn.IsEnabled = true;
        }
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        var preferred = (ProviderBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Auto";
        var viewMode = (DefaultViewModeBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? _originalSettings.ViewMode;
        var thinkingEffort = (AiThinkingEffortBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Low";
        var theme = (ThemeBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Dark";

        _store.Save(new AppSettings
        {
            AiApiBaseUrl = AiBaseUrlBox.Text.Trim(),
            AiApiKey = AiApiKeyBox.Text.Trim(),
            AiModel = AiModelBox.Text.Trim(),
            AiThinkingEffort = thinkingEffort,
            UseAiForMatching = UseAiForMatchingCheckBox.IsChecked == true,
            RawgApiKey = RawgApiKeyBox.Text.Trim(),
            IgdbClientId = ClientIdBox.Text.Trim(),
            IgdbClientSecret = ClientSecretBox.Text.Trim(),
            PreferredProvider = preferred,
            ViewMode = viewMode,
            Theme = theme,
            SteamApiKey = _originalSettings.SteamApiKey,
            SteamId = _originalSettings.SteamId
        });
        ThemeManager.ApplyTheme(theme);
        _saved = true;
        DialogResult = true;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
