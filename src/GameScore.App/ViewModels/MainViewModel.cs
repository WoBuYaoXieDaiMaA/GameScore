using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameScore.Core.Interfaces;
using GameScore.Core.Models;
using GameScore.Core.Services;
using GameScore.Infrastructure.ImportExport;
using GameScore.Infrastructure.Providers;
using GameScore.Infrastructure.Services;
using GameScore.Infrastructure.Settings;

namespace GameScore.App.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private readonly IGameRepository _repository;
    private readonly IExcelImporter _excelImporter;
    private readonly MetadataSearchCoordinator _searchCoordinator;
    private readonly LibraryMetadataMatcher _metadataMatcher;
    private readonly SteamLibraryImportService _steamImportService;
    private readonly AiGameAuditService _aiAuditService;
    private readonly CoverCacheService _coverCache;
    private readonly JsonSettingsStore _settingsStore;

    private List<GameEntry> _allLibraryCache = new();
    private List<GameEntry> _allLoadedGames = new();
    private CancellationTokenSource? _batchMatchCts;
    private bool _suppressSidebarChange;
    private bool _suppressFilterRefresh;
    private bool _preserveLongReviewExpanded;

    public event Action<string, bool>? ListTransitionRequested;

    public ObservableCollection<SidebarListItem> SidebarLists { get; } = new();
    public ObservableCollection<GameList> RawLists { get; } = new();
    public ObservableCollection<string> PlatformFilters { get; } = new() { "全部平台" };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ListViewGames))]
    [NotifyPropertyChangedFor(nameof(GridViewGames))]
    [NotifyPropertyChangedFor(nameof(CompactViewGames))]
    private IReadOnlyList<GameItemViewModel> _displayedGames = Array.Empty<GameItemViewModel>();

    public IReadOnlyList<GameItemViewModel> ListViewGames => IsListView ? DisplayedGames : Array.Empty<GameItemViewModel>();
    public IReadOnlyList<GameItemViewModel> GridViewGames => IsGridView ? DisplayedGames : Array.Empty<GameItemViewModel>();
    public IReadOnlyList<GameItemViewModel> CompactViewGames => IsCompactView ? DisplayedGames : Array.Empty<GameItemViewModel>();

    public IReadOnlyList<SortModeOption> SortOptions { get; } = new[]
    {
        new SortModeOption("评分从高到低", GameSortMode.ScoreDesc),
        new SortModeOption("评分从低到高", GameSortMode.ScoreAsc),
        new SortModeOption("游玩年份最新", GameSortMode.PlayedYearDesc),
        new SortModeOption("原版发售最早", GameSortMode.OriginalYearAsc),
        new SortModeOption("游戏名排序", GameSortMode.TitleAsc),
        new SortModeOption("最近编辑", GameSortMode.RecentlyUpdated)
    };

    [ObservableProperty] private SidebarListItem? _selectedSidebarList;
    [ObservableProperty] private GameItemViewModel? _selectedGameItem;
    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private string _selectedPlatformFilter = "全部平台";
    [ObservableProperty] private bool _onlyRated;
    [ObservableProperty] private SortModeOption _selectedSortOption;
    [ObservableProperty] private string _statusMessage = "就绪";
    [ObservableProperty] private bool _isBatchMatching;
    [ObservableProperty] private bool _isApiConnected;
    [ObservableProperty] private string _apiStatusText = "⚠ 未连接外部游戏库 API";

    // Detail drawer & Edit mode
    [ObservableProperty] private bool _isDetailOpen;
    [ObservableProperty] private bool _isEditingDetail;
    [ObservableProperty] private bool _isLongReviewExpanded;

    // Selection Mode
    [ObservableProperty] private bool _isSelectionMode;
    [ObservableProperty] private int _checkedCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsListView))]
    [NotifyPropertyChangedFor(nameof(IsGridView))]
    [NotifyPropertyChangedFor(nameof(IsCompactView))]
    [NotifyPropertyChangedFor(nameof(ListViewGames))]
    [NotifyPropertyChangedFor(nameof(GridViewGames))]
    [NotifyPropertyChangedFor(nameof(CompactViewGames))]
    private string _viewMode = "List";

    public bool IsListView => string.Equals(ViewMode, "List", StringComparison.OrdinalIgnoreCase);
    public bool IsGridView => string.Equals(ViewMode, "Grid", StringComparison.OrdinalIgnoreCase);
    public bool IsCompactView => string.Equals(ViewMode, "Compact", StringComparison.OrdinalIgnoreCase);

    // Detail fields (used for both display and edit)
    [ObservableProperty] private bool _hasSelectedGame;
    [ObservableProperty] private int _editId;
    [ObservableProperty] private int? _editListId;
    [ObservableProperty] private string _editTitle = string.Empty;
    [ObservableProperty] private string _editEnglishTitle = string.Empty;
    [ObservableProperty] private string _editPlayedVersionTitle = string.Empty;
    [ObservableProperty] private string _editPlayedYear = string.Empty;
    [ObservableProperty] private string _editScoreText = string.Empty;
    [ObservableProperty] private double? _detailNumericScore;
    [ObservableProperty] private string _detailDisplayScore = "未评";
    [ObservableProperty] private string _detailListName = string.Empty;
    [ObservableProperty] private string _editPlayedPlatforms = string.Empty;
    [ObservableProperty] private string _editOriginalTitle = string.Empty;
    [ObservableProperty] private string _editOriginalPlatforms = string.Empty;
    [ObservableProperty] private string _editOriginalYear = string.Empty;
    [ObservableProperty] private string _editNotes = string.Empty;
    [ObservableProperty] private string _editShortReview = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LongReviewCharCountText))]
    private string _editLongReview = string.Empty;

    public string LongReviewCharCountText => $"{RichReviewSerializer.GetPlainTextLength(EditLongReview)} 字";
    [ObservableProperty] private string _editCoverDisplay = string.Empty;
    [ObservableProperty] private string _editCoverUrl = string.Empty;
    [ObservableProperty] private string _editLocalCoverPath = string.Empty;
    [ObservableProperty] private string _editExternalSource = string.Empty;
    [ObservableProperty] private string _editExternalId = string.Empty;
    [ObservableProperty] private string _editImportSource = string.Empty;
    [ObservableProperty] private string _editSteamAppId = string.Empty;
    [ObservableProperty] private string _detailPlaytimeDisplay = string.Empty;
    [ObservableProperty] private string _detailAchievementsDisplay = string.Empty;
    [ObservableProperty] private bool _detailHasPlaytimeOrAchievements;
    [ObservableProperty] private bool _detailIsAllAchievementsUnlocked;
    [ObservableProperty] private string _editPlaytimeHours = string.Empty;
    [ObservableProperty] private string _editAchievementsText = string.Empty;

    public MainViewModel(
        IGameRepository repository,
        IExcelImporter excelImporter,
        MetadataSearchCoordinator searchCoordinator,
        LibraryMetadataMatcher metadataMatcher,
        SteamLibraryImportService steamImportService,
        AiGameAuditService aiAuditService,
        CoverCacheService coverCache,
        JsonSettingsStore settingsStore)
    {
        _repository = repository;
        _excelImporter = excelImporter;
        _searchCoordinator = searchCoordinator;
        _metadataMatcher = metadataMatcher;
        _steamImportService = steamImportService;
        _aiAuditService = aiAuditService;
        _coverCache = coverCache;
        _settingsStore = settingsStore;
        _selectedSortOption = SortOptions[0];
    }

    public async Task InitializeAsync()
    {
        var settings = _settingsStore.Load();
        ViewMode = settings.ViewMode is "Grid" or "Compact" ? settings.ViewMode : "List";
        RefreshApiStatus();

        await _repository.InitializeAsync();
        await ReloadAllAsync();
    }

    public async Task ReloadAfterDataDirectoryChangeAsync()
    {
        CloseDetail();
        IsSelectionMode = false;
        await _repository.InitializeAsync();
        await ReloadAllAsync();
        RefreshApiStatus();
        StatusMessage = $"已切换数据目录：{AppPaths.GetDataDirectory()}";
    }

    public void RefreshApiStatus()
    {
        var settings = _settingsStore.Load();
        var active = _searchCoordinator.ResolveProvider(settings.PreferredProvider);

        if (active.RequiresCredentials && !active.IsConfigured)
        {
            IsApiConnected = false;
            ApiStatusText = $"⚠ 未连接 {active.ProviderName} API（点此配置）";
            return;
        }

        IsApiConnected = true;
        ApiStatusText = active.RequiresCredentials
            ? $"● 已连接 {active.ProviderName} 游戏库"
            : $"● 已连接 {active.ProviderName} 免密钥库";
    }

    [RelayCommand]
    private void SetViewMode(string mode)
    {
        if (mode is not ("List" or "Grid" or "Compact")) return;
        bool changed = !string.Equals(ViewMode, mode, StringComparison.OrdinalIgnoreCase);
        ViewMode = mode;
        var settings = _settingsStore.Load();
        settings.ViewMode = mode;
        _settingsStore.Save(settings);
        if (changed)
            ListTransitionRequested?.Invoke(mode, true);
    }

    [RelayCommand]
    private void CloseDetail()
    {
        IsLongReviewExpanded = false;
        IsDetailOpen = false;
        IsEditingDetail = false;
        SelectedGameItem = null;
    }

    [RelayCommand]
    private void ToggleLongReviewExpanded()
    {
        if (!HasSelectedGame) return;
        IsLongReviewExpanded = !IsLongReviewExpanded;
    }

    [RelayCommand]
    private void CollapseLongReview()
    {
        IsLongReviewExpanded = false;
    }

    [RelayCommand]
    private void BeginEditDetail()
    {
        if (!HasSelectedGame) return;
        IsEditingDetail = true;
    }

    [RelayCommand]
    private void CancelEditDetail()
    {
        IsEditingDetail = false;
        if (SelectedGameItem is not null)
            LoadDetailFields(SelectedGameItem);
    }

    [RelayCommand]
    private void ToggleSelectionMode()
    {
        IsSelectionMode = !IsSelectionMode;
        if (IsSelectionMode)
        {
            IsDetailOpen = false;
            IsEditingDetail = false;
            SelectedGameItem = null;
        }
        ClearAllCheckmarks();
    }

    [RelayCommand]
    private void SelectAllDisplayed()
    {
        foreach (var item in DisplayedGames)
            item.IsChecked = true;
        RecountChecked();
    }

    [RelayCommand]
    private void ClearAllCheckmarks()
    {
        foreach (var item in DisplayedGames)
            item.IsChecked = false;
        RecountChecked();
    }

    public void RecountChecked()
    {
        CheckedCount = DisplayedGames.Count(x => x.IsChecked);
    }

    public List<GameEntry> GetCheckedEntries()
    {
        return DisplayedGames.Where(x => x.IsChecked).Select(x => x.Entry).ToList();
    }

    public async Task ReloadAllAsync(int? selectGameId = null, bool openDetail = false)
    {
        var previousListId = SelectedSidebarList?.ListId;
        var lists = await _repository.GetListsAsync();
        var allGames = await _repository.GetGamesByListAsync(null);
        _allLibraryCache = allGames;

        RawLists.Clear();
        foreach (var l in lists) RawLists.Add(l);

        _suppressSidebarChange = true;
        try
        {
            SidebarLists.Clear();
            SidebarLists.Add(new SidebarListItem
            {
                ListId = null,
                Name = "全部游戏",
                Description = "跨榜单查看所有收录的游戏",
                GameCount = allGames.Count
            });

            bool hasPinned = lists.Any(l => l.IsPinned);
            bool hasUnpinned = lists.Any(l => !l.IsPinned);
            int lastPinnedId = hasPinned && hasUnpinned ? lists.Last(l => l.IsPinned).Id : -1;

            foreach (var l in lists)
            {
                SidebarLists.Add(new SidebarListItem
                {
                    ListId = l.Id,
                    Name = l.Name,
                    Description = l.Description,
                    IsPinned = l.IsPinned,
                    ShowBottomDivider = l.Id == lastPinnedId,
                    GameCount = allGames.Count(g => g.ListId == l.Id)
                });
            }

            if (previousListId is not null)
                SelectedSidebarList = SidebarLists.FirstOrDefault(x => x.ListId == previousListId) ?? SidebarLists.Skip(1).FirstOrDefault() ?? SidebarLists.FirstOrDefault();
            else if (SelectedSidebarList is null)
                SelectedSidebarList = SidebarLists.Skip(1).FirstOrDefault() ?? SidebarLists.FirstOrDefault();
            else
                SelectedSidebarList = SidebarLists.FirstOrDefault();
        }
        finally
        {
            _suppressSidebarChange = false;
        }

        LoadGamesForSelectedListFromCache(selectGameId, openDetail, animateTransition: false);
    }

    partial void OnSelectedSidebarListChanged(SidebarListItem? value)
    {
        if (_suppressSidebarChange) return;
        IsLongReviewExpanded = false;
        LoadGamesForSelectedListFromCache(animateTransition: true);
    }

    partial void OnSearchQueryChanged(string value)
    {
        if (!_suppressFilterRefresh) ApplyFilterAndSort();
    }

    partial void OnSelectedPlatformFilterChanged(string value)
    {
        if (!_suppressFilterRefresh) ApplyFilterAndSort();
    }

    partial void OnOnlyRatedChanged(bool value)
    {
        if (!_suppressFilterRefresh) ApplyFilterAndSort();
    }

    partial void OnSelectedSortOptionChanged(SortModeOption value)
    {
        if (!_suppressFilterRefresh) ApplyFilterAndSort();
    }

    partial void OnSelectedGameItemChanged(GameItemViewModel? value)
    {
        if (value is null)
        {
            HasSelectedGame = false;
            if (!_preserveLongReviewExpanded)
                IsLongReviewExpanded = false;
            IsDetailOpen = false;
            IsEditingDetail = false;
            return;
        }

        if (IsSelectionMode)
        {
            value.IsChecked = !value.IsChecked;
            RecountChecked();
            SelectedGameItem = null;
            return;
        }

        LoadDetailFields(value);
        HasSelectedGame = true;
        IsDetailOpen = true;
        IsEditingDetail = false;
    }

    private void LoadDetailFields(GameItemViewModel value)
    {
        var g = value.Entry;
        EditId = g.Id;
        EditListId = g.ListId;
        DetailListName = RawLists.FirstOrDefault(l => l.Id == g.ListId)?.Name ?? "主榜";
        EditTitle = g.Title;
        EditEnglishTitle = g.EnglishTitle;
        EditPlayedVersionTitle = g.PlayedVersionTitle;
        EditPlayedYear = g.PlayedVersionYear?.ToString() ?? string.Empty;
        EditScoreText = g.Score.HasValue ? g.DisplayScore : g.ScoreLabel;
        DetailNumericScore = g.EffectiveScore;
        DetailDisplayScore = g.DisplayScore;
        EditPlayedPlatforms = g.PlayedPlatforms;
        EditOriginalTitle = g.OriginalTitle;
        EditOriginalPlatforms = g.OriginalPlatforms;
        EditOriginalYear = g.OriginalReleaseYear?.ToString() ?? string.Empty;
        EditNotes = g.Notes;
        EditShortReview = g.ShortReview;
        EditLongReview = g.LongReview;
        EditCoverUrl = g.CoverUrl;
        EditLocalCoverPath = g.LocalCoverPath;
        EditCoverDisplay = value.BestCoverPath;
        EditExternalSource = g.ExternalSource;
        EditExternalId = g.ExternalId;
        EditImportSource = g.ImportSource;
        EditSteamAppId = g.SteamAppId;
        DetailPlaytimeDisplay = g.PlaytimeDisplay;
        DetailAchievementsDisplay = g.AchievementsDisplay;
        DetailHasPlaytimeOrAchievements = g.HasPlaytimeOrAchievements;
        DetailIsAllAchievementsUnlocked = g.IsAllAchievementsUnlocked;
        EditPlaytimeHours = g.PlaytimeHours.HasValue
            ? g.PlaytimeHours.Value.ToString("0.#", CultureInfo.InvariantCulture)
            : string.Empty;
        EditAchievementsText = g.AchievementsTotal is > 0
            ? $"{g.AchievementsUnlocked ?? 0}/{g.AchievementsTotal.Value}"
            : string.Empty;
    }

    private void LoadGamesForSelectedListFromCache(
        int? selectGameId = null,
        bool openDetail = false,
        bool animateTransition = false)
    {
        var listId = SelectedSidebarList?.ListId;
        _allLoadedGames = listId.HasValue
            ? _allLibraryCache.Where(g => g.ListId == listId.Value).ToList()
            : _allLibraryCache.ToList();

        var currentPf = SelectedPlatformFilter;
        var platforms = _allLoadedGames
            .SelectMany(g => g.PlayedPlatforms.Split(new[] { '&', '/', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            .Select(p => p.Trim().ToUpperInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p)
            .ToList();

        _suppressFilterRefresh = true;
        try
        {
            var newFilters = new List<string>(platforms.Count + 1) { "全部平台" };
            newFilters.AddRange(platforms);

            bool filtersChanged = newFilters.Count != PlatformFilters.Count ||
                                  !newFilters.SequenceEqual(PlatformFilters, StringComparer.OrdinalIgnoreCase);
            if (filtersChanged)
            {
                PlatformFilters.Clear();
                foreach (var p in newFilters) PlatformFilters.Add(p);
            }

            SelectedPlatformFilter = newFilters.Contains(currentPf) ? currentPf : "全部平台";
        }
        finally
        {
            _suppressFilterRefresh = false;
        }

        ApplyFilterAndSort(selectGameId, openDetail);
        if (animateTransition)
            ListTransitionRequested?.Invoke(ViewMode, true);
    }

    private void ApplyFilterAndSort(int? selectGameId = null, bool openDetail = false)
    {
        var targetId = selectGameId ?? (IsDetailOpen ? SelectedGameItem?.Entry.Id : null);
        var sorted = GameSortingService.FilterAndSort(
            _allLoadedGames,
            SearchQuery,
            SelectedPlatformFilter,
            OnlyRated,
            SelectedSortOption.Mode).ToList();

        var nextItems = new List<GameItemViewModel>(sorted.Count);
        int rank = 1;
        foreach (var g in sorted)
        {
            var vm = new GameItemViewModel
            {
                Rank = g.HasEffectiveScore ? rank++ : 0,
                Entry = g
            };
            vm.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(GameItemViewModel.IsChecked))
                    RecountChecked();
            };
            nextItems.Add(vm);
        }

        // Single atomic replacement instead of N individual CollectionChanged events
        DisplayedGames = nextItems;

        if (targetId.HasValue && (openDetail || IsDetailOpen) && !IsSelectionMode)
        {
            SelectedGameItem = DisplayedGames.FirstOrDefault(x => x.Entry.Id == targetId.Value);
        }

        RecountChecked();
        StatusMessage = $"当前显示 {DisplayedGames.Count} / {_allLoadedGames.Count} 款游戏";
    }

    [RelayCommand]
    private async Task SaveSelectedGameAsync()
    {
        if (!HasSelectedGame || string.IsNullOrWhiteSpace(EditTitle))
        {
            StatusMessage = "游戏名不能为空。";
            return;
        }

        var (score, scoreLabel) = ZgnFieldParser.ParseScore(EditScoreText);
        int? playedYear = int.TryParse(EditPlayedYear.Trim(), out var py) ? py : null;
        int? origYear = int.TryParse(EditOriginalYear.Trim(), out var oy) ? oy : null;
        double? playtimeHours = double.TryParse(EditPlaytimeHours.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var pt) && pt >= 0
            ? Math.Round(pt, 1)
            : null;
        var (achUnlocked, achTotal) = GameEntry.ParseAchievementsText(EditAchievementsText);

        var entry = new GameEntry
        {
            Id = EditId,
            ListId = EditListId is > 0 ? EditListId.Value : (RawLists.FirstOrDefault()?.Id ?? 1),
            Title = EditTitle.Trim(),
            EnglishTitle = EditEnglishTitle.Trim(),
            PlayedVersionTitle = EditPlayedVersionTitle.Trim(),
            PlayedVersionYear = playedYear,
            Score = score,
            ScoreLabel = scoreLabel,
            PlayedPlatforms = EditPlayedPlatforms.Trim(),
            OriginalTitle = EditOriginalTitle.Trim(),
            OriginalPlatforms = EditOriginalPlatforms.Trim(),
            OriginalReleaseYear = origYear,
            Notes = EditNotes.Trim(),
            ShortReview = EditShortReview.Trim(),
            LongReview = EditLongReview,
            CoverUrl = EditCoverUrl,
            LocalCoverPath = EditLocalCoverPath,
            ExternalSource = EditExternalSource,
            ExternalId = EditExternalId,
            ImportSource = EditImportSource,
            SteamAppId = EditSteamAppId,
            PlaytimeHours = playtimeHours,
            AchievementsUnlocked = achUnlocked,
            AchievementsTotal = achTotal
        };

        await _repository.UpdateGameAsync(entry);
        IsEditingDetail = false;
        _preserveLongReviewExpanded = IsLongReviewExpanded;
        try
        {
            await ReloadAllAsync(entry.Id, openDetail: true);
        }
        finally
        {
            _preserveLongReviewExpanded = false;
        }
        StatusMessage = $"已保存《{entry.Title}》";
    }

    [RelayCommand]
    private async Task AddManualGameAsync()
    {
        if (IsSelectionMode) ToggleSelectionMode();
        var targetListId = SelectedSidebarList?.ListId ?? RawLists.FirstOrDefault()?.Id ?? 1;
        var created = await _repository.AddGameAsync(new GameEntry
        {
            ListId = targetListId,
            Title = "新游戏",
            PlayedPlatforms = "PC",
            ImportSource = "本地"
        });

        await ReloadAllAsync(created.Id, openDetail: true);
        IsEditingDetail = true;
        StatusMessage = "已创建新游戏条目，请在右侧编辑并保存。";
    }

    [RelayCommand]
    private async Task DeleteSelectedGameAsync()
    {
        if (!HasSelectedGame) return;
        var title = EditTitle;
        await _repository.DeleteGameAsync(EditId);
        CloseDetail();
        await ReloadAllAsync();
        StatusMessage = $"已删除《{title}》";
    }

    public async Task<int> DeleteCheckedGamesAsync()
    {
        var targets = GetCheckedEntries();
        if (targets.Count == 0) return 0;

        foreach (var g in targets)
            await _repository.DeleteGameAsync(g.Id);

        IsSelectionMode = false;
        await ReloadAllAsync();
        StatusMessage = $"已删除选中的 {targets.Count} 款游戏";
        return targets.Count;
    }

    public async Task MatchCheckedGamesAsync()
    {
        var targets = GetCheckedEntries();
        if (targets.Count == 0)
        {
            StatusMessage = "请先勾选要匹配的游戏。";
            return;
        }

        IsSelectionMode = false;
        await BatchMatchGamesAsync(targets);
    }

    public async Task AddFromOnlineResultAsync(
        ExternalGameSearchResult result,
        int targetListId,
        string scoreText,
        string playedPlatforms,
        string shortReview)
    {
        var (score, scoreLabel) = ZgnFieldParser.ParseScore(scoreText);
        var officialVersionName = !string.IsNullOrWhiteSpace(result.EnglishTitle)
            ? result.EnglishTitle.Trim()
            : result.Title.Trim();

        var localCover = string.Empty;
        var preferredCoverUrl = await _metadataMatcher.ResolvePlatformCoverUrlAsync(
            new GameEntry
            {
                Title = string.IsNullOrWhiteSpace(result.Title) ? result.EnglishTitle : result.Title,
                EnglishTitle = result.EnglishTitle,
                PlayedVersionTitle = officialVersionName,
                PlayedPlatforms = string.IsNullOrWhiteSpace(playedPlatforms) ? result.PlatformsDisplay : playedPlatforms.Trim(),
                PlayedVersionYear = result.ReleaseYear
            },
            result.CoverUrl);

        if (!string.IsNullOrWhiteSpace(preferredCoverUrl))
            localCover = await _coverCache.DownloadAndCacheAsync(preferredCoverUrl);

        var entry = new GameEntry
        {
            ListId = targetListId,
            Title = string.IsNullOrWhiteSpace(result.Title) ? result.EnglishTitle : result.Title,
            EnglishTitle = result.EnglishTitle,
            PlayedVersionTitle = officialVersionName,
            PlayedVersionYear = result.ReleaseYear,
            Score = score,
            ScoreLabel = scoreLabel,
            PlayedPlatforms = string.IsNullOrWhiteSpace(playedPlatforms) ? result.PlatformsDisplay : playedPlatforms.Trim(),
            OriginalTitle = result.OriginalTitle,
            OriginalReleaseYear = result.OriginalReleaseYear,
            OriginalPlatforms = result.OriginalPlatformsDisplay,
            ShortReview = shortReview.Trim(),
            CoverUrl = preferredCoverUrl ?? result.CoverUrl,
            LocalCoverPath = localCover,
            ExternalSource = result.Source,
            ExternalId = result.ExternalId,
            ImportSource = "网络"
        };

        var saved = await _repository.AddGameAsync(entry);
        await ReloadAllAsync(saved.Id, openDetail: true);
        StatusMessage = $"已添加《{saved.Title}》到榜单";
    }

    public async Task<(int TargetListId, string DetectedListNote, List<GameEntry> NonConflicting, List<ImportConflict> Conflicts)> PrepareExcelImportAsync(string filePath, int? explicitTargetListId = null)
    {
        var targetListId = explicitTargetListId ?? SelectedSidebarList?.ListId ?? RawLists.FirstOrDefault()?.Id ?? 1;
        var result = await _excelImporter.ImportAsync(filePath, targetListId);
        var existingInTarget = await _repository.GetGamesByListAsync(targetListId);
        var (nonConflicting, conflicts) = ImportConflictService.PartitionImport(existingInTarget, result.Entries);
        return (targetListId, result.DetectedListNote, nonConflicting, conflicts);
    }

    public async Task<(int Added, int Overwritten, int Skipped, List<GameEntry> AffectedEntries)> CommitExcelImportAsync(
        int targetListId,
        string detectedListNote,
        List<GameEntry> entriesToAdd,
        List<GameEntry> entriesToOverwrite,
        int skippedCount)
    {
        if (!string.IsNullOrWhiteSpace(detectedListNote))
        {
            var list = RawLists.FirstOrDefault(l => l.Id == targetListId);
            if (list is not null && string.IsNullOrWhiteSpace(list.Description))
            {
                list.Description = detectedListNote;
                await _repository.UpdateListAsync(list);
            }
        }

        var affected = new List<GameEntry>();
        if (entriesToAdd.Count > 0)
        {
            await _repository.BulkAddGamesAsync(entriesToAdd);
            affected.AddRange(entriesToAdd);
        }

        foreach (var entry in entriesToOverwrite)
        {
            await _repository.UpdateGameAsync(entry);
            affected.Add(entry);
        }

        await ReloadAllAsync();
        StatusMessage = $"导入完成：新增 {entriesToAdd.Count} 款，覆盖 {entriesToOverwrite.Count} 款，跳过 {skippedCount} 款";
        return (entriesToAdd.Count, entriesToOverwrite.Count, skippedCount, affected);
    }

    public async Task<int> DeduplicateLibraryAsync()
    {
        var allGames = await _repository.GetGamesByListAsync(null);
        var duplicates = ImportConflictService.FindDuplicatesInList(allGames);
        foreach (var dup in duplicates)
            await _repository.DeleteGameAsync(dup.Id);

        if (duplicates.Count > 0)
        {
            await ReloadAllAsync();
            StatusMessage = $"已清理 {duplicates.Count} 条重复游戏记录";
        }

        return duplicates.Count;
    }

    [RelayCommand]
    public async Task BatchMatchGamesAsync(IList<GameEntry>? targetEntries = null)
    {
        if (IsBatchMatching) return;

        var list = targetEntries ?? _allLoadedGames.ToList();
        if (list.Count == 0)
        {
            StatusMessage = "当前榜单没有可匹配的游戏。";
            return;
        }

        IsBatchMatching = true;
        _batchMatchCts = new CancellationTokenSource();
        var preferred = _settingsStore.Load().PreferredProvider;

        var progress = new Progress<MatchProgress>(p =>
        {
            StatusMessage = $"正在匹配全网游戏库 ({p.Current}/{p.Total})：{p.CurrentTitle}  [已匹配 {p.MatchedCount} / 未命中 {p.SkippedCount}]";
        });

        try
        {
            var summary = await _metadataMatcher.MatchBatchAsync(list, _repository, preferred, progress, _batchMatchCts.Token);
            await ReloadAllAsync(IsDetailOpen ? SelectedGameItem?.Entry.Id : null, openDetail: IsDetailOpen);
            StatusMessage = $"[{summary.ProviderName}] 批量匹配完成：成功 {summary.Matched} 款，未命中 {summary.Skipped} 款（共 {summary.Total} 款）";
        }
        catch (OperationCanceledException)
        {
            await ReloadAllAsync(IsDetailOpen ? SelectedGameItem?.Entry.Id : null, openDetail: IsDetailOpen);
            StatusMessage = "已取消批量匹配（已匹配的结果已保存）。";
        }
        catch (Exception ex)
        {
            StatusMessage = $"批量匹配出错：{ex.Message}";
        }
        finally
        {
            IsBatchMatching = false;
            _batchMatchCts?.Dispose();
            _batchMatchCts = null;
        }
    }

    [RelayCommand]
    private void CancelBatchMatch()
    {
        _batchMatchCts?.Cancel();
    }

    public async Task CreateListAsync(string name, string description)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        var created = await _repository.AddListAsync(new GameList
        {
            Name = name.Trim(),
            Description = description.Trim(),
            SortOrder = RawLists.Count
        });
        await ReloadAllAsync();
        SelectedSidebarList = SidebarLists.FirstOrDefault(x => x.ListId == created.Id);
        StatusMessage = $"已新建榜单「{created.Name}」";
    }

    public async Task RenameListAsync(int listId, string name, string description)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        var existing = RawLists.FirstOrDefault(l => l.Id == listId);
        if (existing is null) return;

        existing.Name = name.Trim();
        existing.Description = description.Trim();
        await _repository.UpdateListAsync(existing);
        await ReloadAllAsync(IsDetailOpen ? SelectedGameItem?.Entry.Id : null, openDetail: IsDetailOpen);
        StatusMessage = $"已重命名榜单为「{existing.Name}」";
    }

    public async Task TogglePinListAsync(int listId)
    {
        var target = RawLists.FirstOrDefault(l => l.Id == listId);
        if (target is null) return;

        target.IsPinned = !target.IsPinned;
        await _repository.UpdateListAsync(target);
        await ReloadAllAsync(IsDetailOpen ? SelectedGameItem?.Entry.Id : null, openDetail: IsDetailOpen);
        StatusMessage = target.IsPinned ? $"已置顶榜单「{target.Name}」" : $"已取消置顶榜单「{target.Name}」";
    }

    public async Task DeleteListByIdAsync(int listId)
    {
        if (RawLists.Count <= 1)
        {
            StatusMessage = "至少保留一个榜单。";
            return;
        }
        var target = RawLists.FirstOrDefault(l => l.Id == listId);
        var name = target?.Name ?? "榜单";
        bool wasSelected = SelectedSidebarList?.ListId == listId;
        await _repository.DeleteListAsync(listId);
        if (wasSelected)
        {
            SelectedSidebarList = null;
            CloseDetail();
        }
        await ReloadAllAsync();
        StatusMessage = $"已删除榜单「{name}」";
    }

    public async Task DeleteCurrentListAsync()
    {
        if (SelectedSidebarList?.ListId is not int listId) return;
        await DeleteListByIdAsync(listId);
    }

    public async Task ExportJsonAsync(string filePath)
    {
        await LibraryExportService.ExportToJsonAsync(filePath, DisplayedGames.Select(x => x.Entry));
        StatusMessage = $"已导出 JSON 到 {filePath}";
    }

    public async Task ExportCsvAsync(string filePath)
    {
        await LibraryExportService.ExportToCsvAsync(filePath, DisplayedGames.Select(x => x.Entry));
        StatusMessage = $"已导出 CSV 到 {filePath}";
    }

    public async Task ApplyManualInfoMatchAsync(ExternalGameSearchResult selected)
    {
        if (!HasSelectedGame) return;
        var current = await _repository.GetGameByIdAsync(EditId);
        if (current is null) return;

        // Update metadata fields only; preserve the user's current cover
        LibraryMetadataMatcher.ApplyMatch(current, selected);

        await _repository.UpdateGameAsync(current);
        await ReloadAllAsync(current.Id, openDetail: true);
        StatusMessage = $"已更新《{current.Title}》的游戏信息";
    }

    public async Task ApplyManualCoverMatchAsync(string coverUrlOrLocalPath)
    {
        if (!HasSelectedGame || string.IsNullOrWhiteSpace(coverUrlOrLocalPath)) return;
        var current = await _repository.GetGameByIdAsync(EditId);
        if (current is null) return;

        if (File.Exists(coverUrlOrLocalPath))
        {
            var coversDir = AppPaths.GetCoversDirectory();
            var ext = Path.GetExtension(coverUrlOrLocalPath);
            if (string.IsNullOrWhiteSpace(ext)) ext = ".jpg";
            var destPath = Path.Combine(coversDir, $"local_{Guid.NewGuid():N}{ext}");
            File.Copy(coverUrlOrLocalPath, destPath, overwrite: true);
            current.CoverUrl = string.Empty;
            current.LocalCoverPath = destPath;
        }
        else
        {
            current.CoverUrl = coverUrlOrLocalPath;
            var localCover = await _coverCache.DownloadAndCacheAsync(coverUrlOrLocalPath);
            if (!string.IsNullOrWhiteSpace(localCover))
                current.LocalCoverPath = localCover;
        }

        await _repository.UpdateGameAsync(current);
        await ReloadAllAsync(current.Id, openDetail: true);
        StatusMessage = $"已更新《{current.Title}》的封面";
    }

    public async Task<int> ClearCurrentListAsync()
    {
        var listId = SelectedSidebarList?.ListId ?? RawLists.FirstOrDefault()?.Id;
        var games = await _repository.GetGamesByListAsync(listId);
        foreach (var g in games)
            await _repository.DeleteGameAsync(g.Id);

        if (games.Count > 0)
        {
            CloseDetail();
            IsSelectionMode = false;
            await ReloadAllAsync();
            StatusMessage = $"已清空 {games.Count} 款游戏记录";
        }

        return games.Count;
    }

    public List<GameEntry> GetDisplayedEntries() => DisplayedGames.Select(x => x.Entry).ToList();

    public List<GameEntry> GetEntriesForList(int? listId)
    {
        var source = listId.HasValue
            ? _allLibraryCache.Where(g => g.ListId == listId.Value)
            : _allLibraryCache;
        return GameSortingService.FilterAndSort(source, null, "全部平台", false, SelectedSortOption.Mode).ToList();
    }

    public async Task<int> ApplyBatchMatchProposalsAsync(IReadOnlyList<BatchMatchProposal> approvedProposals)
    {
        if (approvedProposals.Count == 0) return 0;

        int applied = 0;
        var coverTasks = new List<(GameEntry Entry, string CoverUrl)>();
        var toUpdate = new List<GameEntry>();

        foreach (var proposal in approvedProposals)
        {
            var current = await _repository.GetGameByIdAsync(proposal.GameId);
            if (current is null) continue;

            bool changed = false;
            if (proposal.ApplyInfo && proposal.MatchedResult is not null)
            {
                LibraryMetadataMatcher.ApplyMatch(current, proposal.MatchedResult);
                changed = true;
            }
            if (proposal.ApplyCover && !string.IsNullOrWhiteSpace(proposal.SuggestedCoverUrl))
            {
                current.CoverUrl = proposal.SuggestedCoverUrl;
                coverTasks.Add((current, proposal.SuggestedCoverUrl));
                changed = true;
            }

            if (changed)
                toUpdate.Add(current);
        }

        if (coverTasks.Count > 0)
        {
            using var gate = new SemaphoreSlim(6);
            var downloads = coverTasks.Select(async job =>
            {
                await gate.WaitAsync();
                try
                {
                    var localCover = await _coverCache.DownloadAndCacheAsync(job.CoverUrl);
                    if (!string.IsNullOrWhiteSpace(localCover))
                        job.Entry.LocalCoverPath = localCover;
                }
                finally
                {
                    gate.Release();
                }
            });
            await Task.WhenAll(downloads);
        }

        foreach (var entry in toUpdate)
        {
            await _repository.UpdateGameAsync(entry);
            applied++;
        }

        if (applied > 0)
        {
            await ReloadAllAsync(IsDetailOpen ? SelectedGameItem?.Entry.Id : null, openDetail: IsDetailOpen);
            StatusMessage = $"已应用批量匹配更新 {applied} 款游戏";
        }

        return applied;
    }

    public async Task<int> ApplyAiAuditFixesAsync(IReadOnlyList<AiAuditIssue> approvedIssues)
    {
        foreach (var issue in approvedIssues)
        {
            var current = await _repository.GetGameByIdAsync(issue.GameId);
            if (current is null) continue;

            if (issue.IsCoverIssue)
            {
                if (!string.IsNullOrWhiteSpace(issue.SuggestedCoverUrl))
                {
                    current.CoverUrl = issue.SuggestedCoverUrl;
                    var localCover = await _coverCache.DownloadAndCacheAsync(issue.SuggestedCoverUrl);
                    if (!string.IsNullOrWhiteSpace(localCover))
                        current.LocalCoverPath = localCover;
                    await _repository.UpdateGameAsync(current);
                }
            }
            else
            {
                AiGameAuditService.ApplyIssueToEntry(current, issue);
                await _repository.UpdateGameAsync(current);
            }
        }

        if (approvedIssues.Count > 0)
        {
            await ReloadAllAsync(IsDetailOpen ? SelectedGameItem?.Entry.Id : null, openDetail: IsDetailOpen);
            StatusMessage = $"已应用 AI 审查修正 {approvedIssues.Count} 项";
        }

        return approvedIssues.Count;
    }

    public void RefreshThemeBindings()
    {
        ApplyFilterAndSort(IsDetailOpen ? SelectedGameItem?.Entry.Id : null, openDetail: IsDetailOpen);
        OnPropertyChanged(nameof(DetailNumericScore));
    }

    public async Task<(int Added, int Updated, int Skipped)> CommitSteamImportAsync(
        int targetListId,
        IReadOnlyList<(SteamLibraryGame Game, GameEntry? MatchedEntry)> selectedItems,
        bool importPlaytime,
        bool importAchievements,
        bool updateExistingGames,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        var existingById = (await _repository.GetGamesByListAsync(null, ct))
            .ToDictionary(g => g.Id);
        var toAdd = new List<GameEntry>();
        var toUpdate = new List<GameEntry>();
        int skipped = 0;

        var coverJobs = new List<(GameEntry Entry, SteamLibraryGame Steam)>();

        foreach (var (sg, matchedEntry) in selectedItems)
        {
            ct.ThrowIfCancellationRequested();
            GameEntry? existing = matchedEntry is not null && existingById.TryGetValue(matchedEntry.Id, out var fresh)
                ? fresh
                : null;

            if (existing is not null)
            {
                if (!updateExistingGames)
                {
                    skipped++;
                    continue;
                }

                bool changed = false;
                if (!string.IsNullOrWhiteSpace(sg.AppId) && !string.Equals(existing.SteamAppId, sg.AppId, StringComparison.Ordinal))
                {
                    existing.SteamAppId = sg.AppId;
                    changed = true;
                }
                if (importPlaytime && (sg.PlaytimeMinutes > 0 || !existing.PlaytimeHours.HasValue))
                {
                    existing.PlaytimeHours = sg.PlaytimeHours;
                    changed = true;
                }
                if (importAchievements && sg.AchievementsTotal is > 0)
                {
                    existing.AchievementsUnlocked = sg.AchievementsUnlocked;
                    existing.AchievementsTotal = sg.AchievementsTotal;
                    changed = true;
                }
                if (string.IsNullOrWhiteSpace(existing.ExternalSource) && !string.IsNullOrWhiteSpace(sg.AppId))
                {
                    existing.ExternalSource = "Steam";
                    existing.ExternalId = sg.AppId;
                    changed = true;
                }
                if (string.IsNullOrWhiteSpace(existing.CoverUrl) && string.IsNullOrWhiteSpace(existing.LocalCoverPath))
                {
                    coverJobs.Add((existing, sg));
                    changed = true;
                }

                if (changed) toUpdate.Add(existing);
                else skipped++;
            }
            else
            {
                var entry = new GameEntry
                {
                    ListId = targetListId,
                    Title = sg.DisplayTitle,
                    EnglishTitle = sg.BestEnglishTitle,
                    PlayedVersionTitle = sg.BestEnglishTitle,
                    PlayedPlatforms = "PC",
                    ExternalSource = "Steam",
                    ExternalId = sg.AppId,
                    ImportSource = "steam",
                    SteamAppId = sg.AppId,
                    PlaytimeHours = importPlaytime ? sg.PlaytimeHours : null,
                    AchievementsUnlocked = importAchievements && sg.AchievementsTotal is > 0 ? sg.AchievementsUnlocked : null,
                    AchievementsTotal = importAchievements && sg.AchievementsTotal is > 0 ? sg.AchievementsTotal : null
                };
                toAdd.Add(entry);
                coverJobs.Add((entry, sg));
            }
        }

        // Download & cache Steam vertical covers concurrently (fallback to header.jpg if 600x900 missing)
        if (coverJobs.Count > 0)
        {
            using var gate = new SemaphoreSlim(6);
            int done = 0;
            var tasks = coverJobs.Select(async job =>
            {
                await gate.WaitAsync(ct);
                try
                {
                    ct.ThrowIfCancellationRequested();
                    var local = await _coverCache.DownloadAndCacheAsync(job.Steam.VerticalCoverUrl, ct);
                    if (!string.IsNullOrWhiteSpace(local))
                    {
                        job.Entry.CoverUrl = job.Steam.VerticalCoverUrl;
                        job.Entry.LocalCoverPath = local;
                    }
                    else
                    {
                        var fallbackLocal = await _coverCache.DownloadAndCacheAsync(job.Steam.HeaderCoverUrl, ct);
                        job.Entry.CoverUrl = job.Steam.HeaderCoverUrl;
                        if (!string.IsNullOrWhiteSpace(fallbackLocal))
                            job.Entry.LocalCoverPath = fallbackLocal;
                    }

                    var cur = Interlocked.Increment(ref done);
                    progress?.Report($"正在缓存封面 ({cur}/{coverJobs.Count})：{job.Steam.Name}");
                }
                finally
                {
                    gate.Release();
                }
            });
            await Task.WhenAll(tasks);
        }

        progress?.Report("正在写入数据库...");
        if (toAdd.Count > 0)
            await _repository.BulkAddGamesAsync(toAdd, ct);
        foreach (var entry in toUpdate)
            await _repository.UpdateGameAsync(entry, ct);

        await ReloadAllAsync(IsDetailOpen ? SelectedGameItem?.Entry.Id : null, openDetail: IsDetailOpen);
        StatusMessage = $"Steam 导入完成：新增 {toAdd.Count} 款，同步更新 {toUpdate.Count} 款，跳过 {skipped} 款";
        return (toAdd.Count, toUpdate.Count, skipped);
    }

    public LibraryMetadataMatcher MetadataMatcher => _metadataMatcher;
    public SteamLibraryImportService SteamImportService => _steamImportService;
    public AiGameAuditService AiAuditService => _aiAuditService;
    public CoverCacheService CoverCache => _coverCache;
    public MetadataSearchCoordinator SearchCoordinator => _searchCoordinator;
    public JsonSettingsStore SettingsStore => _settingsStore;
    public IReadOnlyList<GameEntry> AllLibraryEntries => _allLibraryCache;
}
