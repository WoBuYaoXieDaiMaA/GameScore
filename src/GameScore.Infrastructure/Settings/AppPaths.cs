namespace GameScore.Infrastructure.Settings;

public static class AppPaths
{
    public static string GetDataDirectory()
    {
        var baseDir = AppContext.BaseDirectory;
        var installedMarker = Path.Combine(baseDir, ".installed");

        // Installed builds store user data in %LocalAppData%\GameScore so upgrades/reinstalls never wipe data
        if (!File.Exists(installedMarker))
        {
            var portableDir = Path.Combine(baseDir, "Data");
            try
            {
                Directory.CreateDirectory(portableDir);
                var probe = Path.Combine(portableDir, ".write_test");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                return portableDir;
            }
            catch
            {
                // Fall back to LocalAppData if app directory is read-only (e.g. Program Files)
            }
        }

        var localAppData = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GameScore");
        Directory.CreateDirectory(localAppData);
        return localAppData;
    }

    public static string GetDatabasePath() => Path.Combine(GetDataDirectory(), "gamescore.db");
    public static string GetSettingsPath() => Path.Combine(GetDataDirectory(), "settings.json");

    public static string GetCoversDirectory()
    {
        var dir = Path.Combine(GetDataDirectory(), "covers");
        Directory.CreateDirectory(dir);
        return dir;
    }
}
