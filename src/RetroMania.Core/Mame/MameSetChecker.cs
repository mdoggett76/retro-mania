using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Compression;

namespace RetroMania.Core.Mame;

public enum MameSetState
{
    /// <summary>Every ROM and CHD MAME needs is there.</summary>
    Complete,

    /// <summary>The set is there but some files are missing or wrong, so it may not start.</summary>
    Incomplete,

    /// <summary>Not in the collection at all.</summary>
    Missing,
}

public sealed record MameSetResult(string Name, MameSetState State, string? ZipPath, int MissingRoms, int MissingDisks);

/// <summary>
/// Checks MAME sets the way MAME loads them: by CRC, across the set's own zip, its parent (where a
/// merged set keeps its clones), its BIOS and the devices it uses. Works for merged, split and
/// non-merged collections alike, since only the CRCs matter. CHDs are looked for in a folder named
/// after the set or its parent.
/// </summary>
public sealed class MameSetChecker
{
    private readonly IReadOnlyList<string> _romFolders;
    private readonly IReadOnlyDictionary<string, MameMachine> _machines;
    private readonly ConcurrentDictionary<string, HashSet<uint>?> _zipCrcs = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _zips;

    public MameSetChecker(IReadOnlyList<string> romFolders, IReadOnlyDictionary<string, MameMachine> machines)
    {
        _romFolders = romFolders;
        _machines = machines;
        // One directory listing up front is much faster than asking for each file on an external disk.
        _zips = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in romFolders.Where(Directory.Exists))
        {
            foreach (var f in Directory.EnumerateFiles(folder, "*.zip"))
                _zips.Add(Path.GetFileNameWithoutExtension(f));
        }
    }

    /// <summary>Set names that have a zip in any ROM folder.</summary>
    public IReadOnlyCollection<string> ZipNames => _zips;

    public string? ZipPath(string set)
    {
        if (!_zips.Contains(set))
            return null;
        foreach (var folder in _romFolders)
        {
            var p = Path.Combine(folder, set + ".zip");
            if (File.Exists(p))
                return p;
        }
        return null;
    }

    /// <summary>The set's own zip, or for a clone in a merged collection, its parent's.</summary>
    public string? ContainerOf(MameMachine m) =>
        _zips.Contains(m.Name) ? m.Name : m.CloneOf is { } parent && _zips.Contains(parent) ? parent : null;

    public MameSetResult Check(MameMachine m, bool deep = true)
    {
        var container = ContainerOf(m);
        var needsZip = m.Roms.Any(r => !r.NoDump && r.Crc is not null);
        if (container is null && needsZip)
            return new MameSetResult(m.Name, MameSetState.Missing, null, 0, 0);
        var zipPath = container is null ? null : ZipPath(container);
        if (!deep)
            return new MameSetResult(m.Name, MameSetState.Complete, zipPath, 0, 0);

        var chain = SearchChain(m);
        var crcs = new HashSet<uint>();
        foreach (var name in chain)
        {
            if (Crcs(name) is { } set)
                crcs.UnionWith(set);
        }
        var missingRoms = 0;
        foreach (var rom in m.Roms)
        {
            if (rom.NoDump || rom.Crc is null || rom.Size == 0)
                continue;
            if (!uint.TryParse(rom.Crc, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var crc) || !crcs.Contains(crc))
                missingRoms++;
        }
        var missingDisks = m.Disks.Count(d => !d.NoDump && FindChd(m, d) is null);
        var state = missingRoms == 0 && missingDisks == 0 ? MameSetState.Complete : MameSetState.Incomplete;
        return new MameSetResult(m.Name, state, zipPath, missingRoms, missingDisks);
    }

    /// <summary>The set, then its parent and BIOS chain, then the devices it references.</summary>
    private List<string> SearchChain(MameMachine m)
    {
        var chain = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Add(string? name)
        {
            if (name is not null && seen.Add(name))
                chain.Add(name);
        }
        for (var cur = m; cur is not null && chain.Count < 8;)
        {
            Add(cur.Name);
            Add(cur.CloneOf);
            var next = cur.RomOf ?? cur.CloneOf;
            cur = next is not null && !seen.Contains(next + "\u0000") && _machines.TryGetValue(next, out var p) ? p : null;
            if (next is not null)
                seen.Add(next + "\u0000");
        }
        foreach (var d in m.DeviceRefs)
            Add(d);
        return chain;
    }

    private HashSet<uint>? Crcs(string set) => _zipCrcs.GetOrAdd(set, name =>
    {
        if (ZipPath(name) is not { } path)
            return null;
        try
        {
            using var zip = ZipFile.OpenRead(path);
            return zip.Entries.Where(e => e.Length > 0).Select(e => e.Crc32).ToHashSet();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return null;
        }
    });

    /// <summary>Where a CHD is: ROM folder\set\disk.chd, or under the parent's folder.</summary>
    public string? FindChd(MameMachine m, MameDisk disk)
    {
        foreach (var folder in _romFolders)
        {
            foreach (var owner in new[] { m.Name, m.CloneOf, m.RomOf }.OfType<string>().Distinct())
            {
                var p = Path.Combine(folder, owner, disk.Name + ".chd");
                if (File.Exists(p))
                    return p;
            }
        }
        return null;
    }
}
