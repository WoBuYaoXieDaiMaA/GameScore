using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GameScore.Infrastructure.Services;

namespace GameScore.App.Helpers;

/// <summary>
/// Loads local and remote cover images asynchronously off the WPF UI thread with in-memory caching
/// and safe recycling checks so startup and Grid scrolling never block or stutter.
/// </summary>
public static class AsyncImageHelper
{
    private static readonly ConcurrentDictionary<string, BitmapSource> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly SemaphoreSlim DecodeGate = new(4);
    private static readonly Lazy<HttpClient> SharedHttp = new(() =>
        WindowsSystemAwareProxy.CreateConfiguredHttpClient(TimeSpan.FromSeconds(12)));

    public static readonly DependencyProperty SourcePathProperty =
        DependencyProperty.RegisterAttached(
            "SourcePath",
            typeof(string),
            typeof(AsyncImageHelper),
            new PropertyMetadata(null, OnSourcePathChanged));

    public static readonly DependencyProperty DecodeWidthProperty =
        DependencyProperty.RegisterAttached(
            "DecodeWidth",
            typeof(int),
            typeof(AsyncImageHelper),
            new PropertyMetadata(240));

    public static string? GetSourcePath(DependencyObject obj) => (string?)obj.GetValue(SourcePathProperty);
    public static void SetSourcePath(DependencyObject obj, string? value) => obj.SetValue(SourcePathProperty, value);

    public static int GetDecodeWidth(DependencyObject obj) => (int)obj.GetValue(DecodeWidthProperty);
    public static void SetDecodeWidth(DependencyObject obj, int value) => obj.SetValue(DecodeWidthProperty, value);

    private static void OnSourcePathChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Image img) return;

        var path = e.NewValue as string;
        if (string.IsNullOrWhiteSpace(path))
        {
            img.Source = null;
            return;
        }

        int decodeWidth = GetDecodeWidth(img);
        string cacheKey = $"{decodeWidth}|{path}";

        if (Cache.TryGetValue(cacheKey, out var cached))
        {
            img.Source = cached;
            return;
        }

        // Clear stale recycled image immediately, then load asynchronously
        img.Source = null;
        _ = LoadAsync(img, path, decodeWidth, cacheKey);
    }

    private static async Task LoadAsync(Image img, string path, int decodeWidth, string cacheKey)
    {
        try
        {
            await DecodeGate.WaitAsync().ConfigureAwait(false);
            BitmapSource? decoded;
            try
            {
                if (!Cache.TryGetValue(cacheKey, out decoded))
                {
                    decoded = await DecodeBitmapAsync(path, decodeWidth).ConfigureAwait(false);
                    if (decoded is not null)
                    {
                        if (Cache.Count > 400)
                            Cache.Clear();
                        Cache[cacheKey] = decoded;
                    }
                }
            }
            finally
            {
                DecodeGate.Release();
            }

            if (decoded is null) return;

            await img.Dispatcher.InvokeAsync(() =>
            {
                // Guard against virtualized container reuse pointing to a different game now
                if (string.Equals(GetSourcePath(img), path, StringComparison.OrdinalIgnoreCase))
                    img.Source = decoded;
            }, DispatcherPriority.Background);
        }
        catch
        {
            // Ignore unreadable/broken image gracefully
        }
    }

    private static async Task<BitmapSource?> DecodeBitmapAsync(string path, int decodeWidth)
    {
        byte[]? bytes = null;
        if (Uri.TryCreate(path, UriKind.Absolute, out var uri) && (uri.Scheme == "http" || uri.Scheme == "https"))
        {
            bytes = await SharedHttp.Value.GetByteArrayAsync(uri).ConfigureAwait(false);
        }
        else if (File.Exists(path))
        {
            bytes = await File.ReadAllBytesAsync(path).ConfigureAwait(false);
        }

        if (bytes is null || bytes.Length == 0)
            return null;

        using var ms = new MemoryStream(bytes);
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.DecodePixelWidth = decodeWidth;
        bmp.StreamSource = ms;
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }
}
