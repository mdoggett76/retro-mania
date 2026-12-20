using System.Globalization;
using System.Net;
using System.Text.Json;
using RetroMania.Core.Metadata;

namespace RetroMania.Core.Achievements;

/// <summary>Why RetroAchievements stopped answering: usually a wrong username or key.</summary>
public sealed class RaUnavailableException(string message) : Exception(message);

/// <summary>One achievement, and whether and when the player earned it.</summary>
public sealed record RaAchievement(
    int Id, string Title, string Description, int Points, int TrueRatio, string BadgeName, int DisplayOrder,
    string? Type, string? Author, int NumAwarded, int NumAwardedHardcore, DateTime? Earned, DateTime? EarnedHardcore);

/// <summary>An achievement the player earned, as their history lists it.</summary>
public sealed record RaUnlock(
    DateTime Earned, bool Hardcore, int AchievementId, string Title, string Description, string BadgeName, int Points,
    int GameId, string GameTitle, string? ConsoleName);

/// <summary>A game's page on RetroAchievements, with the player's progress.</summary>
public sealed record RaGameInfo(
    int Id, string Title, string? ConsoleName, string? Developer, string? Publisher, string? Genre, string? Released,
    string? ImageIcon, string? ImageTitle, string? ImageIngame, string? ImageBoxArt,
    int Players, int PlayersHardcore, int NumAchievements, int AwardedToUser, int AwardedToUserHardcore,
    string? UserCompletion, string? HighestAwardKind, IReadOnlyList<RaAchievement> Achievements)
{
    public int TotalPoints => Achievements.Sum(a => a.Points);

    public int EarnedPoints => Achievements.Where(a => a.Earned is not null || a.EarnedHardcore is not null).Sum(a => a.Points);

    public string PageUrl => $"https://retroachievements.org/game/{Id}";
}

/// <summary>A game RetroAchievements has a set for, from a system's game list.</summary>
public sealed record RaListedGame(int Id, string Title, int NumAchievements, IReadOnlyList<string> Hashes);

/// <summary>
/// RetroAchievements' Web API (https://api-docs.retroachievements.org), with the user's own username and web API key.
/// System game lists are large and change slowly, so they are kept on disk for a week, as the docs ask.
/// </summary>
public sealed class RaClient(HttpClient http, string cacheFolder)
{
#if DEBUG
    // Lets a developer point the app at a local copy of the API to try the screens without an account.
    private static readonly string Api = Environment.GetEnvironmentVariable("RETROMANIA_RA_API") ?? "https://retroachievements.org/API/";
#else
    private const string Api = "https://retroachievements.org/API/";
#endif
    public const string MediaHost = "https://media.retroachievements.org";
    private static readonly TimeSpan ListLifetime = TimeSpan.FromDays(7);

    private readonly RateGate _gate = new(1, TimeSpan.FromMilliseconds(350));
    private readonly Dictionary<int, IReadOnlyList<RaListedGame>> _lists = [];
    private readonly SemaphoreSlim _listLock = new(1, 1);

    public string CacheFolder => cacheFolder;

    /// <summary>When a system's game list was last downloaded, or null if it never was.</summary>
    public DateTime? ListDate(int consoleId)
    {
        var file = ListFile(consoleId);
        return File.Exists(file) ? File.GetLastWriteTimeUtc(file) : null;
    }

    private string ListFile(int consoleId) => Path.Combine(cacheFolder, $"games-{consoleId.ToString(CultureInfo.InvariantCulture)}.json");

    /// <summary>Checks the username and key. Returns what RetroAchievements says about the account, or why it failed.</summary>
    public async Task<(bool Ok, string Message)> TestAsync(string user, string key, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(user) || string.IsNullOrWhiteSpace(key))
            return (false, "Enter your RetroAchievements username and web API key first.");
        try
        {
            using var doc = await GetAsync("API_GetUserProfile.php", key, ct, ("u", user.Trim())).ConfigureAwait(false);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("User", out _))
                return (false, "RetroAchievements didn't recognise that username.");
            return (true, string.Format(CultureInfo.CurrentCulture, "Signed in as {0}, with {1:N0} points.",
                Text(root, "User") ?? user, Int(root, "TotalPoints")));
        }
        catch (RaUnavailableException e)
        {
            return (false, e.Message);
        }
        catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            return (false, $"RetroAchievements has no user called {user.Trim()}.");
        }
        catch (HttpRequestException e)
        {
            return (false, "Couldn't reach RetroAchievements: " + e.Message);
        }
    }

    /// <summary>Every game with achievements for a system, with the file hashes each accepts.</summary>
    public async Task<IReadOnlyList<RaListedGame>> GameListAsync(int consoleId, string key, CancellationToken ct)
    {
        await _listLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_lists.TryGetValue(consoleId, out var known))
                return known;
            var file = ListFile(consoleId);
            string? json = null;
            if (File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < ListLifetime)
                json = await File.ReadAllTextAsync(file, ct).ConfigureAwait(false);
            if (json is null)
            {
                try
                {
                    json = await GetTextAsync("API_GetGameList.php", key, ct, ("i", consoleId.ToString(CultureInfo.InvariantCulture)), ("f", "1"), ("h", "1")).ConfigureAwait(false);
                    Directory.CreateDirectory(cacheFolder);
                    await File.WriteAllTextAsync(file, json, ct).ConfigureAwait(false);
                }
                catch (HttpRequestException) when (File.Exists(file))
                {
                    // Offline: an old list is better than none.
                    json = await File.ReadAllTextAsync(file, ct).ConfigureAwait(false);
                }
            }
            using var doc = JsonDocument.Parse(json);
            var list = ParseGameList(doc.RootElement);
            _lists[consoleId] = list;
            return list;
        }
        finally
        {
            _listLock.Release();
        }
    }

    internal static IReadOnlyList<RaListedGame> ParseGameList(JsonElement root)
    {
        var games = new List<RaListedGame>();
        if (root.ValueKind != JsonValueKind.Array)
            return games;
        foreach (var g in root.EnumerateArray())
        {
            var hashes = g.TryGetProperty("Hashes", out var h) && h.ValueKind == JsonValueKind.Array
                ? h.EnumerateArray().Select(x => x.GetString()?.ToLowerInvariant()).OfType<string>().ToList()
                : [];
            games.Add(new RaListedGame(Int(g, "ID"), Text(g, "Title") ?? "", Int(g, "NumAchievements"), hashes));
        }
        return games;
    }

    /// <summary>A game's details, its achievements, and how far the user has got.</summary>
    public async Task<RaGameInfo?> GameAsync(int gameId, string user, string key, CancellationToken ct)
    {
        using var doc = await GetAsync("API_GetGameInfoAndUserProgress.php", key, ct,
            ("g", gameId.ToString(CultureInfo.InvariantCulture)), ("u", user.Trim())).ConfigureAwait(false);
        return ParseGame(doc.RootElement, gameId);
    }

    /// <summary>The achievements the player earned between two moments (UTC), oldest first.</summary>
    public async Task<IReadOnlyList<RaUnlock>> EarnedBetweenAsync(string user, string key, DateTime fromUtc, DateTime toUtc, CancellationToken ct)
    {
        static string Epoch(DateTime utc) =>
            Math.Max(0, new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeSeconds()).ToString(CultureInfo.InvariantCulture);
        using var doc = await GetAsync("API_GetAchievementsEarnedBetween.php", key, ct,
            ("u", user.Trim()), ("f", Epoch(fromUtc)), ("t", Epoch(toUtc))).ConfigureAwait(false);
        return ParseUnlocks(doc.RootElement);
    }

    internal static IReadOnlyList<RaUnlock> ParseUnlocks(JsonElement list)
    {
        var unlocks = new List<RaUnlock>();
        if (list.ValueKind != JsonValueKind.Array)
            return unlocks;
        foreach (var a in list.EnumerateArray())
        {
            if (a.ValueKind != JsonValueKind.Object || Date(a, "Date") is not { } earned)
                continue;
            var hardcore = a.TryGetProperty("HardcoreMode", out var h) && (h.ValueKind == JsonValueKind.True || Int(a, "HardcoreMode") == 1);
            unlocks.Add(new RaUnlock(earned, hardcore, Int(a, "AchievementID"), Text(a, "Title") ?? "", Text(a, "Description") ?? "",
                Text(a, "BadgeName") ?? "", Int(a, "Points"), Int(a, "GameID"), Text(a, "GameTitle") ?? "", Text(a, "ConsoleName")));
        }
        // An achievement earned in both modes is listed twice: the hardcore one is kept.
        return unlocks.GroupBy(u => u.AchievementId)
            .Select(g => g.OrderByDescending(u => u.Hardcore).ThenBy(u => u.Earned).First())
            .OrderBy(u => u.Earned).ToList();
    }

    internal static RaGameInfo? ParseGame(JsonElement g, int gameId)
    {
        if (g.ValueKind != JsonValueKind.Object || Text(g, "Title") is not { } title)
            return null;
        var achievements = new List<RaAchievement>();
        if (g.TryGetProperty("Achievements", out var list) && list.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in list.EnumerateObject())
            {
                var a = p.Value;
                achievements.Add(new RaAchievement(Int(a, "ID"), Text(a, "Title") ?? "", Text(a, "Description") ?? "", Int(a, "Points"),
                    Int(a, "TrueRatio"), Text(a, "BadgeName") ?? "", Int(a, "DisplayOrder"), Text(a, "type"), Text(a, "Author"),
                    Int(a, "NumAwarded"), Int(a, "NumAwardedHardcore"), Date(a, "DateEarned"), Date(a, "DateEarnedHardcore")));
            }
        }
        achievements.Sort((x, y) => x.DisplayOrder != y.DisplayOrder ? x.DisplayOrder.CompareTo(y.DisplayOrder) : x.Id.CompareTo(y.Id));
        var players = Int(g, "NumDistinctPlayers");
        if (players == 0)
            players = Int(g, "NumDistinctPlayersCasual") + Int(g, "NumDistinctPlayersHardcore");
        return new RaGameInfo(Int(g, "ID") is > 0 and var id ? id : gameId, title, Text(g, "ConsoleName"),
            Text(g, "Developer"), Text(g, "Publisher"), Text(g, "Genre"), Text(g, "Released"),
            Text(g, "ImageIcon"), Text(g, "ImageTitle"), Text(g, "ImageIngame"), Text(g, "ImageBoxArt"),
            players, Int(g, "NumDistinctPlayersHardcore"), Math.Max(Int(g, "NumAchievements"), achievements.Count),
            Int(g, "NumAwardedToUser"), Int(g, "NumAwardedToUserHardcore"), Text(g, "UserCompletion"), Text(g, "HighestAwardKind"),
            achievements);
    }

    /// <summary>A picture from RetroAchievements: a game image path such as /Images/012345.png, or a badge.</summary>
    public static string ImageUrl(string path) => MediaHost + (path.StartsWith('/') ? path : "/" + path);

    public static string BadgeUrl(string badge, bool earned) => $"{MediaHost}/Badge/{badge}{(earned ? "" : "_lock")}.png";

    /// <summary>Downloads a picture once and keeps it on disk. Returns the file, or null if it couldn't be fetched.</summary>
    public async Task<string?> CachedImageAsync(string url, CancellationToken ct)
    {
        var name = new Uri(url).AbsolutePath.Trim('/').Replace('/', '_');
        var file = Path.Combine(cacheFolder, "images", name);
        if (File.Exists(file))
            return file;
        try
        {
            using var response = await http.GetAsync(url, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return null;
            var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var temp = file + ".part";
            await File.WriteAllBytesAsync(temp, bytes, ct).ConfigureAwait(false);
            File.Move(temp, file, true);
            return file;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            return null;
        }
    }

    private async Task<JsonDocument> GetAsync(string endpoint, string key, CancellationToken ct, params (string Name, string Value)[] query)
    {
        var text = await GetTextAsync(endpoint, key, ct, query).ConfigureAwait(false);
        try
        {
            return JsonDocument.Parse(text);
        }
        catch (JsonException)
        {
            throw new RaUnavailableException("RetroAchievements' answer wasn't understood.");
        }
    }

    private Task<string> GetTextAsync(string endpoint, string key, CancellationToken ct, params (string Name, string Value)[] query) => _gate.RunAsync(async token =>
    {
        var url = Api + endpoint + "?" + string.Join('&', query.Append(("y", key.Trim())).Select(q => q.Item1 + "=" + Uri.EscapeDataString(q.Item2)));
        using var response = await http.GetAsync(url, token).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new RaUnavailableException("RetroAchievements refused the username or web API key. Check them in Settings > RetroAchievements.");
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
            throw new RaUnavailableException("RetroAchievements is busy. Try again in a minute.");
        if ((int)response.StatusCode >= 500)
            throw new HttpRequestException($"RetroAchievements isn't answering ({(int)response.StatusCode}).", null, response.StatusCode);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
    }, ct);

    // The API sometimes writes numbers as strings, so both are read.
    internal static int Int(JsonElement e, string name) =>
        !e.TryGetProperty(name, out var v) ? 0
        : v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n
        : v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) ? s
        : 0;

    internal static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s.Trim() : null;

    private static DateTime? Date(JsonElement e, string name) =>
        Text(e, name) is { } s && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d) ? d : null;
}
