using Dapper;
using Microsoft.Data.Sqlite;

namespace RetroMania.Core.Library;

/// <summary>
/// Checks the library database at start-up, before anything else opens it, and keeps a daily
/// safety copy of the last version that passed, so a damaged file can be put right.
/// </summary>
public static class LibraryHealth
{
    public const string SafetyFolder = "safety";
    public const string SafetyFile = "library-safe.db";

    public static string SafetyCopy(AppPaths paths) => Path.Combine(paths.DataFolder, SafetyFolder, SafetyFile);

    /// <summary>
    /// Runs SQLite's own consistency check, checks the search index (rebuilding it if needed) and
    /// removes rows left pointing at games that no longer exist. A missing database is fine: it is a new library.
    /// </summary>
    public static DatabaseHealth Check(AppPaths paths)
    {
        if (!File.Exists(paths.Database))
            return new DatabaseHealth(true, "New library", []);
        var fixes = new List<string>();
        try
        {
            using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = paths.Database, Pooling = false }.ToString());
            c.Open();
            var problems = c.Query<string>("PRAGMA quick_check").ToList();
            if (problems is not ["ok"])
                return new DatabaseHealth(false, string.Join("; ", problems.Take(3)), fixes);

            var tables = c.Query<string>("SELECT name FROM sqlite_master WHERE type IN ('table')").ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (tables.Contains("GameSearch"))
            {
                try
                {
                    c.Execute("INSERT INTO GameSearch(GameSearch, rank) VALUES ('integrity-check', 1)");
                }
                catch (SqliteException)
                {
                    c.Execute("INSERT INTO GameSearch(GameSearch) VALUES ('rebuild')");
                    fixes.Add("Rebuilt the search index");
                }
            }

            // Rows that point at a game which is gone. Foreign keys are on in the app, so these are rare.
            foreach (var table in new[] { "GameFile", "Media", "PlaySession", "GameCategory" }.Where(tables.Contains))
            {
                var n = c.Execute($"DELETE FROM {table} WHERE GameId NOT IN (SELECT Id FROM Game)");
                if (n > 0)
                    fixes.Add($"Removed {n:N0} leftover {table} rows");
            }
            return new DatabaseHealth(true, "OK", fixes);
        }
        catch (SqliteException e)
        {
            return new DatabaseHealth(false, e.Message, fixes);
        }
    }

    /// <summary>When the last safety copy is more than a day old (or missing), takes a new one.</summary>
    public static bool RefreshSafetyCopy(AppPaths paths)
    {
        var copy = SafetyCopy(paths);
        if (!File.Exists(paths.Database) || (File.Exists(copy) && File.GetLastWriteTimeUtc(copy) > DateTime.UtcNow.AddDays(-1)))
            return false;
        Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
        var temp = copy + ".new";
        File.Delete(temp);
        using (var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = paths.Database, Pooling = false }.ToString()))
        {
            c.Open();
            c.Execute("VACUUM INTO @temp", new { temp });
        }
        File.Move(temp, copy, overwrite: true);
        return true;
    }

    /// <summary>
    /// Sets the damaged database aside (renamed with the date, never deleted) and puts the safety copy
    /// in its place, or starts an empty library when <paramref name="useSafetyCopy"/> is false.
    /// </summary>
    public static string ReplaceDamaged(AppPaths paths, bool useSafetyCopy)
    {
        SqliteConnection.ClearAllPools();
        var aside = Path.Combine(paths.DataFolder, $"library.damaged-{DateTime.Now:yyyyMMdd-HHmmss}.db");
        File.Move(paths.Database, aside);
        foreach (var extra in new[] { "-wal", "-shm" })
            if (File.Exists(paths.Database + extra))
                File.Move(paths.Database + extra, aside + extra);
        if (useSafetyCopy)
            File.Copy(SafetyCopy(paths), paths.Database);
        return aside;
    }
}

/// <summary>The database check's verdict; <paramref name="Fixes"/> lists small repairs made on the way.</summary>
public sealed record DatabaseHealth(bool Healthy, string Detail, IReadOnlyList<string> Fixes);
