using RetroMania.Core.Data;
using RetroMania.Core.Platforms;

namespace RetroMania.Core.Library;

/// <summary>A folder of the user's own that games were imported from.</summary>
/// <param name="RootId">The library's record of it.</param>
/// <param name="Path">Where it was last seen, with the drive letter it had then.</param>
/// <param name="Files">How many game files the library has from it.</param>
/// <param name="Connected">Its drive is plugged in.</param>
/// <param name="Machines">The machines its games are for, by name.</param>
public sealed record GameFolder(long RootId, string Path, int Files, bool Connected, string Machines);

/// <summary>What was found where the user says a folder of games now is.</summary>
/// <param name="Folder">The folder that will be used: the one picked, or the folder of the old name inside it.</param>
/// <param name="Found">How many of the folder's game files are there.</param>
/// <param name="Total">How many the library has from the folder.</param>
/// <param name="Problem">Why the folder can't be used, in words for the user; null when it can.</param>
public sealed record MovedCheck(string Folder, int Found, int Total, string? Problem);

/// <summary>
/// Lets a folder of games be moved to another drive or folder without losing anything. The library knows each
/// game by the folder it came from; once the user has copied the folder somewhere else, the library's record of
/// the folder is pointed at the new place, and every game keeps its play history, settings, artwork and info.
/// Nothing is copied or deleted here.
/// </summary>
public static class GameFolders
{
    /// <summary>The user's own game folders that have games in the library. Folders inside the library itself move with it.</summary>
    public static IReadOnlyList<GameFolder> List(LibraryDatabase db)
    {
        var volumes = Volumes.Snapshot();
        var use = db.GetRootUse();
        return db.GetRoots()
            .Where(r => !r.IsManaged && use.ContainsKey(r.Id))
            .Select(r =>
            {
                var drive = volumes.TryGetValue(r.VolumeSerial, out var vol) ? vol.DriveRoot : r.LastDriveRoot;
                var (files, platforms) = use[r.Id];
                var names = platforms.Select(p => PlatformCatalog.Find(p)?.Name ?? p).Order().ToList();
                return new GameFolder(r.Id, System.IO.Path.Combine(drive, r.PathOnVolume), files, volumes.ContainsKey(r.VolumeSerial),
                    names.Count <= 3 ? string.Join(", ", names) : $"{string.Join(", ", names.Take(3))} and {names.Count - 3} more");
            })
            .OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Looks in <paramref name="picked"/> for the games of a folder. The user may pick the folder itself or the one
    /// it was copied into, so a folder of the old name inside the picked one is looked in too.
    /// </summary>
    public static MovedCheck Check(LibraryDatabase db, long rootId, string picked)
    {
        var root = db.GetRoots().FirstOrDefault(r => r.Id == rootId);
        var files = db.GetRootFiles(rootId);
        if (root is null || files.Count == 0)
            return new MovedCheck(picked, 0, 0, "That folder has no games in the library.");
        picked = System.IO.Path.GetFullPath(picked);
        var name = System.IO.Path.GetFileName(root.PathOnVolume.TrimEnd('\\', '/'));
        var places = new List<string> { picked };
        if (name.Length > 0)
            places.Add(System.IO.Path.Combine(picked, name));
        var best = places.Where(Directory.Exists)
            .Select(p => (Folder: p, Found: files.Count(f => File.Exists(System.IO.Path.Combine(p, f)))))
            .OrderByDescending(p => p.Found).FirstOrDefault();
        if (best.Folder is null)
            return new MovedCheck(picked, 0, files.Count, "That folder can't be opened.");
        if (Volumes.Split(best.Folder) is not { } split)
            return new MovedCheck(best.Folder, best.Found, files.Count, $"Can't identify the drive that holds {best.Folder}.");
        if (split.Volume.Serial.Equals(root.VolumeSerial, StringComparison.OrdinalIgnoreCase)
            && split.PathOnVolume.Equals(root.PathOnVolume.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
            return new MovedCheck(best.Folder, best.Found, files.Count, "That is where the library already looks for these games.");
        if (db.GetRoots().Any(r => r.Id != rootId && r.VolumeSerial.Equals(split.Volume.Serial, StringComparison.OrdinalIgnoreCase)
                && r.PathOnVolume.TrimEnd('\\', '/').Equals(split.PathOnVolume, StringComparison.OrdinalIgnoreCase)))
            return new MovedCheck(best.Folder, best.Found, files.Count, "That folder is already one of your game folders, with games of its own in the library.");
        if (best.Found == 0)
            return new MovedCheck(best.Folder, 0, files.Count,
                $"None of this folder's {files.Count:N0} game files are in {picked}. Copy the folder there first, keeping the files and folders inside it as they are, then choose it again.");
        return new MovedCheck(best.Folder, best.Found, files.Count, null);
    }

    /// <summary>
    /// Points the library's record of a folder at <paramref name="folder"/> (as <see cref="Check"/> returned it), and
    /// the settings that named the old place with it. Returns the old place.
    /// </summary>
    public static string Move(LibraryDatabase db, long rootId, string folder)
    {
        var root = db.GetRoots().First(r => r.Id == rootId);
        var split = Volumes.Split(folder) ?? throw new IOException($"Can't identify the drive that holds {folder}.");
        var volumes = Volumes.Snapshot();
        var oldDrive = volumes.TryGetValue(root.VolumeSerial, out var vol) ? vol.DriveRoot : root.LastDriveRoot;
        var old = System.IO.Path.Combine(oldDrive, root.PathOnVolume).TrimEnd('\\', '/');
        var now = System.IO.Path.GetFullPath(folder).TrimEnd('\\', '/');
        db.MoveRoot(rootId, split.Volume.Serial, split.Volume.Label, split.PathOnVolume, split.Volume.DriveRoot);
        // MAME is given its folders of sets by name, and the import window remembers the folders it last scanned.
        foreach (var (key, separator) in new[] { ("mame.romfolders", '\n'), ("import.lastFolders", '|') })
        {
            if (db.GetSetting(key) is not { } saved)
                continue;
            var moved = saved.Split(separator).Select(p => Repoint(p.Trim(), old, now)).Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase);
            var value = string.Join(separator, moved);
            if (value != saved)
                db.SetSetting(key, value);
        }
        return old;
    }

    /// <summary>A path at or under the old folder, as it is under the new one; any other path unchanged.</summary>
    internal static string Repoint(string path, string old, string now)
    {
        var p = path.TrimEnd('\\', '/');
        if (p.Equals(old, StringComparison.OrdinalIgnoreCase))
            return now;
        return p.StartsWith(old + "\\", StringComparison.OrdinalIgnoreCase) ? now + p[old.Length..] : path;
    }
}
