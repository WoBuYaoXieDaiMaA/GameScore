using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using GameScore.Core.Models;

namespace GameScore.Infrastructure.Services;

public class AiAuditIssue
{
    public int GameId { get; set; }
    public GameEntry OriginalEntry { get; set; } = new();
    public string Reason { get; set; } = string.Empty;

    public string? SuggestedTitle { get; set; }
    public string? SuggestedEnglishTitle { get; set; }
    public string? SuggestedPlayedVersionTitle { get; set; }
    public int? SuggestedPlayedVersionYear { get; set; }
    public string? SuggestedOriginalTitle { get; set; }
    public string? SuggestedOriginalPlatforms { get; set; }
    public int? SuggestedOriginalReleaseYear { get; set; }

    // Cover audit fields
    public bool IsCoverIssue { get; set; }
    public string CurrentCoverPath { get; set; } = string.Empty;
    public string? SuggestedCoverUrl { get; set; }

    public string DiffSummary { get; set; } = string.Empty;
    public bool HasAnyChange => !string.IsNullOrWhiteSpace(DiffSummary) || IsCoverIssue;
}

public record AiTokenUsage(int PromptTokens, int CompletionTokens, int CacheHitTokens, int ReasoningTokens)
{
    public int TotalTokens => PromptTokens + CompletionTokens;

    public static AiTokenUsage Zero => new(0, 0, 0, 0);

    public AiTokenUsage Add(AiTokenUsage other) => new(
        PromptTokens + other.PromptTokens,
        CompletionTokens + other.CompletionTokens,
        CacheHitTokens + other.CacheHitTokens,
        ReasoningTokens + other.ReasoningTokens);

    public string ToSummaryString()
    {
        if (TotalTokens <= 0) return string.Empty;
        var cachePart = CacheHitTokens > 0 ? $"，缓存命中 {CacheHitTokens:N0}" : string.Empty;
        var reasonPart = ReasoningTokens > 0 ? $"，思考 {ReasoningTokens:N0}" : string.Empty;
        return $"Token 消耗 {TotalTokens:N0}（输入 {PromptTokens:N0}{cachePart} / 输出 {CompletionTokens:N0}{reasonPart}）";
    }
}

public record AiAuditProgress(
    int AuditedCount,
    int TotalCount,
    int IssuesFound,
    int FailedBatches,
    IReadOnlyList<AiAuditIssue>? NewlyFoundIssues = null,
    string? LastError = null,
    AiTokenUsage? Usage = null);

public record AiAuditRunResult(
    List<AiAuditIssue> Issues,
    int AuditedCount,
    int TotalCount,
    int FailedBatches,
    string? FirstError,
    bool WasCanceled,
    AiTokenUsage? Usage = null);

public record AiConnectionTestResult(bool Success, bool TimedOut, long ElapsedMs, string Message);

public enum AiThinkingMode
{
    Default,
    Disabled,
    Low,
    High,
    Max
}

public class AiGameAuditService
{
    private readonly HttpClient _httpClient;
    private readonly Func<AppSettings> _settingsAccessor;

    public const string SystemPrompt =
        "你是资深电子游戏资料库校对专家。审查输入 JSON 数组中每款游戏的全部字段是否准确一致。\n" +
        "输入字段含义：\n" +
        "- title: 中文常用名；englishTitle: 游戏官方英文名\n" +
        "- playedVersionTitle / playedVersionYear / playedPlatforms: 玩家实际游玩的版本官方英文名、该版本发售年份、玩家实际游玩平台\n" +
        "- originalTitle / originalPlatforms / originalReleaseYear: 该作品历史上**最早发售原版**的官方英文名、**首次发售日当天同步登陆的全部主流平台**、最早发售年份\n" +
        "- notes: 玩家备注（常含重要版本线索如 SPECIAL EDITION / Scholar of the First Sin / 重制版）\n\n" +
        "核心审查规则（必须逐项严格核对）：\n" +
        "1. 严禁混淆「游玩版本」与「最早发售原版」：\n" +
        "   - originalPlatforms 与 originalReleaseYear 严格只记录历史上最早原版在首次发售日当天登陆的平台与年份，严禁混入后续重制版或后期移植平台（例：2011年《黑暗之魂》原版首发仅为 PS3, X360，绝非2018重制版的 PC, PS4, Xbox One；2011年《泰拉瑞亚》首发仅为 PC，2013年的主机/手机移植不算首发平台）。\n" +
        "   - playedVersionTitle 必须结合 playedVersionYear、playedPlatforms 与 notes 核对：若玩家游玩年份晚于原版且对应特定特别版/重制版/导演剪辑版/加强版，或 notes 标明了版本（如 SPECIAL EDITION），playedVersionTitle 必须修正为该游玩版本的完整纯官方英文名（不得附加中文括号），originalTitle 保留原版名。\n" +
        "2. 多平台同步首发必须完整：\n" +
        "   - 若作品在首次发售日当天同步登陆多个主流平台（如 2022年《艾尔登法环》同步首发 PC, PS4, PS5, Xbox One, XSX），originalPlatforms 若只写了单个平台（如仅 PS4）属于遗漏，必须补全全部同步首发主流平台。\n" +
        "   - 若 originalPlatforms 已完整包含全部首发主流平台，仅分隔符或简称不同（如 & 与 , 、XBOX360 与 X360），不要无意义改动。\n" +
        "3. 错配、缺失与事实错误必纠：\n" +
        "   - 错配成衍生作/外传/红白机版、英文名非官方或拼写错误、年份错误（含 null/空/0）或关键字段缺失均须补全修正。\n" +
        "   - 严禁修改 playedPlatforms（这是用户实际游玩记录）；信息完全准确或仅有中译名风格差异的条目严禁输出。\n" +
        "4. 输出格式（严格只输出合法 JSON，不要 Markdown 或多余解释）：\n" +
        "{\"issues\":[{\"id\":9001,\"reason\":\"简短原因(<=25字)\",\"title\":\"修正中文名\",\"englishTitle\":\"官方英文名\",\"playedVersionTitle\":\"游玩版本官方英文名\",\"playedVersionYear\":2015,\"originalTitle\":\"原版官方英文名\",\"originalPlatforms\":\"PS3, X360\",\"originalReleaseYear\":2008}]}\n" +
        "重要：id 必须原样复制输入项的 id（切勿照抄下方示例的 9001~9004）；仅包含确实需要修正或补全的字段，未出错字段直接省略，严禁输出 0、空字符串或 null！全部准确返回 {\"issues\":[]}。\n\n" +
        "校对示例（仅作规则演示，示例 ID 为虚拟值）：\n" +
        "- 输入含 id:9001 泰拉瑞亚(playedVersionYear:null, originalPlatforms:\"PC, PS3, Xbox 360, iOS\", originalReleaseYear:null) -> {\"id\":9001,\"reason\":\"补全年份2011且首发仅PC不含后期移植\",\"playedVersionYear\":2011,\"originalPlatforms\":\"PC\",\"originalReleaseYear\":2011}\n" +
        "- 输入含 id:9002 黑暗之魂 Remastered(playedVersionYear:2018, originalTitle:\"DARK SOULS\", originalPlatforms:\"PC, PS4, Xbox One\", originalReleaseYear:2011) -> {\"id\":9002,\"reason\":\"2011原版首发为PS3与X360，非2018重制平台\",\"originalPlatforms\":\"PS3, X360\"}\n" +
        "- 输入含 id:9003 艾尔登法环(playedVersionYear:2022, originalPlatforms:\"PS4\", originalReleaseYear:2022) -> {\"id\":9003,\"reason\":\"艾尔登法环为多平台同步首发\",\"originalPlatforms\":\"PC, PS4, PS5, Xbox One, XSX\"}\n" +
        "- 输入含 id:9004 鬼泣4(playedVersionTitle:\"Devil May Cry 4\", playedVersionYear:2015, notes:\"SPECIAL EDITION\") -> {\"id\":9004,\"reason\":\"2015年PC版为特别版，应补全版本名\",\"playedVersionTitle\":\"Devil May Cry 4 Special Edition\"}";

    public const string CoverAuditSystemPrompt =
        "检查游戏封面是否与游玩版本/平台一致。异常(ok:false):PC版带主机盒条(PS/Switch/Xbox)、错游戏/错代、图损坏；否则ok:true。只输出JSON:{\"ok\":true}或{\"ok\":false,\"r\":\"<=15字原因\"}。";

    private const string CandidatePickSystemPrompt =
        "从候选行(idx|中文|英文|年|平台)选出与目标游玩版本、平台、年份最匹配的一项。只输出JSON:{\"pick\":索引}或{\"pick\":-1}。";

    private static readonly JsonSerializerOptions CompactJson = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly JsonSerializerOptions PreserveNullJson = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public AiGameAuditService(HttpClient httpClient, Func<AppSettings> settingsAccessor)
    {
        _httpClient = httpClient;
        _settingsAccessor = settingsAccessor;
    }

    public bool IsConfigured
    {
        get
        {
            var s = _settingsAccessor();
            return !string.IsNullOrWhiteSpace(s.AiApiBaseUrl) &&
                   !string.IsNullOrWhiteSpace(s.AiModel) &&
                   (!string.IsNullOrWhiteSpace(s.AiApiKey) ||
                    s.AiApiBaseUrl.Contains("localhost", StringComparison.OrdinalIgnoreCase) ||
                    s.AiApiBaseUrl.Contains("127.0.0.1"));
        }
    }

    public async Task<AiConnectionTestResult> TestConnectionAsync(
        string baseUrl,
        string apiKey,
        string model,
        int timeoutSeconds = 12,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(model))
            return new AiConnectionTestResult(false, false, 0, "请先填写 Base URL 和模型名称。");

        var endpoint = BuildChatCompletionsEndpoint(baseUrl);
        var messages = new object[]
        {
            new { role = "user", content = "Reply OK" }
        };

        var sw = Stopwatch.StartNew();
        try
        {
            var (isSuccess, statusCode, body) = await SendChatCompletionRawAsync(
                endpoint, apiKey, model, messages, temperature: 0, maxTokens: 8,
                thinkingMode: AiThinkingMode.Disabled, timeoutSeconds: timeoutSeconds, ct: ct);
            sw.Stop();

            if (isSuccess)
            {
                return new AiConnectionTestResult(true, false, sw.ElapsedMilliseconds,
                    $"连接成功（{sw.ElapsedMilliseconds} ms，模型 {model.Trim()} 可用）");
            }

            var errDetail = ExtractApiErrorMessage(body);
            var statusHint = statusCode switch
            {
                401 => "API Key 无效或未授权 (401)",
                402 => "账户余额不足 (402)",
                404 => "接口地址或模型不存在 (404)",
                429 => "请求过于频繁或额度超限 (429)",
                400 => "请求参数/模型名称错误 (400)",
                _ => $"HTTP {statusCode}"
            };

            return new AiConnectionTestResult(false, false, sw.ElapsedMilliseconds,
                string.IsNullOrWhiteSpace(errDetail) ? statusHint : $"{statusHint}：{errDetail}");
        }
        catch (TimeoutException)
        {
            sw.Stop();
            return new AiConnectionTestResult(false, true, sw.ElapsedMilliseconds,
                $"连接超时（超过 {timeoutSeconds} 秒无响应），请检查网络、代理或 Base URL。");
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new AiConnectionTestResult(false, false, sw.ElapsedMilliseconds,
                $"连接失败：{ex.GetBaseException().Message}");
        }
    }

    /// <summary>
    /// Uses AI to pick the exact candidate matching the user's played version/platform/year (compact ~60-token call, thinking disabled).
    /// </summary>
    public async Task<int?> PickBestCandidateWithAiAsync(
        GameEntry entry,
        IReadOnlyList<ExternalGameSearchResult> candidates,
        CancellationToken ct = default)
    {
        if (!IsConfigured || candidates.Count <= 1) return null;

        var settings = _settingsAccessor();
        var endpoint = BuildChatCompletionsEndpoint(settings.AiApiBaseUrl);

        var sb = new StringBuilder();
        sb.Append("目标:");
        sb.Append(SanitizePipe(entry.Title)).Append('|')
          .Append(SanitizePipe(entry.EnglishTitle)).Append('|')
          .Append(entry.PlayedVersionYear?.ToString() ?? "").Append('|')
          .Append(SanitizePipe(entry.PlayedPlatforms)).Append("|原:")
          .Append(entry.OriginalReleaseYear?.ToString() ?? "").Append('/')
          .Append(SanitizePipe(entry.OriginalPlatforms));
        if (!string.IsNullOrWhiteSpace(entry.Notes))
            sb.Append("|备注:").Append(SanitizePipe(entry.Notes));
        sb.Append('\n');

        int count = Math.Min(8, candidates.Count);
        for (int i = 0; i < count; i++)
        {
            var c = candidates[i];
            sb.Append(i).Append('|')
              .Append(SanitizePipe(c.Title)).Append('|')
              .Append(SanitizePipe(c.EnglishTitle)).Append('|')
              .Append(c.ReleaseYear?.ToString() ?? "").Append('|')
              .Append(SanitizePipe(c.PlatformsDisplay)).Append('\n');
        }

        var messages = new object[]
        {
            new { role = "system", content = CandidatePickSystemPrompt },
            new { role = "user", content = sb.ToString().TrimEnd() }
        };

        try
        {
            var (isSuccess, _, txt) = await SendChatCompletionRawAsync(
                endpoint, settings.AiApiKey, settings.AiModel, messages,
                temperature: 0, maxTokens: 24, thinkingMode: AiThinkingMode.Disabled, timeoutSeconds: 20, ct: ct);

            if (!isSuccess) return null;
            using var doc = JsonDocument.Parse(txt);
            var content = doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? "";
            var json = ExtractJsonObject(content);
            if (string.IsNullOrWhiteSpace(json)) return null;

            using var pickDoc = JsonDocument.Parse(json);
            if (pickDoc.RootElement.TryGetProperty("pick", out var pickEl) && pickEl.TryGetInt32(out var idx))
            {
                if (idx >= 0 && idx < count)
                    return idx;
            }
        }
        catch
        {
            // Fallback gracefully to heuristic matcher
        }

        return null;
    }

    public async Task<AiAuditRunResult> AuditCoversAsync(
        IList<GameEntry> games,
        Func<GameEntry, CancellationToken, Task<string?>> replacementCoverFinder,
        IProgress<AiAuditProgress>? progress = null,
        CancellationToken ct = default)
    {
        var settings = _settingsAccessor();
        if (string.IsNullOrWhiteSpace(settings.AiApiBaseUrl) || string.IsNullOrWhiteSpace(settings.AiModel))
            throw new InvalidOperationException("请先在「设置 → API 数据源」中配置支持视觉识图的 AI API。");

        var endpoint = BuildChatCompletionsEndpoint(settings.AiApiBaseUrl);
        var allIssues = new List<AiAuditIssue>();
        var lockObj = new object();
        int audited = 0;
        int failed = 0;
        string? firstError = null;
        bool wasCanceled = false;
        var totalUsage = AiTokenUsage.Zero;

        using var semaphore = new SemaphoreSlim(2);
        var tasks = games.Select(async g =>
        {
            try { await semaphore.WaitAsync(ct); }
            catch (OperationCanceledException) { wasCanceled = true; return; }

            try
            {
                if (ct.IsCancellationRequested) { wasCanceled = true; return; }

                var (issue, usage) = await AuditSingleCoverAsync(endpoint, settings.AiApiKey, settings.AiModel, g, replacementCoverFinder, ct);
                lock (lockObj)
                {
                    audited++;
                    totalUsage = totalUsage.Add(usage);
                    IReadOnlyList<AiAuditIssue>? newly = null;
                    if (issue is not null)
                    {
                        allIssues.Add(issue);
                        newly = new[] { issue };
                    }
                    progress?.Report(new AiAuditProgress(audited, games.Count, allIssues.Count, failed, newly, null, totalUsage));
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                wasCanceled = true;
            }
            catch (Exception ex)
            {
                lock (lockObj)
                {
                    failed++;
                    firstError ??= ex.Message;
                    progress?.Report(new AiAuditProgress(audited, games.Count, allIssues.Count, failed, null, ex.Message, totalUsage));
                }
            }
            finally
            {
                semaphore.Release();
            }
        }).ToList();

        await Task.WhenAll(tasks);
        var ordered = allIssues.OrderBy(x => games.IndexOf(x.OriginalEntry)).ToList();
        return new AiAuditRunResult(ordered, audited, games.Count, failed, firstError, wasCanceled, totalUsage);
    }

    private async Task<(AiAuditIssue? Issue, AiTokenUsage Usage)> AuditSingleCoverAsync(
        string endpoint,
        string apiKey,
        string model,
        GameEntry g,
        Func<GameEntry, CancellationToken, Task<string?>> replacementCoverFinder,
        CancellationToken ct)
    {
        var currentCover = !string.IsNullOrWhiteSpace(g.LocalCoverPath) && File.Exists(g.LocalCoverPath)
            ? g.LocalCoverPath
            : g.CoverUrl;

        if (string.IsNullOrWhiteSpace(currentCover))
        {
            var suggested = await replacementCoverFinder(g, ct);
            return (new AiAuditIssue
            {
                GameId = g.Id,
                OriginalEntry = g,
                IsCoverIssue = true,
                Reason = "缺少封面图",
                CurrentCoverPath = string.Empty,
                SuggestedCoverUrl = suggested,
                DiffSummary = string.IsNullOrWhiteSpace(suggested)
                    ? "封面: 缺失（未自动找到替代图，可点击游戏详情中「匹配」手动更换）"
                    : "封面: 缺失 → 已匹配到推荐封面"
            }, AiTokenUsage.Zero);
        }

        byte[]? imgBytes = null;
        if (!string.IsNullOrWhiteSpace(g.LocalCoverPath) && File.Exists(g.LocalCoverPath))
            imgBytes = await File.ReadAllBytesAsync(g.LocalCoverPath, ct);
        else if (Uri.TryCreate(g.CoverUrl, UriKind.Absolute, out var uri))
            imgBytes = await _httpClient.GetByteArrayAsync(uri, ct);

        if (imgBytes is null || imgBytes.Length == 0)
            return (null, AiTokenUsage.Zero);

        var mime = currentCover.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? "image/png" : "image/jpeg";
        var dataUri = $"data:{mime};base64,{Convert.ToBase64String(imgBytes)}";

        var verName = string.IsNullOrWhiteSpace(g.PlayedVersionTitle) ? g.EnglishTitle : g.PlayedVersionTitle;
        var userText = $"{SanitizePipe(g.Title)}|{SanitizePipe(verName)}|{SanitizePipe(g.PlayedPlatforms)}|{g.PlayedVersionYear?.ToString() ?? ""}";

        var messages = new object[]
        {
            new { role = "system", content = CoverAuditSystemPrompt },
            new
            {
                role = "user",
                content = new object[]
                {
                    new { type = "text", text = userText },
                    new { type = "image_url", image_url = new { url = dataUri, detail = "low" } }
                }
            }
        };

        var (isSuccess, statusCode, respText) = await SendChatCompletionRawAsync(
            endpoint, apiKey, model, messages,
            temperature: 0, maxTokens: 60, thinkingMode: AiThinkingMode.Disabled, timeoutSeconds: 45, ct: ct);

        if (!isSuccess)
        {
            var detail = ExtractApiErrorMessage(respText);
            if (statusCode == 400 &&
                (detail.Contains("image", StringComparison.OrdinalIgnoreCase) ||
                 detail.Contains("vision", StringComparison.OrdinalIgnoreCase) ||
                 detail.Contains("multimodal", StringComparison.OrdinalIgnoreCase) ||
                 detail.Contains("content", StringComparison.OrdinalIgnoreCase)))
            {
                throw new HttpRequestException($"当前模型（{model}）不支持图片输入，请在设置中换用支持视觉的模型（如 gemini-2.5-flash / gpt-4o-mini / qwen-vl-plus）。原始报错：{detail}");
            }
            throw new HttpRequestException($"封面审查失败 ({statusCode})：{detail}");
        }

        using var doc = JsonDocument.Parse(respText);
        var usage = ParseTokenUsage(doc.RootElement);
        var content = doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? "";
        var json = ExtractJsonObject(content);
        if (string.IsNullOrWhiteSpace(json)) return (null, usage);

        using var resDoc = JsonDocument.Parse(json);
        if (resDoc.RootElement.TryGetProperty("ok", out var okEl) && okEl.ValueKind == JsonValueKind.False)
        {
            var reason = GetStr(resDoc.RootElement, "r") ?? GetStr(resDoc.RootElement, "reason") ?? "封面与游玩平台/版本不匹配";
            var suggestedCover = await replacementCoverFinder(g, ct);
            return (new AiAuditIssue
            {
                GameId = g.Id,
                OriginalEntry = g,
                IsCoverIssue = true,
                Reason = reason,
                CurrentCoverPath = currentCover,
                SuggestedCoverUrl = suggestedCover,
                DiffSummary = string.IsNullOrWhiteSpace(suggestedCover)
                    ? $"封面异常：{reason}（未找到更好的PC/同版封面，建议在详情页手动「匹配」）"
                    : $"封面异常：{reason} → 已找到对应游玩平台的替代封面"
            }, usage);
        }

        return (null, usage);
    }

    public static AiThinkingMode ParseThinkingMode(string? value)
    {
        return (value ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "disabled" or "none" or "off" => AiThinkingMode.Disabled,
            "high" => AiThinkingMode.High,
            "max" => AiThinkingMode.Max,
            "default" => AiThinkingMode.Default,
            _ => AiThinkingMode.Low
        };
    }

    public async Task<AiAuditRunResult> AuditGamesAsync(
        IList<GameEntry> games,
        IProgress<AiAuditProgress>? progress = null,
        CancellationToken ct = default,
        AiThinkingMode? thinkingModeOverride = null)
    {
        var settings = _settingsAccessor();
        if (string.IsNullOrWhiteSpace(settings.AiApiBaseUrl) || string.IsNullOrWhiteSpace(settings.AiModel))
            throw new InvalidOperationException("请先在「设置 → API 数据源」中填写 AI API Base URL、API Key 与模型名称。");

        var mode = thinkingModeOverride ?? ParseThinkingMode(settings.AiThinkingEffort);
        var endpoint = BuildChatCompletionsEndpoint(settings.AiApiBaseUrl);
        int batchSize = mode is AiThinkingMode.High or AiThinkingMode.Max ? 5 : 6;
        var batches = new List<List<GameEntry>>();
        for (int i = 0; i < games.Count; i += batchSize)
            batches.Add(games.Skip(i).Take(batchSize).ToList());

        var allIssues = new List<AiAuditIssue>();
        var lockObj = new object();
        int audited = 0;
        int failedBatches = 0;
        string? firstError = null;
        bool wasCanceled = false;
        var totalUsage = AiTokenUsage.Zero;

        async Task ProcessBatchAsync(List<GameEntry> batch)
        {
            if (ct.IsCancellationRequested)
            {
                wasCanceled = true;
                return;
            }

            try
            {
                var (batchIssues, usage) = await AuditBatchAsync(endpoint, settings.AiApiKey, settings.AiModel, batch, ct, mode);
                lock (lockObj)
                {
                    allIssues.AddRange(batchIssues);
                    audited += batch.Count;
                    totalUsage = totalUsage.Add(usage);
                    progress?.Report(new AiAuditProgress(audited, games.Count, allIssues.Count, failedBatches, batchIssues, null, totalUsage));
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                wasCanceled = true;
            }
            catch (Exception ex)
            {
                lock (lockObj)
                {
                    failedBatches++;
                    firstError ??= ex.Message;
                    progress?.Report(new AiAuditProgress(audited, games.Count, allIssues.Count, failedBatches, null, ex.Message, totalUsage));
                }
            }
        }

        // Warm up provider prompt cache with the first batch so subsequent concurrent batches reuse SystemPrompt cache
        if (batches.Count > 0)
            await ProcessBatchAsync(batches[0]);

        if (batches.Count > 1 && !ct.IsCancellationRequested)
        {
            using var semaphore = new SemaphoreSlim(4);
            var tasks = batches.Skip(1).Select(async batch =>
            {
                try { await semaphore.WaitAsync(ct); }
                catch (OperationCanceledException) { wasCanceled = true; return; }

                try
                {
                    await ProcessBatchAsync(batch);
                }
                finally
                {
                    semaphore.Release();
                }
            }).ToList();

            await Task.WhenAll(tasks);
        }

        var ordered = allIssues.OrderBy(x => games.IndexOf(x.OriginalEntry)).ToList();
        return new AiAuditRunResult(ordered, audited, games.Count, failedBatches, firstError, wasCanceled, totalUsage);
    }

    private async Task<(List<AiAuditIssue> Issues, AiTokenUsage Usage)> AuditBatchAsync(
        string endpoint,
        string apiKey,
        string model,
        List<GameEntry> batch,
        CancellationToken ct,
        AiThinkingMode thinkingMode = AiThinkingMode.Low)
    {
        var userContent = FormatAuditInputJson(batch);
        var messages = new object[]
        {
            new { role = "system", content = SystemPrompt },
            new { role = "user", content = userContent }
        };

        int timeoutSeconds = thinkingMode switch
        {
            AiThinkingMode.Disabled => 60,
            AiThinkingMode.Low => 90,
            AiThinkingMode.High => 135,
            AiThinkingMode.Max => 180,
            _ => 90
        };

        // Generous max_tokens ceiling (8192) prevents mid-JSON truncation when thinking is active;
        // providers only bill actually generated tokens.
        var (isSuccess, statusCode, respText) = await SendChatCompletionRawAsync(
            endpoint, apiKey, model, messages,
            temperature: 0.1, maxTokens: 8192, thinkingMode: thinkingMode, timeoutSeconds: timeoutSeconds, ct: ct);

        if (!isSuccess)
        {
            var detail = ExtractApiErrorMessage(respText);
            throw new HttpRequestException($"AI API 请求失败 ({statusCode})：{(string.IsNullOrWhiteSpace(detail) ? Truncate(respText, 220) : detail)}");
        }

        using var doc = JsonDocument.Parse(respText);
        var usage = ParseTokenUsage(doc.RootElement);
        var choice = doc.RootElement.GetProperty("choices")[0];
        var finishReason = choice.TryGetProperty("finish_reason", out var frEl) ? frEl.GetString() : null;
        var content = choice.GetProperty("message").GetProperty("content").GetString() ?? string.Empty;

        bool looksTruncatedOrEmpty = string.IsNullOrWhiteSpace(content) ||
                                     string.Equals(finishReason, "length", StringComparison.OrdinalIgnoreCase);

        if (!looksTruncatedOrEmpty)
        {
            try
            {
                var lookup = batch.ToDictionary(g => g.Id);
                return (ParseAuditResponse(content, lookup, strictJson: true), usage);
            }
            catch (JsonException)
            {
                looksTruncatedOrEmpty = true;
            }
        }

        // Auto-recover from truncated/empty responses: split multi-game batches in half so ZERO games are silently dropped
        if (looksTruncatedOrEmpty && batch.Count > 1)
        {
            int mid = batch.Count / 2;
            var left = await AuditBatchAsync(endpoint, apiKey, model, batch.Take(mid).ToList(), ct, thinkingMode);
            var right = await AuditBatchAsync(endpoint, apiKey, model, batch.Skip(mid).ToList(), ct, thinkingMode);
            var combinedIssues = new List<AiAuditIssue>(left.Issues.Count + right.Issues.Count);
            combinedIssues.AddRange(left.Issues);
            combinedIssues.AddRange(right.Issues);
            return (combinedIssues, usage.Add(left.Usage).Add(right.Usage));
        }

        // Single-game fallback if thinking still exhausted output
        if (looksTruncatedOrEmpty && thinkingMode != AiThinkingMode.Disabled)
        {
            var retry = await AuditBatchAsync(endpoint, apiKey, model, batch, ct, AiThinkingMode.Disabled);
            return (retry.Issues, usage.Add(retry.Usage));
        }

        var fallbackLookup = batch.ToDictionary(g => g.Id);
        return (ParseAuditResponse(content, fallbackLookup, strictJson: false), usage);
    }

    public static string FormatAuditInputJson(IEnumerable<GameEntry> games)
    {
        // Explicitly preserve null on missing core fields (e.g. playedVersionYear: null) so AI immediately sees & fills missing years/platforms.
        var items = games.Select(g => new
        {
            id = g.Id,
            title = g.Title,
            englishTitle = string.IsNullOrWhiteSpace(g.EnglishTitle) ? null : g.EnglishTitle,
            playedVersionTitle = string.IsNullOrWhiteSpace(g.PlayedVersionTitle) ? null : g.PlayedVersionTitle,
            playedVersionYear = IsValidGameYear(g.PlayedVersionYear) ? g.PlayedVersionYear : null,
            playedPlatforms = string.IsNullOrWhiteSpace(g.PlayedPlatforms) ? null : g.PlayedPlatforms,
            originalTitle = string.IsNullOrWhiteSpace(g.OriginalTitle) ? null : g.OriginalTitle,
            originalPlatforms = string.IsNullOrWhiteSpace(g.OriginalPlatforms) ? null : g.OriginalPlatforms,
            originalReleaseYear = IsValidGameYear(g.OriginalReleaseYear) ? g.OriginalReleaseYear : null,
            notes = string.IsNullOrWhiteSpace(g.Notes) ? null : g.Notes
        });

        return JsonSerializer.Serialize(items, PreserveNullJson);
    }

    public static string BuildChatRequestJson(
        string endpoint,
        string model,
        object[] messages,
        double temperature,
        int? maxTokens = null,
        AiThinkingMode thinkingMode = AiThinkingMode.Disabled)
    {
        var payload = new Dictionary<string, object?>
        {
            ["model"] = model.Trim(),
            ["messages"] = messages
        };

        var ep = endpoint ?? string.Empty;
        var m = model.Trim();
        bool isDeepSeek = ep.Contains("deepseek", StringComparison.OrdinalIgnoreCase) ||
                          m.Contains("deepseek", StringComparison.OrdinalIgnoreCase);
        bool isDoubao = ep.Contains("volces.com", StringComparison.OrdinalIgnoreCase) ||
                        ep.Contains("ark.cn-", StringComparison.OrdinalIgnoreCase);
        bool isQwen = ep.Contains("dashscope", StringComparison.OrdinalIgnoreCase) ||
                      m.StartsWith("qwen", StringComparison.OrdinalIgnoreCase);
        bool isGemini = ep.Contains("generativelanguage.googleapis.com", StringComparison.OrdinalIgnoreCase) ||
                        m.Contains("gemini-2.5", StringComparison.OrdinalIgnoreCase) ||
                        m.Contains("gemini-3", StringComparison.OrdinalIgnoreCase);

        bool isThinkingEnabled = thinkingMode is AiThinkingMode.Low or AiThinkingMode.High or AiThinkingMode.Max;

        // Omit temperature when DeepSeek thinking is enabled (thinking endpoints ignore or warn on temperature)
        if (!(isDeepSeek && isThinkingEnabled))
            payload["temperature"] = temperature;

        if (maxTokens.HasValue)
            payload["max_tokens"] = maxTokens.Value;

        if (thinkingMode == AiThinkingMode.Disabled)
        {
            if (isDeepSeek || isDoubao)
                payload["thinking"] = new { type = "disabled" };
            else if (isQwen)
                payload["enable_thinking"] = false;
            else if (isGemini)
                payload["reasoning_effort"] = "none";
        }
        else if (isThinkingEnabled)
        {
            var effortStr = thinkingMode switch
            {
                AiThinkingMode.Low => "low",
                AiThinkingMode.High => "high",
                AiThinkingMode.Max => "max",
                _ => "low"
            };

            if (isDeepSeek || isDoubao)
            {
                payload["thinking"] = new { type = "enabled" };
                payload["reasoning_effort"] = effortStr;
            }
            else if (isQwen)
            {
                payload["enable_thinking"] = true;
            }
            else if (isGemini)
            {
                payload["reasoning_effort"] = thinkingMode == AiThinkingMode.Low ? "low" : "high";
            }
        }

        return JsonSerializer.Serialize(payload, CompactJson);
    }

    private async Task<(bool IsSuccess, int StatusCode, string Body)> SendChatCompletionRawAsync(
        string endpoint,
        string apiKey,
        string model,
        object[] messages,
        double temperature,
        int? maxTokens,
        AiThinkingMode thinkingMode,
        int timeoutSeconds,
        CancellationToken ct)
    {
        var first = await SendSingleChatHttpAsync(
            endpoint, apiKey,
            BuildChatRequestJson(endpoint, model, messages, temperature, maxTokens, thinkingMode),
            timeoutSeconds, ct);

        // Graceful fallback if a third-party relay/model rejects provider-specific thinking control or large max_tokens
        if (!first.IsSuccess && first.StatusCode == 400)
        {
            var err = ExtractApiErrorMessage(first.Body);
            bool badThinking = thinkingMode != AiThinkingMode.Default &&
                (err.Contains("thinking", StringComparison.OrdinalIgnoreCase) ||
                 err.Contains("reasoning_effort", StringComparison.OrdinalIgnoreCase) ||
                 err.Contains("unrecognized", StringComparison.OrdinalIgnoreCase) ||
                 err.Contains("unknown", StringComparison.OrdinalIgnoreCase) ||
                 err.Contains("extra_forbidden", StringComparison.OrdinalIgnoreCase));

            bool badMaxTokens = maxTokens.HasValue && maxTokens.Value > 4096 &&
                err.Contains("max_tokens", StringComparison.OrdinalIgnoreCase);

            if (badThinking || badMaxTokens)
            {
                return await SendSingleChatHttpAsync(
                    endpoint, apiKey,
                    BuildChatRequestJson(
                        endpoint, model, messages, temperature,
                        badMaxTokens ? 4096 : maxTokens,
                        badThinking ? AiThinkingMode.Default : thinkingMode),
                    timeoutSeconds, ct);
            }
        }

        return first;
    }

    private async Task<(bool IsSuccess, int StatusCode, string Body)> SendSingleChatHttpAsync(
        string endpoint,
        string apiKey,
        string requestJson,
        int timeoutSeconds,
        CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(requestJson, Encoding.UTF8, "application/json")
        };
        if (!string.IsNullOrWhiteSpace(apiKey))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());

        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);

        try
        {
            using var resp = await _httpClient.SendAsync(req, linkedCts.Token);
            var body = await resp.Content.ReadAsStringAsync(linkedCts.Token);
            return (resp.IsSuccessStatusCode, (int)resp.StatusCode, body);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && timeoutCts.IsCancellationRequested)
        {
            throw new TimeoutException($"连接 AI API 超时（超过 {timeoutSeconds} 秒无响应），请检查网络、代理设置或切换更快的模型。");
        }
    }

    public static AiTokenUsage ParseTokenUsage(JsonElement root)
    {
        if (!root.TryGetProperty("usage", out var u) || u.ValueKind != JsonValueKind.Object)
            return AiTokenUsage.Zero;

        int prompt = GetInt(u, "prompt_tokens") ?? 0;
        int completion = GetInt(u, "completion_tokens") ?? 0;
        int cacheHit = GetInt(u, "prompt_cache_hit_tokens") ?? 0;
        if (cacheHit == 0 && u.TryGetProperty("prompt_tokens_details", out var pd) && pd.ValueKind == JsonValueKind.Object)
            cacheHit = GetInt(pd, "cached_tokens") ?? 0;

        int reasoning = 0;
        if (u.TryGetProperty("completion_tokens_details", out var cd) && cd.ValueKind == JsonValueKind.Object)
            reasoning = GetInt(cd, "reasoning_tokens") ?? 0;

        return new AiTokenUsage(prompt, completion, cacheHit, reasoning);
    }

    private static string SanitizePipe(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return string.Empty;
        return s.Replace('|', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();
    }

    public static string BuildChatCompletionsEndpoint(string rawBaseUrl)
    {
        var trimmed = rawBaseUrl.Trim().TrimEnd('/');
        if (trimmed.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
            return trimmed;

        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) &&
            (string.IsNullOrEmpty(uri.AbsolutePath) || uri.AbsolutePath == "/"))
        {
            return $"{trimmed}/v1/chat/completions";
        }

        return $"{trimmed}/chat/completions";
    }

    public static string ExtractApiErrorMessage(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return string.Empty;
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var errEl))
            {
                if (errEl.ValueKind == JsonValueKind.Object && errEl.TryGetProperty("message", out var msgEl))
                    return msgEl.GetString() ?? string.Empty;
                if (errEl.ValueKind == JsonValueKind.String)
                    return errEl.GetString() ?? string.Empty;
            }
            if (doc.RootElement.TryGetProperty("message", out var topMsg) && topMsg.ValueKind == JsonValueKind.String)
                return topMsg.GetString() ?? string.Empty;
        }
        catch
        {
            // Not JSON
        }
        return Truncate(body.Trim(), 200);
    }

    public static List<AiAuditIssue> ParseAuditResponse(string rawContent, IReadOnlyDictionary<int, GameEntry> lookup, bool strictJson = false)
    {
        var results = new List<AiAuditIssue>();
        if (string.IsNullOrWhiteSpace(rawContent))
            return results;

        var jsonSlice = ExtractJsonObject(rawContent);
        if (string.IsNullOrWhiteSpace(jsonSlice))
        {
            if (strictJson) throw new JsonException("AI 返回中未包含合法 JSON 对象。");
            return results;
        }

        using var doc = JsonDocument.Parse(jsonSlice);
        if (!doc.RootElement.TryGetProperty("issues", out var issuesEl) || issuesEl.ValueKind != JsonValueKind.Array)
            return results;

        foreach (var item in issuesEl.EnumerateArray())
        {
            if (!item.TryGetProperty("id", out var idEl) || !idEl.TryGetInt32(out var id))
                continue;
            if (!lookup.TryGetValue(id, out var entry))
                continue;

            var issue = new AiAuditIssue
            {
                GameId = id,
                OriginalEntry = entry,
                Reason = GetStr(item, "reason") ?? GetStr(item, "r") ?? "AI 检测到信息不一致",
                SuggestedTitle = GetStr(item, "title") ?? GetStr(item, "t"),
                SuggestedEnglishTitle = GetStr(item, "englishTitle") ?? GetStr(item, "e"),
                SuggestedPlayedVersionTitle = GetStr(item, "playedVersionTitle") ?? GetStr(item, "vt"),
                SuggestedPlayedVersionYear = SanitizeYear(GetInt(item, "playedVersionYear") ?? GetInt(item, "vy")),
                SuggestedOriginalTitle = GetStr(item, "originalTitle") ?? GetStr(item, "ot"),
                SuggestedOriginalPlatforms = GetStr(item, "originalPlatforms") ?? GetStr(item, "op"),
                SuggestedOriginalReleaseYear = SanitizeYear(GetInt(item, "originalReleaseYear") ?? GetInt(item, "oy"))
            };

            issue.DiffSummary = BuildDiffSummary(entry, issue);
            if (issue.HasAnyChange)
                results.Add(issue);
        }

        return results;
    }

    public static void ApplyIssueToEntry(GameEntry entry, AiAuditIssue issue)
    {
        if (!string.IsNullOrWhiteSpace(issue.SuggestedTitle))
            entry.Title = issue.SuggestedTitle.Trim();
        if (!string.IsNullOrWhiteSpace(issue.SuggestedEnglishTitle))
            entry.EnglishTitle = issue.SuggestedEnglishTitle.Trim();
        if (!string.IsNullOrWhiteSpace(issue.SuggestedPlayedVersionTitle))
            entry.PlayedVersionTitle = issue.SuggestedPlayedVersionTitle.Trim();
        if (IsValidGameYear(issue.SuggestedPlayedVersionYear))
            entry.PlayedVersionYear = issue.SuggestedPlayedVersionYear!.Value;
        if (!string.IsNullOrWhiteSpace(issue.SuggestedOriginalTitle))
            entry.OriginalTitle = issue.SuggestedOriginalTitle.Trim();
        if (!string.IsNullOrWhiteSpace(issue.SuggestedOriginalPlatforms))
            entry.OriginalPlatforms = issue.SuggestedOriginalPlatforms.Trim();
        if (IsValidGameYear(issue.SuggestedOriginalReleaseYear))
            entry.OriginalReleaseYear = issue.SuggestedOriginalReleaseYear!.Value;
    }

    public static bool IsValidGameYear(int? year)
        => year.HasValue && year.Value >= 1970 && year.Value <= DateTime.UtcNow.Year + 3;

    private static int? SanitizeYear(int? year)
        => IsValidGameYear(year) ? year : null;

    private static string BuildDiffSummary(GameEntry e, AiAuditIssue s)
    {
        var diffs = new List<string>();
        void CheckStr(string label, string current, string? next)
        {
            if (!string.IsNullOrWhiteSpace(next) &&
                !string.Equals(current?.Trim(), next.Trim(), StringComparison.Ordinal))
            {
                diffs.Add($"{label}: {(string.IsNullOrWhiteSpace(current) ? "空" : current)} → {next.Trim()}");
            }
        }
        void CheckInt(string label, int? current, int? next)
        {
            if (next.HasValue && current != next)
                diffs.Add($"{label}: {(current?.ToString() ?? "空")} → {next.Value}");
        }

        CheckStr("游戏名", e.Title, s.SuggestedTitle);
        CheckStr("英文原名", e.EnglishTitle, s.SuggestedEnglishTitle);
        CheckStr("游玩版本名", e.PlayedVersionTitle, s.SuggestedPlayedVersionTitle);
        CheckInt("游玩年份", e.PlayedVersionYear, s.SuggestedPlayedVersionYear);
        CheckStr("原版名称", e.OriginalTitle, s.SuggestedOriginalTitle);
        CheckStr("首发平台", e.OriginalPlatforms, s.SuggestedOriginalPlatforms);
        CheckInt("最早年份", e.OriginalReleaseYear, s.SuggestedOriginalReleaseYear);

        return string.Join("\n", diffs);
    }

    private static readonly JsonSerializerOptions CompactJsonOpts = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };

    public async Task<(Dictionary<string, int> Matches, AiTokenUsage Usage)> MatchSteamGamesToLibraryAsync(
        IReadOnlyList<SteamLibraryGame> steamGames,
        IReadOnlyList<GameEntry> libraryGames,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        var settings = _settingsAccessor();
        if (string.IsNullOrWhiteSpace(settings.AiApiBaseUrl) || string.IsNullOrWhiteSpace(settings.AiModel))
            throw new InvalidOperationException("请先在「设置 → API 数据源」中填写 AI API 配置。");

        var matches = new Dictionary<string, int>(StringComparer.Ordinal);
        var totalUsage = AiTokenUsage.Zero;
        if (steamGames.Count == 0 || libraryGames.Count == 0)
            return (matches, totalUsage);

        const string systemPrompt =
            "你是电子游戏库精准匹配专家。给定「已有榜单(library)」和「尚未匹配的Steam游戏(steam)」，找出其中真正属于同一款作品的配对。\n" +
            "匹配原则：\n" +
            "1. 同款作品才配对：涵盖中/英/日不同语言正式译名、地区名差异、以及同款作品的重制/复刻/加强版本（例如：Steam 的 FINAL FANTASY II = 最终幻想2 像素复刻版/像素重制版；Resident Evil 2 / BIOHAZARD RE:2 = 生化危机2 重制版；The Witcher 3: Wild Hunt = 巫师3；Persona 5 Royal = 女神异闻录5 皇家版；Trails in the Sky SC = 空之轨迹SC）。\n" +
            "2. 严格排除非同款：外传、衍生作、手游移植、无双、试玩版、不同代数、或独立续篇绝不配对（例如：FINAL FANTASY VII EVER CRISIS ≠ 最终幻想7；Persona 5 Strikers ≠ 女神异闻录5；FF7 Rebirth ≠ FF7 Remake；Dark Souls II ≠ Dark Souls III）。\n" +
            "3. 请逐条仔细比对每一个 steam 条目，不要遗漏明显的跨语言同款游戏，也不要胡乱凑数。\n" +
            "4. 只输出纯 JSON 数组：[{\"appId\":\"1173780\",\"libraryId\":12}]，确实无任何匹配时输出 []，不要输出任何解释或多余文字。";

        var libJson = JsonSerializer.Serialize(libraryGames.Select(g => new
        {
            id = g.Id,
            t = g.Title,
            en = string.IsNullOrWhiteSpace(g.EnglishTitle) ? null : g.EnglishTitle,
            ver = string.IsNullOrWhiteSpace(g.PlayedVersionTitle) || g.PlayedVersionTitle == g.EnglishTitle ? null : g.PlayedVersionTitle,
            orig = string.IsNullOrWhiteSpace(g.OriginalTitle) || g.OriginalTitle == g.EnglishTitle ? null : g.OriginalTitle,
            y = IsValidGameYear(g.PlayedVersionYear) ? g.PlayedVersionYear : null
        }), CompactJsonOpts);

        var validLibIds = libraryGames.Select(g => g.Id).ToHashSet();
        var validAppIds = steamGames.Select(g => g.AppId).ToHashSet(StringComparer.Ordinal);
        var endpoint = BuildChatCompletionsEndpoint(settings.AiApiBaseUrl);

        // Focused small batches (20 Steam games) + Low thinking give dramatically higher recall & precision than giant 60-item Disabled-thinking dumps
        var configuredMode = ParseThinkingMode(settings.AiThinkingEffort);
        var matchThinkingMode = configuredMode == AiThinkingMode.Disabled ? AiThinkingMode.Disabled : AiThinkingMode.Low;

        const int batchSize = 20;
        var batches = new List<List<SteamLibraryGame>>();
        for (int i = 0; i < steamGames.Count; i += batchSize)
            batches.Add(steamGames.Skip(i).Take(batchSize).ToList());

        var lockObj = new object();
        int doneBatches = 0;

        async Task ProcessSteamBatchAsync(List<SteamLibraryGame> batch)
        {
            ct.ThrowIfCancellationRequested();
            var steamJson = JsonSerializer.Serialize(batch.Select(g => new
            {
                appId = g.AppId,
                name = g.Name,
                cn = string.IsNullOrWhiteSpace(g.ChineseName) || g.ChineseName == g.Name ? null : g.ChineseName,
                en = string.IsNullOrWhiteSpace(g.EnglishName) || g.EnglishName == g.Name ? null : g.EnglishName,
                jp = string.IsNullOrWhiteSpace(g.JapaneseName) || g.JapaneseName == g.Name ? null : g.JapaneseName
            }), CompactJsonOpts);

            var userContent = $"library={libJson}\nsteam={steamJson}";
            var messages = new object[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = userContent }
            };

            var (isSuccess, statusCode, respText) = await SendChatCompletionRawAsync(
                endpoint, settings.AiApiKey, settings.AiModel, messages,
                temperature: 0.0, maxTokens: 4096, thinkingMode: matchThinkingMode, timeoutSeconds: 75, ct: ct);

            if (!isSuccess)
            {
                var detail = ExtractApiErrorMessage(respText);
                throw new HttpRequestException($"AI 判重请求失败 ({statusCode})：{(string.IsNullOrWhiteSpace(detail) ? Truncate(respText, 200) : detail)}");
            }

            using var doc = JsonDocument.Parse(respText);
            var batchUsage = ParseTokenUsage(doc.RootElement);
            var content = doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? string.Empty;
            var parsed = ParseSteamAiMatchResponse(content, validAppIds, validLibIds);

            lock (lockObj)
            {
                totalUsage = totalUsage.Add(batchUsage);
                foreach (var kv in parsed)
                    matches[kv.Key] = kv.Value;
                doneBatches++;
                progress?.Report($"AI 正在补充识别未匹配游戏 ({doneBatches}/{batches.Count} 批，新发现 {matches.Count} 款)...");
            }
        }

        // Warm up prompt cache on batch 0 (reuses systemPrompt + library JSON across remaining batches)
        if (batches.Count > 0)
        {
            progress?.Report($"AI 正在补充识别未匹配游戏 (0/{batches.Count} 批)...");
            await ProcessSteamBatchAsync(batches[0]);
        }

        if (batches.Count > 1 && !ct.IsCancellationRequested)
        {
            using var gate = new SemaphoreSlim(3);
            var tasks = batches.Skip(1).Select(async batch =>
            {
                await gate.WaitAsync(ct);
                try { await ProcessSteamBatchAsync(batch); }
                finally { gate.Release(); }
            });
            await Task.WhenAll(tasks);
        }

        return (matches, totalUsage);
    }

    public static Dictionary<string, int> ParseSteamAiMatchResponse(
        string rawContent,
        ISet<string> validAppIds,
        ISet<int> validLibraryIds)
    {
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(rawContent)) return result;

        var s = rawContent.Trim();
        int first = s.IndexOf('[');
        int last = s.LastIndexOf(']');
        if (first < 0 || last <= first) return result;

        try
        {
            using var doc = JsonDocument.Parse(s[first..(last + 1)]);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return result;

            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;

                string? appId = null;
                if (item.TryGetProperty("appId", out var appEl))
                    appId = appEl.ValueKind == JsonValueKind.String ? appEl.GetString() : appEl.GetRawText();

                var libId = GetInt(item, "libraryId");
                if (!string.IsNullOrWhiteSpace(appId) &&
                    libId.HasValue &&
                    validAppIds.Contains(appId) &&
                    validLibraryIds.Contains(libId.Value))
                {
                    result[appId] = libId.Value;
                }
            }
        }
        catch
        {
            // Ignore malformed JSON fragment
        }

        return result;
    }

    private static string ExtractJsonObject(string raw)
    {
        var s = raw.Trim();
        int first = s.IndexOf('{');
        int last = s.LastIndexOf('}');
        if (first >= 0 && last > first)
            return s[first..(last + 1)];
        return string.Empty;
    }

    private static string? GetStr(JsonElement obj, string prop)
    {
        return obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.String
            ? el.GetString()
            : null;
    }

    private static int? GetInt(JsonElement obj, string prop)
    {
        if (!obj.TryGetProperty(prop, out var el)) return null;
        if (el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out var n)) return n;
        if (el.ValueKind == JsonValueKind.String && int.TryParse(el.GetString(), out var parsed)) return parsed;
        return null;
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + "...";
}
