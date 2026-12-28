using RetroMania.Core.Data;

namespace RetroMania.Core.Library;

/// <summary>What is needed of a game to judge how alike it is to another.</summary>
public sealed class SimilarCandidate
{
    public long Id { get; set; }
    public string PlatformId { get; set; } = "";
    public string SortTitle { get; set; } = "";
    public string? Genre { get; set; }
    public string? Series { get; set; }
    public int? Year { get; set; }
    public int? Players { get; set; }
    public int? Rating { get; set; }
    public string? Developer { get; set; }
    public bool HasBox { get; set; }
}

/// <summary>
/// Picks the games in the library most like a given one. A game in the same series counts for most, then
/// shared genres, then the smaller things: the same machine, the same maker, made around the same time, the
/// same number of players. Among the closest of those, the ones whose descriptions talk about the same things
/// move up: two platform games that both mention "jetpack" and "aliens" are more alike than two that share
/// only the genre. Other copies of the same game (another region, another machine) are never offered.
/// </summary>
public static class SimilarGames
{
    public const int Shown = 3;

    /// <summary>How alike a candidate is to the game: 0 when they share neither a series nor a genre.</summary>
    public static double Score(GameRecord game, SimilarCandidate other)
    {
        var genres = LibraryDatabase.SplitList(game.Genre).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var shared = LibraryDatabase.SplitList(other.Genre).Distinct(StringComparer.OrdinalIgnoreCase).Count(genres.Contains);
        var series = !string.IsNullOrWhiteSpace(game.Series)
            && string.Equals(game.Series.Trim(), other.Series?.Trim(), StringComparison.OrdinalIgnoreCase);
        if (!series && shared == 0)
            return 0;

        double score = (series ? 50 : 0) + Math.Min(shared, 3) * 10;
        // Every genre the same is a closer match than one of several.
        if (shared > 0 && shared == genres.Count)
            score += 5;
        if (other.PlatformId == game.PlatformId)
            score += 6;
        if (!string.IsNullOrWhiteSpace(game.Developer) && string.Equals(game.Developer.Trim(), other.Developer?.Trim(), StringComparison.OrdinalIgnoreCase))
            score += 4;
        if (game.Year is { } year && other.Year is { } otherYear)
            score += Math.Abs(year - otherYear) switch { <= 2 => 5, <= 5 => 3, _ => 0 };
        if (game.Players is > 0 && game.Players == other.Players)
            score += 2;
        // A game with a picture makes the better suggestion, and a well thought of one breaks a tie.
        if (other.HasBox)
            score += 3;
        return score + (other.Rating ?? 0) / 100.0;
    }

    /// <summary>The ids of the most alike games, best first, each game offered once however many copies the library has.</summary>
    public static IReadOnlyList<long> Pick(GameRecord game, IEnumerable<SimilarCandidate> candidates, int count = Shown) =>
        Shortlist(game, candidates, count).Select(x => x.Id).ToList();

    /// <summary>How many of the closest games have their descriptions compared.</summary>
    public const int Shortlisted = 40;

    /// <summary>The most a description can add: as much as two shared genres, and less than a shared series.</summary>
    public const double TextBonus = 20;

    /// <summary>The most alike games with how alike each is, best first, each game once.</summary>
    public static IReadOnlyList<(long Id, double Score)> Shortlist(GameRecord game, IEnumerable<SimilarCandidate> candidates, int count) =>
        candidates
            .Where(c => c.Id != game.Id && !string.Equals(c.SortTitle, game.SortTitle, StringComparison.OrdinalIgnoreCase))
            .Select(c => (Candidate: c, Score: Score(game, c)))
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score).ThenBy(x => x.Candidate.SortTitle, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Candidate.Id)
            .DistinctBy(x => x.Candidate.SortTitle, StringComparer.OrdinalIgnoreCase)
            .Take(count)
            .Select(x => (x.Candidate.Id, x.Score))
            .ToList();

    private static readonly HashSet<string> Common = new(StringComparer.Ordinal)
    {
        "game", "games", "player", "players", "play", "plays", "playing", "level", "levels", "with", "that", "this", "from", "their", "they",
        "which", "must", "have", "into", "through", "your", "each", "there", "will", "also", "where", "while", "over", "more", "than", "other",
        "been", "were", "when", "them", "then", "some", "such", "only", "many", "most", "first", "released", "version", "versions", "developed",
        "published", "features", "feature", "based", "series", "title", "screen", "mode", "modes", "time", "after", "before", "about", "three",
        "four", "five", "different", "various", "several", "including", "takes", "take", "make", "made", "like", "well", "back", "takes",
    };

    /// <summary>The words of a description that say what a game is about: four letters or more, the everyday ones left out.</summary>
    public static HashSet<string> Words(string? text)
    {
        var words = new HashSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(text))
            return words;
        foreach (var raw in text.ToLowerInvariant().Split([' ', '\n', '\r', '\t', '.', ',', ';', ':', '!', '?', '(', ')', '"', '\'', '/', '-', '\u2019', '\u2014'],
                     StringSplitOptions.RemoveEmptyEntries))
        {
            // A plural counts as its singular, so "aliens" meets "alien".
            var word = raw.Length > 4 && raw.EndsWith('s') && !raw.EndsWith("ss", StringComparison.Ordinal) ? raw[..^1] : raw;
            if (word.Length >= 4 && word.All(char.IsLetter) && !Common.Contains(word) && !Common.Contains(raw))
                words.Add(word);
        }
        return words;
    }

    /// <summary>
    /// Orders a shortlist again with the descriptions taken into account. A word both descriptions use counts for
    /// more the fewer of the shortlisted games use it. Without a description to compare, the order stays as it was.
    /// </summary>
    public static IReadOnlyList<long> PickByText(GameRecord game, IReadOnlyList<(long Id, double Score)> shortlist,
        IReadOnlyDictionary<long, string?> descriptions, int count = Shown)
    {
        var mine = Words(game.Description);
        if (mine.Count == 0 || shortlist.Count == 0)
            return shortlist.Take(count).Select(x => x.Id).ToList();
        var shared = shortlist.ToDictionary(x => x.Id, x => Words(descriptions.GetValueOrDefault(x.Id)).Where(mine.Contains).ToList());
        var uses = shared.Values.SelectMany(w => w).GroupBy(w => w, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        var text = shared.ToDictionary(x => x.Key, x => x.Value.Sum(w => Math.Log(1 + (double)shortlist.Count / uses[w])));
        var most = text.Values.Max();
        if (most <= 0)
            return shortlist.Take(count).Select(x => x.Id).ToList();
        // OrderByDescending keeps the earlier order for games that tie.
        return shortlist.OrderByDescending(x => x.Score + TextBonus * text[x.Id] / most).Take(count).Select(x => x.Id).ToList();
    }
}
