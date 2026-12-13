using GameScore.Core.Models;
using GameScore.Core.Services;
using Xunit;

namespace GameScore.Tests;

public class RichReviewSerializerTests
{
    [Fact]
    public void PlainTextDocument_RemainsPlainText()
    {
        var doc = RichReviewSerializer.Parse("第一段\n第二段");
        var serialized = RichReviewSerializer.Serialize(doc);

        Assert.False(RichReviewSerializer.IsRichFormat(serialized));
        Assert.Equal("第一段\n第二段", serialized);
        Assert.Equal(6, RichReviewSerializer.GetPlainTextLength(serialized));
    }

    [Fact]
    public void FormattedDocument_RoundTripsHeadingsStylesFontSizeAndColor()
    {
        var doc = new RichReviewDocument
        {
            Blocks =
            {
                new RichReviewBlock
                {
                    Type = "h1",
                    Runs = { new RichReviewRun { Text = "战斗系统简评" } }
                },
                new RichReviewBlock
                {
                    Type = "p",
                    Runs =
                    {
                        new RichReviewRun { Text = "非常", Bold = true, Italic = true, Underline = true, FontSize = 18, Color = "#4F8CFF" },
                        new RichReviewRun { Text = "优秀的关卡设计" }
                    }
                },
                new RichReviewBlock
                {
                    Type = "quote",
                    Runs = { new RichReviewRun { Text = "值得反复通关" } }
                }
            }
        };

        var serialized = RichReviewSerializer.Serialize(doc);
        Assert.True(RichReviewSerializer.IsRichFormat(serialized));

        var parsed = RichReviewSerializer.Parse(serialized);
        Assert.Equal(3, parsed.Blocks.Count);
        Assert.Equal("h1", parsed.Blocks[0].Type);
        Assert.Equal("战斗系统简评", parsed.Blocks[0].Runs[0].Text);

        var styledRun = parsed.Blocks[1].Runs[0];
        Assert.True(styledRun.Bold);
        Assert.True(styledRun.Italic);
        Assert.True(styledRun.Underline);
        Assert.Equal(18, styledRun.FontSize);
        Assert.Equal("#4F8CFF", styledRun.Color);

        Assert.Equal("quote", parsed.Blocks[2].Type);
        Assert.Equal("战斗系统简评\n非常优秀的关卡设计\n值得反复通关", RichReviewSerializer.ExtractPlainText(serialized));
        Assert.Equal(21, RichReviewSerializer.GetPlainTextLength(serialized));
    }

    [Fact]
    public void Search_MatchesRichReviewPlainTextAndIgnoresMarkup()
    {
        var doc = new RichReviewDocument
        {
            Blocks =
            {
                new RichReviewBlock
                {
                    Type = "h2",
                    Runs = { new RichReviewRun { Text = "美术风格惊艳", Color = "#E5A124" } }
                }
            }
        };

        var entry = new GameEntry
        {
            Title = "艾尔登法环",
            LongReview = RichReviewSerializer.Serialize(doc)
        };

        Assert.True(GameSortingService.MatchesSearch(entry, "美术风格"));
        Assert.False(GameSortingService.MatchesSearch(entry, "GS_RICH_V1"));
        Assert.False(GameSortingService.MatchesSearch(entry, "#E5A124"));
    }
}
