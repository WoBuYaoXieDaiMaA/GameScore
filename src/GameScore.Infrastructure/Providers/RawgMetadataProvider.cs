using System.Text.Json;
using System.Text.RegularExpressions;
using GameScore.Core.Interfaces;
using GameScore.Core.Models;
using GameScore.Core.Services;

namespace GameScore.Infrastructure.Providers;

public partial class RawgMetadataProvider : IGameMetadataProvider
{
    private readonly HttpClient _httpClient;
    private readonly Func<AppSettings> _settingsAccessor;

    public string ProviderName => "RAWG";
    public bool RequiresCredentials => true;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_settingsAccessor().RawgApiKey);

    [GeneratedRegex(@"\b(19\d{2}|20\d{2})\b")]
    private static partial Regex YearRegex();

    public RawgMetadataProvider(HttpClient httpClient, Func<AppSettings> settingsAccessor)
    {
        _httpClient = httpClient;
        _settingsAccessor = settingsAccessor;
    }

    public async Task<IReadOnlyList<ExternalGameSearchResult>> SearchAsync(string query, int limit = 20, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query))
            return Array.Empty<ExternalGameSearchResult>();

        var apiKey = _settingsAccessor().RawgApiKey.Trim();
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new InvalidOperationException("尚未配置 RAWG API Key，请在设置中填写（仅需邮箱注册，无需手机号）。");

        var url = $"https://api.rawg.io/api/games?key={Uri.EscapeDataString(apiKey)}&search={Uri.EscapeDataString(query.Trim())}&page_size={Math.Clamp(limit, 1, 30)}";
        using var resp = await _httpClient.GetAsync(url, ct);
        if (!resp.IsSuccessStatusCode)
        {
            var err = await resp.Content.ReadAsStringAsync(ct);
            throw new HttpRequestException($"RAWG 查询失败 ({(int)resp.StatusCode}): {err}");
        }

        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);

        if (!doc.RootElement.TryGetProperty("results", out var items) || items.ValueKind != JsonValueKind.Array)
            return Array.Empty<ExternalGameSearchResult>();

        var results = new List<ExternalGameSearchResult>();
        foreach (var item in items.EnumerateArray())
        {
            results.Add(ParseGameElement(item));
        }
        return results;
    }

    public async Task<ExternalGameSearchResult?> GetDetailsAsync(string externalId, CancellationToken ct = default)
    {
        var apiKey = _settingsAccessor().RawgApiKey.Trim();
        if (string.IsNullOrWhiteSpace(apiKey) || string.IsNullOrWhiteSpace(externalId))
            return null;

        using var resp = await _httpClient.GetAsync($"https://api.rawg.io/api/games/{Uri.EscapeDataString(externalId)}?key={Uri.EscapeDataString(apiKey)}", ct);
        if (!resp.IsSuccessStatusCode) return null;

        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var result = ParseGameElement(doc.RootElement);

        // Check parent-games to trace remasters/DLCs to original release
        try
        {
            using var parentResp = await _httpClient.GetAsync($"https://api.rawg.io/api/games/{Uri.EscapeDataString(externalId)}/parent-games?key={Uri.EscapeDataString(apiKey)}", ct);
            if (parentResp.IsSuccessStatusCode)
            {
                await using var pStream = await parentResp.Content.ReadAsStreamAsync(ct);
                using var pDoc = await JsonDocument.ParseAsync(pStream, cancellationToken: ct);
                if (pDoc.RootElement.TryGetProperty("results", out var pResults) && pResults.ValueKind == JsonValueKind.Array)
                {
                    var earliestParent = pResults.EnumerateArray()
                        .Select(ParseGameElement)
                        .OrderBy(p => p.ReleaseYear ?? int.MaxValue)
                        .FirstOrDefault();

                    if (earliestParent is not null &&
                        earliestParent.ReleaseYear.HasValue &&
                        (!result.ReleaseYear.HasValue || earliestParent.ReleaseYear.Value <= result.ReleaseYear.Value))
                    {
                        result.OriginalTitle = earliestParent.EnglishTitle;
                        result.OriginalReleaseYear = earliestParent.ReleaseYear;
                        if (earliestParent.Platforms.Count > 0)
                            result.OriginalPlatforms = earliestParent.Platforms;
                        result.IsRemasterOrRemake = true;
                    }
                }
            }
        }
        catch
        {
            // Keep base result
        }

        return result;
    }

    public static ExternalGameSearchResult ParseGameElement(JsonElement item)
    {
        var id = item.TryGetProperty("id", out var idEl) ? idEl.GetInt64().ToString() : string.Empty;
        var name = item.TryGetProperty("name", out var nameEl) ? nameEl.GetString() ?? string.Empty : string.Empty;
        var released = item.TryGetProperty("released", out var relEl) && relEl.ValueKind == JsonValueKind.String
            ? relEl.GetString()
            : null;
        var cover = item.TryGetProperty("background_image", out var bgEl) && bgEl.ValueKind == JsonValueKind.String
            ? bgEl.GetString() ?? string.Empty
            : string.Empty;
        var desc = item.TryGetProperty("description_raw", out var descEl) && descEl.ValueKind == JsonValueKind.String
            ? descEl.GetString() ?? string.Empty
            : string.Empty;

        var rawPlatforms = new List<string>();
        if (item.TryGetProperty("platforms", out var pfArr) && pfArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var pfEntry in pfArr.EnumerateArray())
            {
                if (pfEntry.TryGetProperty("platform", out var pfObj) &&
                    pfObj.TryGetProperty("name", out var pfNameEl) &&
                    pfNameEl.ValueKind == JsonValueKind.String)
                {
                    var pfName = pfNameEl.GetString();
                    if (!string.IsNullOrWhiteSpace(pfName))
                        rawPlatforms.Add(pfName);
                }
            }
        }

        var platforms = PlatformNormalizer.NormalizeDistinct(rawPlatforms.Select(p => ((string?)p, (string?)null)));
        var year = ExtractYear(released);

        return new ExternalGameSearchResult
        {
            Source = "RAWG",
            ExternalId = id,
            Title = name,
            EnglishTitle = name,
            ReleaseYear = year,
            Platforms = platforms,
            CoverUrl = cover,
            Summary = desc,
            OriginalTitle = name,
            OriginalReleaseYear = year,
            OriginalPlatforms = new List<string>(platforms)
        };
    }

    private static int? ExtractYear(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var m = YearRegex().Match(text);
        return m.Success && int.TryParse(m.Groups[1].Value, out var y) ? y : null;
    }
}
