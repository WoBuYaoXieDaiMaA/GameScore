using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using GameScore.App.Helpers;
using GameScore.App.ViewModels;
using GameScore.App.Views;
using GameScore.Core.Models;
using GameScore.Core.Services;
using Microsoft.Win32;

namespace GameScore.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private bool _drawerVisualOpen;
    private int _transitionSerial;

    public MainWindow(MainViewModel vm)
    {
        InitializeComponent();
        DarkWindowHelper.ApplyDarkChrome(this, resizable: true);
        _vm = vm;
        DataContext = _vm;
        _vm.PropertyChanged += OnViewModelPropertyChanged;
        _vm.ListTransitionRequested += OnListTransitionRequested;
    }

    private void OnListTransitionRequested(string viewMode, bool resetScroll)
    {
        int serial = ++_transitionSerial;
        var targetListBox = viewMode switch
        {
            "Grid" => GridViewBox,
            "Compact" => CompactViewBox,
            _ => ListViewBox
        };
        bool isGrid = string.Equals(viewMode, "Grid", StringComparison.OrdinalIgnoreCase);

        Dispatcher.InvokeAsync(() =>
        {
            if (serial != _transitionSerial || targetListBox.Visibility != Visibility.Visible)
                return;

            if (resetScroll)
            {
                var sv = FindVisualChild<ScrollViewer>(targetListBox);
                sv?.ScrollToTop();
            }

            targetListBox.UpdateLayout();

            int total = targetListBox.Items.Count;
            if (total == 0) return;

            int maxAnimated = Math.Min(total, isGrid ? 20 : 16);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var duration = TimeSpan.FromMilliseconds(isGrid ? 240 : 220);
            int staggerMs = isGrid ? 16 : 15;
            double startOffset = isGrid ? 36.0 : 26.0;

            int visualIdx = 0;
            for (int i = 0; i < maxAnimated; i++)
            {
                if (targetListBox.ItemContainerGenerator.ContainerFromIndex(i) is not ListBoxItem container)
                    continue;

                var transform = container.RenderTransform as TranslateTransform;
                if (transform is null || transform.IsFrozen)
                {
                    transform = new TranslateTransform();
                    container.RenderTransform = transform;
                }

                // Clear any previous animations before starting fresh
                container.BeginAnimation(OpacityProperty, null);
                transform.BeginAnimation(TranslateTransform.XProperty, null);
                transform.BeginAnimation(TranslateTransform.YProperty, null);

                container.Opacity = 0;
                transform.X = isGrid ? startOffset : 0;
                transform.Y = isGrid ? 0 : startOffset;

                var beginTime = TimeSpan.FromMilliseconds(visualIdx * staggerMs);
                visualIdx++;

                var fadeAnim = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(180))
                {
                    BeginTime = beginTime,
                    EasingFunction = ease
                };
                var slideAnim = new DoubleAnimation(startOffset, 0.0, duration)
                {
                    BeginTime = beginTime,
                    EasingFunction = ease
                };

                container.BeginAnimation(OpacityProperty, fadeAnim);
                transform.BeginAnimation(
                    isGrid ? TranslateTransform.XProperty : TranslateTransform.YProperty,
                    slideAnim);
            }
        }, DispatcherPriority.Loaded);
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) return match;
            var nested = FindVisualChild<T>(child);
            if (nested is not null) return nested;
        }
        return null;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.IsDetailOpen))
        {
            AnimateDetailDrawer(_vm.IsDetailOpen);
        }
        else if (e.PropertyName == nameof(MainViewModel.SelectedGameItem) && _vm.IsDetailOpen && _drawerVisualOpen)
        {
            AnimateDetailContentSwitch();
        }
    }

    private void OnGameItemPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_vm.IsSelectionMode) return;
        if (sender is ListBoxItem item && item.IsSelected && _vm.IsDetailOpen)
        {
            e.Handled = true;
            _vm.CloseDetailCommand.Execute(null);
        }
    }

    private void AnimateDetailDrawer(bool open)
    {
        var ease = new CubicEase { EasingMode = open ? EasingMode.EaseOut : EasingMode.EaseInOut };
        var duration = TimeSpan.FromMilliseconds(open ? 240 : 200);

        if (open)
        {
            _drawerVisualOpen = true;
            DetailDrawerBorder.Visibility = Visibility.Visible;

            var widthAnim = new DoubleAnimation(440, duration) { EasingFunction = ease };
            var opacityAnim = new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease };
            var slideAnim = new DoubleAnimation(0, duration) { EasingFunction = ease };

            DetailDrawerBorder.BeginAnimation(WidthProperty, widthAnim);
            DetailDrawerContent.BeginAnimation(OpacityProperty, opacityAnim);
            DetailSlideTransform.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, slideAnim);
        }
        else
        {
            _drawerVisualOpen = false;
            var widthAnim = new DoubleAnimation(0, duration) { EasingFunction = ease };
            var opacityAnim = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(150)) { EasingFunction = ease };
            var slideAnim = new DoubleAnimation(24, duration) { EasingFunction = ease };

            widthAnim.Completed += (_, _) =>
            {
                if (!_vm.IsDetailOpen)
                    DetailDrawerBorder.Visibility = Visibility.Collapsed;
            };

            DetailDrawerBorder.BeginAnimation(WidthProperty, widthAnim);
            DetailDrawerContent.BeginAnimation(OpacityProperty, opacityAnim);
            DetailSlideTransform.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, slideAnim);
        }
    }

    private void AnimateDetailContentSwitch()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(170);
        DetailDrawerContent.BeginAnimation(OpacityProperty, new DoubleAnimation(0.45, 1.0, duration) { EasingFunction = ease });
        DetailSlideTransform.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, new DoubleAnimation(10, 0, duration) { EasingFunction = ease });
    }

    private void OnLogoClick(object sender, MouseButtonEventArgs e)
    {
        // Clicking the G logo jumps to "全部游戏"
        var allItem = _vm.SidebarLists.FirstOrDefault(x => x.IsAllView);
        if (allItem is not null)
            _vm.SelectedSidebarList = allItem;
    }

    private void OnExportMenuClick(object sender, RoutedEventArgs e)
    {
        if (ExportRailButton.ContextMenu is { } menu)
        {
            menu.PlacementTarget = ExportRailButton;
            menu.IsOpen = true;
        }
    }

    private async void OnOpenOnlineSearchClick(object sender, RoutedEventArgs e)
    {
        var searchVm = new OnlineSearchViewModel(
            _vm.SearchCoordinator,
            _vm.SettingsStore,
            _vm.RawLists,
            _vm.SelectedSidebarList?.ListId);

        var dialog = new OnlineSearchWindow(searchVm) { Owner = this };
        if (dialog.ShowDialog() == true && searchVm.SelectedResult is not null && searchVm.SelectedTargetList is not null)
        {
            await _vm.AddFromOnlineResultAsync(
                searchVm.SelectedResult,
                searchVm.SelectedTargetList.Id,
                searchVm.InputScore,
                searchVm.InputPlayedPlatforms,
                searchVm.InputShortReview);
        }
    }

    private async void OnImportExcelClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "选择要导入的游戏评分表格",
            Filter = "Excel 文件 (*.xlsx;*.xlsm)|*.xlsx;*.xlsm|所有文件 (*.*)|*.*"
        };

        if (dlg.ShowDialog(this) != true) return;

        try
        {
            var (targetListId, detectedNote, nonConflicting, conflicts) = await _vm.PrepareExcelImportAsync(dlg.FileName);

            var entriesToAdd = new List<GameEntry>(nonConflicting);
            var entriesToOverwrite = new List<GameEntry>();
            int skipped = 0;

            ConflictResolutionAction? batchAction = null;

            for (int i = 0; i < conflicts.Count; i++)
            {
                var conflict = conflicts[i];
                ConflictResolutionAction action;

                if (batchAction.HasValue)
                {
                    action = batchAction.Value;
                }
                else
                {
                    var conflictDlg = new ImportConflictWindow(conflict.Existing, conflict.Imported, i + 1, conflicts.Count)
                    {
                        Owner = this
                    };

                    if (conflictDlg.ShowDialog() != true)
                    {
                        _vm.StatusMessage = "已取消导入。";
                        return;
                    }

                    action = conflictDlg.ChosenAction;
                    if (conflictDlg.ApplyToAll)
                        batchAction = action;
                }

                switch (action)
                {
                    case ConflictResolutionAction.KeepExisting:
                        skipped++;
                        break;
                    case ConflictResolutionAction.OverwriteWithImported:
                        entriesToOverwrite.Add(ImportConflictService.BuildOverwrittenEntry(conflict.Existing, conflict.Imported));
                        break;
                    case ConflictResolutionAction.KeepBoth:
                        entriesToAdd.Add(conflict.Imported);
                        break;
                }
            }

            var (added, overwritten, skippedCount, affectedEntries) = await _vm.CommitExcelImportAsync(
                targetListId, detectedNote, entriesToAdd, entriesToOverwrite, skipped);

            if (affectedEntries.Count > 0)
            {
                var ask = DarkMessageDialog.Confirm(this,
                    "导入完成",
                    $"导入完成：新增 {added} 款，覆盖 {overwritten} 款，跳过 {skippedCount} 款。\n\n是否立即自动检测并匹配全网游戏库（替换为正式游戏名、封面与最早发售信息）？",
                    DarkDialogKind.Question, isDanger: false, confirmText: "立即匹配", cancelText: "暂不匹配");

                if (ask)
                {
                    await _vm.BatchMatchGamesAsync(affectedEntries);
                }
            }
            else
            {
                DarkMessageDialog.ShowInfo(this, "导入完成", $"导入完成：新增 0 款，覆盖 0 款，跳过 {skippedCount} 款重复游戏。");
            }
        }
        catch (Exception ex)
        {
            DarkMessageDialog.ShowError(this, "导入出错", $"导入失败：\n{ex.Message}");
        }
    }

    private async void OnExportCsvClick(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            Title = "导出为 CSV 表格",
            Filter = "CSV 文件 (*.csv)|*.csv",
            FileName = $"GameScore_{DateTime.Now:yyyyMMdd}.csv"
        };

        if (dlg.ShowDialog(this) != true) return;
        await _vm.ExportCsvAsync(dlg.FileName);
        DarkMessageDialog.ShowInfo(this, "导出完成", "CSV 表格导出成功！");
    }

    private async void OnExportJsonClick(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            Title = "导出为 JSON 备份",
            Filter = "JSON 文件 (*.json)|*.json",
            FileName = $"GameScore_{DateTime.Now:yyyyMMdd}.json"
        };

        if (dlg.ShowDialog(this) != true) return;
        await _vm.ExportJsonAsync(dlg.FileName);
        DarkMessageDialog.ShowInfo(this, "导出完成", "JSON 备份导出成功！");
    }

    private void OnOpenSettingsClick(object sender, RoutedEventArgs e)
    {
        var dialog = new SettingsWindow(
            _vm.SettingsStore,
            () => _vm.ClearCurrentListAsync(),
            _vm.AiAuditService) { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            var updated = _vm.SettingsStore.Load();
            if (updated.ViewMode is "List" or "Grid" or "Compact")
                _vm.ViewMode = updated.ViewMode;
            ThemeManager.ApplyTheme(updated.Theme);
            _vm.RefreshThemeBindings();
        }
        _vm.RefreshApiStatus();
    }

    private async void OnDeduplicateGamesClick(object sender, RoutedEventArgs e)
    {
        var removed = await _vm.DeduplicateLibraryAsync();
        DarkMessageDialog.ShowInfo(this,
            "清理重复游戏",
            removed > 0 ? $"已清理 {removed} 条重复游戏记录（已优先保留带评价和封面的条目）。" : "当前游戏库中没有发现重复记录。");
    }

    private async void OnAddListClick(object sender, RoutedEventArgs e)
    {
        var dlg = new InputDialog("新建榜单", "榜单名称", "榜单说明") { Owner = this };
        if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.PrimaryValue))
        {
            await _vm.CreateListAsync(dlg.PrimaryValue, dlg.SecondaryValue);
        }
    }

    private void OnSidebarListContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is ListBoxItem { DataContext: SidebarListItem item })
        {
            if (item.IsAllView)
            {
                e.Handled = true;
                return;
            }

            if (Resources["SidebarListContextMenu"] is ContextMenu menu &&
                menu.Items.Count > 0 &&
                menu.Items[0] is MenuItem pinMenu)
            {
                pinMenu.Header = item.IsPinned ? "取消置顶" : "置顶";
            }
        }
    }

    private static SidebarListItem? GetContextSidebarItem(object sender)
    {
        if (sender is MenuItem { Parent: ContextMenu { PlacementTarget: FrameworkElement fe } } &&
            fe.DataContext is SidebarListItem item)
        {
            return item;
        }
        return null;
    }

    private async void OnPinListContextClick(object sender, RoutedEventArgs e)
    {
        var item = GetContextSidebarItem(sender);
        if (item?.ListId is not int listId) return;
        await _vm.TogglePinListAsync(listId);
    }

    private async void OnRenameListContextClick(object sender, RoutedEventArgs e)
    {
        var item = GetContextSidebarItem(sender);
        if (item?.ListId is not int listId) return;

        var dlg = new InputDialog("重命名榜单", "榜单名称", "榜单说明", item.Name, item.Description) { Owner = this };
        if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.PrimaryValue))
        {
            await _vm.RenameListAsync(listId, dlg.PrimaryValue, dlg.SecondaryValue);
        }
    }

    private async void OnDeleteListContextClick(object sender, RoutedEventArgs e)
    {
        var item = GetContextSidebarItem(sender);
        if (item?.ListId is not int listId) return;

        if (_vm.RawLists.Count <= 1)
        {
            DarkMessageDialog.ShowWarning(this, "无法删除", "至少需要保留一个榜单。");
            return;
        }

        if (DarkMessageDialog.Confirm(this,
                "确认删除榜单",
                $"确定删除榜单「{item.Name}」吗？该榜单内的游戏记录也会一并删除。",
                DarkDialogKind.Warning, isDanger: true, confirmText: "删除榜单"))
        {
            await _vm.DeleteListByIdAsync(listId);
        }
    }

    private async void OnClearAllGamesClick(object sender, RoutedEventArgs e)
    {
        var listName = _vm.SelectedSidebarList?.Name ?? "当前榜单";
        if (DarkMessageDialog.Confirm(this,
                "确认清除所有游戏",
                $"确定要清除「{listName}」中的所有游戏吗？此操作无法撤销。",
                DarkDialogKind.Warning, isDanger: true, confirmText: "确认清除"))
        {
            await _vm.ClearCurrentListAsync();
        }
    }

    private async void OnDeleteCheckedGamesClick(object sender, RoutedEventArgs e)
    {
        var count = _vm.CheckedCount;
        if (count <= 0)
        {
            DarkMessageDialog.ShowWarning(this, "提示", "请先勾选要删除的游戏。");
            return;
        }

        if (DarkMessageDialog.Confirm(this,
                "确认批量删除",
                $"确定要删除选中的 {count} 款游戏吗？",
                DarkDialogKind.Warning, isDanger: true, confirmText: "删除所选"))
        {
            await _vm.DeleteCheckedGamesAsync();
        }
    }

    private async void OnAiAuditClick(object sender, RoutedEventArgs e)
    {
        await RunAiAuditForGamesAsync(_vm.GetDisplayedEntries());
    }

    private async void OnAiAuditSelectedGamesClick(object sender, RoutedEventArgs e)
    {
        if (_vm.CheckedCount <= 0)
        {
            DarkMessageDialog.ShowWarning(this, "提示", "请先勾选要审查的游戏。");
            return;
        }

        var selected = _vm.GetCheckedEntries();
        _vm.ToggleSelectionModeCommand.Execute(null);
        await RunAiAuditForGamesAsync(selected);
    }

    private async Task RunAiAuditForGamesAsync(List<GameEntry> targets)
    {
        if (targets.Count == 0)
        {
            DarkMessageDialog.ShowWarning(this, "提示", "当前没有可审查的游戏。");
            return;
        }

        if (!_vm.AiAuditService.IsConfigured)
        {
            if (DarkMessageDialog.Confirm(this,
                    "尚未配置 AI API",
                    "请先在「设置 → API 数据源」中填写 OpenAI 兼容接口（如 DeepSeek / OpenAI / Gemini / Ollama）的 Base URL、API Key 与模型名称。\n\n是否现在前往设置？",
                    DarkDialogKind.Question, isDanger: false, confirmText: "前往设置", cancelText: "取消"))
            {
                OnOpenSettingsClick(this, new RoutedEventArgs());
            }
            return;
        }

        var dlg = new AiAuditWindow(_vm.AiAuditService, _vm.MetadataMatcher, targets, _vm.SettingsStore) { Owner = this };
        if (dlg.ShowDialog() == true && dlg.ApprovedIssues.Count > 0)
        {
            var count = await _vm.ApplyAiAuditFixesAsync(dlg.ApprovedIssues);
            DarkMessageDialog.ShowInfo(this, "修正完成", $"已成功应用 {count} 条 AI 审查修正！");
        }
    }

    private async void OnMatchSelectedGamesClick(object sender, RoutedEventArgs e)
    {
        if (_vm.CheckedCount <= 0)
        {
            DarkMessageDialog.ShowWarning(this, "提示", "请先勾选要匹配的游戏。");
            return;
        }

        await _vm.MatchCheckedGamesAsync();
    }

    private async void OnRematchInfoClick(object sender, RoutedEventArgs e)
    {
        if (!_vm.HasSelectedGame) return;

        var initialQuery = !string.IsNullOrWhiteSpace(_vm.EditPlayedVersionTitle)
            ? _vm.EditPlayedVersionTitle
            : (!string.IsNullOrWhiteSpace(_vm.EditEnglishTitle) ? _vm.EditEnglishTitle : _vm.EditTitle);

        var searchVm = new OnlineSearchViewModel(
            _vm.SearchCoordinator,
            _vm.SettingsStore,
            _vm.RawLists,
            _vm.EditListId,
            mode: OnlineSearchMode.MatchInfo,
            initialQuery: initialQuery);

        var dialog = new OnlineSearchWindow(searchVm)
        {
            Owner = this,
            Title = $"匹配游戏信息 — {_vm.EditTitle}"
        };

        if (dialog.ShowDialog() == true && searchVm.SelectedResult is not null)
        {
            await _vm.ApplyManualInfoMatchAsync(searchVm.SelectedResult);
        }
    }

    private async void OnRematchCoverClick(object sender, RoutedEventArgs e)
    {
        if (!_vm.HasSelectedGame) return;

        var initialQuery = !string.IsNullOrWhiteSpace(_vm.EditPlayedVersionTitle)
            ? _vm.EditPlayedVersionTitle
            : (!string.IsNullOrWhiteSpace(_vm.EditEnglishTitle) ? _vm.EditEnglishTitle : _vm.EditTitle);

        bool hasPc = !string.IsNullOrWhiteSpace(_vm.EditPlayedPlatforms) &&
                     _vm.EditPlayedPlatforms
                         .Split(new[] { '&', '/', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries)
                         .Any(p => string.Equals(p.Trim(), "PC", StringComparison.OrdinalIgnoreCase));

        var searchVm = new OnlineSearchViewModel(
            _vm.SearchCoordinator,
            _vm.SettingsStore,
            _vm.RawLists,
            _vm.EditListId,
            mode: OnlineSearchMode.MatchCover,
            initialQuery: initialQuery,
            preferredProviderOverride: hasPc ? "Steam" : null);

        var dialog = new OnlineSearchWindow(searchVm)
        {
            Owner = this,
            Title = $"匹配游戏封面 — {_vm.EditTitle}"
        };

        if (dialog.ShowDialog() == true)
        {
            var chosenCover = !string.IsNullOrWhiteSpace(searchVm.SelectedLocalCoverPath)
                ? searchVm.SelectedLocalCoverPath
                : (!string.IsNullOrWhiteSpace(searchVm.SelectedCoverPreviewUrl)
                    ? searchVm.SelectedCoverPreviewUrl
                    : searchVm.SelectedResult?.CoverUrl);

            if (!string.IsNullOrWhiteSpace(chosenCover))
                await _vm.ApplyManualCoverMatchAsync(chosenCover);
        }
    }

    private async void OnDeleteGameClick(object sender, RoutedEventArgs e)
    {
        if (!_vm.HasSelectedGame) return;
        if (DarkMessageDialog.Confirm(this,
                "确认删除",
                $"确定删除《{_vm.EditTitle}》吗？",
                DarkDialogKind.Warning, isDanger: true, confirmText: "删除"))
        {
            await _vm.DeleteSelectedGameCommand.ExecuteAsync(null);
        }
    }
}
