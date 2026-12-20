using System.Globalization;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;

namespace RetroMania.Core.Stores;

/// <summary>What GOG's public catalogue says about a game.</summary>
public sealed record GogDetails(string? Description, string? Developer, string? Publisher, string? Genre, int? Year,
    string? Cover, string? Background, string? Screenshot, string? StorePage);

/// <summary>
/// GOG, through its GOG Galaxy app. Installed games come from the registry entries GOG's installers write
/// (with or without Galaxy, since GOG games need no launcher). The games owned on the account come from the
/// library Galaxy keeps on this PC, so nobody signs in here. Games start through Galaxy when it is installed,
/// which keeps play time and cloud saves, and directly otherwise.
/// </summary>
public sealed partial class GogStore : IGameStore
{
    public const string StoreId = "gog";

    private const string GamesKey = @"SOFTWARE\WOW6432Node\GOG.com\Games";
    private const string ClientKey = @"SOFTWARE\WOW6432Node\GOG.com\GalaxyClient\paths";

    public string Id => StoreId;

    public string Name => "GOG Galaxy";

    public string DownloadUrl => "https://www.gog.com/galaxy";

    /// <summary>Galaxy's own library on this PC.</summary>
    public string DatabasePath { get; init; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "GOG.com", "Galaxy", "storage", "galaxy-2.0.db");

    public bool IsPresent => File.Exists(DatabasePath) || (OperatingSystem.IsWindows() && (ClientExe() is not null || HasGames()));

    [SupportedOSPlatform("windows")]
    private static bool HasGames()
    {
        using var key = Registry.LocalMachine.OpenSubKey(GamesKey);
        return key is { SubKeyCount: > 0 };
    }

    /// <summary>GalaxyClient.exe, when Galaxy is installed.</summary>
    [SupportedOSPlatform("windows")]
    private static string? ClientExe()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(ClientKey);
            return key?.GetValue("client") is string folder && File.Exists(Path.Combine(folder, "GalaxyClient.exe"))
                ? Path.Combine(folder, "GalaxyClient.exe") : null;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException or ArgumentException)
        {
            return null;
        }
    }

    public IReadOnlyList<StoreGame> Installed() => OperatingSystem.IsWindows() ? ReadRegistry() : [];

    [SupportedOSPlatform("windows")]
    private static List<StoreGame> ReadRegistry()
    {
        var games = new List<StoreGame>();
        try
        {
            using var all = Registry.LocalMachine.OpenSubKey(GamesKey);
            foreach (var name in all?.GetSubKeyNames() ?? [])
            {
                using var game = all!.OpenSubKey(name);
                // An add-on names the game it belongs to; it isn't a game to list.
                if (game is null || game.GetValue("dependsOn") is string { Length: > 0 })
                    continue;
                var id = game.GetValue("gameID") as string ?? name;
                if (!IsId(id) || game.GetValue("path") is not string dir || !Directory.Exists(dir))
                    continue;
                var title = game.GetValue("gameName") as string;
                if (string.IsNullOrWhiteSpace(title))
                    title = Path.GetFileName(Path.TrimEndingDirectorySeparator(dir));
                games.Add(new StoreGame(StoreId, id, title!.Trim(), Path.GetFullPath(dir)));
            }
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException or ArgumentException)
        {
        }
        return games;
    }

    /// <summary>The game's own program, for starting it when Galaxy isn't installed.</summary>
    [SupportedOSPlatform("windows")]
    private static (string Exe, string? Arguments)? DirectStart(string id)
    {
        try
        {
            using var game = Registry.LocalMachine.OpenSubKey(GamesKey + @"\" + id);
            return game?.GetValue("exe") is string exe && File.Exists(exe) ? (exe, game.GetValue("launchParam") as string) : null;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>GOG's ids are numbers; anything else is not passed to a command line.</summary>
    private static bool IsId(string id) => id.Length is > 0 and < 20 && id.All(char.IsAsciiDigit);

    /// <summary>
    /// Every GOG game on the account, from Galaxy's library on this PC, with the play time Galaxy has recorded.
    /// Add-ons and games hidden in Galaxy are left out. Empty when Galaxy isn't installed or hasn't been signed in to.
    /// </summary>
    public IReadOnlyList<StoreGame> Owned()
    {
        if (!File.Exists(DatabasePath))
            return [];
        try
        {
            // Read only: Galaxy may have the file open, and nothing here should ever change it.
            using var c = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = DatabasePath,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false,
            }.ToString());
            c.Open();
            var pieces = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
            using (var cmd = c.CreateCommand())
            {
                cmd.CommandText = """
                    SELECT p.gameReleaseKey, t.type, g.value
                    FROM ProductPurchaseDates p
                    JOIN GamePieces g ON g.releaseKey = p.gameReleaseKey
                    JOIN GamePieceTypes t ON t.id = g.gamePieceTypeId
                    WHERE p.gameReleaseKey LIKE 'gog@_%' ESCAPE '@'
                      AND t.type IN ('title', 'originalTitle', 'dlcs', 'meta', 'originalMeta', 'summary')
                    """;
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    if (r.IsDBNull(0) || r.IsDBNull(2))
                        continue;
                    var key = r.GetString(0);
                    if (!pieces.TryGetValue(key, out var mine))
                        pieces[key] = mine = new Dictionary<string, string>(StringComparer.Ordinal);
                    mine[r.GetString(1)] = r.GetString(2);
                }
            }
            // The optional tables: an older or newer Galaxy may not have them, and the list stands without them.
            Dictionary<string, T> Extra<T>(string sql, Func<SqliteDataReader, T> read)
            {
                var found = new Dictionary<string, T>(StringComparer.Ordinal);
                try
                {
                    using var cmd = c.CreateCommand();
                    cmd.CommandText = sql;
                    using var r = cmd.ExecuteReader();
                    while (r.Read())
                        if (!r.IsDBNull(0) && !r.IsDBNull(1))
                            found[r.GetString(0)] = read(r);
                }
                catch (Exception e) when (e is SqliteException or InvalidCastException or FormatException)
                {
                }
                return found;
            }
            var minutes = Extra("SELECT releaseKey, minutesInGame FROM GameTimes", r => r.GetInt64(1));
            var played = Extra("SELECT gameReleaseKey, lastPlayedDate FROM LastPlayedDates", r => r.GetString(1));
            var hidden = Extra("SELECT releaseKey, isHidden FROM UserReleaseProperties", r => r.GetInt64(1));

            var addOns = new HashSet<string>(StringComparer.Ordinal);
            foreach (var mine in pieces.Values)
                if (mine.TryGetValue("dlcs", out var json) && Parse(json) is { } doc)
                    using (doc)
                        if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("dlcs", out var list) && list.ValueKind == JsonValueKind.Array)
                            foreach (var item in list.EnumerateArray())
                                if (item.ValueKind == JsonValueKind.String && item.GetString() is { } addOn)
                                    addOns.Add(addOn);

            var games = new List<StoreGame>();
            foreach (var (key, mine) in pieces)
            {
                var id = key["gog_".Length..];
                if (!IsId(id) || addOns.Contains(key) || hidden.GetValueOrDefault(key) == 1)
                    continue;
                var title = Value(mine.GetValueOrDefault("title"), "title") ?? Value(mine.GetValueOrDefault("originalTitle"), "title");
                if (string.IsNullOrWhiteSpace(title))
                    continue;
                DateTime? last = played.TryGetValue(key, out var text)
                    && DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var when)
                    && when.Year > 2000 ? when : null;
                var (developer, publisher, genre, year) = Meta(mine.GetValueOrDefault("meta") ?? mine.GetValueOrDefault("originalMeta"));
                games.Add(new StoreGame(StoreId, id, CleanTitle(title), null, minutes.TryGetValue(key, out var m) && m > 0 ? m * 60 : null, last)
                {
                    Developer = developer,
                    Publisher = publisher,
                    Genre = genre,
                    Year = year,
                    Description = Value(mine.GetValueOrDefault("summary"), "summary") is { Length: > 0 } summary ? PlainText(summary) : null,
                });
            }
            return games;
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            // Not a Galaxy library this version understands: the installed games are still listed.
            return [];
        }
    }

    private static JsonDocument? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        try
        {
            return JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Value(string? json, string name)
    {
        using var doc = Parse(json);
        return doc is not null && doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty(name, out var v)
            && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }

    private static (string? Developer, string? Publisher, string? Genre, int? Year) Meta(string? json)
    {
        using var doc = Parse(json);
        if (doc is null || doc.RootElement.ValueKind != JsonValueKind.Object)
            return default;
        string? Names(string name, int most) => doc.RootElement.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array
            && list.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.String).Select(i => i.GetString()!).Where(s => s.Length > 0).Take(most).ToList() is { Count: > 0 } names
            ? string.Join(", ", names) : null;
        int? year = doc.RootElement.TryGetProperty("releaseDate", out var date) && date.ValueKind == JsonValueKind.Number && date.TryGetInt64(out var seconds)
            && seconds is > 0 and < 10_000_000_000 ? DateTimeOffset.FromUnixTimeSeconds(seconds).Year : null;
        return (Names("developers", 2), Names("publishers", 2), Names("genres", 3), year);
    }

    /// <summary>A title without the trademark signs and line breaks stores put in.</summary>
    internal static string CleanTitle(string title) =>
        Spaces().Replace(title.Replace("™", "").Replace("®", "").Replace("©", ""), " ").Trim();

    /// <summary>Store text without its HTML.</summary>
    internal static string PlainText(string html)
    {
        var text = Breaks().Replace(html, "\n");
        text = Tags().Replace(text, "");
        text = System.Net.WebUtility.HtmlDecode(text);
        return BlankLines().Replace(Spaces().Replace(text.Replace("\r", ""), " "), "\n\n").Trim();
    }

    [GeneratedRegex(@"<\s*(br|/p|/h\d|/li|/div)\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex Breaks();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex Tags();

    [GeneratedRegex(@"[^\S\n]+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\s*\n\s*")]
    private static partial Regex BlankLines();

    public IReadOnlyList<StoreAction> Actions(string id, string title, bool installed)
    {
        var actions = new List<StoreAction>();
        var galaxy = OperatingSystem.IsWindows() && ClientExe() is not null;
        if (!IsId(id))
            return actions;
        if (galaxy)
        {
            actions.Add(installed
                ? new("Open in GOG Galaxy", "goggalaxy://openGameView/" + id, null, "The game's page in GOG Galaxy, where it is updated, repaired and uninstalled.", true)
                : new("Install", "goggalaxy://openGameView/" + id, null, "Opens the game's page in GOG Galaxy. Press Install there.", true));
        }
        if (installed)
            actions.Add(StoreLibrary.WindowsUninstall("GOG"));
        actions.Add(new("Find on gog.com", "https://www.gog.com/en/games?query=" + Uri.EscapeDataString(title), null,
            galaxy ? "Searches gog.com for the game, in your browser." : "Searches gog.com for the game, in your browser. Its installer can be downloaded from your account there."));
        return actions;
    }

    public StoreLaunch Launch(string id, string? installFolder)
    {
        if (!IsId(id))
            return new(Name, "goggalaxy://", null, null);
        if (installFolder is null || !OperatingSystem.IsWindows())
            return new(Name, "goggalaxy://openGameView/" + id, null, installFolder);
        // Through Galaxy when it is here, so play time and cloud saves carry on; GOG games also start on their own.
        if (ClientExe() is { } client && !installFolder.Contains('"'))
            return new(Name, client, $"/command=runGame /gameId={id} /path=\"{installFolder}\"", installFolder);
        if (DirectStart(id) is { } direct)
            return new(Name, direct.Exe, direct.Arguments, installFolder);
        return new(Name, "goggalaxy://openGameView/" + id, null, installFolder);
    }

    /// <summary>A game's details and pictures from GOG's public catalogue. Null when GOG doesn't know the id.</summary>
    public static async Task<GogDetails?> DetailsAsync(HttpClient http, string id, CancellationToken ct)
    {
        if (!IsId(id))
            return null;
        using var response = await http.GetAsync($"https://api.gog.com/v2/games/{id}?locale=en-US", ct).ConfigureAwait(false);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        try
        {
            return ParseDetails(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static GogDetails? ParseDetails(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            return null;
        static JsonElement Child(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v : default;
        static string? Text(JsonElement e, string name) => Child(e, name) is { ValueKind: JsonValueKind.String } v && v.GetString() is { Length: > 0 } s ? s : null;
        static string? Https(string? url) => url is null ? null
            : url.StartsWith("//", StringComparison.Ordinal) ? "https:" + url
            : url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? url : null;
        var embedded = Child(root, "_embedded");
        var links = Child(root, "_links");
        string? Link(string name) => Https(Text(Child(links, name), "href"));
        static string? Names(JsonElement list, int most) => list.ValueKind == JsonValueKind.Array
            && list.EnumerateArray().Select(i => Text(i, "name")).Where(n => n is not null).Take(most).ToList() is { Count: > 0 } names
            ? string.Join(", ", names) : null;
        int? year = Text(Child(embedded, "product"), "globalReleaseDate") is { } date
            && DateTimeOffset.TryParse(date, CultureInfo.InvariantCulture, DateTimeStyles.None, out var when) && when.Year is > 1970 and < 2200 ? when.Year : null;
        string? shot = null;
        if (Child(embedded, "screenshots") is { ValueKind: JsonValueKind.Array } shots && shots.GetArrayLength() > 0)
            shot = Https(Text(Child(Child(shots[0], "_links"), "self"), "href"))?.Replace("_{formatter}", "_ggvgl_2x", StringComparison.Ordinal);
        var description = Text(root, "overview") ?? Text(root, "description");
        return new GogDetails(description is null ? null : PlainText(description) is { Length: > 0 } plain ? plain : null,
            Names(Child(embedded, "developers"), 2), Text(Child(embedded, "publisher"), "name"), Names(Child(embedded, "tags"), 3), year,
            Link("boxArtImage"), Link("galaxyBackgroundImage") ?? Link("backgroundImage"), shot, Link("store"));
    }
}
