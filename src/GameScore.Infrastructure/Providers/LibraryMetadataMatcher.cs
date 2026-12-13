using System.Text.RegularExpressions;
using GameScore.Core.Interfaces;
using GameScore.Core.Models;
using GameScore.Infrastructure.Services;

namespace GameScore.Infrastructure.Providers;

public record MatchProgress(int Current, int Total, string CurrentTitle, int MatchedCount, int SkippedCount);

public record BatchMatchSummary(int Total, int Matched, int Skipped, string ProviderName);

public sealed class BatchMatchProposal
{
    public int GameId { get; init; }
    public required GameEntry OriginalEntry { get; init; }
    public ExternalGameSearchResult? MatchedResult { get; init; }
    public string ProviderName { get; init; } = string.Empty;
    public bool ApplyInfo { get; init; }
    public bool ApplyCover { get; init; }
    public string CurrentCoverPath { get; init; } = string.Empty;
    public string SuggestedCoverUrl { get; init; } = string.Empty;
    public string DiffSummary { get; init; } = string.Empty;

    public bool HasCoverDiff => ApplyCover && !string.IsNullOrWhiteSpace(SuggestedCoverUrl);

    public string BadgeText => (ApplyInfo, HasCoverDiff) switch
    {
        (true, true) => "信息 + 封面",
        (true, false) => "仅信息",
        (false, true) => "仅封面",
        _ => "无变更"
    };
}

public sealed record BatchMatchPreviewProgress(
    int Completed,
    int Total,
    string CurrentTitle,
    int MatchedCount,
    int UnchangedCount,
    int SkippedCount,
    BatchMatchProposal? NewProposal);

public sealed record BatchMatchPreviewResult(
    int Completed,
    int Total,
    int Matched,
    int Unchanged,
    int Skipped,
    bool WasCanceled,
    string ProviderName,
    List<BatchMatchProposal> Proposals);

public partial class LibraryMetadataMatcher
{
    private readonly MetadataSearchCoordinator _coordinator;
    private readonly CoverCacheService _coverCache;
    private readonly AiGameAuditService? _aiAuditService;
    private readonly Func<AppSettings>? _settingsAccessor;

    [GeneratedRegex(@"^\[[^\]]+\]\s*")]
    private static partial Regex LeadingBracketRegex();

    [GeneratedRegex(@"(?i)\b(Game of the Year Edition|GOTY Edition|Special Edition|Definitive Edition|Complete Edition|Director'?s Cut|HD Collection|Nintendo Switch 2 Edition|Windows Edition|HD Remaster|Remaster|Version)\b")]
    private static partial Regex EditionSuffixRegex();

    [GeneratedRegex(@"(?i)\s*\((\d{4}\s+)?video\s+game\)\s*$")]
    private static partial Regex VideoGameDisambigRegex();

    [GeneratedRegex(@"[^a-zA-Z0-9\u4e00-\u9fff]+")]
    private static partial Regex NonAlnumCjkRegex();

    [GeneratedRegex(@"(?i)(\(NES\)|\(FC\)|红白机|山寨|同人|Demake|Fan\s*Game|OST|Soundtrack)")]
    private static partial Regex NonOfficialEditionRegex();

    [GeneratedRegex(@"(?i)(外传|外伝|DLC|扩展包|迷你外传|掌上版|Pocket Edition|Episode\s+\w+|A New Empire|G-BIKE|Ever Crisis|First Soldier|Snowboarding|SP\b|Gaiden|Lost Episode|Before Crisis|Dirge of Cerberus|大师合集|Master Collection|HD Collection|Revelations|启示录|Code:\s*Veronica|维罗妮卡|Umbrella Chronicles|Outbreak|Mercenaries)")]
    private static partial Regex SpinoffOrDlcRegex();

    [GeneratedRegex(@"(?i)\b(xvi|xv|xiv|xiii|xii|xi|ix|viii|vii|vi|iv|iii|ii|v|x|zero|1st|2nd|3rd|fc|sc|[0-9]+)\b")]
    private static partial Regex InstallmentTokenRegex();

    [GeneratedRegex(@"(?i)(?:(?<num>[0-9]+)(?:st|nd|rd)?|(?<cn>零|一|二|三|四|五|六|七|八|九|十)|(?<sub1>fc|sc|3rd))$")]
    private static partial Regex TrailingCjkNumberRegex();

    private static readonly Dictionary<string, string> NormalizedInstallments = new(StringComparer.OrdinalIgnoreCase)
    {
        ["0"] = "0", ["zero"] = "0", ["零"] = "0",
        ["1"] = "1", ["i"] = "1", ["1st"] = "1", ["fc"] = "1", ["一"] = "1",
        ["2"] = "2", ["ii"] = "2", ["2nd"] = "2", ["sc"] = "2", ["二"] = "2",
        ["3"] = "3", ["iii"] = "3", ["3rd"] = "3", ["三"] = "3",
        ["4"] = "4", ["iv"] = "4", ["四"] = "4",
        ["5"] = "5", ["v"] = "5", ["五"] = "5",
        ["6"] = "6", ["vi"] = "6", ["六"] = "6",
        ["7"] = "7", ["vii"] = "7", ["七"] = "7",
        ["8"] = "8", ["viii"] = "8", ["八"] = "8",
        ["9"] = "9", ["ix"] = "9", ["九"] = "9",
        ["10"] = "10", ["x"] = "10", ["十"] = "10",
        ["11"] = "11", ["xi"] = "11",
        ["12"] = "12", ["xii"] = "12",
        ["13"] = "13", ["xiii"] = "13",
        ["14"] = "14", ["xiv"] = "14",
        ["15"] = "15", ["xv"] = "15",
        ["16"] = "16", ["xvi"] = "16"
    };

    private static readonly Dictionary<string, string[]> BackwardCompatibleMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["PS5"] = new[] { "PS4" },
        ["PS3"] = new[] { "PS1", "PS2" },
        ["PS2"] = new[] { "PS1" },
        ["NS2"] = new[] { "NS" },
        ["XSX"] = new[] { "XONE", "XBOX360", "XBOX" },
        ["XONE"] = new[] { "XBOX360", "XBOX" },
        ["3DS"] = new[] { "NDS" },
        ["GBA"] = new[] { "GB", "GBC" },
        ["WIIU"] = new[] { "WII" },
        ["WII"] = new[] { "GC" },
        ["PSV"] = new[] { "PSP" }
    };

    public LibraryMetadataMatcher(
        MetadataSearchCoordinator coordinator,
        CoverCacheService coverCache,
        AiGameAuditService? aiAuditService = null,
        Func<AppSettings>? settingsAccessor = null)
    {
        _coordinator = coordinator;
        _coverCache = coverCache;
        _aiAuditService = aiAuditService;
        _settingsAccessor = settingsAccessor;
    }

    public async Task<bool> MatchSingleAsync(
        GameEntry entry,
        IGameMetadataProvider? provider = null,
        CancellationToken ct = default)
    {
        var activeProvider = provider ?? _coordinator.ResolveProvider("Auto");
        var steamProvider = _coordinator.Providers.FirstOrDefault(p => p.ProviderName == "Steam");

        // Stage 1: Prefer matching directly by cleaned official English title(s)
        var englishQueries = BuildEnglishQueries(entry.EnglishTitle);
        var (best, bestScore) = await SearchBestCandidateAsync(activeProvider, entry, englishQueries, ct);

        // Stage 2: If English name was informal / had a typo / was missing -> try resolving official English name first!
        if (best is null || bestScore < 0.80)
        {
            var resolvedOfficialEnglish = await TryResolveOfficialEnglishTitleAsync(entry, activeProvider, steamProvider, ct);
            if (!string.IsNullOrWhiteSpace(resolvedOfficialEnglish) &&
                !englishQueries.Contains(resolvedOfficialEnglish, StringComparer.OrdinalIgnoreCase))
            {
                var (reBest, reScore) = await SearchBestCandidateAsync(
                    activeProvider, entry, new[] { resolvedOfficialEnglish }, ct);

                if (reBest is not null && reScore > bestScore)
                {
                    best = reBest;
                    bestScore = reScore;
                }
            }
        }

        // Stage 3: Fallback to Chinese title on primary provider if still low confidence
        if ((best is null || bestScore < 0.72) && !string.IsNullOrWhiteSpace(entry.Title))
        {
            var (cnBest, cnScore) = await SearchBestCandidateAsync(activeProvider, entry, new[] { entry.Title.Trim() }, ct);
            if (cnBest is not null && cnScore > bestScore)
            {
                best = cnBest;
                bestScore = cnScore;
            }
        }

        // Stage 4: Fallback to Steam directly if primary provider didn't have the game
        if ((best is null || bestScore < 0.55) && steamProvider is not null && steamProvider.ProviderName != activeProvider.ProviderName)
        {
            var fallbackQueries = englishQueries.Count > 0 ? englishQueries : new List<string> { entry.Title.Trim() };
            var (stBest, stScore) = await SearchBestCandidateAsync(steamProvider, entry, fallbackQueries, ct);
            if (stBest is not null && stScore >= 0.60)
            {
                best = stBest;
                bestScore = stScore;
            }
        }

        if (best is null || bestScore < 0.52)
            return false;

        // Enrich full details / original version ("主版本" / parent-games / release year)
        if (best.Source == "Bangumi" && activeProvider is BangumiMetadataProvider bgm)
        {
            await bgm.EnrichOriginalVersionAsync(best, ct);
        }
        else if (best.Source == "Steam" && steamProvider is not null)
        {
            var detailed = await steamProvider.GetDetailsAsync(best.ExternalId, ct);
            if (detailed is not null) best = detailed;
        }
        else if (best.Source == "RAWG")
        {
            var detailed = await activeProvider.GetDetailsAsync(best.ExternalId, ct);
            if (detailed is not null) best = detailed;
        }

        ApplyMatch(entry, best);

        // Platform-aware cover selection: if PlayedPlatforms includes PC, prefer clean Steam vertical PC poster (no PS3/PS4/Switch box banner!)
        // If no PC poster exists, fall back cleanly to the matched same-edition cover from Bangumi/other platform.
        var preferredCoverUrl = await ResolvePlatformCoverUrlAsync(entry, best.CoverUrl, ct);
        if (!string.IsNullOrWhiteSpace(preferredCoverUrl))
        {
            entry.CoverUrl = preferredCoverUrl;
            var localCover = await _coverCache.DownloadAndCacheAsync(preferredCoverUrl, ct);
            if (!string.IsNullOrWhiteSpace(localCover))
                entry.LocalCoverPath = localCover;
        }

        return true;
    }

    public static bool EntryIncludesPcPlatform(GameEntry entry)
    {
        if (string.IsNullOrWhiteSpace(entry.PlayedPlatforms)) return false;
        return entry.PlayedPlatforms
            .Split(new[] { '&', '/', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries)
            .Any(p => string.Equals(p.Trim(), "PC", StringComparison.OrdinalIgnoreCase));
    }

    public async Task<string?> ResolvePlatformCoverUrlAsync(GameEntry entry, string? fallbackSameEditionCoverUrl, CancellationToken ct = default)
    {
        var steamProvider = _coordinator.Providers.OfType<SteamStoreMetadataProvider>().FirstOrDefault();

        if (EntryIncludesPcPlatform(entry) && steamProvider is not null)
        {
            var pcQuery = !string.IsNullOrWhiteSpace(entry.PlayedVersionTitle)
                ? entry.PlayedVersionTitle
                : (!string.IsNullOrWhiteSpace(entry.EnglishTitle) ? entry.EnglishTitle : entry.Title);

            var steamVertical = await steamProvider.FindVerticalPcCoverUrlAsync(pcQuery, entry, ct);
            if (!string.IsNullOrWhiteSpace(steamVertical))
                return steamVertical;
        }

        return fallbackSameEditionCoverUrl;
    }

    public async Task<string?> FindReplacementCoverForAuditAsync(GameEntry entry, CancellationToken ct = default)
    {
        // 1. If played on PC, try Steam official vertical poster first
        var pcCover = await ResolvePlatformCoverUrlAsync(entry, null, ct);
        if (!string.IsNullOrWhiteSpace(pcCover) &&
            !string.Equals(pcCover, entry.CoverUrl, StringComparison.OrdinalIgnoreCase))
        {
            return pcCover;
        }

        // 2. Otherwise search Bangumi for the exact played version's cover
        var bgm = _coordinator.Providers.OfType<BangumiMetadataProvider>().FirstOrDefault();
        if (bgm is not null)
        {
            var q = !string.IsNullOrWhiteSpace(entry.PlayedVersionTitle)
                ? entry.PlayedVersionTitle
                : (!string.IsNullOrWhiteSpace(entry.EnglishTitle) ? entry.EnglishTitle : entry.Title);
            var (best, score) = await SearchBestCandidateAsync(bgm, entry, new[] { q }, ct);
            if (best is not null && score >= 0.65 && !string.IsNullOrWhiteSpace(best.CoverUrl) &&
                !string.Equals(best.CoverUrl, entry.CoverUrl, StringComparison.OrdinalIgnoreCase))
            {
                return best.CoverUrl;
            }
        }

        return null;
    }

    public async Task<BatchMatchSummary> MatchBatchAsync(
        IList<GameEntry> entries,
        IGameRepository repository,
        string? preferredProvider = "Auto",
        IProgress<MatchProgress>? progress = null,
        CancellationToken ct = default)
    {
        var provider = _coordinator.ResolveProvider(preferredProvider);
        int total = entries.Count;
        int completed = 0;
        int matched = 0;
        int skipped = 0;

        using var semaphore = new SemaphoreSlim(4);
        var tasks = entries.Select(async entry =>
        {
            await semaphore.WaitAsync(ct);
            try
            {
                ct.ThrowIfCancellationRequested();
                bool ok = await MatchSingleAsync(entry, provider, ct);
                if (ok)
                {
                    await repository.UpdateGameAsync(entry, ct);
                    Interlocked.Increment(ref matched);
                }
                else
                {
                    Interlocked.Increment(ref skipped);
                }

                var done = Interlocked.Increment(ref completed);
                progress?.Report(new MatchProgress(done, total, entry.Title, Volatile.Read(ref matched), Volatile.Read(ref skipped)));
            }
            finally
            {
                semaphore.Release();
            }
        }).ToList();

        await Task.WhenAll(tasks);

        progress?.Report(new MatchProgress(total, total, "完成", matched, skipped));
        return new BatchMatchSummary(total, matched, skipped, provider.ProviderName);
    }

    public async Task<BatchMatchPreviewResult> PreviewBatchMatchAsync(
        IList<GameEntry> entries,
        bool matchInfo,
        bool matchCover,
        string? preferredProvider = "Auto",
        IProgress<BatchMatchPreviewProgress>? progress = null,
        CancellationToken ct = default)
    {
        var provider = _coordinator.ResolveProvider(preferredProvider);
        int total = entries.Count;
        int completed = 0;
        int matched = 0;
        int unchanged = 0;
        int skipped = 0;
        bool wasCanceled = false;
        var proposals = new List<BatchMatchProposal>();
        var listLock = new object();

        using var semaphore = new SemaphoreSlim(4);
        var tasks = entries.Select(async entry =>
        {
            try
            {
                await semaphore.WaitAsync(ct);
            }
            catch (OperationCanceledException)
            {
                wasCanceled = true;
                return;
            }

            try
            {
                if (ct.IsCancellationRequested)
                {
                    wasCanceled = true;
                    return;
                }

                var (found, proposal) = await PreviewSingleAsync(entry, provider, matchInfo, matchCover, ct);
                if (!found)
                {
                    Interlocked.Increment(ref skipped);
                }
                else if (proposal is null)
                {
                    Interlocked.Increment(ref unchanged);
                }
                else
                {
                    lock (listLock)
                        proposals.Add(proposal);
                    Interlocked.Increment(ref matched);
                }

                var done = Interlocked.Increment(ref completed);
                progress?.Report(new BatchMatchPreviewProgress(
                    done,
                    total,
                    entry.Title,
                    Volatile.Read(ref matched),
                    Volatile.Read(ref unchanged),
                    Volatile.Read(ref skipped),
                    proposal));
            }
            catch (OperationCanceledException)
            {
                wasCanceled = true;
            }
            catch
            {
                Interlocked.Increment(ref skipped);
                var done = Interlocked.Increment(ref completed);
                progress?.Report(new BatchMatchPreviewProgress(
                    done,
                    total,
                    entry.Title,
                    Volatile.Read(ref matched),
                    Volatile.Read(ref unchanged),
                    Volatile.Read(ref skipped),
                    null));
            }
            finally
            {
                semaphore.Release();
            }
        }).ToList();

        await Task.WhenAll(tasks);

        return new BatchMatchPreviewResult(
            Volatile.Read(ref completed),
            total,
            Volatile.Read(ref matched),
            Volatile.Read(ref unchanged),
            Volatile.Read(ref skipped),
            wasCanceled || ct.IsCancellationRequested,
            provider.ProviderName,
            proposals);
    }

    private async Task<(bool Found, BatchMatchProposal? Proposal)> PreviewSingleAsync(
        GameEntry original,
        IGameMetadataProvider activeProvider,
        bool matchInfo,
        bool matchCover,
        CancellationToken ct)
    {
        var steamProvider = _coordinator.Providers.FirstOrDefault(p => p.ProviderName == "Steam");

        var englishQueries = BuildEnglishQueries(original.EnglishTitle);
        var (best, bestScore) = await SearchBestCandidateAsync(activeProvider, original, englishQueries, ct);

        if (best is null || bestScore < 0.80)
        {
            var resolvedOfficialEnglish = await TryResolveOfficialEnglishTitleAsync(original, activeProvider, steamProvider, ct);
            if (!string.IsNullOrWhiteSpace(resolvedOfficialEnglish) &&
                !englishQueries.Contains(resolvedOfficialEnglish, StringComparer.OrdinalIgnoreCase))
            {
                var (reBest, reScore) = await SearchBestCandidateAsync(
                    activeProvider, original, new[] { resolvedOfficialEnglish }, ct);

                if (reBest is not null && reScore > bestScore)
                {
                    best = reBest;
                    bestScore = reScore;
                }
            }
        }

        if ((best is null || bestScore < 0.72) && !string.IsNullOrWhiteSpace(original.Title))
        {
            var (cnBest, cnScore) = await SearchBestCandidateAsync(activeProvider, original, new[] { original.Title.Trim() }, ct);
            if (cnBest is not null && cnScore > bestScore)
            {
                best = cnBest;
                bestScore = cnScore;
            }
        }

        if ((best is null || bestScore < 0.55) && steamProvider is not null && steamProvider.ProviderName != activeProvider.ProviderName)
        {
            var fallbackQueries = englishQueries.Count > 0 ? englishQueries : new List<string> { original.Title.Trim() };
            var (stBest, stScore) = await SearchBestCandidateAsync(steamProvider, original, fallbackQueries, ct);
            if (stBest is not null && stScore >= 0.60)
            {
                best = stBest;
                bestScore = stScore;
            }
        }

        if (best is null || bestScore < 0.52)
            return (false, null);

        if (best.Source == "Bangumi" && activeProvider is BangumiMetadataProvider bgm)
        {
            await bgm.EnrichOriginalVersionAsync(best, ct);
        }
        else if (best.Source == "Steam" && steamProvider is not null)
        {
            var detailed = await steamProvider.GetDetailsAsync(best.ExternalId, ct);
            if (detailed is not null) best = detailed;
        }
        else if (best.Source == "RAWG")
        {
            var detailed = await activeProvider.GetDetailsAsync(best.ExternalId, ct);
            if (detailed is not null) best = detailed;
        }

        var simulated = CloneForPreview(original);
        ApplyMatch(simulated, best);

        var infoDiffs = matchInfo ? BuildInfoDiffLines(original, simulated) : new List<string>();
        bool hasInfoDiff = infoDiffs.Count > 0;

        string suggestedCoverUrl = string.Empty;
        bool hasCoverDiff = false;
        if (matchCover)
        {
            var resolvedCover = await ResolvePlatformCoverUrlAsync(matchInfo ? simulated : original, best.CoverUrl, ct);
            if (!string.IsNullOrWhiteSpace(resolvedCover) &&
                (!string.Equals(resolvedCover, original.CoverUrl, StringComparison.OrdinalIgnoreCase) ||
                 string.IsNullOrWhiteSpace(original.LocalCoverPath)))
            {
                suggestedCoverUrl = resolvedCover;
                hasCoverDiff = true;
            }
        }

        if (!hasInfoDiff && !hasCoverDiff)
            return (true, null);

        var diffLines = new List<string>(infoDiffs);
        if (hasCoverDiff && diffLines.Count == 0)
            diffLines.Add("将更新为匹配到的对应平台高清封面");

        var currentCover = !string.IsNullOrWhiteSpace(original.LocalCoverPath)
            ? original.LocalCoverPath
            : original.CoverUrl;

        var proposal = new BatchMatchProposal
        {
            GameId = original.Id,
            OriginalEntry = original,
            MatchedResult = best,
            ProviderName = best.Source,
            ApplyInfo = hasInfoDiff,
            ApplyCover = hasCoverDiff,
            CurrentCoverPath = currentCover,
            SuggestedCoverUrl = suggestedCoverUrl,
            DiffSummary = string.Join("\n", diffLines)
        };

        return (true, proposal);
    }

    public static List<string> BuildInfoDiffLines(GameEntry before, GameEntry after)
    {
        var lines = new List<string>();
        AddDiff(lines, "游戏名", before.Title, after.Title);
        AddDiff(lines, "英文原名", before.EnglishTitle, after.EnglishTitle);
        AddDiff(lines, "游玩版本", before.PlayedVersionTitle, after.PlayedVersionTitle);
        AddDiff(lines, "游玩年份", before.PlayedVersionYear?.ToString(), after.PlayedVersionYear?.ToString());
        AddDiff(lines, "原版名称", before.OriginalTitle, after.OriginalTitle);
        AddDiff(lines, "首发平台", before.OriginalPlatforms, after.OriginalPlatforms);
        AddDiff(lines, "首发年份", before.OriginalReleaseYear?.ToString(), after.OriginalReleaseYear?.ToString());
        return lines;
    }

    private static void AddDiff(List<string> lines, string label, string? oldVal, string? newVal)
    {
        var o = (oldVal ?? string.Empty).Trim();
        var n = (newVal ?? string.Empty).Trim();
        if (string.Equals(o, n, StringComparison.Ordinal)) return;
        lines.Add($"{label}：{(string.IsNullOrEmpty(o) ? "（空）" : o)} → {(string.IsNullOrEmpty(n) ? "（空）" : n)}");
    }

    private static GameEntry CloneForPreview(GameEntry src) => new()
    {
        Id = src.Id,
        ListId = src.ListId,
        Title = src.Title,
        EnglishTitle = src.EnglishTitle,
        PlayedVersionTitle = src.PlayedVersionTitle,
        PlayedVersionYear = src.PlayedVersionYear,
        PlayedPlatforms = src.PlayedPlatforms,
        OriginalTitle = src.OriginalTitle,
        OriginalPlatforms = src.OriginalPlatforms,
        OriginalReleaseYear = src.OriginalReleaseYear,
        Notes = src.Notes,
        CoverUrl = src.CoverUrl,
        LocalCoverPath = src.LocalCoverPath,
        ExternalSource = src.ExternalSource,
        ExternalId = src.ExternalId
    };

    private async Task<(ExternalGameSearchResult? Best, double BestScore)> SearchBestCandidateAsync(
        IGameMetadataProvider provider,
        GameEntry entry,
        IEnumerable<string> queries,
        CancellationToken ct)
    {
        ExternalGameSearchResult? best = null;
        double bestScore = 0;
        var rankedPool = new List<(ExternalGameSearchResult Candidate, double Score)>();

        foreach (var q in queries)
        {
            if (string.IsNullOrWhiteSpace(q)) continue;
            ct.ThrowIfCancellationRequested();

            IReadOnlyList<ExternalGameSearchResult> results;
            try
            {
                results = await provider.SearchAsync(q, limit: 20, ct);
            }
            catch
            {
                continue;
            }

            foreach (var candidate in results)
            {
                var sim = ComputeSimilarity(entry, q, candidate);
                if (sim >= 0.45 && rankedPool.All(x => x.Candidate.ExternalId != candidate.ExternalId))
                    rankedPool.Add((candidate, sim));

                if (sim > bestScore)
                {
                    bestScore = sim;
                    best = candidate;
                }
            }

            if (bestScore >= 1.65)
                break;
        }

        // Optional AI-assisted candidate disambiguation when enabled in Settings
        if (_aiAuditService is not null &&
            _aiAuditService.IsConfigured &&
            _settingsAccessor?.Invoke().UseAiForMatching == true &&
            rankedPool.Count >= 2)
        {
            var topCandidates = rankedPool
                .OrderByDescending(x => x.Score)
                .Take(8)
                .Select(x => x.Candidate)
                .ToList();

            var aiPickIndex = await _aiAuditService.PickBestCandidateWithAiAsync(entry, topCandidates, ct);
            if (aiPickIndex.HasValue && aiPickIndex.Value >= 0 && aiPickIndex.Value < topCandidates.Count)
            {
                best = topCandidates[aiPickIndex.Value];
                bestScore = Math.Max(bestScore, 1.30);
            }
        }

        return (best, bestScore);
    }

    private static async Task<string?> TryResolveOfficialEnglishTitleAsync(
        GameEntry entry,
        IGameMetadataProvider primaryProvider,
        IGameMetadataProvider? steamProvider,
        CancellationToken ct)
    {
        if (steamProvider is not null)
        {
            var probeQueries = new List<string>();
            if (!string.IsNullOrWhiteSpace(entry.EnglishTitle))
                probeQueries.AddRange(BuildEnglishQueries(entry.EnglishTitle).Take(2));
            if (!string.IsNullOrWhiteSpace(entry.Title))
                probeQueries.Add(entry.Title.Trim());

            foreach (var q in probeQueries)
            {
                try
                {
                    var steamResults = await steamProvider.SearchAsync(q, limit: 5, ct);
                    var top = steamResults
                        .Select(r => new { Result = r, Score = ComputeSimilarity(entry, q, r) })
                        .OrderByDescending(x => x.Score)
                        .FirstOrDefault();

                    if (top is not null && top.Score >= 0.55)
                    {
                        var details = await steamProvider.GetDetailsAsync(top.Result.ExternalId, ct);
                        if (!string.IsNullOrWhiteSpace(details?.EnglishTitle) &&
                            BangumiMetadataProvider.LooksLikeEnglishTitle(details.EnglishTitle))
                        {
                            return details.EnglishTitle.Trim();
                        }
                    }
                }
                catch
                {
                    // Ignore probe errors
                }
            }
        }

        if (primaryProvider.ProviderName == "Bangumi" && !string.IsNullOrWhiteSpace(entry.Title))
        {
            try
            {
                var cnResults = await primaryProvider.SearchAsync(entry.Title.Trim(), limit: 5, ct);
                var top = cnResults
                    .Select(r => new { Result = r, Score = ComputeSimilarity(entry, entry.Title.Trim(), r) })
                    .OrderByDescending(x => x.Score)
                    .FirstOrDefault();

                if (top is not null && top.Score >= 0.65 &&
                    BangumiMetadataProvider.LooksLikeEnglishTitle(top.Result.EnglishTitle))
                {
                    return top.Result.EnglishTitle.Trim();
                }
            }
            catch
            {
                // Ignore
            }
        }

        return null;
    }

    public static List<string> BuildEnglishQueries(string? rawEnglishTitle)
    {
        var queries = new List<string>();
        if (string.IsNullOrWhiteSpace(rawEnglishTitle))
            return queries;

        void AddIfNew(string? s)
        {
            if (string.IsNullOrWhiteSpace(s)) return;
            var trimmed = s.Trim(' ', '-', '—', '–', ':', '/');
            if (trimmed.Length >= 2 && !queries.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
                queries.Add(trimmed);
        }

        var raw = rawEnglishTitle.Trim();
        var isCollectionWrapper = raw.StartsWith('[') || raw.Contains('—');
        var cleaned = LeadingBracketRegex().Replace(raw, string.Empty).Trim();

        if (cleaned.Contains('—'))
            cleaned = cleaned.Split('—').Last().Trim();

        if (cleaned.Contains('/'))
        {
            foreach (var part in cleaned.Split('/', StringSplitOptions.RemoveEmptyEntries))
                AddIfNew(part);
        }
        else
        {
            AddIfNew(cleaned);
        }

        var withoutEdition = EditionSuffixRegex().Replace(cleaned, string.Empty).Trim();
        if (!string.Equals(withoutEdition, cleaned, StringComparison.OrdinalIgnoreCase))
            AddIfNew(withoutEdition);

        // Greek letter Σ -> Sigma fallback (e.g. "NINJA GAIDEN Σ" -> "NINJA GAIDEN Sigma")
        if (cleaned.Contains('Σ'))
            AddIfNew(cleaned.Replace("Σ", "Sigma"));

        // Only include raw if it wasn't a "[Master Collection] SubGame" wrapper
        if (!isCollectionWrapper)
            AddIfNew(raw);

        return queries;
    }

    public static List<string> BuildCandidateQueries(GameEntry entry)
    {
        var queries = BuildEnglishQueries(entry.EnglishTitle);
        if (!string.IsNullOrWhiteSpace(entry.Title) &&
            !queries.Contains(entry.Title.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            queries.Add(entry.Title.Trim());
        }
        return queries;
    }

    public static double ComputeSimilarity(GameEntry entry, string query, ExternalGameSearchResult candidate)
    {
        var normQuery = NormalizeForCompare(query);
        var normEn = NormalizeForCompare(candidate.EnglishTitle);
        var normTitle = NormalizeForCompare(candidate.Title);
        var normEntryTitle = NormalizeForCompare(entry.Title);

        double titleScore = Math.Max(
            TokenDiceSimilarity(normQuery, normEn),
            TokenDiceSimilarity(normQuery, normTitle));

        bool exactMatch = normQuery == normEn || normQuery == normTitle;

        foreach (var alias in candidate.AlternativeNames)
        {
            var normAlias = NormalizeForCompare(alias);
            if (string.IsNullOrEmpty(normAlias)) continue;
            var aliasSim = TokenDiceSimilarity(normQuery, normAlias);
            if (aliasSim > titleScore) titleScore = aliasSim;
            if (normQuery == normAlias)
            {
                titleScore = 1.0;
                exactMatch = true;
            }
        }

        if (!string.IsNullOrEmpty(normEntryTitle))
        {
            var cnSim = TokenDiceSimilarity(normEntryTitle, normTitle);
            if (cnSim > titleScore) titleScore = cnSim;
            if (normEntryTitle == normTitle)
            {
                titleScore = 1.0;
                exactMatch = true;
            }
        }

        if (exactMatch)
            titleScore = 1.0;

        if (titleScore < 0.40)
            return titleScore;

        double score = titleScore;

        // Exact title match bonus ensures e.g. "God of War" beats "God of War Ragnarök"
        if (exactMatch)
            score += 0.25;

        // 0. Installment / Sequel number guard (prevents GTA V matching GTA VI, DMC 5 matching DMC 1/3, RE0 matching RE1, Xenoblade X matching 2, Cold Steel II matching Trails in the Sky!)
        bool installmentMismatch = HasInstallmentMismatch(entry, query, candidate);
        if (installmentMismatch)
            score -= 0.75;

        // 1. Played-version platform strongly outweighs Original platform, with backward-compatibility
        var playedPlatforms = ExtractNormalizedPlatforms(entry.PlayedPlatforms)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var compatPlayedPlatforms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pf in playedPlatforms)
        {
            if (BackwardCompatibleMap.TryGetValue(pf, out var compat))
            {
                foreach (var c in compat) compatPlayedPlatforms.Add(c);
            }
        }

        var originPlatforms = ExtractNormalizedPlatforms(entry.OriginalPlatforms)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var candidatePlatforms = candidate.Platforms
            .Concat(candidate.OriginalPlatforms)
            .Select(p => Core.Services.PlatformNormalizer.Normalize(p))
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if ((playedPlatforms.Count > 0 || originPlatforms.Count > 0) && candidatePlatforms.Count > 0)
        {
            if (playedPlatforms.Any(ep => candidatePlatforms.Contains(ep)))
                score += 0.26;
            else if (compatPlayedPlatforms.Any(cp => candidatePlatforms.Contains(cp)))
                score += 0.20;
            else if (originPlatforms.Any(op => candidatePlatforms.Contains(op)))
                score += 0.04;
            else
                score -= 0.30;
        }

        // 2. PlayedVersionYear strongly outweighs OriginalReleaseYear (only full weight if no installment mismatch!)
        if (candidate.ReleaseYear.HasValue && !installmentMismatch)
        {
            int cy = candidate.ReleaseYear.Value;
            if (entry.PlayedVersionYear.HasValue)
            {
                int diffPlayed = Math.Abs(cy - entry.PlayedVersionYear.Value);
                if (diffPlayed == 0)
                    score += titleScore >= 0.78 ? 0.38 : 0.16;
                else if (diffPlayed == 1)
                    score += titleScore >= 0.78 ? 0.18 : 0.08;
                else if (diffPlayed == 2 && candidate.Title.Contains("Remaster", StringComparison.OrdinalIgnoreCase))
                    score += 0.14;
                else if (entry.OriginalReleaseYear.HasValue && Math.Abs(cy - entry.OriginalReleaseYear.Value) == 0)
                    score += 0.12;
                else if (diffPlayed >= 4)
                    score -= 0.14;
            }
            else if (entry.OriginalReleaseYear.HasValue)
            {
                int diffOrig = Math.Abs(cy - entry.OriginalReleaseYear.Value);
                if (diffOrig == 0) score += 0.22;
                else if (diffOrig == 1) score += 0.10;
            }
        }

        // 3. Penalize bootleg/demake/NES-port/soundtrack entries unless user's entry mentions them
        var combinedCandidateName = $"{candidate.Title} {candidate.EnglishTitle}";
        var combinedEntryName = $"{entry.Title} {entry.EnglishTitle} {entry.PlayedPlatforms} {entry.OriginalPlatforms}";
        if (NonOfficialEditionRegex().IsMatch(combinedCandidateName) && !NonOfficialEditionRegex().IsMatch(combinedEntryName))
            score -= 0.45;

        // 4. Penalize spinoffs/DLCs/collections/SP versions unless user's entry explicitly mentions them
        if (SpinoffOrDlcRegex().IsMatch(combinedCandidateName) && !SpinoffOrDlcRegex().IsMatch(query) && !SpinoffOrDlcRegex().IsMatch(entry.Title))
            score -= 0.35;

        // 5. Popularity tie-breaker
        if (candidate.Popularity > 0 && !installmentMismatch)
            score += Math.Min(0.10, Math.Log10(1 + candidate.Popularity) * 0.025);

        return score;
    }

    public static bool HasInstallmentMismatch(GameEntry entry, string query, ExternalGameSearchResult candidate)
    {
        var expected = ExtractInstallmentNumbers(query);

        var candEnNums = ExtractInstallmentNumbers(candidate.EnglishTitle);
        var candCnNums = ExtractInstallmentNumbers(candidate.Title);
        var candNums = candEnNums.Count > 0 ? candEnNums : candCnNums;

        // Also catch attached trailing "X" like "XenobladeX"
        if (Regex.IsMatch(candidate.EnglishTitle ?? "", @"[a-z]X\b"))
            candNums.Add("10");
        if (Regex.IsMatch(query ?? "", @"[a-z]X\b"))
            expected.Add("10");

        if (expected.Count == 0 && candNums.Count == 0)
            return false;

        // If candidate has a numbered sequel (e.g. "5", "2", "0", "X") while entry has none (e.g. "God of War", "Resident Evil HD Remaster", "Devil May Cry", "Trails in the Sky"):
        // Exception: "1" / "FC" is equivalent to unnumbered first installment!
        var expectedNonFirst = expected.Where(n => n != "1").ToHashSet();
        var candNonFirst = candNums.Where(n => n != "1").ToHashSet();

        if (expectedNonFirst.Count == 0 && candNonFirst.Count == 0)
            return false;

        // If expected specifies a sequel number (e.g. "6", "3", "2") and candidate doesn't contain it -> mismatch!
        if (expectedNonFirst.Count > 0 && !expectedNonFirst.Overlaps(candNonFirst))
            return true;

        // If candidate specifies a sequel number (e.g. "5", "0", "2", "10"/"X") and expected has none (it's the 1st/unnumbered game) -> mismatch!
        if (expectedNonFirst.Count == 0 && candNonFirst.Count > 0)
            return true;

        return false;
    }

    private static HashSet<string> ExtractInstallmentNumbers(string? text)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(text)) return set;

        // Strip known edition phrases so "Switch 2 Edition", "HD-2D", "ver.1.224..." don't pollute installment numbers
        var cleaned = EditionSuffixRegex().Replace(text, " ");
        cleaned = Regex.Replace(cleaned, @"(?i)\b(ver\.\d[\d.]*|hd-2d|19\d{2}|20\d{2}|360|3ds|ps[1-5]|ns2)\b", " ");

        foreach (Match m in InstallmentTokenRegex().Matches(cleaned))
        {
            if (NormalizedInstallments.TryGetValue(m.Value, out var norm))
                set.Add(norm);
        }

        // Also match digits directly attached to letters like "Persona3" or "MetalGear2"
        foreach (Match m in Regex.Matches(cleaned, @"(?<=[a-zA-Z])([0-9]+)\b"))
        {
            if (NormalizedInstallments.TryGetValue(m.Groups[1].Value, out var norm))
                set.Add(norm);
        }

        // Also detect trailing digits attached to CJK characters like "鬼泣1HD", "战神4", "空之轨迹FC", "最终幻想15", "异度之刃2"
        var withoutHd = Regex.Replace(cleaned.Trim(), @"(?i)(hd|re|remake|remastered|og|sp)$", "").Trim();
        var trailing = TrailingCjkNumberRegex().Match(withoutHd);
        if (trailing.Success)
        {
            var token = trailing.Groups["num"].Success ? trailing.Groups["num"].Value
                      : trailing.Groups["cn"].Success ? trailing.Groups["cn"].Value
                      : trailing.Groups["sub1"].Value;
            if (NormalizedInstallments.TryGetValue(token, out var norm))
                set.Add(norm);
        }

        return set;
    }

    private static IEnumerable<string> ExtractNormalizedPlatforms(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) yield break;
        foreach (var part in raw.Split(new[] { '&', '/', ',', '，', '、', ' ' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var norm = Core.Services.PlatformNormalizer.Normalize(part.Trim());
            if (!string.IsNullOrWhiteSpace(norm))
                yield return norm;
        }
    }

    public static void ApplyMatch(GameEntry entry, ExternalGameSearchResult match)
    {
        var previousEnglish = entry.EnglishTitle;

        if (!string.IsNullOrWhiteSpace(match.Title))
            entry.Title = match.Title.Trim();
        else if (!string.IsNullOrWhiteSpace(match.EnglishTitle))
            entry.Title = match.EnglishTitle.Trim();

        // Pick best official English title: if one of the official aliases directly matches the previous English title, prefer it
        var matchedOfficialAlias = match.AlternativeNames.FirstOrDefault(a =>
            BangumiMetadataProvider.LooksLikeEnglishTitle(a) &&
            !string.IsNullOrWhiteSpace(previousEnglish) &&
            NormalizeForCompare(a) == NormalizeForCompare(previousEnglish));

        var resolvedEnglish = !string.IsNullOrWhiteSpace(matchedOfficialAlias)
            ? matchedOfficialAlias.Trim()
            : (!string.IsNullOrWhiteSpace(match.EnglishTitle) ? VideoGameDisambigRegex().Replace(match.EnglishTitle, string.Empty).Trim() : entry.EnglishTitle);

        if (!string.IsNullOrWhiteSpace(resolvedEnglish))
            entry.EnglishTitle = resolvedEnglish;

        // PlayedVersionTitle: strictly the pure official name, NEVER append extra Chinese or parenthetical text
        if (!string.IsNullOrWhiteSpace(resolvedEnglish))
            entry.PlayedVersionTitle = resolvedEnglish;

        if (match.ReleaseYear.HasValue && !entry.PlayedVersionYear.HasValue)
            entry.PlayedVersionYear = match.ReleaseYear.Value;

        if (!string.IsNullOrWhiteSpace(match.OriginalTitle))
            entry.OriginalTitle = match.OriginalTitle.Trim();

        if (match.OriginalReleaseYear.HasValue && !entry.OriginalReleaseYear.HasValue)
            entry.OriginalReleaseYear = match.OriginalReleaseYear.Value;

        if (match.OriginalPlatforms.Count > 0 && string.IsNullOrWhiteSpace(entry.OriginalPlatforms))
            entry.OriginalPlatforms = match.OriginalPlatformsDisplay;

        if (!string.IsNullOrWhiteSpace(match.CoverUrl))
            entry.CoverUrl = match.CoverUrl;

        entry.ExternalSource = match.Source;
        entry.ExternalId = match.ExternalId;
    }

    private static string NormalizeForCompare(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var stripped = VideoGameDisambigRegex().Replace(text, string.Empty);
        return NonAlnumCjkRegex().Replace(stripped.ToLowerInvariant(), " ").Trim();
    }

    private static double TokenDiceSimilarity(string a, string b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return 0;
        if (a == b) return 1.0;

        var tokensA = a.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        var tokensB = b.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        if (tokensA.Count == 0 || tokensB.Count == 0) return 0;

        int overlap = tokensA.Count(t => tokensB.Contains(t));
        double tokenScore = 2.0 * overlap / (tokensA.Count + tokensB.Count);

        var compactA = a.Replace(" ", "");
        var compactB = b.Replace(" ", "");
        if (compactA.Contains(compactB) || compactB.Contains(compactA))
        {
            double ratio = (double)Math.Min(compactA.Length, compactB.Length) / Math.Max(compactA.Length, compactB.Length);
            return Math.Max(tokenScore, 0.5 + 0.5 * ratio);
        }

        return tokenScore;
    }
}
