using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using GameScore.Core.Interfaces;
using GameScore.Core.Models;

namespace GameScore.Infrastructure.Providers;

public class IgdbMetadataProvider : IGameMetadataProvider
{
    private readonly HttpClient _httpClient;
    private readonly Func<AppSettings> _settingsAccessor;
    private string? _cachedToken;
    private DateTime _tokenExpiresAtUtc = DateTime.MinValue;
    private string? _tokenClientId;

    public string ProviderName => "IGDB";
    public bool RequiresCredentials => true;

    public bool IsConfigured
    {
        get
        {
            var s = _settingsAccessor();
            return !string.IsNullOrWhiteSpace(s.IgdbClientId) && !string.IsNullOrWhiteSpace(s.IgdbClientSecret);
        }
    }

    public IgdbMetadataProvider(HttpClient httpClient, Func<AppSettings> settingsAccessor)
    {
        _httpClient = httpClient;
        _settingsAccessor = settingsAccessor;
    }

    public async Task<IReadOnlyList<ExternalGameSearchResult>> SearchAsync(string query, int limit = 20, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query))
            return Array.Empty<ExternalGameSearchResult>();

        var settings = _settingsAccessor();
        if (string.IsNullOrWhiteSpace(settings.IgdbClientId) || string.IsNullOrWhiteSpace(settings.IgdbClientSecret))
            throw new InvalidOperationException("尚未配置 IGDB (Twitch) Client ID 与 Client Secret，请先在设置中填写。");

        var token = await GetAccessTokenAsync(settings.IgdbClientId, settings.IgdbClientSecret, ct);
        var escaped = query.Trim().Replace("\\", "\\\\").Replace("\"", "\\\"");

        var body =
            $"search \"{escaped}\";" +
            "fields id,name,summary,first_release_date,category," +
            "cover.url,platforms.name,platforms.abbreviation," +
            "alternative_names.name,alternative_names.comment," +
            "release_dates.date,release_dates.y,release_dates.platform.name,release_dates.platform.abbreviation," +
            "version_parent.id,version_parent.name,version_parent.first_release_date," +
            "version_parent.platforms.name,version_parent.platforms.abbreviation," +
            "version_parent.release_dates.date,version_parent.release_dates.y,version_parent.release_dates.platform.name,version_parent.release_dates.platform.abbreviation," +
            "parent_game.id,parent_game.name,parent_game.first_release_date," +
            "parent_game.platforms.name,parent_game.platforms.abbreviation," +
            "parent_game.release_dates.date,parent_game.release_dates.y,parent_game.release_dates.platform.name,parent_game.release_dates.platform.abbreviation;" +
            $"limit {Math.Clamp(limit, 1, 50)};";

        using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.igdb.com/v4/games")
        {
            Content = new StringContent(body, Encoding.UTF8, "text/plain")
        };
        req.Headers.Add("Client-ID", settings.IgdbClientId.Trim());
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var resp = await _httpClient.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
        {
            var err = await resp.Content.ReadAsStringAsync(ct);
            throw new HttpRequestException($"IGDB 查询失败 ({(int)resp.StatusCode}): {err}");
        }

        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        var games = await JsonSerializer.DeserializeAsync<List<IgdbGameDto>>(stream, cancellationToken: ct)
                    ?? new List<IgdbGameDto>();

        return games.Select(IgdbMapper.MapToSearchResult).ToList();
    }

    public async Task<ExternalGameSearchResult?> GetDetailsAsync(string externalId, CancellationToken ct = default)
    {
        if (!long.TryParse(externalId, out var id))
            return null;

        var settings = _settingsAccessor();
        if (string.IsNullOrWhiteSpace(settings.IgdbClientId) || string.IsNullOrWhiteSpace(settings.IgdbClientSecret))
            return null;

        var token = await GetAccessTokenAsync(settings.IgdbClientId, settings.IgdbClientSecret, ct);
        var body =
            $"where id = {id};" +
            "fields id,name,summary,first_release_date,category," +
            "cover.url,platforms.name,platforms.abbreviation," +
            "alternative_names.name,alternative_names.comment," +
            "release_dates.date,release_dates.y,release_dates.platform.name,release_dates.platform.abbreviation," +
            "version_parent.id,version_parent.name,version_parent.first_release_date," +
            "version_parent.platforms.name,version_parent.platforms.abbreviation," +
            "version_parent.release_dates.date,version_parent.release_dates.y,version_parent.release_dates.platform.name,version_parent.release_dates.platform.abbreviation," +
            "parent_game.id,parent_game.name,parent_game.first_release_date," +
            "parent_game.platforms.name,parent_game.platforms.abbreviation," +
            "parent_game.release_dates.date,parent_game.release_dates.y,parent_game.release_dates.platform.name,parent_game.release_dates.platform.abbreviation;" +
            "limit 1;";

        using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.igdb.com/v4/games")
        {
            Content = new StringContent(body, Encoding.UTF8, "text/plain")
        };
        req.Headers.Add("Client-ID", settings.IgdbClientId.Trim());
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var resp = await _httpClient.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();

        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        var games = await JsonSerializer.DeserializeAsync<List<IgdbGameDto>>(stream, cancellationToken: ct);
        return games is { Count: > 0 } ? IgdbMapper.MapToSearchResult(games[0]) : null;
    }

    private async Task<string> GetAccessTokenAsync(string clientId, string clientSecret, CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(_cachedToken) &&
            _tokenClientId == clientId &&
            DateTime.UtcNow < _tokenExpiresAtUtc.AddMinutes(-5))
        {
            return _cachedToken;
        }

        var url = $"https://id.twitch.tv/oauth2/token?client_id={Uri.EscapeDataString(clientId.Trim())}&client_secret={Uri.EscapeDataString(clientSecret.Trim())}&grant_type=client_credentials";
        using var resp = await _httpClient.PostAsync(url, null, ct);
        if (!resp.IsSuccessStatusCode)
        {
            var err = await resp.Content.ReadAsStringAsync(ct);
            throw new HttpRequestException($"Twitch OAuth 认证失败 ({(int)resp.StatusCode})，请检查 Client ID 和 Client Secret：{err}");
        }

        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        var tokenResp = await JsonSerializer.DeserializeAsync<TwitchTokenResponse>(stream, cancellationToken: ct)
                        ?? throw new InvalidOperationException("无法解析 Twitch Token 响应。");

        _cachedToken = tokenResp.AccessToken;
        _tokenClientId = clientId;
        _tokenExpiresAtUtc = DateTime.UtcNow.AddSeconds(tokenResp.ExpiresIn);
        return _cachedToken;
    }

    private sealed class TwitchTokenResponse
    {
        [JsonPropertyName("access_token")] public string AccessToken { get; set; } = string.Empty;
        [JsonPropertyName("expires_in")] public int ExpiresIn { get; set; }
    }
}
