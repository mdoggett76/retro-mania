namespace RetroMania.Core.Metadata;

/// <summary>Each web source's own id for our platforms.</summary>
public static class SourcePlatformIds
{
    private static readonly Dictionary<string, (int ScreenScraper, int Igdb)> Ids = new()
    {
        ["arcade"] = (75, 52),
        ["nes"] = (3, 18),
        ["snes"] = (4, 19),
        ["n64"] = (14, 4),
        ["gb"] = (9, 33),
        ["gbc"] = (10, 22),
        ["gba"] = (12, 24),
        ["nds"] = (15, 20),
        ["gc"] = (13, 21),
        ["wii"] = (16, 5),
        ["megadrive"] = (1, 29),
        ["mastersystem"] = (2, 64),
        ["gamegear"] = (21, 35),
        ["32x"] = (19, 30),
        ["segacd"] = (20, 78),
        ["saturn"] = (22, 32),
        ["dreamcast"] = (23, 23),
        ["psx"] = (57, 7),
        ["ps2"] = (58, 8),
        ["pce"] = (31, 86),
        ["pcecd"] = (114, 150),
        ["ps3"] = (59, 9),
        ["psvita"] = (62, 46),
        ["xboxog"] = (32, 11),
        ["xbox360"] = (33, 12),
        ["wiiu"] = (18, 41),
        ["3ds"] = (17, 37),
        ["virtualboy"] = (11, 87),
        ["pokemini"] = (211, 166),
        ["sg1000"] = (109, 84),
        ["psp"] = (61, 38),
        ["atari5200"] = (40, 66),
        ["atari7800"] = (41, 60),
        ["atari800"] = (43, 65),
        ["atarist"] = (42, 63),
        ["vic20"] = (73, 71),
        ["ngp"] = (25, 119),
        ["ngpc"] = (82, 120),
        ["neogeocd"] = (70, 136),
        ["wonderswan"] = (45, 57),
        ["wonderswancolor"] = (46, 123),
        ["colecovision"] = (48, 68),
        ["intellivision"] = (115, 67),
        ["vectrex"] = (102, 70),
        ["odyssey2"] = (104, 133),
        ["channelf"] = (80, 127),
        ["3do"] = (29, 50),
        ["msx"] = (113, 27),
        ["zxspectrum"] = (76, 26),
        ["amstradcpc"] = (65, 25),
        ["x68000"] = (79, 121),
        ["atari2600"] = (26, 59),
        ["lynx"] = (28, 61),
        ["jaguar"] = (27, 62),
        ["amiga"] = (64, 16),
        ["cd32"] = (130, 114),
        ["c64"] = (66, 15),
    };

    public static int? ScreenScraper(string platformId) => Ids.TryGetValue(platformId, out var v) ? v.ScreenScraper : null;

    /// <summary>IGDB's id for "PC (Microsoft Windows)", used for every store's games.</summary>
    private const int IgdbWindows = 6;

    public static int? Igdb(string platformId) => Ids.TryGetValue(platformId, out var v) ? v.Igdb
        : Platforms.PlatformCatalog.Find(platformId) is { IsStore: true } ? IgdbWindows : null;
}
