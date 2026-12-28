using System.IO.Compression;
using System.Text;
using RetroMania.Core.Data;
using RetroMania.Core.Emulators;
using RetroMania.Core.Mame;

namespace RetroMania.Tests;

public class MameTests
{
    private const string ListXml = """
        <?xml version="1.0"?>
        <!DOCTYPE mame [<!ELEMENT mame (machine+)>]>
        <mame build="0.289 (mame0289)">
            <machine name="puckman" sourcefile="pacman/pacman.cpp">
                <description>Puck Man (Japan set 1)</description>
                <year>1980</year>
                <manufacturer>Namco</manufacturer>
                <rom name="pm1_prg1.6e" size="4" crc="00000001"/>
                <rom name="pm1_prg2.6k" size="4" crc="00000002"/>
                <device_ref name="z80"/>
                <display tag="screen" type="raster" rotate="90" width="288" height="224"/>
                <input players="2" coins="2"><control type="joy" player="1" ways="4"/></input>
                <driver status="good"/>
            </machine>
            <machine name="pacman" sourcefile="pacman/pacman.cpp" cloneof="puckman" romof="puckman">
                <description>Pac-Man (Midway)</description>
                <year>1980</year>
                <manufacturer>Namco (Midway license)</manufacturer>
                <rom name="pm1_prg1.6e" merge="pm1_prg1.6e" size="4" crc="00000001"/>
                <rom name="pacman.6f" size="4" crc="00000003"/>
                <display tag="screen" type="raster" rotate="90" width="288" height="224"/>
                <input players="2" coins="2"/>
                <driver status="good"/>
            </machine>
            <machine name="area51" sourcefile="jaguar.cpp">
                <description>Area 51 (R3000)</description>
                <year>1995</year>
                <manufacturer>Atari Games</manufacturer>
                <rom name="a51.bin" size="4" crc="00000004"/>
                <disk name="area51" sha1="abc"/>
                <driver status="good"/>
            </machine>
            <machine name="lions" sourcefile="slots.cpp">
                <description>100 Lions</description>
                <year>2001</year>
                <rom name="l.bin" size="4" crc="00000005"/>
                <driver status="good"/>
            </machine>
            <machine name="z80" sourcefile="z80.cpp" isdevice="yes" runnable="no">
                <description>Zilog Z80</description>
            </machine>
        </mame>
        """;

    private const string Catver = """
        [FOLDER_SETTINGS]
        RootFolderIcon mame

        [Category]
        puckman=Maze / Collect
        pacman=Maze / Collect
        area51=Shooter / Gun
        lions=Slot Machine / Video Slot

        [VerAdded]
        pacman=0.1
        """;

    private static List<MameMachine> Machines()
    {
        var cat = MameXml.ReadCatver(new StringReader(Catver));
        var list = MameXml.Read(new MemoryStream(Encoding.UTF8.GetBytes(ListXml))).ToList();
        foreach (var m in list)
            m.Category = cat.GetValueOrDefault(m.Name);
        return list;
    }

    [Fact]
    public void Reads_every_field_of_mames_list()
    {
        var all = Machines();
        Assert.Equal(5, all.Count);
        var pac = all.Single(m => m.Name == "pacman");
        Assert.Equal("Pac-Man (Midway)", pac.Description);
        Assert.Equal("1980", pac.Year);
        Assert.Equal("Namco (Midway license)", pac.Manufacturer);
        Assert.Equal("puckman", pac.CloneOf);
        Assert.True(pac.IsVertical);
        Assert.Equal("good", pac.Status);
        Assert.Equal("Maze / Collect", pac.Category);
        Assert.Equal("joy", all.Single(m => m.Name == "puckman").Controls);
        Assert.Single(all.Single(m => m.Name == "area51").Disks);
        Assert.True(all.Single(m => m.Name == "z80").IsDevice);
    }

    [Fact]
    public void Filters_leave_out_slots_devices_and_clones()
    {
        var all = Machines().ToDictionary(m => m.Name);
        var filters = new MameFilters();
        Assert.Null(filters.Excludes(all["puckman"]));
        Assert.Equal("clone", filters.Excludes(all["pacman"]));
        Assert.Equal("casino", filters.Excludes(all["lions"]));
        Assert.Equal("system", filters.Excludes(all["z80"]));
        Assert.Null((filters with { HideCasino = false }).Excludes(all["lions"]));
    }

    [Theory]
    [InlineData("Gambling / Cards", "casino")]
    [InlineData("Gambling / Misc. * Mature *", "casino")]
    [InlineData("Casino / Cards", "casino")]
    [InlineData("Slot Machine / Reels", "casino")]
    [InlineData("Musical Instrument / Digital Piano", "not arcade")]
    [InlineData("Musical Instrument Accessory / MIDI Expander", "not arcade")]
    [InlineData("Music Player / CD", "not arcade")]
    [InlineData("Player / DVD", "not arcade")]
    [InlineData("Tabletop / Mahjong", "mahjong")]
    [InlineData("Tabletop / Cards", null)]
    [InlineData("Music Game / Dance", null)]
    [InlineData("Shooter / Misc.", null)]
    [InlineData("Misc. / Print Club", "not arcade")]
    [InlineData("Game Console/Computer / Home", "not arcade")]
    [InlineData("Tablet / Android", "not arcade")]
    [InlineData("Computer Graphic Workstation", "not arcade")]
    [InlineData("Medal Game / Action", "casino")]
    public void Filters_know_the_category_names_the_category_list_uses_now(string category, string? reason)
    {
        var machine = Machines().First(m => m.Name == "puckman");
        machine.Category = category;
        Assert.Equal(reason, new MameFilters().Excludes(machine));
        if (reason == "casino")
            Assert.Null((new MameFilters { HideCasino = false, HideMature = false }).Excludes(machine));
        if (reason == "not arcade")
            Assert.Null((new MameFilters { HideNonArcade = false }).Excludes(machine));
    }

    [Fact]
    public void Merged_sets_are_checked_by_crc_and_chds_by_folder()
    {
        using var tmp = new TempDir();
        // A merged set: the clone's ROMs live in the parent's zip, under any name.
        MakeZip(tmp.Path, "puckman", ("a.bin", 1), ("b.bin", 2), ("pacman/c.bin", 3));
        MakeZip(tmp.Path, "area51", ("a51.bin", 4));
        var all = Machines().ToDictionary(m => m.Name);
        var checker = new MameSetChecker([tmp.Path], all);

        Assert.Equal(MameSetState.Complete, checker.Check(all["puckman"]).State);
        var pac = checker.Check(all["pacman"]);
        Assert.Equal(MameSetState.Complete, pac.State);
        Assert.EndsWith("puckman.zip", pac.ZipPath);

        var area51 = checker.Check(all["area51"]);
        Assert.Equal(MameSetState.Incomplete, area51.State);
        Assert.Equal(1, area51.MissingDisks);
        tmp.Write("area51/area51.chd", [0]);
        Assert.Equal(MameSetState.Complete, checker.Check(all["area51"]).State);

        Assert.Equal(MameSetState.Missing, checker.Check(all["lions"]).State);
    }

    [Fact]
    public void A_missing_rom_makes_a_set_incomplete()
    {
        using var tmp = new TempDir();
        MakeZip(tmp.Path, "puckman", ("a.bin", 1));
        var all = Machines().ToDictionary(m => m.Name);
        var result = new MameSetChecker([tmp.Path], all).Check(all["puckman"]);
        Assert.Equal(MameSetState.Incomplete, result.State);
        Assert.Equal(1, result.MissingRoms);
    }

    [Theory]
    [InlineData("Street Fighter II: The World Warrior (World 910522)", "Street Fighter II: The World Warrior", "World 910522", "World")]
    [InlineData("Pac-Man (Midway)", "Pac-Man", "Midway", null)]
    [InlineData("Simpsons, The (4 Players World, set 1)", "The Simpsons", "4 Players World, set 1", "World")]
    [InlineData("Galaga", "Galaga", null, null)]
    public void Mame_descriptions_become_titles_and_tags(string description, string title, string? tags, string? region)
    {
        var g = MameLibrary.ToGame(new MameMachine { Name = "x", Description = description, Year = "1991?", Category = "Fighter / Versus * Mature *" });
        Assert.Equal(title, g.Title);
        Assert.Equal(tags, g.Tags);
        Assert.Equal(region, g.Region);
        Assert.Equal(1991, g.Year);
        Assert.Equal("Fighter", g.Genre);
        Assert.Equal("x", g.Serial);
    }

    [Fact]
    public void Mame_gets_its_look_rotation_and_artwork_choice()
    {
        var crt = DisplaySettings.Recommended("arcade");
        var args = crt.MameArgs().ToList();
        Assert.Contains("crt-geom-deluxe", args);
        Assert.Contains("-nounevenstretch", args);
        Assert.DoesNotContain("-view", args);

        var tate = new DisplaySettings { Shader = ShaderChoice.Unchanged, Rotation = 3, Bezel = false, Aspect = AspectChoice.Fill };
        args = [.. tate.MameArgs()];
        Assert.DoesNotContain("-video", args);
        Assert.Contains("-rol", args);
        Assert.Contains("-nokeepaspect", args);
        Assert.Contains("-view", args);

        Assert.True(DisplaySettings.FromJson("""{"Shader":"Off"}""")!.Bezel);
    }

    [Fact]
    public void Mame_states_and_launch_arguments()
    {
        using var tmp = new TempDir();
        tmp.Write("mame.exe", [0]);
        tmp.Write("sta/sf2/1.sta", [1]);
        tmp.Write("sta/sf2/auto.sta", [1]);
        tmp.Write("sta/sf2/notes.txt", [1]);
        var states = MameAdapter.ListStates(Path.Combine(tmp.Path, "sta"), "sf2");
        Assert.Equal([-1, 1], states.Select(s => s.Slot).Order());

        var mame = new MameAdapter(tmp.Path) { RomFolders = [@"E:\MAME"], AutoSaveAndResume = true };
        var plan = mame.Plan("sf2", @"F:\MAME", DisplaySettings.Recommended("arcade"), null, @"\\.\DISPLAY2");
        var a = plan.StartInfo.ArgumentList;
        Assert.Equal("sf2", a[0]);
        Assert.Equal($@"{Path.Combine(tmp.Path, "roms")};F:\MAME;E:\MAME", a[a.IndexOf("-rompath") + 1]);
        Assert.Equal(@"\\.\DISPLAY2", a[a.IndexOf("-screen") + 1]);
        Assert.Contains("-autosave", a);
        Assert.True(plan.StartInfo.CreateNoWindow);

        var load = mame.Plan("sf2", null, DisplaySettings.Recommended("arcade"), 1);
        Assert.Equal("1", load.StartInfo.ArgumentList[load.StartInfo.ArgumentList.IndexOf("-state") + 1]);
        Assert.DoesNotContain("-autosave", load.StartInfo.ArgumentList);
    }

    [Theory]
    [InlineData("0.289", 289)]
    [InlineData("mame0290", 290)]
    [InlineData(null, 0)]
    public void Mame_versions_compare_as_numbers(string? version, int number) =>
        Assert.Equal(number, MameAdapter.VersionNumber(version));

    [Fact]
    public void A_self_extracting_archive_gives_up_its_7z()
    {
        using var tmp = new TempDir();
        byte[] stub = [.. Enumerable.Repeat((byte)'M', 1000)];
        byte[] archive = [(byte)'7', (byte)'z', 0xBC, 0xAF, 0x27, 0x1C, 0, 4, 1, 2, 3];
        var exe = tmp.Write("mame0290b_x64.exe", [.. stub, .. archive]);
        var inner = EmulatorInstaller.UnwrapSelfExtractor(exe);
        Assert.Equal(archive, File.ReadAllBytes(inner));
        Assert.Equal("0.290", EmulatorInstaller.MameVersion("mame0290"));
    }

    [Fact]
    public void Clones_in_a_merged_set_can_share_their_parents_zip()
    {
        using var tmp = new TempDir();
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var root = db.GetOrCreateRoot("ABCD1234", "ROMS", "mame", "E:\\", false);
        var parent = new GameRecord { PlatformId = "arcade", Title = "Puck Man", SortTitle = "puck man", Serial = "puckman" };
        var clone = new GameRecord { PlatformId = "arcade", Title = "Pac-Man", SortTitle = "pac-man", Serial = "pacman" };
        db.AddGames([
            (parent, [new GameFileRecord { RootId = root.Id, RelativePath = "puckman.zip", Size = 1 }]),
            (clone, [new GameFileRecord { RootId = root.Id, RelativePath = "puckman.zip", Size = 1 }]),
        ]);
        Assert.Single(db.GetFiles(clone.Id));
        Assert.Equal(2, db.GetGamesBySerial("arcade").Count);
        Assert.Equal(1, db.DeleteGames([clone.Id]));
        Assert.Single(db.GetGamesBySerial("arcade"));
        Assert.Single(db.GetFiles(parent.Id));
    }

    private static void MakeZip(string folder, string set, params (string Name, uint Crc)[] entries)
    {
        // Stored entries whose CRC is forced to a chosen value, by writing data that hashes to it is
        // impractical, so write real data and register the CRC the checker will compute instead.
        using var zip = ZipFile.Open(Path.Combine(folder, set + ".zip"), ZipArchiveMode.Create);
        foreach (var (name, crc) in entries)
        {
            var e = zip.CreateEntry(name);
            using var s = e.Open();
            s.Write(CrcData.For(crc));
        }
    }
}

/// <summary>Four bytes whose CRC-32 is a chosen value, so test zips match the CRCs in the sample list.</summary>
internal static class CrcData
{
    public static byte[] For(uint target)
    {
        // CRC-32 is linear: find four bytes x with crc(x) == target by inverting the final register step.
        var table = new uint[256];
        var rev = new byte[256];
        for (uint i = 0; i < 256; i++)
        {
            var c = i;
            for (var k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            table[i] = c;
            rev[c >> 24] = (byte)i;
        }
        // Run the register backwards from the wanted final value for four steps.
        var crc = target ^ 0xFFFFFFFF;
        var idx = new byte[4];
        for (var i = 3; i >= 0; i--)
        {
            idx[i] = rev[crc >> 24];
            crc = ((crc ^ table[idx[i]]) << 8);
        }
        // Then forwards from the initial register to pick the data bytes.
        var data = new byte[4];
        var reg = 0xFFFFFFFF;
        for (var i = 0; i < 4; i++)
        {
            data[i] = (byte)((reg ^ idx[i]) & 0xFF);
            reg = table[idx[i]] ^ (reg >> 8);
        }
        return data;
    }
}
