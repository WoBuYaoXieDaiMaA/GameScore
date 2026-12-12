using GameScore.Core.Models;
using GameScore.Core.Services;

namespace GameScore.Tests;

public class GameSortingServiceTests
{
    [Fact]
    public void ScoreDesc_PutsUnratedLabelsAtBottom()
    {
        var games = new[]
        {
            new GameEntry { Title = "鬼泣5", Score = null, ScoreLabel = "不熟", PlayedPlatforms = "PC" },
            new GameEntry { Title = "艾尔登法环", Score = 98, PlayedPlatforms = "PC", ShortReview = "魂游巅峰" },
            new GameEntry { Title = "黑暗之魂1", Score = 94, PlayedPlatforms = "PC&PS5", LongReview = "箱庭地图设计神作" },
            new GameEntry { Title = "嗜血代码", Score = null, ScoreLabel = "忘了", PlayedPlatforms = "PC" }
        };

        var sorted = GameSortingService.FilterAndSort(games, null, "全部平台", false, GameSortMode.ScoreDesc).ToList();
        Assert.Equal("艾尔登法环", sorted[0].Title);
        Assert.Equal("黑暗之魂1", sorted[1].Title);
        Assert.Null(sorted[2].Score);
        Assert.Null(sorted[3].Score);
    }

    [Fact]
    public void SearchAndPlatformFilter_MatchesReviewsAndMultiPlatforms()
    {
        var games = new[]
        {
            new GameEntry { Title = "王国之泪", PlayedPlatforms = "NS&NS2", ShortReview = "究极手太好玩了" },
            new GameEntry { Title = "黑暗之魂1", PlayedPlatforms = "PC&PS5", LongReview = "传火祭祀场的互联设计" }
        };

        var byPlatform = GameSortingService.FilterAndSort(games, null, "NS2", false, GameSortMode.ScoreDesc).ToList();
        Assert.Single(byPlatform);
        Assert.Equal("王国之泪", byPlatform[0].Title);

        var byLongReview = GameSortingService.FilterAndSort(games, "传火祭祀场", "全部平台", false, GameSortMode.ScoreDesc).ToList();
        Assert.Single(byLongReview);
        Assert.Equal("黑暗之魂1", byLongReview[0].Title);
    }

    [Fact]
    public void QuestionMarkScore_SortsAtEndOfItsTenTierAndCountsAsRated()
    {
        var games = new[]
        {
            new GameEntry { Title = "不熟游戏", Score = null, ScoreLabel = "不熟" },
            new GameEntry { Title = "89分游戏", Score = 89 },
            new GameEntry { Title = "最后生还者2", Score = null, ScoreLabel = "9?" },
            new GameEntry { Title = "90分游戏", Score = 90 },
            new GameEntry { Title = "91分游戏", Score = 91 },
            new GameEntry { Title = "80分游戏", Score = 80 },
            new GameEntry { Title = "八十档待定", Score = null, ScoreLabel = "8？" },
            new GameEntry { Title = "79分游戏", Score = 79 }
        };

        var sorted = GameSortingService.FilterAndSort(games, null, "全部平台", onlyRated: false, GameSortMode.ScoreDesc).ToList();
        Assert.Equal(new[]
        {
            "91分游戏",
            "90分游戏",
            "最后生还者2",
            "89分游戏",
            "80分游戏",
            "八十档待定",
            "79分游戏",
            "不熟游戏"
        }, sorted.Select(x => x.Title));

        Assert.Equal(90, sorted[2].EffectiveScore);
        Assert.Equal(80, sorted[5].EffectiveScore);

        var ratedOnly = GameSortingService.FilterAndSort(games, null, "全部平台", onlyRated: true, GameSortMode.ScoreDesc).ToList();
        Assert.Equal(7, ratedOnly.Count);
        Assert.Contains(ratedOnly, g => g.Title == "最后生还者2");
        Assert.DoesNotContain(ratedOnly, g => g.Title == "不熟游戏");
    }

    [Fact]
    public void UnratedTextScores_GroupIdenticalLabelsTogetherBeforeEmpty()
    {
        var games = new[]
        {
            new GameEntry { Title = "蝙蝠侠", ScoreLabel = "忘了" },
            new GameEntry { Title = "鬼泣1", ScoreLabel = "不熟" },
            new GameEntry { Title = "空白游戏", ScoreLabel = "" },
            new GameEntry { Title = "噬血代码", ScoreLabel = "忘了" },
            new GameEntry { Title = "鬼泣5", ScoreLabel = "不熟" }
        };

        var sorted = GameSortingService.FilterAndSort(games, null, "全部平台", false, GameSortMode.ScoreDesc).ToList();
        // Same labels must be contiguous, and empty ScoreLabel must be last
        Assert.Equal(sorted[0].ScoreLabel, sorted[1].ScoreLabel);
        Assert.Equal(sorted[2].ScoreLabel, sorted[3].ScoreLabel);
        Assert.NotEqual(sorted[1].ScoreLabel, sorted[2].ScoreLabel);
        Assert.Equal("", sorted[4].ScoreLabel);
    }
}
