using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using GameScore.Core.Models;
using GameScore.Core.Services;
using GameScore.Infrastructure.Services;

namespace GameScore.App.Helpers;

public enum SharePosterTemplate
{
    SingleCard,
    LongReviewPoster,
    CoverWall,
    RankList
}

public sealed class SharePosterOptions
{
    public SharePosterTemplate Template { get; set; } = SharePosterTemplate.CoverWall;
    public bool IsLightStyle { get; set; }
    public string ListName { get; set; } = "我的游戏榜";
    public string ListDescription { get; set; } = string.Empty;
    public int MaxItems { get; set; } = 9;
    public int Columns { get; set; } = 3;
    public bool ShowScore { get; set; } = true;
    public bool ShowShortReview { get; set; } = true;
    public bool IncludeLongReview { get; set; }
    public bool ShowPlatformYear { get; set; } = true;
    public bool ShowWatermark { get; set; } = true;
}

public static class SharePosterRenderer
{
    private static readonly FontFamily UiFont = new("Microsoft YaHei UI, Segoe UI");

    private sealed record Palette(
        Color CanvasStart,
        Color CanvasEnd,
        SolidColorBrush CardBg,
        SolidColorBrush CardBorder,
        SolidColorBrush PillBg,
        SolidColorBrush TextPrimary,
        SolidColorBrush TextSecondary,
        SolidColorBrush TextMuted,
        SolidColorBrush TextReview,
        SolidColorBrush Accent,
        SolidColorBrush AccentSoftBg,
        SolidColorBrush AccentSoftFg,
        SolidColorBrush Gold,
        SolidColorBrush Logo);

    private static readonly Palette DarkPalette = new(
        CanvasStart: Color.FromRgb(11, 16, 24),
        CanvasEnd: Color.FromRgb(18, 25, 38),
        CardBg: Freeze(Color.FromRgb(22, 30, 45)),
        CardBorder: Freeze(Color.FromRgb(42, 54, 76)),
        PillBg: Freeze(Color.FromRgb(16, 22, 34)),
        TextPrimary: Freeze(Color.FromRgb(241, 245, 249)),
        TextSecondary: Freeze(Color.FromRgb(148, 163, 184)),
        TextMuted: Freeze(Color.FromRgb(100, 116, 139)),
        TextReview: Freeze(Color.FromRgb(208, 222, 242)),
        Accent: Freeze(Color.FromRgb(79, 140, 255)),
        AccentSoftBg: Freeze(Color.FromRgb(30, 48, 80)),
        AccentSoftFg: Freeze(Color.FromRgb(127, 176, 255)),
        Gold: Freeze(Color.FromRgb(245, 183, 79)),
        Logo: Freeze(Colors.White));

    private static readonly Palette LightPalette = new(
        CanvasStart: Color.FromRgb(245, 247, 251),
        CanvasEnd: Color.FromRgb(236, 241, 248),
        CardBg: Freeze(Colors.White),
        CardBorder: Freeze(Color.FromRgb(216, 224, 236)),
        PillBg: Freeze(Color.FromRgb(244, 247, 251)),
        TextPrimary: Freeze(Color.FromRgb(15, 23, 42)),
        TextSecondary: Freeze(Color.FromRgb(71, 85, 105)),
        TextMuted: Freeze(Color.FromRgb(100, 116, 139)),
        TextReview: Freeze(Color.FromRgb(51, 65, 85)),
        Accent: Freeze(Color.FromRgb(37, 99, 235)),
        AccentSoftBg: Freeze(Color.FromRgb(219, 234, 254)),
        AccentSoftFg: Freeze(Color.FromRgb(29, 78, 216)),
        Gold: Freeze(Color.FromRgb(180, 83, 9)),
        Logo: Freeze(Color.FromRgb(17, 24, 39)));

    private static SolidColorBrush Freeze(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    public static async Task EnsureCoversCachedAsync(
        IEnumerable<GameEntry> entries,
        CoverCacheService coverCache,
        CancellationToken ct = default)
    {
        var tasks = entries
            .Where(e => (string.IsNullOrWhiteSpace(e.LocalCoverPath) || !File.Exists(e.LocalCoverPath))
                        && !string.IsNullOrWhiteSpace(e.CoverUrl))
            .Take(25)
            .Select(async e =>
            {
                var local = await coverCache.DownloadAndCacheAsync(e.CoverUrl, ct);
                if (!string.IsNullOrWhiteSpace(local))
                    e.LocalCoverPath = local;
            });

        await Task.WhenAll(tasks);
    }

    public static FrameworkElement BuildPosterVisual(
        IReadOnlyList<GameEntry> games,
        SharePosterOptions options)
    {
        var pal = options.IsLightStyle ? LightPalette : DarkPalette;
        return options.Template switch
        {
            SharePosterTemplate.SingleCard => BuildSingleCardVisual(games.FirstOrDefault() ?? new GameEntry(), options, pal),
            SharePosterTemplate.LongReviewPoster => BuildLongReviewPosterVisual(games.FirstOrDefault() ?? new GameEntry(), options, pal),
            SharePosterTemplate.CoverWall => BuildCoverWallVisual(games, options, pal),
            _ => BuildRankListVisual(games, options, pal)
        };
    }

    public static RenderTargetBitmap RenderToBitmap(FrameworkElement visual, double dpiScale = 2.0)
    {
        TextOptions.SetTextFormattingMode(visual, TextFormattingMode.Ideal);
        TextOptions.SetTextRenderingMode(visual, TextRenderingMode.ClearType);
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);

        visual.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var desired = visual.DesiredSize;
        double width = Math.Ceiling(Math.Max(1, desired.Width));
        double height = Math.Ceiling(Math.Max(1, desired.Height));

        visual.Arrange(new Rect(0, 0, width, height));
        visual.UpdateLayout();

        // Guard against DirectX/WIC max texture height on very long articles
        const double maxPixelDim = 14000.0;
        double effectiveScale = dpiScale;
        if (height * effectiveScale > maxPixelDim)
            effectiveScale = Math.Max(1.0, maxPixelDim / height);
        if (width * effectiveScale > maxPixelDim)
            effectiveScale = Math.Min(effectiveScale, Math.Max(1.0, maxPixelDim / width));

        int pixelW = Math.Max(1, (int)Math.Round(width * effectiveScale));
        int pixelH = Math.Max(1, (int)Math.Round(height * effectiveScale));

        var rtb = new RenderTargetBitmap(pixelW, pixelH, 96.0 * effectiveScale, 96.0 * effectiveScale, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();
        return rtb;
    }

    public static void SaveBitmapAsPng(BitmapSource bitmap, string filePath)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var fs = File.Create(filePath);
        encoder.Save(fs);
    }

    private static FrameworkElement BuildSingleCardVisual(GameEntry g, SharePosterOptions opt, Palette pal)
    {
        var root = CreatePosterCanvas(640, pal, new Thickness(32));
        var stack = new StackPanel();
        root.Child = stack;

        // Top hero card
        var heroCard = new Border
        {
            Background = pal.CardBg,
            BorderBrush = pal.CardBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(18),
            Padding = new Thickness(24)
        };
        if (opt.IsLightStyle)
        {
            heroCard.Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 22, ShadowDepth = 4, Opacity = 0.08 };
        }

        var heroStack = new StackPanel();
        heroCard.Child = heroStack;

        var topGrid = new Grid();
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(176) });
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // Cover poster
        var coverBox = CreateCoverBorder(g, 176, 248, 12, 360, pal);
        coverBox.Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 18, ShadowDepth = 4, Opacity = opt.IsLightStyle ? 0.22 : 0.45 };
        Grid.SetColumn(coverBox, 0);
        topGrid.Children.Add(coverBox);

        // Meta right column
        var metaGrid = new Grid { Height = 248 };
        metaGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        metaGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        metaGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetColumn(metaGrid, 2);

        var titleStack = new StackPanel();
        titleStack.Children.Add(new TextBlock
        {
            Text = g.Title,
            FontFamily = UiFont,
            FontSize = 25,
            FontWeight = FontWeights.Bold,
            Foreground = pal.TextPrimary,
            TextWrapping = TextWrapping.Wrap,
            MaxHeight = 76,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        if (!string.IsNullOrWhiteSpace(g.EnglishTitle))
        {
            titleStack.Children.Add(new TextBlock
            {
                Text = g.EnglishTitle,
                FontFamily = UiFont,
                FontSize = 13.5,
                Foreground = pal.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 5, 0, 0),
                MaxHeight = 40,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
        }
        Grid.SetRow(titleStack, 0);
        metaGrid.Children.Add(titleStack);

        if (opt.ShowScore)
        {
            var scoreText = new TextBlock
            {
                Text = g.DisplayScore,
                FontFamily = UiFont,
                FontSize = 56,
                FontWeight = FontWeights.Bold,
                Foreground = GetScoreBrush(g.EffectiveScore, opt.IsLightStyle),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetRow(scoreText, 1);
            metaGrid.Children.Add(scoreText);
        }

        if (opt.ShowPlatformYear)
        {
            var bottomMeta = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
            var pfRow = new WrapPanel { Orientation = Orientation.Horizontal };
            if (!string.IsNullOrWhiteSpace(g.PlayedPlatforms))
            {
                pfRow.Children.Add(CreatePill(g.PlayedPlatforms, pal.AccentSoftBg, pal.AccentSoftFg, 13, FontWeights.SemiBold, new Thickness(0, 0, 8, 0)));
            }
            if (g.PlayedVersionYear.HasValue)
            {
                pfRow.Children.Add(CreatePill(g.PlayedVersionYear.Value.ToString(), pal.PillBg, pal.TextSecondary, 13, FontWeights.SemiBold));
            }
            bottomMeta.Children.Add(pfRow);

            if (!string.IsNullOrWhiteSpace(g.PlayedVersionTitle) &&
                !string.Equals(g.PlayedVersionTitle, g.EnglishTitle, StringComparison.OrdinalIgnoreCase))
            {
                bottomMeta.Children.Add(new TextBlock
                {
                    Text = g.PlayedVersionTitle,
                    FontFamily = UiFont,
                    FontSize = 11.5,
                    Foreground = pal.TextMuted,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 7, 0, 0)
                });
            }
            Grid.SetRow(bottomMeta, 2);
            metaGrid.Children.Add(bottomMeta);
        }

        topGrid.Children.Add(metaGrid);
        heroStack.Children.Add(topGrid);

        // Origin release bar
        if (opt.ShowPlatformYear &&
            (!string.IsNullOrWhiteSpace(g.OriginalTitle) || !string.IsNullOrWhiteSpace(g.OriginalPlatforms) || g.OriginalReleaseYear.HasValue))
        {
            var origBorder = new Border
            {
                Background = pal.PillBg,
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 10, 14, 10),
                Margin = new Thickness(0, 18, 0, 0)
            };
            var origStack = new StackPanel();
            origStack.Children.Add(new TextBlock
            {
                Text = "最早发售原版",
                FontFamily = UiFont,
                FontSize = 11,
                Foreground = pal.TextMuted
            });
            var origWrap = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            origWrap.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(g.OriginalTitle) ? g.EnglishTitle : g.OriginalTitle,
                FontFamily = UiFont,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = pal.TextPrimary,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 2)
            });
            if (!string.IsNullOrWhiteSpace(g.OriginalPlatforms))
                origWrap.Children.Add(CreatePill(g.OriginalPlatforms, pal.CardBg, pal.Gold, 11.5, FontWeights.SemiBold, new Thickness(0, 0, 6, 2)));
            if (g.OriginalReleaseYear.HasValue)
                origWrap.Children.Add(CreatePill(g.OriginalReleaseYear.Value.ToString(), pal.CardBg, pal.TextSecondary, 11.5, FontWeights.SemiBold, new Thickness(0, 0, 0, 2)));
            origStack.Children.Add(origWrap);
            origBorder.Child = origStack;
            heroStack.Children.Add(origBorder);
        }

        // Short & optional Long review quote section
        bool hasShort = opt.ShowShortReview && !string.IsNullOrWhiteSpace(g.ShortReview);
        bool hasLong = opt.IncludeLongReview && !string.IsNullOrWhiteSpace(g.LongReview);
        if (hasShort || hasLong)
        {
            var quoteBox = new Border
            {
                Background = pal.PillBg,
                BorderBrush = pal.Accent,
                BorderThickness = new Thickness(3, 0, 0, 0),
                CornerRadius = new CornerRadius(0, 10, 10, 0),
                Padding = new Thickness(16, 13, 16, 13),
                Margin = new Thickness(0, 16, 0, 0)
            };
            var qStack = new StackPanel();
            if (hasShort)
            {
                qStack.Children.Add(new TextBlock
                {
                    Text = $"“ {g.ShortReview.Trim()} ”",
                    FontFamily = UiFont,
                    FontSize = 14.5,
                    FontWeight = FontWeights.Medium,
                    Foreground = pal.TextPrimary,
                    TextWrapping = TextWrapping.Wrap,
                    LineHeight = 23
                });
            }
            if (hasLong)
            {
                var excerpt = RichReviewSerializer.ExtractPlainText(g.LongReview).Trim();
                if (excerpt.Length > 520) excerpt = excerpt[..520].TrimEnd() + "...";
                qStack.Children.Add(new TextBlock
                {
                    Text = excerpt,
                    FontFamily = UiFont,
                    FontSize = 12.5,
                    Foreground = pal.TextReview,
                    TextWrapping = TextWrapping.Wrap,
                    LineHeight = 21,
                    Margin = new Thickness(0, hasShort ? 10 : 0, 0, 0)
                });
            }
            quoteBox.Child = qStack;
            heroStack.Children.Add(quoteBox);
        }

        stack.Children.Add(heroCard);

        if (opt.ShowWatermark)
        {
            stack.Children.Add(CreateFooter(opt.ListName, pal, new Thickness(4, 18, 4, 0)));
        }

        return root;
    }

    private static FrameworkElement BuildLongReviewPosterVisual(GameEntry g, SharePosterOptions opt, Palette pal)
    {
        var root = CreatePosterCanvas(700, pal, new Thickness(32));
        var outerStack = new StackPanel();
        root.Child = outerStack;

        var articleCard = new Border
        {
            Background = pal.CardBg,
            BorderBrush = pal.CardBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(18),
            Padding = new Thickness(28, 26, 28, 28)
        };
        if (opt.IsLightStyle)
        {
            articleCard.Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 22, ShadowDepth = 4, Opacity = 0.08 };
        }

        var cardStack = new StackPanel();
        articleCard.Child = cardStack;

        // 1. Compact Game Header (Cover + Basic Info + Optional Score)
        var headerGrid = new Grid();
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(92) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var coverBox = CreateCoverBorder(g, 92, 128, 10, 260, pal);
        coverBox.Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 14, ShadowDepth = 3, Opacity = opt.IsLightStyle ? 0.2 : 0.4 };
        Grid.SetColumn(coverBox, 0);
        headerGrid.Children.Add(coverBox);

        var infoStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        infoStack.Children.Add(new TextBlock
        {
            Text = g.Title,
            FontFamily = UiFont,
            FontSize = 22,
            FontWeight = FontWeights.Bold,
            Foreground = pal.TextPrimary,
            TextWrapping = TextWrapping.Wrap,
            MaxHeight = 64,
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        if (!string.IsNullOrWhiteSpace(g.EnglishTitle))
        {
            infoStack.Children.Add(new TextBlock
            {
                Text = g.EnglishTitle,
                FontFamily = UiFont,
                FontSize = 12.5,
                Foreground = pal.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0),
                MaxHeight = 36,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
        }

        var pillsRow = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        if (opt.ShowPlatformYear)
        {
            if (!string.IsNullOrWhiteSpace(g.PlayedPlatforms))
                pillsRow.Children.Add(CreatePill(g.PlayedPlatforms, pal.AccentSoftBg, pal.AccentSoftFg, 11.5, FontWeights.SemiBold, new Thickness(0, 0, 6, 4)));
            if (g.PlayedVersionYear.HasValue)
                pillsRow.Children.Add(CreatePill(g.PlayedVersionYear.Value.ToString(), pal.PillBg, pal.TextSecondary, 11.5, FontWeights.SemiBold, new Thickness(0, 0, 6, 4)));
        }
        if (!string.IsNullOrWhiteSpace(g.PlaytimeDisplay))
            pillsRow.Children.Add(CreatePill(g.PlaytimeDisplay, pal.PillBg, pal.TextSecondary, 11.5, FontWeights.Medium, new Thickness(0, 0, 6, 4)));
        if (!string.IsNullOrWhiteSpace(g.AchievementsDisplay))
            pillsRow.Children.Add(CreatePill($"成就 {g.AchievementsDisplay}", pal.PillBg, g.IsAllAchievementsUnlocked ? pal.Gold : pal.TextSecondary, 11.5, FontWeights.Medium, new Thickness(0, 0, 0, 4)));

        if (pillsRow.Children.Count > 0)
            infoStack.Children.Add(pillsRow);

        Grid.SetColumn(infoStack, 2);
        headerGrid.Children.Add(infoStack);

        if (opt.ShowScore)
        {
            var scoreBadge = new Border
            {
                Background = pal.PillBg,
                BorderBrush = pal.CardBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(16, 10, 16, 10),
                Margin = new Thickness(14, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            var scoreStack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            scoreStack.Children.Add(new TextBlock
            {
                Text = g.DisplayScore,
                FontFamily = UiFont,
                FontSize = 36,
                FontWeight = FontWeights.Bold,
                Foreground = GetScoreBrush(g.EffectiveScore, opt.IsLightStyle),
                HorizontalAlignment = HorizontalAlignment.Center
            });
            scoreBadge.Child = scoreStack;
            Grid.SetColumn(scoreBadge, 3);
            headerGrid.Children.Add(scoreBadge);
        }

        cardStack.Children.Add(headerGrid);

        // 2. Editorial Section Divider
        var dividerRow = new Grid { Margin = new Thickness(0, 20, 0, 18) };
        dividerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        dividerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        dividerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var tagPill = CreatePill("长评", pal.AccentSoftBg, pal.AccentSoftFg, 11.5, FontWeights.SemiBold);
        Grid.SetColumn(tagPill, 0);
        dividerRow.Children.Add(tagPill);

        var line = new Border
        {
            Height = 1,
            Background = pal.CardBorder,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 12, 0)
        };
        Grid.SetColumn(line, 1);
        dividerRow.Children.Add(line);

        var charCount = RichReviewSerializer.GetPlainTextLength(g.LongReview);
        var countLabel = new TextBlock
        {
            Text = $"{charCount} 字",
            FontFamily = UiFont,
            FontSize = 11.5,
            Foreground = pal.TextMuted,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(countLabel, 2);
        dividerRow.Children.Add(countLabel);

        cardStack.Children.Add(dividerRow);

        // 3. Full Rich-Text Long Review Content
        var parsedDoc = RichReviewSerializer.Parse(g.LongReview);
        bool hasAnyText = parsedDoc.Blocks.Any(b => b.Runs.Any(r => !string.IsNullOrWhiteSpace(r.Text)));

        if (!hasAnyText)
        {
            cardStack.Children.Add(new TextBlock
            {
                Text = "暂无长评内容，请先在详情页「长评」中撰写后再分享。",
                FontFamily = UiFont,
                FontSize = 14,
                Foreground = pal.TextMuted,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 28, 0, 28)
            });
        }
        else
        {
            var bodyStack = new StackPanel();
            for (int i = 0; i < parsedDoc.Blocks.Count; i++)
            {
                var block = parsedDoc.Blocks[i];
                bool isEmptyBlock = block.Runs.Count == 0 || block.Runs.All(r => string.IsNullOrEmpty(r.Text));
                if (isEmptyBlock)
                {
                    bodyStack.Children.Add(new Border { Height = 10 });
                    continue;
                }

                var tb = new TextBlock
                {
                    FontFamily = UiFont,
                    TextWrapping = TextWrapping.Wrap
                };

                double baseSize = RichReviewSerializer.GetDefaultFontSizeForBlock(block.Type);
                switch (block.Type)
                {
                    case "h1":
                        tb.FontSize = 21;
                        tb.FontWeight = FontWeights.Bold;
                        tb.Foreground = pal.TextPrimary;
                        tb.LineHeight = 30;
                        tb.Margin = new Thickness(0, i == 0 ? 0 : 14, 0, 8);
                        break;
                    case "h2":
                        tb.FontSize = 17.5;
                        tb.FontWeight = FontWeights.Bold;
                        tb.Foreground = pal.TextPrimary;
                        tb.LineHeight = 26;
                        tb.Margin = new Thickness(0, i == 0 ? 0 : 12, 0, 6);
                        break;
                    case "h3":
                        tb.FontSize = 15.5;
                        tb.FontWeight = FontWeights.SemiBold;
                        tb.Foreground = pal.TextPrimary;
                        tb.LineHeight = 24;
                        tb.Margin = new Thickness(0, i == 0 ? 0 : 10, 0, 5);
                        break;
                    case "quote":
                        tb.FontSize = 13.5;
                        tb.FontStyle = FontStyles.Italic;
                        tb.Foreground = pal.TextSecondary;
                        tb.LineHeight = 23;
                        break;
                    default:
                        tb.FontSize = 14.5;
                        tb.Foreground = pal.TextReview;
                        tb.LineHeight = 25;
                        tb.Margin = new Thickness(0, 0, 0, 9);
                        break;
                }

                foreach (var runModel in block.Runs)
                {
                    var run = new Run(runModel.Text);
                    if (runModel.Bold)
                        run.FontWeight = FontWeights.Bold;
                    if (runModel.Italic)
                        run.FontStyle = FontStyles.Italic;
                    if (runModel.Underline)
                        run.TextDecorations = TextDecorations.Underline;
                    if (runModel.FontSize.HasValue && runModel.FontSize.Value >= 10 && runModel.FontSize.Value <= 48)
                    {
                        run.FontSize = runModel.FontSize.Value;
                        if (runModel.FontSize.Value > baseSize)
                            tb.LineHeight = Math.Max(tb.LineHeight, runModel.FontSize.Value * 1.55);
                    }
                    if (!string.IsNullOrWhiteSpace(runModel.Color))
                    {
                        try
                        {
                            if (ColorConverter.ConvertFromString(runModel.Color) is Color c)
                                run.Foreground = Freeze(c);
                        }
                        catch
                        {
                            // Ignore malformed color
                        }
                    }
                    tb.Inlines.Add(run);
                }

                if (block.Type == "quote")
                {
                    var quoteBorder = new Border
                    {
                        Background = pal.PillBg,
                        BorderBrush = pal.Accent,
                        BorderThickness = new Thickness(3, 0, 0, 0),
                        CornerRadius = new CornerRadius(0, 8, 8, 0),
                        Padding = new Thickness(14, 10, 14, 10),
                        Margin = new Thickness(0, 4, 0, 11),
                        Child = tb
                    };
                    bodyStack.Children.Add(quoteBorder);
                }
                else
                {
                    bodyStack.Children.Add(tb);
                }
            }
            cardStack.Children.Add(bodyStack);
        }

        outerStack.Children.Add(articleCard);

        if (opt.ShowWatermark)
        {
            outerStack.Children.Add(CreateFooter(opt.ListName, pal, new Thickness(4, 18, 4, 0)));
        }

        return root;
    }

    private static FrameworkElement BuildCoverWallVisual(IReadOnlyList<GameEntry> games, SharePosterOptions opt, Palette pal)
    {
        int cols = Math.Clamp(opt.Columns, 3, 5);
        int limit = Math.Clamp(opt.MaxItems, 1, 25);
        var items = games.Take(limit).ToList();

        const double cardW = 172;
        const double gap = 14;
        double contentW = cols * cardW + (cols - 1) * gap;
        double canvasW = contentW + 64;

        var root = CreatePosterCanvas(canvasW, pal, new Thickness(32));
        var stack = new StackPanel();
        root.Child = stack;

        // Poster Header
        var badge = $"TOP {items.Count}";
        stack.Children.Add(CreateListHeader(opt.ListName, opt.ListDescription, badge, pal));

        // Cover Grid
        var grid = new UniformGrid { Columns = cols, Margin = new Thickness(0, 20, 0, 0) };
        int rank = 1;
        foreach (var g in items)
        {
            int curRank = g.HasEffectiveScore ? rank++ : 0;
            var card = new Border
            {
                Width = cardW,
                Background = pal.CardBg,
                BorderBrush = pal.CardBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                ClipToBounds = true,
                Margin = new Thickness(0, 0, gap, gap)
            };
            if (opt.IsLightStyle)
            {
                card.Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 14, ShadowDepth = 3, Opacity = 0.08 };
            }

            var cardGrid = new Grid();
            cardGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(212) });
            cardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Top cover + dark translucent overlays
            var imgHost = new Grid { ClipToBounds = true };
            imgHost.Children.Add(CreateCoverContent(g, 260, pal));

            // Bottom subtle gradient scrim on cover
            var scrim = new Border
            {
                Height = 46,
                VerticalAlignment = VerticalAlignment.Bottom,
                Background = new LinearGradientBrush(
                    Color.FromArgb(0, 12, 16, 24),
                    Color.FromArgb(215, 12, 16, 24),
                    90)
            };
            imgHost.Children.Add(scrim);

            // Rank pill top-left
            if (curRank > 0)
            {
                imgHost.Children.Add(new Border
                {
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(8),
                    Background = Freeze(Color.FromArgb(210, 15, 20, 28)),
                    CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(6, 2, 6, 2),
                    Child = new TextBlock
                    {
                        Text = $"#{curRank}",
                        FontFamily = UiFont,
                        FontSize = 11,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = Freeze(Color.FromRgb(226, 232, 240))
                    }
                });
            }

            // Score pill top-right (always dark-surface high-contrast palette!)
            if (opt.ShowScore)
            {
                imgHost.Children.Add(new Border
                {
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(8),
                    Background = Freeze(Color.FromArgb(230, 15, 20, 28)),
                    BorderBrush = Freeze(Color.FromRgb(58, 73, 99)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(7, 2, 7, 2),
                    Child = new TextBlock
                    {
                        Text = g.DisplayScore,
                        FontFamily = UiFont,
                        FontSize = 13,
                        FontWeight = FontWeights.Bold,
                        Foreground = GetScoreBrush(g.EffectiveScore, isLightBg: false)
                    }
                });
            }

            // Platform pill bottom-left
            if (opt.ShowPlatformYear && !string.IsNullOrWhiteSpace(g.PlayedPlatforms))
            {
                imgHost.Children.Add(new Border
                {
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(8),
                    Background = Freeze(Color.FromArgb(210, 15, 20, 28)),
                    CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(6, 2, 6, 2),
                    Child = new TextBlock
                    {
                        Text = g.PlayedPlatforms,
                        FontFamily = UiFont,
                        FontSize = 10.5,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = Freeze(Color.FromRgb(127, 176, 255))
                    }
                });
            }

            Grid.SetRow(imgHost, 0);
            cardGrid.Children.Add(imgHost);

            // Title + Year footer
            var meta = new StackPanel { Margin = new Thickness(10, 9, 10, 10) };
            meta.Children.Add(new TextBlock
            {
                Text = g.Title,
                FontFamily = UiFont,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = pal.TextPrimary,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            if (opt.ShowPlatformYear && g.PlayedVersionYear.HasValue)
            {
                meta.Children.Add(new TextBlock
                {
                    Text = g.PlayedVersionYear.Value.ToString(),
                    FontFamily = UiFont,
                    FontSize = 11,
                    Foreground = pal.TextMuted,
                    Margin = new Thickness(0, 2, 0, 0)
                });
            }
            Grid.SetRow(meta, 1);
            cardGrid.Children.Add(meta);

            card.Child = cardGrid;
            grid.Children.Add(card);
        }

        // Wrap UniformGrid with negative right/bottom margin so edges align cleanly
        var gridWrapper = new Border { Margin = new Thickness(0, 0, -gap, -gap), Child = grid };
        stack.Children.Add(gridWrapper);

        if (opt.ShowWatermark)
        {
            stack.Children.Add(CreateFooter($"共收录 {games.Count} 款游戏 · 展示前 {items.Count} 款", pal, new Thickness(2, 22, 2, 0)));
        }

        return root;
    }

    private static FrameworkElement BuildRankListVisual(IReadOnlyList<GameEntry> games, SharePosterOptions opt, Palette pal)
    {
        int limit = Math.Clamp(opt.MaxItems, 1, 50);
        var items = games.Take(limit).ToList();

        var root = CreatePosterCanvas(680, pal, new Thickness(32));
        var stack = new StackPanel();
        root.Child = stack;

        var rated = items.Where(x => x.Score.HasValue).Select(x => x.Score!.Value).ToList();
        var badge = rated.Count > 0 ? $"TOP {items.Count} · 均分 {rated.Average():0.#}" : $"TOP {items.Count}";
        stack.Children.Add(CreateListHeader(opt.ListName, opt.ListDescription, badge, pal));

        var listStack = new StackPanel { Margin = new Thickness(0, 18, 0, 0) };
        int rank = 1;
        foreach (var g in items)
        {
            int curRank = g.HasEffectiveScore ? rank++ : 0;
            var rowCard = new Border
            {
                Background = pal.CardBg,
                BorderBrush = pal.CardBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(14, 11, 14, 11),
                Margin = new Thickness(0, 0, 0, 8)
            };

            var rowGrid = new Grid();
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
            if (opt.ShowScore)
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(68) });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            if (opt.ShowPlatformYear)
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            int col = 0;

            var rankTxt = new TextBlock
            {
                Text = curRank > 0 ? $"#{curRank}" : "-",
                FontFamily = UiFont,
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                Foreground = curRank is >= 1 and <= 3 ? pal.Gold : pal.TextMuted,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(rankTxt, col++);
            rowGrid.Children.Add(rankTxt);

            if (opt.ShowScore)
            {
                var scoreBox = new Border
                {
                    Width = 56,
                    Height = 46,
                    Background = pal.PillBg,
                    CornerRadius = new CornerRadius(8),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new Viewbox
                    {
                        StretchDirection = StretchDirection.DownOnly,
                        Margin = new Thickness(5, 3, 5, 3),
                        Child = new TextBlock
                        {
                            Text = g.DisplayScore,
                            FontFamily = UiFont,
                            FontSize = 19,
                            FontWeight = FontWeights.Bold,
                            Foreground = GetScoreBrush(g.EffectiveScore, opt.IsLightStyle)
                        }
                    }
                };
                Grid.SetColumn(scoreBox, col++);
                rowGrid.Children.Add(scoreBox);
            }

            var thumb = CreateCoverBorder(g, 42, 56, 6, 110, pal);
            thumb.HorizontalAlignment = HorizontalAlignment.Left;
            Grid.SetColumn(thumb, col++);
            rowGrid.Children.Add(thumb);

            var textCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 12, 0) };
            textCol.Children.Add(new TextBlock
            {
                Text = opt.ShowPlatformYear ? g.DisplayTitleWithYear : g.Title,
                FontFamily = UiFont,
                FontSize = 14.5,
                FontWeight = FontWeights.Bold,
                Foreground = pal.TextPrimary,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            if (!string.IsNullOrWhiteSpace(g.EnglishTitle))
            {
                textCol.Children.Add(new TextBlock
                {
                    Text = g.EnglishTitle,
                    FontFamily = UiFont,
                    FontSize = 11.5,
                    Foreground = pal.TextSecondary,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 2, 0, 0)
                });
            }
            if (opt.ShowShortReview && !string.IsNullOrWhiteSpace(g.ShortReview))
            {
                textCol.Children.Add(new TextBlock
                {
                    Text = g.ShortReview.Trim(),
                    FontFamily = UiFont,
                    FontSize = 12,
                    Foreground = pal.TextReview,
                    TextWrapping = TextWrapping.Wrap,
                    MaxHeight = 38,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 4, 0, 0)
                });
            }
            Grid.SetColumn(textCol, col++);
            rowGrid.Children.Add(textCol);

            if (opt.ShowPlatformYear && !string.IsNullOrWhiteSpace(g.PlayedPlatforms))
            {
                var pfPill = CreatePill(g.PlayedPlatforms, pal.AccentSoftBg, pal.AccentSoftFg, 11.5, FontWeights.SemiBold);
                pfPill.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(pfPill, col);
                rowGrid.Children.Add(pfPill);
            }

            rowCard.Child = rowGrid;
            listStack.Children.Add(rowCard);
        }

        stack.Children.Add(listStack);

        if (opt.ShowWatermark)
        {
            stack.Children.Add(CreateFooter($"共收录 {games.Count} 款游戏 · 展示前 {items.Count} 款", pal, new Thickness(4, 14, 4, 0)));
        }

        return root;
    }

    private static Border CreatePosterCanvas(double width, Palette pal, Thickness padding)
    {
        return new Border
        {
            Width = width,
            Padding = padding,
            Background = new LinearGradientBrush(pal.CanvasStart, pal.CanvasEnd, new Point(0, 0), new Point(1, 1))
        };
    }

    private static Grid CreateListHeader(string title, string description, string badgeText, Palette pal)
    {
        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
        var titleRow = new WrapPanel { Orientation = Orientation.Horizontal };
        titleRow.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(title) ? "我的游戏榜" : title,
            FontFamily = UiFont,
            FontSize = 26,
            FontWeight = FontWeights.Bold,
            Foreground = pal.TextPrimary,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0)
        });
        titleRow.Children.Add(CreatePill(badgeText, pal.AccentSoftBg, pal.AccentSoftFg, 12, FontWeights.SemiBold));
        left.Children.Add(titleRow);

        if (!string.IsNullOrWhiteSpace(description))
        {
            left.Children.Add(new TextBlock
            {
                Text = description,
                FontFamily = UiFont,
                FontSize = 13,
                Foreground = pal.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 6, 0, 0)
            });
        }

        Grid.SetColumn(left, 0);
        header.Children.Add(left);

        var logo = CreateVectorGLogo(30, pal.Logo);
        logo.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(logo, 1);
        header.Children.Add(logo);

        return header;
    }

    private static Grid CreateFooter(string rightCaption, Palette pal, Thickness margin)
    {
        var footer = new Grid { Margin = margin };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var brand = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        brand.Children.Add(CreateVectorGLogo(16, pal.Logo));
        brand.Children.Add(new TextBlock
        {
            Text = "GameScore",
            FontFamily = UiFont,
            FontSize = 12.5,
            FontWeight = FontWeights.Bold,
            Foreground = pal.TextSecondary,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(7, 0, 0, 0)
        });
        Grid.SetColumn(brand, 0);
        footer.Children.Add(brand);

        var right = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(rightCaption)
                ? DateTime.Now.ToString("yyyy.MM.dd")
                : $"{rightCaption}  ·  {DateTime.Now:yyyy.MM.dd}",
            FontFamily = UiFont,
            FontSize = 11.5,
            Foreground = pal.TextMuted,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(right, 1);
        footer.Children.Add(right);

        return footer;
    }

    private static Viewbox CreateVectorGLogo(double size, Brush brush)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };
        canvas.Children.Add(new System.Windows.Shapes.Path
        {
            Stroke = brush,
            StrokeThickness = 4.2,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            Data = Geometry.Parse("M 18.0 6.0 A 8.5 8.5 0 1 0 20.5 12.0 L 12.8 12.0")
        });
        return new Viewbox { Width = size, Height = size, Stretch = Stretch.Uniform, Child = canvas };
    }

    private static Border CreatePill(string text, Brush bg, Brush fg, double fontSize, FontWeight weight, Thickness margin = default)
    {
        return new Border
        {
            Background = bg,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(9, 3, 9, 3),
            Margin = margin,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = text,
                FontFamily = UiFont,
                FontSize = fontSize,
                FontWeight = weight,
                Foreground = fg
            }
        };
    }

    private static Border CreateCoverBorder(GameEntry g, double width, double height, double cornerRadius, int decodeWidth, Palette pal)
    {
        return new Border
        {
            Width = width,
            Height = height,
            CornerRadius = new CornerRadius(cornerRadius),
            Background = pal.PillBg,
            ClipToBounds = true,
            Child = CreateCoverContent(g, decodeWidth, pal)
        };
    }

    private static UIElement CreateCoverContent(GameEntry g, int decodeWidth, Palette pal)
    {
        var bmp = LoadLocalCover(g.LocalCoverPath, decodeWidth);
        if (bmp is not null)
        {
            var img = new Image
            {
                Source = bmp,
                Stretch = Stretch.UniformToFill
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            return img;
        }

        var fallback = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(10) };
        fallback.Children.Add(new TextBlock { Text = "🎮", FontSize = 26, HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0.45 });
        fallback.Children.Add(new TextBlock
        {
            Text = g.Title,
            FontFamily = UiFont,
            FontSize = 11.5,
            Foreground = pal.TextMuted,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 0)
        });
        return new Border { Background = pal.PillBg, Child = fallback };
    }

    private static BitmapImage? LoadLocalCover(string? localPath, int decodeWidth)
    {
        if (string.IsNullOrWhiteSpace(localPath) || !File.Exists(localPath))
            return null;

        try
        {
            var bytes = File.ReadAllBytes(localPath);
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
        catch
        {
            return null;
        }
    }

    private static SolidColorBrush GetScoreBrush(double? score, bool isLightBg)
    {
        if (score.HasValue)
        {
            if (score.Value >= 90) return isLightBg ? Freeze(Color.FromRgb(217, 119, 6)) : Freeze(Color.FromRgb(245, 183, 79));
            if (score.Value >= 80) return isLightBg ? Freeze(Color.FromRgb(5, 150, 105)) : Freeze(Color.FromRgb(74, 210, 149));
            if (score.Value >= 70) return isLightBg ? Freeze(Color.FromRgb(37, 99, 235)) : Freeze(Color.FromRgb(96, 165, 250));
            return isLightBg ? Freeze(Color.FromRgb(234, 88, 12)) : Freeze(Color.FromRgb(240, 128, 100));
        }
        return isLightBg ? Freeze(Color.FromRgb(100, 116, 139)) : Freeze(Color.FromRgb(130, 148, 174));
    }
}
