using System.Security.Cryptography;
using System.Text;
using GameScore.Infrastructure.Settings;

namespace GameScore.Infrastructure.Services;

public class CoverCacheService
{
    private readonly HttpClient _httpClient;
    private readonly string _coversDir;

    public CoverCacheService(HttpClient httpClient, string? coversDir = null)
    {
        _httpClient = httpClient;
        _coversDir = coversDir ?? AppPaths.GetCoversDirectory();
    }

    public async Task<string> DownloadAndCacheAsync(string? coverUrl, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(coverUrl))
            return string.Empty;

        try
        {
            var normalizedUrl = coverUrl.StartsWith("//", StringComparison.Ordinal)
                ? "https:" + coverUrl
                : coverUrl;

            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalizedUrl)))[..16];
            var ext = Path.GetExtension(new Uri(normalizedUrl).AbsolutePath);
            if (string.IsNullOrWhiteSpace(ext) || ext.Length > 5)
                ext = ".jpg";

            Directory.CreateDirectory(_coversDir);
            var targetPath = Path.Combine(_coversDir, $"{hash}{ext}");
            if (File.Exists(targetPath))
                return targetPath;

            var bytes = await _httpClient.GetByteArrayAsync(normalizedUrl, ct);
            await File.WriteAllBytesAsync(targetPath, bytes, ct);
            return targetPath;
        }
        catch
        {
            return string.Empty;
        }
    }
}
