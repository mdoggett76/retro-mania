using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using RetroMania.Core.Data;

namespace RetroMania.Core.Metadata;

/// <summary>
/// Box art, title screens and in-game snaps from the libretro-thumbnails repositories on GitHub
/// (free, no account). Each system's file list is fetched once a week and cached; games are matched
/// by their exact No-Intro/Redump name first, then by a loose title match with the preferred region.
/// </summary>
public sealed class LibretroThumbnails(HttpClient http, string cacheFolder)
{
    public const string SourceName = "libretro-thumbnails";

    private static readonly (string Folder, string Type)[] Kinds =
    [
        ("Named_Boxarts", MediaType.BoxFront),
        ("Named_Titles", MediaType.Title),
        ("Named_Snaps", MediaType.Snap),
    ];

    private static readonly TimeSpan IndexLifetime = TimeSpan.FromDays(7);
    private readonly ConcurrentDictionary<string, Lazy<Task<SystemIndex?>>> _indexes = new();
    private readonly RateGate _gate = new(4, TimeSpan.FromMilliseconds(50));

    /// <summary>Characters libretro replaces with "_" in thumbnail file names.</summary>
    public static string SafeName(string name)
    {
        var chars = name.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if ("&*/:`<>?\\|\"".Contains(chars[i]))
                chars[i] = '_';
        }
        return new string(chars);
    }

    public static string RepoName(string libretroSystem) => libretroSystem.Replace(' ', '_');

    public async Task<IReadOnlyList<MediaCandidate>> FindAsync(LookupRequest request, string preferredRegion, CancellationToken ct)
    {
        if (request.Platform.LibretroSystem is not { } system)
            return [];
        var index = await _indexes.GetOrAdd(system, s => new Lazy<Task<SystemIndex?>>(() => LoadIndexAsync(s, ct))).Value.ConfigureAwait(false);
        if (index is null)
            return [];

        var result = new List<MediaCandidate>();
        foreach (var (folder, type) in Kinds)
        {
            if (index.Find(folder, request.Game, preferredRegion) is { } file)
                result.Add(new MediaCandidate(type, RawUrl(system, folder, file), SourceName));
        }
        return result;
    }

    /// <summary>Downloads a thumbnail. Some repository files are git symlinks whose content is the target's name.</summary>
    public Task<byte[]?> DownloadAsync(string url, CancellationToken ct) => _gate.RunAsync(async token =>
    {
        for (var hop = 0; hop < 3; hop++)
        {
            using var response = await http.GetAsync(url, token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
                return null;
            response.EnsureSuccessStatusCode();
            var bytes = await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
            if (bytes.Length > 8 && !(bytes[0] == 0x89 && bytes[1] == (byte)'P') && bytes.Length < 512)
            {
                // Symlink: the body is a relative path such as "Other Name.png" or "../Named_Boxarts/Other Name.png".
                var target = System.Text.Encoding.UTF8.GetString(bytes).Trim();
                var baseUri = new Uri(url);
                url = new Uri(baseUri, string.Join('/', target.Split('/').Select(Uri.EscapeDataString))).AbsoluteUri;
                continue;
            }
            return bytes;
        }
        return null;
    }, ct);

    private static string RawUrl(string system, string folder, string file) =>
        $"https://raw.githubusercontent.com/libretro-thumbnails/{RepoName(system)}/HEAD/{folder}/{Uri.EscapeDataString(file)}.png";

    private async Task<SystemIndex?> LoadIndexAsync(string system, CancellationToken ct)
    {
        Directory.CreateDirectory(cacheFolder);
        var cacheFile = Path.Combine(cacheFolder, RepoName(system) + ".json");
        List<string>? paths = null;
        if (File.Exists(cacheFile) && DateTime.UtcNow - File.GetLastWriteTimeUtc(cacheFile) < IndexLifetime)
            paths = TryRead(cacheFile);

        if (paths is null)
        {
            try
            {
                var url = $"https://api.github.com/repos/libretro-thumbnails/{RepoName(system)}/git/trees/HEAD?recursive=1";
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.Accept.ParseAdd("application/vnd.github+json");
                using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
                paths = doc.RootElement.GetProperty("tree").EnumerateArray()
                    .Where(e => e.GetProperty("type").GetString() == "blob")
                    .Select(e => e.GetProperty("path").GetString()!)
                    .Where(p => p.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                    .ToList();
                await File.WriteAllTextAsync(cacheFile, JsonSerializer.Serialize(paths), ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or KeyNotFoundException or IOException)
            {
                // Offline or rate limited: use a stale list if there is one, otherwise try again next run.
                paths = File.Exists(cacheFile) ? TryRead(cacheFile) : null;
                if (paths is null)
                {
                    _indexes.TryRemove(system, out _);
                    throw;
                }
            }
        }
        return new SystemIndex(paths);
    }

    private static List<string>? TryRead(string file)
    {
        try
        {
            return JsonSerializer.Deserialize<List<string>>(File.ReadAllText(file));
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return null;
        }
    }

    /// <summary>The thumbnail names of one system, by folder.</summary>
    internal sealed class SystemIndex
    {
        private readonly Dictionary<string, HashSet<string>> _exact = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Dictionary<string, List<string>>> _loose = new(StringComparer.Ordinal);

        public SystemIndex(IEnumerable<string> paths)
        {
            foreach (var path in paths)
            {
                var slash = path.IndexOf('/');
                if (slash <= 0 || path.IndexOf('/', slash + 1) >= 0)
                    continue;
                var folder = path[..slash];
                var name = path[(slash + 1)..^4];
                if (!_exact.TryGetValue(folder, out var exact))
                {
                    _exact[folder] = exact = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    _loose[folder] = new Dictionary<string, List<string>>(StringComparer.Ordinal);
                }
                exact.Add(name);
                var key = TitleMatch.Key(name);
                if (!_loose[folder].TryGetValue(key, out var list))
                    _loose[folder][key] = list = [];
                list.Add(name);
            }
        }

        public string? Find(string folder, GameRecord game, string preferredRegion)
        {
            if (!_exact.TryGetValue(folder, out var exact))
                return null;
            if (game.DbName is { } dbName)
            {
                var safe = SafeName(dbName);
                if (exact.TryGetValue(safe, out var hit))
                    return hit;
            }

            var key = TitleMatch.Key(game.Title);
            if (key.Length == 0 || !_loose[folder].TryGetValue(key, out var candidates))
                return null;
            return candidates
                .Select(c => (Name: c, Score: TitleMatch.Score(c, game.Region, preferredRegion, game.Tags)))
                .Where(c => c.Score >= 0)
                .OrderByDescending(c => c.Score)
                .ThenBy(c => c.Name.Length)
                .Select(c => c.Name)
                .FirstOrDefault();
        }
    }
}
