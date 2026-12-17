using RetroMania.Core.Data;
using RetroMania.Core.Metadata;
using RetroMania.Core.Platforms;
using Xunit.Abstractions;

namespace RetroMania.Tests;

/// <summary>
/// Checks the built-in ScreenScraper developer access against the real service. Only runs when
/// RM_SS_LIVE=1 and the build has the developer details (the "ScreenScraper check" workflow).
/// Prints what came back, never the credentials.
/// </summary>
public class ScreenScraperLiveTests(ITestOutputHelper output)
{
    [Fact]
    public async Task Developer_access_finds_a_game_and_its_media()
    {
        var settings = new MetadataSettings();
        if (Environment.GetEnvironmentVariable("RM_SS_LIVE") != "1" || !settings.HasScreenScraper)
            return;
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("RetroMania-check");
        var client = new ScreenScraperClient(http);
        var game = new GameRecord { Title = "Super Metroid", DbName = "Super Metroid (Japan, USA) (En,Ja)" };
        var request = new LookupRequest(game, PlatformCatalog.Find("snes")!, "Super Metroid (Japan, USA) (En,Ja).sfc", 3145728, "D63ED5F8");

        var info = await client.LookUpAsync(request, settings, CancellationToken.None);
        Assert.NotNull(info);
        output.WriteLine($"Found game {info.SourceId}: {info.Year} {info.Publisher}; {info.Genres.Count} genres; description {info.Description?.Length ?? 0} chars");
        output.WriteLine($"Quota: {client.Quota}");
        foreach (var m in info.Media)
            output.WriteLine($"  {m.Type}: {new Uri(m.Url).Host}{new Uri(m.Url).AbsolutePath}");
        Assert.Contains(info.Media, m => m.Type == MediaType.BoxFront);

        foreach (var type in new[] { MediaType.BoxFront, MediaType.Video })
        {
            var media = info.Media.FirstOrDefault(m => m.Type == type);
            if (media is null)
            {
                output.WriteLine($"No {type} offered");
                continue;
            }
            var bytes = await client.DownloadAsync(media.Url, CancellationToken.None);
            output.WriteLine($"Downloaded {type}: {bytes?.Length ?? 0:N0} bytes, starts {(bytes is null ? "-" : Convert.ToHexString(bytes, 0, Math.Min(8, bytes.Length)))}");
            Assert.NotNull(bytes);
        }
    }
}
