namespace GameScore.Core.Services;

public static class PlatformNormalizer
{
    private static readonly Dictionary<string, string> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        ["PC (Microsoft Windows)"] = "PC",
        ["Windows"] = "PC",
        ["PC"] = "PC",
        ["Mac"] = "MAC",
        ["macOS"] = "MAC",
        ["Linux"] = "LINUX",
        ["Nintendo Switch"] = "NS",
        ["Switch"] = "NS",
        ["NS"] = "NS",
        ["Nintendo Switch 2"] = "NS2",
        ["Switch 2"] = "NS2",
        ["NS2"] = "NS2",
        ["PlayStation"] = "PS1",
        ["PS1"] = "PS1",
        ["PS"] = "PS1",
        ["PlayStation 2"] = "PS2",
        ["PS2"] = "PS2",
        ["PlayStation 3"] = "PS3",
        ["PS3"] = "PS3",
        ["PlayStation 4"] = "PS4",
        ["PS4"] = "PS4",
        ["PlayStation 5"] = "PS5",
        ["PS5"] = "PS5",
        ["PlayStation Portable"] = "PSP",
        ["PSP"] = "PSP",
        ["PlayStation Vita"] = "PSV",
        ["PSV"] = "PSV",
        ["PS Vita"] = "PSV",
        ["Xbox"] = "XBOX",
        ["Xbox 360"] = "XBOX360",
        ["Xbox One"] = "XONE",
        ["XboxOne"] = "XONE",
        ["Xbox Series X|S"] = "XSX",
        ["Xbox Series X/S"] = "XSX",
        ["Xbox Series S/X"] = "XSX",
        ["XSX"] = "XSX",
        ["iOS"] = "MOBILE",
        ["Android"] = "MOBILE",
        ["Wii"] = "WII",
        ["Wii U"] = "WIIU",
        ["Nintendo GameCube"] = "GC",
        ["Nintendo 64"] = "N64",
        ["Super Nintendo Entertainment System"] = "SNES",
        ["Nintendo Entertainment System"] = "NES",
        ["Family Computer"] = "FC",
        ["Game Boy"] = "GB",
        ["Game Boy Color"] = "GBC",
        ["Game Boy Advance"] = "GBA",
        ["Nintendo DS"] = "NDS",
        ["Nintendo 3DS"] = "3DS",
        ["Sega Dreamcast"] = "DC",
        ["Sega Saturn"] = "SS",
        ["Sega Mega Drive/Genesis"] = "MD",
        ["Arcade"] = "ARCADE",
        ["DOS"] = "DOS"
    };

    public static string Normalize(string? rawName, string? abbreviation = null)
    {
        if (!string.IsNullOrWhiteSpace(rawName) && Map.TryGetValue(rawName.Trim(), out var mapped))
            return mapped;

        if (!string.IsNullOrWhiteSpace(abbreviation))
        {
            var abbr = abbreviation.Trim();
            if (Map.TryGetValue(abbr, out var abbrMapped))
                return abbrMapped;
            return abbr.ToUpperInvariant();
        }

        return string.IsNullOrWhiteSpace(rawName) ? string.Empty : rawName.Trim();
    }

    public static List<string> NormalizeDistinct(IEnumerable<(string? Name, string? Abbreviation)> platforms)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (name, abbr) in platforms)
        {
            var norm = Normalize(name, abbr);
            if (!string.IsNullOrWhiteSpace(norm) && seen.Add(norm))
                result.Add(norm);
        }

        return result;
    }
}
