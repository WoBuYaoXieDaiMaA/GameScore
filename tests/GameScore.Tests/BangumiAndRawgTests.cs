using System.Text.Json;
using GameScore.Infrastructure.Providers;

namespace GameScore.Tests;

public class BangumiAndRawgTests
{
    [Fact]
    public void Bangumi_ParseSubjectElement_ExtractsChineseTitlePlatformsAndCover()
    {
        const string json = """
        {
          "id": 284100,
          "name": "ELDEN RING",
          "name_cn": "艾尔登法环",
          "date": "2022-02-25",
          "images": {
            "large": "https://lain.bgm.tv/pic/cover/l/0d/37/284100_6XFF9.jpg"
          },
          "infobox": [
            {
              "key": "平台",
              "value": [
                { "v": "PC" },
                { "v": "PS5" },
                { "v": "Xbox Series X/S" },
                { "v": "Nintendo Switch 2" }
              ]
            }
          ]
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var result = BangumiMetadataProvider.ParseSubjectElement(doc.RootElement);

        Assert.Equal("Bangumi", result.Source);
        Assert.Equal("艾尔登法环", result.Title);
        Assert.Equal("ELDEN RING", result.EnglishTitle);
        Assert.Equal(2022, result.ReleaseYear);
        Assert.Equal(new[] { "PC", "PS5", "XSX", "NS2" }, result.Platforms);
        Assert.Equal(new[] { "PC", "PS5", "XSX", "NS2" }, result.OriginalPlatforms);
        Assert.Contains("284100", result.CoverUrl);
    }

    [Fact]
    public void Rawg_ParseGameElement_ExtractsTitleYearAndNormalizedPlatforms()
    {
        const string json = """
        {
          "id": 3498,
          "name": "The Legend of Zelda: Tears of the Kingdom",
          "released": "2023-05-12",
          "background_image": "https://media.rawg.io/media/games/zelda.jpg",
          "platforms": [
            { "platform": { "name": "Nintendo Switch" } }
          ]
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var result = RawgMetadataProvider.ParseGameElement(doc.RootElement);

        Assert.Equal("RAWG", result.Source);
        Assert.Equal("The Legend of Zelda: Tears of the Kingdom", result.EnglishTitle);
        Assert.Equal(2023, result.ReleaseYear);
        Assert.Equal(new[] { "NS" }, result.Platforms);
        Assert.Equal("https://media.rawg.io/media/games/zelda.jpg", result.CoverUrl);
    }
}
