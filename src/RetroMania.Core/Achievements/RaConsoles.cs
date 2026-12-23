namespace RetroMania.Core.Achievements;

/// <summary>Which RetroAchievements system each Retro Mania machine is, and how its games are recognised.</summary>
public static class RaConsoles
{
    private static readonly Dictionary<string, int> Ids = new(StringComparer.Ordinal)
    {
        ["megadrive"] = 1,
        ["n64"] = 2,
        ["snes"] = 3,
        ["gb"] = 4,
        ["gba"] = 5,
        ["gbc"] = 6,
        ["nes"] = 7,
        ["pce"] = 8,
        ["segacd"] = 9,
        ["32x"] = 10,
        ["mastersystem"] = 11,
        ["psx"] = 12,
        ["lynx"] = 13,
        ["gamegear"] = 15,
        ["gc"] = 16,
        ["jaguar"] = 17,
        ["nds"] = 18,
        ["wii"] = 19,
        ["ps2"] = 21,
        ["atari2600"] = 25,
        // Cartridge machines only: the CD machines and the PSP need the disc read a special way, not built yet.
        ["ngp"] = 14,
        ["ngpc"] = 14,
        ["odyssey2"] = 23,
        ["pokemini"] = 24,
        ["virtualboy"] = 28,
        ["msx"] = 29,
        ["sg1000"] = 33,
        ["amstradcpc"] = 37,
        ["colecovision"] = 44,
        ["intellivision"] = 45,
        ["vectrex"] = 46,
        ["atari7800"] = 51,
        ["wonderswan"] = 53,
        ["wonderswancolor"] = 53,
        ["channelf"] = 57,
        ["dos"] = 26,
        ["arcade"] = 27,
        ["c64"] = 30,
        ["amiga"] = 35,
        ["saturn"] = 39,
        ["dreamcast"] = 40,
    };

    /// <summary>Disc images and computer collections, which RetroAchievements recognises in ways only an emulator can.</summary>
    private static readonly HashSet<string> ByName = new(StringComparer.Ordinal)
    {
        "segacd", "psx", "gc", "wii", "ps2", "saturn", "dreamcast", "dos", "c64", "amiga",
    };

    /// <summary>The RetroAchievements system id, or null when RetroAchievements has nothing for this machine.</summary>
    public static int? Id(string platformId) => Ids.TryGetValue(platformId, out var id) ? id : null;

    /// <summary>True when a game's file can be fingerprinted here; otherwise it is matched by its name.</summary>
    public static bool HashesByFile(string platformId) => Ids.ContainsKey(platformId) && !ByName.Contains(platformId);
}
