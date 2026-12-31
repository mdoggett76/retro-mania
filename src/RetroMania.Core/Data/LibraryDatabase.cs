using System.Globalization;
using System.Text;
using Dapper;
using Microsoft.Data.Sqlite;
using RetroMania.Core.Library;
using RetroMania.Core.Platforms;

namespace RetroMania.Core.Data;

public enum LibrarySection
{
    All,
    Favourites,
    RecentlyPlayed,

    /// <summary>An intelligent list: the games its rules find. With no list picked, nothing.</summary>
    GameLists,

    /// <summary>Find Modern Retro Games: the catalogue of remakes to install. It lists no games itself.</summary>
    Remakes,
}

public enum GameSort
{
    Name,
    Year,
    RecentlyAdded,
    MostPlayed,

    /// <summary>Best rated first (IGDB or ScreenScraper rating), unrated games last.</summary>
    Rating,
}

public sealed record GameQuery(
    string? PlatformId = null,
    LibrarySection Section = LibrarySection.All,
    string? Search = null,
    int Offset = 0,
    int Limit = 200,
    GameSort Sort = GameSort.Name,
    IReadOnlyList<long>? CategoryIds = null,
    RetroMania.Core.Lists.GameListRules? Rules = null,
    IReadOnlyList<string>? PlatformIds = null,
    bool? Installed = null,
    bool Modern = false,
    bool MissingInfo = false,
    bool MissingMedia = false,
    string? Chipset = null,
    IReadOnlyList<string>? SearchFields = null);

/// <summary>A game and the first of its files.</summary>
public sealed class FirstFile
{
    public long GameId { get; set; }
    public string Title { get; set; } = "";
    public string PlatformId { get; set; } = "";
    public long RootId { get; set; }
    public string RelativePath { get; set; } = "";
}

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

    /// <summary>What makes a game a modern retro game: its own mark, or a No-Intro name tagged as a new or home-made release.</summary>
    private const string ModernClause =
        "(g.IsModern = 1 OR g.Tags LIKE '%Aftermarket%' OR g.Tags LIKE '%Homebrew%' OR g.DbName LIKE '%(Aftermarket)%' OR g.DbName LIKE '%(Homebrew)%')";

    private const string GameSelect =
        "g.*, (SELECT f.RootId FROM GameFile f WHERE f.GameId = g.Id ORDER BY f.Id LIMIT 1) AS PrimaryRootId, " +
        "(SELECT m.Thumb FROM Media m WHERE m.GameId = g.Id AND m.Type = 'boxfront') AS BoxThumb";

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

    /// <summary>For each store, how many of its games are listed but not on this PC.</summary>
    public IReadOnlyList<PlatformCount> GetNotInstalledCounts()
    {
        using var c = Open();
        return c.Query<PlatformCount>("SELECT PlatformId, COUNT(*) AS Games FROM Game WHERE Tags = 'Not installed' GROUP BY PlatformId").AsList();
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

    /// <summary>How many game files the library has from each folder, and the machines they are for. Folders with none are left out.</summary>
    public Dictionary<long, (int Files, IReadOnlyList<string> Platforms)> GetRootUse()
    {
        using var c = Open();
        return c.Query<(long RootId, string PlatformId, int Files)>(
                "SELECT f.RootId, g.PlatformId, COUNT(*) FROM GameFile f JOIN Game g ON g.Id = f.GameId GROUP BY f.RootId, g.PlatformId")
            .GroupBy(r => r.RootId)
            .ToDictionary(g => g.Key, g => (g.Sum(r => r.Files), (IReadOnlyList<string>)g.Select(r => r.PlatformId).ToList()));
    }

    /// <summary>The game files the library has from a folder, as paths inside it.</summary>
    public IReadOnlyList<string> GetRootFiles(long rootId)
    {
        using var c = Open();
        return c.Query<string>("SELECT RelativePath FROM GameFile WHERE RootId = @rootId", new { rootId }).AsList();
    }

    /// <summary>Records that a folder of games is now somewhere else. Its games and their files are untouched.</summary>
    public void MoveRoot(long rootId, string volumeSerial, string? volumeLabel, string pathOnVolume, string driveRoot)
    {
        using var c = Open();
        c.Execute(
            "UPDATE LibraryRoot SET VolumeSerial = @volumeSerial, VolumeLabel = @volumeLabel, PathOnVolume = @pathOnVolume, LastDriveRoot = @driveRoot WHERE Id = @rootId",
            new { rootId, volumeSerial, volumeLabel, pathOnVolume, driveRoot });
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
            GameSort.Rating => "g.Rating IS NULL, g.Rating DESC, g.SortTitle",
            _ => "g.SortTitle, g.Region",
        };
        return c.Query<GameRecord>(
            $"""
            SELECT {GameSelect}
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
        // Amiga games by chipset: AGA alone, or OCS and ECS together (the machines before the A1200).
        if (q.Chipset is { } chipset)
        {
            clauses.Add(chipset == Platforms.AmigaChipset.Aga ? "g.Chipset = 'AGA'"
                : chipset == Mame.MameLibrary.NeedsChd ? "g.Chipset = 'CHD'" : "g.Chipset IN ('OCS', 'ECS')");
        }
        // Store games not on this PC carry the "Not installed" tag.
        if (q.Installed is { } installed)
            clauses.Add(installed ? "IFNULL(g.Tags, '') <> 'Not installed'" : "g.Tags = 'Not installed'");
        // Games to single out and fix by hand: no picture or video at all, no description, or (with both) neither.
        if (q.MissingMedia)
            clauses.Add("NOT EXISTS (SELECT 1 FROM Media m WHERE m.GameId = g.Id)");
        if (q.MissingInfo)
            clauses.Add("IFNULL(g.Description, '') = ''");
        // Modern retro games: the ones added as such, and the ones the libretro database names as new releases.
        if (q.Modern)
            clauses.Add(ModernClause);
        // Only these platforms: an empty list finds nothing.
        if (q.PlatformIds is { } platforms)
        {
            clauses.Add(platforms.Count == 0 ? "0" : "g.PlatformId IN @platforms");
            if (platforms.Count > 0)
                args.Add("platforms", platforms);
        }
        if (q.Section == LibrarySection.Favourites)
            clauses.Add("g.IsFavourite = 1");
        if (q.Section == LibrarySection.RecentlyPlayed)
            clauses.Add("g.LastPlayed IS NOT NULL");
        // The page for finding remakes shows the catalogue, not games.
        if (q.Section == LibrarySection.Remakes)
            clauses.Add("0");
        if (q.CategoryIds is { Count: > 0 } cats)
        {
            for (var i = 0; i < cats.Count; i++)
            {
                clauses.Add($"g.Id IN (SELECT GameId FROM GameCategory WHERE CategoryId = @cat{i} AND IsHidden = 0)");
                args.Add($"cat{i}", cats[i]);
            }
        }
        if (ToFtsQuery(q.Search, q.SearchFields) is { } fts)
        {
            var found = "g.Id IN (SELECT rowid FROM GameSearch WHERE GameSearch MATCH @fts)";
            args.Add("fts", fts);
            // "rtype" finds "R-Type" and "pacman" finds "Pac-Man": a word typed with no break is also looked for
            // in titles as two words, broken at each place in turn.
            var words = SearchWords(q.Search);
            if (q.SearchFields is null || q.SearchFields.Contains("Title"))
            {
                var each = new List<string>();
                var any = false;
                for (var i = 0; i < words.Count; i++)
                {
                    var w = words[i];
                    args.Add($"ftsw{i}", ToFtsQuery(w, q.SearchFields));
                    var one = $"g.Id IN (SELECT rowid FROM GameSearch WHERE GameSearch MATCH @ftsw{i})";
                    if (w.Length is >= 4 and <= 14 && w.All(char.IsLetterOrDigit))
                    {
                        any = true;
                        var breaks = new List<string>();
                        for (var at = 1; at < w.Length; at++)
                        {
                            // "_" is any one character: the space of "Pac Man" or the dash of "Pac-Man".
                            args.Add($"brk{i}_{at}", $"% {w[..at]}_{w[at..]}%");
                            breaks.Add($"(' ' || g.Title) LIKE @brk{i}_{at}");
                        }
                        one = $"({one} OR {string.Join(" OR ", breaks)})";
                    }
                    each.Add(one);
                }
                if (any)
                    found = $"({found} OR ({string.Join(" AND ", each)}))";
            }
            clauses.Add(found);
        }
        else if (q.SearchFields is { Count: 0 } && !string.IsNullOrWhiteSpace(q.Search))
            clauses.Add("0");
        if (q.Rules is { } rules)
            AddRuleClauses(rules, clauses, args);
        else if (q.Section == LibrarySection.GameLists)
            clauses.Add("0");
        return (clauses.Count == 0 ? "" : "WHERE " + string.Join(" AND ", clauses), args);
    }

    /// <summary>The punctuation that separates words in a game's text. A list's words are tidied with the same set.</summary>
    internal static readonly string[] WordBreaks =
        [",", ".", ";", ":", "!", "?", "(", ")", "[", "]", "-", "/", "'", "\"", "&", "+", "*", "_", "\u2019", "\u2018", "\u201C", "\u201D", "\u2013", "\u2014", "\u2026"];

    /// <summary>
    /// A column lower-cased, with punctuation and line breaks turned to spaces, runs of spaces closed up and a space
    /// at each end, so "% word %" finds a whole word and "% shoot em up %" finds "Shoot-'Em-Up".
    /// </summary>
    private static string Words(string column)
    {
        var e = $"lower(COALESCE({column}, ''))";
        foreach (var ch in WordBreaks)
            e = $"replace({e}, '{(ch == "'" ? "''" : ch)}', ' ')";
        foreach (var code in new[] { 10, 13, 9 })
            e = $"replace({e}, char({code}), ' ')";
        // Three passes close up a run of up to eight spaces.
        for (var i = 0; i < 3; i++)
            e = $"replace({e}, '  ', ' ')";
        return $"(' ' || {e} || ' ')";
    }

    /// <summary>A word or phrase of a list tidied the way <see cref="Words"/> tidies a game's text, so the two can meet.</summary>
    internal static string TidyTerm(string term)
    {
        var t = term.ToLowerInvariant();
        foreach (var ch in WordBreaks)
            t = t.Replace(ch, " ", StringComparison.Ordinal);
        return string.Join(' ', t.Split([' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries));
    }

    private static readonly string GenreWords = Words("g.Genre");
    private static readonly string SeriesWords = Words("g.Series");
    private static readonly string TitleWords = Words("g.Title || ' ' || COALESCE(g.Series, '')");
    private static readonly string AllWords = Words("g.Title || ' ' || COALESCE(g.Series, '') || ' ' || COALESCE(g.Genre, '') || ' ' || COALESCE(g.Description, '')");

    /// <summary>An intelligent list's rules as SQL. Every group must be met by one of its words; excluded words rule a game out.</summary>
    private static void AddRuleClauses(RetroMania.Core.Lists.GameListRules rules, List<string> clauses, DynamicParameters args)
    {
        var n = 0;
        string Param(object value)
        {
            var name = "r" + n++.ToString(CultureInfo.InvariantCulture);
            args.Add(name, value);
            return "@" + name;
        }
        // A word with nothing left once its punctuation is gone can't be looked for: it matches nothing.
        string Like(string words, string term) =>
            TidyTerm(term) is { Length: > 0 } tidy
                ? "(" + string.Join(" OR ", RetroMania.Core.Lists.GameListRules.WordForms(tidy).Select(f => $"{words} LIKE {Param("% " + f + " %")}")) + ")"
                : "0";
        // The words of each game are worked out once, in an inner query, and every term is then looked for in them.
        // Written straight into the WHERE, the tidying of the text ran again for every term of every game, which took
        // many seconds on a large library. "LIMIT -1" stops SQLite folding the inner query back into the outer one.
        var text = new List<string>();
        var needs = new HashSet<string>();
        string Column(string name)
        {
            needs.Add(name);
            return name;
        }

        if (rules.Platforms.Count > 0)
            clauses.Add($"g.PlatformId IN {Param(rules.Platforms)}");
        if (rules.ExcludePlatforms.Count > 0)
            clauses.Add($"g.PlatformId NOT IN {Param(rules.ExcludePlatforms)}");
        foreach (var group in rules.Groups)
        {
            var words = group.Field switch
            {
                RetroMania.Core.Lists.RuleField.Genre => Column("gw"),
                RetroMania.Core.Lists.RuleField.Title => Column("tw"),
                _ => Column("aw"),
            };
            var any = group.Terms.Select(t => Like(words, t)).ToList();
            if (group.WeakTerms.Count > 0)
            {
                // A weak word is enough in the series or genres, which say what a game is; anywhere else it takes two different ones.
                any.AddRange(group.WeakTerms.Select(t => Like(Column("sw"), t)));
                any.AddRange(group.WeakTerms.Select(t => Like(Column("gw"), t)));
                any.Add("(" + string.Join(" + ", group.WeakTerms.Select(t => Like(words, t))) + ") >= 2");
            }
            text.Add("(" + string.Join(" OR ", any) + ")");
        }
        // The games the AI's check took out. In blocks, to stay well inside the number of values one query may carry.
        foreach (var block in rules.Dropped.Chunk(500))
            clauses.Add($"g.Title NOT IN {Param(block)}");
        foreach (var term in rules.ExcludeTerms)
            text.Add($"NOT ({Like(Column("aw"), term)})");
        if (text.Count > 0)
        {
            var columns = new[] { ("gw", GenreWords), ("tw", TitleWords), ("sw", SeriesWords), ("aw", AllWords) }
                .Where(c => needs.Contains(c.Item1)).Select(c => $"{c.Item2} AS {c.Item1}");
            clauses.Add($"g.Id IN (SELECT Id FROM (SELECT g.Id, {string.Join(", ", columns)} FROM Game g LIMIT -1) WHERE {string.Join(" AND ", text)})");
        }
        if (rules.MinRating is { } rating)
            clauses.Add($"g.Rating >= {Param(rating)}");
        if (rules.YearFrom is { } from)
            clauses.Add($"g.Year >= {Param(from)}");
        if (rules.YearTo is { } to)
            clauses.Add($"g.Year <= {Param(to)}");
        if (rules.MinPlayers is { } players)
            clauses.Add($"g.Players >= {Param(players)}");
        if (rules.FavouritesOnly)
            clauses.Add("g.IsFavourite = 1");
        if (rules.Played == "played")
            clauses.Add("g.LastPlayed IS NOT NULL");
        else if (rules.Played == "not_played")
            clauses.Add("g.LastPlayed IS NULL");
    }

    // ---------- Intelligent lists ----------

    /// <summary>
    /// The games a list that asks for a rating leaves out only because they have none: they meet every other rule.
    /// By title, each once, in order. Empty for a list that asks for no rating.
    /// </summary>
    public IReadOnlyList<string> GetUnratedListTitles(RetroMania.Core.Lists.GameListRules rules)
    {
        if (rules.MinRating is null)
            return [];
        var clauses = new List<string> { "g.Rating IS NULL" };
        var args = new DynamicParameters();
        AddRuleClauses(rules with { MinRating = null }, clauses, args);
        using var c = Open();
        return c.Query<string>($"SELECT DISTINCT g.Title FROM Game g WHERE {string.Join(" AND ", clauses)} ORDER BY g.Title COLLATE NOCASE", args).AsList();
    }

    public IReadOnlyList<RetroMania.Core.Lists.GameListRecord> GetGameLists()
    {
        using var c = Open();
        return c.Query<RetroMania.Core.Lists.GameListRecord>("SELECT * FROM GameList ORDER BY SortOrder, Id").AsList();
    }

    public long AddGameList(string name, string prompt, string rules)
    {
        using var c = Open();
        return c.ExecuteScalar<long>(
            """
            INSERT INTO GameList (Name, Prompt, Rules, CreatedAt, SortOrder)
            VALUES (@name, @prompt, @rules, @now, COALESCE((SELECT MAX(SortOrder) + 1 FROM GameList), 0));
            SELECT last_insert_rowid();
            """, new { name, prompt, rules, now = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) });
    }

    public void UpdateGameList(long id, string name, string prompt, string rules)
    {
        using var c = Open();
        c.Execute("UPDATE GameList SET Name = @name, Prompt = @prompt, Rules = @rules WHERE Id = @id", new { id, name, prompt, rules });
    }

    public void DeleteGameList(long id)
    {
        using var c = Open();
        c.Execute("DELETE FROM GameList WHERE Id = @id", new { id });
    }

    /// <summary>The genres in the library and how many games have each, most common first, for the AI to choose from.</summary>
    public IReadOnlyList<(string Genre, int Games)> GetGenreCounts(int limit = 120)
    {
        using var c = Open();
        return c.Query<(string, int)>(
            """
            SELECT cat.Name, COUNT(*) FROM GameCategory gc JOIN Category cat ON cat.Id = gc.CategoryId
            WHERE cat.Kind = 'genre' AND gc.IsHidden = 0
            GROUP BY cat.Id ORDER BY COUNT(*) DESC LIMIT @limit
            """, new { limit }).AsList();
    }

    /// <summary>
    /// Turns "sonic hedge" into a prefix query: "sonic"* "hedge"*. With <paramref name="fields"/>, only those
    /// columns of the index are read; with none of them, there is nothing to read and so no query.
    /// </summary>
    public static string? ToFtsQuery(string? text, IReadOnlyList<string>? fields = null)
    {
        if (string.IsNullOrWhiteSpace(text) || fields is { Count: 0 })
            return null;
        var words = SearchWords(text);
        if (words.Count == 0)
            return null;
        static string Clean(string word) => new(word.Where(char.IsLetterOrDigit).ToArray());
        static string One(string word)
        {
            // "Pac-Man" is indexed as "pac" and "man": match those as well as "pacman".
            var parts = word.Split([.. word.Where(c => !char.IsLetterOrDigit(c)).Distinct()], StringSplitOptions.RemoveEmptyEntries);
            return parts.Length > 1
                ? $"(\"{Clean(word)}\"* OR ({string.Join(" AND ", parts.Select(p => $"\"{p}\"*"))}))"
                : $"\"{Clean(word)}\"*";
        }
        // "AND" is written out: left to be understood, it is a fault after a bracket, so "pac-man 2" found nothing.
        var all = string.Join(" AND ", words.Select(One));
        // "pac man" finds "Pacman": each pair of neighbouring words is also looked for run together.
        if (words.Count is >= 2 and <= 5)
        {
            var ways = new List<string> { $"({all})" };
            for (var i = 0; i + 1 < words.Count; i++)
            {
                var joined = words.Take(i).Select(One).Append($"\"{Clean(words[i])}{Clean(words[i + 1])}\"*").Concat(words.Skip(i + 2).Select(One));
                ways.Add($"({string.Join(" AND ", joined)})");
            }
            all = string.Join(" OR ", ways);
        }
        return fields is null ? all : $"{{{string.Join(' ', fields)}}} : ({all})";
    }

    /// <summary>The words of a search that have a letter or digit in them.</summary>
    private static List<string> SearchWords(string? text) =>
        (text ?? "").Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(w => w.Any(char.IsLetterOrDigit)).ToList();

    /// <summary>The games played most recently, newest first.</summary>
    public IReadOnlyList<GameRecord> GetRecentlyPlayed(int count)
    {
        using var c = Open();
        return c.Query<GameRecord>(
            $"SELECT {GameSelect} FROM Game g WHERE g.LastPlayed IS NOT NULL ORDER BY g.LastPlayed DESC LIMIT @count", new { count }).AsList();
    }

    /// <summary>The most recently played game, for the featured panel on Home.</summary>
    public GameRecord? GetLastPlayed()
    {
        using var c = Open();
        return c.QuerySingleOrDefault<GameRecord>(
            $"SELECT {GameSelect} FROM Game g WHERE g.LastPlayed IS NOT NULL ORDER BY g.LastPlayed DESC LIMIT 1");
    }

    /// <summary>
    /// The same game on other machines in the library, one for each machine (the copy with box art where
    /// there is a choice), in the catalogue's order of machines. Names are compared loosely, so "The Legend
    /// of Zelda" and "Legend of Zelda, The" are one game; regions and revisions don't count.
    /// </summary>
    public IReadOnlyList<GameRecord> GetAlsoOn(GameRecord game, int count = 6)
    {
        if (Platforms.PlatformCatalog.Find(game.PlatformId) is { IsReading: true })
            return [];
        var key = Metadata.TitleMatch.Key(game.Title, numerals: true);
        if (key.Length < 2)
            return [];
        // Narrowed in the database by how the name starts (with and without a leading "The"), then compared properly.
        // A name may open with a mark ("'Nam 1965-1975", "...A Personal Nightmare"): the letters after it are what count.
        var starts = new[] { game.SortTitle, game.Title }
            .Select(t => new string(t.Trim().ToLowerInvariant().SkipWhile(ch => !char.IsLetterOrDigit(ch))
                .TakeWhile(ch => char.IsLetterOrDigit(ch) || ch == ' ').Take(3).ToArray()).TrimEnd())
            .Where(s => s.Length > 0).Distinct().ToList();
        if (starts.Count == 0)
            return [];
        var args = new DynamicParameters();
        args.Add("id", game.Id);
        args.Add("platform", game.PlatformId);
        args.Add("extras", Platforms.PlatformCatalog.All.Where(p => p.IsReading).Select(p => p.Id).ToList());
        var like = new List<string>();
        for (var i = 0; i < starts.Count; i++)
        {
            like.Add($"g.SortTitle LIKE @start{i} OR g.Title LIKE @start{i} OR g.Title LIKE @the{i}");
            // "_" stands for one character, so a mark or two before the letters still matches.
            like.Add($"g.Title LIKE @mark{i} OR g.Title LIKE @marks{i} OR g.Title LIKE @dots{i}");
            args.Add($"start{i}", starts[i] + "%");
            args.Add($"the{i}", "the " + starts[i] + "%");
            args.Add($"mark{i}", "_" + starts[i] + "%");
            args.Add($"marks{i}", "__" + starts[i] + "%");
            args.Add($"dots{i}", "___" + starts[i] + "%");
        }
        using var c = Open();
        var order = Platforms.PlatformCatalog.All.Select((p, i) => (p.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var ids = c.Query<(long Id, string PlatformId, string Title, bool HasBox)>(
                "SELECT g.Id, g.PlatformId, g.Title, EXISTS (SELECT 1 FROM Media m WHERE m.GameId = g.Id AND m.Type = 'boxfront') AS HasBox " +
                $"FROM Game g WHERE g.Id <> @id AND g.PlatformId <> @platform AND g.PlatformId NOT IN @extras AND ({string.Join(" OR ", like)})", args)
            .Where(g => Metadata.TitleMatch.Key(g.Title, numerals: true) == key)
            .GroupBy(g => g.PlatformId)
            .Select(g => g.OrderByDescending(x => x.HasBox).ThenBy(x => x.Id).First())
            .OrderBy(g => order.GetValueOrDefault(g.PlatformId, int.MaxValue))
            .Take(count)
            .Select(g => g.Id)
            .ToList();
        if (ids.Count == 0)
            return [];
        var found = c.Query<GameRecord>($"SELECT {GameSelect} FROM Game g WHERE g.Id IN @ids", new { ids }).ToDictionary(g => g.Id);
        return ids.Where(found.ContainsKey).Select(id => found[id]).ToList();
    }

    /// <summary>
    /// Up to <paramref name="count"/> games in the library most like this one (see <see cref="SimilarGames"/>),
    /// best first. Looks among games only: not the magazines, books, soundtracks and videos.
    /// </summary>
    public IReadOnlyList<GameRecord> GetSimilarGames(GameRecord game, int count = SimilarGames.Shown)
    {
        if (Platforms.PlatformCatalog.Find(game.PlatformId) is { IsReading: true })
            return [];
        var genres = SplitList(game.Genre).Distinct(StringComparer.OrdinalIgnoreCase).Take(8).ToList();
        var series = string.IsNullOrWhiteSpace(game.Series) ? null : game.Series.Trim();
        if (genres.Count == 0 && series is null)
            return [];

        var args = new DynamicParameters();
        args.Add("id", game.Id);
        args.Add("series", series);
        args.Add("extras", Platforms.PlatformCatalog.All.Where(p => p.IsReading).Select(p => p.Id).ToList());
        var alike = new List<string> { "(@series IS NOT NULL AND g.Series = @series COLLATE NOCASE)" };
        for (var i = 0; i < genres.Count; i++)
        {
            alike.Add($"g.Genre LIKE @genre{i} ESCAPE '|'");
            args.Add($"genre{i}", "%" + genres[i].Replace("|", "||").Replace("%", "|%").Replace("_", "|_") + "%");
        }
        using var c = Open();
        var candidates = c.Query<SimilarCandidate>(
            "SELECT g.Id, g.PlatformId, g.SortTitle, g.Genre, g.Series, g.Year, g.Players, g.Rating, g.Developer, " +
            "EXISTS (SELECT 1 FROM Media m WHERE m.GameId = g.Id AND m.Type = 'boxfront') AS HasBox " +
            $"FROM Game g WHERE g.Id <> @id AND g.PlatformId NOT IN @extras AND ({string.Join(" OR ", alike)})", args);
        var shortlist = SimilarGames.Shortlist(game, candidates, Math.Max(count, SimilarGames.Shortlisted));
        if (shortlist.Count == 0)
            return [];
        // The closest by series, genre and the rest are then compared by what their descriptions say.
        var words = c.Query<(long Id, string? Description)>("SELECT Id, Description FROM Game WHERE Id IN @ids", new { ids = shortlist.Select(x => x.Id) })
            .ToDictionary(x => x.Id, x => x.Description);
        var ids = SimilarGames.PickByText(game, shortlist, words, count);
        var found = c.Query<GameRecord>($"SELECT {GameSelect} FROM Game g WHERE g.Id IN @ids", new { ids }).ToDictionary(g => g.Id);
        return ids.Where(found.ContainsKey).Select(id => found[id]).ToList();
    }

    /// <summary>
    /// Gaming Ideas: up to <paramref name="count"/> unplayed games that fit how the user plays (see
    /// <see cref="GamingIdeas"/>), best first, with what the picks go by in words. With
    /// <paramref name="among"/>, only games that query finds are offered.
    /// </summary>
    public (IReadOnlyList<GameRecord> Games, string Basis) GetGamingIdeas(int count, GameQuery? among = null, DateTime? nowUtc = null)
    {
        using var c = Open();
        HashSet<long>? allowed = null;
        if (among is not null)
        {
            var (where, args) = BuildWhere(among);
            allowed = c.Query<long>($"SELECT g.Id FROM Game g {where}", args).ToHashSet();
        }
        var library = c.Query<IdeaCandidate>(
            "SELECT g.Id, g.PlatformId, g.SortTitle, g.Genre, g.Series, g.Year, g.Rating, g.Developer, g.PlayCount, g.PlaySeconds, " +
            "g.IsFavourite, g.LastPlayed, EXISTS (SELECT 1 FROM Media m WHERE m.GameId = g.Id AND m.Type = 'boxfront') AS HasBox FROM Game g");
        var ideas = GamingIdeas.Pick(library, count, nowUtc ?? DateTime.UtcNow, allowed is null ? null : allowed.Contains);
        if (ideas.Ids.Count == 0)
            return ([], ideas.Basis);
        var found = c.Query<GameRecord>($"SELECT {GameSelect} FROM Game g WHERE g.Id IN @ids", new { ids = ideas.Ids }).ToDictionary(g => g.Id);
        return (ideas.Ids.Where(found.ContainsKey).Select(id => found[id]).ToList(), ideas.Basis);
    }

    public GameRecord? GetGame(long id)
    {
        using var c = Open();
        return c.QuerySingleOrDefault<GameRecord>(
            $"SELECT {GameSelect} FROM Game g WHERE g.Id = @id",
            new { id });
    }

    /// <summary>The first file of every game Retro Mania starts itself (not store games or collections with their own launcher), for checking it is still there.</summary>
    public IReadOnlyList<FirstFile> GetFirstFiles()
    {
        using var c = Open();
        return c.Query<FirstFile>("""
            SELECT g.Id AS GameId, g.Title, g.PlatformId, f.RootId, f.RelativePath
            FROM Game g JOIN GameFile f ON f.Id = (
                SELECT x.Id FROM GameFile x WHERE x.GameId = g.Id ORDER BY COALESCE(x.DiscNumber, 0), x.RelativePath LIMIT 1)
            WHERE g.Emulator IS NULL
            """).AsList();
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
        return c.Query<(long RootId, string RelativePath)>("SELECT RootId, RelativePath FROM GameFile UNION ALL SELECT RootId, RelativePath FROM RemovedFile")
                .Select(r => FileKey(r.RootId, r.RelativePath))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public HashSet<string> GetKnownCrcs()
    {
        using var c = Open();
        return c.Query<string>("SELECT Crc32 FROM GameFile WHERE Crc32 IS NOT NULL").ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Marks the games owning files with these fingerprints as modern retro games.</summary>
    public void MarkModern(IReadOnlyList<string> crcs)
    {
        if (crcs.Count == 0)
            return;
        using var c = Open();
        c.Execute("UPDATE Game SET IsModern = 1 WHERE Id IN (SELECT GameId FROM GameFile WHERE Crc32 IN @crcs)", new { crcs });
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
                                  Description, Serial, AddedAt, Emulator, Core, DbName, IsModern, Chipset)
                VALUES (@PlatformId, @Title, @SortTitle, @Region, @Tags, @Year, @Publisher, @Developer, @Genre, @Players,
                        @Description, @Serial, @AddedAt, @Emulator, @Core, @DbName, @IsModern, @Chipset);
                SELECT last_insert_rowid();
                """, game, tx);
            RebuildAutoCategories(c, tx, game);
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

    /// <summary>A platform's games by serial (for arcade games, the MAME set name).</summary>
    public Dictionary<string, GameRecord> GetGamesBySerial(string platformId)
    {
        using var c = Open();
        return c.Query<GameRecord>("SELECT Id, Serial, PlayCount, IsFavourite, Title, Tags, PlaySeconds, LastPlayed FROM Game WHERE PlatformId = @platformId AND Serial IS NOT NULL", new { platformId })
            .GroupBy(g => g.Serial!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
    }

    /// <summary>
    /// Keeps a store game in step with its store: its name, whether it is installed (kept in Tags), and the
    /// store's own play time when that is more than Retro Mania has counted.
    /// </summary>
    public void UpdateStoreGames(IReadOnlyCollection<GameRecord> games)
    {
        if (games.Count == 0)
            return;
        using var c = Open();
        using var tx = c.BeginTransaction();
        foreach (var g in games)
        {
            c.Execute(
                """
                UPDATE Game SET Title = CASE WHEN IsEdited = 1 THEN Title ELSE @Title END,
                    SortTitle = CASE WHEN IsEdited = 1 THEN SortTitle ELSE @SortTitle END, Tags = @Tags,
                    PlaySeconds = MAX(PlaySeconds, @PlaySeconds),
                    LastPlayed = CASE WHEN @LastPlayed IS NOT NULL AND (LastPlayed IS NULL OR LastPlayed < @LastPlayed) THEN @LastPlayed ELSE LastPlayed END
                WHERE Id = @Id
                """, g, tx);
        }
        tx.Commit();
    }

    /// <summary>Updates what MAME's list says about arcade games, keeping anything looked up online.</summary>
    public void UpdateArcadeInfo(IReadOnlyCollection<GameRecord> games)
    {
        if (games.Count == 0)
            return;
        using var c = Open();
        using var tx = c.BeginTransaction();
        foreach (var g in games)
        {
            c.Execute(
                """
                UPDATE Game SET Tags = @Tags, DbName = @DbName, Region = @Region, Chipset = @Chipset,
                    Year = COALESCE(Year, @Year), Publisher = COALESCE(Publisher, @Publisher),
                    Genre = COALESCE(Genre, @Genre), Players = COALESCE(Players, @Players)
                WHERE Id = @Id
                """, g, tx);
        }
        tx.Commit();
    }

    // ---------- Duplicates ----------

    /// <summary>
    /// Reads the names of games imported before nested brackets and short region codes were understood again:
    /// "DuckTales]" becomes "DuckTales" and region "U" becomes "USA". Returns how many games changed.
    /// </summary>
    public int RepairNames()
    {
        using var c = Open();
        var rows = c.Query<(long Id, string Title, string? Region, string? Tags, string RelativePath)>(
            """
            SELECT g.Id, g.Title, g.Region, g.Tags, MIN(f.RelativePath) FROM Game g JOIN GameFile f ON f.GameId = g.Id
            WHERE g.DbName IS NULL AND g.Emulator IS NULL AND g.IsEdited = 0 AND g.PlatformId NOT IN ('arcade', 'dos')
              AND (g.Title LIKE '%]%' OR g.Title LIKE '%)%' OR length(g.Region) <= 3)
            GROUP BY g.Id
            """).AsList();
        using var tx = c.BeginTransaction();
        var changed = 0;
        foreach (var r in rows)
        {
            var name = RetroMania.Core.Import.GameName.Parse(Path.GetFileNameWithoutExtension(r.RelativePath));
            var title = r.Title.Contains(']') || r.Title.Contains(')') ? name.Title : r.Title;
            var region = name.Region ?? RetroMania.Core.Import.GameName.NormalizeRegion(r.Region);
            var tags = r.Title.Contains(']') || r.Title.Contains(')') ? name.Tags : r.Tags;
            if (title == r.Title && region == r.Region && tags == r.Tags)
                continue;
            changed += c.Execute("UPDATE Game SET Title = @title, SortTitle = @sort, Region = @region, Tags = @tags WHERE Id = @Id",
                new { r.Id, title, sort = RetroMania.Core.Import.GameName.MakeSortTitle(title), region, tags }, tx);
        }
        tx.Commit();
        return changed;
    }

    /// <summary>Every game (or one machine's), with its first file's name, for finding duplicates.</summary>
    public IReadOnlyList<RetroMania.Core.Library.DuplicateCandidate> GetGamesForDuplicates(string? platformId)
    {
        using var c = Open();
        var games = c.Query<GameRecord>(
            "SELECT * FROM Game WHERE @platformId IS NULL OR PlatformId = @platformId", new { platformId }).AsList();
        var first = c.Query<(long GameId, string RelativePath)>(
                "SELECT GameId, MIN(RelativePath) FROM GameFile GROUP BY GameId")
            .ToDictionary(f => f.GameId, f => f.RelativePath);
        return games.Select(g => new RetroMania.Core.Library.DuplicateCandidate(g,
            first.TryGetValue(g.Id, out var path) ? Path.GetFileName(path) : null)).ToList();
    }

    /// <summary>
    /// Joins games that are really the disks of one game: the others' files move to <paramref name="keepId"/>,
    /// each file gets its disk number, play counts are added up, and the other entries go.
    /// </summary>
    public void JoinGames(long keepId, IReadOnlyCollection<long> otherIds, IReadOnlyDictionary<long, int> discByFileId)
    {
        if (otherIds.Count == 0)
            return;
        using var c = Open();
        using var tx = c.BeginTransaction();
        c.Execute(
            """
            UPDATE Game SET
                PlayCount = PlayCount + (SELECT IFNULL(SUM(PlayCount), 0) FROM Game WHERE Id IN @otherIds),
                PlaySeconds = PlaySeconds + (SELECT IFNULL(SUM(PlaySeconds), 0) FROM Game WHERE Id IN @otherIds),
                IsFavourite = MAX(IsFavourite, (SELECT IFNULL(MAX(IsFavourite), 0) FROM Game WHERE Id IN @otherIds))
            WHERE Id = @keepId
            """, new { keepId, otherIds }, tx);
        c.Execute("UPDATE GameFile SET GameId = @keepId WHERE GameId IN @otherIds", new { keepId, otherIds }, tx);
        foreach (var (fileId, disc) in discByFileId)
            c.Execute("UPDATE GameFile SET DiscNumber = @disc WHERE Id = @fileId", new { fileId, disc }, tx);
        c.Execute("DELETE FROM Game WHERE Id IN @otherIds", new { otherIds }, tx);
        tx.Commit();
    }

    /// <summary>Takes games out as duplicates, keeping each one's record and files so it can be brought back.</summary>
    public int RemoveDuplicates(IReadOnlyList<(GameRecord Game, string KeptTitle)> games)
    {
        if (games.Count == 0)
            return 0;
        using var c = Open();
        using var tx = c.BeginTransaction();
        var now = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
        foreach (var (game, kept) in games)
        {
            var files = c.Query<GameFileRecord>("SELECT * FROM GameFile WHERE GameId = @Id", game, tx).AsList();
            var id = c.ExecuteScalar<long>(
                """
                INSERT INTO RemovedGame (PlatformId, Title, Region, KeptTitle, RemovedAt, Game, Files)
                VALUES (@PlatformId, @Title, @Region, @kept, @now, @json, @files);
                SELECT last_insert_rowid();
                """,
                new
                {
                    game.PlatformId,
                    game.Title,
                    game.Region,
                    kept,
                    now,
                    json = System.Text.Json.JsonSerializer.Serialize(game),
                    files = RetroMania.Core.Library.Duplicates.FilesJson(files)
                }, tx);
            foreach (var f in files)
                c.Execute("INSERT INTO RemovedFile (RemovedId, RootId, RelativePath) VALUES (@id, @RootId, @RelativePath)",
                    new { id, f.RootId, f.RelativePath }, tx);
            c.Execute("DELETE FROM Game WHERE Id = @Id", game, tx);
        }
        tx.Commit();
        return games.Count;
    }

    public IReadOnlyList<RemovedGameRecord> GetRemovedGames(string? platformId = null)
    {
        using var c = Open();
        return c.Query<RemovedGameRecord>(
            "SELECT * FROM RemovedGame WHERE @platformId IS NULL OR PlatformId = @platformId ORDER BY PlatformId, Title",
            new { platformId }).AsList();
    }

    public int CountRemovedGames()
    {
        using var c = Open();
        return c.ExecuteScalar<int>("SELECT COUNT(*) FROM RemovedGame");
    }

    /// <summary>Puts removed duplicates back in the library, as new games whose artwork and info are looked up again.</summary>
    public int RestoreRemovedGames(string? platformId = null)
    {
        var removed = GetRemovedGames(platformId);
        var games = new List<(GameRecord, IReadOnlyList<GameFileRecord>)>();
        foreach (var r in removed)
        {
            if (System.Text.Json.JsonSerializer.Deserialize<GameRecord>(r.Game) is not { } game)
                continue;
            game.Id = 0;
            game.MetaState = 0;
            var files = RetroMania.Core.Library.Duplicates.ParseFiles(r.Files);
            foreach (var f in files)
                f.Id = 0;
            games.Add((game, files));
        }
        using (var c = Open())
        {
            foreach (var chunk in removed.Select(r => r.Id).Chunk(500))
            {
                c.Execute("DELETE FROM RemovedFile WHERE RemovedId IN @chunk", new { chunk });
                c.Execute("DELETE FROM RemovedGame WHERE Id IN @chunk", new { chunk });
            }
        }
        return AddGames(games);
    }

    /// <summary>Every picture, thumbnail and video path some game still uses.</summary>
    public HashSet<string> GetMediaFilesInUse()
    {
        using var c = Open();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (file, thumb) in c.Query<(string, string?)>("SELECT File, Thumb FROM Media"))
        {
            used.Add(file);
            if (thumb is not null)
                used.Add(thumb);
        }
        return used;
    }

    /// <summary>Removes games with their files, artwork records, play history and categories.</summary>
    public int DeleteGames(IReadOnlyCollection<long> ids)
    {
        if (ids.Count == 0)
            return 0;
        using var c = Open();
        using var tx = c.BeginTransaction();
        var removed = 0;
        foreach (var chunk in ids.Chunk(500))
            removed += c.Execute("DELETE FROM Game WHERE Id IN @chunk", new { chunk }, tx);
        tx.Commit();
        return removed;
    }

    public void SetFavourite(long gameId, bool favourite)
    {
        using var c = Open();
        c.Execute("UPDATE Game SET IsFavourite = @favourite WHERE Id = @gameId", new { gameId, favourite });
    }

    /// <summary>The games played between two moments (either may be open), with the seconds spent on each then and its last session.</summary>
    public IReadOnlyDictionary<long, (long Seconds, string Last)> GetPlayBetween(DateTime? fromUtc, DateTime? beforeUtc)
    {
        using var c = Open();
        var from = (fromUtc ?? DateTime.MinValue).ToString("o", CultureInfo.InvariantCulture);
        var before = (beforeUtc ?? DateTime.MaxValue).ToString("o", CultureInfo.InvariantCulture);
        return c.Query<(long GameId, long Seconds, string Last)>(
                "SELECT GameId, SUM(Seconds), MAX(StartedAt) FROM PlaySession WHERE StartedAt >= @from AND StartedAt < @before GROUP BY GameId",
                new { from, before })
            .ToDictionary(r => r.GameId, r => (r.Seconds, r.Last));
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

    /// <summary>Every play session with the game's machine and first file name, for another PC to match (see SaveSync).</summary>
    public IReadOnlyList<RetroMania.Core.Library.SyncedSession> GetSyncSessions()
    {
        using var c = Open();
        var rows = c.Query<RetroMania.Core.Library.SyncedSession>(
            """
            SELECT g.PlatformId, (SELECT f.RelativePath FROM GameFile f WHERE f.GameId = g.Id ORDER BY f.Id LIMIT 1) AS File,
                   s.StartedAt, s.Seconds, s.Emulator
            FROM PlaySession s
            JOIN Game g ON g.Id = s.GameId
            ORDER BY s.StartedAt, s.Id
            """).AsList();
        rows.RemoveAll(r => string.IsNullOrEmpty(r.File));
        foreach (var r in rows)
            r.File = Path.GetFileName(r.File.Replace('\\', '/'));
        return rows;
    }

    /// <summary>
    /// Adds play sessions from another PC to the games here that match them (same machine, same file name).
    /// A session already here (same game, same start) is left alone. Returns how many were added.
    /// </summary>
    public int AddSyncedSessions(IReadOnlyList<RetroMania.Core.Library.SyncedSession> sessions)
    {
        if (sessions.Count == 0)
            return 0;
        using var c = Open();
        var games = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in c.Query<(long GameId, string PlatformId, string RelativePath)>(
                     "SELECT f.GameId, g.PlatformId, f.RelativePath FROM GameFile f JOIN Game g ON g.Id = f.GameId ORDER BY f.Id DESC"))
            games[f.PlatformId + "|" + Path.GetFileName(f.RelativePath.Replace('\\', '/'))] = f.GameId;
        using var tx = c.BeginTransaction();
        var added = 0;
        foreach (var s in sessions)
        {
            if (s.Seconds < 0 || !games.TryGetValue(s.PlatformId + "|" + s.File, out var gameId)
                || !DateTime.TryParse(s.StartedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _))
                continue;
            if (c.ExecuteScalar<long>("SELECT COUNT(*) FROM PlaySession WHERE GameId = @gameId AND StartedAt = @StartedAt", new { gameId, s.StartedAt }, tx) > 0)
                continue;
            c.Execute("INSERT INTO PlaySession (GameId, StartedAt, Seconds, Emulator) VALUES (@gameId, @StartedAt, @Seconds, @Emulator)",
                new { gameId, s.StartedAt, s.Seconds, s.Emulator }, tx);
            c.Execute(
                """
                UPDATE Game SET PlayCount = PlayCount + 1, PlaySeconds = PlaySeconds + @Seconds,
                    LastPlayed = CASE WHEN LastPlayed IS NULL OR LastPlayed < @StartedAt THEN @StartedAt ELSE LastPlayed END
                WHERE Id = @gameId
                """, new { gameId, s.Seconds, s.StartedAt }, tx);
            added++;
        }
        tx.Commit();
        return added;
    }

    /// <summary>Every time a game was played, oldest first, for the Summary screen.</summary>
    public IReadOnlyList<RetroMania.Core.Library.PlayedSession> GetPlayedSessions()
    {
        using var c = Open();
        return c.Query<RetroMania.Core.Library.PlayedSession>(
            """
            SELECT s.GameId, g.Title, g.PlatformId, g.Genre, g.Year, s.StartedAt, s.Seconds
            FROM PlaySession s
            JOIN Game g ON g.Id = s.GameId
            ORDER BY s.StartedAt
            """).AsList();
    }

    // ---------- Metadata and artwork ----------

    /// <summary>Games still waiting for artwork and info: recently played and favourites first.</summary>
    /// <summary>Saves the game's own emulator, core and display choices (null means the platform default).</summary>
    public void SaveGameSetup(long gameId, string? emulator, string? core, string? display)
    {
        using var c = Open();
        c.Execute("UPDATE Game SET Emulator = @emulator, Core = @core, Display = @display WHERE Id = @gameId",
            new { gameId, emulator, core, display });
    }

    // ---------- BIOS ----------

    public IReadOnlyList<BiosFileRecord> GetBiosFiles()
    {
        using var c = Open();
        return c.Query<BiosFileRecord>("SELECT * FROM BiosFile ORDER BY FileName").ToList();
    }

    public void SaveBiosFile(BiosFileRecord file)
    {
        using var c = Open();
        c.Execute(
            """
            INSERT INTO BiosFile (Md5, FileName, Size, SourcePath, AddedAt)
            VALUES (@Md5, @FileName, @Size, @SourcePath, @AddedAt)
            ON CONFLICT(Md5) DO UPDATE SET FileName = excluded.FileName, Size = excluded.Size,
                SourcePath = excluded.SourcePath, AddedAt = excluded.AddedAt
            """, file);
    }

    public IReadOnlyList<GameRecord> GetMetadataQueue(int limit, IReadOnlyCollection<long>? skip = null)
    {
        using var c = Open();
        var list = c.Query<GameRecord>(
            $"""
            SELECT {GameSelect} FROM Game g WHERE g.MetaState = 0
            ORDER BY g.LastPlayed IS NULL, g.LastPlayed DESC, g.IsFavourite DESC, g.SortTitle
            LIMIT @limit
            """, new { limit = limit + (skip?.Count ?? 0) }).AsList();
        if (skip is { Count: > 0 })
            list.RemoveAll(g => skip.Contains(g.Id));
        return list.Count > limit ? list.GetRange(0, limit) : list;
    }

    /// <summary>For each platform, how many of its games still wait for artwork and info.</summary>
    public IReadOnlyList<PlatformCount> GetPendingMetadataByPlatform()
    {
        using var c = Open();
        return c.Query<PlatformCount>("SELECT PlatformId, COUNT(*) AS Games FROM Game WHERE MetaState = 0 GROUP BY PlatformId ORDER BY COUNT(*) DESC").AsList();
    }

    public (int Pending, int Done, int NotFound) GetMetadataCounts()
    {
        var (pending, done, notFound, _) = GetMetadataCountsWithSkipped();
        return (pending, done, notFound);
    }

    public (int Pending, int Done, int NotFound, int Skipped) GetMetadataCountsWithSkipped()
    {
        using var c = Open();
        var rows = c.Query<(long State, long Count)>("SELECT MetaState, COUNT(*) FROM Game GROUP BY MetaState").ToList();
        int Of(int state) => (int)rows.Where(r => r.State == state).Sum(r => r.Count);
        return (Of(MetadataState.Pending), Of(MetadataState.Done), Of(MetadataState.NotFound), Of(MetadataState.Skipped));
    }

    /// <summary>Remembers which RetroAchievements game this is (0 for none) and how it was found.</summary>
    public void SetRaMatch(long gameId, long raGameId, string match)
    {
        using var c = Open();
        c.Execute("UPDATE Game SET RaGameId = @raGameId, RaMatch = @match WHERE Id = @gameId", new { gameId, raGameId, match });
    }

    /// <summary>Fills in details the game doesn't have yet, leaving anything it has alone.</summary>
    public void FillMissingInfo(long gameId, string? developer, string? publisher, string? genre, int? year)
    {
        using var c = Open();
        c.Execute(
            """
            UPDATE Game SET Developer = COALESCE(NULLIF(Developer, ''), @developer), Publisher = COALESCE(NULLIF(Publisher, ''), @publisher),
                Genre = COALESCE(NULLIF(Genre, ''), @genre), Year = COALESCE(Year, @year)
            WHERE Id = @gameId
            """, new { gameId, developer, publisher, genre, year });
    }

    /// <summary>Stops every game still waiting for artwork from being looked up, until the user asks again. Returns how many.</summary>
    public int SkipPendingMetadata()
    {
        using var c = Open();
        return c.Execute("UPDATE Game SET MetaState = 3 WHERE MetaState = 0");
    }

    /// <summary>
    /// Puts the games set aside by a cancelled download back in the queue. Cancelling stops the downloads for
    /// now, not for good: without this a game set aside stayed without artwork until it was asked for by hand.
    /// Returns how many.
    /// </summary>
    public int ResumeSkippedMetadata()
    {
        using var c = Open();
        return c.Execute("UPDATE Game SET MetaState = 0 WHERE MetaState = 3");
    }

    /// <summary>
    /// Queues one platform's games (or every game) for a look-up: those cancelled before they were looked up, those
    /// nothing was found for, and with <paramref name="everything"/> those already done too, to fill in what is missing.
    /// </summary>
    public int QueueMetadata(string? platformId, bool everything)
    {
        using var c = Open();
        var states = everything ? "MetaState <> 0" : "MetaState IN (2, 3)";
        return platformId is null
            ? c.Execute($"UPDATE Game SET MetaState = 0 WHERE {states}")
            : c.Execute($"UPDATE Game SET MetaState = 0 WHERE {states} AND PlatformId = @platformId", new { platformId });
    }

    public IReadOnlyList<MediaRecord> GetMedia(long gameId)
    {
        using var c = Open();
        return c.Query<MediaRecord>("SELECT * FROM Media WHERE GameId = @gameId", new { gameId }).AsList();
    }

    /// <summary>Saves fetched info and artwork for one game, and rebuilds its automatic categories.</summary>
    public void SaveMetadata(GameRecord game, IReadOnlyList<MediaRecord> media)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        game.MetaUpdatedAt = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
        // Details the user edited by hand stay as they wrote them; the look-up still records what it found.
        if (c.QuerySingleOrDefault<GameRecord>("SELECT * FROM Game WHERE Id = @Id AND IsEdited = 1", new { game.Id }, tx) is { } kept)
        {
            // What they wrote stays; what they left empty can still be filled in.
            if (kept.Description is not null)
                game.InfoSource = kept.InfoSource;
            (game.Year, game.Publisher, game.Developer, game.Genre) =
                (kept.Year ?? game.Year, kept.Publisher ?? game.Publisher, kept.Developer ?? game.Developer, kept.Genre ?? game.Genre);
            (game.Players, game.Description, game.Series) = (kept.Players ?? game.Players, kept.Description ?? game.Description, kept.Series ?? game.Series);
            game.IsEdited = true;
        }
        c.Execute(
            """
            UPDATE Game SET Year = @Year, Publisher = @Publisher, Developer = @Developer, Genre = @Genre, Players = @Players,
                Description = @Description, Series = @Series, Rating = @Rating, DbName = @DbName, MetaState = @MetaState,
                MetaUpdatedAt = @MetaUpdatedAt, IgdbId = @IgdbId, ScreenScraperId = @ScreenScraperId, InfoSource = @InfoSource
            WHERE Id = @Id
            """, game, tx);
        foreach (var m in media)
        {
            m.GameId = game.Id;
            c.Execute(
                """
                INSERT INTO Media (GameId, Type, File, Thumb, Source, Width, Height)
                VALUES (@GameId, @Type, @File, @Thumb, @Source, @Width, @Height)
                ON CONFLICT (GameId, Type) DO UPDATE SET File = excluded.File, Thumb = excluded.Thumb,
                    Source = excluded.Source, Width = excluded.Width, Height = excluded.Height
                    WHERE Media.Source <> 'you' OR excluded.Source = 'you'
                """, m, tx);
        }
        RebuildAutoCategories(c, tx, game);
        tx.Commit();
    }

    /// <summary>
    /// Saves details the user edited by hand, and marks the game so look-ups and store syncs leave them alone.
    /// </summary>
    public void SaveEdits(GameRecord game)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        game.IsEdited = true;
        // A game nothing was found for, or still waiting, now has its details.
        game.MetaState = MetadataState.Done;
        c.Execute(
            """
            UPDATE Game SET Title = @Title, SortTitle = @SortTitle, Year = @Year, Publisher = @Publisher, Developer = @Developer,
                Genre = @Genre, Players = @Players, Description = @Description, IsEdited = 1, MetaState = @MetaState,
                InfoSource = CASE WHEN IFNULL(Description, '') = IFNULL(@Description, '') THEN InfoSource
                                  WHEN IFNULL(@Description, '') = '' THEN NULL ELSE 'you' END
            WHERE Id = @Id
            """, game, tx);
        RebuildAutoCategories(c, tx, game);
        tx.Commit();
    }

    /// <summary>Takes one kind of picture, or the video, off a game. The file stays on disk: other games may share it.</summary>
    public void DeleteMedia(long gameId, string type)
    {
        using var c = Open();
        c.Execute("DELETE FROM Media WHERE GameId = @gameId AND Type = @type", new { gameId, type });
    }

    /// <summary>
    /// Undoes hand edits: the game's own pictures and video go, and it is queued to be looked up again, which
    /// writes over the details.
    /// </summary>
    public void ClearEdits(long gameId)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        c.Execute("DELETE FROM Media WHERE GameId = @gameId AND Source = 'you'", new { gameId }, tx);
        c.Execute("UPDATE Game SET IsEdited = 0, MetaState = 0 WHERE Id = @gameId", new { gameId }, tx);
        tx.Commit();
    }

    /// <summary>Every game's id and platform, for passes over the whole library.</summary>
    public IReadOnlyList<(long Id, string PlatformId)> GetGameIds()
    {
        using var c = Open();
        return c.Query<(long, string)>("SELECT Id, PlatformId FROM Game ORDER BY Id").ToList();
    }

    /// <summary>The media types each game already has.</summary>
    public Dictionary<long, HashSet<string>> GetMediaTypesByGame()
    {
        using var c = Open();
        var result = new Dictionary<long, HashSet<string>>();
        foreach (var (gameId, type) in c.Query<(long, string)>("SELECT GameId, Type FROM Media"))
        {
            if (!result.TryGetValue(gameId, out var set))
                result[gameId] = set = new HashSet<string>(StringComparer.Ordinal);
            set.Add(type);
        }
        return result;
    }

    /// <summary>Adds or replaces media for a game without touching its other info.</summary>
    public void SaveMedia(long gameId, IReadOnlyList<MediaRecord> media)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        foreach (var m in media)
        {
            m.GameId = gameId;
            c.Execute(
                """
                INSERT INTO Media (GameId, Type, File, Thumb, Source, Width, Height)
                VALUES (@GameId, @Type, @File, @Thumb, @Source, @Width, @Height)
                ON CONFLICT (GameId, Type) DO UPDATE SET File = excluded.File, Thumb = excluded.Thumb,
                    Source = excluded.Source, Width = excluded.Width, Height = excluded.Height
                    WHERE Media.Source <> 'you' OR excluded.Source = 'you'
                """, m, tx);
        }
        tx.Commit();
    }

    /// <summary>Queues games for another metadata pass: one game, or every game nothing was found for.</summary>
    public int ResetMetadata(long? gameId = null)
    {
        using var c = Open();
        return gameId is { } id
            ? c.Execute("UPDATE Game SET MetaState = 0 WHERE Id = @id", new { id })
            : c.Execute("UPDATE Game SET MetaState = 0 WHERE MetaState = 2");
    }

    /// <summary>
    /// Queues the games of these machines or stores to be looked up again: all of them, or with
    /// <paramref name="missingOnly"/> those with no description or no picture or video. Returns how many.
    /// </summary>
    public int RequeueGames(IReadOnlyCollection<string> platformIds, bool missingOnly)
    {
        if (platformIds.Count == 0)
            return 0;
        using var c = Open();
        var missing = missingOnly
            ? " AND (IFNULL(Description, '') = '' OR NOT EXISTS (SELECT 1 FROM Media m WHERE m.GameId = Game.Id))"
            : "";
        return c.Execute($"UPDATE Game SET MetaState = 0 WHERE MetaState <> 0 AND PlatformId IN @platformIds{missing}", new { platformIds });
    }

    /// <summary>Amiga games whose chipset hasn't been worked out, each with its first file.</summary>
    public IReadOnlyList<(long Id, string? Tags, string? DbName, long RootId, string RelativePath)> GetAmigaGamesWithoutChipset()
    {
        using var c = Open();
        return c.Query<(long, string?, string?, long, string)>(
            """
            SELECT g.Id, g.Tags, g.DbName, f.RootId, f.RelativePath
            FROM Game g JOIN GameFile f ON f.Id = (SELECT MIN(Id) FROM GameFile WHERE GameId = g.Id)
            WHERE g.PlatformId = 'amiga' AND g.Chipset IS NULL
            """).AsList();
    }

    public void SetChipsets(IReadOnlyCollection<(long Id, string Chipset)> games)
    {
        if (games.Count == 0)
            return;
        using var c = Open();
        using var tx = c.BeginTransaction();
        foreach (var (id, chipset) in games)
            c.Execute("UPDATE Game SET Chipset = @chipset WHERE Id = @id", new { id, chipset }, tx);
        tx.Commit();
    }

    /// <summary>Queues every game that still has no description, for when a new source becomes available.</summary>
    public int RequeueGamesWithoutInfo()
    {
        using var c = Open();
        return c.Execute("UPDATE Game SET MetaState = 0 WHERE MetaState IN (1, 2) AND (Description IS NULL OR Description = '')");
    }

    /// <summary>Queues every looked-up game that has no pictures or videos at all. Returns how many.</summary>
    public int RequeueGamesWithoutMedia()
    {
        using var c = Open();
        return c.Execute("UPDATE Game SET MetaState = 0 WHERE MetaState IN (1, 2) AND NOT EXISTS (SELECT 1 FROM Media m WHERE m.GameId = Game.Id)");
    }

    /// <summary>Queues every looked-up game that lacks one of these kinds of media. Returns how many.</summary>
    public int RequeueGamesMissingMedia(IReadOnlyCollection<string> types)
    {
        if (types.Count == 0)
            return 0;
        using var c = Open();
        return c.Execute(
            """
            UPDATE Game SET MetaState = 0
            WHERE MetaState IN (1, 2)
              AND (SELECT COUNT(DISTINCT m.Type) FROM Media m WHERE m.GameId = Game.Id AND m.Type IN @types) < @count
            """, new { types, count = types.Count });
    }

    // ---------- Categories ----------

    public IReadOnlyList<CategoryRecord> GetCategories(string kind, string? platformId = null)
    {
        using var c = Open();
        return c.Query<CategoryRecord>(
            """
            SELECT cat.Id, cat.Kind, cat.Name, COUNT(*) AS Games
            FROM Category cat
            JOIN GameCategory gc ON gc.CategoryId = cat.Id AND gc.IsHidden = 0
            JOIN Game g ON g.Id = gc.GameId
            WHERE cat.Kind = @kind AND (@platformId IS NULL OR g.PlatformId = @platformId)
            GROUP BY cat.Id
            ORDER BY cat.Name
            """, new { kind, platformId }).AsList();
    }

    /// <summary>The categories of one kind among the games a query finds, each with how many of those games it holds.</summary>
    public IReadOnlyList<CategoryRecord> GetCategories(string kind, GameQuery among)
    {
        using var c = Open();
        var (where, args) = BuildWhere(among);
        args.Add("kind", kind);
        return c.Query<CategoryRecord>(
            $"""
            SELECT cat.Id, cat.Kind, cat.Name, COUNT(*) AS Games
            FROM Category cat
            JOIN GameCategory gc ON gc.CategoryId = cat.Id AND gc.IsHidden = 0
            JOIN Game g ON g.Id = gc.GameId
            {(where.Length == 0 ? "WHERE" : where + " AND")} cat.Kind = @kind
            GROUP BY cat.Id
            ORDER BY cat.Name
            """, args).AsList();
    }

    public IReadOnlyList<CategoryRecord> GetGameCategories(long gameId)
    {
        using var c = Open();
        return c.Query<CategoryRecord>(
            """
            SELECT cat.Id, cat.Kind, cat.Name, gc.IsUser FROM GameCategory gc JOIN Category cat ON cat.Id = gc.CategoryId
            WHERE gc.GameId = @gameId AND gc.IsHidden = 0
            ORDER BY CASE cat.Kind WHEN 'genre' THEN 0 WHEN 'series' THEN 1 WHEN 'tag' THEN 2 WHEN 'players' THEN 3 ELSE 4 END, cat.Name
            """, new { gameId }).AsList();
    }

    /// <summary>Adds a category the user typed. It survives later metadata refreshes.</summary>
    public void AddUserCategory(long gameId, string kind, string name)
    {
        name = name.Trim();
        if (name.Length == 0)
            return;
        using var c = Open();
        using var tx = c.BeginTransaction();
        var id = EnsureCategory(c, tx, kind, name);
        c.Execute(
            """
            INSERT INTO GameCategory (GameId, CategoryId, IsUser, IsHidden) VALUES (@gameId, @id, 1, 0)
            ON CONFLICT (GameId, CategoryId) DO UPDATE SET IsUser = 1, IsHidden = 0
            """, new { gameId, id }, tx);
        tx.Commit();
    }

    /// <summary>Removes a category from a game. Automatic ones are hidden so a refresh doesn't bring them back.</summary>
    public void RemoveCategory(long gameId, long categoryId)
    {
        using var c = Open();
        c.Execute(
            """
            DELETE FROM GameCategory WHERE GameId = @gameId AND CategoryId = @categoryId AND IsUser = 1;
            UPDATE GameCategory SET IsHidden = 1 WHERE GameId = @gameId AND CategoryId = @categoryId;
            """, new { gameId, categoryId });
    }

    /// <summary>Builds categories for games imported before categories existed. Runs once.</summary>
    public void EnsureCategoriesBuilt()
    {
        const string key = "categories.built";
        if (GetSetting(key) == "1")
            return;
        using (var c = Open())
        {
            using var tx = c.BeginTransaction();
            foreach (var g in c.Query<GameRecord>("SELECT * FROM Game", transaction: tx).AsList())
                RebuildAutoCategories(c, tx, g);
            tx.Commit();
        }
        SetSetting(key, "1");
    }

    /// <summary>The automatic categories for a game: genres, series, decade and player count.</summary>
    public static IEnumerable<(string Kind, string Name)> AutoCategories(GameRecord g)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var genre in SplitList(g.Genre))
        {
            if (seen.Add(genre))
                yield return (CategoryKind.Genre, genre);
        }
        if (!string.IsNullOrWhiteSpace(g.Series))
            yield return (CategoryKind.Series, g.Series.Trim());
        if (g.Year is >= 1970 and <= 2100)
            yield return (CategoryKind.Decade, $"{g.Year / 10 * 10}s");
        switch (g.Players)
        {
            case 1:
                yield return (CategoryKind.Players, "Single player");
                break;
            case >= 2:
                yield return (CategoryKind.Players, "2+ players");
                if (g.Players >= 4)
                    yield return (CategoryKind.Players, "4+ players");
                break;
        }
    }

    public static IEnumerable<string> SplitList(string? value) =>
        (value ?? "").Split([',', ';', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                     .Where(v => v.Length > 1)
                     .Select(v => char.ToUpperInvariant(v[0]) + v[1..]);

    private static void RebuildAutoCategories(SqliteConnection c, SqliteTransaction tx, GameRecord game)
    {
        // Keep the user's own categories and the automatic ones they hid; replace the rest.
        c.Execute("DELETE FROM GameCategory WHERE GameId = @Id AND IsUser = 0 AND IsHidden = 0", new { game.Id }, tx);
        foreach (var (kind, name) in AutoCategories(game))
        {
            var id = EnsureCategory(c, tx, kind, name);
            c.Execute("INSERT OR IGNORE INTO GameCategory (GameId, CategoryId) VALUES (@gameId, @id)", new { gameId = game.Id, id }, tx);
        }
    }

    private static long EnsureCategory(SqliteConnection c, SqliteTransaction tx, string kind, string name)
    {
        c.Execute("INSERT OR IGNORE INTO Category (Kind, Name) VALUES (@kind, @name)", new { kind, name }, tx);
        return c.ExecuteScalar<long>("SELECT Id FROM Category WHERE Kind = @kind AND Name = @name", new { kind, name }, tx);
    }

    // ---------- Settings ----------

    public string? GetSetting(string key)
    {
        using var c = Open();
        return c.ExecuteScalar<string?>("SELECT Value FROM Setting WHERE Key = @key", new { key });
    }

    // ---------- Journeys ----------

    /// <summary>Saves a planned journey with its stops, in order. Returns its id.</summary>
    public long AddJourney(Lists.JourneyDraft draft, string prompt)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        var id = c.ExecuteScalar<long>(
            "INSERT INTO Journey (Name, Intro, Prompt, CreatedAt) VALUES (@Name, @Intro, @prompt, @now); SELECT last_insert_rowid();",
            new { draft.Name, draft.Intro, prompt, now = DateTime.UtcNow.ToString("O") }, tx);
        for (var i = 0; i < draft.Stops.Count; i++)
            c.Execute("INSERT INTO JourneyStop (JourneyId, Position, GameId, Note) VALUES (@id, @i, @game, @Note)",
                new { id, i, game = draft.Stops[i].Game.Id, draft.Stops[i].Note }, tx);
        tx.Commit();
        return id;
    }

    /// <summary>Every journey, newest first.</summary>
    public IReadOnlyList<Lists.JourneyRecord> GetJourneys()
    {
        using var c = Open();
        return c.Query<Lists.JourneyRecord>("SELECT * FROM Journey ORDER BY Id DESC").AsList();
    }

    /// <summary>A journey's stops in order, each with its game as it is now.</summary>
    public IReadOnlyList<Lists.JourneyStop> GetJourneyStops(long journeyId)
    {
        using var c = Open();
        var stops = c.Query<(long GameId, string Note)>(
            "SELECT GameId, Note FROM JourneyStop WHERE JourneyId = @journeyId ORDER BY Position", new { journeyId }).AsList();
        var list = new List<Lists.JourneyStop>();
        foreach (var (gameId, note) in stops)
        {
            if (GetGame(gameId) is { } game)
                list.Add(new Lists.JourneyStop(game, note));
        }
        return list;
    }

    public void DeleteJourney(long journeyId)
    {
        using var c = Open();
        c.Execute("DELETE FROM Journey WHERE Id = @journeyId", new { journeyId });
    }

    /// <summary>The user's notes on a game and the manual file they attached; both null when there are none.</summary>
    public (string? Notes, string? Manual) GetGameNote(long gameId)
    {
        using var c = Open();
        return c.QuerySingleOrDefault<(string?, string?)>("SELECT Notes, Manual FROM GameNote WHERE GameId = @gameId", new { gameId });
    }

    public void SaveGameNote(long gameId, string? notes, string? manual)
    {
        notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        manual = string.IsNullOrWhiteSpace(manual) ? null : manual;
        using var c = Open();
        if (notes is null && manual is null)
            c.Execute("DELETE FROM GameNote WHERE GameId = @gameId", new { gameId });
        else
            c.Execute("""
                INSERT INTO GameNote (GameId, Notes, Manual) VALUES (@gameId, @notes, @manual)
                ON CONFLICT (GameId) DO UPDATE SET Notes = excluded.Notes, Manual = excluded.Manual
                """, new { gameId, notes, manual });
    }

    public void SetSetting(string key, string? value)
    {
        using var c = Open();
        c.Execute("INSERT INTO Setting (Key, Value) VALUES (@key, @value) ON CONFLICT (Key) DO UPDATE SET Value = excluded.Value",
            new { key, value });
    }
}
