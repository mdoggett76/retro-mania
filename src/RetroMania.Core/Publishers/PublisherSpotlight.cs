using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using RetroMania.Core.Data;
using RetroMania.Core.Metadata;
using RetroMania.Core.Platforms;

namespace RetroMania.Core.Publishers;

/// <summary>What one magazine gave a game when it came out: "Crash", "92%".</summary>
public sealed record PublisherReview(
    [property: JsonPropertyName("by")] string By,
    [property: JsonPropertyName("score")] string Score);

/// <summary>One of a publisher's best-known games, with the scores it was given at the time.</summary>
public sealed record PublisherGame(
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("year")] int? Year,
    [property: JsonPropertyName("wikipedia")] string Wikipedia,
    [property: JsonPropertyName("reviews")] IReadOnlyList<PublisherReview> Reviews);

/// <summary>A famous publisher or studio: who they were, and the games they are remembered for.</summary>
public sealed record Publisher(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("aliases")] IReadOnlyList<string> Aliases,
    [property: JsonPropertyName("founded")] int Founded,
    [property: JsonPropertyName("country")] string Country,
    [property: JsonPropertyName("bio")] string Bio,
    [property: JsonPropertyName("wikipedia")] string Wikipedia,
    [property: JsonPropertyName("games")] IReadOnlyList<PublisherGame> Games)
{
    /// <summary>The logo's file name on Wikimedia Commons or English Wikipedia; null when neither has one.</summary>
    [JsonPropertyName("logo")]
    public string? Logo { get; init; }

    /// <summary>"commons" or "en": which of the two keeps the logo.</summary>
    [JsonPropertyName("logoSite")]
    public string? LogoSite { get; init; }
}

/// <summary>
/// Publisher Spotlight's list. The publishers, their bios and their games are chosen by hand; each game's year and
/// review scores are facts gathered once from its Wikipedia article by build/make-publishers.py and shipped with
/// the app, so the list needs no internet.
/// </summary>
public static class PublisherCatalog
{
    private sealed record File([property: JsonPropertyName("publishers")] IReadOnlyList<Publisher> Publishers);

    private static readonly Lazy<IReadOnlyList<Publisher>> Loaded = new(() =>
    {
        using var stream = typeof(PublisherCatalog).Assembly.GetManifestResourceStream("RetroMania.Core.Publishers.publishers.json")
            ?? throw new InvalidOperationException("The publisher list is missing from the build.");
        return JsonSerializer.Deserialize<File>(stream)?.Publishers ?? [];
    });

    public static IReadOnlyList<Publisher> All => Loaded.Value;

    public static Publisher? Find(string id) => All.FirstOrDefault(p => p.Id == id);
}

/// <summary>One of a publisher's games with the copies of it in the library: none when it has not been imported.</summary>
public sealed record SpotlightGame(PublisherGame Game, IReadOnlyList<GameRecord> Copies)
{
    public bool InLibrary => Copies.Count > 0;
}

/// <summary>A publisher as the library sees it: its famous games with the copies owned, and other games of theirs.</summary>
public sealed record Spotlight(Publisher Publisher, IReadOnlyList<SpotlightGame> Games, IReadOnlyList<GameRecord> More)
{
    public int Owned => Games.Count(g => g.InLibrary);
}

/// <summary>Matches the spotlight's games to the games in the library.</summary>
public static class PublisherLibrary
{
    /// <summary>The games that can be played: on a machine or in a store, not magazines, books or music.</summary>
    public static IReadOnlyList<GameRecord> Playable(LibraryDatabase db) =>
        [.. db.QueryGames(new GameQuery(Limit: 1_000_000)).Where(g => PlatformCatalog.Find(g.PlatformId) is { IsReading: false })];

    /// <summary>The library's games by loose title, for <see cref="For"/>: built once and used for every publisher.</summary>
    public static ILookup<string, GameRecord> ByTitle(IEnumerable<GameRecord> games) =>
        games.SelectMany(g => Keys(g.Title).Select(k => (Key: k, Game: g))).ToLookup(p => p.Key, p => p.Game, StringComparer.Ordinal);

    private static string Key(string title) => TitleMatch.Key(title, numerals: true);

    /// <summary>A title's whole key, and the key of the part before a subtitle ("Xenon 2" for "Xenon 2: Megablast").</summary>
    private static IEnumerable<string> Keys(string title)
    {
        var whole = Key(title);
        if (whole.Length > 0)
            yield return whole;
        var cut = title.IndexOf(": ", StringComparison.Ordinal);
        if (cut < 0)
            cut = title.IndexOf(" - ", StringComparison.Ordinal);
        if (cut > 0 && Key(title[..cut]) is { Length: >= 5 } main && main != whole)
            yield return "~" + main;
    }

    public static Spotlight For(Publisher publisher, ILookup<string, GameRecord> byTitle, IEnumerable<GameRecord> all)
    {
        var whole = publisher.Games.Select(g => Key(g.Title)).ToHashSet(StringComparer.Ordinal);
        var games = new List<SpotlightGame>();
        var taken = new HashSet<long>();
        foreach (var game in publisher.Games)
        {
            var key = Key(game.Title);
            var copies = new List<GameRecord>(byTitle[key]);
            // "Street Fighter II: The World Warrior" is in most libraries as "Street Fighter II", and the other way
            // round; not when the short name is another game on the list ("Populous" and "Populous: The Beginning").
            foreach (var k in Keys(game.Title).Where(k => k[0] == '~' && !whole.Contains(k[1..])))
                copies.AddRange(byTitle[k[1..]]);
            if (!whole.Any(w => w != key && key.StartsWith(w, StringComparison.Ordinal)))
                copies.AddRange(byTitle["~" + key]);
            var mine = copies.DistinctBy(c => c.Id)
                .OrderByDescending(c => c.PlayCount).ThenByDescending(c => c.Rating ?? 0).ThenBy(c => c.PlatformId, StringComparer.Ordinal).ToList();
            foreach (var c in mine)
                taken.Add(c.Id);
            games.Add(new SpotlightGame(game, mine));
        }

        var names = publisher.Aliases.Append(publisher.Name).Select(Company).Where(n => n.Length > 1).ToHashSet(StringComparer.Ordinal);
        var more = all.Where(g => !taken.Contains(g.Id) && (Is(g.Publisher, names) || Is(g.Developer, names)))
            .GroupBy(g => Key(g.Title)).Select(group => group.OrderByDescending(g => g.PlayCount).ThenByDescending(g => g.Rating ?? 0).First())
            .OrderByDescending(g => g.Rating ?? 0).ThenBy(g => g.SortTitle, StringComparer.OrdinalIgnoreCase)
            .Take(24).ToList();
        return new Spotlight(publisher, games, more);
    }

    private static bool Is(string? credit, HashSet<string> names) =>
        !string.IsNullOrWhiteSpace(credit) && credit.Split(['/', ',', ';', '|'], StringSplitOptions.RemoveEmptyEntries).Any(part => names.Contains(Company(part)));

    private static readonly string[] Endings = ["ltd", "limited", "inc", "co", "corp", "corporation", "software", "entertainment", "games", "interactive", "the", "llc", "plc"];

    /// <summary>A company's name without the "Ltd" and "Inc." that the games databases add or leave off.</summary>
    internal static string Company(string name)
    {
        var words = new string(name.ToLowerInvariant().Select(ch => char.IsLetterOrDigit(ch) ? ch : ' ').ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        while (words.Count > 1 && Endings.Contains(words[^1]))
            words.RemoveAt(words.Count - 1);
        if (words.Count > 1 && words[0] == "the")
            words.RemoveAt(0);
        return string.Concat(words);
    }
}

/// <summary>
/// Publishers' logos, downloaded once each from Wikimedia Commons or English Wikipedia and kept in the library.
/// A publisher with no logo there, or a PC that is offline, shows the name alone.
/// </summary>
public sealed class PublisherLogos(HttpClient http, string cacheFolder)
{
    private readonly ConcurrentDictionary<string, Lazy<Task<bool>>> _fetching = new();

    public string PathOf(Publisher publisher) => Path.Combine(cacheFolder, publisher.Id + ".png");

    /// <summary>True when the logo is on disk, after fetching it if need be.</summary>
    public Task<bool> EnsureAsync(Publisher publisher, CancellationToken ct = default)
    {
        if (System.IO.File.Exists(PathOf(publisher)))
            return Task.FromResult(true);
        if (publisher.Logo is null)
            return Task.FromResult(false);
        var task = _fetching.GetOrAdd(publisher.Id, _ => new Lazy<Task<bool>>(() => FetchAsync(publisher, ct))).Value;
        _ = task.ContinueWith(t => { if (!t.IsCompletedSuccessfully || !t.Result) _fetching.TryRemove(publisher.Id, out _); }, TaskScheduler.Default);
        return task;
    }

    private async Task<bool> FetchAsync(Publisher publisher, CancellationToken ct)
    {
        try
        {
            Directory.CreateDirectory(cacheFolder);
            var site = publisher.LogoSite == "en" ? "en.wikipedia.org" : "commons.wikimedia.org";
            var query = $"https://{site}/w/api.php?action=query&format=json&formatversion=2&prop=imageinfo&iiprop=url&iiurlwidth=320&titles="
                + Uri.EscapeDataString("File:" + publisher.Logo);
            using var doc = JsonDocument.Parse(await http.GetStringAsync(query, ct).ConfigureAwait(false));
            var info = doc.RootElement.GetProperty("query").GetProperty("pages")[0].GetProperty("imageinfo")[0];
            var url = (info.TryGetProperty("thumburl", out var thumb) ? thumb.GetString() : null) ?? info.GetProperty("url").GetString()!;
            // Wikimedia serves originals from one host and scaled pictures from another.
            if (!Uri.TryCreate(url, UriKind.Absolute, out var address) || address.Scheme != Uri.UriSchemeHttps
                || address.Host is not ("upload.wikimedia.org" or "thumb.wikimedia.org"))
                return false;
            var bytes = await http.GetByteArrayAsync(url, ct).ConfigureAwait(false);
            var path = PathOf(publisher);
            await System.IO.File.WriteAllBytesAsync(path + ".part", bytes, ct).ConfigureAwait(false);
            System.IO.File.Move(path + ".part", path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or KeyNotFoundException
                                       or InvalidOperationException or IndexOutOfRangeException or TaskCanceledException)
        {
            return false; // offline: tried again next time
        }
    }
}
