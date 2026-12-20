using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using YamlDotNet.Serialization;

namespace RetroMania.Core.Remakes;

/// <summary>A verified download for a remake: where it is, its SHA-256 when known, and where the game's program is inside.</summary>
public sealed record RemakeDownload(string Url, string? Sha256, string? ExtractDir, string? Program, string? Arguments, string? Version, string Source);

/// <summary>A remake or clone of an old game, from the Open Source Game Clones catalogue.</summary>
public sealed record RemakeEntry
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public IReadOnlyList<string> Originals { get; init; } = [];
    public string? Info { get; init; }
    public string? Url { get; init; }
    public string? Repo { get; init; }
    public IReadOnlyList<string> Licenses { get; init; } = [];
    public IReadOnlyList<string> Platforms { get; init; } = [];

    /// <summary>"open" or "free" when it plays on its own; "commercial" when it needs the original game's files.</summary>
    public string? Content { get; init; }
    public string? Type { get; init; }
    public string? Development { get; init; }
    public string? Image { get; init; }

    /// <summary>The day the game was first listed in the catalogue. Not the day the game came out.</summary>
    public DateTime? Added { get; init; }

    /// <summary>The day the catalogue last changed its entry for the game.</summary>
    public DateTime? Updated { get; init; }

    /// <summary>How it plays with others, in the catalogue's words: Online, LAN, Co-op, Split-screen and so on. Empty for one player.</summary>
    public IReadOnlyList<string> Multiplayer { get; init; } = [];

    /// <summary>The install recipe from the Scoop games collection, when it has one for this game.</summary>
    public RemakeDownload? Recipe { get; init; }

    /// <summary>What Scoop's recipe tells the user, such as where to put the original game's files.</summary>
    public string? Notes { get; init; }

    public bool NeedsOriginal => Content == "commercial";

    /// <summary>Retro Mania can download and install it: from a checked recipe, or the project's GitHub releases.</summary>
    public bool CanInstall => Recipe is not null || GitHub is not null;

    /// <summary>The project's page: its own site, else its source code.</summary>
    public string? Page => Url ?? Repo;

    /// <summary>"owner/name" when the source is on GitHub.</summary>
    public string? GitHub => RemakeCatalog.GitHubRepo(Repo);
}

/// <summary>The catalogue with the day it was downloaded.</summary>
public sealed record RemakeCatalogFile(DateTime Downloaded, IReadOnlyList<RemakeEntry> Entries, int Version = 0)
{
    /// <summary>Raised when the catalogue keeps more about each game, so an older copy on disk is fetched again.</summary>
    public const int Current = 2;
}

/// <summary>The order the remakes are listed in.</summary>
public enum RemakeSort
{
    /// <summary>A to Z; a search puts its best matches first.</summary>
    Name,

    /// <summary>Most recently added to the catalogue first.</summary>
    Newest,

    /// <summary>Most recently changed in the catalogue first.</summary>
    Updated,
}

/// <summary>What to narrow the remakes to. Null or false leaves a part alone.</summary>
/// <param name="Type">"remake", "clone", "official" or "similar".</param>
/// <param name="NeedsOriginal">True for games that need the original's files; false for ones that play on their own.</param>
/// <param name="Development">"complete", "active" (any work in the past year) or "halted".</param>
/// <param name="Multiplayer">True for games with a multiplayer mode; false for single player only.</param>
/// <param name="CanInstall">Only games Retro Mania can install itself.</param>
public sealed record RemakeFilter(string? Type = null, bool? NeedsOriginal = null, string? Development = null, bool? Multiplayer = null, bool CanInstall = false)
{
    public bool Allows(RemakeEntry e) =>
        (Type is null || (e.Type ?? "remake") == Type)
        && (NeedsOriginal is null || e.NeedsOriginal == NeedsOriginal)
        && (Development is null || Development == (e.Development switch
        {
            "complete" => "complete",
            "very active" or "active" or "sporadic" => "active",
            "halted" => "halted",
            _ => "",
        }))
        && (Multiplayer is null || e.Multiplayer.Count > 0 == Multiplayer)
        && (!CanInstall || e.CanInstall);
}

/// <summary>
/// The list of remakes Retro Mania can offer: playable Windows games from Open Source Game Clones
/// (osgameclones.com, content CC BY 4.0), with install recipes from the Scoop games collection
/// (github.com/Calinou/scoop-games, CC0) where the two name the same game. Kept on disk and renewed weekly.
/// </summary>
public sealed partial class RemakeCatalog(HttpClient http, string folder)
{
    public const string ClonesZip = "https://codeload.github.com/opengaming/osgameclones/zip/refs/heads/master";
    public const string ScoopZip = "https://codeload.github.com/Calinou/scoop-games/zip/refs/heads/master";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };
    private RemakeCatalogFile? _loaded;

    private string CacheFile => Path.Combine(folder, "catalogue.json");

    /// <summary>The catalogue: from memory, from disk when it is under a week old, else downloaded afresh.</summary>
    public async Task<RemakeCatalogFile> GetAsync(bool refresh, CancellationToken ct)
    {
        if (!refresh && _loaded is not null)
            return _loaded;
        RemakeCatalogFile? cached = null;
        if (File.Exists(CacheFile))
        {
            try
            {
                cached = JsonSerializer.Deserialize<RemakeCatalogFile>(await File.ReadAllTextAsync(CacheFile, ct).ConfigureAwait(false));
            }
            catch (JsonException)
            {
            }
        }
        // A copy written before the catalogue kept dates is fetched again, and still used if that fails.
        if (!refresh && cached is { Version: >= RemakeCatalogFile.Current } && DateTime.UtcNow - cached.Downloaded < TimeSpan.FromDays(7))
            return _loaded = cached;
        try
        {
            using var clones = await DownloadAsync(ClonesZip, ct).ConfigureAwait(false);
            using var scoop = await DownloadAsync(ScoopZip, ct).ConfigureAwait(false);
            var fresh = new RemakeCatalogFile(DateTime.UtcNow, Build(clones, scoop), RemakeCatalogFile.Current);
            Directory.CreateDirectory(folder);
            await File.WriteAllTextAsync(CacheFile, JsonSerializer.Serialize(fresh, Json), ct).ConfigureAwait(false);
            return _loaded = fresh;
        }
        catch (Exception e) when (e is HttpRequestException or InvalidDataException or IOException or YamlDotNet.Core.YamlException)
        {
            // Offline, or the download wasn't what was expected: carry on with the copy on disk.
            if (cached is not null)
                return _loaded = cached;
            throw new RemakeException("The remakes catalogue couldn't be downloaded. Check your internet connection and try again.", e);
        }
    }

    /// <summary>The screenshot for a remake, when the catalogue is already loaded and has one.</summary>
    public string? ImageFor(string id) => _loaded?.Entries.FirstOrDefault(e => e.Id == id)?.Image;

    private async Task<MemoryStream> DownloadAsync(string url, CancellationToken ct)
    {
        var ms = new MemoryStream();
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await response.Content.CopyToAsync(ms, ct).ConfigureAwait(false);
        ms.Position = 0;
        return ms;
    }

    /// <summary>Reads both downloads (zips of the two repositories) into the catalogue.</summary>
    public static IReadOnlyList<RemakeEntry> Build(Stream clonesZip, Stream scoopZip)
    {
        var recipes = ReadScoop(scoopZip);
        var byRepo = new Dictionary<string, ScoopRecipe>(StringComparer.OrdinalIgnoreCase);
        var byName = new Dictionary<string, ScoopRecipe>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in recipes)
        {
            foreach (var repo in r.Repos)
                byRepo.TryAdd(repo, r);
            byName.TryAdd(Slug(r.Name), r);
        }

        var entries = new List<RemakeEntry>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var yaml = new DeserializerBuilder().Build();
        using var zip = new ZipArchive(clonesZip, ZipArchiveMode.Read);
        foreach (var file in zip.Entries.Where(e => GamesFile().IsMatch(e.FullName)).OrderBy(e => e.FullName, StringComparer.Ordinal))
        {
            using var reader = new StreamReader(file.Open());
            if (yaml.Deserialize<List<Dictionary<string, object?>>>(reader) is not { } games)
                continue;
            foreach (var g in games)
            {
                var name = Text(g, "name");
                if (name is null || Text(g, "status") != "playable")
                    continue;
                var platforms = List(g, "platforms");
                // Remakes for other machines (a C64 remake, a browser game) aren't Windows programs.
                if (platforms.Count > 0 && !platforms.Contains("Windows", StringComparer.OrdinalIgnoreCase))
                    continue;
                var id = Slug(name);
                if (id.Length == 0 || !seen.Add(id))
                    continue;
                var repo = Text(g, "repo");
                ScoopRecipe? recipe = null;
                if (GitHubRepo(repo) is { } gh)
                    byRepo.TryGetValue(gh, out recipe);
                if (recipe is null)
                    byName.TryGetValue(id, out recipe);
                entries.Add(new RemakeEntry
                {
                    Id = id,
                    Name = name,
                    Originals = List(g, "originals"),
                    Info = Text(g, "info"),
                    Url = Http(Text(g, "url")),
                    Repo = Http(repo),
                    Licenses = List(g, "licenses"),
                    Platforms = platforms,
                    Content = Text(g, "content"),
                    Type = Text(g, "type"),
                    Development = Text(g, "development"),
                    Image = Http(List(g, "images").FirstOrDefault()),
                    Added = Date(g, "added"),
                    Updated = Date(g, "updated"),
                    Multiplayer = List(g, "multiplayer"),
                    Recipe = recipe?.Download,
                    Notes = recipe?.Notes,
                });
            }
        }
        return entries;
    }

    /// <summary>Finds remakes by their own name or the game they remake; with nothing typed, the ones ready to install.</summary>
    public static IReadOnlyList<RemakeEntry> Search(IReadOnlyList<RemakeEntry> entries, string? text, int limit = 80)
    {
        var words = (text ?? "").ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        IEnumerable<RemakeEntry> found = entries;
        Func<RemakeEntry, bool> byName = _ => true;
        if (words.Length > 0)
        {
            found = entries.Where(e =>
            {
                var hay = (e.Name + " " + string.Join(" ", e.Originals) + " " + e.Info).ToLowerInvariant();
                return words.All(hay.Contains);
            });
            // A match in the remake's name or the original's comes before one in the small print.
            byName = e => words.All((e.Name + " " + string.Join(" ", e.Originals)).ToLowerInvariant().Contains);
        }
        return found.OrderByDescending(byName)
                    .ThenByDescending(e => e.Recipe is not null)
                    .ThenByDescending(e => e.GitHub is not null)
                    .ThenBy(e => e.NeedsOriginal)
                    .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
                    .Take(limit).ToList();
    }

    /// <summary>
    /// The remakes a search and the filters leave, in the order asked for. By name, a search keeps its best
    /// matches first and browsing runs from A to Z; by date, the latest come first and undated ones last.
    /// </summary>
    public static IReadOnlyList<RemakeEntry> Arrange(IReadOnlyList<RemakeEntry> entries, string? text, RemakeSort sort, RemakeFilter? filter = null)
    {
        var searching = !string.IsNullOrWhiteSpace(text);
        IEnumerable<RemakeEntry> found = searching ? Search(entries, text, int.MaxValue) : entries;
        if (filter is not null)
            found = found.Where(filter.Allows);
        return sort switch
        {
            RemakeSort.Newest => found.OrderByDescending(e => e.Added ?? DateTime.MinValue).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            RemakeSort.Updated => found.OrderByDescending(e => e.Updated ?? DateTime.MinValue).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            _ => searching ? found.ToList() : found.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList(),
        };
    }

    // ---------- Scoop recipes ----------

    private sealed record ScoopRecipe(string Name, IReadOnlyList<string> Repos, RemakeDownload Download, string? Notes);

    private static List<ScoopRecipe> ReadScoop(Stream scoopZip)
    {
        var recipes = new List<ScoopRecipe>();
        using var zip = new ZipArchive(scoopZip, ZipArchiveMode.Read);
        foreach (var file in zip.Entries.Where(e => BucketFile().IsMatch(e.FullName)))
        {
            try
            {
                using var doc = JsonDocument.Parse(file.Open());
                if (ReadRecipe(Path.GetFileNameWithoutExtension(file.Name), doc.RootElement) is { } r)
                    recipes.Add(r);
            }
            catch (JsonException)
            {
            }
        }
        return recipes;
    }

    /// <summary>
    /// A recipe Retro Mania can follow itself: one zip or 7z archive with a SHA-256 and a named program.
    /// Recipes that run an installer or a script are left out; Scoop's scripts are never run.
    /// </summary>
    private static ScoopRecipe? ReadRecipe(string name, JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || root.TryGetProperty("innosetup", out _) || root.TryGetProperty("installer", out _))
            return null;
        var source = root;
        if (root.TryGetProperty("architecture", out var arch) && arch.ValueKind == JsonValueKind.Object)
        {
            if (arch.TryGetProperty("64bit", out var x64))
                source = x64;
            else if (arch.TryGetProperty("32bit", out var x86))
                source = x86;
            else
                return null;
        }
        if (!source.TryGetProperty("url", out var u) || u.ValueKind != JsonValueKind.String
            || !source.TryGetProperty("hash", out var h) || h.ValueKind != JsonValueKind.String)
            return null;
        var url = u.GetString()!;
        var hash = h.GetString()!;
        // "#/name" only renames the download for Scoop.
        var plain = url.Split('#')[0];
        if (!plain.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || !IsArchive(plain) || !Sha256Hex().IsMatch(hash))
            return null;
        string? program = null, arguments = null;
        if (root.TryGetProperty("shortcuts", out var shortcuts) && shortcuts.ValueKind == JsonValueKind.Array && shortcuts.GetArrayLength() > 0
            && shortcuts[0].ValueKind == JsonValueKind.Array && shortcuts[0].GetArrayLength() > 0)
        {
            program = shortcuts[0][0].GetString();
            if (shortcuts[0].GetArrayLength() > 2 && shortcuts[0][2].ValueKind == JsonValueKind.String)
                arguments = shortcuts[0][2].GetString();
        }
        else if (root.TryGetProperty("bin", out var bin))
        {
            program = bin.ValueKind == JsonValueKind.String ? bin.GetString()
                : bin.ValueKind == JsonValueKind.Array && bin.GetArrayLength() > 0 && bin[0].ValueKind == JsonValueKind.String ? bin[0].GetString()
                : null;
        }
        if (program is null || !program.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            return null;
        string? Str(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        var extract = Str(source, "extract_dir") ?? Str(root, "extract_dir");
        var repos = new List<string>();
        void AddRepo(string? text)
        {
            if (GitHubRepo(text) is { } r)
                repos.Add(r);
        }
        AddRepo(Str(root, "homepage"));
        AddRepo(plain);
        if (root.TryGetProperty("checkver", out var cv) && cv.ValueKind == JsonValueKind.Object)
            AddRepo(Str(cv, "github"));
        string? notes = null;
        if (root.TryGetProperty("notes", out var n))
        {
            notes = n.ValueKind == JsonValueKind.String ? n.GetString()
                : n.ValueKind == JsonValueKind.Array ? string.Join("\n", n.EnumerateArray().Select(x => x.GetString())).Trim()
                : null;
            // Notes about Scoop's own folders mean nothing here.
            if (notes is not null && (notes.Contains("$persist", StringComparison.Ordinal) || notes.Contains("scoop", StringComparison.OrdinalIgnoreCase)))
                notes = null;
        }
        return new ScoopRecipe(name, repos.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            new RemakeDownload(plain, hash.ToLowerInvariant(), extract, program, arguments, Str(root, "version"), "Scoop games collection"),
            string.IsNullOrWhiteSpace(notes) ? null : notes);
    }

    // ---------- Helpers ----------

    public static bool IsArchive(string url) =>
        url.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || url.EndsWith(".7z", StringComparison.OrdinalIgnoreCase);

    /// <summary>"owner/name" from a GitHub address, or null.</summary>
    public static string? GitHubRepo(string? url)
    {
        if (url is null || GitHubUrl().Match(url) is not { Success: true } m)
            return null;
        var name = m.Groups[2].Value;
        if (name.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            name = name[..^4];
        return $"{m.Groups[1].Value}/{name}";
    }

    /// <summary>A name as a folder-safe id: lower-case letters and digits with dashes.</summary>
    public static string Slug(string name) => NonSlug().Replace(name.ToLowerInvariant(), "-").Trim('-');

    private static string? Http(string? url) =>
        url is not null && (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) ? url : null;

    private static DateTime? Date(Dictionary<string, object?> g, string key) =>
        g.TryGetValue(key, out var v) && DateTime.TryParse(v?.ToString(), System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out var when)
            && when.Year is > 2000 and < 2200
            ? when.Date
            : null;

    private static string? Text(Dictionary<string, object?> g, string key) =>
        g.TryGetValue(key, out var v) && v is string s && s.Trim().Length > 0 ? s.Trim() : null;

    private static List<string> List(Dictionary<string, object?> g, string key)
    {
        if (!g.TryGetValue(key, out var v))
            return [];
        return v switch
        {
            string s => [s],
            IEnumerable<object> list => list.Select(x => x?.ToString()).OfType<string>().ToList(),
            _ => [],
        };
    }

    [GeneratedRegex(@"^[^/]+/games/[^/]+\.yaml$")]
    private static partial Regex GamesFile();

    [GeneratedRegex(@"^[^/]+/bucket/[^/]+\.json$")]
    private static partial Regex BucketFile();

    [GeneratedRegex(@"^[0-9a-fA-F]{64}$")]
    private static partial Regex Sha256Hex();

    [GeneratedRegex(@"github\.com/([A-Za-z0-9_.-]+)/([A-Za-z0-9_.-]+)")]
    private static partial Regex GitHubUrl();

    [GeneratedRegex(@"[^a-z0-9]+")]
    private static partial Regex NonSlug();
}

/// <summary>Why a remake couldn't be listed, downloaded or installed, in words for the user.</summary>
public sealed class RemakeException(string message, Exception? inner = null) : Exception(message, inner);
