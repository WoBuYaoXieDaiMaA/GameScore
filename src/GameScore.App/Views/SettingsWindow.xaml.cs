using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Navigation;
using GameScore.App.Helpers;
using GameScore.Core.Models;
using GameScore.Infrastructure.Services;
using GameScore.Infrastructure.Settings;
using Microsoft.Win32;

namespace GameScore.App.Views;

public partial class SettingsWindow : Window
{
    private readonly JsonSettingsStore _store;
    private readonly AiGameAuditService? _aiAuditService;
    private readonly Func<Task<int>>? _clearListAction;
    private readonly Func<Task>? _onDataDirChangedAsync;
    private AppSettings _originalSettings;
    private bool _isInitializing = true;
    private bool _saved;

    public SettingsWindow(
        JsonSettingsStore store,
        Func<Task<int>>? clearListAction = null,
        AiGameAuditService? aiAuditService = null,
        Func<Task>? onDataDirChangedAsync = null)
    {
        InitializeComponent();
        DarkWindowHelper.ApplyDarkChrome(this, resizable: false);
        _store = store;
        _aiAuditService = aiAuditService;
        _clearListAction = clearListAction;
        _onDataDirChangedAsync = onDataDirChangedAsync;
        _originalSettings = _store.Load();

        LoadFieldsFromSettings(_originalSettings);
        RefreshDataDirDisplay();

        if (_clearListAction is null)
            ClearListButton.Visibility = Visibility.Collapsed;

        _isInitializing = false;
        Closed += (_, _) =>
        {
            if (!_saved)
                ThemeManager.ApplyTheme(_originalSettings.Theme);
        };
    }

    private void LoadFieldsFromSettings(AppSettings s)
    {
        AiBaseUrlBox.Text = string.IsNullOrWhiteSpace(s.AiApiBaseUrl)
            ? "https://api.deepseek.com/v1"
            : s.AiApiBaseUrl;
        AiApiKeyBox.Text = s.AiApiKey;
        AiModelBox.Text = string.IsNullOrWhiteSpace(s.AiModel)
            ? "deepseek-flash"
            : s.AiModel;
        AiThinkingEffortBox.SelectedIndex = AiGameAuditService.ParseThinkingMode(s.AiThinkingEffort) switch
        {
            AiThinkingMode.Disabled => 0,
            AiThinkingMode.High => 2,
            AiThinkingMode.Max => 3,
            _ => 1
        };
        UseAiForMatchingCheckBox.IsChecked = s.UseAiForMatching;

        RawgApiKeyBox.Text = s.RawgApiKey;
        ClientIdBox.Text = s.IgdbClientId;
        ClientSecretBox.Text = s.IgdbClientSecret;
        ProviderBox.SelectedIndex = s.PreferredProvider switch
        {
            "Bangumi" => 1,
            "RAWG" => 2,
            "Steam" => 3,
            "IGDB" => 4,
            _ => 0
        };
        DefaultViewModeBox.SelectedIndex = s.ViewMode switch
        {
            "Grid" => 1,
            "Compact" => 2,
            _ => 0
        };
        ThemeBox.SelectedIndex = string.Equals(s.Theme, "Light", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
    }

    private void RefreshDataDirDisplay()
    {
        DataPathText.Text = AppPaths.GetDataDirectory();
        bool isCustom = AppPaths.IsUsingCustomDataDirectory();
        DataDirBadgeText.Text = isCustom ? "自定义目录" : "默认目录";
        ResetDataDirBtn.Visibility = isCustom ? Visibility.Visible : Visibility.Collapsed;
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

    private async void OnChangeDataFolderClick(object sender, RoutedEventArgs e)
    {
        var currentDir = AppPaths.GetDataDirectory();
        var picker = new OpenFolderDialog
        {
            Title = "选择新的 GameScore 数据目录",
            InitialDirectory = currentDir
        };

        if (picker.ShowDialog(this) != true || string.IsNullOrWhiteSpace(picker.FolderName))
            return;

        await ExecuteDataDirectorySwitchAsync(currentDir, picker.FolderName);
    }

    private async void OnResetDataFolderClick(object sender, RoutedEventArgs e)
    {
        var currentDir = AppPaths.GetDataDirectory();
        var defaultDir = AppPaths.GetDefaultDataDirectory();
        await ExecuteDataDirectorySwitchAsync(currentDir, defaultDir);
    }

    private async Task ExecuteDataDirectorySwitchAsync(string sourceDir, string targetDir)
    {
        try
        {
            DataDirectoryMigrationService.ValidateTargetDirectory(sourceDir, targetDir);
        }
        catch (Exception ex)
        {
            DarkMessageDialog.ShowWarning(this, "目录无效", ex.Message);
            return;
        }

        bool copyDataToTarget = true;
        bool deleteSource = DeleteOldDataAfterMigrationCheck.IsChecked == true;

        if (DataDirectoryMigrationService.HasExistingDatabase(targetDir))
        {
            var useExisting = DarkMessageDialog.Confirm(
                this,
                "目标目录已有数据",
                $"目标目录中已存在 gamescore.db：\n{targetDir}\n\n• 点击「直接使用已有数据」：直接切换到目标目录并读取其中的榜单\n• 点击「迁移并覆盖」：用当前数据覆盖目标目录中的已有数据库",
                DarkDialogKind.Question,
                isDanger: false,
                confirmText: "直接使用已有数据",
                cancelText: "迁移并覆盖");

            if (useExisting)
            {
                copyDataToTarget = false;
                deleteSource = false;
            }
            else
            {
                if (!DarkMessageDialog.Confirm(
                        this,
                        "确认覆盖目标数据",
                        $"确定要用当前数据覆盖目标目录中的 gamescore.db 吗？\n{targetDir}",
                        DarkDialogKind.Warning,
                        isDanger: true,
                        confirmText: "确认迁移并覆盖",
                        cancelText: "取消"))
                {
                    return;
                }
                copyDataToTarget = true;
            }
        }
        else
        {
            var cleanupHint = deleteSource ? "\n（迁移完成后将清理原目录中的旧数据）" : "\n（原目录旧数据将保留作为备份）";
            if (!DarkMessageDialog.Confirm(
                    this,
                    "确认更改数据目录并迁移",
                    $"确定将数据目录更改为：\n{targetDir}\n\n将自动迁移数据库、设置文件与全部封面缓存，并自动更新封面路径。{cleanupHint}",
                    DarkDialogKind.Question,
                    isDanger: false,
                    confirmText: "确认并迁移",
                    cancelText: "取消"))
            {
                return;
            }
        }

        ChangeDataDirBtn.IsEnabled = false;
        OpenDataDirBtn.IsEnabled = false;
        ResetDataDirBtn.IsEnabled = false;
        DataMigrationStatusText.Visibility = Visibility.Visible;
        DataMigrationStatusText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        DataMigrationStatusText.Text = "准备迁移数据...";

        try
        {
            var progress = new Progress<string>(msg => DataMigrationStatusText.Text = msg);
            var res = await DataDirectoryMigrationService.MigrateAndSwitchAsync(
                sourceDir,
                targetDir,
                copyDataToTarget,
                deleteSource,
                updatePointer: true,
                progress: progress);

            // Reload live library and settings from the new directory immediately (no restart needed)
            if (_onDataDirChangedAsync is not null)
                await _onDataDirChangedAsync();

            _isInitializing = true;
            try
            {
                _originalSettings = _store.Load();
                LoadFieldsFromSettings(_originalSettings);
                ThemeManager.ApplyTheme(_originalSettings.Theme);
                RefreshDataDirDisplay();
            }
            finally
            {
                _isInitializing = false;
            }

            DataMigrationStatusText.SetResourceReference(TextBlock.ForegroundProperty, "SuccessFgBrush");
            DataMigrationStatusText.Text = copyDataToTarget
                ? $"✓ 迁移完成：已复制 {res.CopiedFileCount} 个文件，更新 {res.UpdatedCoverPaths} 条封面路径，已立即生效。"
                : $"✓ 已切换至已有数据目录（已自动校准 {res.UpdatedCoverPaths} 条封面路径），立即生效。";
        }
        catch (Exception ex)
        {
            DataMigrationStatusText.SetResourceReference(TextBlock.ForegroundProperty, "DangerFgBrush");
            DataMigrationStatusText.Text = $"✕ 迁移失败：{ex.Message}";
            DarkMessageDialog.ShowError(this, "数据迁移失败", ex.Message);
        }
        finally
        {
            ChangeDataDirBtn.IsEnabled = true;
            OpenDataDirBtn.IsEnabled = true;
            ResetDataDirBtn.IsEnabled = true;
            RefreshDataDirDisplay();
        }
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
