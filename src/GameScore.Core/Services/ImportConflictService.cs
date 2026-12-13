using System.Text.RegularExpressions;
using GameScore.Core.Models;

namespace GameScore.Core.Services;

public enum ConflictResolutionAction
{
    KeepExisting,
    OverwriteWithImported,
    KeepBoth
}

public record ImportConflict(GameEntry Existing, GameEntry Imported);

public static partial class ImportConflictService
{
    [GeneratedRegex(@"[^a-zA-Z0-9\u4e00-\u9fff]+")]
    private static partial Regex NonAlnumCjkRegex();

    public static string NormalizeKey(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        return NonAlnumCjkRegex().Replace(text.Trim().ToLowerInvariant(), string.Empty);
    }

    public static bool IsSameGame(GameEntry a, GameEntry b)
    {
        var titleA = NormalizeKey(a.Title);
        var titleB = NormalizeKey(b.Title);
        if (!string.IsNullOrEmpty(titleA) && titleA == titleB)
            return true;

        var enA = NormalizeKey(a.EnglishTitle);
        var enB = NormalizeKey(b.EnglishTitle);
        if (!string.IsNullOrEmpty(enA) && enA == enB)
            return true;

        return false;
    }

    public static (List<GameEntry> NonConflicting, List<ImportConflict> Conflicts) PartitionImport(
        IEnumerable<GameEntry> existingGames,
        IEnumerable<GameEntry> incomingGames)
    {
        var existingList = existingGames.ToList();
        var nonConflicting = new List<GameEntry>();
        var conflicts = new List<ImportConflict>();

        foreach (var incoming in incomingGames)
        {
            var match = existingList.FirstOrDefault(e => IsSameGame(e, incoming));
            if (match is not null)
                conflicts.Add(new ImportConflict(match, incoming));
            else
                nonConflicting.Add(incoming);
        }

        return (nonConflicting, conflicts);
    }

    /// <summary>
    /// Merges imported data onto an existing record while preserving existing reviews/cover when the import leaves them blank.
    /// </summary>
    public static GameEntry BuildOverwrittenEntry(GameEntry existing, GameEntry imported)
    {
        return new GameEntry
        {
            Id = existing.Id,
            ListId = existing.ListId,
            Title = string.IsNullOrWhiteSpace(imported.Title) ? existing.Title : imported.Title,
            EnglishTitle = string.IsNullOrWhiteSpace(imported.EnglishTitle) ? existing.EnglishTitle : imported.EnglishTitle,
            PlayedVersionTitle = string.IsNullOrWhiteSpace(imported.PlayedVersionTitle) ? existing.PlayedVersionTitle : imported.PlayedVersionTitle,
            PlayedVersionYear = imported.PlayedVersionYear ?? existing.PlayedVersionYear,
            Score = imported.Score,
            ScoreLabel = imported.ScoreLabel,
            PlayedPlatforms = string.IsNullOrWhiteSpace(imported.PlayedPlatforms) ? existing.PlayedPlatforms : imported.PlayedPlatforms,
            OriginalTitle = string.IsNullOrWhiteSpace(imported.OriginalTitle) ? existing.OriginalTitle : imported.OriginalTitle,
            OriginalReleaseYear = imported.OriginalReleaseYear ?? existing.OriginalReleaseYear,
            OriginalPlatforms = string.IsNullOrWhiteSpace(imported.OriginalPlatforms) ? existing.OriginalPlatforms : imported.OriginalPlatforms,
            Notes = string.IsNullOrWhiteSpace(imported.Notes) ? existing.Notes : imported.Notes,
            ShortReview = string.IsNullOrWhiteSpace(imported.ShortReview) ? existing.ShortReview : imported.ShortReview,
            LongReview = string.IsNullOrWhiteSpace(imported.LongReview) ? existing.LongReview : imported.LongReview,
            CoverUrl = string.IsNullOrWhiteSpace(imported.CoverUrl) ? existing.CoverUrl : imported.CoverUrl,
            LocalCoverPath = string.IsNullOrWhiteSpace(imported.LocalCoverPath) ? existing.LocalCoverPath : imported.LocalCoverPath,
            ExternalSource = string.IsNullOrWhiteSpace(imported.ExternalSource) ? existing.ExternalSource : imported.ExternalSource,
            ExternalId = string.IsNullOrWhiteSpace(imported.ExternalId) ? existing.ExternalId : imported.ExternalId,
            ImportSource = string.IsNullOrWhiteSpace(existing.ImportSource) ? imported.ImportSource : existing.ImportSource,
            SteamAppId = string.IsNullOrWhiteSpace(existing.SteamAppId) ? imported.SteamAppId : existing.SteamAppId,
            PlaytimeHours = imported.PlaytimeHours ?? existing.PlaytimeHours,
            AchievementsUnlocked = imported.AchievementsUnlocked ?? existing.AchievementsUnlocked,
            AchievementsTotal = imported.AchievementsTotal ?? existing.AchievementsTotal,
            CreatedAt = existing.CreatedAt,
            UpdatedAt = DateTime.UtcNow
        };
    }

    /// <summary>
    /// Finds duplicate game IDs within the same list (keeping the earliest / richest record).
    /// </summary>
    public static List<GameEntry> FindDuplicatesInList(IEnumerable<GameEntry> games)
    {
        var kept = new List<GameEntry>();
        var duplicates = new List<GameEntry>();

        // Prefer keeping entries that already have reviews, cover, or lower Id
        var ordered = games
            .OrderByDescending(g => !string.IsNullOrWhiteSpace(g.LongReview))
            .ThenByDescending(g => !string.IsNullOrWhiteSpace(g.ShortReview))
            .ThenByDescending(g => !string.IsNullOrWhiteSpace(g.LocalCoverPath) || !string.IsNullOrWhiteSpace(g.CoverUrl))
            .ThenBy(g => g.Id);

        foreach (var g in ordered)
        {
            if (kept.Any(k => k.ListId == g.ListId && IsSameGame(k, g)))
                duplicates.Add(g);
            else
                kept.Add(g);
        }

        return duplicates;
    }
}
