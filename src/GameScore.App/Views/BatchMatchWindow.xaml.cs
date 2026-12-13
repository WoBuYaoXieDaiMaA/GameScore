using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GameScore.App.Helpers;
using GameScore.Core.Models;
using GameScore.Infrastructure.Providers;
using GameScore.Infrastructure.Settings;

namespace GameScore.App.Views;

public partial class BatchMatchWindow : Window
{
    private readonly LibraryMetadataMatcher _matcher;
    private readonly JsonSettingsStore _settingsStore;
    private readonly IList<GameEntry> _targetGames;
    private readonly ObservableCollection<MatchProposalItem> _items = new();
    private CancellationTokenSource? _cts;
    private string _selectedProvider = "Auto";

    public List<BatchMatchProposal> ApprovedProposals { get; private set; } = new();

    public BatchMatchWindow(
        LibraryMetadataMatcher matcher,
        IList<GameEntry> targetGames,
        JsonSettingsStore settingsStore)
    {
        InitializeComponent();
        DarkWindowHelper.ApplyDarkChrome(this, resizable: true);
        _matcher = matcher;
        _targetGames = targetGames;
        _settingsStore = settingsStore;
        ProposalsListBox.ItemsSource = _items;

        var saved = _settingsStore.Load().PreferredProvider;
        _selectedProvider = string.IsNullOrWhiteSpace(saved) ? "Auto" : saved;
        ApplySelectedProviderRadio(_selectedProvider);

        SetupCountText.Text = $"待匹配 {_targetGames.Count} 款游戏 · 点击方格选择匹配项目";
        Closed += (_, _) => _cts?.Cancel();
    }

    private void ApplySelectedProviderRadio(string provider)
    {
        ProvBangumiRadio.IsChecked = string.Equals(provider, "Bangumi", StringComparison.OrdinalIgnoreCase);
        ProvSteamRadio.IsChecked = string.Equals(provider, "Steam", StringComparison.OrdinalIgnoreCase);
        ProvRawgRadio.IsChecked = string.Equals(provider, "RAWG", StringComparison.OrdinalIgnoreCase);
        ProvIgdbRadio.IsChecked = string.Equals(provider, "IGDB", StringComparison.OrdinalIgnoreCase);
        ProvAutoRadio.IsChecked = ProvBangumiRadio.IsChecked != true
                                  && ProvSteamRadio.IsChecked != true
                                  && ProvRawgRadio.IsChecked != true
                                  && ProvIgdbRadio.IsChecked != true;
    }

    private void OnProviderChanged(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton rb || rb.Tag is not string tag) return;
        _selectedProvider = tag;
    }

    private void OnBackToSetupClick(object sender, RoutedEventArgs e)
    {
        ResultsView.Visibility = Visibility.Collapsed;
        SetupView.Visibility = Visibility.Visible;
    }

    private async void OnStartClick(object sender, RoutedEventArgs e)
    {
        bool matchInfo = MatchInfoCheckBox.IsChecked == true;
        bool matchCover = MatchCoverCheckBox.IsChecked == true;

        if (!matchInfo && !matchCover)
        {
            DarkMessageDialog.ShowWarning(this, "提示", "请至少勾选「匹配信息」或「匹配封面」中的一项。");
            return;
        }

        await RunPreviewAsync(matchInfo, matchCover);
    }

    private async Task RunPreviewAsync(bool matchInfo, bool matchCover)
    {
        _cts = new CancellationTokenSource();
        _items.Clear();
        SetupView.Visibility = Visibility.Collapsed;
        ResultsView.Visibility = Visibility.Visible;
        StopBtn.Visibility = Visibility.Visible;
        BackToSetupBtn.Visibility = Visibility.Collapsed;
        MatchInfoCheckBox.IsEnabled = false;
        MatchCoverCheckBox.IsEnabled = false;
        ApplyBtn.IsEnabled = false;
        EmptyStatePanel.Visibility = Visibility.Collapsed;
        HeaderStatusText.Text = $"正在匹配 0 / {_targetGames.Count} 款游戏...";
        HeaderSubText.Text = "每款游戏匹配完成后会实时列出差异，随时停止也会保留已完成结果";

        try
        {
            var progress = new Progress<BatchMatchPreviewProgress>(p =>
            {
                if (p.NewProposal is not null)
                {
                    _items.Add(new MatchProposalItem(p.NewProposal));
                    UpdateApplyButtonState();
                }

                HeaderStatusText.Text = $"正在匹配 {p.Completed} / {p.Total} 款：{p.CurrentTitle}";
                HeaderSubText.Text = $"发现可更新 {_items.Count} 款 · 已一致 {p.UnchangedCount} 款 · 未命中 {p.SkippedCount} 款";
            });

            var result = await _matcher.PreviewBatchMatchAsync(
                _targetGames,
                matchInfo,
                matchCover,
                _selectedProvider,
                progress,
                _cts.Token);

            UpdateApplyButtonState();

            if (result.WasCanceled)
            {
                HeaderStatusText.Text = $"已停止匹配：已完成 {result.Completed} / {result.Total} 款，保留 {_items.Count} 条匹配结果";
                HeaderSubText.Text = $"数据源：{result.ProviderName} · 已一致 {result.Unchanged} 款 · 未命中 {result.Skipped} 款";

                if (_items.Count == 0)
                {
                    EmptyStateIcon.Text = "■";
                    EmptyStateIcon.Foreground = new SolidColorBrush(Color.FromRgb(245, 183, 79));
                    EmptyStateText.Text = "已停止匹配，当前暂无待审查的变更项。";
                    EmptyStatePanel.Visibility = Visibility.Visible;
                }
            }
            else if (_items.Count == 0)
            {
                HeaderStatusText.Text = $"匹配完成：共检查 {result.Total} 款游戏（数据源：{result.ProviderName}）";
                HeaderSubText.Text = $"已一致 {result.Unchanged} 款 · 未命中 {result.Skipped} 款";
                EmptyStateIcon.Text = "✓";
                EmptyStateIcon.Foreground = new SolidColorBrush(Color.FromRgb(74, 210, 149));
                EmptyStateText.Text = result.Unchanged > 0
                    ? "所有匹配到的游戏信息与封面均已是最新，无需更新！"
                    : "未在所选数据源中检索到新的可更新结果。";
                EmptyStatePanel.Visibility = Visibility.Visible;
            }
            else
            {
                HeaderStatusText.Text = $"匹配完成：共 {_items.Count} 款游戏有可更新项（数据源：{result.ProviderName}）";
                HeaderSubText.Text = $"请逐条核对差异后勾选应用 · 已一致 {result.Unchanged} 款 · 未命中 {result.Skipped} 款";
            }
        }
        catch (Exception ex)
        {
            UpdateApplyButtonState();
            HeaderStatusText.Text = _items.Count > 0
                ? $"匹配中断：已保留 {_items.Count} 条匹配结果"
                : "批量匹配出错";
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
            MatchInfoCheckBox.IsEnabled = true;
            MatchCoverCheckBox.IsEnabled = true;
        }
    }

    private void UpdateApplyButtonState()
    {
        int selected = _items.Count(x => x.IsSelected);
        ApplyBtn.Content = selected > 0 ? $"应用勾选的匹配 ({selected})" : "应用勾选的匹配";
        ApplyBtn.IsEnabled = selected > 0;
    }

    private void OnStopClick(object sender, RoutedEventArgs e) => _cts?.Cancel();

    private void OnProposalCheckClick(object sender, RoutedEventArgs e) => UpdateApplyButtonState();

    private void OnSelectAllClick(object sender, RoutedEventArgs e)
    {
        foreach (var item in _items) item.IsSelected = true;
        UpdateApplyButtonState();
    }

    private void OnSelectNoneClick(object sender, RoutedEventArgs e)
    {
        foreach (var item in _items) item.IsSelected = false;
        UpdateApplyButtonState();
    }

    private void OnApplyClick(object sender, RoutedEventArgs e)
    {
        ApprovedProposals = _items.Where(x => x.IsSelected).Select(x => x.Proposal).ToList();
        if (ApprovedProposals.Count == 0)
        {
            DarkMessageDialog.ShowWarning(this, "提示", "请至少勾选一条要应用的匹配结果。");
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

    public sealed class MatchProposalItem : INotifyPropertyChanged
    {
        private bool _isSelected = true;

        public BatchMatchProposal Proposal { get; }
        public string DisplayGameTitle => Proposal.OriginalEntry.DisplayTitleWithYear;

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

        public MatchProposalItem(BatchMatchProposal proposal) => Proposal = proposal;
    }
}
