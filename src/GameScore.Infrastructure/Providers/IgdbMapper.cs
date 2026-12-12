using System.Text.Json.Serialization;
using GameScore.Core.Models;
using GameScore.Core.Services;

namespace GameScore.Infrastructure.Providers;

public class IgdbGameDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("summary")] public string? Summary { get; set; }
    [JsonPropertyName("first_release_date")] public long? FirstReleaseDate { get; set; }
    [JsonPropertyName("category")] public int? Category { get; set; }
    [JsonPropertyName("cover")] public IgdbCoverDto? Cover { get; set; }
    [JsonPropertyName("platforms")] public List<IgdbPlatformDto>? Platforms { get; set; }
    [JsonPropertyName("alternative_names")] public List<IgdbAltNameDto>? AlternativeNames { get; set; }
    [JsonPropertyName("release_dates")] public List<IgdbReleaseDateDto>? ReleaseDates { get; set; }
    [JsonPropertyName("version_parent")] public IgdbGameDto? VersionParent { get; set; }
    [JsonPropertyName("parent_game")] public IgdbGameDto? ParentGame { get; set; }
}

public class IgdbCoverDto
{
    [JsonPropertyName("url")] public string? Url { get; set; }
}

public class IgdbPlatformDto
{
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("abbreviation")] public string? Abbreviation { get; set; }
}

public class IgdbAltNameDto
{
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("comment")] public string? Comment { get; set; }
}

public class IgdbReleaseDateDto
{
    [JsonPropertyName("date")] public long? Date { get; set; }
    [JsonPropertyName("y")] public int? Year { get; set; }
    [JsonPropertyName("platform")] public IgdbPlatformDto? Platform { get; set; }
}

public static class IgdbMapper
{
    public static ExternalGameSearchResult MapToSearchResult(IgdbGameDto dto)
    {
        var playedYear = ExtractYear(dto.FirstReleaseDate, dto.ReleaseDates);
        var platforms = PlatformNormalizer.NormalizeDistinct(
            (dto.Platforms ?? new List<IgdbPlatformDto>()).Select(p => (p.Name, p.Abbreviation)));

        var chineseTitle = PickChineseTitle(dto.AlternativeNames);
        var coverUrl = FormatCoverUrl(dto.Cover?.Url);

        var originSource = ResolveOriginalGame(dto);
        var (origYear, origPlatforms) = ExtractEarliestRelease(originSource);
        bool isDerived = originSource.Id != dto.Id;

        return new ExternalGameSearchResult
        {
            Source = "IGDB",
            ExternalId = dto.Id.ToString(),
            Title = string.IsNullOrWhiteSpace(chineseTitle) ? dto.Name : chineseTitle,
            EnglishTitle = dto.Name,
            ReleaseYear = playedYear,
            Platforms = platforms,
            CoverUrl = coverUrl,
            Summary = dto.Summary ?? string.Empty,
            OriginalTitle = originSource.Name,
            OriginalReleaseYear = origYear,
            OriginalPlatforms = origPlatforms,
            IsRemasterOrRemake = isDerived || dto.Category is 8 or 9 or 10 or 11
        };
    }

    public static IgdbGameDto ResolveOriginalGame(IgdbGameDto dto)
    {
        if (dto.VersionParent is not null && !string.IsNullOrWhiteSpace(dto.VersionParent.Name))
            return dto.VersionParent;

        if (dto.ParentGame is not null && !string.IsNullOrWhiteSpace(dto.ParentGame.Name))
        {
            var parentYear = ExtractYear(dto.ParentGame.FirstReleaseDate, dto.ParentGame.ReleaseDates);
            var selfYear = ExtractYear(dto.FirstReleaseDate, dto.ReleaseDates);
            if (dto.Category is 8 or 9 or 10 or 11 || (parentYear.HasValue && (!selfYear.HasValue || parentYear.Value <= selfYear.Value)))
                return dto.ParentGame;
        }

        return dto;
    }

    public static (int? EarliestYear, List<string> EarliestPlatforms) ExtractEarliestRelease(IgdbGameDto game)
    {
        var dated = (game.ReleaseDates ?? new List<IgdbReleaseDateDto>())
            .Where(r => r.Date.HasValue || r.Year.HasValue)
            .Select(r => new
            {
                Timestamp = r.Date,
                Year = r.Year ?? (r.Date.HasValue ? DateTimeOffset.FromUnixTimeSeconds(r.Date.Value).UtcDateTime.Year : (int?)null),
                Platform = r.Platform
            })
            .Where(x => x.Year.HasValue)
            .ToList();

        if (dated.Count == 0)
        {
            var fallbackYear = game.FirstReleaseDate.HasValue
                ? DateTimeOffset.FromUnixTimeSeconds(game.FirstReleaseDate.Value).UtcDateTime.Year
                : (int?)null;
            var fallbackPlatforms = PlatformNormalizer.NormalizeDistinct(
                (game.Platforms ?? new List<IgdbPlatformDto>()).Select(p => (p.Name, p.Abbreviation)));
            return (fallbackYear, fallbackPlatforms);
        }

        var earliestYear = dated.Min(x => x.Year!.Value);
        var inEarliestYear = dated.Where(x => x.Year == earliestYear).ToList();

        // If exact timestamps exist in that earliest year, pick platforms within 30 days of the very first launch date
        var withTs = inEarliestYear.Where(x => x.Timestamp.HasValue).ToList();
        var selected = withTs.Count > 0
            ? withTs.Where(x => x.Timestamp!.Value <= withTs.Min(m => m.Timestamp!.Value) + 30L * 86400L).ToList()
            : inEarliestYear;

        var earliestPlatforms = PlatformNormalizer.NormalizeDistinct(
            selected.Where(x => x.Platform is not null).Select(x => (x.Platform!.Name, x.Platform!.Abbreviation)));

        return (earliestYear, earliestPlatforms);
    }

    private static int? ExtractYear(long? firstReleaseDate, List<IgdbReleaseDateDto>? releaseDates)
    {
        if (firstReleaseDate.HasValue)
            return DateTimeOffset.FromUnixTimeSeconds(firstReleaseDate.Value).UtcDateTime.Year;

        var years = (releaseDates ?? new List<IgdbReleaseDateDto>())
            .Select(r => r.Year ?? (r.Date.HasValue ? DateTimeOffset.FromUnixTimeSeconds(r.Date.Value).UtcDateTime.Year : (int?)null))
            .Where(y => y.HasValue)
            .Select(y => y!.Value)
            .ToList();

        return years.Count > 0 ? years.Min() : null;
    }

    private static string PickChineseTitle(List<IgdbAltNameDto>? altNames)
    {
        if (altNames is null || altNames.Count == 0) return string.Empty;

        // Prefer entries marked as Chinese in comment, else any entry containing CJK ideographs
        var preferred = altNames.FirstOrDefault(a =>
            !string.IsNullOrWhiteSpace(a.Name) &&
            ContainsCjk(a.Name) &&
            (a.Comment?.Contains("Chinese", StringComparison.OrdinalIgnoreCase) == true ||
             a.Comment?.Contains("Simplified", StringComparison.OrdinalIgnoreCase) == true));

        if (preferred?.Name is not null)
            return preferred.Name.Trim();

        var anyCjk = altNames.FirstOrDefault(a => !string.IsNullOrWhiteSpace(a.Name) && ContainsCjk(a.Name));
        return anyCjk?.Name?.Trim() ?? string.Empty;
    }

    private static bool ContainsCjk(string text)
    {
        foreach (var ch in text)
        {
            if (ch >= 0x4E00 && ch <= 0x9FFF)
                return true;
        }
        return false;
    }

    private static string FormatCoverUrl(string? rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl)) return string.Empty;
        var url = rawUrl.StartsWith("//", StringComparison.Ordinal) ? "https:" + rawUrl : rawUrl;
        return url.Replace("t_thumb", "t_cover_big", StringComparison.OrdinalIgnoreCase);
    }
}
