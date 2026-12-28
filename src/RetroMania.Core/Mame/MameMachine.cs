namespace RetroMania.Core.Mame;

/// <summary>A ROM a MAME machine loads, identified by CRC.</summary>
public sealed record MameRom(string Name, long Size, string? Crc, string? Merge, bool NoDump);

/// <summary>A CHD (hard disk, CD or laserdisc image) a MAME machine needs.</summary>
public sealed record MameDisk(string Name, string? Sha1, string? Merge, bool NoDump);

/// <summary>One machine from <c>mame -listxml</c>, plus its catver.ini category.</summary>
public sealed class MameMachine
{
    public string Name { get; set; } = "";
    public string? CloneOf { get; set; }
    public string? RomOf { get; set; }
    public string Description { get; set; } = "";
    public string? Year { get; set; }
    public string? Manufacturer { get; set; }
    public string? SourceFile { get; set; }
    public bool IsBios { get; set; }
    public bool IsDevice { get; set; }
    public bool IsMechanical { get; set; }
    public bool Runnable { get; set; } = true;

    /// <summary>good, imperfect or preliminary (MAME's own word for "doesn't work").</summary>
    public string? Status { get; set; }

    /// <summary>The screen is rotated 90 or 270 degrees: a vertical (portrait) game.</summary>
    public bool IsVertical { get; set; }

    /// <summary>How many picture screens the machine has: two for Punch-Out!!, three for Darius.</summary>
    public int Screens { get; set; }

    public int? Players { get; set; }

    /// <summary>Control types, such as "joy,joy" or "dial", comma separated.</summary>
    public string? Controls { get; set; }

    /// <summary>catver.ini category, such as "Shooter / Flying Vertical" or "Slot Machine / Video Slot".</summary>
    public string? Category { get; set; }

    /// <summary>Has at least one ROM or CHD to load (some machines need none).</summary>
    public bool HasMedia => Roms.Count > 0 || Disks.Count > 0;

    public List<MameRom> Roms { get; } = [];
    public List<MameDisk> Disks { get; } = [];
    public List<string> DeviceRefs { get; } = [];

    /// <summary>The set whose sound samples the machine uses when it isn't its own: "galaxian" for a clone of it.</summary>
    public string? SampleOf { get; set; }

    /// <summary>The recorded sounds the machine plays, by name without ".wav". Empty for most machines.</summary>
    public List<string> Samples { get; } = [];

    public bool IsClone => CloneOf is not null;

    public bool IsMature => Category?.Contains("* Mature *", StringComparison.Ordinal) == true;

    /// <summary>The genre part of the category without MAME's notes: "Shooter / Flying Vertical".</summary>
    public string? Genre => Category?.Replace("* Mature *", "", StringComparison.Ordinal).Trim();
}
