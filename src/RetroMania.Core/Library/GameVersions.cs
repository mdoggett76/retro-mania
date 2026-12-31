using System.Collections.Concurrent;
using RetroMania.Core.Data;
using RetroMania.Core.Metadata;
using RetroMania.Core.Platforms;

namespace RetroMania.Core.Library;

/// <summary>
/// The copies of one game in a list of games: the same name on several machines, or more than once on one
/// machine (other regions, or the same game from Amiga Forever and from an ordinary import). The game lists
/// show such a game once, with a way to change which version is on show.
/// </summary>
public static class GameVersions
{
    private static readonly ConcurrentDictionary<string, string> Keys = new(StringComparer.Ordinal);

    /// <summary>The loose name two versions of a game share, or null for something that is never joined (magazines, books, music, videos).</summary>
    public static string? KeyOf(GameRecord game)
    {
        if (PlatformCatalog.Find(game.PlatformId) is { IsReading: true })
            return null;
        var key = Keys.GetOrAdd(game.Title, static t => TitleMatch.Key(t, numerals: true));
        return key.Length < 2 ? null : key;
    }

    /// <summary>
    /// Joins the versions of each game. The groups keep the order the games came in, by each game's first
    /// version; inside a group the version played most recently comes first, then one that is on this PC.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<GameRecord>> Group(IReadOnlyList<GameRecord> games)
    {
        var groups = new List<List<GameRecord>>(games.Count);
        var byKey = new Dictionary<string, List<GameRecord>>(StringComparer.Ordinal);
        foreach (var game in games)
        {
            if (KeyOf(game) is not { } key)
            {
                groups.Add([game]);
            }
            else if (byKey.TryGetValue(key, out var group))
            {
                group.Add(game);
            }
            else
            {
                group = [game];
                byKey[key] = group;
                groups.Add(group);
            }
        }
        foreach (var group in groups)
        {
            if (group.Count < 2)
                continue;
            // A stable sort: versions that tie keep the order they came in.
            var ordered = group
                .OrderBy(g => g.LastPlayed is null ? 1 : 0)
                .ThenByDescending(g => g.LastPlayed ?? "", StringComparer.Ordinal)
                .ThenBy(g => g.Tags == Stores.StoreLibrary.NotInstalled ? 1 : 0)
                .ToList();
            group.Clear();
            group.AddRange(ordered);
        }
        return groups;
    }

    /// <summary>
    /// What to call each version where the user picks one: its machine, then its region, where it came from
    /// and its tags, and the file's name for versions that would otherwise read the same.
    /// </summary>
    public static IReadOnlyList<string> Labels(IReadOnlyList<(GameRecord Game, string? FirstFile)> versions)
    {
        var labels = versions.Select(v =>
        {
            var parts = new List<string> { PlatformCatalog.Find(v.Game.PlatformId)?.Name ?? v.Game.PlatformId };
            if (!string.IsNullOrWhiteSpace(v.Game.Region))
                parts.Add(v.Game.Region!);
            if (v.Game.Chipset is { } chipset)
                parts.Add(AmigaChipset.Label(chipset));
            var source = Duplicates.SourceOf(new DuplicateCandidate(v.Game, v.FirstFile));
            if (source != Duplicates.OrdinarySource)
                parts.Add(source);
            // A tag that only repeats what is already said, or is a dump mark such as "!", adds nothing.
            if (!string.IsNullOrWhiteSpace(v.Game.Tags) && v.Game.Tags!.Any(char.IsLetterOrDigit)
                && !parts.Contains(v.Game.Tags!, StringComparer.OrdinalIgnoreCase))
                parts.Add(v.Game.Tags!);
            return string.Join(" \u00B7 ", parts);
        }).ToList();
        var repeated = labels.GroupBy(l => l, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < labels.Count; i++)
            if (repeated.Contains(labels[i]) && versions[i].FirstFile is { Length: > 0 } file)
                labels[i] += " \u00B7 " + Path.GetFileName(file);
        return labels;
    }
}
