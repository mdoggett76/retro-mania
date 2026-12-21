namespace RetroMania.Core.Platforms;

/// <summary>The built-in list of supported platforms.</summary>
public static class PlatformCatalog
{
    private static readonly string[] DiscSheets = [".cue", ".chd", ".iso", ".m3u", ".ccd", ".img"];

    public static IReadOnlyList<PlatformInfo> All { get; } =
    [
        new() { Id = "arcade", Name = "Arcade", Maker = "Various", Year = 1978, Accent = "#FF3EA5",
            Emulator = EmulatorKind.Mame, ImportSupported = false, FolderAliases = ["mame", "arcade", "fbneo"],
            LibretroSystem = "MAME" },

        new() { Id = "nes", Name = "NES", Maker = "Nintendo", Year = 1983, Accent = "#E84A4A",
            LibretroSystem = "Nintendo - Nintendo Entertainment System",
            Extensions = [".nes", ".fds", ".unf", ".unif"],
            FolderAliases = ["nintendo entertainment system", "nes", "famicom"],
            Cores = ["mesen", "nestopia", "fceumm"] },

        new() { Id = "snes", Name = "SNES", Maker = "Nintendo", Year = 1990, Accent = "#8B7CF6",
            LibretroSystem = "Nintendo - Super Nintendo Entertainment System",
            Extensions = [".sfc", ".smc", ".fig", ".swc", ".bs"],
            FolderAliases = ["super nintendo entertainment system", "super nintendo", "snes", "super famicom"],
            Cores = ["snes9x", "bsnes", "mesen-s"] },

        new() { Id = "n64", Name = "Nintendo 64", Maker = "Nintendo", Year = 1996, Accent = "#34D399",
            LibretroSystem = "Nintendo - Nintendo 64",
            Extensions = [".n64", ".z64", ".v64"],
            FolderAliases = ["nintendo 64", "n64"],
            Cores = ["mupen64plus_next", "parallel_n64"] },

        new() { Id = "gb", Name = "Game Boy", Maker = "Nintendo", Year = 1989, Accent = "#9CA3AF",
            LibretroSystem = "Nintendo - Game Boy",
            Extensions = [".gb"],
            FolderAliases = ["game boy", "gameboy"],
            Cores = ["gambatte", "sameboy", "mgba"] },

        new() { Id = "gbc", Name = "Game Boy Color", Maker = "Nintendo", Year = 1998, Accent = "#F472B6",
            LibretroSystem = "Nintendo - Game Boy Color",
            Extensions = [".gbc"],
            FolderAliases = ["game boy color", "gameboy color", "gbc"],
            Cores = ["gambatte", "sameboy", "mgba"] },

        new() { Id = "gba", Name = "Game Boy Advance", Maker = "Nintendo", Year = 2001, Accent = "#6366F1",
            LibretroSystem = "Nintendo - Game Boy Advance",
            Extensions = [".gba"],
            FolderAliases = ["game boy advance", "gameboy advance", "gba"],
            Cores = ["mgba", "vba_next", "gpsp"] },

        new() { Id = "nds", Name = "Nintendo DS", Maker = "Nintendo", Year = 2004, Accent = "#CBD5E1",
            LibretroSystem = "Nintendo - Nintendo DS",
            Extensions = [".nds"],
            FolderAliases = ["nintendo ds", "nds"],
            Cores = ["melondsds", "melonds", "desmume"] },

        // Standalone Dolphin by default; the RetroArch Dolphin core is the fallback.
        new() { Id = "gc", Name = "GameCube", Maker = "Nintendo", Year = 2001, Accent = "#A78BFA",
            LibretroSystem = "Nintendo - GameCube",
            Extensions = [".gcm", ".gcz", ".rvz", ".ciso"], SharedExtensions = [".iso"],
            FolderAliases = ["gamecube", "game cube", "ngc"],
            Cores = ["dolphin"], IsDiscBased = true, Emulator = EmulatorKind.Dolphin },

        new() { Id = "wii", Name = "Wii", Maker = "Nintendo", Year = 2006, Accent = "#E5E7EB",
            LibretroSystem = "Nintendo - Wii",
            Extensions = [".wbfs", ".wad"], SharedExtensions = [".iso", ".rvz"],
            FolderAliases = ["nintendo wii", "wii"],
            Cores = ["dolphin"], IsDiscBased = true, Emulator = EmulatorKind.Dolphin },

        new() { Id = "megadrive", Name = "Mega Drive", Maker = "Sega", Year = 1988, Accent = "#3B82F6",
            LibretroSystem = "Sega - Mega Drive - Genesis",
            Extensions = [".md", ".gen", ".smd"], SharedExtensions = [".bin"],
            FolderAliases = ["mega drive", "megadrive", "genesis"],
            Cores = ["genesis_plus_gx", "picodrive", "blastem"] },

        new() { Id = "mastersystem", Name = "Master System", Maker = "Sega", Year = 1986, Accent = "#EF4444",
            LibretroSystem = "Sega - Master System - Mark III",
            Extensions = [".sms"],
            FolderAliases = ["master system", "mastersystem", "mark iii"],
            Cores = ["genesis_plus_gx", "gearsystem", "smsplus"] },

        new() { Id = "gamegear", Name = "Game Gear", Maker = "Sega", Year = 1990, Accent = "#0EA5E9",
            LibretroSystem = "Sega - Game Gear",
            Extensions = [".gg"],
            FolderAliases = ["game gear", "gamegear"],
            Cores = ["genesis_plus_gx", "gearsystem"] },

        new() { Id = "32x", Name = "32X", Maker = "Sega", Year = 1994, Accent = "#F59E0B",
            LibretroSystem = "Sega - 32X",
            Extensions = [".32x"],
            FolderAliases = ["32x"],
            Cores = ["picodrive"] },

        new() { Id = "segacd", Name = "Mega-CD", Maker = "Sega", Year = 1991, Accent = "#60A5FA",
            LibretroSystem = "Sega - Mega-CD - Sega CD",
            SharedExtensions = DiscSheets,
            FolderAliases = ["mega-cd", "mega cd", "megacd", "sega cd", "segacd"],
            Cores = ["genesis_plus_gx", "picodrive"], IsDiscBased = true },

        new() { Id = "saturn", Name = "Saturn", Maker = "Sega", Year = 1994, Accent = "#94A3B8",
            LibretroSystem = "Sega - Saturn",
            SharedExtensions = DiscSheets,
            FolderAliases = ["saturn"],
            Cores = ["mednafen_saturn", "kronos", "yabasanshiro", "yabause"], IsDiscBased = true },

        new() { Id = "dreamcast", Name = "Dreamcast", Maker = "Sega", Year = 1998, Accent = "#F97316",
            LibretroSystem = "Sega - Dreamcast",
            Extensions = [".gdi", ".cdi"], SharedExtensions = DiscSheets,
            FolderAliases = ["dreamcast"],
            Cores = ["flycast"], IsDiscBased = true },

        new() { Id = "psx", Name = "PlayStation", Maker = "Sony", Year = 1994, Accent = "#22E4F2",
            LibretroSystem = "Sony - PlayStation",
            Extensions = [".pbp"], SharedExtensions = DiscSheets,
            FolderAliases = ["playstation", "psx", "ps1"],
            Cores = ["swanstation", "mednafen_psx_hw", "pcsx_rearmed"], IsDiscBased = true },

        new() { Id = "ps2", Name = "PlayStation 2", Maker = "Sony", Year = 2000, Accent = "#2563EB",
            LibretroSystem = "Sony - PlayStation 2",
            SharedExtensions = [".iso", ".chd", ".cso"],
            FolderAliases = ["sony playstation 2", "playstation 2", "ps2"],
            Cores = ["pcsx2", "play"], Emulator = EmulatorKind.Pcsx2, IsDiscBased = true },

        new() { Id = "pce", Name = "PC Engine", Maker = "NEC", Year = 1987, Accent = "#FB923C",
            LibretroSystem = "NEC - PC Engine - TurboGrafx 16",
            Extensions = [".pce"],
            FolderAliases = ["pc engine", "pcengine", "turbografx"],
            Cores = ["mednafen_pce_fast", "mednafen_pce"] },

        new() { Id = "atari2600", Name = "Atari 2600", Maker = "Atari", Year = 1977, Accent = "#D97706",
            LibretroSystem = "Atari - 2600",
            Extensions = [".a26"], SharedExtensions = [".bin"],
            FolderAliases = ["atari 2600", "2600", "vcs"],
            Cores = ["stella", "stella2023"] },

        new() { Id = "lynx", Name = "Atari Lynx", Maker = "Atari", Year = 1989, Accent = "#FBBF24",
            LibretroSystem = "Atari - Lynx",
            Extensions = [".lnx", ".lyx"],
            FolderAliases = ["lynx"],
            Cores = ["handy", "mednafen_lynx", "holani"] },

        new() { Id = "jaguar", Name = "Atari Jaguar", Maker = "Atari", Year = 1993, Accent = "#DC2626",
            LibretroSystem = "Atari - Jaguar",
            Extensions = [".j64", ".jag"],
            FolderAliases = ["jaguar"],
            Cores = ["virtualjaguar"] },

        // .rp9 packages open in Amiga Forever; loose disk images use the RetroArch PUAE core.
        new() { Id = "amiga", Name = "Amiga", Maker = "Commodore", Year = 1985, Accent = "#F59E0B",
            LibretroSystem = "Commodore - Amiga",
            Extensions = [".adf", ".adz", ".dms", ".ipf", ".hdf", ".lha"], SharedExtensions = [".rp9"],
            FolderAliases = ["amiga"],
            Cores = ["puae", "puae2021"] },

        new() { Id = "cd32", Name = "Amiga CD32", Maker = "Commodore", Year = 1993, Accent = "#FCD34D",
            LibretroSystem = "Commodore - CD32",
            SharedExtensions = DiscSheets,
            FolderAliases = ["amiga cd32", "cd32"],
            Cores = ["puae"], IsDiscBased = true },

        new() { Id = "c64", Name = "Commodore 64", Maker = "Commodore", Year = 1982, Accent = "#A3A3FF",
            LibretroSystem = "Commodore - 64",
            Extensions = [".d64", ".t64", ".tap", ".prg", ".crt", ".g64"], SharedExtensions = [".rp9"],
            FolderAliases = ["commodore 64", "c64"],
            Cores = ["vice_x64sc", "vice_x64"] },

        // DOS games come from the eXoDOS collection, which brings its own DOSBox builds and settings for each game.
        new() { Id = "dos", Name = "MS-DOS", Maker = "Microsoft", Year = 1981, Accent = "#7DD3FC",
            Emulator = EmulatorKind.ExoDos, ImportSupported = false },

        // The magazines and books that come with game collections, opened in Retro Mania's reader or the PC's PDF reader.
        new() { Id = "magazines", Name = "Magazines", Maker = "Reading", Year = 1981, Accent = "#FBBF24",
            Emulator = EmulatorKind.Reader, ImportSupported = false, IsReading = true },
        new() { Id = "books", Name = "Books", Maker = "Reading", Year = 1981, Accent = "#A78BFA",
            Emulator = EmulatorKind.Reader, ImportSupported = false, IsReading = true },

        new() { Id = "catalogs", Name = "Catalogs", Maker = "Reading", Year = 1981, Accent = "#FB923C",
            Emulator = EmulatorKind.Reader, ImportSupported = false, IsReading = true },

        new() { Id = "soundtracks", Name = "Soundtracks", Maker = "Reading", Year = 1981, Accent = "#34D399",
            Emulator = EmulatorKind.Reader, ImportSupported = false, IsReading = true, IsMusic = true },
        new() { Id = "videos", Name = "Videos", Maker = "Reading", Year = 1981, Accent = "#60A5FA",
            Emulator = EmulatorKind.Reader, ImportSupported = false, IsReading = true, IsVideo = true },

        // PC game stores: games are read from each store's app and started through it.
        new() { Id = "steam", Name = "Steam", Maker = "Valve", Year = 2003, Accent = "#66C0F4",
            Emulator = EmulatorKind.Store, ImportSupported = false, IsStore = true },
        new() { Id = "xbox", Name = "Xbox", Maker = "Microsoft", Year = 2019, Accent = "#107C10",
            Emulator = EmulatorKind.Store, ImportSupported = false, IsStore = true },
        new() { Id = "epic", Name = "Epic Games", Maker = "Epic Games", Year = 2018, Accent = "#E5E5E5",
            Emulator = EmulatorKind.Store, ImportSupported = false, IsStore = true },
        new() { Id = "gog", Name = "GOG", Maker = "CD Projekt", Year = 2008, Accent = "#A259FF",
            Emulator = EmulatorKind.Store, ImportSupported = false, IsStore = true },
        new() { Id = "ea", Name = "EA app", Maker = "Electronic Arts", Year = 2022, Accent = "#FF4747",
            Emulator = EmulatorKind.Store, ImportSupported = false, IsStore = true },
        new() { Id = "ubisoft", Name = "Ubisoft Connect", Maker = "Ubisoft", Year = 2020, Accent = "#0070FF",
            Emulator = EmulatorKind.Store, ImportSupported = false, IsStore = true },

        // Windows games: remakes installed from Find Modern Retro Games and games the user added, started by their own program.
        new() { Id = "remakes", Name = "Windows", Maker = "Microsoft", Year = 1985, Accent = "#F472B6",
            Emulator = EmulatorKind.Store, ImportSupported = false, IsStore = true },
    ];

    private static readonly Dictionary<string, PlatformInfo> ById = All.ToDictionary(p => p.Id);

    public static PlatformInfo Get(string id) => ById[id];

    public static PlatformInfo? Find(string? id) => id is not null && ById.TryGetValue(id, out var p) ? p : null;

    /// <summary>Extensions Retro Mania treats as archives it can look inside.</summary>
    public static readonly IReadOnlySet<string> ArchiveExtensions = new HashSet<string>([".zip", ".7z"]);

    /// <summary>Files that sit beside ROMs but are never games themselves.</summary>
    public static readonly IReadOnlySet<string> IgnoredExtensions = new HashSet<string>(
    [
        ".txt", ".dat", ".xml", ".png", ".jpg", ".jpeg", ".nfo", ".srm", ".sav", ".frz", ".state", ".sbi",
        ".sqlite", ".db", ".ini", ".cfg", ".bat", ".pdf", ".url", ".ips", ".bps", ".ups", ".xdelta", ".mp4",
        ".exe", ".dll", ".msi", ".lnk", ".ico", ".htm", ".html", ".chm", ".js", ".css", ".json", ".log", ".sys",
        ".inf", ".cat", ".manifest", ".md5", ".sha1", ".sfv", ".rtf", ".doc", ".gif", ".bmp", ".wav", ".mp3", ".ogg",
        ".uae", ".rp9-info", ".rpk", ".rps",
    ]);
}
