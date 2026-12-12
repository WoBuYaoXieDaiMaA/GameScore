using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using GameScore.Core.Interfaces;
using GameScore.Core.Models;
using GameScore.Core.Services;

namespace GameScore.Infrastructure.Providers;

public partial class BangumiMetadataProvider : IGameMetadataProvider
{
    private readonly HttpClient _httpClient;

    public string ProviderName => "Bangumi";
    public bool RequiresCredentials => false;
    public bool IsConfigured => true;

    [GeneratedRegex(@"\b(19\d{2}|20\d{2})\b")]
    private static partial Regex YearRegex();

    public BangumiMetadataProvider(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<IReadOnlyList<ExternalGameSearchResult>> SearchAsync(string query, int limit = 20, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query))
            return Array.Empty<ExternalGameSearchResult>();

        var payload = JsonSerializer.Serialize(new
        {
            keyword = query.Trim(),
            sort = "match",
            filter = new { type = new[] { 4 } }
        });

        using var req = new HttpRequestMessage(HttpMethod.Post, $"https://api.bgm.tv/v0/search/subjects?limit={Math.Clamp(limit, 1, 25)}")
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };

        using var resp = await _httpClient.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();

        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);

        if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
            return Array.Empty<ExternalGameSearchResult>();

        var results = new List<ExternalGameSearchResult>();
        foreach (var item in data.EnumerateArray())
        {
            results.Add(ParseSubjectElement(item));
        }

        return results;
    }

    public async Task<ExternalGameSearchResult?> GetDetailsAsync(string externalId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(externalId))
            return null;

        var subject = await FetchSubjectAsync(externalId, ct);
        if (subject is null) return null;

        await EnrichOriginalVersionAsync(subject, ct);
        return subject;
    }

    /// <summary>
    /// Fast path when SearchAsync already returned full subject data: only queries related subjects for "主版本".
    /// </summary>
    public async Task EnrichOriginalVersionAsync(ExternalGameSearchResult subject, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(subject.ExternalId))
            return;

        try
        {
            using var relResp = await _httpClient.GetAsync($"https://api.bgm.tv/v0/subjects/{Uri.EscapeDataString(subject.ExternalId)}/subjects", ct);
            if (!relResp.IsSuccessStatusCode) return;

            await using var relStream = await relResp.Content.ReadAsStreamAsync(ct);
            using var relDoc = await JsonDocument.ParseAsync(relStream, cancellationToken: ct);
            if (relDoc.RootElement.ValueKind != JsonValueKind.Array) return;

            var mainRel = relDoc.RootElement.EnumerateArray()
                .FirstOrDefault(r =>
                {
                    var relType = r.TryGetProperty("relation", out var relEl) ? relEl.GetString() : null;
                    var subType = r.TryGetProperty("type", out var tEl) && tEl.ValueKind == JsonValueKind.Number ? tEl.GetInt32() : 0;
                    return subType == 4 && relType is "主版本" or "原版";
                });

            if (mainRel.ValueKind == JsonValueKind.Object &&
                mainRel.TryGetProperty("id", out var origIdEl))
            {
                var origId = origIdEl.GetInt64().ToString();
                var origSubject = await FetchSubjectAsync(origId, ct);
                if (origSubject is not null &&
                    (!subject.ReleaseYear.HasValue || !origSubject.ReleaseYear.HasValue || origSubject.ReleaseYear.Value <= subject.ReleaseYear.Value))
                {
                    subject.OriginalTitle = !string.IsNullOrWhiteSpace(origSubject.EnglishTitle)
                        ? origSubject.EnglishTitle
                        : origSubject.Title;
                    subject.OriginalReleaseYear = origSubject.OriginalReleaseYear ?? origSubject.ReleaseYear;
                    if (origSubject.OriginalPlatforms.Count > 0)
                        subject.OriginalPlatforms = origSubject.OriginalPlatforms;
                    else if (origSubject.Platforms.Count > 0)
                        subject.OriginalPlatforms = origSubject.Platforms;
                    subject.IsRemasterOrRemake = true;
                }
            }
        }
        catch
        {
            // Keep base subject details if related-subject lookup fails
        }
    }

    private async Task<ExternalGameSearchResult?> FetchSubjectAsync(string subjectId, CancellationToken ct)
    {
        using var resp = await _httpClient.GetAsync($"https://api.bgm.tv/v0/subjects/{Uri.EscapeDataString(subjectId)}", ct);
        if (!resp.IsSuccessStatusCode) return null;

        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        return ParseSubjectElement(doc.RootElement);
    }

    public static ExternalGameSearchResult ParseSubjectElement(JsonElement item)
    {
        var id = item.TryGetProperty("id", out var idEl) ? idEl.GetInt64().ToString() : string.Empty;
        var rawName = GetStringProp(item, "name") ?? string.Empty;
        var cnName = GetStringProp(item, "name_cn") ?? string.Empty;
        var summary = GetStringProp(item, "summary") ?? string.Empty;
        var dateText = GetStringProp(item, "date") ?? string.Empty;

        // Prefer "common" (400px crisp poster, ~30KB, downloads 10x faster than raw multi-MB "large")
        string coverUrl = string.Empty;
        if (item.TryGetProperty("images", out var imgs) && imgs.ValueKind == JsonValueKind.Object)
        {
            coverUrl = GetStringProp(imgs, "common")
                       ?? GetStringProp(imgs, "medium")
                       ?? GetStringProp(imgs, "large")
                       ?? string.Empty;
        }
        if (string.IsNullOrWhiteSpace(coverUrl))
            coverUrl = GetStringProp(item, "image") ?? string.Empty;

        var platformsRaw = new List<string>();
        var allAliases = new List<string>();
        var englishAliases = new List<string>();
        var datedPlatforms = new List<(int Year, string Platform)>();

        if (item.TryGetProperty("infobox", out var infobox) && infobox.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in infobox.EnumerateArray())
            {
                var key = GetStringProp(entry, "key") ?? string.Empty;
                if (!entry.TryGetProperty("value", out var valEl)) continue;

                if (key == "平台")
                {
                    foreach (var v in ExtractInfoboxValues(valEl))
                    {
                        foreach (var piece in v.Value.Split(new[] { '、', '，', ',', '；', ';' }, StringSplitOptions.RemoveEmptyEntries))
                            platformsRaw.Add(piece.Trim());
                    }
                }
                else if (key == "别名")
                {
                    foreach (var v in ExtractInfoboxValues(valEl))
                    {
                        allAliases.Add(v.Value);
                        if (LooksLikeEnglishTitle(v.Value))
                            englishAliases.Add(v.Value);
                    }
                }
                else if (key == "发行日期" || key == "发售日")
                {
                    foreach (var v in ExtractInfoboxValues(valEl))
                    {
                        var y = ExtractYear(v.Value);
                        if (y.HasValue && !string.IsNullOrWhiteSpace(v.Key))
                        {
                            var normPf = PlatformNormalizer.Normalize(v.Key);
                            if (!string.IsNullOrWhiteSpace(normPf))
                                datedPlatforms.Add((y.Value, normPf));
                        }
                    }
                }
            }
        }

        var normalizedPlatforms = PlatformNormalizer.NormalizeDistinct(
            platformsRaw.Select(p => ((string?)p, (string?)null)));

        int? releaseYear = ExtractYear(dateText);
        if (!releaseYear.HasValue && datedPlatforms.Count > 0)
            releaseYear = datedPlatforms.Min(x => x.Year);

        int? origYear = releaseYear;
        var origPlatforms = new List<string>();
        if (datedPlatforms.Count > 0)
        {
            var minYear = datedPlatforms.Min(x => x.Year);
            origYear = origYear.HasValue ? Math.Min(origYear.Value, minYear) : minYear;
            origPlatforms = datedPlatforms
                .Where(x => x.Year == minYear)
                .Select(x => x.Platform)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        else if (normalizedPlatforms.Count > 0)
        {
            // Simultaneous multi-platform release (single shared release date): keep all launch platforms instead of truncating to [0]
            origPlatforms.AddRange(normalizedPlatforms);
        }

        // Prefer official English title: rawName if English, else first non-acronym English alias
        // (Bangumi lists primary official English title before working/beta titles like "Final Fantasy Versus XIII")
        var bestEnglishAlias = englishAliases
            .FirstOrDefault(a => a.Length >= 5 && !a.Contains("Versus", StringComparison.OrdinalIgnoreCase))
            ?? englishAliases.FirstOrDefault();

        var englishTitle = LooksLikeEnglishTitle(rawName)
            ? rawName
            : (!string.IsNullOrWhiteSpace(bestEnglishAlias) ? bestEnglishAlias : rawName);

        int popularity = 0;
        if (item.TryGetProperty("rating", out var ratingEl) && ratingEl.ValueKind == JsonValueKind.Object &&
            ratingEl.TryGetProperty("total", out var totalEl) && totalEl.ValueKind == JsonValueKind.Number)
        {
            popularity = totalEl.GetInt32();
        }
        if (item.TryGetProperty("collection", out var colEl) && colEl.ValueKind == JsonValueKind.Object &&
            colEl.TryGetProperty("collect", out var collectEl) && collectEl.ValueKind == JsonValueKind.Number)
        {
            popularity = Math.Max(popularity, collectEl.GetInt32());
        }

        return new ExternalGameSearchResult
        {
            Source = "Bangumi",
            ExternalId = id,
            Title = !string.IsNullOrWhiteSpace(cnName) ? cnName : rawName,
            EnglishTitle = englishTitle,
            AlternativeNames = allAliases,
            ReleaseYear = releaseYear,
            Platforms = normalizedPlatforms,
            CoverUrl = coverUrl,
            Summary = summary,
            Popularity = popularity,
            OriginalTitle = englishTitle,
            OriginalReleaseYear = origYear,
            OriginalPlatforms = origPlatforms
        };
    }

    private static List<(string Key, string Value)> ExtractInfoboxValues(JsonElement valEl)
    {
        var list = new List<(string, string)>();
        if (valEl.ValueKind == JsonValueKind.String)
        {
            var s = valEl.GetString();
            if (!string.IsNullOrWhiteSpace(s))
                list.Add((string.Empty, s.Trim()));
        }
        else if (valEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var elem in valEl.EnumerateArray())
            {
                if (elem.ValueKind == JsonValueKind.String)
                {
                    var s = elem.GetString();
                    if (!string.IsNullOrWhiteSpace(s))
                        list.Add((string.Empty, s.Trim()));
                }
                else if (elem.ValueKind == JsonValueKind.Object)
                {
                    var k = GetStringProp(elem, "k") ?? string.Empty;
                    var v = GetStringProp(elem, "v") ?? string.Empty;
                    if (!string.IsNullOrWhiteSpace(v))
                        list.Add((k.Trim(), v.Trim()));
                }
            }
        }
        return list;
    }

    public static bool LooksLikeEnglishTitle(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        int asciiLetters = 0;
        int nonLatin = 0;
        foreach (var ch in text)
        {
            if (ch is >= 'A' and <= 'Z' or >= 'a' and <= 'z') asciiLetters++;
            else if (ch >= 0x3000) nonLatin++; // Reject CJK / Hiragana / Katakana, allow accents like é / Σ / ’ / —
        }
        return asciiLetters >= 2 && nonLatin == 0;
    }

    private static int? ExtractYear(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var m = YearRegex().Match(text);
        return m.Success && int.TryParse(m.Groups[1].Value, out var y) ? y : null;
    }

    private static string? GetStringProp(JsonElement obj, string name)
    {
        return obj.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String
            ? el.GetString()
            : null;
    }
}
