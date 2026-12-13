using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GameScore.Core.Services;

public sealed class RichReviewDocument
{
    [JsonPropertyName("b")]
    public List<RichReviewBlock> Blocks { get; set; } = new();
}

public sealed class RichReviewBlock
{
    /// <summary>
    /// Block style: "p" (正文), "h1" (一级标题), "h2" (二级标题), "h3" (三级标题), "quote" (引用).
    /// </summary>
    [JsonPropertyName("t")]
    public string Type { get; set; } = "p";

    [JsonPropertyName("r")]
    public List<RichReviewRun> Runs { get; set; } = new();
}

public sealed class RichReviewRun
{
    [JsonPropertyName("x")]
    public string Text { get; set; } = string.Empty;

    [JsonPropertyName("b")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Bold { get; set; }

    [JsonPropertyName("i")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Italic { get; set; }

    [JsonPropertyName("u")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Underline { get; set; }

    [JsonPropertyName("s")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? FontSize { get; set; }

    [JsonPropertyName("c")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Color { get; set; }
}

public static class RichReviewSerializer
{
    public const string Prefix = "GS_RICH_V1:";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static bool IsRichFormat(string? raw) =>
        !string.IsNullOrEmpty(raw) && raw.StartsWith(Prefix, StringComparison.Ordinal);

    public static RichReviewDocument Parse(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
            return new RichReviewDocument();

        if (IsRichFormat(raw))
        {
            try
            {
                var json = raw[Prefix.Length..];
                var doc = JsonSerializer.Deserialize<RichReviewDocument>(json, JsonOptions);
                if (doc is not null)
                    return doc;
            }
            catch
            {
                // Fallback to plain text if corrupted
            }
        }

        // Parse legacy plain text line-by-line into body paragraphs
        var result = new RichReviewDocument();
        var normalized = raw.Replace("\r\n", "\n").Replace('\r', '\n');
        var lines = normalized.Split('\n');
        foreach (var line in lines)
        {
            var block = new RichReviewBlock { Type = "p" };
            if (line.Length > 0)
                block.Runs.Add(new RichReviewRun { Text = line });
            result.Blocks.Add(block);
        }
        return result;
    }

    public static string Serialize(RichReviewDocument doc)
    {
        if (doc.Blocks.Count == 0)
            return string.Empty;

        bool hasAnyText = doc.Blocks.Any(b => b.Runs.Any(r => !string.IsNullOrEmpty(r.Text)));
        bool hasAnyFormatting = doc.Blocks.Any(b =>
            !string.Equals(b.Type, "p", StringComparison.Ordinal) ||
            b.Runs.Any(r => r.Bold || r.Italic || r.Underline || r.FontSize.HasValue || !string.IsNullOrEmpty(r.Color)));

        if (!hasAnyText && !hasAnyFormatting)
            return string.Empty;

        // Keep unformatted reviews stored as clean plain text
        if (!hasAnyFormatting)
            return ExtractPlainText(doc);

        return Prefix + JsonSerializer.Serialize(doc, JsonOptions);
    }

    public static string ExtractPlainText(string? raw)
    {
        if (string.IsNullOrEmpty(raw)) return string.Empty;
        if (!IsRichFormat(raw)) return raw;
        return ExtractPlainText(Parse(raw));
    }

    public static string ExtractPlainText(RichReviewDocument doc)
    {
        if (doc.Blocks.Count == 0) return string.Empty;
        var sb = new StringBuilder();
        for (int i = 0; i < doc.Blocks.Count; i++)
        {
            if (i > 0) sb.Append('\n');
            foreach (var run in doc.Blocks[i].Runs)
                sb.Append(run.Text);
        }
        return sb.ToString();
    }

    public static int GetPlainTextLength(string? raw)
    {
        if (string.IsNullOrEmpty(raw)) return 0;
        var plain = ExtractPlainText(raw);
        return plain.Replace("\r", string.Empty).Replace("\n", string.Empty).Length;
    }

    public static double GetDefaultFontSizeForBlock(string? blockType) => blockType switch
    {
        "h1" => 22,
        "h2" => 18,
        "h3" => 15.5,
        "quote" => 13.5,
        _ => 14
    };
}
