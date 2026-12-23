using System.Net;
using RetroMania.Core.Mame;
using SkiaSharp;

namespace RetroMania.Tests;

public class MameBezelsTests
{
    /// <summary>A 320 by 180 bezel with a clear hole from (100,10) to (220,170).</summary>
    private static byte[] Bezel(bool hole = true)
    {
        using var bitmap = new SKBitmap(320, 180);
        bitmap.Erase(SKColors.DarkRed);
        if (hole)
        {
            using var canvas = new SKCanvas(bitmap);
            using var clear = new SKPaint { BlendMode = SKBlendMode.Clear };
            canvas.DrawRect(SKRect.Create(100, 10, 120, 160), clear);
        }
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private sealed class Web : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.AbsoluteUri;
            Asked.Add(url);
            HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };
            if (url.EndsWith("/contents/retroarch/overlay", StringComparison.Ordinal))
                return Task.FromResult(Json("""[{"name":"ArcadeBezels","sha":"abc"},{"name":"GameBezels","sha":"def"}]"""));
            if (url.EndsWith("/git/trees/abc", StringComparison.Ordinal))
                return Task.FromResult(Json("""{"tree":[{"path":"1942.png"},{"path":"1942.cfg"},{"path":"pacman.png"}],"truncated":false}"""));
            if (url.EndsWith("/ArcadeBezels/1942.png", StringComparison.Ordinal))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Bezel()) });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    [Fact]
    public void The_layout_puts_the_screen_in_the_clear_hole()
    {
        var layout = MameBezels.Layout(Bezel())!;

        Assert.Contains("""<bounds left="0" top="0" right="320" bottom="180" />""", layout, StringComparison.Ordinal);
        Assert.Contains("""<bounds left="100" top="10" right="220" bottom="170" />""", layout, StringComparison.Ordinal);
        Assert.Null(MameBezels.Layout(Bezel(hole: false)));
        Assert.Null(MameBezels.Layout([1, 2, 3]));
    }

    [Fact]
    public async Task A_bezel_is_downloaded_once_and_artwork_already_there_is_left_alone()
    {
        using var tmp = new TempDir();
        var mame = Path.Combine(tmp.Path, "mame");
        Directory.CreateDirectory(Path.Combine(mame, "artwork", "galaga"));
        File.WriteAllText(Path.Combine(mame, "artwork", "pacman.zip"), "official artwork");
        var web = new Web();
        var bezels = new MameBezels(new HttpClient(web), Path.Combine(tmp.Path, "cache"));

        Assert.True(await bezels.EnsureAsync(mame, "1942", CancellationToken.None));
        Assert.True(File.Exists(Path.Combine(mame, "artwork", "1942", "bezel.png")));
        Assert.Contains("Bezel Artwork", File.ReadAllText(Path.Combine(mame, "artwork", "1942", "default.lay")), StringComparison.Ordinal);

        // Already there, the user's own, MAME's zip kind, and a game with no bezel: nothing is fetched or changed.
        var asked = web.Asked.Count;
        Assert.False(await bezels.EnsureAsync(mame, "1942", CancellationToken.None));
        Assert.False(await bezels.EnsureAsync(mame, "galaga", CancellationToken.None));
        Assert.False(await bezels.EnsureAsync(mame, "pacman", CancellationToken.None));
        Assert.False(await bezels.EnsureAsync(mame, "nobezel", CancellationToken.None));
        Assert.Equal(asked, web.Asked.Count);
        Assert.Empty(Directory.GetFiles(Path.Combine(mame, "artwork", "galaga")));

        // The list is kept, so a new start asks the web for nothing to know a game has no bezel.
        var again = new Web();
        Assert.False(await new MameBezels(new HttpClient(again), Path.Combine(tmp.Path, "cache")).EnsureAsync(mame, "nobezel", CancellationToken.None));
        Assert.Empty(again.Asked);
    }
}
