using System.Net;
using Microsoft.Win32;

namespace GameScore.Infrastructure.Services;

/// <summary>
/// Fixes a .NET 8 quirk on Windows where Internet Settings ProxyServer formatted as "http://127.0.0.1:port"
/// is ignored for HTTPS requests by HttpClient.DefaultProxy.
/// </summary>
public sealed class WindowsSystemAwareProxy : IWebProxy
{
    private DateTime _lastCheckedUtc = DateTime.MinValue;
    private Uri? _cachedHttpProxy;
    private Uri? _cachedHttpsProxy;
    private readonly object _lock = new();

    public ICredentials? Credentials { get; set; }

    public Uri? GetProxy(Uri destination)
    {
        var defaultProxy = HttpClient.DefaultProxy.GetProxy(destination);
        if (defaultProxy is not null && defaultProxy != destination)
            return defaultProxy;

        RefreshWindowsProxyIfStale();
        if (destination.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
            return _cachedHttpsProxy ?? _cachedHttpProxy;

        return _cachedHttpProxy ?? _cachedHttpsProxy;
    }

    public bool IsBypassed(Uri host)
    {
        if (host.IsLoopback) return true;
        return GetProxy(host) is null;
    }

    private void RefreshWindowsProxyIfStale()
    {
        if (!OperatingSystem.IsWindows()) return;
        if ((DateTime.UtcNow - _lastCheckedUtc).TotalSeconds < 5) return;

        lock (_lock)
        {
            if ((DateTime.UtcNow - _lastCheckedUtc).TotalSeconds < 5) return;
            _lastCheckedUtc = DateTime.UtcNow;
            _cachedHttpProxy = null;
            _cachedHttpsProxy = null;

            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings");
                if (key is null) return;

                var enabled = key.GetValue("ProxyEnable");
                if (enabled is not int enableInt || enableInt != 1)
                    return;

                var raw = key.GetValue("ProxyServer") as string;
                if (string.IsNullOrWhiteSpace(raw))
                    return;

                ParseProxyServerString(raw.Trim(), out _cachedHttpProxy, out _cachedHttpsProxy);
            }
            catch
            {
                // Ignore registry read issues
            }
        }
    }

    public static void ParseProxyServerString(string raw, out Uri? httpProxy, out Uri? httpsProxy)
    {
        httpProxy = null;
        httpsProxy = null;
        if (string.IsNullOrWhiteSpace(raw)) return;

        // Case 1: Single URI like "http://127.0.0.1:12450" or "127.0.0.1:7890"
        if (!raw.Contains(';'))
        {
            var normalized = raw.Contains("://", StringComparison.Ordinal) ? raw : "http://" + raw;
            if (Uri.TryCreate(normalized, UriKind.Absolute, out var singleUri))
            {
                httpProxy = singleUri;
                httpsProxy = singleUri;
            }
            return;
        }

        // Case 2: Semicolon-separated scheme pairs like "http=127.0.0.1:7890;https=127.0.0.1:7890"
        foreach (var part in raw.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = part.Split('=', 2);
            if (kv.Length != 2) continue;
            var scheme = kv[0].Trim().ToLowerInvariant();
            var addr = kv[1].Trim();
            var normalized = addr.Contains("://", StringComparison.Ordinal) ? addr : "http://" + addr;
            if (!Uri.TryCreate(normalized, UriKind.Absolute, out var uri)) continue;

            if (scheme == "http") httpProxy = uri;
            else if (scheme == "https") httpsProxy = uri;
        }
    }

    public static HttpClient CreateConfiguredHttpClient(TimeSpan? timeout = null)
    {
        var handler = new SocketsHttpHandler
        {
            UseProxy = true,
            Proxy = new WindowsSystemAwareProxy(),
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            ConnectTimeout = TimeSpan.FromSeconds(8)
        };

        var client = new HttpClient(handler)
        {
            Timeout = timeout ?? TimeSpan.FromSeconds(15)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("GameScoreApp/1.0 (https://github.com/gamescore-local)");
        return client;
    }
}
