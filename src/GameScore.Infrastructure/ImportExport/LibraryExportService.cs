using System.Text;
using System.Text.Json;
using GameScore.Core.Models;

namespace GameScore.Infrastructure.ImportExport;

public static class LibraryExportService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static async Task ExportToJsonAsync(string filePath, IEnumerable<GameEntry> games, CancellationToken ct = default)
    {
        var json = JsonSerializer.Serialize(games, JsonOptions);
        await File.WriteAllTextAsync(filePath, json, new UTF8Encoding(false), ct);
    }

    public static async Task ExportToCsvAsync(string filePath, IEnumerable<GameEntry> games, CancellationToken ct = default)
    {
        var sb = new StringBuilder();
        sb.AppendLine("游戏名,游玩版本正式名称,游玩年份,分数,游玩平台,游玩时长(小时),成就进度,首发平台,首发年份,备注,英文原名,短评,长评");
        foreach (var g in games)
        {
            sb.AppendLine(string.Join(",",
                EscapeCsv(g.Title),
                EscapeCsv(g.PlayedVersionTitle),
                EscapeCsv(g.PlayedVersionYear?.ToString() ?? string.Empty),
                EscapeCsv(g.DisplayScore),
                EscapeCsv(g.PlayedPlatforms),
                EscapeCsv(g.PlaytimeHours?.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty),
                EscapeCsv(g.AchievementsDisplay),
                EscapeCsv(g.OriginalPlatforms),
                EscapeCsv(g.OriginalReleaseYear?.ToString() ?? string.Empty),
                EscapeCsv(g.Notes),
                EscapeCsv(g.EnglishTitle),
                EscapeCsv(g.ShortReview),
                EscapeCsv(GameScore.Core.Services.RichReviewSerializer.ExtractPlainText(g.LongReview))));
        }

        await File.WriteAllTextAsync(filePath, sb.ToString(), new UTF8Encoding(true), ct);
    }

    private static string EscapeCsv(string? value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        if (value.Contains('"') || value.Contains(',') || value.Contains('\n') || value.Contains('\r'))
            return $"\"{value.Replace("\"", "\"\"")}\"";
        return value;
    }
}
