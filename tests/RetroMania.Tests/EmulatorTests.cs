using System.Security.Cryptography;
using System.Text;
using RetroMania.Core.Bios;
using RetroMania.Core.Data;
using RetroMania.Core.Emulators;
using RetroMania.Core.Library;
using RetroMania.Core.Platforms;

namespace RetroMania.Tests;

public class EmulatorTests
{
    [Fact]
    public void Platforms_get_a_recommended_look()
    {
        Assert.Equal(ShaderChoice.Crt, DisplaySettings.Recommended("snes").Shader);
        Assert.True(DisplaySettings.Recommended("snes").IntegerScale);
        Assert.Equal(1, DisplaySettings.Recommended("snes").RunAhead);
        Assert.Equal(ShaderChoice.Lcd, DisplaySettings.Recommended("gba").Shader);
        Assert.Equal(ShaderChoice.CrtLight, DisplaySettings.Recommended("psx").Shader);
        Assert.False(DisplaySettings.Recommended("psx").IntegerScale);
        Assert.Equal(ShaderChoice.Off, DisplaySettings.Recommended("dreamcast").Shader);
    }

    [Fact]
    public void A_games_own_display_settings_win_and_survive_a_round_trip()
    {
        var mine = new DisplaySettings { Shader = ShaderChoice.Scanlines, Rotation = 1, Aspect = AspectChoice.FourByThree };
        var back = DisplaySettings.For("snes", mine.ToJson());
        Assert.Equal(mine, back);
        Assert.Equal(DisplaySettings.Recommended("snes"), DisplaySettings.For("snes", null));
        Assert.Equal(DisplaySettings.Recommended("snes"), DisplaySettings.For("snes", "not json"));
        Assert.Contains("video_rotation = \"1\"", back.RetroArchLines());
        Assert.Contains("aspect_ratio_index = \"0\"", back.RetroArchLines());
        Assert.Contains("run_ahead_enabled = \"false\"", back.RetroArchLines());
    }

    [Fact]
    public void A_surround_sound_device_gets_a_sound_driver_that_plays_on_it()
    {
        Assert.Equal(["audio_driver = \"dsound\""], RetroArchAdapter.AudioLines("wasapi", 8));
        Assert.Equal(["audio_driver = \"dsound\""], RetroArchAdapter.AudioLines("xaudio", 6));
        Assert.Equal(["audio_driver = \"dsound\""], RetroArchAdapter.AudioLines(null, 8));
        // Stereo, a device that can't be read, and a driver the user picked are all left as they are.
        Assert.Empty(RetroArchAdapter.AudioLines("wasapi", 2));
        Assert.Empty(RetroArchAdapter.AudioLines("wasapi", null));
        Assert.Empty(RetroArchAdapter.AudioLines("sdl2", 8));
    }

    [Fact]
    public void Ini_edits_keep_everything_else()
    {
        var ini = IniFile.Parse("; PCSX2\n[UI]\nTheme = Dark\n\n[EmuCore]\nSpeedHacks = true\n");
        ini.Set("UI", "SetupWizardIncomplete", "false");
        ini.Set("EmuCore", "SpeedHacks", "false");
        ini.Set("Folders", "Bios", @"C:\bios");
        var text = ini.ToString();
        Assert.Contains("; PCSX2", text, StringComparison.Ordinal);
        Assert.Equal("Dark", ini.Get("ui", "theme"));
        Assert.Equal("false", ini.Get("UI", "SetupWizardIncomplete"));
        Assert.Equal("false", ini.Get("EmuCore", "SpeedHacks"));
        Assert.Equal(@"C:\bios", ini.Get("Folders", "Bios"));
        Assert.True(text.IndexOf("SetupWizardIncomplete", StringComparison.Ordinal) < text.IndexOf("[EmuCore]", StringComparison.Ordinal));
    }

    [Fact]
    public void Dolphin_reads_the_game_id_and_lists_its_states()
    {
        using var tmp = new TempDir();
        var iso = tmp.Write("game.iso", [.. "GTEE01"u8, 0, 0, 0, 0]);
        Assert.Equal("GTEE01", new DolphinAdapter(tmp.Path, tmp.Path).GameId(iso));
        Assert.Null(new DolphinAdapter(tmp.Path, tmp.Path).GameId(tmp.Write("junk.iso", [0, 1, 2, 3, 4, 5, 6])));

        tmp.Write("StateSaves/GTEE01.s01", [1]);
        tmp.Write("StateSaves/GTEE01.s10", [1]);
        tmp.Write("StateSaves/GZLE01.s01", [1]);
        var states = DolphinAdapter.ListStates(Path.Combine(tmp.Path, "StateSaves"), "GTEE01");
        Assert.Equal([1, 10], states.Select(s => s.Slot).Order());
    }

    [Fact]
    public void Pcsx2_reads_the_disc_serial_from_system_cnf_and_lists_states()
    {
        using var tmp = new TempDir();
        var iso = tmp.Write("game.iso", MakeIso("SYSTEM.CNF;1", "BOOT2 = cdrom0:\\SLES_503.30;1\r\nVER = 1.00\r\n"));
        Assert.Equal("SLES-50330", Pcsx2Adapter.Serial(iso));

        tmp.Write("sstates/SLES-50330 (A1B2C3D4).01.p2s", [1]);
        tmp.Write("sstates/SLES-50330 (A1B2C3D4).resume.p2s", [1]);
        var states = Pcsx2Adapter.ListStates(Path.Combine(tmp.Path, "sstates"), "SLES-50330");
        Assert.Contains(states, s => s.IsAuto);
        Assert.Contains(states, s => s.Slot == 1);
    }

    [Fact]
    public void GameCube_falls_back_to_the_RetroArch_core_when_Dolphin_is_missing()
    {
        using var tmp = new TempDir();
        tmp.Write("ra/retroarch.exe", [0]);
        tmp.Write("ra/cores/dolphin_libretro.dll", [0]);
        var ra = new RetroArchAdapter(new RetroArchOptions { InstallFolder = Path.Combine(tmp.Path, "ra"), SaveStateFolder = tmp.Path, WorkFolder = tmp.Path });
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var game = new GameRecord { PlatformId = "gc", Title = "Game" };

        var noDolphin = new GameLauncher(db, new RootResolver(db), new EmulatorSet(() => ra, () => null));
        Assert.Equal(EmulatorKind.RetroArch, noDolphin.ChooseEmulator(game));

        tmp.Write("dolphin/Dolphin.exe", [0]);
        var withDolphin = new GameLauncher(db, new RootResolver(db), new EmulatorSet(() => ra, () => new DolphinAdapter(Path.Combine(tmp.Path, "dolphin"), tmp.Path)));
        Assert.Equal(EmulatorKind.Dolphin, withDolphin.ChooseEmulator(game));

        game.Emulator = nameof(EmulatorKind.RetroArch);
        Assert.Equal(EmulatorKind.RetroArch, withDolphin.ChooseEmulator(game));
    }

    [Fact]
    public void Play_starts_from_the_beginning_and_the_automatic_save_loads_only_when_asked_for()
    {
        using var tmp = new TempDir();
        tmp.Write("ra/retroarch.exe", [0]);
        tmp.Write("ra/cores/fuse_libretro.dll", [0]);
        var ra = new RetroArchAdapter(new RetroArchOptions
        {
            InstallFolder = Path.Combine(tmp.Path, "ra"),
            SaveStateFolder = Path.Combine(tmp.Path, "states"),
            WorkFolder = tmp.Path,
            AutoSaveAndResume = true,
        });
        var spectrum = PlatformCatalog.Find("zxspectrum")!;
        string Config() => File.ReadAllText(Path.Combine(tmp.Path, "retromania-append.cfg"));

        // Play: the game still saves on exit, but that save is not loaded.
        ra.Plan(spectrum, [@"Q:\Manic Miner.tzx"], "Manic Miner", null, null);
        Assert.Contains("savestate_auto_save = \"true\"", Config());
        Assert.Contains("savestate_auto_load = \"false\"", Config());

        // The Auto save tile: it is loaded.
        ra.Plan(spectrum, [@"Q:\Manic Miner.tzx"], "Manic Miner", null, null, resume: true);
        Assert.Contains("savestate_auto_load = \"true\"", Config());

        // A numbered save is loaded by its slot, never the automatic one.
        var slot = ra.Plan(spectrum, [@"Q:\Manic Miner.tzx"], "Manic Miner", null, 2);
        Assert.Contains("savestate_auto_load = \"false\"", Config());
        Assert.Contains("-e", slot.StartInfo.ArgumentList);

        // A stick set to act as the D-pad goes into both the launch config and the remap file a saved remap would win from.
        ra.Plan(spectrum, [@"Q:\Manic Miner.tzx"], "Manic Miner", null, null, null, ["input_player1_analog_dpad_mode = \"3\""]);
        Assert.Contains("input_player1_analog_dpad_mode = \"3\"", Config());
        Assert.Contains("input_player1_analog_dpad_mode = \"3\"", File.ReadAllLines(Path.Combine(tmp.Path, "ra", "config", "remaps", "Fuse", "Fuse.rmp")));
        Assert.True(RetroMania.Core.Doctor.RetroArchSettings.IsAllowed("input_player1_analog_dpad_mode", "3"));
        Assert.False(RetroMania.Core.Doctor.RetroArchSettings.IsAllowed("input_player1_analog_dpad_mode", "7"));
        ra.Plan(spectrum, [@"Q:\Manic Miner.tzx"], "Manic Miner", null, null);
        Assert.DoesNotContain("analog_dpad", Config());

        // A game on several disks gets one-press disk swapping; a one-disk game does not.
        Assert.DoesNotContain("input_disk_next", Config());
        ra.Plan(spectrum, [@"Q:\Elite (Side A).tzx", @"Q:\Elite (Side B).tzx"], "Elite", null, null);
        Assert.Contains("input_disk_eject_toggle = \"end\"", Config());
        Assert.Contains("input_disk_next = \"pagedown\"", Config());
        Assert.Equal(["Q:\\Elite (Side A).tzx", "Q:\\Elite (Side B).tzx"], File.ReadAllLines(Path.Combine(tmp.Path, "Elite.m3u")));
        // The stick clicks swap disks on a floppy machine with an XInput pad, and never on a disc console.
        var amiga = PlatformCatalog.Find("amiga")!;
        Assert.Contains("input_disk_next_btn = \"9\"", RetroArchAdapter.DiskSwapLines(amiga, 2, "xinput"));
        Assert.DoesNotContain(RetroArchAdapter.DiskSwapLines(amiga, 2, "sdl2"), l => l.Contains("_btn"));
        Assert.DoesNotContain(RetroArchAdapter.DiskSwapLines(PlatformCatalog.Find("psx")!, 3, "xinput"), l => l.Contains("_btn"));
        Assert.Empty(RetroArchAdapter.DiskSwapLines(amiga, 1, "xinput"));

        // The kind of controller in a port goes into the core's remap file, the only place RetroArch reads it from,
        // and never into the launch config.
        var remap = Path.Combine(tmp.Path, "ra", "config", "remaps", "Fuse", "Fuse.rmp");
        ra.Plan(spectrum, [@"Q:\Manic Miner.tzx"], "Manic Miner", null, null, null, ["input_libretro_device_p1 = \"513\""]);
        Assert.Equal(["input_libretro_device_p1 = \"513\""], File.ReadAllLines(remap));
        Assert.DoesNotContain("input_libretro_device", Config());
        // RetroArch rewrites the file on exit with everything it knows; a launch without the fix takes only our line out.
        File.WriteAllLines(remap, ["input_libretro_device_p1 = \"513\"", "input_player1_analog_dpad_mode = \"1\""]);
        ra.Plan(spectrum, [@"Q:\Manic Miner.tzx"], "Manic Miner", null, null);
        Assert.Equal(["input_player1_analog_dpad_mode = \"1\""], File.ReadAllLines(remap));
        // A game with its own remap file has that one changed, and gets its own value back afterwards.
        var own = tmp.Write("ra/config/remaps/Fuse/Jetpac.rmp", "input_libretro_device_p1 = \"257\"\n");
        ra.Plan(spectrum, [@"Q:\Jetpac.tzx"], "Jetpac", null, null, null, ["input_libretro_device_p1 = \"513\""]);
        Assert.Contains("input_libretro_device_p1 = \"513\"", File.ReadAllText(own));
        ra.Plan(spectrum, [@"Q:\Jetpac.tzx"], "Jetpac", null, null);
        Assert.Contains("input_libretro_device_p1 = \"257\"", File.ReadAllText(own));
        Assert.Equal(["input_player1_analog_dpad_mode = \"1\""], File.ReadAllLines(remap));

        // A save state is its file and the picture beside it.
        var state = tmp.Write("states/Fuse/Manic Miner.state.auto", [0]);
        var picture = tmp.Write("states/Fuse/Manic Miner.state.auto.png", [0]);
        var found = RetroArchAdapter.ListStates(Path.Combine(tmp.Path, "states", "Fuse"), "Manic Miner").Single();
        Assert.True(found.IsAuto);
        Assert.Equal([Path.GetFullPath(state), Path.GetFullPath(picture)], GameLauncher.FilesOf(found).Select(Path.GetFullPath));
    }

    [Fact]
    public void A_games_emulator_core_and_display_are_saved()
    {
        using var tmp = new TempDir();
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var root = db.GetOrCreateRoot("ABCD1234", "ROMS", "", "Z:\\", false);
        var game = new GameRecord { PlatformId = "gc", Title = "Game", SortTitle = "game" };
        db.AddGames([(game, [new GameFileRecord { RootId = root.Id, RelativePath = "game.iso", Size = 1 }])]);

        db.SaveGameSetup(game.Id, "RetroArch", "dolphin", "{\"Shader\":\"Off\"}");
        var saved = db.GetGame(game.Id)!;
        Assert.Equal("RetroArch", saved.Emulator);
        Assert.Equal("dolphin", saved.Core);
        Assert.Equal(ShaderChoice.Off, DisplaySettings.For("gc", saved.Display).Shader);
    }

    private const string SampleDat = """
        clrmamepro (
        	name "System"
        )

        game (
        	name "System"
        	comment "Sony - PlayStation"
        	rom ( name scph5500.bin size 16 crc 00000000 md5 {0} sha1 0 )
        	rom ( name scph5502.bin size 16 crc 00000000 md5 {1} sha1 0 )

        	comment "Atari - Lynx"
        	rom ( name lynxboot.img size 16 crc 00000000 md5 {2} sha1 0 )
        )
        """;

    [Fact]
    public async Task Bios_files_are_matched_by_checksum_whatever_their_name()
    {
        using var tmp = new TempDir();
        byte[] jp = [.. Enumerable.Repeat((byte)1, 16)], eu = [.. Enumerable.Repeat((byte)2, 16)], lynx = [.. Enumerable.Repeat((byte)3, 16)];
        var dat = string.Format(System.Globalization.CultureInfo.InvariantCulture, SampleDat, Md5(jp), Md5(eu), Md5(lynx));
        var groups = BiosCatalog.Parse(dat);
        Assert.Contains(groups, g => g.PlatformId == "psx" && g.Blocking && g.Files.Count == 2);
        Assert.Contains(groups, g => g.PlatformId == "lynx" && !g.Blocking);

        var paths = new AppPaths(Path.Combine(tmp.Path, "data"));
        Directory.CreateDirectory(Path.Combine(paths.DataFolder, "cache"));
        File.WriteAllText(Path.Combine(paths.DataFolder, "cache", "System.dat"), dat);
        var db = new LibraryDatabase(paths.Database);
        var system = Path.Combine(tmp.Path, "retroarch-system");
        Directory.CreateDirectory(system);
        var bios = new BiosService(db, paths, new HttpClient(new NoNetwork())) { SystemFolders = () => [system] };
        await bios.LoadAsync();

        Assert.Single(bios.MissingBlocking("psx"));

        tmp.Write("mine/PS One Europe.BIN", eu);
        tmp.Write("mine/notes.txt", "not a bios");
        var result = await bios.ImportFolderAsync(Path.Combine(tmp.Path, "mine"));

        Assert.Equal(["scph5502.bin"], result.Added);
        Assert.True(File.Exists(Path.Combine(system, "scph5502.bin")));
        Assert.Empty(bios.MissingBlocking("psx"));
        Assert.False(bios.Check("lynx").Single().Satisfied);
    }

    private static string Md5(byte[] data) => Convert.ToHexStringLower(MD5.HashData(data));

    private sealed class NoNetwork : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new HttpRequestException("offline");
    }

    /// <summary>A tiny ISO 9660 image holding one file in its root directory.</summary>
    private static byte[] MakeIso(string name, string content)
    {
        const int sector = 2048;
        var iso = new byte[sector * 20];
        var pvd = 16 * sector;
        iso[pvd] = 1;
        Encoding.ASCII.GetBytes("CD001").CopyTo(iso, pvd + 1);
        // Root directory record at offset 156: extent at sector 18, one sector long.
        BitConverter.GetBytes(18u).CopyTo(iso, pvd + 156 + 2);
        BitConverter.GetBytes((uint)sector).CopyTo(iso, pvd + 156 + 10);
        var dir = 18 * sector;
        var nameBytes = Encoding.ASCII.GetBytes(name);
        iso[dir] = (byte)(33 + nameBytes.Length + (nameBytes.Length % 2 == 0 ? 1 : 0));
        BitConverter.GetBytes(19u).CopyTo(iso, dir + 2);
        var data = Encoding.ASCII.GetBytes(content);
        BitConverter.GetBytes((uint)data.Length).CopyTo(iso, dir + 10);
        iso[dir + 32] = (byte)nameBytes.Length;
        nameBytes.CopyTo(iso, dir + 33);
        data.CopyTo(iso, 19 * sector);
        return iso;
    }
}
