using System.Text.Json;
using RetroMania.Core.Data;

namespace RetroMania.Core.Library;

/// <summary>
/// Puts Retro Mania back to how it was just after installing: no games in the library and every
/// setting at its default. Game files, artwork and videos are never deleted.
/// <para>
/// It runs in two steps so nothing is open while files are removed: <see cref="Request"/> records
/// what to report and is followed by a restart; <see cref="RunIfRequested"/>, called at start-up
/// before the library is opened, does the clearing and returns what was kept and where.
/// </para>
/// </summary>
public static class LibraryReset
{
    private const string RequestFile = "reset-requested.json";

    /// <summary>Removed by a reset: the catalogue and settings, plus files Retro Mania rebuilds itself.</summary>
    private static readonly string[] RemovedFolders = ["playlists", "cache", "logs", "temp", "downloads", LibraryHealth.SafetyFolder];

    /// <summary>Kept by a reset, with what each folder holds, in the order they are reported.</summary>
    private static readonly (string Folder, string What)[] KeptFolders =
    [
        ("roms", "Games copied into Retro Mania"),
        ("media", "Downloaded artwork and videos"),
        ("thumbs", "Small copies of the artwork"),
        ("bezels", "Downloaded bezels"),
        ("machines", "Pictures and descriptions of the machines"),
        ("Media Library", "Your own artwork and videos"),
        ("bios", "BIOS files"),
        ("states", "Save states"),
        ("emulators", "Emulators Retro Mania installed, with their own saves"),
        ("Collections", "Game collections such as C64 Dreams, with their own saves"),
        ("Remakes", "Retro remakes you installed, with their own saves"),
    ];

    /// <summary>Records a reset for the next start, with the game folders the library used.</summary>
    public static void Request(AppPaths paths, LibraryDatabase db)
    {
        var folders = db.GetRoots()
            .Where(r => !r.IsManaged)
            .Select(r => Path.Combine(r.LastDriveRoot, r.PathOnVolume))
            .Concat((db.GetSetting("mame.romfolders") ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
        File.WriteAllText(Path.Combine(paths.DataFolder, RequestFile), JsonSerializer.Serialize(folders));
    }

    /// <summary>
    /// Clears the library if a reset was requested. Waits a little for the previous copy to let go of
    /// the database. Returns null when there was nothing to do.
    /// </summary>
    public static ResetReport? RunIfRequested(AppPaths paths)
    {
        var request = Path.Combine(paths.DataFolder, RequestFile);
        if (!File.Exists(request))
            return null;

        List<string> gameFolders;
        try { gameFolders = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(request)) ?? []; }
        catch (JsonException) { gameFolders = []; }

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var problems = new List<string>();
        var database = new[] { paths.Database, paths.Database + "-wal", paths.Database + "-shm" };
        foreach (var file in database)
            Retry(() => { if (File.Exists(file)) File.Delete(file); }, file, problems);
        foreach (var folder in RemovedFolders.Select(f => Path.Combine(paths.DataFolder, f)))
            Retry(() => { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }, folder, problems);
        foreach (var file in new[] { "shortcuts-before-update.json" }.Select(f => Path.Combine(paths.DataFolder, f)))
            Retry(() => { if (File.Exists(file)) File.Delete(file); }, file, problems);

        // Only forget the request once the catalogue is really gone, so a failed reset is tried again.
        if (!File.Exists(paths.Database))
            File.Delete(request);

        var kept = KeptFolders
            .Select(k => Measure(Path.Combine(paths.DataFolder, k.Folder), k.What))
            .Where(k => k.Files > 0)
            .ToList();
        var others = Directory.EnumerateFiles(paths.DataFolder, "*.db").Where(f => !database.Contains(f, StringComparer.OrdinalIgnoreCase));
        kept.AddRange(others.Select(f => new KeptData(f, "An older copy of the library", 1, new FileInfo(f).Length)));
        return new ResetReport(paths.DataFolder, kept, gameFolders.Where(Directory.Exists).ToList(), problems);
    }

    internal static void Retry(Action action, string path, List<string> problems)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (attempt == 20)
                {
                    problems.Add($"{path}: {e.Message}");
                    return;
                }
                Thread.Sleep(500);
            }
        }
    }

    private static KeptData Measure(string folder, string what)
    {
        if (!Directory.Exists(folder))
            return new KeptData(folder, what, 0, 0);
        long files = 0, bytes = 0;
        foreach (var f in new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories))
        {
            files++;
            bytes += f.Length;
        }
        return new KeptData(folder, what, files, bytes);
    }
}

/// <summary>What a reset left in place.</summary>
/// <param name="DataFolder">The library folder.</param>
/// <param name="Kept">Folders and files inside it that were kept.</param>
/// <param name="GameFolders">The user's own game folders, which Retro Mania never changes.</param>
/// <param name="Problems">Anything that could not be removed, with the reason.</param>
public sealed record ResetReport(string DataFolder, IReadOnlyList<KeptData> Kept, IReadOnlyList<string> GameFolders, IReadOnlyList<string> Problems);

public sealed record KeptData(string Path, string What, long Files, long Bytes);
