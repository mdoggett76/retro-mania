using RetroMania.Core.Achievements;
using RetroMania.Core.Import;
using RetroMania.Core.Metadata;
using RetroMania.Core.Platforms;

namespace RetroMania.Tests;

public class NewMachineTests
{
    [Fact]
    public void No_extension_is_the_own_extension_of_two_machines()
    {
        var twice = PlatformCatalog.All.SelectMany(p => p.Extensions.Select(e => (e, p.Id)))
            .GroupBy(x => x.e).Where(g => g.Count() > 1).Select(g => g.Key + ": " + string.Join(", ", g.Select(x => x.Id)));
        Assert.Empty(twice);
    }

    [Fact]
    public void Every_machine_that_runs_in_RetroArch_can_be_looked_up_and_has_its_facts()
    {
        foreach (var p in PlatformCatalog.All.Where(p => p.Cores.Count > 0))
        {
            Assert.True(SourcePlatformIds.ScreenScraper(p.Id) is > 0, p.Id + " has no ScreenScraper number");
            Assert.True(Machines.Facts.ContainsKey(p.Id), p.Id + " has no machine facts");
        }
    }

    [Theory]
    [InlineData(@"C:\roms\ZX Spectrum\Jetpac.tap", ".tap", "zxspectrum")]
    [InlineData(@"C:\roms\loose\Jetpac.tap", ".tap", "c64")]
    [InlineData(@"C:\roms\Commodore 64\Jetpac.tap", ".tap", "c64")]
    [InlineData(@"C:\roms\Amstrad CPC\Gryzor.dsk", ".dsk", "amstradcpc")]
    [InlineData(@"C:\roms\MSX\Nemesis.rom", ".rom", "msx")]
    [InlineData(@"C:\roms\loose\Gryzor.dsk", ".dsk", null)]
    [InlineData(@"C:\roms\PSP\Lumines.pbp", ".pbp", "psp")]
    [InlineData(@"C:\roms\PlayStation\Wipeout.pbp", ".pbp", "psx")]
    [InlineData(@"C:\roms\PC Engine CD\Rondo.cue", ".cue", "pcecd")]
    [InlineData(@"C:\roms\PC Engine\Bonk.pce", ".pce", "pce")]
    [InlineData(@"C:\roms\Atari ST\Dungeon Master.ipf", ".ipf", "atarist")]
    [InlineData(@"C:\roms\anything\Ninja Golf.a78", ".a78", "atari7800")]
    [InlineData(@"C:\roms\VIC-20\Gridrunner.prg", ".prg", "vic20")]
    [InlineData(@"C:\roms\Neo Geo Pocket Color\Sonic.ngc", ".ngc", "ngpc")]
    [InlineData(@"C:\roms\Vectrex\Mine Storm.bin", ".bin", "vectrex")]
    public void Files_are_placed_by_extension_and_folder(string path, string ext, string? expected)
    {
        Assert.Equal(expected, PlatformDetector.Detect(path, ext, null).Platform?.Id);
    }

    [Fact]
    public void An_Atari_7800_header_is_left_out_of_the_achievements_hash()
    {
        var rom = Enumerable.Range(0, 4096).Select(i => (byte)(i * 7)).ToArray();
        var header = new byte[128];
        "ATARI7800"u8.CopyTo(header.AsSpan(1));

        Assert.Equal(RaHash.ForBytes("atari7800", rom), RaHash.ForBytes("atari7800", [.. header, .. rom]));
        Assert.NotEqual(RaHash.ForBytes("atari7800", rom), RaHash.ForBytes("colecovision", [.. header, .. rom]));
    }
}
