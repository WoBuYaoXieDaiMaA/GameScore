using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameScore.Core.Models;
using GameScore.Infrastructure.Providers;
using GameScore.Infrastructure.Settings;

namespace GameScore.App.ViewModels;

public enum OnlineSearchMode
{
    AddNew,
    MatchInfo,
    MatchCover
}

public partial class OnlineSearchViewModel : ObservableObject
{
    private readonly MetadataSearchCoordinator _coordinator;
    private readonly JsonSettingsStore _settingsStore;

    public ObservableCollection<ExternalGameSearchResult> Results { get; } = new();
    public ObservableCollection<GameList> TargetLists { get; } = new();
    public IReadOnlyList<string> ProviderChoices { get; } = new[]
    {
        "Auto (智能优选)",
        "Bangumi",
        "RAWG",
        "Steam",
        "IGDB"
    };

    [ObservableProperty] private string _query = string.Empty;
    [ObservableProperty] private string _selectedProviderChoice = "Auto (智能优选)";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _statusText = "输入游戏中文名或英文名搜索全网游戏库（默认免密钥支持 Bangumi 全平台中文库）";

    [ObservableProperty] private ExternalGameSearchResult? _selectedResult;
    [ObservableProperty] private string _selectedCoverPreviewUrl = string.Empty;
    [ObservableProperty] private GameList? _selectedTargetList;
    [ObservableProperty] private string _inputScore = string.Empty;
    [ObservableProperty] private string _inputPlayedPlatforms = string.Empty;
    [ObservableProperty] private string _inputShortReview = string.Empty;

    public OnlineSearchMode Mode { get; }
    public bool IsRematchMode => Mode != OnlineSearchMode.AddNew;
    public bool IsMatchCoverMode => Mode == OnlineSearchMode.MatchCover;
    public bool IsMatchInfoMode => Mode == OnlineSearchMode.MatchInfo;
    public string ConfirmButtonText => Mode switch
    {
        OnlineSearchMode.MatchCover => "✓ 应用此封面",
        OnlineSearchMode.MatchInfo => "✓ 应用此游戏信息",
        _ => "+ 添加到我的榜单"
    };
    public string EmptySelectionTitle => IsMatchCoverMode ? "在左侧选择要使用的封面" : "在左侧选择一款游戏";
    public string EmptySelectionHint => IsMatchCoverMode
        ? "仅替换封面，不会修改名称、年份或平台信息（Steam 源自动优先拉取竖版海报）"
        : (IsMatchInfoMode
            ? "仅更新游戏信息与原版记录，不会覆盖当前封面"
            : "将自动匹配最早发售版本、首发平台和年份");
    public bool ShowAddOnlyFields => Mode == OnlineSearchMode.AddNew;
    public bool ShowMetadataPreview => !IsMatchCoverMode;

    public bool DialogConfirmed { get; private set; }
    public string? SelectedLocalCoverPath { get; private set; }

    public OnlineSearchViewModel(
        MetadataSearchCoordinator coordinator,
        JsonSettingsStore settingsStore,
        IEnumerable<GameList> lists,
        int? defaultListId,
        OnlineSearchMode mode = OnlineSearchMode.AddNew,
        string? initialQuery = null,
        string? preferredProviderOverride = null)
    {
        _coordinator = coordinator;
        _settingsStore = settingsStore;
        Mode = mode;

        foreach (var l in lists) TargetLists.Add(l);
        SelectedTargetList = TargetLists.FirstOrDefault(l => l.Id == defaultListId) ?? TargetLists.FirstOrDefault();

        var preferred = !string.IsNullOrWhiteSpace(preferredProviderOverride)
            ? preferredProviderOverride
            : _settingsStore.Load().PreferredProvider;
        if (ProviderChoices.Contains(preferred))
            SelectedProviderChoice = preferred;

        if (!string.IsNullOrWhiteSpace(initialQuery))
            Query = initialQuery.Trim();
    }

    partial void OnSelectedResultChanged(ExternalGameSearchResult? value)
    {
        SelectedCoverPreviewUrl = value?.CoverUrl ?? string.Empty;
        if (value is null) return;
        InputPlayedPlatforms = value.PlatformsDisplay;
        _ = EnrichSelectedResultAsync(value);
    }

    public void SelectLocalCover(string localFilePath)
    {
        if (string.IsNullOrWhiteSpace(localFilePath)) return;
        SelectedLocalCoverPath = localFilePath;
        DialogConfirmed = true;
    }

    private async Task EnrichSelectedResultAsync(ExternalGameSearchResult selected)
    {
        if (selected.Source is not ("Steam" or "Bangumi" or "RAWG"))
            return;

        try
        {
            StatusText = $"正在获取《{selected.Title}》的详细信息与最早发售版本...";
            var provider = _coordinator.ResolveProvider(selected.Source);
            var details = await provider.GetDetailsAsync(selected.ExternalId);
            if (details is not null && SelectedResult?.ExternalId == selected.ExternalId)
            {
                selected.Title = details.Title;
                selected.EnglishTitle = details.EnglishTitle;
                selected.ReleaseYear = details.ReleaseYear;
                selected.OriginalReleaseYear = details.OriginalReleaseYear;
                selected.OriginalTitle = details.OriginalTitle;
                selected.OriginalPlatforms = details.OriginalPlatforms;
                selected.IsRemasterOrRemake = details.IsRemasterOrRemake;
                selected.Summary = details.Summary;
                if (!string.IsNullOrWhiteSpace(details.CoverUrl))
                {
                    selected.CoverUrl = details.CoverUrl;
                    SelectedCoverPreviewUrl = details.CoverUrl;
                }
                OnPropertyChanged(nameof(SelectedResult));

                var originInfo = string.IsNullOrWhiteSpace(selected.OriginBadge) ? "" : $" | {selected.OriginBadge}";
                StatusText = $"[{selected.Source}] 已匹配：{selected.Title} ({selected.ReleaseYear?.ToString() ?? "未知年份"}){originInfo}";
            }
        }
        catch
        {
            // Keep basic search result if detail fetch fails
        }
    }

    [RelayCommand]
    private async Task SearchAsync()
    {
        if (string.IsNullOrWhiteSpace(Query))
            return;

        IsBusy = true;
        Results.Clear();
        SelectedResult = null;

        try
        {
            var providerKey = SelectedProviderChoice.StartsWith("Auto", StringComparison.Ordinal)
                ? "Auto"
                : SelectedProviderChoice;
            var provider = _coordinator.ResolveProvider(providerKey);

            StatusText = $"正在通过 {provider.ProviderName} 搜索“{Query.Trim()}”...";
            var items = await provider.SearchAsync(Query.Trim(), 20);
            foreach (var item in items)
                Results.Add(item);

            StatusText = items.Count > 0
                ? $"[{provider.ProviderName}] 找到 {items.Count} 条结果（点击任意条目将自动追溯原版与最早发售平台/年份）"
                : $"[{provider.ProviderName}] 未找到匹配结果，可以尝试切换数据源或改用英文/中文名搜索。";
        }
        catch (Exception ex)
        {
            StatusText = $"搜索出错：{ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public bool CanConfirmAdd => SelectedResult is not null && (IsRematchMode || SelectedTargetList is not null);

    public void ConfirmAdd()
    {
        if (CanConfirmAdd)
            DialogConfirmed = true;
    }
}
