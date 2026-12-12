using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GameScore.App.Helpers;
using GameScore.Core.Models;
using GameScore.Infrastructure.Providers;
using GameScore.Infrastructure.Services;
using GameScore.Infrastructure.Settings;

namespace GameScore.App.Views;

public partial class AiAuditWindow : Window
{
    private readonly AiGameAuditService _auditService;
    private readonly LibraryMetadataMatcher _matcher;
    private readonly JsonSettingsStore? _settingsStore;
    private readonly IList<GameEntry> _targetGames;
    private readonly ObservableCollection<AuditIssueItem> _items = new();
    private CancellationTokenSource? _cts;
    private AiThinkingMode _selectedThinkingMode = AiThinkingMode.Low;

    public List<AiAuditIssue> ApprovedIssues { get; private set; } = new();

    public AiAuditWindow(
        AiGameAuditService auditService,
        LibraryMetadataMatcher matcher,
        IList<GameEntry> targetGames,
        JsonSettingsStore? settingsStore = null)
    {
        InitializeComponent();
        DarkWindowHelper.ApplyDarkChrome(this, resizable: true);
        _auditService = auditService;
        _matcher = matcher;
        _settingsStore = settingsStore;
        _targetGames = targetGames;
        IssuesListBox.ItemsSource = _items;

        var savedEffort = _settingsStore?.Load().AiThinkingEffort;
        _selectedThinkingMode = AiGameAuditService.ParseThinkingMode(savedEffort);
        ApplySelectedThinkingRadio(_selectedThinkingMode);

        SetupCountText.Text = $"待审查 {_targetGames.Count} 款游戏 · 点击方格选择审查项目";
        Closed += (_, _) => _cts?.Cancel();
    }

    private void ApplySelectedThinkingRadio(AiThinkingMode mode)
    {
        EffortDisabledRadio.IsChecked = mode == AiThinkingMode.Disabled;
        EffortLowRadio.IsChecked = mode is AiThinkingMode.Low or AiThinkingMode.Default;
        EffortHighRadio.IsChecked = mode == AiThinkingMode.High;
        EffortMaxRadio.IsChecked = mode == AiThinkingMode.Max;
    }

    private void OnThinkingEffortChanged(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton rb || rb.Tag is not string tag) return;
        _selectedThinkingMode = AiGameAuditService.ParseThinkingMode(tag);
        if (_settingsStore is not null)
        {
            var current = _settingsStore.Load();
            current.AiThinkingEffort = tag;
            _settingsStore.Save(current);
        }
    }

    private void OnBackToSetupClick(object sender, RoutedEventArgs e)
    {
        ResultsView.Visibility = Visibility.Collapsed;
        SetupView.Visibility = Visibility.Visible;
    }

    private async void OnStartClick(object sender, RoutedEventArgs e)
    {
        bool runInfo = InfoAuditCheckBox.IsChecked == true;
        bool runCover = CoverAuditCheckBox.IsChecked == true;

        if (!runInfo && !runCover)
        {
            DarkMessageDialog.ShowWarning(this, "提示", "请至少勾选「信息审查」或「封面审查」中的一项。");
            return;
        }

        await RunAuditAsync(runInfo, runCover);
    }

    private async Task RunAuditAsync(bool runInfo, bool runCover)
    {
        _cts = new CancellationTokenSource();
        _items.Clear();
        SetupView.Visibility = Visibility.Collapsed;
        ResultsView.Visibility = Visibility.Visible;
        StopBtn.Visibility = Visibility.Visible;
        BackToSetupBtn.Visibility = Visibility.Collapsed;
        InfoAuditCheckBox.IsEnabled = false;
        CoverAuditCheckBox.IsEnabled = false;
        ApplyBtn.IsEnabled = false;
        EmptyStatePanel.Visibility = Visibility.Collapsed;
        HeaderSubText.Text = "每批完成后将实时显示结果，中途断开也会保留已完成条目";

        int totalFailedBatches = 0;
        string? firstError = null;
        bool wasCanceled = false;
        int totalSteps = (runInfo ? _targetGames.Count : 0) + (runCover ? _targetGames.Count : 0);
        int infoAudited = 0;
        int coverAudited = 0;
        var infoUsage = AiTokenUsage.Zero;
        var coverUsage = AiTokenUsage.Zero;

        try
        {
            if (runInfo)
            {
                HeaderStatusText.Text = $"[信息审查] 正在审查 0 / {_targetGames.Count} 款游戏...";
                var infoProgress = new Progress<AiAuditProgress>(p =>
                {
                    infoAudited = p.AuditedCount;
                    if (p.Usage is not null) infoUsage = p.Usage;
                    if (p.NewlyFoundIssues is { Count: > 0 })
                    {
                        foreach (var issue in p.NewlyFoundIssues)
                            _items.Add(new AuditIssueItem(issue));
                        ApplyBtn.IsEnabled = _items.Count > 0;
                    }
                    HeaderStatusText.Text = $"[信息审查] 已审查 {p.AuditedCount} / {p.TotalCount} 款（已发现 {_items.Count} 处问题）...";
                    if (!string.IsNullOrWhiteSpace(p.LastError))
                        HeaderSubText.Text = $"部分批次遇到异常：{p.LastError}";
                    else if (infoUsage.TotalTokens > 0)
                        HeaderSubText.Text = infoUsage.ToSummaryString();
                });

                var infoRes = await _auditService.AuditGamesAsync(_targetGames, infoProgress, _cts.Token, _selectedThinkingMode);
                infoAudited = infoRes.AuditedCount;
                if (infoRes.Usage is not null) infoUsage = infoRes.Usage;
                totalFailedBatches += infoRes.FailedBatches;
                firstError ??= infoRes.FirstError;
                wasCanceled |= infoRes.WasCanceled;
            }

            if (runCover && !wasCanceled && !_cts.IsCancellationRequested)
            {
                HeaderStatusText.Text = $"[封面审查] 正在逐一识图检查 0 / {_targetGames.Count} 款游戏封面...";
                var coverProgress = new Progress<AiAuditProgress>(p =>
                {
                    coverAudited = p.AuditedCount;
                    if (p.Usage is not null) coverUsage = p.Usage;
                    if (p.NewlyFoundIssues is { Count: > 0 })
                    {
                        foreach (var issue in p.NewlyFoundIssues)
                            _items.Add(new AuditIssueItem(issue));
                        ApplyBtn.IsEnabled = _items.Count > 0;
                    }
                    HeaderStatusText.Text = $"[封面审查] 已审查 {p.AuditedCount} / {p.TotalCount} 款（累计发现 {_items.Count} 处问题）...";
                    if (!string.IsNullOrWhiteSpace(p.LastError))
                        HeaderSubText.Text = $"封面审查遇到异常：{p.LastError}";
                    else
                    {
                        var sum = infoUsage.Add(coverUsage);
                        if (sum.TotalTokens > 0)
                            HeaderSubText.Text = sum.ToSummaryString();
                    }
                });

                var coverRes = await _auditService.AuditCoversAsync(
                    _targetGames,
                    (g, token) => _matcher.FindReplacementCoverForAuditAsync(g, token),
                    coverProgress,
                    _cts.Token);

                coverAudited = coverRes.AuditedCount;
                if (coverRes.Usage is not null) coverUsage = coverRes.Usage;
                totalFailedBatches += coverRes.FailedBatches;
                firstError ??= coverRes.FirstError;
                wasCanceled |= coverRes.WasCanceled;
            }

            ApplyBtn.IsEnabled = _items.Count > 0;
            int doneSteps = infoAudited + coverAudited;
            var totalUsage = infoUsage.Add(coverUsage);
            var usageSuffix = totalUsage.TotalTokens > 0 ? $" · {totalUsage.ToSummaryString()}" : string.Empty;

            if (totalFailedBatches > 0 || wasCanceled)
            {
                var prefix = wasCanceled ? "已停止审查" : "部分批次连接中断";
                HeaderStatusText.Text = $"{prefix}：已完成 {doneSteps} / {totalSteps} 项检查，保留 {_items.Count} 条发现";
                HeaderSubText.Text = !string.IsNullOrWhiteSpace(firstError)
                    ? $"中断原因：{firstError}{usageSuffix}"
                    : $"已保留所有已完成项的审查结果，可直接勾选应用{usageSuffix}";

                if (_items.Count == 0)
                {
                    bool isTimeout = firstError?.Contains("超时") == true;
                    EmptyStateIcon.Text = isTimeout ? "⏱" : (wasCanceled ? "■" : "✕");
                    EmptyStateIcon.Foreground = new SolidColorBrush(
                        isTimeout ? Color.FromRgb(245, 183, 79) : Color.FromRgb(235, 105, 105));
                    EmptyStateText.Text = !string.IsNullOrWhiteSpace(firstError)
                        ? firstError
                        : "已完成部分审查，暂未发现异常。";
                    EmptyStatePanel.Visibility = Visibility.Visible;
                }
            }
            else if (_items.Count == 0)
            {
                HeaderStatusText.Text = $"审查完成：共检查 {_targetGames.Count} 款游戏，全部准确无误";
                HeaderSubText.Text = $"未发现明显信息或封面异常{usageSuffix}";
                EmptyStateIcon.Text = "✓";
                EmptyStateIcon.Foreground = new SolidColorBrush(Color.FromRgb(74, 210, 149));
                EmptyStateText.Text = "未发现明显错误，所有游戏信息均准确一致！";
                EmptyStatePanel.Visibility = Visibility.Visible;
            }
            else
            {
                HeaderStatusText.Text = $"审查完成：发现 {_items.Count} 条疑似问题";
                HeaderSubText.Text = $"请核对每条差异后勾选应用{usageSuffix}";
            }
        }
        catch (Exception ex)
        {
            ApplyBtn.IsEnabled = _items.Count > 0;
            HeaderStatusText.Text = _items.Count > 0
                ? $"审查中断：已保留 {_items.Count} 条已完成结果"
                : "AI 审查出错";
            HeaderSubText.Text = ex.Message;

            if (_items.Count == 0)
            {
                EmptyStateIcon.Text = "✕";
                EmptyStateIcon.Foreground = new SolidColorBrush(Color.FromRgb(235, 105, 105));
                EmptyStateText.Text = ex.Message;
                EmptyStatePanel.Visibility = Visibility.Visible;
            }
        }
        finally
        {
            StopBtn.Visibility = Visibility.Collapsed;
            BackToSetupBtn.Visibility = Visibility.Visible;
            InfoAuditCheckBox.IsEnabled = true;
            CoverAuditCheckBox.IsEnabled = true;
        }
    }

    private void OnStopClick(object sender, RoutedEventArgs e) => _cts?.Cancel();

    private void OnSelectAllClick(object sender, RoutedEventArgs e)
    {
        foreach (var item in _items) item.IsSelected = true;
    }

    private void OnSelectNoneClick(object sender, RoutedEventArgs e)
    {
        foreach (var item in _items) item.IsSelected = false;
    }

    private void OnApplyClick(object sender, RoutedEventArgs e)
    {
        ApprovedIssues = _items.Where(x => x.IsSelected).Select(x => x.Issue).ToList();
        if (ApprovedIssues.Count == 0)
        {
            DarkMessageDialog.ShowWarning(this, "提示", "请至少勾选一条要应用的修正建议。");
            return;
        }

        DialogResult = true;
        Close();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    public sealed class AuditIssueItem : INotifyPropertyChanged
    {
        private bool _isSelected = true;
        public AiAuditIssue Issue { get; }
        public string DisplayGameTitle => Issue.OriginalEntry.DisplayTitleWithYear;

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value) return;
                _isSelected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public AuditIssueItem(AiAuditIssue issue) => Issue = issue;
    }
}
