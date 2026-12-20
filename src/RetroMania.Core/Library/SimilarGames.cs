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
/// same number of players. Other copies of the same game (another region, another machine) are never offered.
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
        candidates
            .Where(c => c.Id != game.Id && !string.Equals(c.SortTitle, game.SortTitle, StringComparison.OrdinalIgnoreCase))
            .Select(c => (Candidate: c, Score: Score(game, c)))
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score).ThenBy(x => x.Candidate.SortTitle, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Candidate.Id)
            .DistinctBy(x => x.Candidate.SortTitle, StringComparer.OrdinalIgnoreCase)
            .Take(count)
            .Select(x => x.Candidate.Id)
            .ToList();
}
