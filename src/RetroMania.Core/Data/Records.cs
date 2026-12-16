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
    public string? Emulator { get; set; }
    public string? Core { get; set; }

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
