using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using GameScore.Core.Models;
using GameScore.Core.Services;

namespace GameScore.Infrastructure.Services;

public sealed class SteamLibraryGame
{
    public string AppId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string ChineseName { get; set; } = string.Empty;
    public string EnglishName { get; set; } = string.Empty;
    public string JapaneseName { get; set; } = string.Empty;
    public int PlaytimeMinutes { get; set; }
    public double PlaytimeHours => Math.Round(PlaytimeMinutes / 60.0, 1);
    public int? AchievementsUnlocked { get; set; }
    public int? AchievementsTotal { get; set; }
    public bool IsFromLocalScan { get; set; }

    public string DisplayTitle =>
        !string.IsNullOrWhiteSpace(ChineseName) ? ChineseName : Name;

    public string BestEnglishTitle =>
        !string.IsNullOrWhiteSpace(EnglishName) ? EnglishName : Name;

    public IEnumerable<string> GetAllOfficialNames()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in new[] { ChineseName, EnglishName, JapaneseName, Name })
        {
            var trimmed = (candidate ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(trimmed) && seen.Add(trimmed))
                yield return trimmed;
        }
    }

    public string VerticalCoverUrl =>
        string.IsNullOrWhiteSpace(AppId)
            ? string.Empty
            : $"https://shared.fastly.steamstatic.com/store_item_assets/steam/apps/{AppId}/library_600x900.jpg";

    public string HeaderCoverUrl =>
        string.IsNullOrWhiteSpace(AppId)
            ? string.Empty
            : $"https://shared.fastly.steamstatic.com/store_item_assets/steam/apps/{AppId}/header.jpg";

    public string PlaytimeDisplay
    {
        get
        {
            if (PlaytimeMinutes <= 0) return "0 小时";
            if (PlaytimeMinutes < 60) return $"{PlaytimeMinutes} 分钟";
            return $"{PlaytimeHours:0.#} 小时";
        }
    }
}

public sealed record SteamFetchResult(
    string ResolvedSteamId,
    List<SteamLibraryGame> Games,
    string SourceSummary);

public sealed record SteamAchievementProgress(
    int Completed,
    int Total,
    string CurrentGame);

public partial class SteamLibraryImportService
{
    private static readonly HashSet<string> ExcludedToolAppIds = new(StringComparer.Ordinal)
    {
        "228980", // Steamworks Common Redistributables
        "1070560", // Steam Linux Runtime
        "1391110", // Steam Linux Runtime - Soldier
        "1628350", // Steam Linux Runtime - Sniper
        "1493710", // Proton Experimental
    };

    private readonly HttpClient _http;

    public SteamLibraryImportService(HttpClient http)
    {
        _http = http;
    }

    public static (string? SteamId64, string? VanityName) ParseSteamIdInput(string? rawInput)
    {
        if (string.IsNullOrWhiteSpace(rawInput))
            return (null, null);

        var trimmed = rawInput.Trim().TrimEnd('/');

        // 17-digit SteamID64
        if (SteamId64Regex().IsMatch(trimmed))
            return (trimmed, null);

        // Profile URL: https://steamcommunity.com/profiles/76561198012345678
        var profileMatch = ProfileUrlRegex().Match(trimmed);
        if (profileMatch.Success)
            return (profileMatch.Groups[1].Value, null);

        // Vanity URL: https://steamcommunity.com/id/myname
        var vanityMatch = VanityUrlRegex().Match(trimmed);
        if (vanityMatch.Success)
            return (null, vanityMatch.Groups[1].Value);

        // Plain custom vanity name
        return (null, trimmed);
    }

    public async Task<string> ResolveSteamIdAsync(string rawInput, string apiKey, CancellationToken ct = default)
    {
        var (steamId64, vanity) = ParseSteamIdInput(rawInput);
        if (!string.IsNullOrEmpty(steamId64))
            return steamId64;

        if (string.IsNullOrWhiteSpace(vanity))
            throw new InvalidOperationException("请输入有效的 SteamID64、自定义 ID 或个人主页链接。");

        var url = $"https://api.steampowered.com/ISteamUser/ResolveVanityURL/v1/?key={Uri.EscapeDataString(apiKey.Trim())}&vanityurl={Uri.EscapeDataString(vanity)}";
        using var resp = await _http.GetAsync(url, ct);

        if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new InvalidOperationException("Steam Web API Key 无效或已被拒绝，请检查 Key 是否填写正确。");

        resp.EnsureSuccessStatusCode();
        var json = await resp.Content.ReadAsStringAsync(ct);

        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.TryGetProperty("response", out var response))
        {
            var success = response.TryGetProperty("success", out var sEl) ? sEl.GetInt32() : 0;
            if (success == 1 && response.TryGetProperty("steamid", out var idEl))
            {
                var resolved = idEl.GetString();
                if (!string.IsNullOrWhiteSpace(resolved))
                    return resolved;
            }
        }

        throw new InvalidOperationException($"未能解析 Steam 自定义主页「{vanity}」，请检查拼写或直接填写 17 位 SteamID64。");
    }

    public async Task<SteamFetchResult> FetchOwnedGamesWebApiAsync(
        string apiKey,
        string steamIdInput,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new InvalidOperationException("请先填写 Steam Web API Key。");

        var steamId64 = await ResolveSteamIdAsync(steamIdInput, apiKey, ct);

        var url = $"https://api.steampowered.com/IPlayerService/GetOwnedGames/v1/" +
                  $"?key={Uri.EscapeDataString(apiKey.Trim())}" +
                  $"&steamid={Uri.EscapeDataString(steamId64)}" +
                  $"&include_appinfo=1&include_played_free_games=1&format=json";

        using var resp = await _http.GetAsync(url, ct);

        if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new InvalidOperationException("Steam Web API Key 无效或无权访问，请检查 Key。");

        resp.EnsureSuccessStatusCode();
        var json = await resp.Content.ReadAsStringAsync(ct);
        var games = ParseOwnedGamesJson(json);

        if (games.Count == 0)
        {
            throw new InvalidOperationException(
                "未读取到任何 Steam 游戏。\n请确认该 Steam 账号的「隐私设置 → 游戏详情」已设为「公开」。");
        }

        return new SteamFetchResult(
            steamId64,
            games,
            $"Steam Web API（ID: {steamId64}，共 {games.Count} 款）");
    }

    public async Task FetchAchievementsForGamesAsync(
        string apiKey,
        string steamId64,
        IReadOnlyList<SteamLibraryGame> games,
        IProgress<SteamAchievementProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey) || string.IsNullOrWhiteSpace(steamId64) || games.Count == 0)
            return;

        var keyEscaped = Uri.EscapeDataString(apiKey.Trim());
        var idEscaped = Uri.EscapeDataString(steamId64.Trim());

        using var gate = new SemaphoreSlim(6);
        int completed = 0;

        var tasks = games.Select(async game =>
        {
            await gate.WaitAsync(ct);
            try
            {
                ct.ThrowIfCancellationRequested();
                var url = $"https://api.steampowered.com/ISteamUserStats/GetPlayerAchievements/v1/" +
                          $"?appid={Uri.EscapeDataString(game.AppId)}&key={keyEscaped}&steamid={idEscaped}";

                try
                {
                    using var resp = await _http.GetAsync(url, ct);
                    if (resp.IsSuccessStatusCode)
                    {
                        var json = await resp.Content.ReadAsStringAsync(ct);
                        var parsed = ParsePlayerAchievementsJson(json);
                        if (parsed.HasValue)
                        {
                            game.AchievementsUnlocked = parsed.Value.Unlocked;
                            game.AchievementsTotal = parsed.Value.Total;
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    // Games without achievements or temporary per-app failures are skipped cleanly
                }

                var done = Interlocked.Increment(ref completed);
                progress?.Report(new SteamAchievementProgress(done, games.Count, game.Name));
            }
            finally
            {
                gate.Release();
            }
        });

        await Task.WhenAll(tasks);
    }

    public static List<SteamLibraryGame> ParseOwnedGamesJson(string json)
    {
        var list = new List<SteamLibraryGame>();
        if (string.IsNullOrWhiteSpace(json)) return list;

        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("response", out var response))
            return list;
        if (!response.TryGetProperty("games", out var gamesEl) || gamesEl.ValueKind != JsonValueKind.Array)
            return list;

        foreach (var item in gamesEl.EnumerateArray())
        {
            var appId = item.TryGetProperty("appid", out var appEl) ? appEl.GetRawText().Trim('"') : string.Empty;
            var name = item.TryGetProperty("name", out var nameEl) ? (nameEl.GetString() ?? string.Empty).Trim() : string.Empty;
            var playtimeMin = item.TryGetProperty("playtime_forever", out var ptEl) && ptEl.TryGetInt32(out var pt) ? pt : 0;

            if (string.IsNullOrWhiteSpace(appId) || string.IsNullOrWhiteSpace(name))
                continue;
            if (IsNonGameTool(appId, name))
                continue;

            list.Add(new SteamLibraryGame
            {
                AppId = appId,
                Name = name,
                PlaytimeMinutes = Math.Max(0, playtimeMin),
                IsFromLocalScan = false
            });
        }

        return list
            .OrderByDescending(g => g.PlaytimeMinutes)
            .ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static (int Unlocked, int Total)? ParsePlayerAchievementsJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;

        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("playerstats", out var stats))
            return null;
        if (!stats.TryGetProperty("success", out var okEl) || okEl.ValueKind != JsonValueKind.True)
            return null;
        if (!stats.TryGetProperty("achievements", out var achEl) || achEl.ValueKind != JsonValueKind.Array)
            return null;

        int total = 0;
        int unlocked = 0;
        foreach (var ach in achEl.EnumerateArray())
        {
            total++;
            if (ach.TryGetProperty("achieved", out var valEl) && valEl.TryGetInt32(out var v) && v == 1)
                unlocked++;
        }

        return total > 0 ? (unlocked, total) : null;
    }

    public Task<SteamFetchResult> ScanLocalSteamGamesAsync(string? steamRootHint = null, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var steamRoot = ResolveSteamRootDirectory(steamRootHint);
            if (string.IsNullOrWhiteSpace(steamRoot) || !Directory.Exists(steamRoot))
                throw new InvalidOperationException("未在本机检测到 Steam 安装目录。你可以改用 Steam Web API 模式读取完整游戏库。");

            var libraryPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { steamRoot };
            var vdfPath = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
            if (File.Exists(vdfPath))
            {
                var content = File.ReadAllText(vdfPath);
                foreach (var dir in ParseLibraryFoldersVdf(content))
                {
                    if (Directory.Exists(dir))
                        libraryPaths.Add(dir);
                }
            }

            // Collect local playtime records from userdata/*/config/localconfig.vdf
            var playtimes = new Dictionary<string, int>(StringComparer.Ordinal);
            var userdataDir = Path.Combine(steamRoot, "userdata");
            if (Directory.Exists(userdataDir))
            {
                foreach (var userDir in Directory.EnumerateDirectories(userdataDir))
                {
                    ct.ThrowIfCancellationRequested();
                    var localConfig = Path.Combine(userDir, "config", "localconfig.vdf");
                    if (!File.Exists(localConfig)) continue;
                    try
                    {
                        var text = File.ReadAllText(localConfig);
                        foreach (var kv in ParseLocalConfigPlaytimes(text))
                        {
                            if (!playtimes.TryGetValue(kv.Key, out var existing) || kv.Value > existing)
                                playtimes[kv.Key] = kv.Value;
                        }
                    }
                    catch
                    {
                        // Ignore unreadable localconfig files
                    }
                }
            }

            var byAppId = new Dictionary<string, SteamLibraryGame>(StringComparer.Ordinal);
            foreach (var libDir in libraryPaths)
            {
                ct.ThrowIfCancellationRequested();
                var steamAppsDir = Path.Combine(libDir, "steamapps");
                if (!Directory.Exists(steamAppsDir)) continue;

                foreach (var acfFile in Directory.EnumerateFiles(steamAppsDir, "appmanifest_*.acf"))
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        var parsed = ParseAppManifest(File.ReadAllText(acfFile));
                        if (parsed is null) continue;
                        var (appId, name) = parsed.Value;
                        if (IsNonGameTool(appId, name)) continue;

                        if (!byAppId.ContainsKey(appId))
                        {
                            byAppId[appId] = new SteamLibraryGame
                            {
                                AppId = appId,
                                Name = name,
                                PlaytimeMinutes = playtimes.GetValueOrDefault(appId, 0),
                                IsFromLocalScan = true
                            };
                        }
                    }
                    catch
                    {
                        // Ignore malformed manifest
                    }
                }
            }

            var games = byAppId.Values
                .OrderByDescending(g => g.PlaytimeMinutes)
                .ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (games.Count == 0)
                throw new InvalidOperationException($"已在 {steamRoot} 找到 Steam，但未发现已安装的游戏（appmanifest_*.acf）。");

            return new SteamFetchResult(
                string.Empty,
                games,
                $"本机 Steam 扫描（{libraryPaths.Count} 个库目录，共 {games.Count} 款已安装游戏）");
        }, ct);
    }

    public static List<string> ParseLibraryFoldersVdf(string content)
    {
        var dirs = new List<string>();
        if (string.IsNullOrWhiteSpace(content)) return dirs;

        foreach (Match m in LibraryPathRegex().Matches(content))
        {
            var raw = m.Groups[1].Value.Replace(@"\\", @"\").Trim();
            if (!string.IsNullOrWhiteSpace(raw))
                dirs.Add(raw);
        }
        return dirs;
    }

    public static (string AppId, string Name)? ParseAppManifest(string content)
    {
        if (string.IsNullOrWhiteSpace(content)) return null;

        var appMatch = AcfAppIdRegex().Match(content);
        var nameMatch = AcfNameRegex().Match(content);
        if (!appMatch.Success || !nameMatch.Success)
            return null;

        var appId = appMatch.Groups[1].Value.Trim();
        var name = nameMatch.Groups[1].Value.Trim();
        if (string.IsNullOrWhiteSpace(appId) || string.IsNullOrWhiteSpace(name))
            return null;

        return (appId, name);
    }

    public static Dictionary<string, int> ParseLocalConfigPlaytimes(string content)
    {
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(content)) return result;

        // Locate "Software" -> "Valve" -> "Steam" -> "apps" section and scan per-app Playtime entries
        var appsIdx = content.IndexOf("\"apps\"", StringComparison.OrdinalIgnoreCase);
        if (appsIdx < 0) return result;

        var slice = content[appsIdx..];
        var lines = slice.Split('\n');
        string? currentAppId = null;
        int depth = 0;
        bool insideApps = false;

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (line == "{")
            {
                depth++;
                if (depth == 1) insideApps = true;
                continue;
            }
            if (line == "}")
            {
                depth--;
                if (depth == 1) currentAppId = null;
                if (insideApps && depth <= 0) break;
                continue;
            }

            if (!insideApps) continue;

            if (depth == 1)
            {
                var idMatch = SingleQuotedIdRegex().Match(line);
                if (idMatch.Success)
                    currentAppId = idMatch.Groups[1].Value;
            }
            else if (depth == 2 && currentAppId is not null)
            {
                var ptMatch = PlaytimeKvRegex().Match(line);
                if (ptMatch.Success && int.TryParse(ptMatch.Groups[1].Value, out var minutes) && minutes >= 0)
                {
                    if (!result.TryGetValue(currentAppId, out var prev) || minutes > prev)
                        result[currentAppId] = minutes;
                }
            }
        }

        return result;
    }

    public async Task EnrichLocalizedNamesAsync(
        IReadOnlyList<SteamLibraryGame> games,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        if (games.Count == 0) return;

        var numericGames = games
            .Where(g => int.TryParse(g.AppId, out _))
            .ToList();
        if (numericGames.Count == 0) return;

        var byId = numericGames.ToDictionary(g => g.AppId, StringComparer.Ordinal);
        const int batchSize = 80;
        var batches = new List<List<int>>();
        for (int i = 0; i < numericGames.Count; i += batchSize)
        {
            batches.Add(numericGames
                .Skip(i)
                .Take(batchSize)
                .Select(g => int.Parse(g.AppId))
                .ToList());
        }

        using var gate = new SemaphoreSlim(3);
        int finishedBatches = 0;

        var tasks = batches.Select(async appIds =>
        {
            await gate.WaitAsync(ct);
            try
            {
                ct.ThrowIfCancellationRequested();

                var cnTask = FetchStoreBrowseLanguageBatchAsync(appIds, "schinese", "CN", ct);
                var enTask = FetchStoreBrowseLanguageBatchAsync(appIds, "english", "US", ct);
                var jpTask = FetchStoreBrowseLanguageBatchAsync(appIds, "japanese", "JP", ct);

                await Task.WhenAll(cnTask, enTask, jpTask);

                foreach (var kv in cnTask.Result)
                {
                    if (byId.TryGetValue(kv.Key, out var game))
                        game.ChineseName = kv.Value;
                }
                foreach (var kv in enTask.Result)
                {
                    if (byId.TryGetValue(kv.Key, out var game))
                        game.EnglishName = kv.Value;
                }
                foreach (var kv in jpTask.Result)
                {
                    if (byId.TryGetValue(kv.Key, out var game))
                        game.JapaneseName = kv.Value;
                }

                var done = Interlocked.Increment(ref finishedBatches);
                progress?.Report($"正在同步官方中/英/日文名称 ({done}/{batches.Count})...");
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // Non-fatal: fallback to offline canonical matching
            }
            finally
            {
                gate.Release();
            }
        });

        await Task.WhenAll(tasks);
    }

    private async Task<Dictionary<string, string>> FetchStoreBrowseLanguageBatchAsync(
        IReadOnlyList<int> appIds,
        string language,
        string countryCode,
        CancellationToken ct)
    {
        try
        {
            var idsJson = string.Join(",", appIds.Select(id => $"{{\"appid\":{id}}}"));
            var payload = $"{{\"ids\":[{idsJson}],\"context\":{{\"language\":\"{language}\",\"country_code\":\"{countryCode}\"}},\"data_request\":{{\"include_basic_info\":false}}}}";
            var url = $"https://api.steampowered.com/IStoreBrowseService/GetItems/v1/?input_json={Uri.EscapeDataString(payload)}";

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(10));

            using var resp = await _http.GetAsync(url, timeoutCts.Token);
            if (!resp.IsSuccessStatusCode)
                return new Dictionary<string, string>();

            var json = await resp.Content.ReadAsStringAsync(timeoutCts.Token);
            return ParseStoreBrowseNamesJson(json);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return new Dictionary<string, string>();
        }
    }

    public static Dictionary<string, string> ParseStoreBrowseNamesJson(string json)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(json)) return result;

        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("response", out var response))
            return result;
        if (!response.TryGetProperty("store_items", out var itemsEl) || itemsEl.ValueKind != JsonValueKind.Array)
            return result;

        foreach (var item in itemsEl.EnumerateArray())
        {
            var appId = item.TryGetProperty("appid", out var idEl) ? idEl.GetRawText().Trim('"') : string.Empty;
            var name = item.TryGetProperty("name", out var nameEl) ? (nameEl.GetString() ?? string.Empty).Trim() : string.Empty;
            if (!string.IsNullOrWhiteSpace(appId) && !string.IsNullOrWhiteSpace(name))
                result[appId] = name;
        }

        return result;
    }

    public static GameEntry? FindExistingMatch(SteamLibraryGame steamGame, IReadOnlyList<GameEntry> existingGames)
    {
        if (existingGames.Count == 0) return null;

        // 1. Exact permanent Steam AppId match (either dedicated SteamAppId or Steam ExternalId)
        if (!string.IsNullOrWhiteSpace(steamGame.AppId))
        {
            var byId = existingGames.FirstOrDefault(g =>
                string.Equals(g.SteamAppId, steamGame.AppId, StringComparison.Ordinal) ||
                (string.Equals(g.ExternalSource, "Steam", StringComparison.OrdinalIgnoreCase) &&
                 string.Equals(g.ExternalId, steamGame.AppId, StringComparison.Ordinal)));
            if (byId is not null) return byId;
        }

        var steamNames = steamGame.GetAllOfficialNames().ToList();
        if (steamNames.Count == 0) return null;

        var steamProfiles = steamNames.Select(BuildTitleMatchProfile).Where(p => p.ExactKey.Length > 0).ToList();
        if (steamProfiles.Count == 0) return null;

        GameEntry? bestMatch = null;
        int bestTier = 0;

        foreach (var entry in existingGames)
        {
            var entryProfiles = GetEntryTitleProfiles(entry);
            if (entryProfiles.Count == 0) continue;

            int tier = ComputeBestMatchTier(steamProfiles, entryProfiles);
            if (tier > bestTier)
            {
                bestTier = tier;
                bestMatch = entry;
                if (bestTier >= 100) break;
            }
        }

        return bestMatch;
    }

    private sealed record TitleMatchProfile(
        string ExactKey,
        string CanonicalKey,
        string BaseKey,
        string InstallmentSignature,
        string DistinctWorkSignature);

    private static List<TitleMatchProfile> GetEntryTitleProfiles(GameEntry g)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<TitleMatchProfile>(4);
        foreach (var raw in new[] { g.Title, g.EnglishTitle, g.PlayedVersionTitle, g.OriginalTitle })
        {
            var trimmed = (raw ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(trimmed) || !seen.Add(trimmed)) continue;
            var profile = BuildTitleMatchProfile(trimmed);
            if (profile.ExactKey.Length > 0)
                list.Add(profile);
        }
        return list;
    }

    private static int ComputeBestMatchTier(
        List<TitleMatchProfile> steamProfiles,
        List<TitleMatchProfile> entryProfiles)
    {
        int best = 0;
        foreach (var sp in steamProfiles)
        {
            foreach (var ep in entryProfiles)
            {
                // Tier 100: Exact normalized title match (across EN/CN/JP official names)
                if (sp.ExactKey == ep.ExactKey)
                    return 100;

                // Block distinct spin-offs / separate sub-works (e.g. Ever Crisis != FF7, Persona 5 Strikers != Persona 5)
                if (sp.DistinctWorkSignature != ep.DistinctWorkSignature)
                    continue;

                // Require identical installment numbers (so Dark Souls != Dark Souls 2, FF2 != FF3)
                if (sp.InstallmentSignature != ep.InstallmentSignature)
                    continue;

                // Tier 90: Exact canonical match (stripped editions/remasters, Roman->Arabic, franchise aliases)
                if (sp.CanonicalKey.Length >= 2 && sp.CanonicalKey == ep.CanonicalKey)
                {
                    best = Math.Max(best, 90);
                    continue;
                }

                // Tier 80: Base title before explicit subtitle delimiter match (e.g. "The Witcher 3: Wild Hunt" == "The Witcher 3")
                // Only triggers when at least one side actually had a subtitle delimiter (BaseKey != CanonicalKey)
                bool hasExplicitSubtitle = sp.BaseKey != sp.CanonicalKey || ep.BaseKey != ep.CanonicalKey;
                if (hasExplicitSubtitle && sp.BaseKey.Length >= 4 && ep.BaseKey.Length >= 4 &&
                    (sp.BaseKey == ep.BaseKey || sp.BaseKey == ep.CanonicalKey || sp.CanonicalKey == ep.BaseKey))
                {
                    best = Math.Max(best, 80);
                }
            }
        }
        return best;
    }

    private static TitleMatchProfile BuildTitleMatchProfile(string raw)
    {
        var cleaned = raw
            .Replace("™", string.Empty)
            .Replace("®", string.Empty)
            .Replace("©", string.Empty)
            .Trim();

        var exact = ImportConflictService.NormalizeKey(cleaned);

        // Extract base portion before explicit subtitle delimiter (":", "：", " - ", " — ")
        var basePart = SubtitleSplitRegex().Split(cleaned, 2)[0].Trim();

        var canonical = CanonicalizeTitle(cleaned);
        var baseCanonical = CanonicalizeTitle(basePart);
        var installments = ExtractInstallmentSignature(cleaned);
        var distinctWork = ExtractDistinctWorkSignature(cleaned);

        return new TitleMatchProfile(exact, canonical, baseCanonical, installments, distinctWork);
    }

    private static string ExtractDistinctWorkSignature(string raw)
    {
        var hits = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var (pattern, tag) in DistinctWorkQualifiers)
        {
            if (raw.Contains(pattern, StringComparison.OrdinalIgnoreCase))
                hits.Add(tag);
        }
        return string.Join("|", hits);
    }

    private static readonly (string Pattern, string Tag)[] DistinctWorkQualifiers =
    {
        ("ever crisis", "evercrisis"),
        ("永恒危机", "evercrisis"),
        ("crisis core", "crisiscore"),
        ("核心危机", "crisiscore"),
        ("dirge of cerberus", "dirge"),
        ("before crisis", "beforecrisis"),
        ("first soldier", "firstsoldier"),
        ("rebirth", "rebirth"),
        ("重生", "rebirth"),
        ("strikers", "strikers"),
        ("乱战", "strikers"),
        ("tactica", "tactica"),
        ("tactics", "tactics"),
        ("战略版", "tactics"),
        ("dancing", "dancing"),
        ("arena", "arena"),
        ("gaiden", "gaiden"),
        ("外传", "gaiden"),
        ("外伝", "gaiden"),
        ("revelations", "revelations"),
        ("启示录", "revelations"),
        ("umbrella chronicles", "umbrella"),
        ("outbreak", "outbreak"),
        ("mercenaries", "mercenaries"),
        ("resistance", "resistance"),
        ("re:verse", "reverse"),
        ("online", "online"),
        ("stories", "stories"),
        ("物语", "stories"),
        ("warriors", "warriors"),
        ("无双", "warriors"),
        ("spin-off", "spinoff"),
        ("demo", "demo"),
        ("試玩", "demo"),
        ("试玩", "demo"),
        ("prologue", "prologue"),
        ("soundtrack", "ost")
    };

    public static string CanonicalizeTitle(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;

        var s = raw
            .Replace("™", string.Empty)
            .Replace("®", string.Empty)
            .Replace("©", string.Empty)
            .Trim();

        // Remove parenthetical tags like (2018), (PC), (Remastered), （重制版）
        s = ParentheticalTagRegex().Replace(s, " ");

        // Remove edition / remaster suffixes
        s = EditionSuffixRegex().Replace(s, " ");

        // Normalize "RE:2" / "RE2" style to "2" for Resident Evil / Biohazard remakes
        s = ReColonNumberRegex().Replace(s, " $1");

        // Normalize leading "The "
        s = LeadingArticleRegex().Replace(s, string.Empty);

        // Normalize Roman numerals to Arabic digits (word-bounded)
        s = RomanTokenRegex().Replace(s, m => RomanToArabic.TryGetValue(m.Value, out var d) ? d : m.Value);

        // Normalize common franchise aliases (JP/CN <-> EN)
        foreach (var (pattern, replacement) in FranchiseAliases)
        {
            if (s.Contains(pattern, StringComparison.OrdinalIgnoreCase))
                s = s.Replace(pattern, replacement, StringComparison.OrdinalIgnoreCase);
        }

        // Normalize trailing Chinese digits (e.g. 巫师三 -> 巫师3)
        s = TrailingChineseDigitRegex().Replace(s, m => ChineseDigitToArabic.TryGetValue(m.Value, out var d) ? d : m.Value);

        return ImportConflictService.NormalizeKey(s);
    }

    private static string ExtractInstallmentSignature(string raw)
    {
        var s = ParentheticalYearRegex().Replace(raw, " ");
        s = ReColonNumberRegex().Replace(s, " $1");

        var tokens = new List<string>();
        foreach (Match m in InstallmentRegex().Matches(s))
        {
            var val = m.Value.ToLowerInvariant();
            if (RomanToArabic.TryGetValue(val, out var arabic))
                tokens.Add(arabic);
            else if (int.TryParse(val, out var num) && (num >= 1970 && num <= 2035))
                continue; // Ignore release years
            else
                tokens.Add(val);
        }

        var cjkMatch = TrailingChineseDigitRegex().Match(s.Trim());
        if (cjkMatch.Success && ChineseDigitToArabic.TryGetValue(cjkMatch.Value, out var cjkNum))
            tokens.Add(cjkNum);

        return string.Join("-", tokens);
    }

    private static readonly Dictionary<string, string> RomanToArabic = new(StringComparer.OrdinalIgnoreCase)
    {
        ["xvi"] = "16", ["xv"] = "15", ["xiv"] = "14", ["xiii"] = "13", ["xii"] = "12", ["xi"] = "11",
        ["ix"] = "9", ["viii"] = "8", ["vii"] = "7", ["vi"] = "6", ["iv"] = "4", ["iii"] = "3", ["ii"] = "2",
        ["x"] = "10", ["v"] = "5", ["i"] = "1",
        ["zero"] = "0", ["1st"] = "1", ["2nd"] = "2", ["3rd"] = "3"
    };

    private static readonly Dictionary<string, string> ChineseDigitToArabic = new()
    {
        ["零"] = "0", ["一"] = "1", ["二"] = "2", ["三"] = "3", ["四"] = "4",
        ["五"] = "5", ["六"] = "6", ["七"] = "7", ["八"] = "8", ["九"] = "9", ["十"] = "10"
    };

    private static readonly (string Pattern, string Replacement)[] FranchiseAliases =
    {
        ("バイオハザード", "residentevil"),
        ("biohazard", "residentevil"),
        ("生化危机", "residentevil"),
        ("龍が如く", "likeadragon"),
        ("ryu ga gotoku", "likeadragon"),
        ("yakuza", "likeadragon"),
        ("如龙", "likeadragon"),
        ("逆転裁判", "aceattorney"),
        ("gyakuten saiban", "aceattorney"),
        ("逆转裁判", "aceattorney"),
        ("ロックマン", "megaman"),
        ("rockman", "megaman"),
        ("洛克人", "megaman"),
        ("エルデンリング", "eldenring"),
        ("艾尔登法环", "eldenring"),
        ("黒神話", "blackmyth"),
        ("黑神话", "blackmyth"),
        ("空洞骑士", "hollowknight"),
        ("泰拉瑞亚", "terraria"),
        ("只狼", "sekiro"),
        ("黑暗之魂", "darksouls"),
        ("巫师", "witcher"),
        ("赛博朋克", "cyberpunk"),
        ("小丑牌", "balatro"),
        ("女神异闻录", "persona"),
        ("最终幻想", "finalfantasy"),
        ("鬼泣", "devilmaycry"),
        ("尼尔自动人形", "nierautomata"),
        ("尼尔机械纪元", "nierautomata"),
        ("死亡细胞", "deadcells"),
        ("星露谷物语", "stardewvalley"),
        ("杀戮尖塔", "slaythespire"),
        ("传说之下", "undertale"),
        ("怪物猎人", "monsterhunter"),
        ("荒野大镖客", "reddeadredemption"),
        ("战神", "godofwar"),
        ("最后生还者", "lastofus"),
        ("漫威蜘蛛侠", "marvelspiderman"),
        ("合金装备", "metalgearsolid"),
        ("寂静岭", "silenthill"),
        ("街头霸王", "streetfighter"),
        ("猎天使魔女", "bayonetta"),
        ("博德之门", "baldursgate"),
        ("极乐迪斯科", "discoelysium"),
        ("双人成行", "ittakestwo"),
        ("星际拓荒", "outerwilds"),
        ("茶杯头", "cuphead"),
        ("神之天平", "astlibra"),
        ("空之轨迹", "trailsofthesky"),
        ("蔚蓝", "celeste"),
        ("哈迪斯", "hades"),
        ("传送门", "portal"),
        ("半条命", "halflife"),
        ("半衰期", "halflife"),
        ("消逝的光芒", "dyinglight")
    };

    private static bool IsNonGameTool(string appId, string name)
    {
        if (ExcludedToolAppIds.Contains(appId)) return true;
        if (name.StartsWith("Steamworks Common", StringComparison.OrdinalIgnoreCase)) return true;
        if (name.StartsWith("Proton ", StringComparison.OrdinalIgnoreCase)) return true;
        if (name.StartsWith("Steam Linux Runtime", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static string? ResolveSteamRootDirectory(string? hint)
    {
        if (!string.IsNullOrWhiteSpace(hint))
        {
            var normalized = hint.Replace('/', '\\').Trim();
            if (Directory.Exists(normalized))
                return normalized;
        }

        var candidates = new List<string>
        {
            @"C:\Program Files (x86)\Steam",
            @"C:\Program Files\Steam"
        };

        foreach (var drive in DriveInfo.GetDrives())
        {
            if (!drive.IsReady) continue;
            var root = drive.RootDirectory.FullName;
            candidates.Add(Path.Combine(root, "Steam"));
            candidates.Add(Path.Combine(root, "Games", "Steam"));
            candidates.Add(Path.Combine(root, "Program Files (x86)", "Steam"));
        }

        return candidates.FirstOrDefault(dir =>
            Directory.Exists(dir) && Directory.Exists(Path.Combine(dir, "steamapps")));
    }

    [GeneratedRegex(@"^\d{17}$")]
    private static partial Regex SteamId64Regex();

    [GeneratedRegex(@"steamcommunity\.com/profiles/(\d{17})", RegexOptions.IgnoreCase)]
    private static partial Regex ProfileUrlRegex();

    [GeneratedRegex(@"steamcommunity\.com/id/([^/?#]+)", RegexOptions.IgnoreCase)]
    private static partial Regex VanityUrlRegex();

    [GeneratedRegex(@"""path""\s+""([^""]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex LibraryPathRegex();

    [GeneratedRegex(@"""appid""\s+""(\d+)""", RegexOptions.IgnoreCase)]
    private static partial Regex AcfAppIdRegex();

    [GeneratedRegex(@"""name""\s+""([^""]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex AcfNameRegex();

    [GeneratedRegex(@"^""(\d+)""$")]
    private static partial Regex SingleQuotedIdRegex();

    [GeneratedRegex(@"^""Playtime""\s+""(\d+)""$", RegexOptions.IgnoreCase)]
    private static partial Regex PlaytimeKvRegex();

    [GeneratedRegex(@"\s*(?::|：|\s-\s|\s—\s)\s*")]
    private static partial Regex SubtitleSplitRegex();

    [GeneratedRegex(@"[\(\（][^\)\）]{1,32}[\)\）]")]
    private static partial Regex ParentheticalTagRegex();

    [GeneratedRegex(@"[\(\（]\s*(?:19|20)\d{2}\s*[\)\）]")]
    private static partial Regex ParentheticalYearRegex();

    [GeneratedRegex(@"(?i)\b(Game of the Year Edition|GOTY Edition|GOTY|Definitive Edition|Complete Edition|Special Edition|Deluxe Edition|Ultimate Edition|Director'?s Cut|Scholar of the First Sin|Windows Edition|Royal Edition|Pixel Remaster|HD Remaster|Remastered|Remake|Intergrade|Edition|Version)\b|像素复刻版|像素重制版|像素重置版|高清重制版|高清复刻版|重制版|重置版|复刻版|年度版|完全版|决定版|特别版|终极版|黄金版|导演剪辑版")]
    private static partial Regex EditionSuffixRegex();

    [GeneratedRegex(@"(?i)\bRE\s*:?\s*(\d+)\b")]
    private static partial Regex ReColonNumberRegex();

    [GeneratedRegex(@"(?i)^the\s+")]
    private static partial Regex LeadingArticleRegex();

    [GeneratedRegex(@"(?i)\b(xvi|xv|xiv|xiii|xii|xi|ix|viii|vii|vi|iv|iii|ii|x|v|i)\b")]
    private static partial Regex RomanTokenRegex();

    [GeneratedRegex(@"(?i)\b(xvi|xv|xiv|xiii|xii|xi|ix|viii|vii|vi|iv|iii|ii|x|v|zero|1st|2nd|3rd|fc|sc|[0-9]+)\b")]
    private static partial Regex InstallmentRegex();

    [GeneratedRegex(@"(零|一|二|三|四|五|六|七|八|九|十)$")]
    private static partial Regex TrailingChineseDigitRegex();
}
