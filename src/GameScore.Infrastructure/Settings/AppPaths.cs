namespace GameScore.Infrastructure.Settings;

public static class AppPaths
{
    private const string PointerFileName = ".data_dir";

    public static string GetDefaultDataDirectory()
    {
        var baseDir = AppContext.BaseDirectory;
        var installedMarker = Path.Combine(baseDir, ".installed");

        // Installed builds default to %LocalAppData%\GameScore so upgrades/reinstalls never wipe data
        if (!File.Exists(installedMarker))
        {
            var portableDir = Path.Combine(baseDir, "Data");
            if (IsDirectoryWritable(portableDir))
                return portableDir;
        }

        var localAppData = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GameScore");
        Directory.CreateDirectory(localAppData);
        return localAppData;
    }

    public static string GetPointerFilePath() => Path.Combine(GetDefaultDataDirectory(), PointerFileName);

    public static string? GetConfiguredCustomDataDirectory()
    {
        try
        {
            var pointerPath = GetPointerFilePath();
            if (!File.Exists(pointerPath)) return null;
            var raw = File.ReadAllText(pointerPath).Trim();
            if (string.IsNullOrWhiteSpace(raw)) return null;
            return Path.GetFullPath(raw);
        }
        catch
        {
            return null;
        }
    }

    public static bool IsUsingCustomDataDirectory()
    {
        var custom = GetConfiguredCustomDataDirectory();
        if (string.IsNullOrWhiteSpace(custom)) return false;
        var def = NormalizeDir(GetDefaultDataDirectory());
        return !string.Equals(NormalizeDir(custom), def, StringComparison.OrdinalIgnoreCase);
    }

    public static void SetCustomDataDirectory(string? directoryPath)
    {
        var pointerPath = GetPointerFilePath();
        var defaultDir = NormalizeDir(GetDefaultDataDirectory());

        if (string.IsNullOrWhiteSpace(directoryPath) ||
            string.Equals(NormalizeDir(directoryPath), defaultDir, StringComparison.OrdinalIgnoreCase))
        {
            if (File.Exists(pointerPath))
                File.Delete(pointerPath);
            return;
        }

        var full = Path.GetFullPath(directoryPath.Trim());
        Directory.CreateDirectory(Path.GetDirectoryName(pointerPath)!);
        File.WriteAllText(pointerPath, full);
    }

    public static string GetDataDirectory()
    {
        var custom = GetConfiguredCustomDataDirectory();
        if (!string.IsNullOrWhiteSpace(custom) && IsDirectoryWritable(custom))
            return custom;

        return GetDefaultDataDirectory();
    }

    public static string GetDatabasePath() => Path.Combine(GetDataDirectory(), "gamescore.db");
    public static string GetSettingsPath() => Path.Combine(GetDataDirectory(), "settings.json");

    public static string GetCoversDirectory()
    {
        var dir = Path.Combine(GetDataDirectory(), "covers");
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static bool IsDirectoryWritable(string dirPath)
    {
        try
        {
            Directory.CreateDirectory(dirPath);
            var probe = Path.Combine(dirPath, $".write_test_{Guid.NewGuid():N}");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static string NormalizeDir(string path) =>
        Path.GetFullPath(path.Trim()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
}
