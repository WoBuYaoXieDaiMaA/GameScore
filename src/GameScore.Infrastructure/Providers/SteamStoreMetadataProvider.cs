using System.Text.Json;
using System.Text.RegularExpressions;
using GameScore.Core.Interfaces;
using GameScore.Core.Models;

namespace GameScore.Infrastructure.Providers;

public partial class SteamStoreMetadataProvider : IGameMetadataProvider
{
    private readonly HttpClient _httpClient;

    public string ProviderName => "Steam";
    public bool RequiresCredentials => false;
    public bool IsConfigured => true;

    [GeneratedRegex(@"\b(19\d{2}|20\d{2})\b")]
    private static partial Regex YearRegex();

    public SteamStoreMetadataProvider(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<IReadOnlyList<ExternalGameSearchResult>> SearchAsync(string query, int limit = 20, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query))
            return Array.Empty<ExternalGameSearchResult>();

        var url = $"https://store.steampowered.com/api/storesearch/?term={Uri.EscapeDataString(query.Trim())}&l=schinese&cc=CN";
        using var resp = await _httpClient.GetAsync(url, ct);
        resp.EnsureSuccessStatusCode();

        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);

        if (!doc.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
            return Array.Empty<ExternalGameSearchResult>();

        var results = new List<ExternalGameSearchResult>();
        foreach (var item in items.EnumerateArray().Take(limit))
        {
            var id = item.TryGetProperty("id", out var idEl) ? idEl.GetInt64().ToString() : string.Empty;
            var name = item.TryGetProperty("name", out var nameEl) ? nameEl.GetString() ?? string.Empty : string.Empty;
            var tinyImage = item.TryGetProperty("tiny_image", out var imgEl) ? imgEl.GetString() ?? string.Empty : string.Empty;

            var platforms = new List<string>();
            if (item.TryGetProperty("platforms", out var pfEl) && pfEl.ValueKind == JsonValueKind.Object)
            {
                if (pfEl.TryGetProperty("windows", out var win) && win.GetBoolean()) platforms.Add("PC");
                if (pfEl.TryGetProperty("mac", out var mac) && mac.GetBoolean()) platforms.Add("MAC");
                if (pfEl.TryGetProperty("linux", out var lin) && lin.GetBoolean()) platforms.Add("LINUX");
            }
            if (platforms.Count == 0) platforms.Add("PC");

            results.Add(new ExternalGameSearchResult
            {
                Source = "Steam",
                ExternalId = id,
                Title = name,
                EnglishTitle = name,
                Platforms = platforms,
                OriginalPlatforms = new List<string>(platforms),
                CoverUrl = !string.IsNullOrEmpty(id)
                    ? $"https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/{id}/header.jpg"
                    : tinyImage
            });
        }

        return results;
    }

    public async Task<ExternalGameSearchResult?> GetDetailsAsync(string externalId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(externalId))
            return null;

        var cnTask = FetchSteamAppDetailsAsync(externalId, "schinese", ct);
        var enTask = FetchSteamAppDetailsAsync(externalId, "english", ct);
        await Task.WhenAll(cnTask, enTask);

        var cn = cnTask.Result;
        var en = enTask.Result;
        if (cn is null && en is null)
            return null;

        var primary = cn ?? en!;
        var year = ParseYear(primary.ReleaseDateText) ?? ParseYear(en?.ReleaseDateText);

        var verticalPoster = await TryGetVerticalPosterUrlAsync(externalId, ct);

        return new ExternalGameSearchResult
        {
            Source = "Steam",
            ExternalId = externalId,
            Title = !string.IsNullOrWhiteSpace(cn?.Name) ? cn.Name : (en?.Name ?? string.Empty),
            EnglishTitle = !string.IsNullOrWhiteSpace(en?.Name) ? en.Name : (cn?.Name ?? string.Empty),
            ReleaseYear = year,
            OriginalReleaseYear = year,
            OriginalTitle = !string.IsNullOrWhiteSpace(en?.Name) ? en.Name : (cn?.Name ?? string.Empty),
            Platforms = primary.Platforms,
            OriginalPlatforms = new List<string>(primary.Platforms),
            CoverUrl = verticalPoster ?? primary.HeaderImage,
            Summary = primary.ShortDescription
        };
    }

    public async Task<string?> TryGetVerticalPosterUrlAsync(string appId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(appId)) return null;
        try
        {
            var verticalUrl = $"https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/{appId.Trim()}/library_600x900.jpg";
            using var headReq = new HttpRequestMessage(HttpMethod.Head, verticalUrl);
            using var headResp = await _httpClient.SendAsync(headReq, ct);
            if (headResp.IsSuccessStatusCode)
                return verticalUrl;
        }
        catch
        {
            // Ignore and fall back
        }
        return null;
    }

    public async Task<string?> FindVerticalPcCoverUrlAsync(string query, GameEntry entry, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query)) return null;
        try
        {
            var results = await SearchAsync(query, limit: 6, ct);
            var best = results
                .Select(r => new { Result = r, Score = LibraryMetadataMatcher.ComputeSimilarity(entry, query, r) })
                .OrderByDescending(x => x.Score)
                .FirstOrDefault();

            if (best is null || best.Score < 0.65 || string.IsNullOrWhiteSpace(best.Result.ExternalId))
                return null;

            return await TryGetVerticalPosterUrlAsync(best.Result.ExternalId, ct);
        }
        catch
        {
            // Fall back to other-platform cover of the same edition
        }

        return null;
    }

    private async Task<SteamDetailsDto?> FetchSteamAppDetailsAsync(string appId, string language, CancellationToken ct)
    {
        try
        {
            var url = $"https://store.steampowered.com/api/appdetails?appids={Uri.EscapeDataString(appId)}&l={language}";
            using var resp = await _httpClient.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode) return null;

            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            if (!doc.RootElement.TryGetProperty(appId, out var wrapper)) return null;
            if (!wrapper.TryGetProperty("success", out var ok) || !ok.GetBoolean()) return null;
            if (!wrapper.TryGetProperty("data", out var data)) return null;

            var name = data.TryGetProperty("name", out var nameEl) ? nameEl.GetString() ?? string.Empty : string.Empty;
            var header = data.TryGetProperty("header_image", out var imgEl) ? imgEl.GetString() ?? string.Empty : string.Empty;
            var desc = data.TryGetProperty("short_description", out var descEl) ? descEl.GetString() ?? string.Empty : string.Empty;
            var releaseText = data.TryGetProperty("release_date", out var relEl) && relEl.TryGetProperty("date", out var dEl)
                ? dEl.GetString() ?? string.Empty
                : string.Empty;

            var platforms = new List<string>();
            if (data.TryGetProperty("platforms", out var pfEl) && pfEl.ValueKind == JsonValueKind.Object)
            {
                if (pfEl.TryGetProperty("windows", out var win) && win.GetBoolean()) platforms.Add("PC");
                if (pfEl.TryGetProperty("mac", out var mac) && mac.GetBoolean()) platforms.Add("MAC");
                if (pfEl.TryGetProperty("linux", out var lin) && lin.GetBoolean()) platforms.Add("LINUX");
            }
            if (platforms.Count == 0) platforms.Add("PC");

            return new SteamDetailsDto(name, header, desc, releaseText, platforms);
        }
        catch
        {
            return null;
        }
    }

    private static int? ParseYear(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var m = YearRegex().Match(text);
        return m.Success && int.TryParse(m.Groups[1].Value, out var y) ? y : null;
    }

    private sealed record SteamDetailsDto(
        string Name,
        string HeaderImage,
        string ShortDescription,
        string ReleaseDateText,
        List<string> Platforms);
}
