using RetroMania.Core.Data;
using RetroMania.Core.Metadata;
using RetroMania.Core.Platforms;

namespace RetroMania.Tests;

public class LocalMediaTests
{
    private static LookupRequest Request(string platformId, GameRecord game, string? file = null) =>
        new(game, PlatformCatalog.Find(platformId)!, file, null, null);

    [Fact]
    public void Common_layouts_are_understood()
    {
        using var tmp = new TempDir();
        var png = new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' };
        tmp.Write(@"SNES\Box - Front\Super Metroid (Europe).png", png);
        tmp.Write(@"Nintendo - Super Nintendo Entertainment System\Named_Snaps\Super Metroid (Europe).png", png);
        tmp.Write(@"Videos\snes\Super Metroid (USA).mp4", png);
        tmp.Write(@"Genesis\wheel\Sonic The Hedgehog (USA, Europe).png", png);
        tmp.Write(@"snes\notes.txt", png);
        tmp.Write(@"Pictures\Super Metroid (Europe).png", png); // no machine in the path: ignored

        var local = new LocalMedia();
        var metroid = new GameRecord { Title = "Super Metroid", DbName = "Super Metroid (Europe)", Region = "Europe" };
        var found = local.Find([tmp.Path], Request("snes", metroid), "Europe").ToDictionary(m => m.Type, m => m.Url);
        Assert.Equal(3, found.Count);
        Assert.EndsWith(@"Box - Front\Super Metroid (Europe).png", found[MediaType.BoxFront]);
        Assert.EndsWith(@"Named_Snaps\Super Metroid (Europe).png", found[MediaType.Snap]);
        Assert.EndsWith("Super Metroid (USA).mp4", found[MediaType.Video]); // matched by title

        var sonic = new GameRecord { Title = "Sonic the Hedgehog" };
        var logo = Assert.Single(local.Find([tmp.Path], Request("megadrive", sonic), "Europe"));
        Assert.Equal(MediaType.Logo, logo.Type);

        // The ROM's own file name also matches.
        var renamed = new GameRecord { Title = "Something Else" };
        Assert.Contains(local.Find([tmp.Path], Request("snes", renamed, "Super Metroid (Europe).sfc"), "Europe"), m => m.Type == MediaType.BoxFront);
    }

    [Fact]
    public void Folder_names_map_to_machines_and_kinds()
    {
        Assert.Equal("megadrive", LocalMedia.PlatformOfFolder("Sega Mega Drive"));
        Assert.Equal("psx", LocalMedia.PlatformOfFolder("Sony - PlayStation"));
        Assert.Equal("pce", LocalMedia.PlatformOfFolder("TurboGrafx-16"));
        Assert.Null(LocalMedia.PlatformOfFolder("Box - Front"));
        Assert.Equal(MediaType.BoxFront, LocalMedia.TypeOfFolder("Box - Front"));
        Assert.Equal(MediaType.Title, LocalMedia.TypeOfFolder("Screenshot - Game Title"));
        Assert.Equal(MediaType.Video, LocalMedia.TypeOfFolder("Video Snaps"));
    }

    [Fact]
    public void LaunchBox_layout_with_region_folders_is_understood()
    {
        using var tmp = new TempDir();
        var png = new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' };
        tmp.Write(@"Super Nintendo Entertainment System\Box - Front\United States\Dino Dini_s Soccer-01.png", png);
        tmp.Write(@"Super Nintendo Entertainment System\Box - Front\Europe\Dino Dini_s Soccer-01.png", png);
        tmp.Write(@"Super Nintendo Entertainment System\Box - Front - Reconstructed\United Kingdom\Cannon Fodder-01.png", png);
        tmp.Write(@"Super Nintendo Entertainment System\Box - Front\North America\Cannon Fodder-01.jpg", png);
        tmp.Write(@"Super Nintendo Entertainment System\Screenshot - Game Title\World\Cannon Fodder-01.png", png);
        tmp.Write(@"Super Nintendo Entertainment System\Clear Logo\Cannon Fodder-01.png", png);
        tmp.Write(@"Super Nintendo Entertainment System\Banner\Europe\Cannon Fodder-01.png", png); // not a kind Retro Mania uses
        tmp.Write(@"Sony PSP\Box - Front\Europe\Lumines-01.png", png); // not a machine Retro Mania has

        var local = new LocalMedia();
        var dino = new GameRecord { Title = "Dino Dini's Soccer", Region = "Europe" };
        var box = Assert.Single(local.Find([tmp.Path], Request("snes", dino), "Europe"));
        Assert.Contains(@"\Europe\", box.Url);

        var cannon = new GameRecord { Title = "Cannon Fodder", DbName = "Cannon Fodder (Europe)" };
        var found = local.Find([tmp.Path], Request("snes", cannon), "Europe").ToDictionary(m => m.Type, m => m.Url);
        Assert.Equal(3, found.Count);
        Assert.Contains(@"\Box - Front\North America\", found[MediaType.BoxFront]); // a real scan beats a reconstructed one
        Assert.Contains("Screenshot - Game Title", found[MediaType.Title]);
        Assert.Contains("Clear Logo", found[MediaType.Logo]);
    }
}
