using RetroMania.Core.Data;

namespace RetroMania.Core.Lists;

/// <summary>Cuts a list to the number of games the user asked to see.</summary>
public static class ListCut
{
    /// <summary>
    /// Keeps <paramref name="most"/> games (each with all its versions) in the order they came in. A list that asks
    /// for a rating is a "best of": its best-rated games are the ones kept, so a top game is never cut for coming
    /// late in the alphabet. Any other list keeps the first so many. Zero keeps them all.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<GameRecord>> Take(IReadOnlyList<IReadOnlyList<GameRecord>> games, int most, bool bestRated)
    {
        if (most <= 0 || games.Count <= most)
            return games;
        if (!bestRated)
            return [.. games.Take(most)];
        var kept = games.Select((versions, at) => (versions, at))
            .OrderByDescending(g => g.versions.Max(v => v.Rating ?? 0))
            .ThenBy(g => g.at)
            .Take(most)
            .Select(g => g.at)
            .ToHashSet();
        return [.. games.Where((_, at) => kept.Contains(at))];
    }
}
