using RetroMania.Core.Data;
using RetroMania.Core.Emulators;

namespace RetroMania.Tests;

public class BezelTests
{
    private static readonly string[] Paths =
    [
        "retroarch/overlay/Nintendo-Entertainment-System.png",
        "retroarch/overlay/GameBezels/NES/Super Mario Bros. 3 (Europe).png",
        "retroarch/overlay/GameBezels/NES/Super Mario Bros. 3 (USA).png",
        "retroarch/overlay/GameBezels/NES/Legend of Zelda, The (USA).png",
    ];

    [Fact]
    public void Games_match_by_name_then_title_with_the_preferred_region()
    {
        var index = new BezelProject.BezelIndex(Paths);
        Assert.Equal(3, index.GameCount);
        Assert.Equal("retroarch/overlay/Nintendo-Entertainment-System.png", index.SystemBezel);

        var exact = new GameRecord { Title = "Super Mario Bros. 3", DbName = "Super Mario Bros. 3 (USA)" };
        Assert.EndsWith("Super Mario Bros. 3 (USA).png", index.FindGame(exact, null, "Europe"));

        var byTitle = new GameRecord { Title = "Super Mario Bros. 3", Region = "Europe" };
        Assert.EndsWith("Super Mario Bros. 3 (Europe).png", index.FindGame(byTitle, "smb3", "Europe"));

        var article = new GameRecord { Title = "The Legend of Zelda" };
        Assert.EndsWith("Legend of Zelda, The (USA).png", index.FindGame(article, null, "Europe"));

        Assert.Null(index.FindGame(new GameRecord { Title = "Unknown Game" }, null, "Europe"));
    }

    [Fact]
    public void RetroArch_lines_turn_the_overlay_on_or_off()
    {
        Assert.Equal(["input_overlay_enable = \"false\""], BezelProject.RetroArchLines(null));
        var on = BezelProject.RetroArchLines(@"C:\b\x.cfg");
        Assert.Contains("input_overlay = \"C:\\b\\x.cfg\"", on);
        Assert.Contains("video_scale_integer = \"false\"", on);
    }

    [Fact]
    public async Task Live_download_of_a_bezel()
    {
        if (Environment.GetEnvironmentVariable("RM_LIVE") != "1")
            return;
        using var tmp = new TempDir();
        using var http = new HttpClient();
        http.DefaultRequestHeaders.UserAgent.ParseAdd("RetroMania-tests");
        var bezels = new BezelProject(http, tmp.Path);
        var game = new GameRecord { Title = "Super Mario Bros. 3", DbName = "Super Mario Bros. 3 (Europe)" };
        foreach (var style in new[] { BezelStyle.Game, BezelStyle.System })
        {
            var cfg = await bezels.OverlayForAsync(game, "nes", null, "Europe", style, true, CancellationToken.None);
            Assert.NotNull(cfg);
            Assert.True(File.Exists(Path.ChangeExtension(cfg, ".png")));
            File.Copy(Path.ChangeExtension(cfg, ".png"), Path.Combine(Environment.GetEnvironmentVariable("RM_OUT") ?? tmp.Path, $"bezel-{style}.png"), true);
        }
        var fallback = await bezels.OverlayForAsync(new GameRecord { Title = "Not A Real Game" }, "nes", null, "Europe", BezelStyle.Game, true, CancellationToken.None);
        Assert.EndsWith("Nintendo-Entertainment-System.cfg", fallback);
    }
}
