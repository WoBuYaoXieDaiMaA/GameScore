using CommunityToolkit.Mvvm.ComponentModel;
using GameScore.Core.Models;

namespace GameScore.App.ViewModels;

public partial class GameItemViewModel : ObservableObject
{
    public int Rank { get; init; }
    public GameEntry Entry { get; init; } = new();

    [ObservableProperty] private bool _isChecked;

    public string RankDisplay => Entry.HasEffectiveScore ? $"#{Rank}" : "-";
    public string DisplayTitle => Entry.DisplayTitleWithYear;
    public string ShortTitle => Entry.Title;
    public string YearDisplay => Entry.PlayedVersionYear.HasValue ? Entry.PlayedVersionYear.Value.ToString() : string.Empty;
    public string EnglishTitle => Entry.EnglishTitle;
    public double? Score => Entry.EffectiveScore;
    public string DisplayScore => Entry.DisplayScore;
    public string PlayedPlatforms => Entry.PlayedPlatforms;
    public string ImportSourceDisplay => Entry.ImportSourceDisplay;
    public string CombinedNotes => Entry.CombinedNotes;
    public string ShortReviewPreview => string.IsNullOrWhiteSpace(Entry.ShortReview)
        ? (string.IsNullOrWhiteSpace(Entry.LongReview) ? "" : "📝 有长评")
        : Entry.ShortReview;
    public string BestCoverPath => !string.IsNullOrWhiteSpace(Entry.LocalCoverPath)
        ? Entry.LocalCoverPath
        : Entry.CoverUrl;
}

public class SidebarListItem
{
    public int? ListId { get; init; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int GameCount { get; set; }
    public bool IsPinned { get; set; }
    public bool ShowBottomDivider { get; set; }
    public bool IsAllView => ListId is null;

    public string Initial
    {
        get
        {
            var trimmed = Name.Trim();
            if (string.IsNullOrEmpty(trimmed)) return "?";
            return trimmed.Substring(0, 1).ToUpperInvariant();
        }
    }

    public string TooltipSummary
    {
        get
        {
            var header = IsPinned ? $"📌 {Name}（{GameCount} 款 · 已置顶）" : $"{Name}（{GameCount} 款）";
            return string.IsNullOrWhiteSpace(Description) ? header : $"{header}\n{Description}";
        }
    }
}

public record SortModeOption(string Label, GameScore.Core.Services.GameSortMode Mode);
