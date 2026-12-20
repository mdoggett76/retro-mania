using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Dapper;
using Microsoft.Data.Sqlite;
using RetroMania.Core.Data;

namespace RetroMania.Core.Library;

/// <summary>
/// Backs up and restores the library catalogue and settings, for moving to another PC. A backup is a
/// zip holding a copy of library.db, a manifest and restore instructions. Game files, BIOS files,
/// artwork, save states and emulators are never included: the instructions say what to copy by hand.
/// <para>
/// A restore runs like a reset: <see cref="RequestRestore"/> checks the backup and parks it in the
/// library folder, Retro Mania restarts, and <see cref="RunIfRequested"/> swaps the database in
/// before anything opens it, then fixes paths that belonged to the old PC.
/// </para>
/// </summary>
public static class LibraryBackup
{
    public const int FormatVersion = 1;
    private const string ManifestEntry = "manifest.json";
    private const string DatabaseEntry = "library.db";
    private const string InstructionsEntry = "How to restore.txt";
    private const string RequestFile = "restore-requested.zip";

    /// <summary>Set after a restore until every game folder has been found on this PC.</summary>
    public const string RelinkSetting = "library.relinkAfterRestore";

    /// <summary>Settings never written to a backup: passwords and keys, which only work on the PC that saved them.</summary>
    private static readonly string[] PrivateSettings = ["metadata.ss.password", "metadata.ss.devid", "metadata.ss.devpassword", "metadata.igdb.clientid", "metadata.igdb.secret", "stores.steam.key", "ra.key", "ra.password", "lists.claude.key", "lists.openai.key", "lists.gemini.key", "lists.openrouter.key", "lists.custom.key"];

    /// <summary>Folders inside the library folder that a full move needs, and what each holds.</summary>
    internal static readonly (string Folder, string What)[] FilesToCopy =
    [
        ("roms", "Games copied into Retro Mania"),
        ("media", "Downloaded artwork and videos"),
        ("thumbs", "Small copies of the artwork"),
        ("bezels", "Downloaded bezels (optional: they download again when needed)"),
        ("machines", "Machine pictures (optional: they download again when needed)"),
        ("Media Library", "Your own artwork and videos (videos play from here)"),
        ("bios", "BIOS files"),
        ("states", "Save states"),
        ("emulators", "Emulators Retro Mania installed, with their own saves and settings"),
        ("Collections", "Game collections such as C64 Dreams, with their own saves"),
        ("Remakes", "Retro remakes you installed, with their own saves"),
        ("Themes", "Themes you made"),
    ];

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Writes a backup to <paramref name="zipPath"/> and the instructions beside it. Returns the instructions.</summary>
    public static BackupResult Create(AppPaths paths, LibraryDatabase db, string zipPath, string appVersion)
    {
        var temp = Path.Combine(paths.DataFolder, "temp", $"backup-{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(temp)!);
        try
        {
            // VACUUM INTO gives a consistent copy while the app keeps running.
            using (var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = db.DatabasePath, Pooling = false }.ToString()))
            {
                c.Open();
                c.Execute("VACUUM INTO @temp", new { temp });
            }
            using (var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = temp, Pooling = false }.ToString()))
            {
                c.Open();
                c.Execute("DELETE FROM Setting WHERE Key IN @PrivateSettings", new { PrivateSettings });
            }

            var games = CountGames(temp);
            var manifest = new BackupManifest
            {
                Format = FormatVersion,
                AppVersion = appVersion,
                CreatedAt = DateTimeOffset.Now,
                Computer = Environment.MachineName,
                DataFolder = paths.DataFolder,
                Games = games,
                GameFolders = GameFolders(db),
                LibraryFolders = FilesToCopy.Select(f => Measure(paths.DataFolder, f.Folder, f.What)).Where(f => f.Files > 0).ToList(),
                HadScreenScraperLogin = !string.IsNullOrEmpty(db.GetSetting("metadata.ss.user")),
            };
            var instructions = Instructions(manifest, Path.GetFileName(zipPath));

            var partial = zipPath + ".partial";
            File.Delete(partial);
            using (var zip = ZipFile.Open(partial, ZipArchiveMode.Create))
            {
                zip.CreateEntryFromFile(temp, DatabaseEntry, CompressionLevel.Optimal);
                using (var w = new StreamWriter(zip.CreateEntry(ManifestEntry).Open(), Encoding.UTF8))
                    w.Write(JsonSerializer.Serialize(manifest, Json));
                using (var w = new StreamWriter(zip.CreateEntry(InstructionsEntry).Open(), Encoding.UTF8))
                    w.Write(instructions);
            }
            File.Move(partial, zipPath, overwrite: true);
            var instructionsFile = Path.Combine(Path.GetDirectoryName(zipPath)!, Path.GetFileNameWithoutExtension(zipPath) + " - how to restore.txt");
            File.WriteAllText(instructionsFile, instructions, Encoding.UTF8);
            return new BackupResult(zipPath, instructionsFile, instructions);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    /// <summary>Checks a backup and parks it for the next start. Throws <see cref="InvalidDataException"/> if it isn't one.</summary>
    public static BackupManifest RequestRestore(AppPaths paths, string zipPath)
    {
        var manifest = ReadManifest(zipPath);
        File.Copy(zipPath, Path.Combine(paths.DataFolder, RequestFile), overwrite: true);
        return manifest;
    }

    public static BackupManifest ReadManifest(string zipPath)
    {
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            if (zip.GetEntry(DatabaseEntry) is null || zip.GetEntry(ManifestEntry) is not { } entry)
                throw new InvalidDataException("This file is not a Retro Mania backup.");
            using var s = entry.Open();
            var manifest = JsonSerializer.Deserialize<BackupManifest>(s) ?? throw new InvalidDataException("The backup's details could not be read.");
            if (manifest.Format > FormatVersion)
                throw new InvalidDataException("This backup was made by a newer Retro Mania. Update Retro Mania, then restore it.");
            return manifest;
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
            throw new InvalidDataException("This file is not a Retro Mania backup, or it is damaged.", e);
        }
    }

    /// <summary>Restores a parked backup. Returns null when there was nothing to do.</summary>
    public static RestoreReport? RunIfRequested(AppPaths paths)
    {
        var request = Path.Combine(paths.DataFolder, RequestFile);
        if (!File.Exists(request))
            return null;

        BackupManifest manifest;
        var incoming = Path.Combine(paths.DataFolder, "temp", "restore.db");
        var problems = new List<string>();
        try
        {
            manifest = ReadManifest(request);
            Directory.CreateDirectory(Path.GetDirectoryName(incoming)!);
            using (var zip = ZipFile.OpenRead(request))
                zip.GetEntry(DatabaseEntry)!.ExtractToFile(incoming, overwrite: true);
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            File.Delete(request);
            return new RestoreReport(null, [$"The backup could not be read: {e.Message}"], [], [], false);
        }

        SqliteConnection.ClearAllPools();
        foreach (var file in new[] { paths.Database, paths.Database + "-wal", paths.Database + "-shm" })
            LibraryReset.Retry(() => { if (File.Exists(file)) File.Delete(file); }, file, problems);
        if (File.Exists(paths.Database))
            return new RestoreReport(manifest, problems, [], [], false); // tried again at the next start
        File.Move(incoming, paths.Database);
        var playlists = Path.Combine(paths.DataFolder, "playlists");
        LibraryReset.Retry(() => { if (Directory.Exists(playlists)) Directory.Delete(playlists, true); }, playlists, problems);
        File.Delete(request);

        FixPathsForThisPc(paths, manifest);

        // What still has to be copied for a full move.
        var missingFolders = manifest.GameFolders.Where(f => !Directory.Exists(f)).ToList();
        var missingFiles = manifest.LibraryFolders
            .Select(f => (Backup: f, Here: Measure(paths.DataFolder, f.Folder, f.What)))
            .Where(x => x.Here.Files < x.Backup.Files)
            .Select(x => x.Backup)
            .ToList();
        return new RestoreReport(manifest, problems, missingFolders, missingFiles, manifest.HadScreenScraperLogin);
    }

    /// <summary>
    /// Paths inside the old library folder move to this one, the "copied games" folder is re-pointed,
    /// and game folders are matched to this PC's disks where the same folder exists.
    /// </summary>
    private static void FixPathsForThisPc(AppPaths paths, BackupManifest manifest)
    {
        var db = new LibraryDatabase(paths.Database); // brings an older backup up to this version
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = paths.Database, Pooling = false }.ToString());
        c.Open();
        var old = manifest.DataFolder.TrimEnd('\\');
        var now = paths.DataFolder.TrimEnd('\\');
        if (!string.Equals(old, now, StringComparison.OrdinalIgnoreCase))
        {
            foreach (var (key, value) in c.Query<(string, string)>("SELECT Key, Value FROM Setting WHERE Value IS NOT NULL"))
            {
                var fixedValue = ReplacePrefix(value, old, now);
                if (fixedValue != value)
                    c.Execute("UPDATE Setting SET Value = @fixedValue WHERE Key = @key", new { fixedValue, key });
            }
        }

        // Folders inside the library (copied games, and collections such as C64 Dreams) keep their place in it.
        foreach (var root in db.GetRoots().Where(r => r.IsManaged))
        {
            var was = Path.Combine(root.LastDriveRoot, root.PathOnVolume).TrimEnd('\\');
            var inside = Path.GetRelativePath(old, was);
            var folder = inside.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(inside) || inside == "."
                ? paths.ManagedRoms
                : Path.Combine(paths.DataFolder, inside);
            if (Volumes.Identify(folder) is { } vol)
                Rebind(c, root.Id, vol, Path.GetRelativePath(vol.DriveRoot, folder));
        }
        c.Execute("INSERT OR REPLACE INTO Setting (Key, Value) VALUES (@RelinkSetting, '1')", new { RelinkSetting });
        c.Close();
        RelinkMovedFolders(db);
    }

    /// <summary>
    /// After a restore, joins game folders up with this PC's disks: a folder whose disk isn't connected
    /// but which exists at the same path on another disk is moved over to that disk. Runs at each start
    /// until every folder is found, so files copied after the restore are picked up too.
    /// </summary>
    public static void RelinkMovedFolders(LibraryDatabase db)
    {
        if (db.GetSetting(RelinkSetting) is null)
            return;
        var volumes = Volumes.Snapshot();
        var unbound = 0;
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = db.DatabasePath, Pooling = false }.ToString());
        c.Open();
        foreach (var root in db.GetRoots().Where(r => !volumes.ContainsKey(r.VolumeSerial)))
        {
            var folder = Path.Combine(root.LastDriveRoot, root.PathOnVolume);
            if (Directory.Exists(folder) && Volumes.Identify(folder) is { } vol)
                Rebind(c, root.Id, vol, root.PathOnVolume);
            else
                unbound++;
        }
        if (unbound == 0)
            db.SetSetting(RelinkSetting, null);
    }

    internal static void Rebind(SqliteConnection c, long rootId, VolumeIdentity vol, string pathOnVolume)
    {
        // Another root may already use that serial and path (the same folder imported twice): leave it be.
        var clash = c.ExecuteScalar<long>(
            "SELECT COUNT(*) FROM LibraryRoot WHERE VolumeSerial = @Serial AND PathOnVolume = @pathOnVolume COLLATE NOCASE AND Id <> @rootId",
            new { vol.Serial, pathOnVolume, rootId });
        if (clash > 0)
            return;
        c.Execute("UPDATE LibraryRoot SET VolumeSerial = @Serial, VolumeLabel = @Label, LastDriveRoot = @DriveRoot, PathOnVolume = @pathOnVolume WHERE Id = @rootId",
            new { vol.Serial, vol.Label, vol.DriveRoot, pathOnVolume, rootId });
    }

    internal static string ReplacePrefix(string value, string old, string now)
    {
        // Settings may hold one path or several separated by | or new lines.
        var parts = value.Split(['|', '\n']);
        var seps = value.Where(ch => ch is '|' or '\n').ToArray();
        var sb = new StringBuilder();
        for (var i = 0; i < parts.Length; i++)
        {
            var p = parts[i];
            if (p.Equals(old, StringComparison.OrdinalIgnoreCase) || p.StartsWith(old + "\\", StringComparison.OrdinalIgnoreCase))
                p = now + p[old.Length..];
            sb.Append(p);
            if (i < seps.Length)
                sb.Append(seps[i]);
        }
        return sb.ToString();
    }

    private static int CountGames(string dbFile)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbFile, Pooling = false }.ToString());
        c.Open();
        return c.ExecuteScalar<int>("SELECT COUNT(*) FROM Game");
    }

    internal static List<string> GameFolders(LibraryDatabase db) => db.GetRoots()
        .Where(r => !r.IsManaged)
        .Select(r => Path.Combine(r.LastDriveRoot, r.PathOnVolume))
        .Concat((db.GetSetting("mame.romfolders") ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .Order(StringComparer.OrdinalIgnoreCase)
        .ToList();

    private static LibraryFolderInfo Measure(string dataFolder, string folder, string what)
    {
        var path = Path.Combine(dataFolder, folder);
        long files = 0, bytes = 0;
        if (Directory.Exists(path))
        {
            foreach (var f in new DirectoryInfo(path).EnumerateFiles("*", SearchOption.AllDirectories))
            {
                files++;
                bytes += f.Length;
            }
        }
        return new LibraryFolderInfo { Folder = folder, What = what, Files = files, Bytes = bytes };
    }

    public static string Size(long bytes) => bytes switch
    {
        >= 1L << 30 => string.Create(CultureInfo.CurrentCulture, $"{bytes / (double)(1L << 30):0.0} GB"),
        >= 1L << 20 => string.Create(CultureInfo.CurrentCulture, $"{bytes / (double)(1L << 20):0.0} MB"),
        _ => string.Create(CultureInfo.CurrentCulture, $"{bytes / 1024.0:0} KB"),
    };

    private static string Instructions(BackupManifest m, string zipName)
    {
        var t = new StringBuilder();
        t.AppendLine("RETRO MANIA BACKUP: HOW TO RESTORE");
        t.AppendLine();
        t.AppendLine(CultureInfo.CurrentCulture, $"Backup: {zipName}");
        t.AppendLine(CultureInfo.CurrentCulture, $"Made on {m.CreatedAt:d MMMM yyyy, HH:mm} on the PC \"{m.Computer}\" by Retro Mania {m.AppVersion}.");
        t.AppendLine(CultureInfo.CurrentCulture, $"It holds your games list ({m.Games:N0} games), favourites, play history, categories and settings.");
        t.AppendLine("It does NOT hold game files, BIOS files, artwork, videos, save states or emulators. Copy those yourself, as below.");
        t.AppendLine();
        t.AppendLine("1. Install Retro Mania on the new PC, start it once, then close it.");
        t.AppendLine();
        t.AppendLine("2. Copy your game folders to the new PC. Put each one at the same path if you can,");
        t.AppendLine("   for example E:\\Atari 2600 on the old PC becomes E:\\Atari 2600 on the new one.");
        t.AppendLine("   An external drive can simply be plugged in: Retro Mania finds it whatever its drive letter.");
        if (m.GameFolders.Count == 0)
            t.AppendLine("   (This library has no game folders of its own.)");
        foreach (var f in m.GameFolders)
            t.AppendLine("   - " + f);
        t.AppendLine();
        if (m.LibraryFolders.Count > 0)
        {
            t.AppendLine("3. Copy these folders from the old library folder:");
            t.AppendLine("   " + m.DataFolder);
            t.AppendLine("   into the new PC's library folder (Retro Mania shows it in Settings > Library).");
            foreach (var f in m.LibraryFolders)
                t.AppendLine(CultureInfo.CurrentCulture, $"   - {f.Folder}: {f.What} ({f.Files:N0} files, {Size(f.Bytes)})");
            t.AppendLine();
        }
        var n = m.LibraryFolders.Count > 0 ? 4 : 3;
        t.AppendLine(CultureInfo.CurrentCulture, $"{n}. Open Retro Mania on the new PC, go to Settings > Administration, choose Restore and pick {zipName}.");
        t.AppendLine("   Retro Mania restarts with your library and settings, then lists anything that is still missing.");
        t.AppendLine("   Files copied after the restore are picked up the next time Retro Mania starts.");
        if (m.HadScreenScraperLogin)
        {
            t.AppendLine();
            t.AppendLine(CultureInfo.CurrentCulture, $"{n + 1}. Enter your ScreenScraper password again in Settings > Artwork and info. Passwords are not kept in backups.");
        }
        return t.ToString();
    }
}

public sealed class BackupManifest
{
    public int Format { get; set; }
    public string AppVersion { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public string Computer { get; set; } = "";
    public string DataFolder { get; set; } = "";
    public int Games { get; set; }
    public List<string> GameFolders { get; set; } = [];
    public List<LibraryFolderInfo> LibraryFolders { get; set; } = [];
    public bool HadScreenScraperLogin { get; set; }
}

public sealed class LibraryFolderInfo
{
    public string Folder { get; set; } = "";
    public string What { get; set; } = "";
    public long Files { get; set; }
    public long Bytes { get; set; }
}

public sealed record BackupResult(string ZipPath, string InstructionsPath, string Instructions);

/// <summary>What a restore did, and what the user still has to copy.</summary>
public sealed record RestoreReport(
    BackupManifest? Manifest,
    IReadOnlyList<string> Problems,
    IReadOnlyList<string> MissingGameFolders,
    IReadOnlyList<LibraryFolderInfo> MissingLibraryFolders,
    bool NeedsScreenScraperPassword);
