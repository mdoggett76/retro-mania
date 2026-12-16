using RetroMania.Core.Data;
using RetroMania.Core.Import;
using RetroMania.Core.Platforms;

namespace RetroMania.Tests;

public class ScannerTests
{
    private static byte[] NesRom()
    {
        var b = new byte[16 + 16384];
        "NES"u8.CopyTo(b);
        b[3] = 0x1A;
        b[4] = 1;
        new Random(1).NextBytes(b.AsSpan(16));
        return b;
    }

    private static byte[] MegaDriveRom()
    {
        var b = new byte[128 * 1024];
        new Random(2).NextBytes(b);
        "SEGA MEGA DRIVE "u8.CopyTo(b.AsSpan(0x100));
        return b;
    }

    [Fact]
    public async Task Detects_platforms_groups_discs_and_skips_tracks()
    {
        using var tmp = new TempDir();
        tmp.Write("Nintendo Entertainment System/Mega Game (Europe).nes", NesRom());
        tmp.Write("Sega Genesis/Blaster (USA).bin", MegaDriveRom());
        tmp.Write("Sega Genesis/readme.txt", "not a game");
        tmp.Write("Sony Playstation/Epic (Europe) (Disc 1).cue", "FILE \"Epic (Europe) (Disc 1).bin\" BINARY\n  TRACK 01 MODE2/2352\n");
        tmp.Write("Sony Playstation/Epic (Europe) (Disc 1).bin", new byte[4096]);
        tmp.Write("Sony Playstation/Epic (Europe) (Disc 2).cue", "FILE \"Epic (Europe) (Disc 2).bin\" BINARY\n  TRACK 01 MODE2/2352\n");
        tmp.Write("Sony Playstation/Epic (Europe) (Disc 2).bin", new byte[4096]);
        tmp.Write("Amiga/Program Files/setup.exe", new byte[10]);

        var db = new LibraryDatabase(Path.Combine(tmp.Path, "lib", "library.db"));
        var games = await new RomScanner(db, new ScanOptions()).ScanAsync([tmp.Path]);

        Assert.Equal(3, games.Count);
        Assert.Contains(games, g => g.Platform?.Id == "nes" && g.Title == "Mega Game" && g.Files[0].Crc32 is not null);
        Assert.Contains(games, g => g.Platform?.Id == "megadrive" && g.Method == DetectionMethod.Header);
        var psx = Assert.Single(games, g => g.Platform?.Id == "psx");
        Assert.Equal(2, psx.Files.Count);
        Assert.All(psx.Files, f => Assert.EndsWith(".cue", f.Path));
        Assert.Single(psx.Files[0].Companions);
    }

    [Fact]
    public async Task Import_in_place_then_rescan_marks_known()
    {
        using var tmp = new TempDir();
        tmp.Write("roms/Super Nintendo Entertainment System/Space Ace (USA).sfc", new byte[512 * 1024]);
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "lib", "library.db"));
        var scanner = new RomScanner(db, new ScanOptions());

        var first = await scanner.ScanAsync([Path.Combine(tmp.Path, "roms")]);
        var result = await new LibraryImporter(db, Path.Combine(tmp.Path, "lib", "roms")).ImportAsync(first, ImportMode.LeaveInPlace);
        Assert.Equal(1, result.Added);

        var again = await scanner.ScanAsync([Path.Combine(tmp.Path, "roms")]);
        Assert.True(Assert.Single(again).IsKnown);

        var game = Assert.Single(db.QueryGames(new GameQuery(Search: "spa")));
        Assert.Equal("snes", game.PlatformId);
        Assert.Equal("Space Ace", game.Title);
    }

    [Fact]
    public async Task Copy_mode_copies_disc_tracks_with_their_sheet()
    {
        using var tmp = new TempDir();
        tmp.Write("in/Sega Saturn/Panzer (Europe).cue", "FILE \"Panzer (Europe) (Track 1).bin\" BINARY\nFILE \"Panzer (Europe) (Track 2).bin\" BINARY\n");
        tmp.Write("in/Sega Saturn/Panzer (Europe) (Track 1).bin", new byte[2048]);
        tmp.Write("in/Sega Saturn/Panzer (Europe) (Track 2).bin", new byte[2048]);
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "lib", "library.db"));
        var managed = Path.Combine(tmp.Path, "lib", "roms");

        var games = await new RomScanner(db, new ScanOptions()).ScanAsync([Path.Combine(tmp.Path, "in")]);
        var result = await new LibraryImporter(db, managed).ImportAsync(games, ImportMode.Copy);

        Assert.Equal(1, result.Added);
        Assert.True(File.Exists(Path.Combine(managed, "saturn", "Panzer (Europe).cue")));
        Assert.True(File.Exists(Path.Combine(managed, "saturn", "Panzer (Europe) (Track 2).bin")));
        Assert.True(File.Exists(Path.Combine(tmp.Path, "in", "Sega Saturn", "Panzer (Europe).cue")), "copy keeps the original");
    }

    [Theory]
    [InlineData(@"E:\Super Nintendo Entertainment System\x.zip", "snes")]
    [InlineData(@"E:\Nintendo Entertainment System\x.zip", "nes")]
    [InlineData(@"E:\Commodore Amiga CD32\x.zip", "cd32")]
    [InlineData(@"E:\Commodore Amiga\x.ipf", "amiga")]
    [InlineData(@"E:\Nintendo - Game Boy Color\x.zip", "gbc")]
    [InlineData(@"E:\Sega - Mega-CD\x.chd", "segacd")]
    public void Folder_names_map_to_the_most_specific_platform(string path, string expected)
    {
        Assert.Equal(expected, PlatformDetector.FromFolders(path)?.Id);
    }
}
