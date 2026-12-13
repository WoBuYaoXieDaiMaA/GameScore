using System.Text.Json;
using GameScore.Core.Models;

namespace GameScore.Infrastructure.Settings;

public class JsonSettingsStore
{
    private readonly string? _explicitPath;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public JsonSettingsStore(string? settingsPath = null)
    {
        _explicitPath = settingsPath;
    }

    private string ResolveSettingsPath() => _explicitPath ?? AppPaths.GetSettingsPath();

    public AppSettings Load()
    {
        var path = ResolveSettingsPath();
        if (!File.Exists(path))
            return new AppSettings();

        try
        {
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
        }
        catch
        {
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        var path = ResolveSettingsPath();
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var json = JsonSerializer.Serialize(settings, JsonOptions);
        File.WriteAllText(path, json);
    }
}
