using System.Collections.Concurrent;
using System.IO.Compression;
using System.IO.Hashing;
using RetroMania.Core.Data;
using RetroMania.Core.Platforms;
using SharpCompress.Archives.SevenZip;

namespace RetroMania.Core.Import;

/// <summary>One file found by a scan.</summary>
public sealed record ScannedFile(
    string Path,
    long Size,
    uint? Crc32,
    int? Disc,
    IReadOnlyList<string> Companions);

/// <summary>A game proposed by a scan, before anything is written to the library.</summary>
public sealed class ScannedGame
{
    public required string ScanRoot { get; init; }
    public PlatformInfo? Platform { get; set; }
    public DetectionMethod Method { get; set; }
    public required string Title { get; set; }

    /// <summary>Amiga games: OCS, ECS or AGA.</summary>
    public string? Chipset { get; set; }

    /// <summary>A folder of its own inside the machine's library folder, for a game whose files have everyday names.</summary>
    public string? Subfolder { get; set; }

    public string? Region { get; set; }
    public string? Tags { get; set; }
    public int? Year { get; set; }
    public string? Publisher { get; set; }
    public string? Developer { get; set; }
    public string? Genre { get; set; }
    public int? Players { get; set; }
    public string? Serial { get; set; }
    public string? Description { get; set; }

    /// <summary>The exact No-Intro/Redump name from the libretro database, used to find thumbnails.</summary>
    public string? DbName { get; set; }
    public bool MatchedDatabase { get; set; }
    public List<ScannedFile> Files { get; } = [];

    /// <summary>Same CRC already in the library or earlier in this scan.</summary>
    public bool IsDuplicate { get; set; }

    /// <summary>Every file is already in the library at this exact path.</summary>
    public bool IsKnown { get; set; }

    public long TotalSize => Files.Sum(f => f.Size + f.Companions.Sum(c => SafeLength(c)));

    private static long SafeLength(string p)
    {
        try
        {
            return new FileInfo(p).Length;
        }
        catch (IOException)
        {
            return 0;
        }
    }
}

public sealed record ScanProgress(int FilesSeen, int FilesTotal, string? Current);

public sealed class ScanOptions
{
    /// <summary>RetroArch's database\rdb folder, for naming games by CRC. Optional.</summary>
    public string? RdbFolder { get; init; }

    /// <summary>Files larger than this are not hashed (discs are named from their file name).</summary>
    public long MaxHashBytes { get; init; } = 64L * 1024 * 1024;

    public int Parallelism { get; init; } = 4;
}

/// <summary>
/// Walks folders, works out what each file is and groups files into games. Read-only: the
/// <see cref="LibraryImporter"/> writes the result.
/// </summary>
public sealed class RomScanner(LibraryDatabase db, ScanOptions options)
{
    private readonly ConcurrentDictionary<string, Lazy<Dictionary<uint, RdbEntry>?>> _rdbCache = new();

    /// <summary>Games that are whole folders, keyed by the file that starts each.</summary>
    private readonly ConcurrentDictionary<string, GameFolder> _folderGames = new(StringComparer.OrdinalIgnoreCase);

    public async Task<IReadOnlyList<ScannedGame>> ScanAsync(
        IEnumerable<string> folders, IProgress<ScanProgress>? progress = null, CancellationToken ct = default)
    {
        var knownFiles = db.GetKnownFileKeys();
        var knownCrcs = db.GetKnownCrcs();
        var roots = db.GetRoots();

        // 1. Collect files, dropping the tracks that cue/gdi/m3u sheets own.
        var work = new List<(string Root, string File, IReadOnlyList<string> Companions)>();
        foreach (var folder in folders.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            var files = EnumerateFiles(folder).ToList();
            var owned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var companions = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var sheet in files.Where(f => DiscSheet.SheetExtensions.Contains(Ext(f))))
            {
                var refs = ExpandSheet(sheet);
                companions[sheet] = refs;
                owned.UnionWith(refs);
            }
            // An unpacked PS3, Wii U or Xbox 360 game is thousands of files: only the one that starts it is listed.
            var gameFolders = GameFolders.Find(files);
            foreach (var g in gameFolders)
                _folderGames[g.LaunchFile] = g;
            foreach (var f in files)
            {
                if (owned.Contains(f) || PlatformCatalog.IgnoredExtensions.Contains(Ext(f)))
                    continue;
                if (!_folderGames.ContainsKey(f) && gameFolders.Any(g => GameFolders.Holds(g.Root, f)))
                    continue;
                work.Add((folder, f, companions.GetValueOrDefault(f) ?? []));
            }
        }

        // 2. Identify each file.
        var results = new ConcurrentBag<(string Root, ScannedGame Game, int Order)>();
        var seen = 0;
        await Parallel.ForEachAsync(
            work.Select((w, i) => (w, i)),
            new ParallelOptions { MaxDegreeOfParallelism = options.Parallelism, CancellationToken = ct },
            (item, token) =>
            {
                var (w, i) = item;
                var game = Identify(w.Root, w.File, w.Companions);
                if (game is not null)
                    results.Add((w.Root, game, i));
                var n = Interlocked.Increment(ref seen);
                if (n % 25 == 0 || n == work.Count)
                    progress?.Report(new ScanProgress(n, work.Count, w.File));
                return ValueTask.CompletedTask;
            });

        // 3. Merge multi-disc sets and flag duplicates and files already imported.
        var merged = new List<ScannedGame>();
        var discGroups = new Dictionary<string, ScannedGame>(StringComparer.OrdinalIgnoreCase);
        var seenCrcs = new HashSet<string>(knownCrcs, StringComparer.OrdinalIgnoreCase);
        foreach (var (root, game, _) in results.OrderBy(r => r.Order))
        {
            var file = game.Files[0];
            if (file.Disc is not null && game.Platform is not null)
            {
                // By the file's own name: one disk matching the database and another not must still be one game.
                var own = GameName.Parse(Path.GetFileNameWithoutExtension(file.Path));
                var key = $"{game.Platform.Id}|{own.Title}|{own.Region}|{own.Tags}|{Path.GetDirectoryName(file.Path)}";
                if (discGroups.TryGetValue(key, out var existing))
                {
                    if (game.MatchedDatabase && !existing.MatchedDatabase)
                    {
                        // The disk the database knows gives the game its details.
                        game.Files.AddRange(existing.Files);
                        game.IsDuplicate = existing.IsDuplicate;
                        game.IsKnown = existing.IsKnown;
                        merged[merged.IndexOf(existing)] = game;
                        discGroups[key] = game;
                        continue;
                    }
                    existing.Files.Add(file);
                    continue;
                }
                discGroups[key] = game;
            }

            if (file.Crc32 is { } crc && !seenCrcs.Add(crc.ToString("X8")))
                game.IsDuplicate = true;
            game.IsKnown = IsKnown(file.Path, roots, knownFiles);
            merged.Add(game);
        }

        foreach (var g in merged)
            g.Files.Sort((a, b) => (a.Disc ?? 0).CompareTo(b.Disc ?? 0));
        return merged;
    }

    private ScannedGame? Identify(string root, string path, IReadOnlyList<string> companions)
    {
        long size;
        try
        {
            size = new FileInfo(path).Length;
        }
        catch (IOException)
        {
            return null;
        }

        var ext = Ext(path);
        var name = GameName.Parse(Path.GetFileNameWithoutExtension(path));
        var game = new ScannedGame
        {
            ScanRoot = root,
            Title = name.Title,
            Region = name.Region,
            Tags = name.Tags,
            Year = name.Year,
            Publisher = name.Publisher,
        };
        uint? crc = null;

        if (_folderGames.TryGetValue(path, out var folderGame))
        {
            game.Platform = PlatformCatalog.Get(folderGame.PlatformId);
            game.Method = DetectionMethod.Folder;
            var titled = GameName.Parse(folderGame.Title);
            game.Title = titled.Title;
            game.Region = titled.Region;
            game.Tags = titled.Tags;
            game.Serial = folderGame.Serial;
            game.Files.Add(new ScannedFile(path, size, null, null, companions));
            return game;
        }

        if (ext == ".rp9")
        {
            if (Rp9Package.Read(path) is { } rp9)
            {
                game.Platform = PlatformCatalog.Get(rp9.PlatformId);
                game.Method = DetectionMethod.Package;
                game.Year = rp9.Year;
                game.Publisher = rp9.Publisher;
                game.Genre = rp9.Genre is { Length: > 0 } g ? char.ToUpperInvariant(g[0]) + g[1..] : null;
                game.Description = rp9.Description;
                if (rp9.PlatformId == "amiga")
                    game.Chipset = AmigaChipset.Of([Path.GetFileNameWithoutExtension(path)], rp9.System);
                game.Tags = rp9.Type is { } t && t != "game" ? Join(game.Tags, t) : game.Tags;
                // Cloanto file names carry "(Publisher, Year, System)" in brackets, so prefer the manifest title.
                if (!string.IsNullOrWhiteSpace(rp9.Title))
                {
                    game.Title = rp9.Title;
                    game.Tags = rp9.Type is { } t2 && t2 != "game" ? t2 : null;
                    game.Region = null;
                }
            }
            game.Files.Add(new ScannedFile(path, size, null, null, companions));
            return game;
        }

        // A PlayStation Vita game: a zip or vpk with the game's details inside. Updates and add-ons are left out.
        if (ext is ".zip" or ".vpk" && VitaPackage.Read(path) is { } vita)
        {
            if (!vita.IsGame)
                return null;
            game.Platform = PlatformCatalog.Get("psvita");
            game.Method = DetectionMethod.Package;
            if (vita.Title.Length > 0)
                game.Title = vita.Title;
            game.Region = vita.Region ?? game.Region;
            game.Tags = null;
            game.Serial = vita.TitleId;
            game.Files.Add(new ScannedFile(path, size, null, null, companions));
            return game;
        }

        string effectiveExt = ext;
        string? headerPath = path;
        var isArchive = PlatformCatalog.ArchiveExtensions.Contains(ext);
        if (isArchive)
        {
            headerPath = null;
            effectiveExt = "";
            if (PeekArchive(path) is { } inner)
            {
                effectiveExt = Ext(inner.Name);
                crc = inner.Crc;
                // Several Cloanto and TOSEC sets zip disc images; treat an archived image like the image.
                if (PlatformCatalog.IgnoredExtensions.Contains(effectiveExt))
                    return null;
            }
        }

        var (platform, method) = PlatformDetector.Detect(path, effectiveExt, headerPath, isArchive);
        if (platform is null && !isArchive && !PlatformCatalog.All.Any(p => p.Claims(ext)))
            return null; // not a ROM type we know: ignore silently rather than list it as unknown
        if (platform is null && PlatformCatalog.AmbiguousExtensions.Contains(effectiveExt))
            return null; // a .rom or .dsk that no folder places: more likely a system file than a game
        game.Platform = platform;
        game.Method = method;

        if (crc is null && headerPath is not null && size <= options.MaxHashBytes && platform is { IsDiscBased: false })
            crc = HashFile(path, out _);

        if (platform is not null && crc is not null && LookUp(platform, crc.Value, path, ext) is { } entry)
        {
            var dbName = GameName.Parse(entry.Name);
            game.Title = dbName.Title;
            game.Region = dbName.Region ?? entry.Region;
            game.Tags = dbName.Tags;
            game.Year = entry.Year ?? game.Year;
            game.Publisher = entry.Publisher ?? game.Publisher;
            game.Developer = entry.Developer;
            game.Genre = entry.Genre;
            game.Players = entry.Players;
            game.Serial = entry.Serial;
            game.DbName = entry.Name;
            game.MatchedDatabase = true;
            game.Method = method == DetectionMethod.Extension ? DetectionMethod.Hash : method;
        }

        if (platform?.Id == "amiga")
            game.Chipset = AmigaChipset.Of([Path.GetFileNameWithoutExtension(path), game.DbName, game.Tags]);
        game.Files.Add(new ScannedFile(path, size, crc, name.Disc, companions));
        return game;
    }

    private RdbEntry? LookUp(PlatformInfo platform, uint crc, string path, string ext)
    {
        if (options.RdbFolder is null || platform.LibretroSystem is null)
            return null;
        var index = _rdbCache.GetOrAdd(platform.Id, _ => new Lazy<Dictionary<uint, RdbEntry>?>(() =>
        {
            var file = Path.Combine(options.RdbFolder, platform.LibretroSystem + ".rdb");
            return File.Exists(file) ? LibretroRdb.BuildCrcIndex(file) : null;
        })).Value;
        if (index is null)
            return null;
        if (index.TryGetValue(crc, out var hit))
            return hit;

        // No-Intro NES entries are hashed without the 16-byte iNES header.
        if (ext == ".nes" && HashFile(path, out _, skip: 16) is { } headerless && index.TryGetValue(headerless, out hit))
            return hit;
        return null;
    }

    private static uint? HashFile(string path, out long length, int skip = 0)
    {
        length = 0;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.SequentialScan);
            length = fs.Length;
            if (skip > 0)
            {
                if (fs.Length <= skip)
                    return null;
                fs.Seek(skip, SeekOrigin.Begin);
            }
            var crc = new Crc32();
            crc.Append(fs);
            return crc.GetCurrentHashAsUInt32();
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The first ROM-like entry inside a zip or 7z, with its stored CRC (no extraction).</summary>
    private static (string Name, uint? Crc)? PeekArchive(string path)
    {
        try
        {
            if (Ext(path) == ".zip")
            {
                using var zip = ZipFile.OpenRead(path);
                var entry = zip.Entries
                    .Where(e => e.Length > 0 && !PlatformCatalog.IgnoredExtensions.Contains(Ext(e.Name)))
                    .OrderByDescending(e => e.Length)
                    .FirstOrDefault();
                return entry is null ? null : (entry.FullName, entry.Crc32);
            }

            using var sz = SevenZipArchive.Open(path);
            var e7 = sz.Entries
                .Where(e => !e.IsDirectory && e.Key is not null && !PlatformCatalog.IgnoredExtensions.Contains(Ext(e.Key)))
                .OrderByDescending(e => e.Size)
                .FirstOrDefault();
            return e7 is null ? null : (e7.Key!, e7.Crc == 0 ? null : (uint)e7.Crc);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException
                                   or SharpCompress.Common.SharpCompressException)
        {
            return null;
        }
    }

    private static IReadOnlyList<string> ExpandSheet(string sheet)
    {
        var refs = new List<string>(DiscSheet.ReferencedFiles(sheet));
        // An m3u lists cue sheets, which in turn own their bins.
        foreach (var r in refs.ToArray())
            if (DiscSheet.SheetExtensions.Contains(Ext(r)) && File.Exists(r))
                refs.AddRange(DiscSheet.ReferencedFiles(r));
        return refs;
    }

    private static bool IsKnown(string path, IReadOnlyList<LibraryRootRecord> roots, HashSet<string> knownFiles)
    {
        foreach (var r in roots)
        {
            var rootPath = Path.Combine(r.LastDriveRoot, r.PathOnVolume);
            var rel = Path.GetRelativePath(rootPath, path);
            if (!rel.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(rel) &&
                knownFiles.Contains(LibraryDatabase.FileKey(r.Id, rel)))
                return true;
        }
        return false;
    }

    private static IEnumerable<string> EnumerateFiles(string folder)
    {
        var opts = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
        };
        return Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*", opts) : [];
    }

    private static string Join(string? a, string b) => string.IsNullOrEmpty(a) ? b : $"{a}, {b}";

    internal static string Ext(string path) => Path.GetExtension(path).ToLowerInvariant();
}
