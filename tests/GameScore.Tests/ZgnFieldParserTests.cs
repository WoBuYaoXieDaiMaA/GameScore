using GameScore.Core.Services;

namespace GameScore.Tests;

public class ZgnFieldParserTests
{
    [Theory]
    [InlineData("艾尔登法环（2022）", "艾尔登法环", 2022)]
    [InlineData("黑暗之魂1(2018)", "黑暗之魂1", 2018)]
    [InlineData("无年份游戏", "无年份游戏", null)]
    public void ParseTitleAndYear_Works(string raw, string expectedTitle, int? expectedYear)
    {
        var (title, year) = ZgnFieldParser.ParseTitleAndYear(raw);
        Assert.Equal(expectedTitle, title);
        Assert.Equal(expectedYear, year);
    }

    [Theory]
    [InlineData("98", 98.0, "")]
    [InlineData("94.5", 94.5, "")]
    [InlineData("忘了", null, "忘了")]
    [InlineData("不熟", null, "不熟")]
    public void ParseScore_HandlesNumericAndLabels(string raw, double? expectedScore, string expectedLabel)
    {
        var (score, label) = ZgnFieldParser.ParseScore(raw);
        Assert.Equal(expectedScore, score);
        Assert.Equal(expectedLabel, label);
    }

    [Fact]
    public void ParseNotesAndOrigin_ExtractsOriginAndPreservesExtraNotes()
    {
        var (notes1, pf1, yr1) = ZgnFieldParser.ParseNotesAndOrigin("Origin PS3 2011");
        Assert.Equal("", notes1);
        Assert.Equal("PS3", pf1);
        Assert.Equal(2011, yr1);

        var (notes2, pf2, yr2) = ZgnFieldParser.ParseNotesAndOrigin("SPECIAL EDITION, Origin XBOX360&PS3 2008");
        Assert.Equal("SPECIAL EDITION", notes2);
        Assert.Equal("XBOX360&PS3", pf2);
        Assert.Equal(2008, yr2);
    }
}
