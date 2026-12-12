using GameScore.Core.Models;
using GameScore.Infrastructure.Providers;
using GameScore.Infrastructure.Services;

namespace GameScore.Tests;

public class LibraryMetadataMatcherTests
{
    [Fact]
    public void BuildCandidateQueries_CleansCollectionPrefixes()
    {
        var entry = new GameEntry
        {
            Title = "忍者龙剑传2",
            EnglishTitle = "[NINJA GAIDEN: Master Collection] NINJA GAIDEN Σ2 / NINJA GAIDEN 2 Black"
        };

        var queries = LibraryMetadataMatcher.BuildCandidateQueries(entry);
        Assert.Contains("NINJA GAIDEN Σ2", queries);
        Assert.Contains("忍者龙剑传2", queries);
    }

    [Fact]
    public void ComputeSimilarity_MatchesAgainstBangumiEnglishAliases()
    {
        var entry = new GameEntry
        {
            Title = "塞尔达传说王国之泪",
            EnglishTitle = "The Legend of Zelda: Tears of the Kingdom",
            PlayedVersionYear = 2023
        };

        var candidate = new ExternalGameSearchResult
        {
            Source = "Bangumi",
            ExternalId = "284506",
            Title = "塞尔达传说 王国之泪",
            EnglishTitle = "ゼルダの伝説 ティアーズ オブ ザ キングダム",
            AlternativeNames = new List<string> { "The Legend of Zelda: Tears of the Kingdom" },
            ReleaseYear = 2023
        };

        var sim = LibraryMetadataMatcher.ComputeSimilarity(entry, entry.EnglishTitle, candidate);
        Assert.True(sim >= 1.0);
    }

    [Fact]
    public void ComputeSimilarity_PrefersRealPsPcFf7OverNesBootleg()
    {
        var entry = new GameEntry
        {
            Title = "最终幻想7OG",
            EnglishTitle = "FINAL FANTASY VII",
            PlayedPlatforms = "PC",
            PlayedVersionYear = 2013,
            OriginalPlatforms = "PS",
            OriginalReleaseYear = 1997
        };

        var nesBootleg = new ExternalGameSearchResult
        {
            Source = "Bangumi",
            ExternalId = "99999",
            Title = "最终幻想7 (红白机版)",
            EnglishTitle = "Final Fantasy VII (NES)",
            Platforms = new List<string> { "FC" },
            ReleaseYear = 2005,
            Popularity = 15
        };

        var realFf7 = new ExternalGameSearchResult
        {
            Source = "Bangumi",
            ExternalId = "1259",
            Title = "最终幻想7",
            EnglishTitle = "FINAL FANTASY VII",
            Platforms = new List<string> { "PS1", "PC", "PS4", "NS" },
            ReleaseYear = 1997,
            Popularity = 2500
        };

        var bootlegScore = LibraryMetadataMatcher.ComputeSimilarity(entry, entry.EnglishTitle, nesBootleg);
        var realScore = LibraryMetadataMatcher.ComputeSimilarity(entry, entry.EnglishTitle, realFf7);

        Assert.True(realScore > bootlegScore + 0.5, $"Expected real FF7 ({realScore}) to beat NES bootleg ({bootlegScore}) decisively.");
    }

    [Fact]
    public void ComputeSimilarity_Prefers2018RemakeOver2005OriginalForShadowOfTheColossus()
    {
        var entry = new GameEntry
        {
            Title = "旺达与巨像",
            EnglishTitle = "Shadow of the Colossus",
            PlayedPlatforms = "PS5",
            PlayedVersionYear = 2018,
            OriginalPlatforms = "PS2",
            OriginalReleaseYear = 2005
        };

        var original2005 = new ExternalGameSearchResult
        {
            Source = "Bangumi",
            ExternalId = "4126",
            Title = "汪达与巨像",
            EnglishTitle = "Shadow of the Colossus",
            Platforms = new List<string> { "PS2", "PS3" },
            ReleaseYear = 2005,
            Popularity = 929
        };

        var remake2018 = new ExternalGameSearchResult
        {
            Source = "Bangumi",
            ExternalId = "217121",
            Title = "旺达与巨像 重制版",
            EnglishTitle = "Shadow of the Colossus",
            Platforms = new List<string> { "PS4" },
            ReleaseYear = 2018,
            Popularity = 530
        };

        var score2005 = LibraryMetadataMatcher.ComputeSimilarity(entry, entry.EnglishTitle, original2005);
        var score2018 = LibraryMetadataMatcher.ComputeSimilarity(entry, entry.EnglishTitle, remake2018);

        Assert.True(score2018 > score2005 + 0.3, $"Expected 2018 remake ({score2018}) to decisively beat 2005 original ({score2005}).");
    }

    [Fact]
    public void InstallmentMismatch_GuardsSequelNumbersAndPersona3AttachedDigits()
    {
        var gta6 = new GameEntry { Title = "GTA6", EnglishTitle = "Grand Theft Auto VI" };
        var gta5Cand = new ExternalGameSearchResult { Title = "侠盗猎车手5", EnglishTitle = "Grand Theft Auto V" };
        Assert.True(LibraryMetadataMatcher.HasInstallmentMismatch(gta6, gta6.EnglishTitle, gta5Cand));

        var p3p = new GameEntry { Title = "女神异闻录3P", EnglishTitle = "Persona 3 Portable" };
        var p3pCand = new ExternalGameSearchResult { Title = "女神异闻录3 携带版", EnglishTitle = "Persona3 Portable" };
        Assert.False(LibraryMetadataMatcher.HasInstallmentMismatch(p3p, p3p.EnglishTitle, p3pCand));
    }

    [Fact]
    public void ApplyMatch_SetsPureOfficialEnglishPlayedVersionTitleWithoutChineseSuffix()
    {
        var entry = new GameEntry { Title = "旺达与巨像", EnglishTitle = "Shadow of the Colossus" };
        var match = new ExternalGameSearchResult
        {
            Source = "Bangumi",
            ExternalId = "217121",
            Title = "旺达与巨像 重制版",
            EnglishTitle = "Shadow of the Colossus"
        };

        LibraryMetadataMatcher.ApplyMatch(entry, match);
        Assert.Equal("Shadow of the Colossus", entry.PlayedVersionTitle);
    }

    [Theory]
    [InlineData("PC", true)]
    [InlineData("PC&PS5", true)]
    [InlineData("MOBILE&PC", true)]
    [InlineData("PS5", false)]
    [InlineData("NS&NS2", false)]
    public void EntryIncludesPcPlatform_DetectsPcCorrectly(string platforms, bool expected)
    {
        var entry = new GameEntry { PlayedPlatforms = platforms };
        Assert.Equal(expected, LibraryMetadataMatcher.EntryIncludesPcPlatform(entry));
    }

    [Fact]
    public void WindowsSystemAwareProxy_ParsesHttpSchemeAndHostPortFormats()
    {
        WindowsSystemAwareProxy.ParseProxyServerString("http://127.0.0.1:12450", out var http1, out var https1);
        Assert.Equal("http://127.0.0.1:12450/", http1?.AbsoluteUri);
        Assert.Equal("http://127.0.0.1:12450/", https1?.AbsoluteUri);

        WindowsSystemAwareProxy.ParseProxyServerString("127.0.0.1:7890", out var http2, out var https2);
        Assert.Equal("http://127.0.0.1:7890/", http2?.AbsoluteUri);
        Assert.Equal("http://127.0.0.1:7890/", https2?.AbsoluteUri);

        WindowsSystemAwareProxy.ParseProxyServerString("http=127.0.0.1:8080;https=127.0.0.1:8443", out var http3, out var https3);
        Assert.Equal("http://127.0.0.1:8080/", http3?.AbsoluteUri);
        Assert.Equal("http://127.0.0.1:8443/", https3?.AbsoluteUri);
    }

    [Fact]
    public void ApplyMatch_ReplacesExcelTitleWithOfficialOnlineTitle()
    {
        var entry = new GameEntry
        {
            Title = "黑魂1自己乱写的名字",
            EnglishTitle = "DARK SOULS: REMASTERED",
            PlayedVersionYear = 2018
        };

        var match = new ExternalGameSearchResult
        {
            Source = "IGDB",
            ExternalId = "75235",
            Title = "黑暗之魂：重制版",
            EnglishTitle = "Dark Souls: Remastered",
            ReleaseYear = 2018,
            OriginalTitle = "Dark Souls",
            OriginalReleaseYear = 2011,
            OriginalPlatforms = new List<string> { "PS3", "XBOX360" },
            CoverUrl = "https://images.igdb.com/test.jpg"
        };

        LibraryMetadataMatcher.ApplyMatch(entry, match);

        Assert.Equal("黑暗之魂：重制版", entry.Title);
        Assert.Equal("Dark Souls: Remastered", entry.EnglishTitle);
        Assert.Equal("Dark Souls", entry.OriginalTitle);
        Assert.Equal(2011, entry.OriginalReleaseYear);
        Assert.Equal("PS3&XBOX360", entry.OriginalPlatforms);
        Assert.Equal("IGDB", entry.ExternalSource);
    }
}
