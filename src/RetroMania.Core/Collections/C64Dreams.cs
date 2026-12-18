using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using RetroMania.Core.Data;
using RetroMania.Core.Import;
using RetroMania.Core.Library;
using RetroMania.Core.Metadata;
using RetroMania.Core.Platforms;

namespace RetroMania.Core.Collections;

public sealed record CollectionProgress(string Text, double? Fraction);

public sealed record CollectionResult(int Added, int AlreadyInLibrary, int WithArtwork, IReadOnlyList<string> Problems);

/// <summary>
/// C64 Dreams, Zombeaver's curated collection of about 3,500 Commodore 64 games set up for LaunchBox. Retro Mania
/// unpacks the games, the collection's own RetroArch (with its per-game settings) and its helper tools into
/// Library\Collections\C64 Dreams, keeps its info and artwork, and starts each game with the collection's script.
/// </summary>
public static partial class C64Dreams
{
    public const string Name = "C64 Dreams";
    public const string EmulatorName = "C64 Dreams";

    /// <summary>The download: the .7z archives as published, or a copy that has already been unpacked.</summary>
    public sealed record Source(string? Archive, IReadOnlyList<string> Hotfixes, string? UnpackedBase)
    {
        public string Describe => Archive is not null
            ? Path.GetFileName(Archive) + (Hotfixes.Count > 0 ? $" and {Hotfixes.Count} hotfix" : "")
            : UnpackedBase!;
    }

    /// <summary>Kinds of LaunchBox artwork to bring in. Others (3D boxes, flyers, discs) are left out.</summary>
    private static readonly string[] ImageKinds =
        ["Box - Front", "Box - Front - Reconstructed", "Fanart - Box - Front", "Box - Back", "Box - Back - Reconstructed",
         "Screenshot - Gameplay", "Screenshot - Game Title", "Clear Logo", "Fanart - Background"];

    /// <summary>The collection's folders the games use. Antimicro maps a controller's right stick to keys for some games.</summary>
    private static readonly string[] Parts = ["Games", "Retroarch", "Utilities", "Antimicro"];

    /// <summary>Recognises a C64 Dreams download in a folder (or the folder above or below it).</summary>
    public static Source? Find(string folder)
    {
        if (!Directory.Exists(folder))
            return null;
        var archives = Directory.GetFiles(folder, "*.7z");
        var main = archives
            .Where(a => Path.GetFileName(a).StartsWith("C64 Dreams v", StringComparison.OrdinalIgnoreCase)
                && !Path.GetFileName(a).Contains("Hotfix", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(a => new FileInfo(a).Length)
            .FirstOrDefault();
        var hotfixes = archives
            .Where(a => Path.GetFileName(a).StartsWith("C64 Dreams", StringComparison.OrdinalIgnoreCase)
                && Path.GetFileName(a).Contains("Hotfix", StringComparison.OrdinalIgnoreCase))
            .OrderBy(a => File.GetLastWriteTimeUtc(a))
            .ToList();
        if (main is not null)
            return new Source(main, hotfixes, null);

        foreach (var candidate in new[] { folder, Path.Combine(folder, Name), Path.GetDirectoryName(folder) ?? folder })
            if (IsUnpackedBase(candidate))
                return new Source(null, [], candidate);
        return null;
    }

    private static bool IsUnpackedBase(string folder) =>
        File.Exists(Path.Combine(folder, "Data", "Platforms", "Games.xml")) && Directory.Exists(Path.Combine(folder, Name, "Games"));

    /// <summary>
    /// Puts the collection into <paramref name="destination"/>: Games, Retroarch and Utilities, the game list as
    /// Games.xml, and the artwork the library uses in Artwork. An archive already unpacked there is not unpacked again.
    /// </summary>
    public static async Task InstallAsync(Source source, string destination, string? sevenZip,
        IProgress<CollectionProgress> progress, CancellationToken ct)
    {
        Directory.CreateDirectory(destination);
        if (source.Archive is { } archive)
        {
            var marker = Path.Combine(destination, ".unpacked-from.txt");
            var stamp = string.Join(Environment.NewLine, new[] { archive }.Concat(source.Hotfixes)
                .Select(a => $"{Path.GetFileName(a)}|{new FileInfo(a).Length}"));
            var unpackedBefore = File.Exists(marker) && File.ReadAllText(marker) == stamp && File.Exists(Path.Combine(destination, "Games.xml"));
            var missing = Parts.Where(p => !Directory.Exists(Path.Combine(destination, p))).ToList();
            if (unpackedBefore && missing.Count == 0)
            {
                progress.Report(new CollectionProgress($"{Name} is already unpacked in your library", 0.9));
                return;
            }
            if (sevenZip is null)
                throw new IOException("7-Zip is needed to unpack C64 Dreams.");
            if (unpackedBefore)
            {
                // Unpacked by an earlier version that left a folder out: add just that, keeping everything else.
                var add = Path.Combine(destination, ".unpack");
                if (Directory.Exists(add))
                    Directory.Delete(add, true);
                await SevenZip.ExtractAsync(sevenZip, archive, add, [.. missing.Select(p => $@"C64 Dreams\C64 Dreams\{p}\*")], [],
                    new Progress<double>(f => progress.Report(new CollectionProgress($"Adding {string.Join(", ", missing)} to {Name} · {f:P0}", f * 0.9))), ct);
                Place(Path.Combine(add, Name), destination, move: true, ct);
                Directory.Delete(add, true);
                return;
            }
            var work = Path.Combine(destination, ".unpack");
            if (Directory.Exists(work))
                Directory.Delete(work, true);
            List<string> include =
            [
                .. Parts.Select(p => $@"C64 Dreams\C64 Dreams\{p}\*"),
                @"C64 Dreams\Data\Platforms\Games.xml",
                .. ImageKinds.Select(k => $@"C64 Dreams\Images\C64 Dreams\{k}\*"),
            ];
            await SevenZip.ExtractAsync(sevenZip, archive, work, include, [@"C64 Dreams\C64 Dreams\Games\!Backup"],
                new Progress<double>(f => progress.Report(new CollectionProgress($"Unpacking {Name} · {f:P0}", f * 0.9))), ct);
            var unpacked = Path.Combine(work, Name);
            foreach (var hotfix in source.Hotfixes)
            {
                progress.Report(new CollectionProgress($"Applying {Path.GetFileNameWithoutExtension(hotfix)}", 0.9));
                var fix = Path.Combine(work, ".hotfix");
                await SevenZip.ExtractAsync(sevenZip, hotfix, fix, [], [], null, ct);
                // A hotfix is unpacked over the collection's base folder, the one that holds LaunchBox.exe.
                MergeInto(fix, unpacked, move: true, ct);
                Directory.Delete(fix, true);
            }
            progress.Report(new CollectionProgress("Moving the games into your library", 0.92));
            Place(unpacked, destination, move: true, ct);
            Directory.Delete(work, true);
            File.WriteAllText(marker, stamp);
        }
        else
        {
            var root = source.UnpackedBase!;
            var parts = Parts.Select(p => Path.Combine(root, Name, p)).Where(Directory.Exists).ToList();
            var total = parts.Sum(p => Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories).Count());
            var done = 0;
            foreach (var part in parts)
            {
                var target = Path.Combine(destination, Path.GetFileName(part));
                foreach (var file in Directory.EnumerateFiles(part, "*", SearchOption.AllDirectories))
                {
                    ct.ThrowIfCancellationRequested();
                    var relative = Path.GetRelativePath(part, file);
                    if (relative.StartsWith("!Backup", StringComparison.OrdinalIgnoreCase))
                        continue;
                    var to = Path.Combine(target, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                    File.Copy(file, to, overwrite: true);
                    if (++done % 500 == 0)
                        progress.Report(new CollectionProgress($"Copying {Name} · {done:N0} of {total:N0} files", 0.95 * done / Math.Max(1, total)));
                }
            }
            File.Copy(Path.Combine(root, "Data", "Platforms", "Games.xml"), Path.Combine(destination, "Games.xml"), overwrite: true);
            var art = Path.Combine(root, "Images", Name);
            if (Directory.Exists(art))
                CopyArtwork(art, Path.Combine(destination, "Artwork", Name), ct);
        }
    }

    /// <summary>Moves an unpacked collection's parts into place, keeping saves and settings already there.</summary>
    private static void Place(string unpacked, string destination, bool move, CancellationToken ct)
    {
        foreach (var part in Parts)
        {
            var from = Path.Combine(unpacked, Name, part);
            if (!Directory.Exists(from))
                continue;
            var to = Path.Combine(destination, part);
            if (!Directory.Exists(to) && move)
                Directory.Move(from, to);
            else
                MergeInto(from, to, move, ct);
        }
        var list = Path.Combine(unpacked, "Data", "Platforms", "Games.xml");
        if (File.Exists(list))
            File.Copy(list, Path.Combine(destination, "Games.xml"), overwrite: true);
        var art = Path.Combine(unpacked, "Images", Name);
        if (Directory.Exists(art))
        {
            var target = Path.Combine(destination, "Artwork", Name);
            if (Directory.Exists(target))
                Directory.Delete(target, true);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            Directory.Move(art, target);
        }
    }

    private static void MergeInto(string from, string to, bool move, CancellationToken ct)
    {
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            ct.ThrowIfCancellationRequested();
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if (move)
                File.Move(file, target, overwrite: true);
            else
                File.Copy(file, target, overwrite: true);
        }
    }

    private static void CopyArtwork(string from, string to, CancellationToken ct)
    {
        foreach (var kind in ImageKinds)
        {
            var dir = Path.Combine(from, kind);
            if (Directory.Exists(dir))
                MergeInto(dir, Path.Combine(to, kind), move: false, ct);
        }
    }

    /// <summary>One game from the collection's list.</summary>
    public sealed record Entry(string Title, string Folder, string Script, string? Developer, string? Publisher, int? Year,
        string? Genre, string? Notes, int? Players, string? Series);

    /// <summary>Reads the collection's game list (LaunchBox's Games.xml).</summary>
    public static IReadOnlyList<Entry> ReadList(string collectionFolder)
    {
        var doc = XDocument.Load(Path.Combine(collectionFolder, "Games.xml"));
        var result = new List<Entry>();
        foreach (var g in doc.Root!.Elements("Game"))
        {
            string? Text(string name) => g.Element(name)?.Value is { Length: > 0 } v ? v.Trim() : null;
            if (Text("Title") is not { } title || Text("ApplicationPath") is not { } app)
                continue;
            // "C64 Dreams\Games\Guardian\Guardian.vbs": the folder under Games, and the script the .vbs runs.
            var parts = app.Split('\\');
            if (parts.Length < 4 || !parts[1].Equals("Games", StringComparison.OrdinalIgnoreCase))
                continue;
            var folder = string.Join('\\', parts[2..^1]);
            var script = ScriptFor(Path.Combine(collectionFolder, "Games", folder), parts[^1]);
            int? year = DateTime.TryParse(Text("ReleaseDate"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date.Year : null;
            int? players = int.TryParse(Text("MaxPlayers"), out var p) && p > 0 ? p : null;
            result.Add(new Entry(title, folder, script, Text("Developer"), Text("Publisher"), year, Text("Genre"), Text("Notes"), players, Text("Series")));
        }
        return result;
    }

    /// <summary>The batch file a game's .vbs starts (usually Game.bat).</summary>
    internal static string ScriptFor(string gameFolder, string vbsName)
    {
        var vbs = Path.Combine(gameFolder, vbsName);
        if (File.Exists(vbs) && RunsBatch().Match(File.ReadAllText(vbs)) is { Success: true } m && File.Exists(Path.Combine(gameFolder, m.Groups[1].Value)))
            return m.Groups[1].Value;
        return "Game.bat";
    }

    [GeneratedRegex("\"([^\"]+\\.bat)\"", RegexOptions.IgnoreCase)]
    private static partial Regex RunsBatch();

    /// <summary>LaunchBox names artwork after the title with characters Windows can't use (and apostrophes) as "_".</summary>
    internal static string ArtworkName(string title)
    {
        var bad = Path.GetInvalidFileNameChars();
        return new string(title.Select(c => bad.Contains(c) || c == '\'' ? '_' : c).ToArray());
    }

    /// <summary>
    /// Adds the collection's games to the library, with its info and artwork. Games already added are left
    /// alone, so running it again after an update only adds what is new.
    /// </summary>
    public static CollectionResult Import(LibraryDatabase db, ImageStore images, string collectionFolder,
        IReadOnlyCollection<string> mediaTypes, IProgress<CollectionProgress> progress, CancellationToken ct)
    {
        var platform = PlatformCatalog.Find("c64")!;
        var split = Volumes.Split(collectionFolder) ?? throw new IOException($"Can't identify the drive that holds {collectionFolder}.");
        var root = db.GetOrCreateRoot(split.Volume.Serial, split.Volume.Label, split.PathOnVolume, split.Volume.DriveRoot, true);
        var known = db.GetKnownFileKeys();
        var entries = ReadList(collectionFolder);
        var artwork = Path.Combine(collectionFolder, "Artwork");
        var local = new LocalMedia();
        var problems = new List<string>();
        int added = 0, already = 0, withArt = 0;

        for (var i = 0; i < entries.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var e = entries[i];
            if (i % 25 == 0)
                progress.Report(new CollectionProgress($"Adding {Name} games · {i:N0} of {entries.Count:N0}", (double)i / entries.Count));
            var relative = Path.Combine("Games", e.Folder, e.Script);
            if (known.Contains(LibraryDatabase.FileKey(root.Id, relative)))
            {
                already++;
                continue;
            }
            var full = Path.Combine(collectionFolder, relative);
            if (!File.Exists(full))
            {
                problems.Add($"{e.Title}: {relative} is missing");
                continue;
            }
            var game = new GameRecord
            {
                PlatformId = platform.Id,
                Title = e.Title,
                SortTitle = GameName.MakeSortTitle(e.Title),
                Year = e.Year,
                Developer = e.Developer,
                Publisher = e.Publisher,
                Genre = e.Genre,
                Players = e.Players,
                Description = e.Notes,
                Series = e.Series,
                Emulator = EmulatorKind.C64Dreams.ToString(),
            };
            var file = new GameFileRecord { RootId = root.Id, RelativePath = relative, Size = new FileInfo(full).Length };
            db.AddGames([(game, [file])]);
            db.AddUserCategory(game.Id, CategoryKind.Tag, Name);

            var media = new List<MediaRecord>();
            if (Directory.Exists(artwork))
            {
                var probe = new GameRecord { Title = e.Title, DbName = ArtworkName(e.Title), PlatformId = platform.Id };
                foreach (var found in local.Find([artwork], new LookupRequest(probe, platform, null, null, null), "Europe"))
                {
                    // Only this game's own pictures, not another game with a similar name.
                    if (!mediaTypes.Contains(found.Type) || !SameName(found.Url, probe.DbName))
                        continue;
                    try
                    {
                        if (images.Save(File.ReadAllBytes(found.Url), platform.Id, found.Type, Name) is { } saved)
                            media.Add(saved);
                    }
                    catch (IOException)
                    {
                    }
                }
            }
            if (media.Count > 0)
                withArt++;
            // The collection's own info is complete; the websites are only asked when the user asks for it.
            game.MetaState = MetadataState.Done;
            db.SaveMetadata(game, media);
            added++;
        }
        progress.Report(new CollectionProgress($"Added {added:N0} {Name} games", 1));
        return new CollectionResult(added, already, withArt, problems);
    }

    private static bool SameName(string path, string artworkName) =>
        CopyNumber().Replace(Path.GetFileNameWithoutExtension(path), "").Equals(artworkName, StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"-\d{2}$")]
    private static partial Regex CopyNumber();

    /// <summary>The collection folder a game's script belongs to: Collections\C64 Dreams for Games\X\Game.bat.</summary>
    public static string CollectionFolderOf(string script) =>
        Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(script)!)!)!;
}
