using System.Globalization;
using System.Text;
using Dapper;
using Microsoft.Data.Sqlite;
using RetroMania.Core.Platforms;

namespace RetroMania.Core.Data;

public enum LibrarySection
{
    All,
    Favourites,
    RecentlyPlayed,
}

public enum GameSort
{
    Name,
    Year,
    RecentlyAdded,
    MostPlayed,
}

public sealed record GameQuery(
    string? PlatformId = null,
    LibrarySection Section = LibrarySection.All,
    string? Search = null,
    int Offset = 0,
    int Limit = 200,
    GameSort Sort = GameSort.Name);

/// <summary>The SQLite catalogue (library.db). Safe to call from any thread; each call opens a pooled connection.</summary>
public sealed class LibraryDatabase
{
    private readonly string _connectionString;

    static LibraryDatabase()
    {
        DefaultTypeMap.MatchNamesWithUnderscores = false;
    }

    public LibraryDatabase(string databasePath)
    {
        DatabasePath = databasePath;
        Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
            Pooling = true,
        }.ToString();
        Migrate();
    }

    public string DatabasePath { get; }

    private SqliteConnection Open()
    {
        var c = new SqliteConnection(_connectionString);
        c.Open();
        c.Execute("PRAGMA foreign_keys = ON; PRAGMA journal_mode = WAL; PRAGMA synchronous = NORMAL;");
        return c;
    }

    private void Migrate()
    {
        using var c = Open();
        var version = c.ExecuteScalar<long>("PRAGMA user_version");
        for (var i = (int)version; i < Migrations.Scripts.Length; i++)
        {
            using var tx = c.BeginTransaction();
            c.Execute(Migrations.Scripts[i], transaction: tx);
            c.Execute($"PRAGMA user_version = {i + 1}", transaction: tx);
            tx.Commit();
        }

        // Keep the platform table in step with the built-in catalogue.
        foreach (var (p, order) in PlatformCatalog.All.Select((p, i) => (p, i)))
        {
            c.Execute(
                """
                INSERT INTO Platform (Id, Name, Maker, Year, Accent, SortOrder) VALUES (@Id, @Name, @Maker, @Year, @Accent, @Order)
                ON CONFLICT (Id) DO UPDATE SET Name = excluded.Name, Maker = excluded.Maker, Year = excluded.Year,
                    Accent = excluded.Accent, SortOrder = excluded.SortOrder
                """,
                new { p.Id, p.Name, p.Maker, p.Year, p.Accent, Order = order });
        }
    }

    // ---------- Platforms ----------

    public IReadOnlyList<PlatformCount> GetPlatformCounts()
    {
        using var c = Open();
        return c.Query<PlatformCount>("SELECT PlatformId, COUNT(*) AS Games FROM Game GROUP BY PlatformId").AsList();
    }

    // ---------- Library roots ----------

    public IReadOnlyList<LibraryRootRecord> GetRoots()
    {
        using var c = Open();
        return c.Query<LibraryRootRecord>("SELECT * FROM LibraryRoot").AsList();
    }

    public LibraryRootRecord GetOrCreateRoot(string volumeSerial, string? volumeLabel, string pathOnVolume, string driveRoot, bool isManaged)
    {
        using var c = Open();
        var existing = c.QuerySingleOrDefault<LibraryRootRecord>(
            "SELECT * FROM LibraryRoot WHERE VolumeSerial = @volumeSerial AND PathOnVolume = @pathOnVolume COLLATE NOCASE",
            new { volumeSerial, pathOnVolume });
        if (existing is not null)
        {
            if (!string.Equals(existing.LastDriveRoot, driveRoot, StringComparison.OrdinalIgnoreCase))
                UpdateRootDrive(existing.Id, driveRoot);
            existing.LastDriveRoot = driveRoot;
            return existing;
        }

        var id = c.ExecuteScalar<long>(
            """
            INSERT INTO LibraryRoot (VolumeSerial, VolumeLabel, PathOnVolume, LastDriveRoot, IsManaged)
            VALUES (@volumeSerial, @volumeLabel, @pathOnVolume, @driveRoot, @isManaged);
            SELECT last_insert_rowid();
            """,
            new { volumeSerial, volumeLabel, pathOnVolume, driveRoot, isManaged });
        return new LibraryRootRecord
        {
            Id = id,
            VolumeSerial = volumeSerial,
            VolumeLabel = volumeLabel,
            PathOnVolume = pathOnVolume,
            LastDriveRoot = driveRoot,
            IsManaged = isManaged,
        };
    }

    public void UpdateRootDrive(long rootId, string driveRoot)
    {
        using var c = Open();
        c.Execute("UPDATE LibraryRoot SET LastDriveRoot = @driveRoot WHERE Id = @rootId", new { rootId, driveRoot });
    }

    // ---------- Games ----------

    public int CountGames(GameQuery q)
    {
        using var c = Open();
        var (where, args) = BuildWhere(q);
        return c.ExecuteScalar<int>($"SELECT COUNT(*) FROM Game g {where}", args);
    }

    public IReadOnlyList<GameRecord> QueryGames(GameQuery q)
    {
        using var c = Open();
        var (where, args) = BuildWhere(q);
        args.Add("limit", q.Limit);
        args.Add("offset", q.Offset);
        var order = q.Section == LibrarySection.RecentlyPlayed ? "g.LastPlayed DESC" : q.Sort switch
        {
            GameSort.Year => "g.Year IS NULL, g.Year, g.SortTitle",
            GameSort.RecentlyAdded => "g.Id DESC",
            GameSort.MostPlayed => "g.PlaySeconds DESC, g.SortTitle",
            _ => "g.SortTitle, g.Region",
        };
        return c.Query<GameRecord>(
            $"""
            SELECT g.*, (SELECT f.RootId FROM GameFile f WHERE f.GameId = g.Id ORDER BY f.Id LIMIT 1) AS PrimaryRootId
            FROM Game g {where}
            ORDER BY {order}
            LIMIT @limit OFFSET @offset
            """, args).AsList();
    }

    private static (string Where, DynamicParameters Args) BuildWhere(GameQuery q)
    {
        var clauses = new List<string>();
        var args = new DynamicParameters();
        if (q.PlatformId is not null)
        {
            clauses.Add("g.PlatformId = @platform");
            args.Add("platform", q.PlatformId);
        }
        if (q.Section == LibrarySection.Favourites)
            clauses.Add("g.IsFavourite = 1");
        if (q.Section == LibrarySection.RecentlyPlayed)
            clauses.Add("g.LastPlayed IS NOT NULL");
        if (ToFtsQuery(q.Search) is { } fts)
        {
            clauses.Add("g.Id IN (SELECT rowid FROM GameSearch WHERE GameSearch MATCH @fts)");
            args.Add("fts", fts);
        }
        return (clauses.Count == 0 ? "" : "WHERE " + string.Join(" AND ", clauses), args);
    }

    /// <summary>Turns "sonic hedge" into a prefix query: "sonic"* "hedge"*.</summary>
    public static string? ToFtsQuery(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var sb = new StringBuilder();
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var clean = new string(word.Where(ch => char.IsLetterOrDigit(ch)).ToArray());
            if (clean.Length == 0)
                continue;
            if (sb.Length > 0)
                sb.Append(' ');
            sb.Append('"').Append(clean).Append("\"*");
        }
        return sb.Length == 0 ? null : sb.ToString();
    }

    /// <summary>The most recently played game, for the featured panel on Home.</summary>
    public GameRecord? GetLastPlayed()
    {
        using var c = Open();
        return c.QuerySingleOrDefault<GameRecord>(
            "SELECT g.*, (SELECT f.RootId FROM GameFile f WHERE f.GameId = g.Id ORDER BY f.Id LIMIT 1) AS PrimaryRootId FROM Game g WHERE g.LastPlayed IS NOT NULL ORDER BY g.LastPlayed DESC LIMIT 1");
    }

    public GameRecord? GetGame(long id)
    {
        using var c = Open();
        return c.QuerySingleOrDefault<GameRecord>(
            "SELECT g.*, (SELECT f.RootId FROM GameFile f WHERE f.GameId = g.Id ORDER BY f.Id LIMIT 1) AS PrimaryRootId FROM Game g WHERE g.Id = @id",
            new { id });
    }

    public IReadOnlyList<GameFileRecord> GetFiles(long gameId)
    {
        using var c = Open();
        return c.Query<GameFileRecord>(
            "SELECT * FROM GameFile WHERE GameId = @gameId ORDER BY COALESCE(DiscNumber, 0), RelativePath", new { gameId }).AsList();
    }

    /// <summary>Every (root, relative path) already in the library, for skipping known files on re-scan.</summary>
    public HashSet<string> GetKnownFileKeys()
    {
        using var c = Open();
        return c.Query<(long RootId, string RelativePath)>("SELECT RootId, RelativePath FROM GameFile")
                .Select(r => FileKey(r.RootId, r.RelativePath))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public HashSet<string> GetKnownCrcs()
    {
        using var c = Open();
        return c.Query<string>("SELECT Crc32 FROM GameFile WHERE Crc32 IS NOT NULL").ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public static string FileKey(long rootId, string relativePath) => $"{rootId}|{relativePath}";

    /// <summary>Adds games and their files in one transaction. Returns the number of games added.</summary>
    public int AddGames(IEnumerable<(GameRecord Game, IReadOnlyList<GameFileRecord> Files)> games)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        var added = 0;
        var now = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
        foreach (var (game, files) in games)
        {
            if (string.IsNullOrEmpty(game.AddedAt))
                game.AddedAt = now;
            game.Id = c.ExecuteScalar<long>(
                """
                INSERT INTO Game (PlatformId, Title, SortTitle, Region, Tags, Year, Publisher, Developer, Genre, Players,
                                  Description, Serial, AddedAt, Emulator, Core)
                VALUES (@PlatformId, @Title, @SortTitle, @Region, @Tags, @Year, @Publisher, @Developer, @Genre, @Players,
                        @Description, @Serial, @AddedAt, @Emulator, @Core);
                SELECT last_insert_rowid();
                """, game, tx);
            foreach (var f in files)
            {
                f.GameId = game.Id;
                c.Execute(
                    """
                    INSERT OR IGNORE INTO GameFile (GameId, RootId, RelativePath, Size, Crc32, DiscNumber)
                    VALUES (@GameId, @RootId, @RelativePath, @Size, @Crc32, @DiscNumber)
                    """, f, tx);
            }
            added++;
        }
        tx.Commit();
        return added;
    }

    public void SetFavourite(long gameId, bool favourite)
    {
        using var c = Open();
        c.Execute("UPDATE Game SET IsFavourite = @favourite WHERE Id = @gameId", new { gameId, favourite });
    }

    public void RecordPlay(long gameId, DateTime startedUtc, int seconds, string emulator)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        var started = startedUtc.ToString("o", CultureInfo.InvariantCulture);
        c.Execute("INSERT INTO PlaySession (GameId, StartedAt, Seconds, Emulator) VALUES (@gameId, @started, @seconds, @emulator)",
            new { gameId, started, seconds, emulator }, tx);
        c.Execute("UPDATE Game SET PlayCount = PlayCount + 1, PlaySeconds = PlaySeconds + @seconds, LastPlayed = @started WHERE Id = @gameId",
            new { gameId, seconds, started }, tx);
        tx.Commit();
    }

    // ---------- Settings ----------

    public string? GetSetting(string key)
    {
        using var c = Open();
        return c.ExecuteScalar<string?>("SELECT Value FROM Setting WHERE Key = @key", new { key });
    }

    public void SetSetting(string key, string? value)
    {
        using var c = Open();
        c.Execute("INSERT INTO Setting (Key, Value) VALUES (@key, @value) ON CONFLICT (Key) DO UPDATE SET Value = excluded.Value",
            new { key, value });
    }
}
