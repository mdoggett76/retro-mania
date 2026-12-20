using System.Globalization;
using System.Runtime.Versioning;
using System.Text.Json;
using Microsoft.Win32;

namespace RetroMania.Core.Stores;

/// <summary>What Steam's store page says about a game.</summary>
public sealed record SteamDetails(string? Description, string? Developer, string? Publisher, string? Genre, int? Year,
    int? Rating, string? HeaderImage, IReadOnlyList<string> Screenshots);

/// <summary>
/// Steam. Installed games come from the files Steam keeps beside them (libraryfolders.vdf and one
/// appmanifest per game). Every game the account owns comes from Steam's Web API (IPlayerService/GetOwnedGames),
/// which needs the user's own free key. Games are started with Steam's steam:// links.
/// </summary>
public sealed class SteamStore(string? folder = null) : IGameStore
{
    public const string StoreId = "steam";

    /// <summary>Steam's own tools, which sit in the library beside the games.</summary>
    private static readonly HashSet<string> Tools = ["228980"];

    private static readonly string[] ToolNames = ["Steamworks Common", "Steam Linux Runtime", "Proton ", "SteamVR", "Steam Controller Configs"];

    public string Id => StoreId;

    public string Name => "Steam";

    public string DownloadUrl => "https://store.steampowered.com/about/";

    /// <summary>Steam's folder: the one given, or the one Steam recorded when it was installed.</summary>
    public string? Folder { get; } = folder ?? FindFolder();

    public bool IsPresent => Folder is not null && File.Exists(Path.Combine(Folder, "steamapps", "libraryfolders.vdf"));

    private static string? FindFolder()
    {
        if (!OperatingSystem.IsWindows())
            return null;
        return FromRegistry();
    }

    [SupportedOSPlatform("windows")]
    private static string? FromRegistry()
    {
        foreach (var (hive, key, name) in new[]
        {
            (Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath"),
            (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"),
            (Registry.LocalMachine, @"SOFTWARE\Valve\Steam", "InstallPath"),
        })
        {
            try
            {
                using var k = hive.OpenSubKey(key);
                if (k?.GetValue(name) is string path && Directory.Exists(path))
                    return Path.GetFullPath(path);
            }
            catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
            }
        }
        return null;
    }

    /// <summary>Every Steam library folder on this PC (Steam can keep games on several drives).</summary>
    public IReadOnlyList<string> Libraries()
    {
        if (!IsPresent)
            return [];
        var result = new List<string> { Folder! };
        try
        {
            var root = Vdf.Parse(File.ReadAllText(Path.Combine(Folder!, "steamapps", "libraryfolders.vdf"))).Child("libraryfolders");
            foreach (var library in root?.Children.Values ?? [])
                if (library["path"] is { Length: > 0 } path && Directory.Exists(path)
                    && !result.Contains(Path.GetFullPath(path), StringComparer.OrdinalIgnoreCase))
                    result.Add(Path.GetFullPath(path));
        }
        catch (IOException)
        {
        }
        return result;
    }

    public IReadOnlyList<StoreGame> Installed()
    {
        var games = new List<StoreGame>();
        foreach (var library in Libraries())
        {
            var apps = Path.Combine(library, "steamapps");
            if (!Directory.Exists(apps))
                continue;
            foreach (var manifest in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
            {
                try
                {
                    var state = Vdf.Parse(File.ReadAllText(manifest)).Child("AppState");
                    if (state?["appid"] is not { } id || state["name"] is not { Length: > 0 } name || state["installdir"] is not { } dir)
                        continue;
                    if (Tools.Contains(id) || ToolNames.Any(t => name.StartsWith(t, StringComparison.OrdinalIgnoreCase)))
                        continue;
                    // StateFlags 4 is "fully installed"; anything else is still downloading or needs an update to run.
                    var folder = Path.Combine(apps, "common", dir);
                    if (!Directory.Exists(folder))
                        continue;
                    DateTime? played = long.TryParse(state["LastPlayed"], out var t) && t > 0 ? DateTimeOffset.FromUnixTimeSeconds(t).UtcDateTime : null;
                    games.Add(new StoreGame(StoreId, id, name, folder, null, played));
                }
                catch (IOException)
                {
                }
            }
        }
        return games.GroupBy(g => g.Id).Select(g => g.First()).ToList();
    }

    public StoreLaunch Launch(string id, string? installFolder) =>
        new(Name, installFolder is not null ? $"steam://rungameid/{id}" : $"steam://install/{id}", null, installFolder);

    public IReadOnlyList<StoreAction> Actions(string id, string title, bool installed)
    {
        var actions = new List<StoreAction>();
        if (installed)
        {
            actions.Add(new("Update or verify files", $"steam://validate/{id}", null, "Steam checks the game's files and downloads anything new or damaged.", true));
            actions.Add(new("Properties in Steam", $"steam://gameproperties/{id}", null, "Updates, language, launch options and where it is installed."));
            actions.Add(new("Uninstall", $"steam://uninstall/{id}", null, "Steam asks before removing the game from this PC. It stays in your library.", true));
        }
        else
        {
            actions.Add(new("Install", $"steam://install/{id}", null, "Steam asks where to install the game, then downloads it.", true));
        }
        actions.Add(new("Downloads in Steam", "steam://open/downloads", null, "What Steam is downloading or updating now."));
        actions.Add(new("Library page", $"steam://nav/games/details/{id}", null, "The game's page in your Steam library."));
        actions.Add(new("Store page", $"steam://store/{id}", null, "The game's page in the Steam store."));
        actions.Add(new("Community hub", $"steam://url/GameHub/{id}", null, "Guides, discussions and screenshots from other players."));
        return actions;
    }

    // Steam's flags for an app's state, as it writes them to StateFlags in the app's manifest.
    private const int UpdateRequired = 2, FullyInstalled = 4, UpdateQueued = 8, UpdateRunning = 256, UpdateStarted = 1024,
        Validating = 131072, AddingFiles = 262144, Preallocating = 524288, Downloading = 1048576, Staging = 2097152, Committing = 4194304;

    public StoreInstallState? State(string id)
    {
        foreach (var library in Libraries())
        {
            var manifest = Path.Combine(library, "steamapps", $"appmanifest_{id}.acf");
            if (!File.Exists(manifest))
                continue;
            try
            {
                if (Vdf.Parse(File.ReadAllText(manifest)).Child("AppState") is { } state)
                    return ReadState(state);
            }
            catch (IOException)
            {
            }
        }
        return IsPresent ? new StoreInstallState(false) : null;
    }

    internal static StoreInstallState ReadState(Vdf state)
    {
        _ = int.TryParse(state["StateFlags"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var flags);
        long Number(string key) => long.TryParse(state[key], NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;
        var busy = (flags & (UpdateRunning | UpdateStarted | Validating | AddingFiles | Preallocating | Downloading | Staging | Committing)) != 0;
        var installed = (flags & FullyInstalled) != 0;
        var needed = !busy && ((flags & (UpdateRequired | UpdateQueued)) != 0
            || (state["TargetBuildID"] is { Length: > 0 } target && target != "0" && state["buildid"] is { Length: > 0 } build && target != build));
        double? progress = busy && Number("BytesToDownload") is > 0 and var total ? Number("BytesDownloaded") / (double)total : null;
        DateTime? updated = Number("lastupdated") is > 0 and var t ? DateTimeOffset.FromUnixTimeSeconds(t).UtcDateTime : null;
        return new StoreInstallState(installed, needed, busy, progress, Number("SizeOnDisk") is > 0 and var size ? size : null, updated, state["buildid"]);
    }

    /// <summary>The 64-bit id of the account last signed in to Steam on this PC, which the Web API asks for.</summary>
    public string? SignedInAccount()
    {
        if (Folder is null)
            return null;
        try
        {
            var users = Vdf.Parse(File.ReadAllText(Path.Combine(Folder, "config", "loginusers.vdf"))).Child("users");
            if (users is null || users.Children.Count == 0)
                return null;
            return users.Children.OrderByDescending(u => u.Value["MostRecent"] == "1")
                .ThenByDescending(u => long.TryParse(u.Value["timestamp"], out var t) ? t : 0).First().Key;
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>
    /// Every game the account owns, with Steam's play time, from the Web API. Throws
    /// <see cref="HttpRequestException"/> when the key is refused or Steam can't be reached.
    /// </summary>
    public static async Task<IReadOnlyList<StoreGame>> OwnedAsync(HttpClient http, string apiKey, string steamId, CancellationToken ct)
    {
        var url = "https://api.steampowered.com/IPlayerService/GetOwnedGames/v1/?format=json&include_appinfo=1&include_played_free_games=1"
            + "&key=" + Uri.EscapeDataString(apiKey) + "&steamid=" + Uri.EscapeDataString(steamId);
        using var response = await http.GetAsync(url, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException(response.StatusCode is System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.Unauthorized
                ? "Steam refused the Web API key." : $"Steam answered {(int)response.StatusCode}.", null, response.StatusCode);
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
        return ParseOwned(doc.RootElement);
    }

    internal static IReadOnlyList<StoreGame> ParseOwned(JsonElement root)
    {
        var games = new List<StoreGame>();
        if (!root.TryGetProperty("response", out var response) || !response.TryGetProperty("games", out var list))
            return games;
        foreach (var g in list.EnumerateArray())
        {
            if (!g.TryGetProperty("appid", out var id) || !g.TryGetProperty("name", out var name) || name.GetString() is not { Length: > 0 } title)
                continue;
            long? seconds = g.TryGetProperty("playtime_forever", out var minutes) && minutes.TryGetInt64(out var m) && m > 0 ? m * 60 : null;
            DateTime? played = g.TryGetProperty("rtime_last_played", out var last) && last.TryGetInt64(out var t) && t > 0
                ? DateTimeOffset.FromUnixTimeSeconds(t).UtcDateTime : null;
            games.Add(new StoreGame(StoreId, id.GetInt64().ToString(CultureInfo.InvariantCulture), title, null, seconds, played));
        }
        return games;
    }

    /// <summary>
    /// Steam's own pictures for a game, which Steam keeps on this PC for the whole library:
    /// the tall cover, the wide banner and the logo. Keys are Retro Mania's media types.
    /// </summary>
    public IReadOnlyDictionary<string, string> CachedArtwork(string id)
    {
        var found = new Dictionary<string, string>();
        if (Folder is null)
            return found;
        var cache = Path.Combine(Folder, "appcache", "librarycache");
        try
        {
            var folder = Path.Combine(cache, id);
            IEnumerable<string> files = Directory.Exists(folder)
                ? Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
                : Directory.Exists(cache) ? Directory.EnumerateFiles(cache, id + "_*") : [];
            foreach (var file in files)
            {
                var type = Path.GetFileNameWithoutExtension(file).ToLowerInvariant() switch
                {
                    "library_capsule" or "library_600x900" => "boxfront",
                    "library_hero" => "fanart",
                    "logo" => "logo",
                    var n when n == id + "_library_600x900" => "boxfront",
                    var n when n == id + "_library_hero" => "fanart",
                    var n when n == id + "_logo" => "logo",
                    _ => null,
                };
                if (type is not null)
                    found.TryAdd(type, file);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return found;
    }

    /// <summary>Addresses of Steam's pictures for a game, for when they aren't cached on this PC.</summary>
    public static IReadOnlyDictionary<string, string> ArtworkUrls(string id) => new Dictionary<string, string>
    {
        ["boxfront"] = $"https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/{id}/library_600x900_2x.jpg",
        ["fanart"] = $"https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/{id}/library_hero.jpg",
        ["logo"] = $"https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/{id}/logo.png",
    };

    /// <summary>The store page's details for a game (no key needed). Null when Steam has no page for it.</summary>
    public static async Task<SteamDetails?> DetailsAsync(HttpClient http, string id, CancellationToken ct)
    {
        var url = $"https://store.steampowered.com/api/appdetails?appids={Uri.EscapeDataString(id)}&l=english&cc=gb";
        using var response = await http.GetAsync(url, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"Steam answered {(int)response.StatusCode}.", null, response.StatusCode);
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
        return ParseDetails(doc.RootElement, id);
    }

    internal static SteamDetails? ParseDetails(JsonElement root, string id)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(id, out var entry)
            || !entry.TryGetProperty("success", out var ok) || !ok.GetBoolean() || !entry.TryGetProperty("data", out var data))
            return null;
        string? Text(string name) => data.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;
        string? Names(string name) => data.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
            ? string.Join(", ", v.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() : x.TryGetProperty("description", out var d) ? d.GetString() : null).Where(x => !string.IsNullOrWhiteSpace(x))) is { Length: > 0 } s ? s : null
            : null;
        int? year = null;
        if (data.TryGetProperty("release_date", out var release) && release.TryGetProperty("date", out var date)
            && System.Text.RegularExpressions.Regex.Match(date.GetString() ?? "", @"\b(19|20)\d{2}\b") is { Success: true } y)
            year = int.Parse(y.Value, CultureInfo.InvariantCulture);
        int? rating = data.TryGetProperty("metacritic", out var meta) && meta.TryGetProperty("score", out var score) && score.TryGetInt32(out var sc) ? sc : null;
        var shots = data.TryGetProperty("screenshots", out var ss) && ss.ValueKind == JsonValueKind.Array
            ? ss.EnumerateArray().Select(x => x.TryGetProperty("path_full", out var p) ? p.GetString() : null).OfType<string>().Take(2).ToList()
            : [];
        // Steam writes its descriptions for a web page, so "&amp;" and the like need turning back into characters.
        return new SteamDetails(Text("short_description") is { } text ? System.Net.WebUtility.HtmlDecode(text).Trim() : null, Names("developers"), Names("publishers"), Names("genres"),
            year, rating, Text("header_image"), shots);
    }
}
