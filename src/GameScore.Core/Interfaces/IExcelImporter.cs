using GameScore.Core.Models;

namespace GameScore.Core.Interfaces;

public class ExcelImportResult
{
    public string DetectedListNote { get; set; } = string.Empty;
    public List<GameEntry> Entries { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
}

public interface IExcelImporter
{
    Task<ExcelImportResult> ImportAsync(string filePath, int targetListId, CancellationToken ct = default);
}
