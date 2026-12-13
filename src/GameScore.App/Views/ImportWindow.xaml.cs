using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Navigation;
using GameScore.App.Helpers;
using GameScore.App.ViewModels;
using GameScore.Core.Models;
using GameScore.Core.Services;
using GameScore.Infrastructure.Services;
using Microsoft.Win32;

namespace GameScore.App.Views;

public partial class ImportWindow : Window
{
    private sealed class SelectableSteamGame : INotifyPropertyChanged
    {
        private bool _isSelected;
        private GameEntry? _matchedEntry;
        private string _matchTag = string.Empty;

        public required SteamLibraryGame Game { get; init; }

        public GameEntry? MatchedEntry
        {
            get => _matchedEntry;
            set
            {
                if (ReferenceEquals(_matchedEntry, value)) return;
                _matchedEntry = value;
                OnPropertyChanged(nameof(MatchedEntry));
                OnPropertyChanged(nameof(IsExisting));
                OnPropertyChanged(nameof(ExistingTitle));
                OnPropertyChanged(nameof(MatchHint));
            }
        }

        public string MatchTag
        {
            get => _matchTag;
            set
            {
                if (_matchTag == value) return;
                _matchTag = value;
                OnPropertyChanged(nameof(MatchHint));
            }
        }

        public bool IsExisting => _matchedEntry is not null;
        public string ExistingTitle => _matchedEntry?.Title ?? string.Empty;
        public bool IsManuallyLocked { get; set; }

        public string Name => Game.DisplayTitle;
        public string HeaderCoverUrl => Game.HeaderCoverUrl;
        public string PlaytimeDisplay => Game.PlaytimeDisplay;
        public int PlaytimeMinutes => Game.PlaytimeMinutes;

        public string MatchHint
        {
            get
            {
                if (IsExisting)
                {
                    var prefix = string.IsNullOrEmpty(_matchTag) ? "已匹配库中" : _matchTag;
                    return $"{prefix}：《{ExistingTitle}》";
                }
                if (!string.IsNullOrWhiteSpace(Game.ChineseName) &&
                    !string.Equals(Game.ChineseName, Game.BestEnglishTitle, StringComparison.OrdinalIgnoreCase))
                    return $"{Game.BestEnglishTitle} · AppID: {Game.AppId}";
                return $"Steam AppID: {Game.AppId}";
            }
        }

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value) return;
                _isSelected = value;
                OnPropertyChanged(nameof(IsSelected));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged(string name) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    private readonly MainViewModel _vm;
    private readonly List<SelectableSteamGame> _allSteamItems = new();
    private List<SelectableSteamGame> _filteredSteamItems = new();
    private SelectableSteamGame? _manualLinkTargetItem;
    private CancellationTokenSource? _busyCts;

    private string _activeTopTab = "Excel";
    private string _selectedExcelPath = string.Empty;

    private bool _isLocalScanMode;
    private bool _isBusy;
    private string _activeFilter = "All";
    private string _resolvedSteamId64 = string.Empty;

    /// <summary>
    /// If Excel import finished and user requested auto-matching, MainWindow will run it after this dialog closes.
    /// </summary>
    public List<GameEntry>? PendingBatchMatchEntries { get; private set; }

    public ImportWindow(MainViewModel vm, string initialTab = "Excel")
    {
        InitializeComponent();
        DarkWindowHelper.ApplyDarkChrome(this, resizable: true);
        _vm = vm;
        _activeTopTab = string.Equals(initialTab, "Steam", StringComparison.OrdinalIgnoreCase) ? "Steam" : "Excel";

        TargetListCombo.ItemsSource = _vm.RawLists;
        var preferredListId = _vm.SelectedSidebarList?.ListId ?? _vm.RawLists.FirstOrDefault()?.Id;
        if (preferredListId.HasValue)
            TargetListCombo.SelectedValue = preferredListId.Value;
        else if (_vm.RawLists.Count > 0)
            TargetListCombo.SelectedIndex = 0;

        var settings = _vm.SettingsStore.Load();
        ApiKeyBox.Text = settings.SteamApiKey;
        SteamIdBox.Text = settings.SteamId;

        UpdateTopTabVisuals();
        UpdateSteamModeVisuals();
        UpdateFilterPillVisuals();
        UpdateSteamSummaryAndButtons();

        Closed += (_, _) => _busyCts?.Cancel();
    }

    private int GetSelectedTargetListId()
    {
        return TargetListCombo.SelectedValue is int id
            ? id
            : (_vm.RawLists.FirstOrDefault()?.Id ?? 1);
    }

    // ==================== Top Tab Switching ====================

    private void OnSelectExcelTab(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        _activeTopTab = "Excel";
        UpdateTopTabVisuals();
    }

    private void OnSelectSteamTab(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        _activeTopTab = "Steam";
        UpdateTopTabVisuals();
    }

    private void UpdateTopTabVisuals()
    {
        bool isExcel = _activeTopTab == "Excel";
        ExcelPanel.Visibility = isExcel ? Visibility.Visible : Visibility.Collapsed;
        SteamPanel.Visibility = isExcel ? Visibility.Collapsed : Visibility.Visible;

        SetTopTabActive(ExcelTabBtn, isExcel);
        SetTopTabActive(SteamTabBtn, !isExcel);
    }

    private static void SetTopTabActive(Button btn, bool active)
    {
        if (active)
        {
            btn.SetResourceReference(BackgroundProperty, "AccentSoftBgBrush");
            btn.SetResourceReference(ForegroundProperty, "AccentSoftFgBrush");
            btn.SetResourceReference(BorderBrushProperty, "AccentBrush");
        }
        else
        {
            btn.Background = Brushes.Transparent;
            btn.BorderBrush = Brushes.Transparent;
            btn.SetResourceReference(ForegroundProperty, "TextSecondaryBrush");
        }
    }

    // ==================== TAB 1: Excel Import ====================

    private void OnBrowseExcelBtnClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        PickExcelFile();
    }

    private void OnPickExcelFileClick(object sender, MouseButtonEventArgs e)
    {
        if (_isBusy) return;
        PickExcelFile();
    }

    private void PickExcelFile()
    {
        var dlg = new OpenFileDialog
        {
            Title = "选择要导入的游戏评分表格",
            Filter = "Excel 文件 (*.xlsx;*.xlsm)|*.xlsx;*.xlsm|所有文件 (*.*)|*.*"
        };

        if (dlg.ShowDialog(this) == true)
            SetSelectedExcelFile(dlg.FileName);
    }

    private void SetSelectedExcelFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return;

        var ext = Path.GetExtension(filePath);
        if (!ext.Equals(".xlsx", StringComparison.OrdinalIgnoreCase) &&
            !ext.Equals(".xlsm", StringComparison.OrdinalIgnoreCase))
        {
            DarkMessageDialog.ShowWarning(this, "格式不支持", "请选择 .xlsx 或 .xlsm 格式的 Excel 表格文件。");
            return;
        }

        _selectedExcelPath = filePath;
        ExcelFileTitleText.Text = Path.GetFileName(filePath);
        ExcelFilePathText.Text = filePath;
        BrowseExcelBtn.Content = "更换文件...";
        ExcelImportBtn.IsEnabled = !_isBusy;
        ExcelStatusText.Text = $"已选择：{Path.GetFileName(filePath)}";
    }

    private void OnExcelDragEnter(object sender, DragEventArgs e) => UpdateDragEffects(e, true);
    private void OnExcelDragOver(object sender, DragEventArgs e) => UpdateDragEffects(e, true);

    private void OnExcelDragLeave(object sender, DragEventArgs e)
    {
        ExcelDropBorder.SetResourceReference(Border.BorderBrushProperty, "BorderBrushDark");
    }

    private void UpdateDragEffects(DragEventArgs e, bool highlight)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            if (highlight)
                ExcelDropBorder.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
        e.Handled = true;
    }

    private void OnExcelDrop(object sender, DragEventArgs e)
    {
        ExcelDropBorder.SetResourceReference(Border.BorderBrushProperty, "BorderBrushDark");
        if (_isBusy) return;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
            SetSelectedExcelFile(files[0]);
    }

    private async void OnStartExcelImportClick(object sender, RoutedEventArgs e)
    {
        if (_isBusy || string.IsNullOrWhiteSpace(_selectedExcelPath)) return;

        SetBusy(true, "正在解析 Excel 表格...");
        ExcelStatusText.Text = "正在解析 Excel 表格...";

        try
        {
            var chosenListId = GetSelectedTargetListId();
            var (targetListId, detectedNote, nonConflicting, conflicts) =
                await _vm.PrepareExcelImportAsync(_selectedExcelPath, chosenListId);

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
                        ExcelStatusText.Text = "已取消导入。";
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

            ExcelStatusText.Text = "正在写入游戏库...";
            var (added, overwritten, skippedCount, affectedEntries) = await _vm.CommitExcelImportAsync(
                targetListId, detectedNote, entriesToAdd, entriesToOverwrite, skipped);

            bool shouldAutoMatch = ExcelAutoMatchCheck.IsChecked == true && affectedEntries.Count > 0;
            if (shouldAutoMatch)
            {
                PendingBatchMatchEntries = affectedEntries;
                DarkMessageDialog.ShowInfo(
                    this,
                    "导入完成",
                    $"导入完成：新增 {added} 款，覆盖 {overwritten} 款，跳过 {skippedCount} 款。\n\n关闭后将自动开始匹配全网游戏库。");
            }
            else
            {
                DarkMessageDialog.ShowInfo(
                    this,
                    "导入完成",
                    $"导入完成：新增 {added} 款，覆盖 {overwritten} 款，跳过 {skippedCount} 款。");
            }

            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            ExcelStatusText.Text = "导入失败。";
            DarkMessageDialog.ShowError(this, "导入出错", $"导入失败：\n{ex.Message}");
        }
        finally
        {
            SetBusy(false);
        }
    }

    // ==================== TAB 2: Steam Import ====================

    private void OnSelectWebApiMode(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        _isLocalScanMode = false;
        UpdateSteamModeVisuals();
        UpdateSteamSummaryAndButtons();
    }

    private void OnSelectLocalScanMode(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        _isLocalScanMode = true;
        UpdateSteamModeVisuals();
        UpdateSteamSummaryAndButtons();
    }

    private void UpdateSteamModeVisuals()
    {
        WebApiInputPanel.Visibility = _isLocalScanMode ? Visibility.Collapsed : Visibility.Visible;
        LocalScanPanel.Visibility = _isLocalScanMode ? Visibility.Visible : Visibility.Collapsed;
        ApiKeyLinkBlock.Visibility = _isLocalScanMode ? Visibility.Collapsed : Visibility.Visible;

        SetModeButtonActive(WebApiModeBtn, !_isLocalScanMode);
        SetModeButtonActive(LocalScanModeBtn, _isLocalScanMode);

        if (_isLocalScanMode)
        {
            ImportAchievementsCheck.IsChecked = false;
            ImportAchievementsCheck.IsEnabled = false;
        }
        else
        {
            ImportAchievementsCheck.IsEnabled = !_isBusy;
        }
    }

    private static void SetModeButtonActive(Button btn, bool active)
    {
        if (active)
        {
            btn.SetResourceReference(BackgroundProperty, "AccentSoftBgBrush");
            btn.SetResourceReference(ForegroundProperty, "AccentSoftFgBrush");
        }
        else
        {
            btn.Background = Brushes.Transparent;
            btn.SetResourceReference(ForegroundProperty, "TextSecondaryBrush");
        }
    }

    private void UpdateFilterPillVisuals()
    {
        var pills = new[] { FilterAllBtn, FilterNewBtn, FilterExistingBtn };
        foreach (var pill in pills)
        {
            bool active = string.Equals(pill.Tag?.ToString(), _activeFilter, StringComparison.Ordinal);
            if (active)
            {
                pill.SetResourceReference(BackgroundProperty, "AccentSoftBgBrush");
                pill.SetResourceReference(ForegroundProperty, "AccentSoftFgBrush");
                pill.SetResourceReference(BorderBrushProperty, "AccentBrush");
            }
            else
            {
                pill.SetResourceReference(BackgroundProperty, "BgInputBrush");
                pill.SetResourceReference(ForegroundProperty, "TextSecondaryBrush");
                pill.SetResourceReference(BorderBrushProperty, "BorderBrushDark");
            }
        }
    }

    private void UpdateFilterPillLabels()
    {
        if (_allSteamItems.Count == 0)
        {
            FilterAllBtn.Content = "全部";
            FilterNewBtn.Content = "未入库";
            FilterExistingBtn.Content = "库中已有";
            return;
        }

        int total = _allSteamItems.Count;
        int newCount = _allSteamItems.Count(x => !x.IsExisting);
        int existCount = total - newCount;

        FilterAllBtn.Content = $"全部 ({total})";
        FilterNewBtn.Content = $"未入库 ({newCount})";
        FilterExistingBtn.Content = $"库中已有 ({existCount})";
    }

    private async void OnFetchLibraryClick(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;

        SetBusy(true, _isLocalScanMode ? "正在扫描本机 Steam 库目录..." : "正在连接 Steam Web API 读取游戏库...");
        _busyCts = new CancellationTokenSource();

        try
        {
            SteamFetchResult result;
            if (_isLocalScanMode)
            {
                var regPath = TryReadSteamInstallPathFromRegistry();
                result = await _vm.SteamImportService.ScanLocalSteamGamesAsync(regPath, _busyCts.Token);
                _resolvedSteamId64 = string.Empty;
            }
            else
            {
                var apiKey = ApiKeyBox.Text.Trim();
                var steamIdInput = SteamIdBox.Text.Trim();

                var settings = _vm.SettingsStore.Load();
                settings.SteamApiKey = apiKey;
                settings.SteamId = steamIdInput;
                _vm.SettingsStore.Save(settings);

                result = await _vm.SteamImportService.FetchOwnedGamesWebApiAsync(apiKey, steamIdInput, _busyCts.Token);
                _resolvedSteamId64 = result.ResolvedSteamId;
            }

            // Enrich official Chinese / English / Japanese Steam store titles for accurate cross-language dedup
            var localizeProgress = new Progress<string>(msg => SteamStatusText.Text = msg);
            SteamStatusText.Text = $"已读取 {result.Games.Count} 款游戏，正在同步官方中/英/日文名称以精准去重...";
            await _vm.SteamImportService.EnrichLocalizedNamesAsync(result.Games, localizeProgress, _busyCts.Token);

            var existingLibrary = _vm.AllLibraryEntries;
            _allSteamItems.Clear();

            bool autoCheckPlayed = result.Games.Count <= 40;
            foreach (var g in result.Games)
            {
                var matched = SteamLibraryImportService.FindExistingMatch(g, existingLibrary);
                _allSteamItems.Add(new SelectableSteamGame
                {
                    Game = g,
                    MatchedEntry = matched,
                    IsSelected = autoCheckPlayed && (matched is not null || g.PlaytimeMinutes >= 60)
                });
            }

            UpdateFilterPillLabels();
            ApplyFilters();

            SteamStatusText.Text = $"已加载 {result.SourceSummary}。可点「AI 精准判重」进一步核对译名/重制版，或直接勾选导入。";
        }
        catch (OperationCanceledException)
        {
            SteamStatusText.Text = "已取消读取。";
        }
        catch (Exception ex)
        {
            SteamStatusText.Text = "读取失败。";
            DarkMessageDialog.ShowWarning(this, "Steam 读取失败", ex.Message);
        }
        finally
        {
            _busyCts?.Dispose();
            _busyCts = null;
            SetBusy(false);
        }
    }

    private void ApplyFilters()
    {
        var q = FilterSearchBox.Text.Trim();
        IEnumerable<SelectableSteamGame> seq = _allSteamItems;

        seq = _activeFilter switch
        {
            "New" => seq.Where(x => !x.IsExisting),
            "Existing" => seq.Where(x => x.IsExisting),
            _ => seq
        };

        if (!string.IsNullOrWhiteSpace(q))
        {
            seq = seq.Where(x =>
                x.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                x.Game.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                x.Game.EnglishName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                x.Game.JapaneseName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                x.ExistingTitle.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                x.Game.AppId.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        _filteredSteamItems = seq.ToList();
        GamesListBox.ItemsSource = _filteredSteamItems;

        bool hasAny = _filteredSteamItems.Count > 0;
        GamesListBox.Visibility = hasAny ? Visibility.Visible : Visibility.Collapsed;
        EmptyStatePanel.Visibility = hasAny ? Visibility.Collapsed : Visibility.Visible;

        if (!hasAny && _allSteamItems.Count > 0)
        {
            EmptyStateTitle.Text = "当前筛选条件下没有匹配的 Steam 游戏";
            EmptyStateSubtitle.Text = "可切换上方筛选标签或清空搜索关键词";
        }
        else if (_allSteamItems.Count == 0)
        {
            EmptyStateTitle.Text = "点击上方「读取游戏库」加载你的 Steam 游戏";
            EmptyStateSubtitle.Text = "加载后可按游玩时长筛选，自由勾选要导入的游戏与同步字段";
        }

        UpdateSteamSummaryAndButtons();
    }

    private void OnFilterChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded) return;
        ApplyFilters();
    }

    private void OnFilterPillClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string tag)
        {
            _activeFilter = tag;
            UpdateFilterPillVisuals();
            ApplyFilters();
        }
    }

    private void OnSelectVisibleClick(object sender, RoutedEventArgs e)
    {
        foreach (var item in _filteredSteamItems)
            item.IsSelected = true;
        UpdateSteamSummaryAndButtons();
    }

    private void OnClearSelectionClick(object sender, RoutedEventArgs e)
    {
        foreach (var item in _allSteamItems)
            item.IsSelected = false;
        UpdateSteamSummaryAndButtons();
    }

    private void OnItemCheckClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        UpdateSteamSummaryAndButtons();
    }

    private void OnRowClick(object sender, MouseButtonEventArgs e)
    {
        if (_isBusy) return;
        if (sender is FrameworkElement fe && fe.DataContext is SelectableSteamGame item)
        {
            item.IsSelected = !item.IsSelected;
            UpdateSteamSummaryAndButtons();
        }
    }

    private void OnOptionCheckChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        UpdateSteamSummaryAndButtons();
    }

    private void UpdateSteamSummaryAndButtons()
    {
        var selected = _allSteamItems.Where(x => x.IsSelected).ToList();
        int newCount = selected.Count(x => !x.IsExisting);
        int existCount = selected.Count - newCount;
        bool updateExisting = UpdateExistingCheck.IsChecked == true;
        int effectiveCount = newCount + (updateExisting ? existCount : 0);

        SteamImportBtn.Content = effectiveCount > 0 ? $"开始导入 ({effectiveCount})" : "开始导入";
        SteamImportBtn.IsEnabled = !_isBusy && effectiveCount > 0;

        if (_allSteamItems.Count > 0 && !_isBusy)
        {
            var extra = existCount > 0
                ? (updateExisting ? $"新增 {newCount} 款 · 同步更新 {existCount} 款" : $"新增 {newCount} 款 · 跳过已有 {existCount} 款")
                : $"新增 {newCount} 款";
            SteamStatusText.Text = $"当前显示 {_filteredSteamItems.Count} / {_allSteamItems.Count} 款  |  已勾选 {selected.Count} 款（{extra}）";
        }
    }

    private async void OnSteamImportClick(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;

        var selectedItems = _allSteamItems.Where(x => x.IsSelected).ToList();
        if (selectedItems.Count == 0) return;

        int targetListId = GetSelectedTargetListId();
        bool importPlaytime = ImportPlaytimeCheck.IsChecked == true;
        bool importAchievements = !_isLocalScanMode && ImportAchievementsCheck.IsChecked == true;
        bool updateExisting = UpdateExistingCheck.IsChecked == true;

        var gamesToProcess = selectedItems
            .Where(x => !x.IsExisting || updateExisting)
            .ToList();

        if (gamesToProcess.Count == 0) return;

        SetBusy(true, $"准备导入 {gamesToProcess.Count} 款 Steam 游戏...");
        _busyCts = new CancellationTokenSource();

        try
        {
            if (importAchievements && !string.IsNullOrWhiteSpace(_resolvedSteamId64))
            {
                var apiKey = ApiKeyBox.Text.Trim();
                var achProgress = new Progress<SteamAchievementProgress>(p =>
                {
                    SteamStatusText.Text = $"正在拉取成就统计 ({p.Completed}/{p.Total})：{p.CurrentGame}";
                });
                await _vm.SteamImportService.FetchAchievementsForGamesAsync(
                    apiKey,
                    _resolvedSteamId64,
                    gamesToProcess.Select(x => x.Game).ToList(),
                    achProgress,
                    _busyCts.Token);
            }

            var commitProgress = new Progress<string>(msg => SteamStatusText.Text = msg);
            var payload = gamesToProcess
                .Select(x => (x.Game, x.MatchedEntry))
                .ToList();
            var (added, updated, skipped) = await _vm.CommitSteamImportAsync(
                targetListId,
                payload,
                importPlaytime,
                importAchievements,
                updateExisting,
                commitProgress,
                _busyCts.Token);

            DarkMessageDialog.ShowInfo(
                this,
                "Steam 导入完成",
                $"成功导入 {added} 款新游戏，同步更新 {updated} 款库中已有游戏" +
                (skipped > 0 ? $"，跳过 {skipped} 款。" : "。"));

            DialogResult = true;
            Close();
        }
        catch (OperationCanceledException)
        {
            SteamStatusText.Text = "已取消导入。";
        }
        catch (Exception ex)
        {
            SteamStatusText.Text = "导入失败。";
            DarkMessageDialog.ShowError(this, "Steam 导入失败", ex.Message);
        }
        finally
        {
            _busyCts?.Dispose();
            _busyCts = null;
            SetBusy(false);
        }
    }

    // ==================== AI Smart Dedup & Manual Link Override ====================

    private async void OnAiSmartMatchClick(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _allSteamItems.Count == 0) return;

        if (!_vm.AiAuditService.IsConfigured)
        {
            DarkMessageDialog.ShowWarning(this, "未配置 AI API", "请先在「设置 → API 数据源」中填写 AI API 配置，即可使用 AI 精准判重。");
            return;
        }

        var library = _vm.AllLibraryEntries;
        if (library.Count == 0)
        {
            DarkMessageDialog.ShowInfo(this, "提示", "当前本地游戏库为空，无需判重。");
            return;
        }

        // Strictly additive: ONLY check Steam games that local matching hasn't matched yet,
        // and only compare against library entries not already claimed by another Steam game!
        var unmatchedSteam = _allSteamItems
            .Where(x => !x.IsExisting && !x.IsManuallyLocked)
            .ToList();

        if (unmatchedSteam.Count == 0)
        {
            SteamStatusText.Text = "所有游戏均已匹配或已手动确认，无需 AI 补充识别。";
            return;
        }

        var claimedLibIds = _allSteamItems
            .Where(x => x.MatchedEntry is not null)
            .Select(x => x.MatchedEntry!.Id)
            .ToHashSet();

        var remainingLibrary = library
            .Where(g => !claimedLibIds.Contains(g.Id))
            .ToList();

        if (remainingLibrary.Count == 0)
        {
            SteamStatusText.Text = "库中所有已有游戏均已配对完成。";
            return;
        }

        SetBusy(true, $"AI 正在补充比对 {unmatchedSteam.Count} 款未匹配 Steam 游戏...");
        _busyCts = new CancellationTokenSource();

        try
        {
            var progress = new Progress<string>(msg => SteamStatusText.Text = msg);
            var (aiMap, usage) = await _vm.AiAuditService.MatchSteamGamesToLibraryAsync(
                unmatchedSteam.Select(x => x.Game).ToList(),
                remainingLibrary,
                progress,
                _busyCts.Token);

            var libById = remainingLibrary.ToDictionary(g => g.Id);
            int newlyMatched = 0;
            foreach (var item in unmatchedSteam)
            {
                if (aiMap.TryGetValue(item.Game.AppId, out var libId) && libById.TryGetValue(libId, out var entry))
                {
                    item.MatchedEntry = entry;
                    item.MatchTag = "AI 补充匹配";
                    newlyMatched++;
                }
            }

            UpdateFilterPillLabels();
            ApplyFilters();
            var tokenHint = usage.TotalTokens > 0 ? $"（{usage.ToSummaryString()}）" : string.Empty;
            SteamStatusText.Text = newlyMatched > 0
                ? $"AI 补充判重完成：保留原有匹配，新识别出 {newlyMatched} 款库中已有游戏{tokenHint}"
                : $"AI 补充判重完成：未发现新的遗漏匹配{tokenHint}";
        }
        catch (OperationCanceledException)
        {
            SteamStatusText.Text = "已取消 AI 精准判重。";
        }
        catch (Exception ex)
        {
            SteamStatusText.Text = "AI 判重失败。";
            DarkMessageDialog.ShowWarning(this, "AI 精准判重失败", ex.Message);
        }
        finally
        {
            _busyCts?.Dispose();
            _busyCts = null;
            SetBusy(false);
        }
    }

    private void OnUnlinkRowClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_isBusy) return;
        if (sender is FrameworkElement fe && fe.DataContext is SelectableSteamGame item)
        {
            item.MatchedEntry = null;
            item.MatchTag = string.Empty;
            item.IsManuallyLocked = true;
            UpdateFilterPillLabels();
            ApplyFilters();
        }
    }

    private void OnManualLinkRowClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_isBusy) return;
        if (sender is FrameworkElement fe && fe.DataContext is SelectableSteamGame item)
        {
            _manualLinkTargetItem = item;
            ManualLinkSubtitle.Text = $"为 Steam 游戏「{item.Name}」选择对应的库内游戏：";
            ManualLinkSearchBox.Text = string.Empty;
            RefreshManualLinkList();
            ManualLinkOverlay.Visibility = Visibility.Visible;
            ManualLinkSearchBox.Focus();
        }
    }

    private void OnManualLinkSearchChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded) return;
        RefreshManualLinkList();
    }

    private void RefreshManualLinkList()
    {
        var q = ManualLinkSearchBox.Text.Trim();
        IEnumerable<GameEntry> seq = _vm.AllLibraryEntries;
        if (!string.IsNullOrWhiteSpace(q))
        {
            seq = seq.Where(g =>
                g.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                g.EnglishTitle.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                g.PlayedVersionTitle.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                g.OriginalTitle.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        ManualLinkListBox.ItemsSource = seq
            .OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private void OnPickManualLinkTarget(object sender, MouseButtonEventArgs e)
    {
        if (_manualLinkTargetItem is null) return;
        if (sender is FrameworkElement fe && fe.DataContext is GameEntry picked)
        {
            _manualLinkTargetItem.MatchedEntry = picked;
            _manualLinkTargetItem.MatchTag = "手动关联";
            _manualLinkTargetItem.IsManuallyLocked = true;
            _manualLinkTargetItem.IsSelected = true;
            ManualLinkOverlay.Visibility = Visibility.Collapsed;
            _manualLinkTargetItem = null;
            UpdateFilterPillLabels();
            ApplyFilters();
        }
    }

    private void OnCloseManualLinkOverlay(object sender, RoutedEventArgs e)
    {
        ManualLinkOverlay.Visibility = Visibility.Collapsed;
        _manualLinkTargetItem = null;
    }

    // ==================== Shared Controls ====================

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        if (_isBusy)
        {
            _busyCts?.Cancel();
            return;
        }

        DialogResult = false;
        Close();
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

    private void SetBusy(bool busy, string? message = null)
    {
        _isBusy = busy;

        ExcelTabBtn.IsEnabled = !busy;
        SteamTabBtn.IsEnabled = !busy;
        TargetListCombo.IsEnabled = !busy;

        BrowseExcelBtn.IsEnabled = !busy;
        ExcelAutoMatchCheck.IsEnabled = !busy;
        ExcelImportBtn.IsEnabled = !busy && !string.IsNullOrWhiteSpace(_selectedExcelPath);
        ExcelCancelBtn.IsEnabled = !busy;

        FetchWebApiBtn.IsEnabled = !busy;
        ScanLocalBtn.IsEnabled = !busy;
        ApiKeyBox.IsEnabled = !busy;
        SteamIdBox.IsEnabled = !busy;
        AiMatchBtn.IsEnabled = !busy && _allSteamItems.Count > 0;
        SelectVisibleBtn.IsEnabled = !busy;
        ClearSelectionBtn.IsEnabled = !busy;
        ImportPlaytimeCheck.IsEnabled = !busy;
        ImportAchievementsCheck.IsEnabled = !busy && !_isLocalScanMode;
        UpdateExistingCheck.IsEnabled = !busy;
        SteamCancelBtn.Content = busy ? "中止" : "取消";

        if (!string.IsNullOrEmpty(message))
            SteamStatusText.Text = message;

        UpdateSteamSummaryAndButtons();
    }

    private static string? TryReadSteamInstallPathFromRegistry()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            var val = key?.GetValue("SteamPath") as string;
            if (!string.IsNullOrWhiteSpace(val))
                return val;

            using var lmKey = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Valve\Steam")
                           ?? Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Valve\Steam");
            return lmKey?.GetValue("InstallPath") as string;
        }
        catch
        {
            return null;
        }
    }
}
