using System.Globalization;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using RetroMania.Core.Data;
using RetroMania.Core.Import;
using RetroMania.Core.Library;
using RetroMania.Core.Metadata;

namespace RetroMania.Core.Collections;

/// <summary>
/// The eXoDOS Media Pack: a separate download of MS-DOS books, company catalogues and magazines. Each kind comes
/// as one zip (DOSBooks.zip, DOSCatalogs.zip, DOSMagazines.zip) holding the PDFs under eXo\, a LaunchBox list
/// with each one's title, date, publisher and notes, and a cover picture for each. DOSSoundtracks.zip holds one
/// zip of music files per album, and DOSVideos.zip a folder of video files per title, with the same kind of list
/// and covers. Only the PDFs, the albums, the video files, the lists and the covers are unpacked; the disk
/// magazines (DOS programs) and the videos that come as disc images are left.
/// </summary>
public static class ExoMediaPack
{
    /// <summary>The folder inside the eXoDOS collection folder that the pack is unpacked into.</summary>
    public const string FolderName = "Media Pack";

    /// <summary>One of the pack's zips: the shelf its documents go on, and the genre for entries that give none.</summary>
    public sealed record Part(string Zip, string PlatformId, string Kind);

    private static readonly (string File, string PlatformId, string Kind)[] Zips =
    [
        ("DOSMagazines.zip", ReadingMaterial.MagazinesId, "Magazines"),
        ("DOSBooks.zip", ReadingMaterial.BooksId, "Books"),
        ("DOSCatalogs.zip", ReadingMaterial.CatalogsId, "Catalogues"),
        ("DOSSoundtracks.zip", ReadingMaterial.SoundtracksId, "Soundtracks"),
        ("DOSVideos.zip", ReadingMaterial.VideosId, "Videos"),
    ];

    private static readonly string[] VideoExtensions = [".mp4", ".mkv", ".avi", ".webm", ".mov", ".m4v"];

    public static bool IsVideo(string name) => VideoExtensions.Contains(Path.GetExtension(name).ToLowerInvariant());

    /// <summary>The playlist written into each unpacked album's folder; it is the album's file in the library.</summary>
    public const string PlaylistName = "album.m3u";

    private static readonly string[] AudioExtensions = [".flac", ".mp3", ".ogg", ".opus", ".wav", ".m4a", ".wma"];

    public static bool IsAudio(string name) => AudioExtensions.Contains(Path.GetExtension(name).ToLowerInvariant());

    /// <summary>An album's tracks in playing order: the audio files in its folder, by name ("2" before "10").</summary>
    public static IReadOnlyList<string> Tracks(string albumFolder) =>
        Directory.Exists(albumFolder)
            ? Directory.EnumerateFiles(albumFolder, "*", SearchOption.AllDirectories).Where(IsAudio)
                .OrderBy(f => Path.GetRelativePath(albumFolder, f), ComicBook.ByNumber).ToList()
            : [];

    private static readonly string[] DocumentRoots = ["eXo/Books/", "eXo/Catalogs/", "eXo/Magazines/"];

    /// <summary>
    /// Finds the pack's zips in a folder: in the folder itself or its Content folder, or under a Media Pack or
    /// eXoDOS folder inside it (the torrent downloads to "Media Pack\eXoDOS\Content").
    /// </summary>
    public static IReadOnlyList<Part> Find(string folder)
    {
        if (!Directory.Exists(folder))
            return [];
        string[] places =
        [
            "", "Content", @"eXoDOS\Content", @"Media Pack\eXoDOS\Content", @"Media Pack\Content", "Media Pack",
        ];
        foreach (var place in places)
        {
            var dir = Path.Combine(folder, place);
            var parts = Zips.Where(z => File.Exists(Path.Combine(dir, z.File)))
                .Select(z => new Part(Path.Combine(dir, z.File), z.PlatformId, z.Kind)).ToList();
            if (parts.Count > 0)
                return parts;
        }
        return [];
    }

    private static bool IsDocument(string name) =>
        ReadingMaterial.Extensions.Contains(Path.GetExtension(name).ToLowerInvariant());

    /// <summary>Where an entry of a zip goes under the pack's folder, or null for an entry that isn't wanted.</summary>
    internal static string? Target(string entryName)
    {
        var name = entryName.Replace('\\', '/');
        if (name.EndsWith('/') || name.Split('/').Any(p => p is ".." or ""))
            return null;
        if (DocumentRoots.Any(r => name.StartsWith(r, StringComparison.OrdinalIgnoreCase)) && IsDocument(name))
            return name["eXo/".Length..];
        // Videos\<title>\<file>.mp4, with any subtitles beside it.
        if (name.StartsWith("eXo/Videos/", StringComparison.OrdinalIgnoreCase)
            && (IsVideo(name) || Path.GetExtension(name).ToLowerInvariant() is ".srt" or ".vtt"))
            return name["eXo/".Length..];
        // One zip per album, unpacked into a folder of its own.
        if (name.StartsWith("eXo/Soundtracks/", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
            && name.Count(c => c == '/') == 2)
            return name["eXo/".Length..];
        if (name.StartsWith("Data/Platforms/", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)
            && name.Count(c => c == '/') == 2)
            return name["Data/Platforms/".Length..];
        // Images\<list name>\Box - Front\<title>-01.png, sometimes with a region folder between.
        var parts = name.Split('/');
        if (parts.Length >= 4 && parts[0].Equals("Images", StringComparison.OrdinalIgnoreCase)
            && parts[2].Equals("Box - Front", StringComparison.OrdinalIgnoreCase))
            return "Covers/" + parts[1] + "/" + parts[^1];
        return null;
    }

    /// <summary>
    /// Unpacks the pack's documents, lists and covers into <paramref name="destination"/>. Files already there
    /// at their full size are left, so a stopped run carries on. Throws <see cref="IOException"/> when there
    /// isn't room or a zip can't be read.
    /// </summary>
    public static void Install(IReadOnlyList<Part> parts, string destination, IProgress<CollectionProgress> progress, CancellationToken ct)
    {
        Directory.CreateDirectory(destination);
        var root = Path.GetFullPath(destination) + Path.DirectorySeparatorChar;
        try
        {
            var work = new List<(Part Part, List<(string Entry, string Target, long Size)> Files)>();
            long total = 0;
            foreach (var part in parts)
            {
                progress.Report(new CollectionProgress($"Reading {Path.GetFileName(part.Zip)}", null));
                using var zip = ZipFile.OpenRead(part.Zip);
                var files = new List<(string, string, long)>();
                foreach (var entry in zip.Entries)
                {
                    if (Target(entry.FullName) is not { } relative)
                        continue;
                    var target = Path.GetFullPath(Path.Combine(destination, relative));
                    if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (IsAlbum(target)
                            ? File.Exists(AlbumMarker(target)) && File.ReadAllText(AlbumMarker(target)) == entry.Length.ToString(CultureInfo.InvariantCulture)
                            : File.Exists(target) && new FileInfo(target).Length == entry.Length)
                        continue;
                    files.Add((entry.FullName, target, entry.Length));
                    total += entry.Length;
                }
                work.Add((part, files));
            }
            if (total == 0)
                return;
            var drive = Path.GetPathRoot(root)!;
            var free = new DriveInfo(drive).AvailableFreeSpace;
            if (free < total + (2L << 30))
                throw new IOException($"There isn't room for the Media Pack on {drive}: it needs about {total / 1e9:N0} GB and {free / 1e9:N0} GB is free.");

            long done = 0;
            var buffer = new byte[1 << 20];
            foreach (var (part, files) in work)
            {
                if (files.Count == 0)
                    continue;
                var wanted = files.ToDictionary(f => f.Entry, StringComparer.Ordinal);
                using var zip = ZipFile.OpenRead(part.Zip);
                foreach (var entry in zip.Entries)
                {
                    if (!wanted.TryGetValue(entry.FullName, out var file))
                        continue;
                    ct.ThrowIfCancellationRequested();
                    Directory.CreateDirectory(Path.GetDirectoryName(file.Target)!);
                    var partial = file.Target + ".part";
                    using (var from = entry.Open())
                    using (var to = File.Create(partial))
                    {
                        int read;
                        while ((read = from.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            ct.ThrowIfCancellationRequested();
                            to.Write(buffer, 0, read);
                            done += read;
                            progress.Report(new CollectionProgress(
                                $"Unpacking the Media Pack's {part.Kind.ToLowerInvariant()} · {done / 1e9:N1} of {total / 1e9:N1} GB", 0.9 * done / total));
                        }
                    }
                    if (IsAlbum(file.Target))
                    {
                        UnpackAlbum(partial, AlbumFolder(file.Target), ct);
                        File.Delete(partial);
                        File.WriteAllText(AlbumMarker(file.Target), file.Size.ToString(CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        File.Move(partial, file.Target, overwrite: true);
                    }
                }
            }
        }
        catch (InvalidDataException e)
        {
            throw new IOException("A Media Pack zip can't be read. It may not have finished downloading: " + e.Message, e);
        }
    }

    private static bool IsAlbum(string target) => target.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

    /// <summary>An album zip's own folder: the zip's path without ".zip".</summary>
    private static string AlbumFolder(string target) => target[..^4].TrimEnd(' ', '.');

    private static string AlbumMarker(string target) => Path.Combine(AlbumFolder(target), ".unpacked");

    /// <summary>Unpacks an album's music and cover into its folder and writes its playlist.</summary>
    private static void UnpackAlbum(string zipFile, string folder, CancellationToken ct)
    {
        Directory.CreateDirectory(folder);
        var root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
        using (var zip = ZipFile.OpenRead(zipFile))
        {
            foreach (var entry in zip.Entries)
            {
                ct.ThrowIfCancellationRequested();
                var name = entry.FullName.Replace('\\', '/');
                if (name.EndsWith('/') || !(IsAudio(name) || Path.GetExtension(name).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png"))
                    continue;
                var target = Path.GetFullPath(Path.Combine(folder, name));
                if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    continue;
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                entry.ExtractToFile(target, overwrite: true);
            }
        }
        var tracks = Tracks(folder).Select(t => Path.GetRelativePath(folder, t));
        File.WriteAllLines(Path.Combine(folder, PlaylistName), tracks, new System.Text.UTF8Encoding(false));
    }

    /// <summary>
    /// Adds the unpacked pack to the library from its lists: each PDF with its title, year, publisher and notes,
    /// its series or subject as the genre, and its cover. Entries already added are left alone.
    /// </summary>
    public static CollectionResult Import(LibraryDatabase db, ImageStore images, string packFolder,
        IProgress<CollectionProgress> progress, CancellationToken ct)
    {
        (string List, string PlatformId, string Fallback)[] lists =
        [
            ("MS-DOS Magazines & Newsletters", ReadingMaterial.MagazinesId, "Magazines"),
            ("MS-DOS Books", ReadingMaterial.BooksId, "Books"),
            ("MS-DOS Catalogs", ReadingMaterial.CatalogsId, "Software catalogues"),
            ("Soundtracks", ReadingMaterial.SoundtracksId, "Soundtracks"),
            ("MS-DOS Videos", ReadingMaterial.VideosId, "Videos"),
        ];
        var problems = new List<string>();
        int added = 0, already = 0, withArt = 0;
        if (!Directory.Exists(packFolder))
            return new CollectionResult(0, 0, 0, problems);
        var split = Volumes.Split(packFolder) ?? throw new IOException($"Can't identify the drive that holds {packFolder}.");
        var root = db.GetOrCreateRoot(split.Volume.Serial, split.Volume.Label, split.PathOnVolume, split.Volume.DriveRoot, true);
        var known = db.GetKnownFileKeys();

        foreach (var (list, platformId, fallback) in lists)
        {
            var xml = Path.Combine(packFolder, list + ".xml");
            if (!File.Exists(xml))
                continue;
            XDocument doc;
            using (var reader = XmlReader.Create(xml, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
                doc = XDocument.Load(reader);
            var covers = Path.Combine(packFolder, "Covers", list);
            var entries = doc.Root?.Elements("Game").ToList() ?? [];
            for (var i = 0; i < entries.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                if (i % 10 == 0)
                    progress.Report(new CollectionProgress($"Adding {fallback.ToLowerInvariant()} · {i:N0} of {entries.Count:N0}", 0.9 + 0.1 * i / entries.Count));
                var e = entries[i];
                var path = ((string?)e.Element("ApplicationPath") ?? "").Replace('/', '\\');
                var title = ((string?)e.Element("Title") ?? "").Trim();
                if (title.Length == 0)
                    continue;
                // What the entry adds: one thing, except a video title of several files, which adds each file.
                var items = new List<(string Relative, string Title)>();
                if (platformId == ReadingMaterial.SoundtracksId)
                {
                    // The list starts a music player with the album's zip: "..\..\..\Soundtracks\Dune- Spice Opera.zip".
                    var zip = Path.GetFileName(((string?)e.Element("CommandLine") ?? "").Trim().Trim('"').Replace('/', '\\'));
                    if (!zip.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                        continue;
                    items.Add((Path.Combine("Soundtracks", zip[..^4].TrimEnd(' ', '.'), PlaylistName), title));
                }
                else if (platformId == ReadingMaterial.VideosId)
                {
                    // The list starts a script in the title's folder: "eXo\Videos\<title>\<title>.bat". The folder's video files are what is added.
                    if (!path.StartsWith(@"eXo\Videos\", StringComparison.OrdinalIgnoreCase) || path.Split('\\').Contains(".."))
                        continue;
                    var folder = Path.GetDirectoryName(path[@"eXo\".Length..]) ?? "";
                    var full = Path.Combine(packFolder, folder);
                    var files = folder.Length > "Videos".Length && Directory.Exists(full)
                        ? Directory.EnumerateFiles(full).Where(IsVideo).Select(Path.GetFileName).OfType<string>().Order(ComicBook.ByNumber).ToList()
                        : [];
                    // Titles that come as disc images have no video file: they are left.
                    foreach (var file in files)
                    {
                        // "G4 Icons Episode 09 Will Wright" under "G4 Icons" is "G4 Icons: Episode 09 Will Wright".
                        var part = Path.GetFileNameWithoutExtension(file);
                        if (part.StartsWith(title, StringComparison.OrdinalIgnoreCase) && part.Length > title.Length)
                            part = part[title.Length..].TrimStart(' ', '-', ':');
                        items.Add((Path.Combine(folder, file), files.Count == 1 ? title : $"{title}: {part}"));
                    }
                }
                else
                {
                    // Disk magazines start a DOS program; only documents are added.
                    if (!IsDocument(path) || !path.StartsWith(@"eXo\", StringComparison.OrdinalIgnoreCase))
                        continue;
                    items.Add((path[@"eXo\".Length..], title));
                }
                foreach (var (relative, itemTitle) in items)
                {
                    if (relative.Split('\\').Contains(".."))
                        continue;
                    if (known.Contains(LibraryDatabase.FileKey(root.Id, relative)))
                    {
                        already++;
                        continue;
                    }
                    var full = Path.Combine(packFolder, relative);
                    if (!File.Exists(full))
                    {
                        problems.Add($"{itemTitle}: {relative} is missing");
                        continue;
                    }
                    var game = new GameRecord
                    {
                        PlatformId = platformId,
                        Title = itemTitle,
                        SortTitle = GameName.MakeSortTitle((string?)e.Element("SortTitle") is { Length: > 0 } sort && items.Count == 1 ? sort : itemTitle),
                        Year = DateTimeOffset.TryParse((string?)e.Element("ReleaseDate"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date.Year : null,
                        Publisher = Text(e, "Publisher"),
                        Developer = Text(e, "Developer"),
                        Genre = Subject((string?)e.Element("Genre"), fallback),
                        Description = Text(e, "Notes"),
                    };
                    db.AddGames([(game, [new GameFileRecord { RootId = root.Id, RelativePath = relative, Size = new FileInfo(full).Length }])]);
                    known.Add(LibraryDatabase.FileKey(root.Id, relative));
                    db.AddUserCategory(game.Id, CategoryKind.Tag, ExoDos.Name);
                    var media = new List<MediaRecord>();
                    if (Cover(covers, title) is { } cover)
                    {
                        try
                        {
                            if (images.Save(File.ReadAllBytes(cover), platformId, MediaType.BoxFront, ExoDos.Name) is { } saved)
                            {
                                media.Add(saved);
                                withArt++;
                            }
                        }
                        catch (IOException)
                        {
                        }
                    }
                    game.MetaState = MetadataState.Done;
                    db.SaveMetadata(game, media);
                    added++;
                }
            }
        }
        progress.Report(new CollectionProgress($"Added {added:N0} from the Media Pack", 1));
        return new CollectionResult(added, already, withArt, problems);
    }

    private static string? Text(XElement e, string name) =>
        ((string?)e.Element(name))?.Trim() is { Length: > 0 } text ? text : null;

    /// <summary>"Magazine / PC World" gives "PC World"; "Books / Programming; Books / Graphics" gives "Programming".</summary>
    internal static string Subject(string? genre, string fallback)
    {
        var first = (genre ?? "").Split(';')[0];
        var subject = first.Contains('/') ? first[(first.IndexOf('/') + 1)..] : first;
        return subject.Trim() is { Length: > 0 } s ? s : fallback;
    }

    /// <summary>The cover LaunchBox keeps for a title: the title with awkward characters as underscores, then -01.</summary>
    private static string? Cover(string folder, string title)
    {
        if (!Directory.Exists(folder))
            return null;
        var stem = C64Dreams.ArtworkName(title) + "-01";
        foreach (var ext in new[] { ".jpg", ".png", ".jpeg" })
        {
            var file = Path.Combine(folder, stem + ext);
            if (File.Exists(file))
                return file;
        }
        return null;
    }
}
