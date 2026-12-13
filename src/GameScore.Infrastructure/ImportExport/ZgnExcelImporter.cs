using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using GameScore.Core.Interfaces;
using GameScore.Core.Models;
using GameScore.Core.Services;

namespace GameScore.Infrastructure.ImportExport;

public partial class ZgnExcelImporter : IExcelImporter
{
    private static readonly XNamespace MainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [GeneratedRegex(@"^([A-Za-z]+)\d+$")]
    private static partial Regex CellColumnRegex();

    public Task<ExcelImportResult> ImportAsync(string filePath, int targetListId, CancellationToken ct = default)
    {
        return Task.Run(() => ParseWorkbook(filePath, targetListId, ct), ct);
    }

    private static ExcelImportResult ParseWorkbook(string filePath, int targetListId, CancellationToken ct)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException("找不到指定的 Excel 文件。", filePath);

        var result = new ExcelImportResult();

        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
        var sharedStrings = ReadSharedStrings(zip);

        var sheetEntry = zip.GetEntry("xl/worksheets/sheet1.xml")
            ?? zip.Entries.FirstOrDefault(e => e.FullName.StartsWith("xl/worksheets/sheet", StringComparison.OrdinalIgnoreCase) && e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException("Excel 文件中未找到工作表。");

        using var stream = sheetEntry.Open();
        var doc = XDocument.Load(stream);
        var rows = doc.Descendants(MainNs + "row").ToList();
        if (rows.Count == 0)
            return result;

        var headerMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var headerCells = ReadRowCells(rows[0], sharedStrings);
        foreach (var (col, val) in headerCells)
        {
            var trimmed = val.Trim();
            if (string.IsNullOrEmpty(trimmed)) continue;

            if (trimmed is "游戏名" or "名称" or "Title") headerMap["Title"] = col;
            else if (trimmed is "分数" or "评分" or "Score") headerMap["Score"] = col;
            else if (trimmed is "游玩平台" or "平台" or "Platform") headerMap["Platform"] = col;
            else if (trimmed is "备注" or "Notes") headerMap["Notes"] = col;
            else if (trimmed is "英文原名" or "英文名" or "EnglishTitle") headerMap["EnglishTitle"] = col;
            else if (trimmed is "短评" or "ShortReview") headerMap["ShortReview"] = col;
            else if (trimmed is "长评" or "LongReview") headerMap["LongReview"] = col;
            else if (col == "H" && string.IsNullOrEmpty(result.DetectedListNote))
                result.DetectedListNote = trimmed;
        }

        string titleCol = headerMap.GetValueOrDefault("Title", "A");
        string scoreCol = headerMap.GetValueOrDefault("Score", "B");
        string platformCol = headerMap.GetValueOrDefault("Platform", "E");
        string notesCol = headerMap.GetValueOrDefault("Notes", "F");
        string englishCol = headerMap.GetValueOrDefault("EnglishTitle", "G");
        string? shortReviewCol = headerMap.GetValueOrDefault("ShortReview");
        string? longReviewCol = headerMap.GetValueOrDefault("LongReview");

        for (int i = 1; i < rows.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var cells = ReadRowCells(rows[i], sharedStrings);
            var rawTitle = cells.GetValueOrDefault(titleCol, string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(rawTitle))
                continue;

            var (cleanTitle, playedYear) = ZgnFieldParser.ParseTitleAndYear(rawTitle);
            var (score, scoreLabel) = ZgnFieldParser.ParseScore(cells.GetValueOrDefault(scoreCol));
            var rawPlatform = cells.GetValueOrDefault(platformCol, string.Empty).Trim();
            var (notes, origPlatforms, origYear) = ZgnFieldParser.ParseNotesAndOrigin(cells.GetValueOrDefault(notesCol));
            var englishTitle = cells.GetValueOrDefault(englishCol, string.Empty).Trim();
            var shortReview = shortReviewCol is not null ? cells.GetValueOrDefault(shortReviewCol, string.Empty).Trim() : string.Empty;
            var longReview = longReviewCol is not null ? cells.GetValueOrDefault(longReviewCol, string.Empty).Trim() : string.Empty;

            result.Entries.Add(new GameEntry
            {
                ListId = targetListId,
                Title = cleanTitle,
                EnglishTitle = englishTitle,
                PlayedVersionTitle = englishTitle,
                PlayedVersionYear = playedYear,
                Score = score,
                ScoreLabel = scoreLabel,
                PlayedPlatforms = rawPlatform,
                OriginalPlatforms = origPlatforms,
                OriginalReleaseYear = origYear,
                Notes = notes,
                ShortReview = shortReview,
                LongReview = longReview,
                ImportSource = "本地"
            });
        }

        return result;
    }

    private static List<string> ReadSharedStrings(ZipArchive zip)
    {
        var list = new List<string>();
        var entry = zip.GetEntry("xl/sharedStrings.xml");
        if (entry is null) return list;

        using var stream = entry.Open();
        var doc = XDocument.Load(stream);
        foreach (var si in doc.Descendants(MainNs + "si"))
        {
            var text = string.Concat(si.Descendants(MainNs + "t").Select(t => t.Value));
            list.Add(text);
        }

        return list;
    }

    private static Dictionary<string, string> ReadRowCells(XElement row, List<string> sharedStrings)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in row.Elements(MainNs + "c"))
        {
            var cellRef = c.Attribute("r")?.Value;
            if (string.IsNullOrEmpty(cellRef)) continue;

            var colMatch = CellColumnRegex().Match(cellRef);
            if (!colMatch.Success) continue;
            var col = colMatch.Groups[1].Value;

            var type = c.Attribute("t")?.Value;
            string value;
            if (type == "inlineStr")
            {
                value = string.Concat(c.Descendants(MainNs + "t").Select(t => t.Value));
            }
            else
            {
                var v = c.Element(MainNs + "v")?.Value ?? string.Empty;
                if (type == "s" && int.TryParse(v, out var idx) && idx >= 0 && idx < sharedStrings.Count)
                    value = sharedStrings[idx];
                else
                    value = v;
            }

            dict[col] = value;
        }

        return dict;
    }
}
