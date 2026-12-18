using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RetroMania.Core.Achievements;
using RetroMania.Core.Data;

namespace RetroMania.Tests;

public class RetroAchievementsTests
{
    private static string Md5(byte[] b) => Convert.ToHexStringLower(MD5.HashData(b));

    private static byte[] Rom(int size, byte seed = 7)
    {
        var b = new byte[size];
        for (var i = 0; i < size; i++)
            b[i] = (byte)(i * 31 + seed);
        return b;
    }

    [Fact]
    public void Nes_header_is_left_out()
    {
        var rom = Rom(32768);
        var headered = Encoding.ASCII.GetBytes("NES\x1a").Concat(new byte[12]).Concat(rom).ToArray();
        Assert.Equal(Md5(rom), RaHash.ForBytes("nes", headered));
        Assert.Equal(Md5(rom), RaHash.ForBytes("nes", rom));
    }

    [Fact]
    public void Snes_copier_header_is_left_out()
    {
        var rom = Rom(0x2000 * 64);
        var headered = new byte[512].Concat(rom).ToArray();
        Assert.Equal(Md5(rom), RaHash.ForBytes("snes", headered));
    }

    [Fact]
    public void N64_byte_orders_all_hash_the_same()
    {
        var z64 = Rom(4096);
        z64[0] = 0x80;
        z64[1] = 0x37;
        z64[2] = 0x12;
        z64[3] = 0x40;
        var v64 = (byte[])z64.Clone();
        for (var i = 0; i < v64.Length; i += 2)
            (v64[i], v64[i + 1]) = (v64[i + 1], v64[i]);
        var n64 = (byte[])z64.Clone();
        for (var i = 0; i < n64.Length; i += 4)
            Array.Reverse(n64, i, 4);
        Assert.Equal(0x37, v64[0]);
        Assert.Equal(0x40, n64[0]);
        var expected = Md5(z64);
        Assert.Equal(expected, RaHash.ForBytes("n64", z64));
        Assert.Equal(expected, RaHash.ForBytes("n64", v64));
        Assert.Equal(expected, RaHash.ForBytes("n64", n64));
    }

    [Fact]
    public void Plain_cartridges_hash_the_whole_file()
    {
        var rom = Rom(1 << 20);
        Assert.Equal(Md5(rom), RaHash.ForBytes("gba", rom));
    }

    [Fact]
    public void Arcade_games_are_known_by_set_name_and_discs_by_name()
    {
        Assert.Equal(Md5(Encoding.ASCII.GetBytes("sf2")), RaHash.Compute("arcade", @"C:\roms\mame\sf2.zip"));
        Assert.Null(RaHash.Compute("psx", @"C:\roms\psx\game.cue"));
        Assert.True(RaConsoles.HashesByFile("snes"));
        Assert.False(RaConsoles.HashesByFile("psx"));
        Assert.Null(RaConsoles.Id("steam"));
        Assert.Equal(7, RaConsoles.Id("nes"));
    }

    [Fact]
    public void Game_list_and_progress_are_read()
    {
        using var list = JsonDocument.Parse("""
            [{"Title":"Sonic the Hedgehog","ID":1,"ConsoleID":1,"NumAchievements":23,"Hashes":["1BC674BE034E43C96B86487AC69D9293"]},
             {"Title":"~Hack~ Sonic the Hedgehog","ID":2,"NumAchievements":5,"Hashes":[]}]
            """);
        var games = RaClient.ParseGameList(list.RootElement);
        Assert.Equal(2, games.Count);
        Assert.Equal("1bc674be034e43c96b86487ac69d9293", games[0].Hashes[0]);

        using var game = JsonDocument.Parse("""
            {"ID":1,"Title":"Sonic the Hedgehog","ConsoleName":"Genesis/Mega Drive","Developer":"Sonic Team","Publisher":"Sega",
             "Genre":"Platforming","Released":"1991-06-23 00:00:00","ImageIcon":"/Images/085573.png","NumDistinctPlayers":"40000",
             "NumAwardedToUser":1,"UserCompletion":"50.00%","HighestAwardKind":null,
             "Achievements":{"2":{"ID":2,"Title":"Two","Description":"b","Points":10,"BadgeName":"250337","DisplayOrder":2,"NumAwarded":100},
                             "1":{"ID":1,"Title":"One","Description":"a","Points":5,"BadgeName":"250336","DisplayOrder":1,"NumAwarded":2000,
                                  "DateEarned":"2024-01-02 03:04:05"}}}
            """);
        var info = RaClient.ParseGame(game.RootElement, 1)!;
        Assert.Equal(40000, info.Players);
        Assert.Equal(["One", "Two"], info.Achievements.Select(a => a.Title));
        Assert.Equal(15, info.TotalPoints);
        Assert.Equal(5, info.EarnedPoints);
        Assert.NotNull(info.Achievements[0].Earned);
        Assert.Equal("https://media.retroachievements.org/Badge/250337_lock.png", RaClient.BadgeUrl("250337", false));
    }

    [Fact]
    public void Games_match_by_fingerprint_then_by_name()
    {
        var game = new GameRecord { Id = 1, PlatformId = "megadrive", Title = "Sonic the Hedgehog" };
        IReadOnlyList<RaListedGame> list =
        [
            new(2, "~Hack~ Sonic the Hedgehog", 5, []),
            new(1, "Sonic the Hedgehog", 23, ["0123"]),
        ];
        var byName = RaMatcher.Find(game, [], list)!;
        Assert.Equal(1, byName.GameId);
        Assert.False(byName.ByFile);

        var dir = Directory.CreateTempSubdirectory("ra");
        try
        {
            var rom = Rom(4096);
            var file = Path.Combine(dir.FullName, "x.md");
            File.WriteAllBytes(file, rom);
            IReadOnlyList<RaListedGame> hashed = [new(9, "Something else", 3, [Md5(rom)])];
            var byFile = RaMatcher.Find(game, [file], hashed)!;
            Assert.Equal(9, byFile.GameId);
            Assert.True(byFile.ByFile);
        }
        finally
        {
            dir.Delete(true);
        }
    }
}
