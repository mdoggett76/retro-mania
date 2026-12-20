using System.Text;
using Dapper;
using Microsoft.Data.Sqlite;
using RetroMania.Core.Data;

namespace RetroMania.Core.Library;

/// <summary>How far a library move has got.</summary>
/// <param name="Stage">What is happening, in words.</param>
public sealed record MoveProgress(string Stage, long DoneBytes, long TotalBytes);

/// <summary>What a library move copied.</summary>
/// <param name="Skipped">Linked folders that were left where they are, as paths inside the library.</param>
public sealed record MoveResult(string Target, int Files, long Bytes, IReadOnlyList<string> Skipped);

/// <summary>
/// Moves the whole library folder (catalogue, artwork, save states, copied games, collections, installed
/// emulators) to another folder or drive, for when a disk is filling up.
/// <para>
/// The library is copied, never cut: the files go across while Retro Mania runs, then the catalogue is
/// copied as one consistent snapshot and the paths saved in it, and in the emulators' own settings files,
/// are pointed at the new folder. The caller then saves the new location and restarts. The old folder is
/// left whole until the user chooses to delete it, so a failed or cancelled move loses nothing.
/// </para>
/// </summary>
public static class LibraryMove
{
    /// <summary>Set in the moved library to the folder it came from, so the next start can offer to delete it.</summary>
    public const string MovedFromSetting = "library.movedfrom";

    /// <summary>Folders that only hold things Retro Mania makes again, so they aren't carried over.</summary>
    private static readonly string[] NotCopied = ["temp", "downloads"];

    /// <summary>Folders whose settings files may name the library folder.</summary>
    private static readonly string[] ConfigFolders = ["emulators", "playlists", "Themes"];

    private static readonly string[] ConfigTypes = [".ini", ".cfg", ".json", ".opt", ".xml", ".toml", ".rmtheme"];

    /// <summary>Why the library can't go to a folder, or null when it can.</summary>
    public static string? Problem(string from, string target)
    {
        from = Trim(from);
        target = Trim(target);
        if (string.Equals(from, target, StringComparison.OrdinalIgnoreCase))
            return "The library is already in that folder.";
        if (IsInside(target, from))
            return "That folder is inside the library itself. Choose a folder somewhere else.";
        if (IsInside(from, target))
            return "The library is inside that folder. Choose a folder somewhere else.";
        if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any())
            return "That folder already has things in it. Choose an empty folder.";
        return null;
    }

    /// <summary>
    /// Copies the library to an empty or new folder and points its saved paths there. Throws
    /// <see cref="IOException"/> with a plain reason when it can't; a failed or cancelled copy removes what
    /// it had copied.
    /// </summary>
    public static async Task<MoveResult> CopyAsync(AppPaths paths, LibraryDatabase db, string target, IProgress<MoveProgress>? progress, CancellationToken ct)
    {
        var from = Trim(paths.DataFolder);
        target = Trim(Path.GetFullPath(target));
        if (Problem(from, target) is { } problem)
            throw new IOException(problem);

        var made = !Directory.Exists(target);
        try
        {
            return await Task.Run(() => Copy(from, target, db, progress, ct), ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or UnauthorizedAccessException or SqliteException)
        {
            // Only what this move put there is removed: the folder was empty or new when it started.
            try
            {
                SqliteConnection.ClearAllPools();
                if (made && Directory.Exists(target))
                    Directory.Delete(target, recursive: true);
                else if (Directory.Exists(target))
                {
                    foreach (var entry in new DirectoryInfo(target).EnumerateFileSystemInfos())
                    {
                        if (entry is DirectoryInfo d)
                            d.Delete(recursive: true);
                        else
                            entry.Delete();
                    }
                }
            }
            catch (Exception cleanUp) when (cleanUp is IOException or UnauthorizedAccessException)
            {
            }
            if (e is OperationCanceledException or IOException)
                throw;
            throw new IOException(e.Message, e);
        }
    }

    private static MoveResult Copy(string from, string target, LibraryDatabase db, IProgress<MoveProgress>? progress, CancellationToken ct)
    {
        progress?.Report(new("Counting the library's files…", 0, 0));
        var folders = new List<string>();
        var files = new List<(string Relative, long Size)>();
        var skipped = new List<string>();
        long total = 0;
        var pending = new Stack<string>();
        pending.Push(from);
        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var folder = pending.Pop();
            var top = folder.Length == from.Length;
            foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos())
            {
                var relative = Path.GetRelativePath(from, entry.FullName);
                if (entry is DirectoryInfo)
                {
                    if (top && NotCopied.Contains(entry.Name, StringComparer.OrdinalIgnoreCase))
                        continue;
                    // A linked folder points somewhere else: following it could copy another disk, or go round in circles.
                    if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    {
                        skipped.Add(relative);
                        continue;
                    }
                    folders.Add(relative);
                    pending.Push(entry.FullName);
                }
                else if (entry is FileInfo file)
                {
                    // The catalogue is copied last, as a snapshot; notes for the next start stay behind.
                    if (top && (file.Name.StartsWith("library.db", StringComparison.OrdinalIgnoreCase) || file.Name.EndsWith("-requested.json", StringComparison.OrdinalIgnoreCase)))
                        continue;
                    files.Add((relative, file.Length));
                    total += file.Length;
                    if (files.Count % 2000 == 0)
                        progress?.Report(new($"Counting the library's files… {files.Count:N0}", 0, 0));
                }
            }
        }

        var catalogue = new FileInfo(db.DatabasePath).Length;
        var root = Path.GetPathRoot(target) ?? target;
        long free;
        try
        {
            free = new DriveInfo(root).AvailableFreeSpace;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException)
        {
            throw new IOException($"The drive {root} can't be used: {e.Message}", e);
        }
        var needed = total + catalogue * 2 + (64L << 20);
        if (free < needed)
            throw new IOException($"There isn't enough room on {root}. The library needs {LibraryBackup.Size(needed)} and {LibraryBackup.Size(free)} is free.");

        Directory.CreateDirectory(target);
        foreach (var folder in folders)
            Directory.CreateDirectory(Path.Combine(target, folder));

        var buffer = new byte[1 << 20];
        long done = 0, reported = 0;
        for (var i = 0; i < files.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var (relative, _) = files[i];
            var source = Path.Combine(from, relative);
            var destination = Path.Combine(target, relative);
            try
            {
                // Files Retro Mania itself has open (logs, a picture being saved) can still be read.
                using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);
                using (var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                {
                    int n;
                    while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        output.Write(buffer, 0, n);
                        done += n;
                        if (done - reported > 8 << 20)
                        {
                            reported = done;
                            progress?.Report(new($"Copying {i + 1:N0} of {files.Count:N0} files", done, total));
                        }
                    }
                }
                File.SetLastWriteTimeUtc(destination, File.GetLastWriteTimeUtc(source));
            }
            catch (FileNotFoundException)
            {
                // Gone since it was counted (a temporary file): nothing to carry over.
            }
            catch (DirectoryNotFoundException)
            {
            }
        }

        progress?.Report(new("Copying the catalogue…", total, total));
        var newDatabase = Path.Combine(target, Path.GetFileName(db.DatabasePath));
        using (var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = db.DatabasePath, Pooling = false }.ToString()))
        {
            c.Open();
            // One consistent copy, taken while the library is open.
            using var command = c.CreateCommand();
            command.CommandText = "VACUUM INTO $target";
            command.Parameters.AddWithValue("$target", newDatabase);
            command.ExecuteNonQuery();
        }

        progress?.Report(new("Pointing saved paths at the new folder…", total, total));
        Repoint(newDatabase, from, target);
        foreach (var folder in ConfigFolders.Select(f => Path.Combine(target, f)).Where(Directory.Exists))
            RepointConfigs(folder, from, target, ct);
        return new MoveResult(target, files.Count, total, skipped);
    }

    /// <summary>Points the settings and the game folders saved in a catalogue from one library folder to another.</summary>
    internal static void Repoint(string database, string from, string target)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database, Pooling = false }.ToString());
        c.Open();
        foreach (var (key, value) in c.Query<(string, string)>("SELECT Key, Value FROM Setting WHERE Value IS NOT NULL").ToList())
        {
            var now = LibraryBackup.ReplacePrefix(value, from, target);
            if (now != value)
                c.Execute("UPDATE Setting SET Value = @now WHERE Key = @key", new { now, key });
        }
        // Game folders kept inside the library (copied games, collections, remakes) keep their place in it.
        foreach (var r in c.Query<LibraryRootRecord>("SELECT * FROM LibraryRoot").ToList())
        {
            var was = Trim(Path.Combine(r.LastDriveRoot, r.PathOnVolume));
            if (!string.Equals(was, from, StringComparison.OrdinalIgnoreCase) && !IsInside(was, from))
                continue;
            var folder = Path.Combine(target, Path.GetRelativePath(from, was));
            if (Volumes.Identify(folder) is { } vol)
                LibraryBackup.Rebind(c, r.Id, vol, Path.GetRelativePath(vol.DriveRoot, folder));
        }
        c.Execute("INSERT OR REPLACE INTO Setting (Key, Value) VALUES (@MovedFromSetting, @from)", new { MovedFromSetting, from });
    }

    /// <summary>Emulators keep full paths in their own settings files (PCSX2 does): those are pointed at the new folder too.</summary>
    internal static void RepointConfigs(string folder, string from, string target, CancellationToken ct)
    {
        (string Old, string New)[] forms =
        [
            (from, target),
            (from.Replace('\\', '/'), target.Replace('\\', '/')),
            (from.Replace("\\", "\\\\"), target.Replace("\\", "\\\\")),
        ];
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", options))
        {
            ct.ThrowIfCancellationRequested();
            if (file.Length > 4 << 20 || !ConfigTypes.Contains(file.Extension, StringComparer.OrdinalIgnoreCase))
                continue;
            try
            {
                var bytes = File.ReadAllBytes(file.FullName);
                var bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
                var text = new UTF8Encoding(false).GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0));
                var now = text;
                foreach (var (old, replacement) in forms)
                    now = now.Replace(old, replacement, StringComparison.OrdinalIgnoreCase);
                if (!ReferenceEquals(now, text) && now != text)
                    File.WriteAllText(file.FullName, now, new UTF8Encoding(bom));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // A settings file that can't be rewritten is left as it was; the emulator still starts.
            }
        }
    }

    /// <summary>
    /// Deletes the folder a library was moved out of. Refuses unless it really is an old library folder
    /// and has nothing to do with the one in use.
    /// </summary>
    public static void DeleteOld(string old, string current)
    {
        old = Trim(Path.GetFullPath(old));
        current = Trim(Path.GetFullPath(current));
        if (string.Equals(old, current, StringComparison.OrdinalIgnoreCase) || IsInside(current, old) || IsInside(old, current))
            throw new IOException("The old folder and the library in use overlap, so nothing was deleted.");
        if (!File.Exists(Path.Combine(old, "library.db")))
            throw new IOException("That folder no longer holds a Retro Mania library, so nothing was deleted.");
        SqliteConnection.ClearAllPools();
        // Linked folders are unlinked, not followed: what they point at is not part of the library.
        var pending = new Stack<DirectoryInfo>();
        pending.Push(new DirectoryInfo(old));
        var folders = new List<DirectoryInfo>();
        while (pending.Count > 0)
        {
            var folder = pending.Pop();
            folders.Add(folder);
            foreach (var entry in folder.EnumerateFileSystemInfos())
            {
                if (entry is DirectoryInfo d)
                {
                    if (d.Attributes.HasFlag(FileAttributes.ReparsePoint))
                        d.Delete();
                    else
                        pending.Push(d);
                }
                else
                {
                    if (entry.Attributes.HasFlag(FileAttributes.ReadOnly))
                        entry.Attributes &= ~FileAttributes.ReadOnly;
                    entry.Delete();
                }
            }
        }
        for (var i = folders.Count - 1; i >= 0; i--)
            folders[i].Delete();
    }

    private static string Trim(string path) => path.TrimEnd('\\', '/');

    private static bool IsInside(string path, string folder) =>
        path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
}
