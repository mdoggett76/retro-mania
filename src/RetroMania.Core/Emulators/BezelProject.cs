using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using RetroMania.Core.Data;
using RetroMania.Core.Metadata;

namespace RetroMania.Core.Emulators;

public enum BezelStyle
{
    /// <summary>Artwork themed on each game (The Bezel Project's main packs).</summary>
    Game,
    /// <summary>A picture of the console or cabinet around the screen (the "SA", system artwork, packs).</summary>
    System,
}

/// <summary>
/// Bezels from The Bezel Project (github.com/thebezelproject), shown by RetroArch as a full-screen
/// overlay around the game. Nothing is bundled: each system's file list is fetched once a week and a
/// game's bezel is downloaded the first time the game is played, then kept in the library folder.
/// Games are matched by their No-Intro/Redump name, then their file name, then a loose title match in
/// the preferred region; a game without its own bezel can fall back to the system's general one.
/// </summary>
public sealed class BezelProject(HttpClient http, string cacheFolder)
{
    public const string Website = "https://github.com/thebezelproject/BezelProject";

    /// <summary>Retro Mania platform → The Bezel Project's name for it (repositories bezelproject-X and bezelprojectSA-X).</summary>
    public static readonly IReadOnlyDictionary<string, string> Systems = new Dictionary<string, string>
    {
        ["nes"] = "NES",
        ["snes"] = "SNES",
        ["n64"] = "N64",
        ["gb"] = "GB",
        ["gbc"] = "GBC",
        ["gba"] = "GBA",
        ["nds"] = "NDS",
        ["gc"] = "GC",
        ["wii"] = "Wii",
        ["megadrive"] = "MegaDrive",
        ["mastersystem"] = "MasterSystem",
        ["gamegear"] = "GameGear",
        ["32x"] = "Sega32X",
        ["segacd"] = "SegaCD",
        ["saturn"] = "Saturn",
        ["dreamcast"] = "Dreamcast",
        ["psx"] = "PSX",
        ["ps2"] = "PS2",
        ["pce"] = "PCEngine",
        ["pcecd"] = "PCE-CD",
        ["virtualboy"] = "Virtualboy",
        ["sg1000"] = "SG-1000",
        ["psp"] = "PSP",
        ["atari5200"] = "Atari5200",
        ["atari7800"] = "Atari7800",
        ["atari800"] = "Atari800",
        ["atarist"] = "AtariST",
        ["ngp"] = "NGP",
        ["ngpc"] = "NGPC",
        ["neogeocd"] = "NG-CD",
        ["wonderswan"] = "WonderSwan",
        ["wonderswancolor"] = "WonderSwanColor",
        ["colecovision"] = "ColecoVision",
        ["intellivision"] = "Intellivision",
        ["vectrex"] = "GCEVectrex",
        ["odyssey2"] = "Videopac",
        ["channelf"] = "ChannelF",
        ["3do"] = "3DO",
        ["msx"] = "MSX",
        ["zxspectrum"] = "ZXSpectrum",
        ["amstradcpc"] = "AmstradCPC",
        ["x68000"] = "X68000",
        ["atari2600"] = "Atari2600",
        ["lynx"] = "AtariLynx",
        ["jaguar"] = "AtariJaguar",
        ["amiga"] = "Amiga",
        ["cd32"] = "CD32",
        ["c64"] = "C64",
        ["arcade"] = "MAME",
    };

    private static readonly TimeSpan IndexLifetime = TimeSpan.FromDays(7);
    private readonly ConcurrentDictionary<string, Lazy<Task<BezelIndex?>>> _indexes = new();

    public static bool Supports(string platformId) => Systems.ContainsKey(platformId);

    public static string Repository(string system, BezelStyle style) =>
        (style == BezelStyle.System ? "bezelprojectSA-" : "bezelproject-") + system;

    /// <summary>
    /// Finds and, if needed, downloads the bezel for a game, then writes an overlay file for it.
    /// Returns the overlay .cfg to give RetroArch, or null when there is no bezel (or no internet and none cached).
    /// </summary>
    public async Task<string?> OverlayForAsync(GameRecord game, string platformId, string? fileStem, string preferredRegion,
        BezelStyle style, bool systemFallback, CancellationToken ct)
    {
        if (!Systems.TryGetValue(platformId, out var system))
            return null;
        var repo = Repository(system, style);
        var folder = Path.Combine(cacheFolder, repo);
        BezelIndex? index;
        try
        {
            index = await _indexes.GetOrAdd(repo, r => new Lazy<Task<BezelIndex?>>(() => LoadIndexAsync(r, ct))).Value.ConfigureAwait(false);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or JsonException or TaskCanceledException)
        {
            _indexes.TryRemove(repo, out _);
            return null;
        }
        if (index is null)
            return null;

        var path = index.FindGame(game, fileStem, preferredRegion) ?? (systemFallback ? index.SystemBezel : null);
        if (path is null)
            return null;

        var png = Path.Combine(folder, LocalName(path));
        if (!File.Exists(png))
        {
            var url = $"https://raw.githubusercontent.com/thebezelproject/{repo}/master/{string.Join('/', path.Split('/').Select(Uri.EscapeDataString))}";
            try
            {
                using var response = await http.GetAsync(url, ct).ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.NotFound)
                    return null;
                response.EnsureSuccessStatusCode();
                var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
                if (bytes.Length < 8 || bytes[0] != 0x89 || bytes[1] != (byte)'P')
                    return null; // not a PNG
                Directory.CreateDirectory(folder);
                await File.WriteAllBytesAsync(png + ".part", bytes, ct).ConfigureAwait(false);
                File.Move(png + ".part", png, overwrite: true);
            }
            catch (Exception e) when (e is HttpRequestException or IOException or TaskCanceledException)
            {
                return null;
            }
        }

        // RetroArch's overlay file: one full-screen image, no touch buttons. The image sits beside it.
        var cfg = Path.ChangeExtension(png, ".cfg");
        if (!File.Exists(cfg))
            File.WriteAllText(cfg, $"overlays = 1\noverlay0_overlay = \"{Path.GetFileName(png)}\"\noverlay0_full_screen = true\noverlay0_descs = 0\n", new UTF8Encoding(false));
        return cfg;
    }

    /// <summary>RetroArch settings that show (or hide) the overlay. Bezels are drawn for a whole 16:9 screen.</summary>
    public static IReadOnlyList<string> RetroArchLines(string? overlayCfg) => overlayCfg is null
        ? ["input_overlay_enable = \"false\""]
        :
        [
            "input_overlay_enable = \"true\"",
            $"input_overlay = \"{overlayCfg}\"",
            "input_overlay_opacity = \"1.000000\"",
            "input_overlay_scale = \"1.000000\"",
            "input_overlay_hide_in_menu = \"true\"",
            "input_overlay_show_inputs = \"0\"",
            // The bezel's window is cut for the game at full height; whole-number scaling would leave a gap.
            "video_scale_integer = \"false\"",
        ];

    /// <summary>The space bezels take in the library folder.</summary>
    public long CacheBytes() => Directory.Exists(cacheFolder)
        ? new DirectoryInfo(cacheFolder).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length)
        : 0;

    public void ClearCache()
    {
        _indexes.Clear();
        if (Directory.Exists(cacheFolder))
            Directory.Delete(cacheFolder, recursive: true);
    }

    private static string LocalName(string repoPath) => Path.GetFileName(repoPath);

    private async Task<BezelIndex?> LoadIndexAsync(string repo, CancellationToken ct)
    {
        var folder = Path.Combine(cacheFolder, repo);
        Directory.CreateDirectory(folder);
        var cacheFile = Path.Combine(folder, "index.json");
        List<string>? paths = null;
        if (File.Exists(cacheFile) && DateTime.UtcNow - File.GetLastWriteTimeUtc(cacheFile) < IndexLifetime)
            paths = TryRead(cacheFile);
        if (paths is null)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/thebezelproject/{repo}/git/trees/master?recursive=1");
                request.Headers.Accept.ParseAdd("application/vnd.github+json");
                using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.NotFound)
                    return null;
                response.EnsureSuccessStatusCode();
                await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
                paths = doc.RootElement.GetProperty("tree").EnumerateArray()
                    .Where(e => e.GetProperty("type").GetString() == "blob")
                    .Select(e => e.GetProperty("path").GetString()!)
                    .Where(p => p.StartsWith("retroarch/overlay/", StringComparison.Ordinal) && p.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                    .ToList();
                await File.WriteAllTextAsync(cacheFile, JsonSerializer.Serialize(paths), ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or KeyNotFoundException or IOException)
            {
                paths = File.Exists(cacheFile) ? TryRead(cacheFile) : null;
                if (paths is null)
                    throw;
            }
        }
        return new BezelIndex(paths);
    }

    private static List<string>? TryRead(string file)
    {
        try { return JsonSerializer.Deserialize<List<string>>(File.ReadAllText(file)); }
        catch (Exception ex) when (ex is IOException or JsonException) { return null; }
    }

    /// <summary>The bezels of one repository: per-game ones under GameBezels, and the system's general one.</summary>
    internal sealed class BezelIndex
    {
        private readonly Dictionary<string, string> _exact = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<string>> _loose = new(StringComparer.Ordinal);

        public BezelIndex(IEnumerable<string> paths)
        {
            foreach (var path in paths)
            {
                var parts = path.Split('/');
                if (parts.Length == 5 && parts[2] == "GameBezels")
                {
                    var name = parts[4][..^4];
                    _exact.TryAdd(name, path);
                    var key = TitleMatch.Key(name);
                    if (!_loose.TryGetValue(key, out var list))
                        _loose[key] = list = [];
                    list.Add(name);
                }
                else if (parts.Length == 3)
                {
                    SystemBezel ??= path;
                }
            }
        }

        public string? SystemBezel { get; }

        public int GameCount => _exact.Count;

        public string? FindGame(GameRecord game, string? fileStem, string preferredRegion)
        {
            foreach (var name in new[] { game.DbName, fileStem })
                if (name is not null && _exact.TryGetValue(name, out var hit))
                    return hit;
            var key = TitleMatch.Key(game.Title);
            if (key.Length == 0 || !_loose.TryGetValue(key, out var candidates))
                return null;
            var best = candidates
                .Select(c => (Name: c, Score: TitleMatch.Score(c, game.Region, preferredRegion, game.Tags)))
                .Where(c => c.Score >= 0)
                .OrderByDescending(c => c.Score)
                .ThenBy(c => c.Name.Length)
                .Select(c => c.Name)
                .FirstOrDefault();
            return best is null ? null : _exact[best];
        }
    }
}
