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
    public string ImportSource { get; set; } = string.Empty;
    public string SteamAppId { get; set; } = string.Empty;

    public double? PlaytimeHours { get; set; }
    public int? AchievementsUnlocked { get; set; }
    public int? AchievementsTotal { get; set; }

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

    public string PlaytimeDisplay
    {
        get
        {
            if (!PlaytimeHours.HasValue || PlaytimeHours.Value < 0)
                return string.Empty;
            var hours = PlaytimeHours.Value;
            if (hours == 0)
                return "0 小时";
            if (hours < 1.0)
                return $"{Math.Max(1, (int)Math.Round(hours * 60.0))} 分钟";
            return $"{hours.ToString("0.#", CultureInfo.InvariantCulture)} 小时";
        }
    }

    public string AchievementsDisplay
    {
        get
        {
            if (!AchievementsTotal.HasValue || AchievementsTotal.Value <= 0)
                return string.Empty;
            var total = AchievementsTotal.Value;
            var unlocked = Math.Clamp(AchievementsUnlocked ?? 0, 0, total);
            var pct = (int)Math.Round(unlocked * 100.0 / total);
            return $"{unlocked} / {total} ({pct}%)";
        }
    }

    public bool IsAllAchievementsUnlocked =>
        AchievementsTotal is > 0 && AchievementsUnlocked >= AchievementsTotal;

    public bool HasPlaytimeOrAchievements =>
        !string.IsNullOrEmpty(PlaytimeDisplay) || !string.IsNullOrEmpty(AchievementsDisplay);

    public string ImportSourceDisplay => (ImportSource ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "steam" => "steam",
        "网络" or "online" or "web" => "网络",
        _ => "本地"
    };

    public static (int? Unlocked, int? Total) ParseAchievementsText(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return (null, null);
        var s = input.Trim();
        var parenIdx = s.IndexOf('(');
        if (parenIdx > 0) s = s[..parenIdx].Trim();
        var parts = s.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 2
            && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var u)
            && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var t)
            && u >= 0 && t > 0)
        {
            return (Math.Min(u, t), t);
        }
        return (null, null);
    }

    private static string FormatScore(double value)
    {
        return Math.Abs(value - Math.Round(value)) < 0.0001
            ? Math.Round(value).ToString(CultureInfo.InvariantCulture)
            : value.ToString("0.#", CultureInfo.InvariantCulture);
    }
}
