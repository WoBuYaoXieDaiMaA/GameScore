using GameScore.Infrastructure.Providers;

namespace GameScore.Tests;

public class IgdbMapperTests
{
    [Fact]
    public void MapToSearchResult_TracesRemasterToOriginalEarliestPlatformsAndYear()
    {
        var remaster = new IgdbGameDto
        {
            Id = 75235,
            Name = "Dark Souls: Remastered",
            Category = 9, // Remaster
            FirstReleaseDate = new DateTimeOffset(2018, 5, 24, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds(),
            Cover = new IgdbCoverDto { Url = "//images.igdb.com/igdb/image/upload/t_thumb/co1x78.jpg" },
            Platforms = new List<IgdbPlatformDto>
            {
                new() { Name = "PC (Microsoft Windows)" },
                new() { Name = "PlayStation 4" },
                new() { Name = "Nintendo Switch" }
            },
            AlternativeNames = new List<IgdbAltNameDto>
            {
                new() { Name = "黑暗之魂：重制版", Comment = "Chinese title" }
            },
            ParentGame = new IgdbGameDto
            {
                Id = 2155,
                Name = "Dark Souls",
                FirstReleaseDate = new DateTimeOffset(2011, 9, 22, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds(),
                ReleaseDates = new List<IgdbReleaseDateDto>
                {
                    new()
                    {
                        Date = new DateTimeOffset(2011, 9, 22, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds(),
                        Year = 2011,
                        Platform = new IgdbPlatformDto { Name = "PlayStation 3" }
                    },
                    new()
                    {
                        Date = new DateTimeOffset(2011, 10, 4, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds(),
                        Year = 2011,
                        Platform = new IgdbPlatformDto { Name = "Xbox 360" }
                    },
                    new()
                    {
                        Date = new DateTimeOffset(2012, 8, 24, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds(),
                        Year = 2012,
                        Platform = new IgdbPlatformDto { Name = "PC (Microsoft Windows)" }
                    }
                }
            }
        };

        var mapped = IgdbMapper.MapToSearchResult(remaster);

        Assert.Equal("黑暗之魂：重制版", mapped.Title);
        Assert.Equal("Dark Souls: Remastered", mapped.EnglishTitle);
        Assert.Equal(2018, mapped.ReleaseYear);
        Assert.True(mapped.IsRemasterOrRemake);
        Assert.Equal("Dark Souls", mapped.OriginalTitle);
        Assert.Equal(2011, mapped.OriginalReleaseYear);
        Assert.Equal(new[] { "PS3", "XBOX360" }, mapped.OriginalPlatforms);
        Assert.Equal("Origin PS3&XBOX360 2011", mapped.OriginBadge);
        Assert.Contains("t_cover_big", mapped.CoverUrl);
    }
}
