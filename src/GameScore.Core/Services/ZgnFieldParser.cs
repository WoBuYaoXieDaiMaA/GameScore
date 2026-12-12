using System.Globalization;
using System.Text.RegularExpressions;

namespace GameScore.Core.Services;

public static partial class ZgnFieldParser
{
    [GeneratedRegex(@"[（(]\s*(\d{4})\s*[）)]\s*$")]
    private static partial Regex TrailingYearRegex();

    [GeneratedRegex(@"(?i)\bOrigin\s+([A-Za-z0-9&/+\-\s]+?)\s+(\d{4})\b")]
    private static partial Regex OriginPlatformYearRegex();

    [GeneratedRegex(@"(?i)\bOrigin\s+(\d{4})\b")]
    private static partial Regex OriginYearOnlyRegex();

    public static (string CleanTitle, int? Year) ParseTitleAndYear(string? rawTitle)
    {
        if (string.IsNullOrWhiteSpace(rawTitle))
            return (string.Empty, null);

        var trimmed = rawTitle.Trim();
        var match = TrailingYearRegex().Match(trimmed);
        if (match.Success && int.TryParse(match.Groups[1].Value, out var year))
        {
            var clean = trimmed[..match.Index].Trim();
            return (clean, year);
        }

        return (trimmed, null);
    }

    public static (double? Score, string ScoreLabel) ParseScore(string? rawScore)
    {
        if (string.IsNullOrWhiteSpace(rawScore))
            return (null, string.Empty);

        var trimmed = rawScore.Trim();
        if (double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var num))
            return (num, string.Empty);

        return (null, trimmed);
    }

    public static (string RemainingNotes, string OriginalPlatforms, int? OriginalYear) ParseNotesAndOrigin(string? rawNotes)
    {
        if (string.IsNullOrWhiteSpace(rawNotes))
            return (string.Empty, string.Empty, null);

        var text = rawNotes.Trim();
        var match = OriginPlatformYearRegex().Match(text);
        if (match.Success && int.TryParse(match.Groups[2].Value, out var year))
        {
            var platforms = match.Groups[1].Value.Trim();
            var remaining = (text[..match.Index] + text[(match.Index + match.Length)..]).Trim(' ', ',', '，', ';', '；');
            return (remaining, platforms, year);
        }

        var yearMatch = OriginYearOnlyRegex().Match(text);
        if (yearMatch.Success && int.TryParse(yearMatch.Groups[1].Value, out var onlyYear))
        {
            var remaining = (text[..yearMatch.Index] + text[(yearMatch.Index + yearMatch.Length)..]).Trim(' ', ',', '，', ';', '；');
            return (remaining, string.Empty, onlyYear);
        }

        return (text, string.Empty, null);
    }
}
