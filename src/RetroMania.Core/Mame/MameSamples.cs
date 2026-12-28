using System.IO.Compression;

namespace RetroMania.Core.Mame;

/// <summary>
/// A set of sound samples some games need and the MAME folder doesn't have, or has only part of. MAME looks
/// for it at <c>samples\Set.zip</c> (or a folder of that name) and plays the game without those sounds when
/// it isn't there.
/// </summary>
public sealed record MissingSamples(string Set, IReadOnlyList<string> Games, IReadOnlyList<string> Files, bool Partial)
{
    public string FileName => Set + ".zip";

    /// <summary>The games that use the set, in a few words: "Donkey Kong and 3 more".</summary>
    public string Title => Games.Count switch
    {
        0 => "",
        1 => Games[0],
        _ => $"{Games[0]} and {Games.Count - 1:N0} more",
    };
}

public sealed record SamplesAddResult(int Added, IReadOnlyList<string> Incomplete, int StillMissing);

/// <summary>
/// Helps with missing sound samples without downloading anything: lists which sample sets the games in the
/// library need, and takes them from a folder the user already has, checking each has the sounds MAME names.
/// </summary>
public static class MameSamples
{
    private static readonly string[] Kinds = [".wav", ".flac"];

    /// <summary>The folders MAME looks in for samples: mame.ini's samplepath, or "samples" in the MAME folder.</summary>
    public static IReadOnlyList<string> Folders(string mameFolder)
    {
        var paths = "samples";
        try
        {
            var ini = Path.Combine(mameFolder, "mame.ini");
            if (File.Exists(ini))
            {
                foreach (var line in File.ReadLines(ini))
                {
                    var parts = line.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length == 2 && parts[0] == "samplepath")
                        paths = parts[1].Trim().Trim('"');
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return [.. paths.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => Path.GetFullPath(Path.Combine(mameFolder, p)))];
    }

    /// <summary>The sounds a zip or folder of samples holds, by name without the ending. Null when it can't be read.</summary>
    private static HashSet<string>? Held(string path)
    {
        try
        {
            IEnumerable<string> names;
            if (Directory.Exists(path))
            {
                names = Directory.EnumerateFiles(path).Select(Path.GetFileName)!;
            }
            else if (File.Exists(path))
            {
                using var zip = ZipFile.OpenRead(path);
                names = zip.Entries.Select(e => e.Name).ToList();
            }
            else
            {
                return null;
            }
            return names.Where(n => Kinds.Contains(Path.GetExtension(n), StringComparer.OrdinalIgnoreCase))
                .Select(n => Path.GetFileNameWithoutExtension(n)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>The sample sets these machines need that the sample folders lack or hold only part of, each set once.</summary>
    public static List<MissingSamples> Missing(IEnumerable<MameMachine> machines, IReadOnlyList<string> sampleFolders)
    {
        var sets = new Dictionary<string, (List<string> Games, HashSet<string> Files)>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in machines.Where(m => m.Samples.Count > 0))
        {
            var set = m.SampleOf ?? m.Name;
            if (!sets.TryGetValue(set, out var entry))
                sets[set] = entry = ([], new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            entry.Games.Add(m.Description);
            entry.Files.UnionWith(m.Samples);
        }
        var result = new List<MissingSamples>();
        foreach (var (set, (games, files)) in sets)
        {
            var held = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var any = false;
            foreach (var folder in sampleFolders)
            {
                foreach (var path in new[] { Path.Combine(folder, set), Path.Combine(folder, set + ".zip") })
                {
                    if (Held(path) is { } found)
                    {
                        any = true;
                        held.UnionWith(found);
                    }
                }
            }
            var lacking = files.Where(f => !held.Contains(f)).Order(StringComparer.OrdinalIgnoreCase).ToList();
            if (lacking.Count > 0)
                result.Add(new MissingSamples(set, [.. games.Order(StringComparer.OrdinalIgnoreCase)], lacking, any));
        }
        result.Sort((a, b) => string.Compare(a.Set, b.Set, StringComparison.OrdinalIgnoreCase));
        return result;
    }

    /// <summary>The list as text, one set a line: <c>dkong.zip</c>, a tab, the games, and for a part-set the sounds it lacks.</summary>
    public static string ListText(IEnumerable<MissingSamples> missing) =>
        string.Join(Environment.NewLine, missing.Select(s => s.FileName + "\t" + string.Join(", ", s.Games)
            + (s.Partial ? "\t(has the set, but without: " + string.Join(", ", s.Files) + ")" : "")));

    /// <summary>
    /// Copies the missing sample sets that are somewhere under <paramref name="source"/> into
    /// <paramref name="target"/>. A zip is taken only when it is named after the set and holds every sound
    /// that is lacking, so a ROM set of the same name is never mistaken for it. The source isn't changed,
    /// and a file already in the target is never overwritten.
    /// </summary>
    public static SamplesAddResult AddFrom(string source, IReadOnlyList<MissingSamples> missing, string target, CancellationToken ct)
    {
        var wanted = missing.ToDictionary(s => s.FileName, StringComparer.OrdinalIgnoreCase);
        var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var incomplete = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        foreach (var file in Directory.EnumerateFiles(source, "*.zip", options))
        {
            ct.ThrowIfCancellationRequested();
            if (!wanted.TryGetValue(Path.GetFileName(file), out var set) || done.Contains(set.Set))
                continue;
            if (Held(file) is not { } held || held.Count == 0)
                continue;
            if (set.Files.Any(f => !held.Contains(f)))
            {
                incomplete.Add(set.FileName);
                continue;
            }
            var to = Path.Combine(target, set.FileName);
            if (File.Exists(to))
                continue;
            Directory.CreateDirectory(target);
            File.Copy(file, to + ".part", overwrite: true);
            File.Move(to + ".part", to);
            done.Add(set.Set);
            incomplete.Remove(set.FileName);
        }
        return new SamplesAddResult(done.Count, [.. incomplete.Order(StringComparer.OrdinalIgnoreCase)], missing.Count - done.Count);
    }
}
