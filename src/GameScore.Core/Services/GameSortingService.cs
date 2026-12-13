using GameScore.Core.Models;

namespace GameScore.Core.Services;

public enum GameSortMode
{
    ScoreDesc,
    ScoreAsc,
    PlayedYearDesc,
    OriginalYearAsc,
    TitleAsc,
    RecentlyUpdated
}

public static class GameSortingService
{
    public static IEnumerable<GameEntry> FilterAndSort(
        IEnumerable<GameEntry> source,
        string? searchQuery,
        string? platformFilter,
        bool onlyRated,
        GameSortMode sortMode)
    {
        IEnumerable<GameEntry> query = source;

        if (!string.IsNullOrWhiteSpace(searchQuery))
        {
            var term = searchQuery.Trim();
            query = query.Where(g => MatchesSearch(g, term));
        }

        if (!string.IsNullOrWhiteSpace(platformFilter) && !string.Equals(platformFilter, "全部平台", StringComparison.OrdinalIgnoreCase))
        {
            var pf = platformFilter.Trim();
            query = query.Where(g =>
                g.PlayedPlatforms.Split(new[] { '&', '/', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries)
                    .Any(p => string.Equals(p.Trim(), pf, StringComparison.OrdinalIgnoreCase)));
        }

        if (onlyRated)
        {
            query = query.Where(g => g.HasEffectiveScore);
        }

        return sortMode switch
        {
            GameSortMode.ScoreDesc => query
                .OrderByDescending(g => g.HasEffectiveScore)
                .ThenByDescending(g => g.EffectiveScore ?? double.MinValue)
                .ThenByDescending(g => g.HasExactScore)
                .ThenBy(g => g.HasEffectiveScore ? 0 : (string.IsNullOrWhiteSpace(g.ScoreLabel) ? 2 : 1))
                .ThenBy(g => g.HasEffectiveScore ? string.Empty : (g.ScoreLabel?.Trim() ?? string.Empty), StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(g => g.PlayedVersionYear ?? int.MaxValue),

            GameSortMode.ScoreAsc => query
                .OrderByDescending(g => g.HasEffectiveScore)
                .ThenBy(g => g.EffectiveScore ?? double.MaxValue)
                .ThenBy(g => g.HasExactScore)
                .ThenBy(g => g.HasEffectiveScore ? 0 : (string.IsNullOrWhiteSpace(g.ScoreLabel) ? 2 : 1))
                .ThenBy(g => g.HasEffectiveScore ? string.Empty : (g.ScoreLabel?.Trim() ?? string.Empty), StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase),

            GameSortMode.PlayedYearDesc => query
                .OrderByDescending(g => g.PlayedVersionYear.HasValue)
                .ThenByDescending(g => g.PlayedVersionYear ?? int.MinValue)
                .ThenByDescending(g => g.EffectiveScore ?? double.MinValue)
                .ThenByDescending(g => g.HasExactScore),

            GameSortMode.OriginalYearAsc => query
                .OrderBy(g => (g.OriginalReleaseYear ?? g.PlayedVersionYear) ?? int.MaxValue)
                .ThenByDescending(g => g.EffectiveScore ?? double.MinValue)
                .ThenByDescending(g => g.HasExactScore),

            GameSortMode.TitleAsc => query
                .OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase),

            GameSortMode.RecentlyUpdated => query
                .OrderByDescending(g => g.UpdatedAt),

            _ => query
        };
    }

    public static bool MatchesSearch(GameEntry g, string term)
    {
        return ContainsIgnoreCase(g.Title, term)
            || ContainsIgnoreCase(g.EnglishTitle, term)
            || ContainsIgnoreCase(g.PlayedVersionTitle, term)
            || ContainsIgnoreCase(g.OriginalTitle, term)
            || ContainsIgnoreCase(g.PlayedPlatforms, term)
            || ContainsIgnoreCase(g.OriginalPlatforms, term)
            || ContainsIgnoreCase(g.Notes, term)
            || ContainsIgnoreCase(g.ShortReview, term)
            || ContainsIgnoreCase(RichReviewSerializer.ExtractPlainText(g.LongReview), term)
            || ContainsIgnoreCase(g.ScoreLabel, term)
            || (g.PlayedVersionYear.HasValue && g.PlayedVersionYear.Value.ToString().Contains(term, StringComparison.OrdinalIgnoreCase))
            || (g.OriginalReleaseYear.HasValue && g.OriginalReleaseYear.Value.ToString().Contains(term, StringComparison.OrdinalIgnoreCase));
    }

    private static bool ContainsIgnoreCase(string? source, string term)
    {
        return !string.IsNullOrEmpty(source) && source.Contains(term, StringComparison.OrdinalIgnoreCase);
    }
}
