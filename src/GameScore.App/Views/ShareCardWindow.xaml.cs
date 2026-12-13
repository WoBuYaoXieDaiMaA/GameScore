using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using GameScore.App.Helpers;
using GameScore.Core.Models;
using GameScore.Infrastructure.Services;
using Microsoft.Win32;

namespace GameScore.App.Views;

public partial class ShareCardWindow : Window
{
    private readonly IReadOnlyList<GameEntry> _games;
    private readonly CoverCacheService _coverCache;
    private readonly bool _isSingleMode;
    private readonly string _listName;
    private readonly string _listDescription;
    private bool _isInitializing = true;
    private RenderTargetBitmap? _latestBitmap;

    private sealed record CountPreset(string Label, int Count, int Columns);

    private static readonly CountPreset[] CoverWallPresets =
    {
        new("TOP 9（3 × 3 九宫格）", 9, 3),
        new("TOP 12（4 × 3 封面墙）", 12, 4),
        new("TOP 16（4 × 4 封面墙）", 16, 4),
        new("TOP 20（5 × 4 封面墙）", 20, 5),
        new("TOP 6（3 × 2 精选）", 6, 3)
    };

    private static readonly CountPreset[] RankListPresets =
    {
        new("TOP 10 排行长图", 10, 1),
        new("TOP 15 排行长图", 15, 1),
        new("TOP 20 排行长图", 20, 1),
        new("TOP 30 排行长图", 30, 1),
        new("TOP 5 精选长图", 5, 1)
    };

    public ShareCardWindow(
        IReadOnlyList<GameEntry> games,
        CoverCacheService coverCache,
        string listName,
        string listDescription,
        bool isSingleGameMode)
    {
        InitializeComponent();
        DarkWindowHelper.ApplyDarkChrome(this, resizable: true);

        _games = games;
        _coverCache = coverCache;
        _isSingleMode = isSingleGameMode;
        _listName = listName;
        _listDescription = listDescription;

        StyleLightRadio.IsChecked = ThemeManager.IsLightTheme;
        StyleDarkRadio.IsChecked = !ThemeManager.IsLightTheme;

        if (_isSingleMode)
        {
            Title = $"分享评鉴卡 — {games.FirstOrDefault()?.Title}";
            TemplateSection.Visibility = Visibility.Visible;
            TplCoverWallRadio.Content = "评鉴卡";
            TplRankListRadio.Content = "长评长图";
            TplCoverWallRadio.IsChecked = true;
            CountSection.Visibility = Visibility.Collapsed;
            IncludeLongReviewCheck.Visibility = Visibility.Visible;
            var single = games.FirstOrDefault();
            if (single is not null && string.IsNullOrWhiteSpace(single.ShortReview) && !string.IsNullOrWhiteSpace(single.LongReview))
                IncludeLongReviewCheck.IsChecked = true;
        }
        else
        {
            Title = $"分享榜单海报 — {listName}";
            TplCoverWallRadio.IsChecked = true;
            PopulatePresets(isCoverWall: true);
        }

        _isInitializing = false;
        Loaded += async (_, _) =>
        {
            await EnsureCoversAndRenderAsync();
        };
    }

    private void PopulatePresets(bool isCoverWall)
    {
        bool prevInit = _isInitializing;
        _isInitializing = true;
        PresetCountBox.Items.Clear();
        var presets = isCoverWall ? CoverWallPresets : RankListPresets;
        foreach (var p in presets)
            PresetCountBox.Items.Add(new ComboBoxItem { Content = p.Label, Tag = p });
        PresetCountBox.SelectedIndex = 0;
        ShowShortReviewCheck.Visibility = isCoverWall ? Visibility.Collapsed : Visibility.Visible;
        _isInitializing = prevInit;
    }

    private SharePosterOptions BuildCurrentOptions()
    {
        var template = _isSingleMode
            ? (TplRankListRadio.IsChecked == true ? SharePosterTemplate.LongReviewPoster : SharePosterTemplate.SingleCard)
            : (TplRankListRadio.IsChecked == true ? SharePosterTemplate.RankList : SharePosterTemplate.CoverWall);

        var preset = (PresetCountBox.SelectedItem as ComboBoxItem)?.Tag as CountPreset;

        return new SharePosterOptions
        {
            Template = template,
            IsLightStyle = StyleLightRadio.IsChecked == true,
            ListName = _listName,
            ListDescription = _listDescription,
            MaxItems = preset?.Count ?? 9,
            Columns = preset?.Columns ?? 3,
            ShowScore = ShowScoreCheck.IsChecked == true,
            ShowPlatformYear = ShowPlatformYearCheck.IsChecked == true,
            ShowShortReview = ShowShortReviewCheck.IsChecked == true,
            IncludeLongReview = IncludeLongReviewCheck.IsChecked == true,
            ShowWatermark = ShowWatermarkCheck.IsChecked == true
        };
    }

    private async Task EnsureCoversAndRenderAsync()
    {
        PreviewMetaText.Text = "正在加载封面并渲染 2× 高清图...";
        CopyBtn.IsEnabled = false;
        SaveBtn.IsEnabled = false;

        try
        {
            var opts = BuildCurrentOptions();
            var needed = _isSingleMode ? _games.Take(1) : _games.Take(opts.MaxItems);
            await SharePosterRenderer.EnsureCoversCachedAsync(needed, _coverCache);
            RenderPreview(opts);
        }
        catch (Exception ex)
        {
            PreviewMetaText.Text = $"渲染出错：{ex.Message}";
        }
        finally
        {
            CopyBtn.IsEnabled = _latestBitmap is not null;
            SaveBtn.IsEnabled = _latestBitmap is not null;
        }
    }

    private void RenderPreview(SharePosterOptions? opts = null)
    {
        opts ??= BuildCurrentOptions();
        var visual = SharePosterRenderer.BuildPosterVisual(_games, opts);
        _latestBitmap = SharePosterRenderer.RenderToBitmap(visual, dpiScale: 2.0);
        PreviewImage.Source = _latestBitmap;
        PreviewMetaText.Text = $"高清 2× PNG  ·  {_latestBitmap.PixelWidth} × {_latestBitmap.PixelHeight} px";
        ActionStatusText.Visibility = Visibility.Collapsed;
    }

    private void OnOptionChanged(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;

        if (!_isSingleMode && (sender == TplCoverWallRadio || sender == TplRankListRadio))
        {
            PopulatePresets(TplCoverWallRadio.IsChecked == true);
        }
        else if (_isSingleMode && (sender == TplCoverWallRadio || sender == TplRankListRadio))
        {
            bool isLongReviewMode = TplRankListRadio.IsChecked == true;
            ShowShortReviewCheck.Visibility = isLongReviewMode ? Visibility.Collapsed : Visibility.Visible;
            IncludeLongReviewCheck.Visibility = isLongReviewMode ? Visibility.Collapsed : Visibility.Visible;
        }

        _ = EnsureCoversAndRenderAsync();
    }

    private void OnPresetCountChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing) return;
        _ = EnsureCoversAndRenderAsync();
    }

    private void OnCopyToClipboardClick(object sender, RoutedEventArgs e)
    {
        if (_latestBitmap is null) return;
        try
        {
            Clipboard.SetImage(_latestBitmap);
            ActionStatusText.Text = "✓ 已复制到剪贴板，可直接 Ctrl+V 粘贴发送！";
            ActionStatusText.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            DarkMessageDialog.ShowError(this, "复制失败", $"无法写入系统剪贴板：\n{ex.Message}");
        }
    }

    private void OnSavePngClick(object sender, RoutedEventArgs e)
    {
        if (_latestBitmap is null) return;
        var baseName = _isSingleMode
            ? (_games.FirstOrDefault()?.Title ?? "GameScore")
            : _listName;
        foreach (var ch in System.IO.Path.GetInvalidFileNameChars())
            baseName = baseName.Replace(ch, '_');

        var suffix = _isSingleMode && TplRankListRadio.IsChecked == true ? "_长评" : string.Empty;
        var dlg = new SaveFileDialog
        {
            Title = "保存分享海报为 PNG",
            Filter = "PNG 高清图片 (*.png)|*.png",
            FileName = $"GameScore_{baseName}{suffix}_{DateTime.Now:yyyyMMdd}.png"
        };

        if (dlg.ShowDialog(this) != true) return;
        try
        {
            SharePosterRenderer.SaveBitmapAsPng(_latestBitmap, dlg.FileName);
            ActionStatusText.Text = "✓ 高清 PNG 已保存！";
            ActionStatusText.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            DarkMessageDialog.ShowError(this, "保存失败", $"保存图片失败：\n{ex.Message}");
        }
    }
}
