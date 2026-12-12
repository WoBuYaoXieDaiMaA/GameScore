using GameScore.Core.Models;
using GameScore.Infrastructure.Services;

namespace GameScore.Tests;

public class AiGameAuditServiceTests
{
    [Theory]
    [InlineData("https://api.deepseek.com", "https://api.deepseek.com/v1/chat/completions")]
    [InlineData("https://api.deepseek.com/v1", "https://api.deepseek.com/v1/chat/completions")]
    [InlineData("https://api.openai.com/v1/", "https://api.openai.com/v1/chat/completions")]
    [InlineData("http://localhost:11434/v1/chat/completions", "http://localhost:11434/v1/chat/completions")]
    public void BuildChatCompletionsEndpoint_NormalizesUrl(string input, string expected)
    {
        Assert.Equal(expected, AiGameAuditService.BuildChatCompletionsEndpoint(input));
    }

    [Fact]
    public void ExtractApiErrorMessage_ParsesOpenAiErrorPayload()
    {
        const string json = """{"error":{"message":"Model Not Exist","type":"invalid_request_error"}}""";
        Assert.Equal("Model Not Exist", AiGameAuditService.ExtractApiErrorMessage(json));
    }

    [Fact]
    public void ParseAuditResponse_ParsesMarkdownFencedJsonAndBuildsDiff()
    {
        var entry = new GameEntry
        {
            Id = 23,
            Title = "生化危机 启示录 揭幕版",
            EnglishTitle = "BioHazard - Revelations - Unveiled Edition",
            PlayedVersionTitle = "BioHazard - Revelations - Unveiled Edition",
            PlayedVersionYear = 2015,
            OriginalPlatforms = "3DS",
            OriginalReleaseYear = 2012
        };

        const string aiOutput = """
        ```json
        {
          "issues": [
            {
              "id": 23,
              "reason": "错配为启示录，应为生化危机1高清重制版",
              "title": "生化危机 重制版",
              "englishTitle": "Resident Evil",
              "playedVersionTitle": "Resident Evil HD Remaster",
              "originalPlatforms": "NGC",
              "originalReleaseYear": 2002
            }
          ]
        }
        ```
        """;

        var issues = AiGameAuditService.ParseAuditResponse(aiOutput, new Dictionary<int, GameEntry> { [23] = entry });
        Assert.Single(issues);
        Assert.Equal("生化危机 重制版", issues[0].SuggestedTitle);
        Assert.Contains("NGC", issues[0].DiffSummary);
        Assert.Contains("2002", issues[0].DiffSummary);

        AiGameAuditService.ApplyIssueToEntry(entry, issues[0]);
        Assert.Equal("生化危机 重制版", entry.Title);
        Assert.Equal("Resident Evil HD Remaster", entry.PlayedVersionTitle);
        Assert.Equal("NGC", entry.OriginalPlatforms);
        Assert.Equal(2002, entry.OriginalReleaseYear);
    }

    [Fact]
    public void ParseAuditResponse_SkipsNoOpSuggestions()
    {
        var entry = new GameEntry
        {
            Id = 1,
            Title = "艾尔登法环",
            EnglishTitle = "ELDEN RING"
        };

        const string aiOutput = """{"issues":[{"id":1,"reason":"无变化","title":"艾尔登法环","englishTitle":"ELDEN RING"}]}""";
        var issues = AiGameAuditService.ParseAuditResponse(aiOutput, new Dictionary<int, GameEntry> { [1] = entry });
        Assert.Empty(issues);
    }

    [Fact]
    public void ParseAuditResponse_ParsesCompactShortKeys()
    {
        var entry = new GameEntry
        {
            Id = 20,
            Title = "黑暗之魂2",
            EnglishTitle = "DARK SOULS II",
            PlayedVersionTitle = "DARK SOULS II",
            PlayedVersionYear = 2014,
            OriginalPlatforms = "PC",
            OriginalReleaseYear = 2015
        };

        const string aiOutput = """{"issues":[{"id":20,"r":"首发平台与年份有误","vt":"DARK SOULS II: SCHOLAR OF THE FIRST SIN","vy":2015,"op":"PS3, X360","oy":2014}]}""";
        var issues = AiGameAuditService.ParseAuditResponse(aiOutput, new Dictionary<int, GameEntry> { [20] = entry });
        Assert.Single(issues);
        Assert.Equal("首发平台与年份有误", issues[0].Reason);
        Assert.Equal("DARK SOULS II: SCHOLAR OF THE FIRST SIN", issues[0].SuggestedPlayedVersionTitle);
        Assert.Equal(2015, issues[0].SuggestedPlayedVersionYear);
        Assert.Equal("PS3, X360", issues[0].SuggestedOriginalPlatforms);
        Assert.Equal(2014, issues[0].SuggestedOriginalReleaseYear);
    }

    [Fact]
    public void BuildChatRequestJson_ConfiguresThinkingModesPerProvider()
    {
        var msgs = new object[] { new { role = "user", content = "hi" } };

        var deepseekDisabled = AiGameAuditService.BuildChatRequestJson("https://api.deepseek.com/v1/chat/completions", "deepseek-flash", msgs, 0.1, 1200, AiThinkingMode.Disabled);
        Assert.Contains("\"thinking\":{\"type\":\"disabled\"}", deepseekDisabled);
        Assert.Contains("\"max_tokens\":1200", deepseekDisabled);

        var deepseekLow = AiGameAuditService.BuildChatRequestJson("https://api.deepseek.com/v1/chat/completions", "deepseek-flash", msgs, 0.1, 3200, AiThinkingMode.Low);
        Assert.Contains("\"thinking\":{\"type\":\"enabled\"}", deepseekLow);
        Assert.Contains("\"reasoning_effort\":\"low\"", deepseekLow);
        Assert.DoesNotContain("\"temperature\"", deepseekLow);

        var deepseekHigh = AiGameAuditService.BuildChatRequestJson("https://api.deepseek.com/v1/chat/completions", "deepseek-flash", msgs, 0.1, 8192, AiThinkingMode.High);
        Assert.Contains("\"thinking\":{\"type\":\"enabled\"}", deepseekHigh);
        Assert.Contains("\"reasoning_effort\":\"high\"", deepseekHigh);

        var deepseekMax = AiGameAuditService.BuildChatRequestJson("https://api.deepseek.com/v1/chat/completions", "deepseek-flash", msgs, 0.1, 8192, AiThinkingMode.Max);
        Assert.Contains("\"reasoning_effort\":\"max\"", deepseekMax);

        Assert.Equal(AiThinkingMode.Disabled, AiGameAuditService.ParseThinkingMode("Disabled"));
        Assert.Equal(AiThinkingMode.Low, AiGameAuditService.ParseThinkingMode("Low"));
        Assert.Equal(AiThinkingMode.High, AiGameAuditService.ParseThinkingMode("high"));
        Assert.Equal(AiThinkingMode.Max, AiGameAuditService.ParseThinkingMode("MAX"));
        Assert.Equal(AiThinkingMode.Low, AiGameAuditService.ParseThinkingMode(null));

        var qwen = AiGameAuditService.BuildChatRequestJson("https://dashscope.aliyuncs.com/compatible-mode/v1/chat/completions", "qwen-plus", msgs, 0.1, null, AiThinkingMode.Disabled);
        Assert.Contains("\"enable_thinking\":false", qwen);

        var gemini = AiGameAuditService.BuildChatRequestJson("https://generativelanguage.googleapis.com/v1beta/openai/chat/completions", "gemini-2.5-flash", msgs, 0.1, null, AiThinkingMode.Low);
        Assert.Contains("\"reasoning_effort\":\"low\"", gemini);

        var openai = AiGameAuditService.BuildChatRequestJson("https://api.openai.com/v1/chat/completions", "gpt-4o-mini", msgs, 0.1, null, AiThinkingMode.Disabled);
        Assert.DoesNotContain("thinking", openai);
        Assert.DoesNotContain("reasoning_effort", openai);
    }

    [Fact]
    public void FormatAuditInputJson_IncludesReadableFieldsAndNotes()
    {
        var g = new GameEntry
        {
            Id = 1,
            Title = "鬼泣4",
            EnglishTitle = "Devil May Cry 4",
            PlayedVersionTitle = "Devil May Cry 4",
            PlayedVersionYear = 2015,
            PlayedPlatforms = "PC",
            OriginalTitle = "Devil May Cry 4",
            OriginalPlatforms = "PS3&XBOX360",
            OriginalReleaseYear = 2008,
            Notes = "SPECIAL EDITION"
        };

        var json = AiGameAuditService.FormatAuditInputJson(new[] { g });
        Assert.Contains("\"playedVersionYear\":2015", json);
        Assert.Contains("\"originalPlatforms\":\"PS3&XBOX360\"", json);
        Assert.Contains("\"notes\":\"SPECIAL EDITION\"", json);

        var brokenYear = new GameEntry { Id = 2, Title = "泰拉瑞亚", PlayedVersionYear = 0, OriginalReleaseYear = 0 };
        var brokenJson = AiGameAuditService.FormatAuditInputJson(new[] { brokenYear });
        Assert.Contains("\"playedVersionYear\":null", brokenJson);
        Assert.Contains("\"originalReleaseYear\":null", brokenJson);
    }

    [Fact]
    public void ParseAuditResponse_RejectsZeroOrInvalidYears()
    {
        var entry = new GameEntry
        {
            Id = 3,
            Title = "泰拉瑞亚",
            EnglishTitle = "Terraria",
            PlayedVersionYear = 2011,
            OriginalPlatforms = "PC, PS3, iOS",
            OriginalReleaseYear = 2011
        };

        const string aiOutput = """{"issues":[{"id":3,"reason":"首发仅PC","playedVersionYear":0,"originalPlatforms":"PC","originalReleaseYear":0}]}""";
        var issues = AiGameAuditService.ParseAuditResponse(aiOutput, new Dictionary<int, GameEntry> { [3] = entry });
        Assert.Single(issues);
        Assert.Null(issues[0].SuggestedPlayedVersionYear);
        Assert.Null(issues[0].SuggestedOriginalReleaseYear);
        Assert.Equal("PC", issues[0].SuggestedOriginalPlatforms);

        AiGameAuditService.ApplyIssueToEntry(entry, issues[0]);
        Assert.Equal(2011, entry.PlayedVersionYear);
        Assert.Equal(2011, entry.OriginalReleaseYear);
        Assert.Equal("PC", entry.OriginalPlatforms);
    }

    [Fact]
    public void ParseTokenUsage_ExtractsCacheAndReasoningCounts()
    {
        const string resp = """
        {
          "usage": {
            "prompt_tokens": 900,
            "completion_tokens": 180,
            "prompt_cache_hit_tokens": 256,
            "completion_tokens_details": { "reasoning_tokens": 0 }
          }
        }
        """;
        using var doc = System.Text.Json.JsonDocument.Parse(resp);
        var usage = AiGameAuditService.ParseTokenUsage(doc.RootElement);
        Assert.Equal(900, usage.PromptTokens);
        Assert.Equal(180, usage.CompletionTokens);
        Assert.Equal(256, usage.CacheHitTokens);
        Assert.Equal(0, usage.ReasoningTokens);
        Assert.Equal(1080, usage.TotalTokens);
    }
}
