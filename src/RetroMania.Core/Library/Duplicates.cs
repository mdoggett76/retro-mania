using System.Text.Json;
using System.Text.RegularExpressions;
using RetroMania.Core.Data;
using RetroMania.Core.Import;
using RetroMania.Core.Platforms;

namespace RetroMania.Core.Library;

/// <summary>How duplicates are found: one copy of a game per region, or one copy in total.</summary>
public sealed record DuplicateOptions(bool KeepRegions, string PreferredRegion = "Europe");

/// <summary>One game with copies to take out: the copy kept, and the others.</summary>
public sealed record DuplicateGroup(string PlatformId, string Title, GameRecord Keep, IReadOnlyList<GameRecord> Remove);

/// <summary>The copies of one game that came from one source, such as C64 Dreams or an ordinary import.</summary>
public sealed record SourceCopies(string Source, IReadOnlyList<GameRecord> Games, string? FirstFile);

/// <summary>
/// One game that is in the library from more than one source (C64 Dreams and C64 Forever, say). Which source's
/// copy stays is the user's choice, so these are never removed automatically.
/// </summary>
public sealed record SourceConflict(string PlatformId, string Title, IReadOnlyList<SourceCopies> Sources)
{
    /// <summary>The sources involved: an answer given for one conflict can be used for the others with the same key.</summary>
    public string SourcesKey => PlatformId + ":" + string.Join("|", Sources.Select(s => s.Source));
}

/// <summary>
/// One game that is in the library as several entries, one per disk (an older import split them). Nothing is
/// a copy: the entries are joined into <see cref="Keep"/>, which then has every disk.
/// </summary>
public sealed record SplitGame(string PlatformId, string Title, GameRecord Keep, IReadOnlyList<GameRecord> Join, IReadOnlyDictionary<long, int> DiscByFileId);

/// <summary>A game taken out of the library as a duplicate, which can be brought back.</summary>
public sealed class RemovedGameRecord
{
    public long Id { get; set; }
    public string PlatformId { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Region { get; set; }
    public string KeptTitle { get; set; } = "";
    public string RemovedAt { get; set; } = "";
    public string Game { get; set; } = "";
    public string Files { get; set; } = "";
}

/// <summary>
/// Finds copies of the same game on the same machine: other regions, revisions, alternate and bad dumps,
/// betas, hacks and translations. The best copy stays; the others leave the library (not the drive), later
/// imports skip their files, and they can be brought back.
/// </summary>
public static partial class Duplicates
{
    // Games set up by a curated collection (C64 Dreams, eXoDOS) have their own emulator and are left alone by
    // Find: the collection already has one copy of each game, and different games there can share a title.
    // Copies of one game from different sources are not removed by Find either: see FindAcrossSources.

    public const string OrdinarySource = "your own import";

    /// <summary>Where a copy came from: a collection, a Cloanto package (Amiga Forever, C64 Forever), or an ordinary import.</summary>
    public static string SourceOf(DuplicateCandidate g)
    {
        if (g.Game.Emulator == nameof(EmulatorKind.C64Dreams))
            return "C64 Dreams";
        if (g.Game.Emulator == nameof(EmulatorKind.ExoDos))
            return "eXoDOS";
        if (string.Equals(Path.GetExtension(g.FirstFile), ".rp9", StringComparison.OrdinalIgnoreCase))
            return g.Game.PlatformId == "c64" ? "C64 Forever" : "Amiga Forever";
        return OrdinarySource;
    }

    /// <summary>
    /// Games that are in the library from more than one source, on the same machine and under the same name.
    /// Nothing is removed: the user says which source's copy to keep with <see cref="KeepSource"/>.
    /// </summary>
    public static IReadOnlyList<SourceConflict> FindAcrossSources(LibraryDatabase db, string? platformId = null)
    {
        var conflicts = new List<SourceConflict>();
        foreach (var platform in db.GetGamesForDuplicates(platformId).Where(g => Applies(g.Game.PlatformId)).GroupBy(g => g.Game.PlatformId))
        {
            foreach (var same in platform.GroupBy(TitleKey).Where(g => g.Key.Length > 0 && g.Count() > 1))
            {
                var sources = same.GroupBy(SourceOf)
                    .Select(s => new SourceCopies(s.Key, s.OrderBy(g => g.Game.Id).Select(g => g.Game).ToList(), s.OrderBy(g => g.Game.Id).First().FirstFile))
                    .OrderBy(s => s.Source == OrdinarySource ? 1 : 0).ThenBy(s => s.Source, StringComparer.Ordinal).ToList();
                if (sources.Count > 1)
                    conflicts.Add(new SourceConflict(platform.Key, sources[0].Games[0].Title, sources));
            }
        }
        return conflicts.OrderBy(c => c.PlatformId).ThenBy(c => c.Title, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Keeps one source's copy of a game and takes the others out of the library. Favourites and played games
    /// stay whatever their source. Returns how many copies were removed.
    /// </summary>
    public static int KeepSource(LibraryDatabase db, SourceConflict conflict, string source)
    {
        var keep = conflict.Sources.FirstOrDefault(s => s.Source == source);
        if (keep is null)
            return 0;
        return db.RemoveDuplicates(conflict.Sources.Where(s => s.Source != source).SelectMany(s => s.Games)
            .Where(g => !Protected(g)).Select(g => (g, keep.Games[0].Title)).ToList());
    }

    /// <summary>The name alone, for telling the same game from different sources: no region, disk or publisher.</summary>
    private static string TitleKey(DuplicateCandidate g) => Metadata.TitleMatch.Key(Name(g).Title, numerals: true);

    /// <summary>Machines whose games aren't ROM sets: arcade parents and clones, PC stores and DOS collections.</summary>
    public static bool Applies(string platformId) =>
        platformId is not ("arcade" or "dos") && PlatformCatalog.Find(platformId) is { IsStore: false, IsReading: false };

    public static IReadOnlyList<DuplicateGroup> Find(LibraryDatabase db, DuplicateOptions options, string? platformId = null)
    {
        var groups = new List<DuplicateGroup>();
        foreach (var platform in db.GetGamesForDuplicates(platformId)
                     .Where(g => Applies(g.Game.PlatformId) && g.Game.Emulator is null).GroupBy(g => g.Game.PlatformId))
        {
            foreach (var same in platform.GroupBy(g => Key(g, options)).Where(g => g.Count() > 1))
            {
                var ranked = same.OrderByDescending(g => Score(g, options)).ThenBy(g => g.Game.Id).ToList();
                // Favourites and played games always stay, as well as the best copy.
                var keep = ranked[0];
                var remove = ranked.Skip(1).Where(g => !Protected(g.Game)).Select(g => g.Game).ToList();
                if (remove.Count > 0)
                    groups.Add(new DuplicateGroup(platform.Key, keep.Game.Title, keep.Game, remove));
            }
        }
        return groups.OrderBy(g => g.PlatformId).ThenBy(g => g.Title, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Games whose disks are separate entries: the same name, region and version in the same folder, where every
    /// file is a different disk. Two entries holding the same disk are copies, and are left to <see cref="Find"/>.
    /// </summary>
    public static IReadOnlyList<SplitGame> FindSplitDisks(LibraryDatabase db, string? platformId = null)
    {
        var found = new List<SplitGame>();
        var candidates = db.GetGamesForDuplicates(platformId)
            .Where(g => Applies(g.Game.PlatformId) && g.Game.Emulator is null && SourceOf(g) == OrdinarySource && FileName(g).Disc is not null);
        foreach (var same in candidates.GroupBy(SplitKey).Where(g => g.Count() > 1))
        {
            var discs = new Dictionary<long, int>();
            var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var whole = true;
            foreach (var file in same.SelectMany(g => db.GetFiles(g.Game.Id)))
            {
                folders.Add($"{file.RootId}|{Path.GetDirectoryName(file.RelativePath)}");
                if (GameName.Parse(Path.GetFileNameWithoutExtension(file.RelativePath)).Disc is { } disc)
                    discs[file.Id] = disc;
                else
                    whole = false;
            }
            // Every file a disk, all in one folder, and no disk twice.
            if (!whole || folders.Count != 1 || discs.Values.Distinct().Count() != discs.Count)
                continue;
            var ranked = same.OrderByDescending(g => Protected(g.Game)).ThenByDescending(g => g.Game.DbName is not null)
                .ThenByDescending(g => g.Game.MetaState == MetadataState.Done).ThenBy(g => g.Game.Id).Select(g => g.Game).ToList();
            found.Add(new SplitGame(ranked[0].PlatformId, ranked[0].Title, ranked[0], ranked.Skip(1).ToList(), discs));
        }
        return found.OrderBy(g => g.PlatformId).ThenBy(g => g.Title, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string SplitKey(DuplicateCandidate g)
    {
        var file = FileName(g);
        return $"{g.Game.PlatformId}|{file.Title}|{file.Region}|{file.Tags}|{file.Year}|{file.Publisher}".ToLowerInvariant();
    }

    /// <summary>Joins each split game into one entry with all its disks. Returns how many entries went.</summary>
    public static int JoinSplitDisks(LibraryDatabase db, IEnumerable<SplitGame> games)
    {
        var joined = 0;
        foreach (var game in games)
        {
            db.JoinGames(game.Keep.Id, game.Join.Select(g => g.Id).ToList(), game.DiscByFileId);
            joined += game.Join.Count;
        }
        return joined;
    }

    /// <summary>Takes the duplicates out of the library, remembering them so imports skip them and they can come back.</summary>
    public static int Remove(LibraryDatabase db, IEnumerable<DuplicateGroup> groups) =>
        db.RemoveDuplicates(groups.SelectMany(g => g.Remove.Select(r => (r, g.Keep.Title))).ToList());

    /// <summary>Finds and removes duplicates in one go, for after an import.</summary>
    public static int Run(LibraryDatabase db, DuplicateOptions options, string? platformId = null) =>
        JoinSplitDisks(db, FindSplitDisks(db, platformId)) + Remove(db, Find(db, options, platformId));

    public static bool Protected(GameRecord g) => g.IsFavourite || g.PlayCount > 0;

    /// <summary>The name a copy is known by: its database name, else its title, read afresh so old imports group too.</summary>
    private static GameName Name(DuplicateCandidate g) => GameName.Parse(g.Game.DbName ?? g.Game.Title);

    /// <summary>The copy's file name, read as a game name (regions, disks, TOSEC year and publisher).</summary>
    private static GameName FileName(DuplicateCandidate g) => GameName.Parse(Path.GetFileNameWithoutExtension(g.FirstFile ?? ""));

    public static string? Region(DuplicateCandidate g) => GameName.NormalizeRegion(FileName(g).Region ?? g.Game.Region);

    private static string Key(DuplicateCandidate g, DuplicateOptions options)
    {
        var title = NonWord().Replace(GameName.MakeSortTitle(Name(g).Title), "");
        if (title.Length == 0)
            title = g.Game.Title.ToLowerInvariant();
        var file = FileName(g);
        // Disks of one game imported as separate games are not copies of each other.
        var disk = DiskTag().Match(g.FirstFile ?? "") is { Success: true } d ? d.Groups[1].Value.Trim().ToLowerInvariant() : "";
        // TOSEC and Cloanto names carry year and publisher, which tell apart different games with one title.
        var maker = file.Publisher is { } publisher ? $"{file.Year}|{NonWord().Replace(publisher.ToLowerInvariant(), "")}"
            : CloantoTag().Match(g.FirstFile ?? "") is { Success: true } c ? $"{c.Groups[2].Value}|{NonWord().Replace(c.Groups[1].Value.ToLowerInvariant(), "")}"
            : "";
        // Copies from different sources are the user's to choose between, never removed here.
        var key = $"{title}|{disk}|{maker}|{SourceOf(g)}";
        return options.KeepRegions ? key + "|" + (Region(g) ?? "?").ToLowerInvariant() : key;
    }

    private static readonly (Regex Pattern, int Penalty)[] Marks =
    [
        (new(@"\bhack|\bh\d|\bT[+-]|translat|trainer|cheat|\bcracked\b|\bpirate|\bbootleg", RegexOptions.IgnoreCase), 80),
        (new(@"\bbad\b|\bb\d|overdump|\bo\d|\bf\d|\bfixed\b|\bp\d", RegexOptions.IgnoreCase), 60),
        (new(@"\bbeta|\bproto|\bdemo\b|\bsample\b|\bdebug\b|\bpreview\b|\bkiosk\b", RegexOptions.IgnoreCase), 50),
        (new(@"\ba\d|\balt\b|\bt\d", RegexOptions.IgnoreCase), 20),
        (new(@"\bunl\b|\bunlicensed\b|\bpd\b|\baftermarket\b|\bvirtual console\b|\bcollection\b|\bcompilation\b|\bbudget\b", RegexOptions.IgnoreCase), 10),
    ];

    /// <summary>How good a copy is to keep: higher is better.</summary>
    public static int Score(DuplicateCandidate g, DuplicateOptions options)
    {
        var score = 0;
        if (Protected(g.Game))
            score += 1000;
        if (g.Game.DbName is not null)
            score += 100; // matches a verified dump
        var name = Name(g);
        var tags = string.Join(", ", new[] { g.Game.Tags, name.Tags, Path.GetFileNameWithoutExtension(g.FirstFile ?? "") }.OfType<string>());
        foreach (var (pattern, penalty) in Marks)
        {
            if (pattern.IsMatch(tags))
                score -= penalty;
        }
        if (tags.Contains('!'))
            score += 30;
        if (RevTag().Match(tags) is { Success: true } rev && int.TryParse(rev.Groups[1].Value, out var r))
            score += Math.Min(r, 9);
        // CHD is the better format for disc games.
        if (string.Equals(Path.GetExtension(g.FirstFile), ".chd", StringComparison.OrdinalIgnoreCase))
            score += 5;
        var region = Region(g) ?? "";
        if (region.Contains("World", StringComparison.OrdinalIgnoreCase))
            score += 30;
        if (region.Contains(options.PreferredRegion, StringComparison.OrdinalIgnoreCase))
            score += 25;
        else if (region.Contains("USA", StringComparison.OrdinalIgnoreCase) || region.Contains("Europe", StringComparison.OrdinalIgnoreCase))
            score += 10;
        return score;
    }

    [GeneratedRegex(@"[^\p{L}\p{N}]")]
    private static partial Regex NonWord();

    [GeneratedRegex(@"\(([^)]*\b(?:Dis[kc]|Side|CD)\b[^)]*)\)", RegexOptions.IgnoreCase)]
    private static partial Regex DiskTag();

    // Cloanto names: "Pac-Mania (Grandslam, 1988, C64)".
    [GeneratedRegex(@"\(([^,()]+),\s*((?:19|20)\d\d)\b")]
    private static partial Regex CloantoTag();

    [GeneratedRegex(@"\bRev\s*(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex RevTag();

    public static string FilesJson(IReadOnlyList<GameFileRecord> files) => JsonSerializer.Serialize(files);

    public static IReadOnlyList<GameFileRecord> ParseFiles(string json) => JsonSerializer.Deserialize<List<GameFileRecord>>(json) ?? [];
}

/// <summary>A game with the name of its first file, for finding duplicates.</summary>
public sealed record DuplicateCandidate(GameRecord Game, string? FirstFile);
