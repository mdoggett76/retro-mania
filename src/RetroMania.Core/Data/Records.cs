namespace RetroMania.Core.Data;

/// <summary>A library folder, identified by its volume serial so drive-letter changes don't break it.</summary>
public sealed class LibraryRootRecord
{
    public long Id { get; set; }
    public string VolumeSerial { get; set; } = "";
    public string? VolumeLabel { get; set; }
    public string PathOnVolume { get; set; } = "";
    public string LastDriveRoot { get; set; } = "";
    public bool IsManaged { get; set; }
}

public sealed class GameRecord
{
    public long Id { get; set; }
    public string PlatformId { get; set; } = "";
    public string Title { get; set; } = "";
    public string SortTitle { get; set; } = "";
    public string? Region { get; set; }
    public string? Tags { get; set; }
    public int? Year { get; set; }
    public string? Publisher { get; set; }
    public string? Developer { get; set; }
    public string? Genre { get; set; }
    public int? Players { get; set; }
    public string? Description { get; set; }
    public string? Serial { get; set; }
    public bool IsFavourite { get; set; }
    public int PlayCount { get; set; }
    public long PlaySeconds { get; set; }
    public string? LastPlayed { get; set; }
    public string AddedAt { get; set; } = "";
    /// <summary>The game's own emulator choice (an <see cref="Platforms.EmulatorKind"/> name), or null for the platform default.</summary>
    public string? Emulator { get; set; }
    public string? Core { get; set; }

    /// <summary>The game's own display settings as JSON (see <see cref="Emulators.DisplaySettings"/>), or null for the platform preset.</summary>
    public string? Display { get; set; }

    /// <summary>The exact libretro database (No-Intro/Redump) name, when the file matched by CRC.</summary>
    public string? DbName { get; set; }
    public string? Series { get; set; }

    /// <summary>0 to 100.</summary>
    public int? Rating { get; set; }

    /// <summary>See <see cref="MetadataState"/>.</summary>
    public int MetaState { get; set; }
    public string? MetaUpdatedAt { get; set; }
    public long? IgdbId { get; set; }
    public long? ScreenScraperId { get; set; }

    /// <summary>
    /// True for a modern retro game: a new game for an old machine, or a remake that runs on Windows, added
    /// from Find Modern Retro Games.
    /// </summary>
    public bool IsModern { get; set; }

    /// <summary>
    /// The hardware a game needs, where it matters. Amiga games: the chipset (OCS, ECS or AGA). Arcade games:
    /// "CHD" when the game loads a CHD. Null otherwise.
    /// </summary>
    public string? Chipset { get; set; }

    /// <summary>
    /// Where the description came from: "ScreenScraper", "IGDB", a store's name, "Wikipedia", or "you" when
    /// the user wrote it. Null when not known (a package's own text, say).
    /// </summary>
    public string? InfoSource { get; set; }

    /// <summary>True once the user edited the game's details by hand: look-ups and store syncs then leave them alone.</summary>
    public bool IsEdited { get; set; }

    /// <summary>The game's RetroAchievements id: null until looked for, 0 when RetroAchievements has no set for it.</summary>
    public long? RaGameId { get; set; }

    /// <summary>How the RetroAchievements game was found: "file" (its fingerprint) or "name"; for none, the date of the list checked.</summary>
    public string? RaMatch { get; set; }

    /// <summary>Filled by queries: the grid thumbnail of the box art, relative to the data folder.</summary>
    public string? BoxThumb { get; set; }

    /// <summary>Filled by queries: the first file's root, so the UI can grey out games on unplugged disks.</summary>
    public long? PrimaryRootId { get; set; }
}

public sealed class GameFileRecord
{
    public long Id { get; set; }
    public long GameId { get; set; }
    public long RootId { get; set; }
    public string RelativePath { get; set; } = "";
    public long Size { get; set; }
    public string? Crc32 { get; set; }
    public int? DiscNumber { get; set; }
}

public sealed class PlatformCount
{
    public string PlatformId { get; set; } = "";
    public int Games { get; set; }
}

public static class MetadataState
{
    public const int Pending = 0;
    public const int Done = 1;
    public const int NotFound = 2;

    /// <summary>The user cancelled the downloads before this game was looked up; it waits until they ask again.</summary>
    public const int Skipped = 3;
}

/// <summary>Kinds of artwork, named the same whatever source they came from.</summary>
public static class MediaType
{
    public const string BoxFront = "boxfront";
    public const string BoxBack = "boxback";
    public const string Title = "title";
    public const string Snap = "snap";
    public const string Logo = "logo";
    public const string Fanart = "fanart";

    /// <summary>A video snap. Its File is the video itself, kept where it is; it has no thumbnail.</summary>
    public const string Video = "video";

    /// <summary>Every kind, in the order they are offered.</summary>
    public static readonly IReadOnlyList<string> All = [BoxFront, BoxBack, Title, Snap, Logo, Fanart, Video];

    public static string Describe(string type) => type switch
    {
        BoxFront => "Box art (front)",
        BoxBack => "Box art (back)",
        Title => "Title screens",
        Snap => "Screenshots",
        Logo => "Logos and marquees",
        Fanart => "Fan art and backgrounds",
        Video => "Video snaps",
        _ => type,
    };
}

public sealed class MediaRecord
{
    /// <summary>The <see cref="Source"/> of a picture or video the user chose themselves: look-ups never replace it.</summary>
    public const string Yours = "you";

    public long Id { get; set; }
    public long GameId { get; set; }
    public string Type { get; set; } = "";

    /// <summary>Full-size image, relative to the data folder.</summary>
    public string File { get; set; } = "";

    /// <summary>300 px thumbnail, relative to the data folder.</summary>
    public string? Thumb { get; set; }
    public string Source { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
}

public static class CategoryKind
{
    public const string Genre = "genre";
    public const string Series = "series";
    public const string Decade = "decade";
    public const string Players = "players";
    public const string Tag = "tag";
}

public sealed class CategoryRecord
{
    public long Id { get; set; }
    public string Kind { get; set; } = "";
    public string Name { get; set; } = "";

    /// <summary>Filled by count queries.</summary>
    public int Games { get; set; }

    /// <summary>Filled by per-game queries: added by the user rather than built from metadata.</summary>
    public bool IsUser { get; set; }
}

/// <summary>A BIOS file the user supplied, stored in the bios folder under its own name.</summary>
public sealed class BiosFileRecord
{
    public string Md5 { get; set; } = "";
    public string FileName { get; set; } = "";
    public long Size { get; set; }
    public string? SourcePath { get; set; }
    public string AddedAt { get; set; } = "";
}
