using System.Globalization;
using System.Net;
using System.Text.Json;
using SkiaSharp;

namespace RetroMania.Core.Mame;

/// <summary>
/// Bezel artwork for standalone MAME from The Bezel Project's arcade set. MAME ships without artwork; each
/// bezel is one 16:9 picture with a clear hole for the game, saved as artwork/&lt;set&gt;/bezel.png beside a small
/// layout file that puts the game's screen in the hole. Artwork already there, the user's own or MAME's
/// official kind, is never replaced.
/// </summary>
public sealed class MameBezels(HttpClient http, string cacheFolder)
{
    public const string Repository = "bezelproject-MAME";
    public const string Website = "https://github.com/thebezelproject/bezelproject-MAME";
    private const string Folder = "retroarch/overlay/ArcadeBezels";
    private static readonly TimeSpan IndexLifetime = TimeSpan.FromDays(30);

    private HashSet<string>? _names;
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>The setting that lists the sets with more than one screen, written when the MAME sets are checked.</summary>
    public const string ScreensSetting = "mame.multiscreen";

    /// <summary>How many screens a set has; one when nothing says otherwise. Set by the app from <see cref="ScreensSetting"/>.</summary>
    public Func<string, int>? Screens { get; set; }

    /// <summary>Reads <see cref="ScreensSetting"/>: the screen count of each set that has more than one.</summary>
    public static IReadOnlyDictionary<string, int> ReadScreens(string? json)
    {
        try
        {
            return string.IsNullOrWhiteSpace(json) ? new Dictionary<string, int>() : JsonSerializer.Deserialize<Dictionary<string, int>>(json) ?? [];
        }
        catch (JsonException)
        {
            return new Dictionary<string, int>();
        }
    }

    /// <summary>
    /// A bezel Retro Mania made earlier for a game with several screens showed only the first. This writes its
    /// layout again from the same picture. Artwork from anywhere else is left alone. True when it was rewritten.
    /// </summary>
    public static bool Refit(string mameFolder, string set, int screens)
    {
        var folder = Path.Combine(mameFolder, "artwork", set);
        string lay = Path.Combine(folder, "default.lay"), picture = Path.Combine(folder, "bezel.png");
        if (screens < 2 || !File.Exists(lay) || !File.Exists(picture))
            return false;
        var old = File.ReadAllText(lay);
        if (!old.Contains("name=\"Bezel Artwork\"", StringComparison.Ordinal) || old.Contains("<screen index=\"1\">", StringComparison.Ordinal))
            return false;
        if (Layout(File.ReadAllBytes(picture), screens) is not { } layout)
            return false;
        File.WriteAllText(lay, layout);
        return true;
    }

    /// <summary>True when the MAME folder already has artwork for a set, as a folder or a zip.</summary>
    public static bool HasArtwork(string mameFolder, string set) =>
        Directory.Exists(Path.Combine(mameFolder, "artwork", set)) || File.Exists(Path.Combine(mameFolder, "artwork", set + ".zip"));

    /// <summary>The sets The Bezel Project has a bezel for. The list is kept for a month.</summary>
    public async Task<IReadOnlySet<string>> NamesAsync(CancellationToken ct)
    {
        if (_names is not null)
            return _names;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_names is not null)
                return _names;
            Directory.CreateDirectory(cacheFolder);
            var cacheFile = Path.Combine(cacheFolder, "mame-index.json");
            List<string>? names = null;
            if (File.Exists(cacheFile) && DateTime.UtcNow - File.GetLastWriteTimeUtc(cacheFile) < IndexLifetime)
                names = TryRead(cacheFile);
            if (names is null)
            {
                try
                {
                    // The whole repository is too big to list in one go, so the bezel folder is found, then listed.
                    using var parent = await GetJsonAsync($"https://api.github.com/repos/thebezelproject/{Repository}/contents/retroarch/overlay", ct).ConfigureAwait(false);
                    var sha = parent.RootElement.EnumerateArray()
                        .First(e => e.GetProperty("name").GetString() == "ArcadeBezels").GetProperty("sha").GetString();
                    using var tree = await GetJsonAsync($"https://api.github.com/repos/thebezelproject/{Repository}/git/trees/{sha}", ct).ConfigureAwait(false);
                    names = tree.RootElement.GetProperty("tree").EnumerateArray()
                        .Select(e => e.GetProperty("path").GetString()!)
                        .Where(p => p.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                        .Select(p => p[..^4])
                        .ToList();
                    await File.WriteAllTextAsync(cacheFile, JsonSerializer.Serialize(names), ct).ConfigureAwait(false);
                }
                catch (Exception e) when (e is HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException or IOException)
                {
                    names = File.Exists(cacheFile) ? TryRead(cacheFile) : null;
                    if (names is null)
                        throw new HttpRequestException("The list of arcade bezels couldn't be fetched. Check the internet connection and try again.", e);
                }
            }
            return _names = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<JsonDocument> GetJsonAsync(string url, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        return await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
    }

    private static List<string>? TryRead(string file)
    {
        try { return JsonSerializer.Deserialize<List<string>>(File.ReadAllText(file)); }
        catch (Exception e) when (e is IOException or JsonException) { return null; }
    }

    /// <summary>
    /// Makes sure a set has bezel artwork in the MAME folder. True when it was downloaded now; false when it
    /// already had artwork or The Bezel Project has none for it. Throws when the download fails.
    /// </summary>
    public async Task<bool> EnsureAsync(string mameFolder, string set, CancellationToken ct)
    {
        if (set.Length == 0 || set.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return false;
        var screens = Math.Max(1, Screens?.Invoke(set) ?? 1);
        if (HasArtwork(mameFolder, set))
        {
            Refit(mameFolder, set, screens);
            return false;
        }
        if (!(await NamesAsync(ct).ConfigureAwait(false)).Contains(set))
            return false;
        var url = $"https://raw.githubusercontent.com/thebezelproject/{Repository}/master/{Folder}/{Uri.EscapeDataString(set)}.png";
        using var response = await http.GetAsync(url, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return false;
        response.EnsureSuccessStatusCode();
        var png = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        if (Layout(png, screens) is not { } layout)
            return false;
        // Written to a folder of another name first, so a half-made one is never taken for artwork.
        var folder = Path.Combine(mameFolder, "artwork", set);
        var making = folder + ".part";
        if (Directory.Exists(making))
            Directory.Delete(making, true);
        Directory.CreateDirectory(making);
        await File.WriteAllBytesAsync(Path.Combine(making, "bezel.png"), png, ct).ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(making, "default.lay"), layout, ct).ConfigureAwait(false);
        Directory.Move(making, folder);
        return true;
    }

    /// <summary>
    /// The MAME layout for a bezel picture: the picture over the whole view and the game's screen in its clear
    /// hole, found by walking out from the middle until the picture stops being see-through. Null when the
    /// picture can't be read or has no hole in the middle. A game with several screens has them share the hole:
    /// side by side when the hole is wide for one screen, one above the other when it is tall, first screen first.
    /// </summary>
    public static string? Layout(byte[] png, int screens = 1)
    {
        using var data = SKData.CreateCopy(png);
        using var codec = SKCodec.Create(data);
        if (codec is null)
            return null;
        using var bitmap = SKBitmap.Decode(codec);
        if (bitmap is null || bitmap.Width < 16 || bitmap.Height < 16)
            return null;
        int w = bitmap.Width, h = bitmap.Height, cx = w / 2, cy = h / 2;
        bool Clear(int x, int y) => bitmap.GetPixel(x, y).Alpha < 128;
        if (!Clear(cx, cy))
            return null;
        int left = cx, right = cx, top = cy, bottom = cy;
        while (left > 0 && Clear(left - 1, cy))
            left--;
        while (right < w - 1 && Clear(right + 1, cy))
            right++;
        while (top > 0 && Clear(cx, top - 1))
            top--;
        while (bottom < h - 1 && Clear(cx, bottom + 1))
            bottom++;
        if (right - left < w / 8 || bottom - top < h / 8)
            return null;
        string N(int n) => n.ToString(CultureInfo.InvariantCulture);
        screens = Math.Clamp(screens, 1, 4);
        int holeW = right + 1 - left, holeH = bottom + 1 - top;
        // In a row the screens together are n times as wide as one 4:3 screen; in a column, n times as tall.
        var shape = (double)holeW / holeH;
        var inRow = Math.Abs(Math.Log(shape / (screens * 4.0 / 3))) <= Math.Abs(Math.Log(shape / (4.0 / (3 * screens))));
        var parts = new System.Text.StringBuilder();
        for (var i = 0; i < screens; i++)
        {
            int l = inRow ? left + holeW * i / screens : left, r = inRow ? left + holeW * (i + 1) / screens : right + 1;
            int t = inRow ? top : top + holeH * i / screens, b = inRow ? bottom + 1 : top + holeH * (i + 1) / screens;
            if (i > 0)
                parts.Append("\n    ");
            parts.Append($"<screen index=\"{N(i)}\">\n      <bounds left=\"{N(l)}\" top=\"{N(t)}\" right=\"{N(r)}\" bottom=\"{N(b)}\" />\n    </screen>");
        }
        return $"""
            <mamelayout version="2">
              <element name="bezel">
                <image file="bezel.png" />
              </element>
              <view name="Bezel Artwork">
                <element ref="bezel">
                  <bounds left="0" top="0" right="{N(w)}" bottom="{N(h)}" />
                </element>
                {parts}
              </view>
            </mamelayout>
            """;
    }
}
