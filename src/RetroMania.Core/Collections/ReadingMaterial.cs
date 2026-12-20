using RetroMania.Core.Data;
using RetroMania.Core.Import;
using RetroMania.Core.Library;
using RetroMania.Core.Metadata;

namespace RetroMania.Core.Collections;

/// <summary>
/// The magazines and books that come with a game collection: C64 Dreams' Magazine Module, and eXoDOS's own
/// guides plus the Magazines, Books and Catalogs folders of its media pack. They are added to the library as
/// things to read, under Magazines, Books and Catalogs, and are opened in Retro Mania's reader (comic-book archives) or
/// the PC's own reader (PDFs).
/// </summary>
public static class ReadingMaterial
{
    public const string MagazinesId = "magazines";
    public const string BooksId = "books";
    public const string SoundtracksId = "soundtracks";
    public const string CatalogsId = "catalogs";
    public const string VideosId = "videos";

    /// <summary>The kinds of file that count as something to read.</summary>
    public static readonly IReadOnlyList<string> Extensions = [".pdf", ".cbz", ".cbr", ".cb7"];

    /// <summary>Folder names that hold reading material, and which shelf each goes on.</summary>
    private static readonly Dictionary<string, string> ShelfNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Magazines"] = MagazinesId,
        ["Books"] = BooksId,
        ["Catalogs"] = CatalogsId,
        ["Catalogues"] = CatalogsId,
    };

    /// <summary>A folder of reading material and the shelf it goes on.</summary>
    public sealed record Shelf(string Folder, string PlatformId);

    /// <summary>What a download has to read: an archive still to unpack, folders, and single files.</summary>
    public sealed record Source(string Collection, string? Archive, IReadOnlyList<Shelf> Shelves, IReadOnlyList<string> LooseBooks)
    {
        public bool IsEmpty => Archive is null && Shelves.Count == 0 && LooseBooks.Count == 0;
    }

    private static bool IsDocument(string path) => Extensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    /// <summary>
    /// Looks in a collection's download folder for reading material: an archive of magazines (C64 Dreams'
    /// "Magazine Module" .7z), folders named Magazines, Books or Catalogs up to three levels down, and with
    /// <paramref name="looseBooks"/> the PDFs in the folder itself (eXoDOS's catalogue and manual).
    /// </summary>
    public static Source Find(string folder, string collection, bool looseBooks)
    {
        if (!Directory.Exists(folder))
            return new Source(collection, null, [], []);
        string? archive = null;
        foreach (var candidate in new[] { folder, Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(folder)) }.OfType<string>())
        {
            archive = SafeFiles(candidate, "*.7z")
                .FirstOrDefault(f => Path.GetFileName(f).Contains("Magazine", StringComparison.OrdinalIgnoreCase));
            if (archive is not null)
                break;
        }
        var shelves = new List<Shelf>();
        Walk(folder, 0);
        var loose = looseBooks ? SafeFiles(folder, "*.pdf").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList() : [];
        return new Source(collection, archive, shelves, loose);

        void Walk(string dir, int depth)
        {
            foreach (var sub in SafeDirectories(dir))
            {
                var name = Path.GetFileName(sub);
                if (ShelfNames.TryGetValue(name, out var platform))
                {
                    if (HasDocuments(sub))
                        shelves.Add(new Shelf(sub, platform));
                }
                else if (depth < 2 && !name.StartsWith('!') && !name.StartsWith('.'))
                {
                    Walk(sub, depth + 1);
                }
            }
        }
    }

    private static bool HasDocuments(string folder)
    {
        try
        {
            return Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Any(IsDocument);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static IEnumerable<string> SafeFiles(string folder, string pattern)
    {
        try
        {
            return Directory.GetFiles(folder, pattern);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static IEnumerable<string> SafeDirectories(string folder)
    {
        try
        {
            return Directory.GetDirectories(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>
    /// Unpacks a magazine archive into the collection's folder in the library, once. Returns the source to
    /// import: the unpacked Magazines folder in place of the archive.
    /// </summary>
    public static async Task<Source> InstallAsync(Source source, string destination, string? sevenZip,
        IProgress<CollectionProgress> progress, CancellationToken ct)
    {
        if (source.Archive is not { } archive)
            return source;
        var target = Path.Combine(destination, "Magazines");
        var marker = Path.Combine(destination, ".magazines-from.txt");
        var stamp = $"{Path.GetFileName(archive)}|{new FileInfo(archive).Length}";
        if (!(File.Exists(marker) && File.ReadAllText(marker) == stamp && Directory.Exists(target)))
        {
            if (sevenZip is null)
                throw new IOException("7-Zip is needed to unpack the magazines. Install 7-Zip (free, from 7-zip.org) and try again.");
            var root = Path.GetPathRoot(Path.GetFullPath(destination))!;
            var needed = new FileInfo(archive).Length + (1L << 30);
            var free = new DriveInfo(root).AvailableFreeSpace;
            if (free < needed)
                throw new IOException($"There isn't room for the magazines on {root}: they need about {needed / 1e9:N0} GB and {free / 1e9:N0} GB is free.");
            Directory.CreateDirectory(destination);
            await SevenZip.ExtractAsync(sevenZip, archive, destination, [@"Magazines\*"], [],
                new Progress<double>(f => progress.Report(new CollectionProgress($"Unpacking the magazines · {f:P0}", f * 0.8))), ct).ConfigureAwait(false);
            if (!Directory.Exists(target))
                throw new IOException($"{Path.GetFileName(archive)} has no Magazines folder inside.");
            File.WriteAllText(marker, stamp);
        }
        var shelves = source.Shelves.Where(s => !SamePath(s.Folder, target)).Append(new Shelf(target, MagazinesId)).ToList();
        return source with { Archive = null, Shelves = shelves };
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Adds everything in the source's folders to the library. A file's title is its name; its publication (the
    /// folder it sits under) is kept as its genre, so the genre filter picks one magazine. The first page of a
    /// comic-book archive becomes its cover. Files are left where they are.
    /// </summary>
    public static CollectionResult Import(LibraryDatabase db, ImageStore images, Source source,
        IProgress<CollectionProgress> progress, CancellationToken ct)
    {
        var items = new List<(string Root, string Relative, string PlatformId, string Publication)>();
        foreach (var shelf in source.Shelves)
        {
            foreach (var file in Directory.EnumerateFiles(shelf.Folder, "*", SearchOption.AllDirectories).Where(IsDocument)
                         .OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                var relative = Path.GetRelativePath(shelf.Folder, file);
                var parts = relative.Split(Path.DirectorySeparatorChar);
                // Magazines\Zzap!64\Zzap!64 - 001\Zzap!64 - 001.cbz: the publication is the first folder down.
                var publication = parts.Length > 1 ? parts[0] : Path.GetFileName(shelf.Folder);
                items.Add((shelf.Folder, relative, shelf.PlatformId, publication));
            }
        }
        foreach (var file in source.LooseBooks)
            items.Add((Path.GetDirectoryName(file)!, Path.GetFileName(file), BooksId, source.Collection + " guides"));

        var known = db.GetKnownFileKeys();
        var roots = new Dictionary<string, LibraryRootRecord>(StringComparer.OrdinalIgnoreCase);
        var problems = new List<string>();
        int added = 0, already = 0, withArt = 0;
        for (var i = 0; i < items.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var (rootFolder, relative, platformId, publication) = items[i];
            if (i % 5 == 0)
                progress.Report(new CollectionProgress($"Adding magazines and books · {i:N0} of {items.Count:N0}", 0.8 + 0.2 * i / items.Count));
            if (!roots.TryGetValue(rootFolder, out var root))
            {
                var split = Volumes.Split(rootFolder) ?? throw new IOException($"Can't identify the drive that holds {rootFolder}.");
                root = db.GetOrCreateRoot(split.Volume.Serial, split.Volume.Label, split.PathOnVolume, split.Volume.DriveRoot, true);
                roots[rootFolder] = root;
            }
            if (known.Contains(LibraryDatabase.FileKey(root.Id, relative)))
            {
                already++;
                continue;
            }
            var full = Path.Combine(rootFolder, relative);
            var title = Path.GetFileNameWithoutExtension(full);
            var game = new GameRecord
            {
                PlatformId = platformId,
                Title = title,
                SortTitle = GameName.MakeSortTitle(title),
                Genre = publication,
                Publisher = source.Collection,
                Description = platformId == MagazinesId
                    ? $"An issue of {publication}, from the {source.Collection} collection."
                    : $"From the {source.Collection} collection.",
            };
            try
            {
                db.AddGames([(game, [new GameFileRecord { RootId = root.Id, RelativePath = relative, Size = new FileInfo(full).Length }])]);
            }
            catch (IOException e)
            {
                problems.Add($"{title}: {e.Message}");
                continue;
            }
            db.AddUserCategory(game.Id, CategoryKind.Tag, source.Collection);
            var media = new List<MediaRecord>();
            if (ComicBook.IsComicBook(full) && ComicBook.Cover(full) is { } cover
                && images.Save(cover, platformId, MediaType.BoxFront, source.Collection) is { } saved)
            {
                media.Add(saved);
                withArt++;
            }
            // There is nothing for the websites to look up.
            game.MetaState = MetadataState.Done;
            db.SaveMetadata(game, media);
            added++;
        }
        progress.Report(new CollectionProgress($"Added {added:N0} magazines and books", 1));
        return new CollectionResult(added, already, withArt, problems);
    }
}
