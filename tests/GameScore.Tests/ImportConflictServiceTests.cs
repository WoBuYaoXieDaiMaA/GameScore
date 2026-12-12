using GameScore.Core.Models;
using GameScore.Core.Services;

namespace GameScore.Tests;

public class ImportConflictServiceTests
{
    [Fact]
    public void PartitionImport_DetectsDuplicateByTitleOrEnglishTitle()
    {
        var existing = new[]
        {
            new GameEntry { Id = 1, ListId = 1, Title = "艾尔登法环", EnglishTitle = "ELDEN RING", Score = 98 },
            new GameEntry { Id = 2, ListId = 1, Title = "黑魂1", EnglishTitle = "DARK SOULS: REMASTERED", Score = 94 }
        };

        var incoming = new[]
        {
            new GameEntry { ListId = 1, Title = "艾尔登法环", EnglishTitle = "Elden Ring", Score = 99 },
            new GameEntry { ListId = 1, Title = "黑暗之魂：重制版", EnglishTitle = "Dark Souls: Remastered", Score = 95 },
            new GameEntry { ListId = 1, Title = "只狼", EnglishTitle = "Sekiro", Score = 96 }
        };

        var (nonConflicting, conflicts) = ImportConflictService.PartitionImport(existing, incoming);

        Assert.Single(nonConflicting);
        Assert.Equal("只狼", nonConflicting[0].Title);
        Assert.Equal(2, conflicts.Count);
        Assert.Equal(1, conflicts[0].Existing.Id);
        Assert.Equal(2, conflicts[1].Existing.Id);
    }

    [Fact]
    public void BuildOverwrittenEntry_PreservesExistingReviewsAndCoverWhenImportIsEmpty()
    {
        var existing = new GameEntry
        {
            Id = 5,
            ListId = 1,
            Title = "艾尔登法环",
            Score = 97,
            ShortReview = "神作",
            LongReview = "很长的评测",
            LocalCoverPath = "C:\\covers\\elden.jpg"
        };

        var imported = new GameEntry
        {
            ListId = 1,
            Title = "艾尔登法环",
            Score = 98,
            PlayedPlatforms = "PC&PS5"
        };

        var merged = ImportConflictService.BuildOverwrittenEntry(existing, imported);
        Assert.Equal(5, merged.Id);
        Assert.Equal(98, merged.Score);
        Assert.Equal("PC&PS5", merged.PlayedPlatforms);
        Assert.Equal("神作", merged.ShortReview);
        Assert.Equal("很长的评测", merged.LongReview);
        Assert.Equal("C:\\covers\\elden.jpg", merged.LocalCoverPath);
    }

    [Fact]
    public void FindDuplicatesInList_KeepsEntryWithReviewAndMarksDuplicate()
    {
        var games = new[]
        {
            new GameEntry { Id = 1, ListId = 1, Title = "艾尔登法环", EnglishTitle = "ELDEN RING" },
            new GameEntry { Id = 2, ListId = 1, Title = "艾尔登法环", EnglishTitle = "ELDEN RING", ShortReview = "写了短评" },
            new GameEntry { Id = 3, ListId = 2, Title = "艾尔登法环", EnglishTitle = "ELDEN RING" }
        };

        var dups = ImportConflictService.FindDuplicatesInList(games);
        Assert.Single(dups);
        Assert.Equal(1, dups[0].Id);
    }
}
