using GameScore.Core.Models;
using GameScore.Infrastructure.Data;
using GameScore.Infrastructure.ImportExport;
using Microsoft.EntityFrameworkCore;

namespace GameScore.Tests;

public class RepositoryAndImportTests
{
    [Fact]
    public async Task SqliteRepository_CrudAndDefaultList_Works()
    {
        var tempDb = Path.Combine(Path.GetTempPath(), $"gamescore_test_{Guid.NewGuid():N}.db");
        try
        {
            var options = new DbContextOptionsBuilder<GameScoreDbContext>()
                .UseSqlite($"Data Source={tempDb}")
                .Options;

            var repo = new SqliteGameRepository(options);
            await repo.InitializeAsync();

            var lists = await repo.GetListsAsync();
            Assert.Single(lists);
            Assert.Equal("主榜", lists[0].Name);

            var added = await repo.AddGameAsync(new GameEntry
            {
                ListId = lists[0].Id,
                Title = "艾尔登法环",
                EnglishTitle = "ELDEN RING",
                Score = 98,
                PlayedVersionYear = 2022,
                PlayedPlatforms = "PC",
                ShortReview = "神作",
                LongReview = "## 地图设计\n无敌"
            });

            var fetched = await repo.GetGameByIdAsync(added.Id);
            Assert.NotNull(fetched);
            Assert.Equal("艾尔登法环", fetched!.Title);
            Assert.Equal("## 地图设计\n无敌", fetched.LongReview);

            fetched.Score = 99;
            await repo.UpdateGameAsync(fetched);
            var updated = await repo.GetGameByIdAsync(added.Id);
            Assert.Equal(99, updated!.Score);

            await repo.DeleteGameAsync(added.Id);
            Assert.Null(await repo.GetGameByIdAsync(added.Id));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(tempDb)) File.Delete(tempDb);
        }
    }

    [Fact]
    public async Task ZgnExcelImporter_ImportsUserWorkbookAccurately()
    {
        var samplePath = Environment.GetEnvironmentVariable("ZGN_SAMPLE_XLSM");
        if (string.IsNullOrWhiteSpace(samplePath) || !File.Exists(samplePath))
            return;

        var importer = new ZgnExcelImporter();
        var result = await importer.ImportAsync(samplePath, targetListId: 1);

        Assert.Equal(118, result.Entries.Count);
        Assert.Contains("不含肉鸽", result.DetectedListNote);

        var elden = result.Entries.First(e => e.Title == "艾尔登法环");
        Assert.Equal(2022, elden.PlayedVersionYear);
        Assert.Equal(98, elden.Score);
        Assert.Equal("ELDEN RING", elden.EnglishTitle);

        var ds1 = result.Entries.First(e => e.Title == "黑暗之魂1");
        Assert.Equal(2018, ds1.PlayedVersionYear);
        Assert.Equal("PS3", ds1.OriginalPlatforms);
        Assert.Equal(2011, ds1.OriginalReleaseYear);

        var dmc4 = result.Entries.First(e => e.Title == "鬼泣4");
        Assert.Null(dmc4.Score);
        Assert.Equal("不熟", dmc4.ScoreLabel);
        Assert.Equal("SPECIAL EDITION", dmc4.Notes);
        Assert.Equal("XBOX360&PS3", dmc4.OriginalPlatforms);
        Assert.Equal(2008, dmc4.OriginalReleaseYear);
    }

    [Fact]
    public async Task SqliteRepository_SanitizesZeroYearsOnSaveAndInitialize()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"gamescore_year_test_{Guid.NewGuid():N}.db");
        try
        {
            var options = new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<GameScoreDbContext>()
                .UseSqlite($"Data Source={dbPath}")
                .Options;
            var repo = new SqliteGameRepository(options);
            await repo.InitializeAsync();
            var lists = await repo.GetListsAsync();

            var created = await repo.AddGameAsync(new GameEntry
            {
                ListId = lists[0].Id,
                Title = "泰拉瑞亚",
                PlayedVersionYear = 0,
                OriginalReleaseYear = 0
            });

            var loaded = await repo.GetGameByIdAsync(created.Id);
            Assert.NotNull(loaded);
            Assert.Null(loaded!.PlayedVersionYear);
            Assert.Null(loaded.OriginalReleaseYear);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(dbPath)) File.Delete(dbPath);
        }
    }
}
