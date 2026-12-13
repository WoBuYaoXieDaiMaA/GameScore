using GameScore.Core.Models;
using GameScore.Infrastructure.Data;
using GameScore.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace GameScore.Tests;

public class SteamLibraryImportTests
{
    [Theory]
    [InlineData("76561198012345678", "76561198012345678", null)]
    [InlineData("https://steamcommunity.com/profiles/76561198012345678/", "76561198012345678", null)]
    [InlineData("https://steamcommunity.com/id/gabelogannewell/", null, "gabelogannewell")]
    [InlineData("mycustomid", null, "mycustomid")]
    public void ParseSteamIdInput_HandlesId64UrlsAndVanity(string input, string? expectedId, string? expectedVanity)
    {
        var (id64, vanity) = SteamLibraryImportService.ParseSteamIdInput(input);
        Assert.Equal(expectedId, id64);
        Assert.Equal(expectedVanity, vanity);
    }

    [Fact]
    public void ParseOwnedGamesJson_ParsesSortsAndFiltersTools()
    {
        const string json = """
        {
          "response": {
            "game_count": 3,
            "games": [
              { "appid": 228980, "name": "Steamworks Common Redistributables", "playtime_forever": 0 },
              { "appid": 367520, "name": "Hollow Knight", "playtime_forever": 2730 },
              { "appid": 1245620, "name": "ELDEN RING", "playtime_forever": 7540 }
            ]
          }
        }
        """;

        var games = SteamLibraryImportService.ParseOwnedGamesJson(json);

        Assert.Equal(2, games.Count);
        Assert.Equal("1245620", games[0].AppId);
        Assert.Equal("ELDEN RING", games[0].Name);
        Assert.Equal(125.7, games[0].PlaytimeHours);
        Assert.Equal("367520", games[1].AppId);
        Assert.Equal(45.5, games[1].PlaytimeHours);
    }

    [Fact]
    public void ParsePlayerAchievementsJson_CountsUnlockedAndTotalOnly()
    {
        const string json = """
        {
          "playerstats": {
            "steamID": "76561198012345678",
            "gameName": "ELDEN RING",
            "achievements": [
              { "apiname": "ACH_1", "achieved": 1 },
              { "apiname": "ACH_2", "achieved": 0 },
              { "apiname": "ACH_3", "achieved": 1 }
            ],
            "success": true
          }
        }
        """;

        var parsed = SteamLibraryImportService.ParsePlayerAchievementsJson(json);

        Assert.NotNull(parsed);
        Assert.Equal((2, 3), parsed.Value);

        const string noAchJson = """{ "playerstats": { "error": "Requested app has no stats", "success": false } }""";
        Assert.Null(SteamLibraryImportService.ParsePlayerAchievementsJson(noAchJson));
    }

    [Fact]
    public void LocalSteamParsers_ParseVdfAcfAndPlaytimes()
    {
        const string vdf = """
        "libraryfolders"
        {
            "0"
            {
                "path"      "C:\\Program Files (x86)\\Steam"
            }
            "1"
            {
                "path"      "D:\\SteamLibrary"
            }
        }
        """;

        var dirs = SteamLibraryImportService.ParseLibraryFoldersVdf(vdf);
        Assert.Equal(2, dirs.Count);
        Assert.Equal(@"C:\Program Files (x86)\Steam", dirs[0]);
        Assert.Equal(@"D:\SteamLibrary", dirs[1]);

        const string acf = """
        "AppState"
        {
            "appid"     "1245620"
            "name"      "ELDEN RING"
        }
        """;
        var manifest = SteamLibraryImportService.ParseAppManifest(acf);
        Assert.NotNull(manifest);
        Assert.Equal(("1245620", "ELDEN RING"), manifest.Value);

        const string localConfig = """
        "UserLocalConfigStore"
        {
            "Software"
            {
                "Valve"
                {
                    "Steam"
                    {
                        "apps"
                        {
                            "1245620"
                            {
                                "LastPlayed"    "1710000000"
                                "Playtime"      "6420"
                            }
                            "367520"
                            {
                                "Playtime"      "90"
                            }
                        }
                    }
                }
            }
        }
        """;
        var playtimes = SteamLibraryImportService.ParseLocalConfigPlaytimes(localConfig);
        Assert.Equal(6420, playtimes["1245620"]);
        Assert.Equal(90, playtimes["367520"]);
    }

    [Fact]
    public void FindExistingMatch_MatchesByAppIdOrNormalizedTitle()
    {
        var existing = new List<GameEntry>
        {
            new() { Id = 1, Title = "艾尔登法环", EnglishTitle = "ELDEN RING", ExternalSource = "Bangumi", ExternalId = "284546" },
            new() { Id = 2, Title = "空洞骑士", EnglishTitle = "Hollow Knight", ExternalSource = "Steam", ExternalId = "367520" }
        };

        var m1 = SteamLibraryImportService.FindExistingMatch(new SteamLibraryGame { AppId = "367520", Name = "Hollow Knight (Steam)" }, existing);
        var m2 = SteamLibraryImportService.FindExistingMatch(new SteamLibraryGame { AppId = "1245620", Name = "Elden Ring" }, existing);
        var m3 = SteamLibraryImportService.FindExistingMatch(new SteamLibraryGame { AppId = "105600", Name = "Terraria" }, existing);

        Assert.Equal(2, m1?.Id);
        Assert.Equal(1, m2?.Id);
        Assert.Null(m3);
    }

    [Fact]
    public void FindExistingMatch_HandlesCrossLanguageEditionsRomanNumeralsAndGuardsInstallments()
    {
        var existing = new List<GameEntry>
        {
            new() { Id = 1, Title = "黑暗之魂", EnglishTitle = "Dark Souls" },
            new() { Id = 2, Title = "黑暗之魂3", EnglishTitle = "Dark Souls 3" },
            new() { Id = 3, Title = "生化危机2 重制版", OriginalTitle = "バイオハザード RE:2" },
            new() { Id = 4, Title = "只狼：影逝二度", EnglishTitle = "Sekiro: Shadows Die Twice" },
            new() { Id = 5, Title = "巫师3", EnglishTitle = "The Witcher 3" },
            new() { Id = 6, Title = "黑神话：悟空" },
            new() { Id = 7, Title = "空洞骑士" }
        };

        // Roman numeral + trademark -> matches DS3, NOT DS1
        var ds3 = SteamLibraryImportService.FindExistingMatch(
            new SteamLibraryGame { AppId = "374320", Name = "DARK SOULS™ III" }, existing);
        Assert.Equal(2, ds3?.Id);

        // DS2 must NOT falsely match DS1 or DS3
        var ds2 = SteamLibraryImportService.FindExistingMatch(
            new SteamLibraryGame { AppId = "335300", Name = "DARK SOULS™ II: Scholar of the First Sin" }, existing);
        Assert.Null(ds2);

        // Biohazard Japanese / Resident Evil English alias -> matches RE2, NOT RE4
        var re2 = SteamLibraryImportService.FindExistingMatch(
            new SteamLibraryGame { AppId = "883710", Name = "Resident Evil 2", JapaneseName = "BIOHAZARD RE:2" }, existing);
        Assert.Equal(3, re2?.Id);

        var re4 = SteamLibraryImportService.FindExistingMatch(
            new SteamLibraryGame { AppId = "2050650", Name = "Resident Evil 4", JapaneseName = "BIOHAZARD RE:4" }, existing);
        Assert.Null(re4);

        // GOTY edition suffix + trademark -> matches Sekiro
        var sekiro = SteamLibraryImportService.FindExistingMatch(
            new SteamLibraryGame { AppId = "814380", Name = "Sekiro™: Shadows Die Twice - GOTY Edition" }, existing);
        Assert.Equal(4, sekiro?.Id);

        // Subtitle + leading "The" + ® -> matches Witcher 3
        var witcher3 = SteamLibraryImportService.FindExistingMatch(
            new SteamLibraryGame { AppId = "292030", Name = "The Witcher® 3: Wild Hunt" }, existing);
        Assert.Equal(5, witcher3?.Id);

        // Official Steam Chinese localized name -> matches Chinese-only library entry
        var wukong = SteamLibraryImportService.FindExistingMatch(
            new SteamLibraryGame { AppId = "2358720", Name = "Black Myth: Wukong", ChineseName = "黑神话：悟空" }, existing);
        Assert.Equal(6, wukong?.Id);

        // Offline bilingual alias -> matches Hollow Knight even without ChineseName or EnglishTitle
        var hk = SteamLibraryImportService.FindExistingMatch(
            new SteamLibraryGame { AppId = "367520", Name = "Hollow Knight" }, existing);
        Assert.Equal(7, hk?.Id);
    }

    [Fact]
    public void FindExistingMatch_BlocksSpinoffsMatchesPixelRemastersAndHonorsPermanentSteamAppId()
    {
        var existing = new List<GameEntry>
        {
            new() { Id = 10, Title = "最终幻想7", EnglishTitle = "FINAL FANTASY VII" },
            new() { Id = 11, Title = "最终幻想2 像素重制版", EnglishTitle = "FINAL FANTASY II Pixel Remaster" },
            new() { Id = 12, Title = "最终幻想3 像素复刻版", EnglishTitle = "FINAL FANTASY III" },
            new() { Id = 13, Title = "艾尔登法环", ExternalSource = "Bangumi", ExternalId = "284546", SteamAppId = "1245620" }
        };

        // Ever Crisis is a distinct spin-off -> MUST NOT match FF7
        var everCrisis = SteamLibraryImportService.FindExistingMatch(
            new SteamLibraryGame { AppId = "2484110", Name = "FINAL FANTASY VII EVER CRISIS" }, existing);
        Assert.Null(everCrisis);

        // Both FF II and FF III Pixel Remaster should match consistently
        var ff2 = SteamLibraryImportService.FindExistingMatch(
            new SteamLibraryGame { AppId = "1173780", Name = "FINAL FANTASY II" }, existing);
        Assert.Equal(11, ff2?.Id);

        var ff3 = SteamLibraryImportService.FindExistingMatch(
            new SteamLibraryGame { AppId = "1173790", Name = "FINAL FANTASY III" }, existing);
        Assert.Equal(12, ff3?.Id);

        // Permanent SteamAppId matches even when metadata source is Bangumi and title differs
        var elden = SteamLibraryImportService.FindExistingMatch(
            new SteamLibraryGame { AppId = "1245620", Name = "Unrelated Test Alias" }, existing);
        Assert.Equal(13, elden?.Id);
    }

    [Fact]
    public void ParseSteamAiMatchResponse_ParsesValidPairsAndIgnoresInvalidIds()
    {
        const string aiOutput = """
        ```json
        [
          {"appId": "1173780", "libraryId": 11},
          {"appId": "9999999", "libraryId": 11},
          {"appId": "1173790", "libraryId": 999}
        ]
        ```
        """;

        var parsed = AiGameAuditService.ParseSteamAiMatchResponse(
            aiOutput,
            new HashSet<string> { "1173780", "1173790" },
            new HashSet<int> { 11, 12 });

        Assert.Single(parsed);
        Assert.Equal(11, parsed["1173780"]);
    }

    [Fact]
    public void ParseStoreBrowseNamesJson_ExtractsLocalizedTitles()
    {
        const string json = """
        {
          "response": {
            "store_items": [
              { "appid": 1245620, "name": "艾尔登法环" },
              { "appid": 2358720, "name": "黑神话：悟空" }
            ]
          }
        }
        """;

        var map = SteamLibraryImportService.ParseStoreBrowseNamesJson(json);
        Assert.Equal("艾尔登法环", map["1245620"]);
        Assert.Equal("黑神话：悟空", map["2358720"]);
    }

    [Fact]
    public void GameEntry_ImportSourceDisplay_MapsLocalSteamAndOnline()
    {
        Assert.Equal("本地", new GameEntry { ImportSource = "" }.ImportSourceDisplay);
        Assert.Equal("本地", new GameEntry { ImportSource = "本地" }.ImportSourceDisplay);
        Assert.Equal("steam", new GameEntry { ImportSource = "Steam" }.ImportSourceDisplay);
        Assert.Equal("steam", new GameEntry { ImportSource = "steam" }.ImportSourceDisplay);
        Assert.Equal("网络", new GameEntry { ImportSource = "网络" }.ImportSourceDisplay);
    }

    [Fact]
    public void GameEntry_PlaytimeAndAchievementsFormattingAndParsing()
    {
        var g = new GameEntry { PlaytimeHours = 0.5, AchievementsUnlocked = 42, AchievementsTotal = 42 };
        Assert.Equal("30 分钟", g.PlaytimeDisplay);
        Assert.Equal("42 / 42 (100%)", g.AchievementsDisplay);
        Assert.True(g.IsAllAchievementsUnlocked);

        var g2 = new GameEntry { PlaytimeHours = 124.5, AchievementsUnlocked = 21, AchievementsTotal = 42 };
        Assert.Equal("124.5 小时", g2.PlaytimeDisplay);
        Assert.Equal("21 / 42 (50%)", g2.AchievementsDisplay);
        Assert.False(g2.IsAllAchievementsUnlocked);

        Assert.Equal((28, 42), GameEntry.ParseAchievementsText("28 / 42 (67%)"));
        Assert.Equal((10, 20), GameEntry.ParseAchievementsText("10/20"));
        Assert.Equal((null, null), GameEntry.ParseAchievementsText(""));
    }

    [Fact]
    public async Task SqliteRepository_PersistsPlaytimeAndAchievements()
    {
        var tempDb = Path.Combine(Path.GetTempPath(), $"gamescore_steam_test_{Guid.NewGuid():N}.db");
        try
        {
            var options = new DbContextOptionsBuilder<GameScoreDbContext>()
                .UseSqlite($"Data Source={tempDb}")
                .Options;

            var repo = new SqliteGameRepository(options);
            await repo.InitializeAsync();
            var lists = await repo.GetListsAsync();
            var listId = lists[0].Id;

            var added = await repo.AddGameAsync(new GameEntry
            {
                ListId = listId,
                Title = "ELDEN RING",
                PlayedPlatforms = "PC",
                PlaytimeHours = 128.5,
                AchievementsUnlocked = 42,
                AchievementsTotal = 42,
                ExternalSource = "Steam",
                ExternalId = "1245620"
            });

            var fetched = await repo.GetGameByIdAsync(added.Id);
            Assert.NotNull(fetched);
            Assert.Equal(128.5, fetched!.PlaytimeHours);
            Assert.Equal(42, fetched.AchievementsUnlocked);
            Assert.Equal(42, fetched.AchievementsTotal);

            fetched.PlaytimeHours = 140.0;
            fetched.AchievementsUnlocked = 40;
            await repo.UpdateGameAsync(fetched);

            var updated = await repo.GetGameByIdAsync(added.Id);
            Assert.Equal(140.0, updated!.PlaytimeHours);
            Assert.Equal(40, updated.AchievementsUnlocked);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(tempDb)) File.Delete(tempDb);
        }
    }
}
