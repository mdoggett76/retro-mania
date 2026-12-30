namespace RetroMania.Core.Platforms;

/// <summary>Which emulator family runs a platform (or one file type of it).</summary>
public enum EmulatorKind
{
    RetroArch,
    AmigaForever,
    C64Forever,
    Mame,
    Dolphin,
    Pcsx2,
    Rpcs3,
    Xemu,
    Xenia,
    Cemu,
    Azahar,

    /// <summary>A C64 Dreams game, started with the collection's own script and RetroArch.</summary>
    C64Dreams,

    /// <summary>An eXoDOS game, started with the collection's own launcher and DOSBox build.</summary>
    ExoDos,

    /// <summary>A PC game from a store (Steam, Xbox, Epic, EA, Ubisoft), started through the store's own app.</summary>
    Store,

    /// <summary>A magazine or book, opened in Retro Mania's reader (comic-book archives) or the PC's own reader (PDFs).</summary>
    Reader,

    /// <summary>Vita3K, which unpacks a PlayStation Vita game into itself before it can run.</summary>
    Vita3K,
}

/// <summary>A system Retro Mania knows how to catalogue and launch.</summary>
public sealed record PlatformInfo
{
    /// <summary>Short stable id stored in the database, for example "snes".</summary>
    public required string Id { get; init; }

    public required string Name { get; init; }
    public required string Maker { get; init; }
    public int Year { get; init; }

    /// <summary>Accent colour for the sidebar dot and placeholder art.</summary>
    public required string Accent { get; init; }

    /// <summary>libretro-database system name, used to find the matching .rdb file.</summary>
    public string? LibretroSystem { get; init; }

    /// <summary>File extensions (lower case, with dot) that belong only to this platform.</summary>
    public IReadOnlyList<string> Extensions { get; init; } = [];

    /// <summary>Extensions shared with other platforms (".bin", ".iso", ".chd"...). Need a folder name or header to decide.</summary>
    public IReadOnlyList<string> SharedExtensions { get; init; } = [];

    /// <summary>Lower-case fragments that identify the platform from a folder name.</summary>
    public IReadOnlyList<string> FolderAliases { get; init; } = [];

    /// <summary>RetroArch cores in order of preference, without the "_libretro.dll" suffix.</summary>
    public IReadOnlyList<string> Cores { get; init; } = [];

    public EmulatorKind Emulator { get; init; } = EmulatorKind.RetroArch;

    /// <summary>True for CD and DVD systems, where cue/gdi/m3u sheets own their track files.</summary>
    public bool IsDiscBased { get; init; }

    /// <summary>Platforms whose import is deferred to a later phase (arcade sets in Phase 4).</summary>
    public bool ImportSupported { get; init; } = true;

    public int SortOrder { get; init; }

    /// <summary>True for a PC game store, listed under Stores in the sidebar and kept in step with the store's app.</summary>
    public bool IsStore { get; init; }

    /// <summary>True for a shelf of extras that come with collections (magazines, books, catalogs, soundtracks, videos), listed under Extras in the sidebar.</summary>
    public bool IsReading { get; init; }

    /// <summary>True for the shelf of soundtrack albums: listed with the things to read, but listened to.</summary>
    public bool IsMusic { get; init; }

    /// <summary>True for the shelf of videos: listed with the things to read, but watched.</summary>
    public bool IsVideo { get; init; }

    /// <summary>True for an extras shelf whose things are read (magazines, books, catalogs), not listened to or watched.</summary>
    public bool IsRead => IsReading && !IsMusic && !IsVideo;

    public bool Claims(string extension) =>
        Extensions.Contains(extension) || SharedExtensions.Contains(extension);
}
