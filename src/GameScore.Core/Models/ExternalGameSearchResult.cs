namespace GameScore.Core.Models;

public class ExternalGameSearchResult
{
    public string Source { get; set; } = string.Empty;
    public string ExternalId { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;
    public string EnglishTitle { get; set; } = string.Empty;
    public List<string> AlternativeNames { get; set; } = new();
    public int? ReleaseYear { get; set; }
    public List<string> Platforms { get; set; } = new();

    public string CoverUrl { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public int Popularity { get; set; }

    public string OriginalTitle { get; set; } = string.Empty;
    public int? OriginalReleaseYear { get; set; }
    public List<string> OriginalPlatforms { get; set; } = new();
    public bool IsRemasterOrRemake { get; set; }

    public string PlatformsDisplay => string.Join("&", Platforms);
    public string OriginalPlatformsDisplay => string.Join("&", OriginalPlatforms);

    public string OriginBadge
    {
        get
        {
            if (OriginalReleaseYear is null && OriginalPlatforms.Count == 0)
                return string.Empty;
            var parts = new List<string> { "Origin" };
            if (OriginalPlatforms.Count > 0) parts.Add(OriginalPlatformsDisplay);
            if (OriginalReleaseYear.HasValue) parts.Add(OriginalReleaseYear.Value.ToString());
            return string.Join(" ", parts);
        }
    }
}
