using System.Globalization;
using System.Runtime.Versioning;
using System.Text.Json;
using Microsoft.Win32;

namespace RetroMania.Core.Stores;

/// <summary>What Steam's store page says about a game.</summary>
public sealed record SteamDetails(string? Description, string? Developer, string? Publisher, string? Genre, int? Year,
    int? Rating, string? HeaderImage, IReadOnlyList<string> Screenshots);

/// <summary>One of a Steam game's achievements, with whether the account has it.</summary>
/// <param name="Percent">The share of all players who have it, when Steam says.</param>
public sealed record SteamAchievement(string ApiName, string Title, string Description, bool Hidden, string? Icon, string? IconGray,
    bool Earned, DateTime? EarnedOn, double? Percent);

/// <summary>A Steam game's achievements.</summary>
/// <param name="ProgressKnown">False when Steam wouldn't say what the account has earned (a private profile).</param>
public sealed record SteamAchievements(string? GameName, bool ProgressKnown, IReadOnlyList<SteamAchievement> Achievements);

/// <summary>A news item Steam lists for a game.</summary>
public sealed record SteamNews(string Title, string Url, DateTime? Date, string? Feed);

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

    // ---------- Achievements and news ----------

    /// <summary>
    /// A game's achievements with what the account has earned. The list and the rarity are public; what the
    /// account has earned needs the user's Web API key and a profile whose game details are public. Null when
    /// the game has no achievements. Throws <see cref="HttpRequestException"/> when Steam can't be reached.
    /// </summary>
    public static async Task<SteamAchievements?> AchievementsAsync(HttpClient http, string apiKey, string steamId, string appId, CancellationToken ct)
    {
        var key = Uri.EscapeDataString(apiKey);
        var app = Uri.EscapeDataString(appId);
        using var schema = await GetAsync(http, $"https://api.steampowered.com/ISteamUserStats/GetSchemaForGame/v2/?format=json&l=english&key={key}&appid={app}", ct).ConfigureAwait(false);
        if (schema is null)
            throw new HttpRequestException("Steam refused the Web API key.");
        JsonDocument? player = null, rarity = null;
        try
        {
            // Steam answers 400 or 403 here for a private profile or a game with no achievements: carry on without.
            player = await GetAsync(http, $"https://api.steampowered.com/ISteamUserStats/GetPlayerAchievements/v1/?format=json&key={key}&steamid={Uri.EscapeDataString(steamId)}&appid={app}", ct).ConfigureAwait(false);
            rarity = await GetAsync(http, $"https://api.steampowered.com/ISteamUserStats/GetGlobalAchievementPercentagesForApp/v2/?format=json&gameid={app}", ct).ConfigureAwait(false);
            return ParseAchievements(schema.RootElement, player?.RootElement, rarity?.RootElement);
        }
        finally
        {
            player?.Dispose();
            rarity?.Dispose();
        }
    }

    /// <summary>The answer as JSON; null when Steam says no (a 4xx answer).</summary>
    private static async Task<JsonDocument?> GetAsync(HttpClient http, string url, CancellationToken ct)
    {
        using var response = await http.GetAsync(url, ct).ConfigureAwait(false);
        if ((int)response.StatusCode is >= 400 and < 500)
            return null;
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"Steam answered {(int)response.StatusCode}.", null, response.StatusCode);
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        try
        {
            return await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static SteamAchievements? ParseAchievements(JsonElement schema, JsonElement? player, JsonElement? rarity)
    {
        static string? Text(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v)
            && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;
        static JsonElement? At(JsonElement? e, params string[] path)
        {
            foreach (var name in path)
            {
                if (e is not { ValueKind: JsonValueKind.Object } o || !o.TryGetProperty(name, out var next))
                    return null;
                e = next;
            }
            return e;
        }

        if (At(schema, "game", "availableGameStats", "achievements") is not { ValueKind: JsonValueKind.Array } list)
            return null;
        var earned = new Dictionary<string, DateTime?>(StringComparer.OrdinalIgnoreCase);
        var known = At(player, "playerstats", "achievements") is { ValueKind: JsonValueKind.Array };
        if (At(player, "playerstats", "achievements") is { ValueKind: JsonValueKind.Array } mine)
            foreach (var a in mine.EnumerateArray())
                if (Text(a, "apiname") is { } name && a.TryGetProperty("achieved", out var got) && got.ValueKind == JsonValueKind.Number && got.GetInt32() == 1)
                    earned[name] = a.TryGetProperty("unlocktime", out var t) && t.TryGetInt64(out var unix) && unix > 0
                        ? DateTimeOffset.FromUnixTimeSeconds(unix).UtcDateTime : null;
        var percents = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        if (At(rarity, "achievementpercentages", "achievements") is { ValueKind: JsonValueKind.Array } all)
            foreach (var a in all.EnumerateArray())
                if (Text(a, "name") is { } name && a.TryGetProperty("percent", out var p))
                {
                    // Steam has sent this as a number and as text.
                    if (p.ValueKind == JsonValueKind.Number)
                        percents[name] = p.GetDouble();
                    else if (double.TryParse(p.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                        percents[name] = value;
                }

        var achievements = new List<SteamAchievement>();
        foreach (var a in list.EnumerateArray())
        {
            if (Text(a, "name") is not { } name)
                continue;
            var has = earned.TryGetValue(name, out var when);
            achievements.Add(new SteamAchievement(name, Text(a, "displayName") ?? name, Text(a, "description") ?? "",
                a.TryGetProperty("hidden", out var hidden) && hidden.ValueKind == JsonValueKind.Number && hidden.GetInt32() == 1,
                Text(a, "icon"), Text(a, "icongray"), has, when, percents.TryGetValue(name, out var percent) ? percent : null));
        }
        return achievements.Count == 0 ? null : new SteamAchievements(Text(At(schema, "game") ?? default, "gameName"), known, achievements);
    }

    /// <summary>The latest news Steam has for a game: updates and announcements, newest first. No key needed.</summary>
    public static async Task<IReadOnlyList<SteamNews>> NewsAsync(HttpClient http, string appId, int count, CancellationToken ct)
    {
        using var doc = await GetAsync(http, $"https://api.steampowered.com/ISteamNews/GetNewsForApp/v2/?format=json&maxlength=1&count={count}&appid={Uri.EscapeDataString(appId)}", ct).ConfigureAwait(false);
        return doc is null ? [] : ParseNews(doc.RootElement);
    }

    internal static IReadOnlyList<SteamNews> ParseNews(JsonElement root)
    {
        var news = new List<SteamNews>();
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("appnews", out var app)
            || !app.TryGetProperty("newsitems", out var items) || items.ValueKind != JsonValueKind.Array)
            return news;
        foreach (var n in items.EnumerateArray())
        {
            if (!n.TryGetProperty("title", out var title) || title.GetString() is not { Length: > 0 } text
                || !n.TryGetProperty("url", out var url) || url.GetString() is not { } link
                || !link.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                continue;
            DateTime? date = n.TryGetProperty("date", out var d) && d.TryGetInt64(out var unix) && unix > 0
                ? DateTimeOffset.FromUnixTimeSeconds(unix).UtcDateTime : null;
            news.Add(new SteamNews(text, link, date, n.TryGetProperty("feedlabel", out var feed) ? feed.GetString() : null));
        }
        return news;
    }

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
