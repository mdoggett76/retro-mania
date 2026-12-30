using System.IO.Compression;
using System.Text;
using RetroMania.Core.Data;
using RetroMania.Core.Emulators;
using RetroMania.Core.Import;
using RetroMania.Core.Platforms;

namespace RetroMania.Tests;

public class StandaloneEmulatorTests
{
    [Theory]
    [InlineData(EmulatorKind.Rpcs3, "rpcs3-v0.0.44-20783-127867be_win64_msvc.7z")]
    [InlineData(EmulatorKind.Xemu, "xemu-0.8.141-windows-x86_64.zip")]
    [InlineData(EmulatorKind.Xenia, "xenia_canary_windows_.zip")]
    [InlineData(EmulatorKind.Cemu, "cemu-2.6-windows-x64.zip")]
    [InlineData(EmulatorKind.Azahar, "azahar-windows-msvc-2127.1.1.zip")]
    [InlineData(EmulatorKind.Vita3K, "windows-latest.zip")]
    public void The_Windows_download_is_picked_from_a_release(EmulatorKind kind, string expected)
    {
        string[] names =
        [
            "rpcs3-v0.0.44-20783-127867be_win64_msvc.7z.sha256", "rpcs3-v0.0.44-20783-127867be_win64_msvc.7z",
            "xemu-0.8.141-dbg-windows-x86_64.zip", "xemu-0.8.141-windows-arm64.zip", "xemu-0.8.141-windows-x86_64-pdb.zip", "xemu-0.8.141-windows-x86_64.zip",
            "xenia_canary_windows_.zip", "cemu-2.6-ubuntu-22.04-x64.zip", "cemu-2.6-windows-x64.zip",
            "azahar-libretro-windows-x86_64-2127.1.1.zip", "azahar-windows-msvc-2127.1.1-installer.exe", "azahar-windows-msvc-2127.1.1.zip", "azahar-windows-mxe-2127.1.1.zip",
            "windows-arm64-latest.zip", "windows-latest.7z", "windows-latest.zip", "ubuntu-latest.zip",
        ];
        Assert.Equal(expected, StandaloneEmulators.For(kind)!.PickAsset(names));
    }

    [Fact]
    public void Each_emulator_starts_its_game_full_screen()
    {
        using var tmp = new TempDir();
        foreach (var spec in StandaloneEmulators.All)
        {
            tmp.Write(spec.Folder + "/" + spec.ExeName, "exe");
            var plan = new StandaloneAdapter(spec, Path.Combine(tmp.Path, spec.Folder)).Plan(@"D:\Games\A Game.iso");
            Assert.Contains(@"D:\Games\A Game.iso", plan.StartInfo.ArgumentList);
            Assert.Contains(plan.StartInfo.ArgumentList, a => a.Contains("full", StringComparison.OrdinalIgnoreCase) || a == "-f");
            Assert.Contains(PlatformCatalog.All, p => p.Emulator == spec.Kind);
        }
        Assert.Equal(["-full-screen", "-dvd_path", "x.iso"], StandaloneEmulators.For(EmulatorKind.Xemu)!.Arguments("x.iso"));
        Assert.Equal("0.0.44-20783", EmulatorInstaller.StandaloneVersion(EmulatorKind.Rpcs3, "build-127867be", "rpcs3-v0.0.44-20783-127867be_win64_msvc.7z"));
        Assert.Equal("0.8.141", EmulatorInstaller.StandaloneVersion(EmulatorKind.Xemu, "v0.8.141", "xemu-0.8.141-windows-x86_64.zip"));
    }

    [Fact]
    public void A_zip_with_one_wrapping_folder_unpacks_without_it()
    {
        using var tmp = new TempDir();
        var zip = Path.Combine(tmp.Path, "e.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            foreach (var name in new[] { @"azahar-1\azahar.exe", @"azahar-1\plugins\a.dll", @"azahar-1\..\..\escape.txt" })
            {
                using var w = new StreamWriter(z.CreateEntry(name).Open());
                w.Write("x");
            }
        }
        var target = Path.Combine(tmp.Path, "out", "Azahar");
        EmulatorInstaller.ExtractZip(zip, target);

        Assert.True(File.Exists(Path.Combine(target, "azahar.exe")));
        Assert.True(File.Exists(Path.Combine(target, "plugins", "a.dll")));
        Assert.False(File.Exists(Path.Combine(tmp.Path, "escape.txt")));
        Assert.False(File.Exists(Path.Combine(tmp.Path, "out", "escape.txt")));
    }

    private static byte[] Sfo(params (string Key, string Value)[] entries)
    {
        var keys = new MemoryStream();
        var data = new MemoryStream();
        var index = new MemoryStream();
        using var iw = new BinaryWriter(index);
        foreach (var (k, v) in entries)
        {
            var bytes = Encoding.UTF8.GetBytes(v + "\0");
            iw.Write((ushort)keys.Length);
            iw.Write((ushort)0x0204);
            iw.Write((uint)bytes.Length);
            iw.Write((uint)bytes.Length);
            iw.Write((uint)data.Length);
            keys.Write(Encoding.ASCII.GetBytes(k + "\0"));
            data.Write(bytes);
        }
        var keyStart = 20 + (int)index.Length;
        var file = new MemoryStream();
        using var w = new BinaryWriter(file);
        w.Write("\0PSF"u8);
        w.Write(0x101u);
        w.Write((uint)keyStart);
        w.Write((uint)(keyStart + keys.Length));
        w.Write((uint)entries.Length);
        w.Write(index.ToArray());
        w.Write(keys.ToArray());
        w.Write(data.ToArray());
        return file.ToArray();
    }

    [Fact]
    public async Task Unpacked_games_are_each_one_entry()
    {
        using var tmp = new TempDir();
        tmp.Write("PS3/Sky Racer [BLES01234]/PS3_GAME/PARAM.SFO", Sfo(("TITLE", "Sky Racer\nDeluxe"), ("TITLE_ID", "BLES01234")));
        tmp.Write("PS3/Sky Racer [BLES01234]/PS3_GAME/USRDIR/EBOOT.BIN", new byte[64]);
        tmp.Write("PS3/Sky Racer [BLES01234]/PS3_GAME/USRDIR/data/level1.bin", new byte[64]);
        tmp.Write("PS3/Sky Racer [BLES01234]/PS3_DISC.SFB", new byte[16]);
        tmp.Write("PS3/Loose Disc.iso", new byte[64]);
        tmp.Write("Wii U/Kart Party [ABCD01]/code/kart.rpx", new byte[64]);
        tmp.Write("Wii U/Kart Party [ABCD01]/meta/meta.xml", "<menu><longname_en type=\"string\" length=\"512\">Kart Party &amp; Friends</longname_en></menu>");
        tmp.Write("Wii U/Kart Party [ABCD01]/content/track.bin", new byte[64]);
        tmp.Write("Wii U/Packed Game.wua", new byte[64]);
        tmp.Write("Xbox 360/Halo Clone/default.xex", new byte[64]);
        tmp.Write("Xbox 360/Halo Clone/maps/a.bin", new byte[64]);
        tmp.Write("Xbox 360/Disc Game.iso", new byte[64]);
        tmp.Write("Xbox/Old Game.iso", new byte[64]);
        tmp.Write("3DS/Pocket Quest.3ds", new byte[64]);
        tmp.Write("loose/Arcade Port.xex", [.. "XEX2"u8, .. new byte[60]]);
        tmp.Write("loose/Star Raider.xex", [0xFF, 0xFF, .. new byte[62]]);

        var db = new LibraryDatabase(Path.Combine(tmp.Path, "lib", "library.db"));
        var games = await new RomScanner(db, new ScanOptions()).ScanAsync([tmp.Path]);

        Assert.Equal(10, games.Count);
        Assert.Equal("xbox360", Assert.Single(games, g => g.Title == "Arcade Port").Platform?.Id);
        Assert.Equal("atari800", Assert.Single(games, g => g.Title == "Star Raider").Platform?.Id);
        var ps3 = Assert.Single(games, g => g.Title == "Sky Racer Deluxe");
        Assert.Equal("ps3", ps3.Platform?.Id);
        Assert.Equal("BLES01234", ps3.Serial);
        Assert.EndsWith("EBOOT.BIN", ps3.Files[0].Path);
        Assert.Equal("ps3", Assert.Single(games, g => g.Title == "Loose Disc").Platform?.Id);
        var wiiu = Assert.Single(games, g => g.Title == "Kart Party & Friends");
        Assert.Equal("wiiu", wiiu.Platform?.Id);
        Assert.EndsWith("kart.rpx", wiiu.Files[0].Path);
        Assert.Equal("wiiu", Assert.Single(games, g => g.Title == "Packed Game").Platform?.Id);
        Assert.Equal("xbox360", Assert.Single(games, g => g.Title == "Halo Clone").Platform?.Id);
        Assert.Equal("xbox360", Assert.Single(games, g => g.Title == "Disc Game").Platform?.Id);
        Assert.Equal("xboxog", Assert.Single(games, g => g.Title == "Old Game").Platform?.Id);
        Assert.Equal("3ds", Assert.Single(games, g => g.Title == "Pocket Quest").Platform?.Id);
    }

    private static byte[] VitaZip(string folder, string id, string title, string category, byte[]? icon = null)
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string name, byte[] bytes)
            {
                using var s = zip.CreateEntry(name).Open();
                s.Write(bytes);
            }
            Add(folder + "sce_sys/param.sfo", Sfo(("TITLE", title), ("TITLE_ID", id), ("CATEGORY", category)));
            Add(folder + "eboot.bin", new byte[4096]);
            if (icon is not null)
                Add(folder + "sce_sys/icon0.png", icon);
        }
        return ms.ToArray();
    }

    [Fact]
    public async Task A_vita_game_is_known_by_what_is_inside_its_zip()
    {
        using var tmp = new TempDir();
        // Named as collections name them, in a folder that says nothing about the machine.
        tmp.Write("Handheld/AC ® III Liberation [PCSE00053] [USA] [NoNpDRM].zip", VitaZip("app/PCSE00053/", "PCSE00053", "Assassin's Creed® III\nLiberation", "gd"));
        tmp.Write("Handheld/Sky Racer [PCSB00777].vpk", VitaZip("", "PCSB00777", "Sky Racer™", "gd"));
        tmp.Write("Handheld/Sky Racer Update [PCSB00777].zip", VitaZip("patch/PCSB00777/", "PCSB00777", "Sky Racer", "gp"));
        tmp.Write("Handheld/Sky Racer Tracks [PCSB00777].zip", VitaZip("addcont/PCSB00777/TRACKS01/", "PCSB00777", "Sky Racer Tracks", "ac"));
        using (var plain = ZipFile.Open(Path.Combine(tmp.Path, "Handheld", "Mario Clone.zip"), ZipArchiveMode.Create))
        {
            using var s = plain.CreateEntry("Mario Clone.nes").Open();
            s.Write(new byte[2048]);
        }

        var db = new LibraryDatabase(Path.Combine(tmp.Path, "lib", "library.db"));
        var games = await new RomScanner(db, new ScanOptions()).ScanAsync([tmp.Path]);

        Assert.Equal(3, games.Count); // the update and the add-on are left out
        var ac = Assert.Single(games, g => g.Serial == "PCSE00053");
        Assert.Equal("psvita", ac.Platform?.Id);
        Assert.Equal("Assassin's Creed III Liberation", ac.Title);
        Assert.Equal("USA", ac.Region);
        var sky = Assert.Single(games, g => g.Serial == "PCSB00777");
        Assert.Equal(("psvita", "Sky Racer", "Europe"), (sky.Platform?.Id, sky.Title, sky.Region));
        Assert.Equal("nes", Assert.Single(games, g => g.Title == "Mario Clone").Platform?.Id);
    }

    [Fact]
    public void A_vita_game_is_installed_the_first_time_and_started_by_its_id_after_that()
    {
        using var tmp = new TempDir();
        var install = Path.Combine(tmp.Path, "Vita3K");
        tmp.Write("Vita3K/Vita3K.exe", "exe");
        Directory.CreateDirectory(Path.Combine(install, "portable"));
        const string zip = @"E:\Vita\Game [PCSE00965].zip";

        Assert.Equal(Path.Combine(install, "portable", "fs"), Vita3K.FsFolder(install));
        Assert.Equal(["--frontend", "sdl", "--fullscreen", zip], Vita3K.Arguments(install, "PCSE00965", zip));
        Assert.False(Vita3K.HasFirmware(install));

        // What Vita3K leaves once it has unpacked the game and the system software.
        tmp.Write("Vita3K/portable/fs/ux0/app/PCSE00965/eboot.bin", new byte[300]);
        tmp.Write("Vita3K/portable/fs/vs0/vsh/shell/shell.self", "x");
        Assert.Equal(["--frontend", "sdl", "--fullscreen", "-r", "PCSE00965"], Vita3K.Arguments(install, "PCSE00965", zip));
        Assert.Equal(300, Vita3K.InstalledSize(install, "PCSE00965"));
        Assert.True(Vita3K.HasFirmware(install));
        Assert.False(Vita3K.HasFonts(install));
        // A game whose id is not known is always given as its archive.
        Assert.Contains(zip, Vita3K.Arguments(install, null, zip));

        Assert.Equal("4830", Vita3K.BuildOf("Corresponding commit: 482b41a\nVita3K Build: 4830"));
        Assert.Null(Vita3K.BuildOf("no build here"));
    }

    [Fact]
    public void A_vita_game_gives_its_own_icon()
    {
        using var tmp = new TempDir();
        byte[] icon = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3];
        var path = tmp.Write("Game.zip", VitaZip("app/PCSE00001/", "PCSE00001", "Game", "gd", icon));
        var package = VitaPackage.Read(path)!;
        Assert.Equal(icon, VitaPackage.Picture(path, package, "icon0.png"));
        Assert.Null(VitaPackage.Picture(path, package, "pic0.png"));
        Assert.Null(VitaPackage.Read(tmp.Write("notes.zip", "not a zip")));
    }
}
