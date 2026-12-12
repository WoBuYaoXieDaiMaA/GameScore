using System.Globalization;

namespace GameScore.Core.Models;

public class GameEntry
{
    public int Id { get; set; }
    public int ListId { get; set; }
    public GameList? List { get; set; }

    public string Title { get; set; } = string.Empty;
    public string EnglishTitle { get; set; } = string.Empty;
    public string PlayedVersionTitle { get; set; } = string.Empty;
    public int? PlayedVersionYear { get; set; }

    public double? Score { get; set; }
    public string ScoreLabel { get; set; } = string.Empty;

    public string PlayedPlatforms { get; set; } = string.Empty;

    public string OriginalTitle { get; set; } = string.Empty;
    public int? OriginalReleaseYear { get; set; }
    public string OriginalPlatforms { get; set; } = string.Empty;

    public string Notes { get; set; } = string.Empty;
    public string ShortReview { get; set; } = string.Empty;
    public string LongReview { get; set; } = string.Empty;

    public string CoverUrl { get; set; } = string.Empty;
    public string LocalCoverPath { get; set; } = string.Empty;

    public string ExternalSource { get; set; } = string.Empty;
    public string ExternalId { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public string DisplayTitleWithYear =>
        PlayedVersionYear.HasValue ? $"{Title}（{PlayedVersionYear.Value}）" : Title;

    public string DisplayScore =>
        Score.HasValue
            ? FormatScore(Score.Value)
            : (string.IsNullOrWhiteSpace(ScoreLabel) ? "未评" : ScoreLabel);

    /// <summary>
    /// Effective numeric score for sorting, ranking, filtering, and tier coloring.
    /// Exact numeric scores return Score; approximate '?'/'？' scores (e.g. "9?", "8？")
    /// use the leading digit * 10 (e.g. 9? -> 90, 8? -> 80).
    /// </summary>
    public double? EffectiveScore => Score ?? ParseApproximateScoreBase(ScoreLabel);

    public bool HasExactScore => Score.HasValue;

    public bool HasEffectiveScore => EffectiveScore.HasValue;

    public static double? ParseApproximateScoreBase(string? scoreLabel)
    {
        if (string.IsNullOrWhiteSpace(scoreLabel)) return null;
        var s = scoreLabel.Trim();
        if (s.Length >= 2 && (s.EndsWith('?') || s.EndsWith('？')) && char.IsAsciiDigit(s[0]))
            return (s[0] - '0') * 10.0;
        return null;
    }

    public string OriginSummary
    {
        get
        {
            var hasPlatform = !string.IsNullOrWhiteSpace(OriginalPlatforms);
            var hasYear = OriginalReleaseYear.HasValue;
            if (!hasPlatform && !hasYear) return string.Empty;
            if (hasPlatform && hasYear) return $"Origin {OriginalPlatforms} {OriginalReleaseYear}";
            if (hasPlatform) return $"Origin {OriginalPlatforms}";
            return $"Origin {OriginalReleaseYear}";
        }
    }

    public string CombinedNotes
    {
        get
        {
            var origin = OriginSummary;
            if (string.IsNullOrWhiteSpace(Notes)) return origin;
            if (string.IsNullOrWhiteSpace(origin)) return Notes;
            return $"{Notes}, {origin}";
        }
    }

    private static string FormatScore(double value)
    {
        return Math.Abs(value - Math.Round(value)) < 0.0001
            ? Math.Round(value).ToString(CultureInfo.InvariantCulture)
            : value.ToString("0.#", CultureInfo.InvariantCulture);
    }
}
