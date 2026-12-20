using System.Globalization;
using RetroMania.Core.Data;
using RetroMania.Core.Platforms;

namespace RetroMania.Core.Library;

/// <summary>What is needed of a game to learn from it (when played) or to suggest it (when not).</summary>
public sealed class IdeaCandidate
{
    public long Id { get; set; }
    public string PlatformId { get; set; } = "";
    public string SortTitle { get; set; } = "";
    public string? Genre { get; set; }
    public string? Series { get; set; }
    public int? Year { get; set; }
    public int? Rating { get; set; }
    public string? Developer { get; set; }
    public bool HasBox { get; set; }
    public int PlayCount { get; set; }
    public long PlaySeconds { get; set; }
    public bool IsFavourite { get; set; }
    public string? LastPlayed { get; set; }
}

/// <summary>The games suggested, best first, and in words what the suggestions go by.</summary>
public sealed record GamingIdeasResult(IReadOnlyList<long> Ids, string Basis);

/// <summary>
/// Gaming Ideas: games in the library not played yet that fit how the user plays. The games played (and the
/// favourites) say which genres, machines, series, makers and years are liked, each weighed by how long and
/// how lately it was played; every unplayed game is then scored against that.
/// </summary>
public static class GamingIdeas
{
    public const string CountSetting = "ideas.count";
    public const int DefaultCount = 20;
    public static readonly IReadOnlyList<int> Counts = [5, 10, 20, 30, 50, 100];

    /// <summary>How much a played game says about the user's taste.</summary>
    private static double Weight(IdeaCandidate g, DateTime nowUtc)
    {
        // Long plays count for more, but ten hours is not ten times one hour.
        var weight = Math.Log(1 + g.PlaySeconds / 600.0) + Math.Min(g.PlayCount, 10) * 0.3 + (g.IsFavourite ? 2 : 0);
        if (g.PlayCount > 0 && g.PlaySeconds == 0)
            weight += 0.3;
        if (g.LastPlayed is { } lp && DateTime.TryParse(lp, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var when))
        {
            var days = (nowUtc - when.ToUniversalTime()).TotalDays;
            weight *= days <= 30 ? 1.5 : days <= 180 ? 1.2 : 1;
        }
        return weight;
    }

    private static void Add(Dictionary<string, double> to, string? key, double weight)
    {
        if (string.IsNullOrWhiteSpace(key))
            return;
        key = key.Trim();
        to[key] = to.GetValueOrDefault(key) + weight;
    }

    /// <summary>A key's share of the most liked key: 1 for the favourite, 0 for one never played.</summary>
    private static double Liked(Dictionary<string, double> of, string? key) =>
        of.Count == 0 || string.IsNullOrWhiteSpace(key) ? 0 : of.GetValueOrDefault(key.Trim()) / of.Values.Max();

    private static string Decade(int? year) => year is >= 1970 and <= 2100 ? $"{year / 10 * 10}s" : "";

    public static GamingIdeasResult Pick(IEnumerable<IdeaCandidate> library, int count, DateTime nowUtc, Func<long, bool>? allow = null)
    {
        var games = library.Where(g => PlatformCatalog.Find(g.PlatformId) is not { IsReading: true }).ToList();
        var ignoreCase = StringComparer.OrdinalIgnoreCase;
        var genres = new Dictionary<string, double>(ignoreCase);
        var platforms = new Dictionary<string, double>(ignoreCase);
        var series = new Dictionary<string, double>(ignoreCase);
        var developers = new Dictionary<string, double>(ignoreCase);
        var decades = new Dictionary<string, double>(ignoreCase);
        var known = new HashSet<string>(ignoreCase);
        var played = 0;
        foreach (var g in games.Where(g => g.PlayCount > 0 || g.IsFavourite))
        {
            var weight = Weight(g, nowUtc);
            foreach (var genre in LibraryDatabase.SplitList(g.Genre).Distinct(ignoreCase))
                Add(genres, genre, weight);
            Add(platforms, g.PlatformId, weight);
            Add(series, g.Series, weight);
            Add(developers, g.Developer, weight);
            Add(decades, Decade(g.Year), weight);
            if (g.PlayCount > 0)
            {
                known.Add(g.SortTitle);
                played++;
            }
        }

        double Score(IdeaCandidate g)
        {
            var byGenre = LibraryDatabase.SplitList(g.Genre).Distinct(ignoreCase).Select(x => Liked(genres, x)).OrderByDescending(x => x).ToList();
            var genre = byGenre.Count == 0 ? 0 : byGenre[0] + (byGenre.Count > 1 ? 0.25 * byGenre[1] : 0);
            return 10 * genre + 8 * Liked(series, g.Series) + 4 * Liked(platforms, g.PlatformId) + 3 * Liked(developers, g.Developer)
                + 2 * Liked(decades, Decade(g.Year)) + 2 * (g.Rating ?? 0) / 100.0 + (g.HasBox ? 1 : 0);
        }

        // Not played, not another copy of something played, and each game once however many copies there are.
        var ranked = games
            .Where(g => g.PlayCount == 0 && !known.Contains(g.SortTitle) && (allow is null || allow(g.Id)))
            .Select(g => (Game: g, Score: Score(g)))
            .OrderByDescending(x => x.Score).ThenBy(x => x.Game.SortTitle, ignoreCase).ThenBy(x => x.Game.Id)
            .DistinctBy(x => x.Game.SortTitle, ignoreCase);

        // No more than two from one series, so the list isn't one run of sequels.
        var picked = new List<long>();
        var perSeries = new Dictionary<string, int>(ignoreCase);
        foreach (var (game, _) in ranked)
        {
            if (picked.Count >= count)
                break;
            if (!string.IsNullOrWhiteSpace(game.Series))
            {
                var n = perSeries.GetValueOrDefault(game.Series.Trim());
                if (n >= 2)
                    continue;
                perSeries[game.Series.Trim()] = n + 1;
            }
            picked.Add(game.Id);
        }

        if (genres.Count == 0 && platforms.Count == 0)
            return new GamingIdeasResult(picked, "Nothing has been played yet, so these are the best rated games in your library. Play a few games and the ideas will follow your taste.");
        var topGenres = genres.OrderByDescending(x => x.Value).Take(3).Select(x => x.Key).ToList();
        var topMachines = platforms.OrderByDescending(x => x.Value).Take(3).Select(x => PlatformCatalog.Find(x.Key)?.Name ?? x.Key).ToList();
        var from = played == 0 ? "your favourites" : played == 1 ? "the game you have played" : $"the {played:N0} games you have played";
        var basis = $"Games you haven't played yet, picked from {from}.";
        if (topGenres.Count > 0)
            basis += $" You play mostly {Join(topGenres)} games";
        basis += topGenres.Count > 0 ? $", on {Join(topMachines)}." : $" You play mostly on {Join(topMachines)}.";
        return new GamingIdeasResult(picked, basis);
    }

    private static string Join(IReadOnlyList<string> names) => names.Count switch
    {
        0 => "",
        1 => names[0],
        _ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1],
    };
}
