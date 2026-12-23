using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using RetroMania.Core.Data;
using RetroMania.Core.Import;
using RetroMania.Core.Metadata;

namespace RetroMania.Core.Companion;

/// <summary>One manual in the online library: its file name, the game it is for, and the languages it is in.</summary>
public sealed record ManualEntry(string File, string Title, IReadOnlyList<string> Languages, long Size);

/// <summary>Thrown with a message for the user when a manual can't be fetched.</summary>
public sealed class ManualException(string message) : Exception(message);

/// <summary>
/// Finds a game's manual in the retrokit manuals library on the Internet Archive: one collection of scanned
/// manuals for each machine, named after the games. Only the one PDF asked for is downloaded, into the
/// library's Manuals folder, and only when the user asks for it.
/// </summary>
public sealed partial class ManualLibrary(HttpClient http, string cacheFolder, string manualsFolder)
{
    public const string SourceName = "the retrokit manuals library on the Internet Archive";
    private const string Base = "https://archive.org/download/retrokit-manuals/";
    private const long Largest = 300L * 1024 * 1024;

    /// <summary>Retro Mania's machines and the library's folder for each. Machines not listed have no manuals there.</summary>
    private static readonly Dictionary<string, string> Folders = new(StringComparer.Ordinal)
    {
        ["arcade"] = "arcade",
        ["nes"] = "nes",
        ["snes"] = "snes",
        ["n64"] = "n64",
        ["gb"] = "gb",
        ["gbc"] = "gbc",
        ["gba"] = "gba",
        ["nds"] = "nds",
        ["megadrive"] = "megadrive",
        ["mastersystem"] = "mastersystem",
        ["gamegear"] = "gamegear",
        ["32x"] = "sega32x",
        ["segacd"] = "segacd",
        ["saturn"] = "saturn",
        ["dreamcast"] = "dreamcast",
        ["psx"] = "psx",
        ["pce"] = "pcengine",
        ["pcecd"] = "pce-cd",
        ["pokemini"] = "pokemini",
        ["sg1000"] = "sg-1000",
        ["psp"] = "psp",
        ["atari5200"] = "atari5200",
        ["atari7800"] = "atari7800",
        ["ngp"] = "ngp",
        ["ngpc"] = "ngpc",
        ["neogeocd"] = "neogeocd",
        ["wonderswan"] = "wonderswan",
        ["wonderswancolor"] = "wonderswancolor",
        ["colecovision"] = "coleco",
        ["intellivision"] = "intellivision",
        ["vectrex"] = "vectrex",
        ["odyssey2"] = "videopac",
        ["channelf"] = "channelf",
        ["3do"] = "3do",
        ["atari2600"] = "atari2600",
        ["lynx"] = "atarilynx",
        ["jaguar"] = "atarijaguar",
        ["amiga"] = "amiga",
        ["c64"] = "c64",
        ["dos"] = "pc",
    };

    [GeneratedRegex("""<a href="[^"]+">([^<]+)</a><td><td>[^<]*<td id="size">(\d+)""")]
    private static partial Regex Row();

    [GeneratedRegex(@"^(.*) \(([a-z]{2}(?:-[a-z]{2})?(?:,[a-z]{2}(?:-[a-z]{2})?)*)\)$")]
    private static partial Regex Named();

    /// <summary>Whether the library has manuals for this machine at all.</summary>
    public static bool Covers(string platformId) => Folders.ContainsKey(platformId);

    private static string Zip(string folder) => $"{Base}{folder}/{folder}-compressed.zip/";

    /// <summary>Reads the Internet Archive's listing of what is inside a machine's collection.</summary>
    public static IReadOnlyList<ManualEntry> Parse(string html)
    {
        var entries = new List<ManualEntry>();
        foreach (Match m in Row().Matches(html))
        {
            var file = WebUtility.HtmlDecode(m.Groups[1].Value);
            if (!file.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) || file.Contains('/') || file.Contains('\\'))
                continue;
            var stem = file[..^4];
            var named = Named().Match(stem);
            entries.Add(new ManualEntry(file, named.Success ? named.Groups[1].Value : stem,
                named.Success ? named.Groups[2].Value.Split(',') : [], long.Parse(m.Groups[2].Value)));
        }
        return entries;
    }

    /// <summary>The manual for a game, English for choice; null when the library has none.</summary>
    public static ManualEntry? Pick(IReadOnlyList<ManualEntry> entries, GameRecord game)
    {
        var keys = new[] { game.DbName, game.Title }.Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => TitleMatch.Key(GameName.Parse(n!).Title, numerals: true)).Where(k => k.Length > 0).ToHashSet(StringComparer.Ordinal);
        // Arcade manuals may be named after the game's set, such as "1942".
        var set = game.PlatformId == "arcade" ? game.Serial : null;
        return entries
            .Where(e => keys.Contains(TitleMatch.Key(e.Title, numerals: true)) || (set is not null && e.Title.Equals(set, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(e => e.Languages.Count == 0 || e.Languages.Contains("en") ? 0 : e.Languages.Any(l => l.StartsWith("en", StringComparison.Ordinal)) ? 1 : 2)
            .ThenBy(e => e.Languages.Count)
            .FirstOrDefault();
    }

    /// <summary>The list of manuals for a machine, read from a copy saved in the last month where there is one.</summary>
    public async Task<IReadOnlyList<ManualEntry>> ListAsync(string platformId, CancellationToken ct = default)
    {
        if (!Folders.TryGetValue(platformId, out var folder))
            return [];
        var saved = Path.Combine(cacheFolder, folder + ".json");
        var info = new FileInfo(saved);
        if (info.Exists && info.LastWriteTimeUtc > DateTime.UtcNow.AddDays(-30))
        {
            try
            {
                return JsonSerializer.Deserialize<List<ManualEntry>>(await File.ReadAllTextAsync(saved, ct)) ?? [];
            }
            catch (JsonException)
            {
                // A damaged copy is fetched again.
            }
        }
        string html;
        try
        {
            html = await http.GetStringAsync(Zip(folder), ct);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new ManualException("The Internet Archive couldn't be reached. Check your connection and try again.");
        }
        var entries = Parse(html);
        if (entries.Count > 0)
        {
            Directory.CreateDirectory(cacheFolder);
            await File.WriteAllTextAsync(saved, JsonSerializer.Serialize(entries), ct);
        }
        return entries;
    }

    /// <summary>Looks for a game's manual. Null when the library has none for it.</summary>
    public async Task<ManualEntry?> FindAsync(GameRecord game, CancellationToken ct = default) =>
        Pick(await ListAsync(game.PlatformId, ct), game);

    /// <summary>Downloads one manual into the library's Manuals folder and returns where it is. A copy already there is used.</summary>
    public async Task<string> DownloadAsync(string platformId, ManualEntry entry, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (!Folders.TryGetValue(platformId, out var folder) || entry.Size > Largest)
            throw new ManualException("That manual can't be downloaded.");
        var name = string.Concat(entry.File.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        var target = Path.Combine(manualsFolder, platformId, name);
        if (File.Exists(target))
            return target;
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var part = target + ".part";
        try
        {
            using var response = await http.GetAsync(Zip(folder) + Uri.EscapeDataString(entry.File), HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();
            await using (var from = await response.Content.ReadAsStreamAsync(ct))
            await using (var to = File.Create(part))
            {
                var buffer = new byte[81920];
                long done = 0;
                int read;
                while ((read = await from.ReadAsync(buffer, ct)) > 0)
                {
                    // Only a PDF is kept, and never more than the listing said to expect.
                    if (done == 0 && !(read >= 5 && buffer.AsSpan(0, 5).SequenceEqual("%PDF-"u8)))
                        throw new ManualException("The file the Internet Archive sent isn't a PDF, so it wasn't kept.");
                    done += read;
                    if (done > Largest)
                        throw new ManualException("The manual is too large to download.");
                    await to.WriteAsync(buffer.AsMemory(0, read), ct);
                    if (entry.Size > 0)
                        progress?.Report(Math.Min(1, (double)done / entry.Size));
                }
                if (done == 0)
                    throw new ManualException("The Internet Archive sent an empty file.");
            }
            File.Move(part, target, overwrite: true);
            return target;
        }
        catch (Exception e) when (e is HttpRequestException or IOException || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw new ManualException("The manual couldn't be downloaded. Check your connection and try again.");
        }
        finally
        {
            if (File.Exists(part))
                File.Delete(part);
        }
    }
}
