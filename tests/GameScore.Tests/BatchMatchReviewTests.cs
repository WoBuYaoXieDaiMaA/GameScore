using GameScore.Core.Models;
using GameScore.Infrastructure.Providers;
using Xunit;

namespace GameScore.Tests;

public class BatchMatchReviewTests
{
    [Fact]
    public void BuildInfoDiffLines_DetectsOnlyChangedFields()
    {
        var before = new GameEntry
        {
            Title = "法环",
            EnglishTitle = "Elden Ring",
            PlayedVersionTitle = "",
            PlayedVersionYear = null,
            OriginalTitle = "ELDEN RING",
            OriginalPlatforms = "PC",
            OriginalReleaseYear = 2022
        };

        var after = new GameEntry
        {
            Title = "艾尔登法环",
            EnglishTitle = "ELDEN RING",
            PlayedVersionTitle = "ELDEN RING",
            PlayedVersionYear = 2022,
            OriginalTitle = "ELDEN RING",
            OriginalPlatforms = "PC&PS4&PS5&XONE&XSX",
            OriginalReleaseYear = 2022
        };

        var lines = LibraryMetadataMatcher.BuildInfoDiffLines(before, after);

        Assert.Contains(lines, l => l.Contains("游戏名：法环 → 艾尔登法环"));
        Assert.Contains(lines, l => l.Contains("英文原名：Elden Ring → ELDEN RING"));
        Assert.Contains(lines, l => l.Contains("游玩版本：（空） → ELDEN RING"));
        Assert.Contains(lines, l => l.Contains("游玩年份：（空） → 2022"));
        Assert.Contains(lines, l => l.Contains("首发平台：PC → PC&PS4&PS5&XONE&XSX"));
        Assert.DoesNotContain(lines, l => l.StartsWith("原版名称"));
        Assert.DoesNotContain(lines, l => l.StartsWith("首发年份"));
    }

    [Fact]
    public void BatchMatchProposal_ComputesBadgeTextCorrectly()
    {
        var entry = new GameEntry { Title = "Test" };

        var both = new BatchMatchProposal { OriginalEntry = entry, ApplyInfo = true, ApplyCover = true, SuggestedCoverUrl = "https://example.com/a.jpg" };
        var infoOnly = new BatchMatchProposal { OriginalEntry = entry, ApplyInfo = true, ApplyCover = false };
        var coverOnly = new BatchMatchProposal { OriginalEntry = entry, ApplyInfo = false, ApplyCover = true, SuggestedCoverUrl = "https://example.com/a.jpg" };

        Assert.Equal("信息 + 封面", both.BadgeText);
        Assert.Equal("仅信息", infoOnly.BadgeText);
        Assert.Equal("仅封面", coverOnly.BadgeText);
    }
}
