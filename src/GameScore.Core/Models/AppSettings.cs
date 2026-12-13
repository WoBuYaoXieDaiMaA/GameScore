namespace GameScore.Core.Models;

public class AppSettings
{
    public string RawgApiKey { get; set; } = string.Empty;
    public string IgdbClientId { get; set; } = string.Empty;
    public string IgdbClientSecret { get; set; } = string.Empty;
    public string PreferredProvider { get; set; } = "Auto";
    public string ViewMode { get; set; } = "List";
    public string Theme { get; set; } = "Dark";

    // OpenAI-compatible AI Audit & Matching API
    public string AiApiBaseUrl { get; set; } = "https://api.deepseek.com/v1";
    public string AiApiKey { get; set; } = string.Empty;
    public string AiModel { get; set; } = "deepseek-flash";
    public string AiThinkingEffort { get; set; } = "Low";
    public bool UseAiForMatching { get; set; }

    // Steam Library Import credentials (saved locally in Data/settings.json)
    public string SteamApiKey { get; set; } = string.Empty;
    public string SteamId { get; set; } = string.Empty;
}
