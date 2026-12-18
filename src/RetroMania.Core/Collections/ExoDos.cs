using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using RetroMania.Core.Data;
using RetroMania.Core.Import;
using RetroMania.Core.Library;
using RetroMania.Core.Metadata;
using RetroMania.Core.Platforms;

namespace RetroMania.Core.Collections;

/// <summary>What happens to the game zips, the largest part of eXoDOS by far.</summary>
public enum ExoDosGames
{
    /// <summary>Copy them into the library and leave the download as it is.</summary>
    Copy,

    /// <summary>Move them into the library, removing each from the download once it is copied.</summary>
    Move,

    /// <summary>Leave them in the download, and set eXoDOS up there.</summary>
    Leave,
}

/// <summary>
/// eXoDOS, the eXo project's collection of about 7,700 DOS games, each set up to run in the DOSBox build and
/// settings that suit it. Retro Mania does what the collection's setup does for LaunchBox: unpacks its tools and
/// launch files, takes its game list, artwork and videos, and starts each game with the collection's own launcher.
/// Games are unzipped the first time they are played, as eXoDOS itself does.
/// </summary>
public static partial class ExoDos
{
    public const string Name = "eXoDOS";
    public const string EmulatorName = "eXoDOS";

    private const string ListFile = "MS-DOS.xml";

    /// <summary>Kinds of LaunchBox artwork to bring in. Others (3D boxes, discs, flyers) are left out.</summary>
    private static readonly string[] ImageKinds =
        ["Box - Front", "Box - Front - Reconstructed", "Fanart - Box - Front", "Box - Back", "Box - Back - Reconstructed",
         "Screenshot - Gameplay", "Screenshot - Game Title", "Clear Logo", "Fanart - Background"];

    /// <summary>A download: the folder that holds Content and eXo, as the torrent arrives.</summary>
    public sealed record Source(string Folder)
    {
        public string Content => Path.Combine(Folder, "Content");
        public string Games => Path.Combine(Folder, "eXo", "eXoDOS");
        public string Tools => Path.Combine(Folder, "eXo", "util", "util.zip");
    }

    /// <summary>Recognises an eXoDOS download in a folder (or the folder above or below it).</summary>
    public static Source? Find(string folder)
    {
        if (!Directory.Exists(folder))
            return null;
        foreach (var candidate in new[] { folder, Path.Combine(folder, Name), Path.GetDirectoryName(folder) ?? folder })
        {
            var source = new Source(candidate);
            if (Directory.Exists(source.Games) && File.Exists(source.Tools)
                && Directory.Exists(source.Content) && Directory.EnumerateFiles(source.Content, "XO*Metadata.zip").Any())
                return source;
        }
        return null;
    }

    /// <summary>How many bytes of game zips the download holds, to say how much room a copy needs.</summary>
    public static long GamesSize(Source source) =>
        Directory.EnumerateFiles(source.Games, "*.zip").Sum(f => new FileInfo(f).Length);

    /// <summary>
    /// Sets eXoDOS up in <paramref name="destination"/> (the download itself when the games are left there): its
    /// tools and DOSBox builds in eXo\util and eXo\emulators, each game's launch files in eXo\eXoDOS\!dos, the
    /// game list, artwork and videos, and the game zips. Each step that has already been done is skipped, so an
    /// interrupted copy carries on where it stopped.
    /// </summary>
    public static async Task InstallAsync(Source source, string destination, ExoDosGames games,
        IProgress<CollectionProgress> progress, CancellationToken ct)
    {
        if (games == ExoDosGames.Leave)
            destination = source.Folder;
        var eXo = Path.Combine(destination, "eXo");
        Directory.CreateDirectory(eXo);

        // Tools: util.zip into eXo\util, then the emulators it carries (EXTDOS) into eXo and the extras (OPTDOS) into util.
        await Once(destination, "tools", source.Tools, () =>
        {
            progress.Report(new CollectionProgress("Unpacking eXoDOS's tools and DOSBox builds", 0.01));
            var util = Path.Combine(eXo, "util");
            using var zip = ZipFile.OpenRead(source.Tools);
            foreach (var entry in zip.Entries)
            {
                ct.ThrowIfCancellationRequested();
                if (entry.FullName.EndsWith('/'))
                    continue;
                if (Regex.IsMatch(entry.Name, @"^(EXT|OPT)\w*\.zip$", RegexOptions.IgnoreCase))
                {
                    var temp = Path.Combine(util, entry.Name + ".tmp");
                    Directory.CreateDirectory(util);
                    entry.ExtractToFile(temp, overwrite: true);
                    ZipFile.ExtractToDirectory(temp, entry.Name.StartsWith("EXT", StringComparison.OrdinalIgnoreCase) ? eXo : util, overwriteFiles: true);
                    File.Delete(temp);
                }
                else if (!entry.Name.Equals("deprotect.zip", StringComparison.OrdinalIgnoreCase))
                {
                    Extract(entry, Path.Combine(util, entry.FullName));
                }
            }
            // Full screen with the picture kept in shape, unless a choice has been made already.
            if (!File.Exists(Path.Combine(util, "FULL.SEL")) && !File.Exists(Path.Combine(util, "WIN.SEL")))
                File.WriteAllText(Path.Combine(util, "FULL.SEL"), "");
            if (!File.Exists(Path.Combine(util, "AYES.SEL")) && !File.Exists(Path.Combine(util, "ANO.SEL")))
                File.WriteAllText(Path.Combine(util, "AYES.SEL"), "");
        }, ct);

        // Each game's launch file, DOSBox settings and installer.
        foreach (var metadata in Directory.EnumerateFiles(source.Content, "!*metadata.zip"))
            await Once(destination, Path.GetFileName(metadata), metadata, () =>
            {
                progress.Report(new CollectionProgress("Unpacking each game's DOSBox settings", 0.03));
                ExtractAll(metadata, destination, _ => true, ct);
            }, ct);

        // The game list and the artwork.
        foreach (var metadata in Directory.EnumerateFiles(source.Content, "XO*Metadata.zip"))
            await Once(destination, Path.GetFileName(metadata), metadata, () =>
            {
                progress.Report(new CollectionProgress("Unpacking the game list and artwork", 0.05));
                using var zip = ZipFile.OpenRead(metadata);
                var art = Path.Combine(destination, "Artwork", "MS-DOS");
                foreach (var entry in zip.Entries)
                {
                    ct.ThrowIfCancellationRequested();
                    if (entry.FullName.Equals("xml/all/" + ListFile, StringComparison.OrdinalIgnoreCase))
                        Extract(entry, Path.Combine(destination, ListFile));
                    else if (entry.FullName.StartsWith("Images/MS-DOS/", StringComparison.OrdinalIgnoreCase) && !entry.FullName.EndsWith('/'))
                    {
                        var relative = entry.FullName["Images/MS-DOS/".Length..];
                        var kind = relative.Split('/')[0];
                        if (ImageKinds.Contains(kind, StringComparer.OrdinalIgnoreCase))
                            Extract(entry, Path.Combine(art, relative.Replace('/', Path.DirectorySeparatorChar)));
                    }
                }
            }, ct);

        // Videos, from each game's extras (manuals, music and maps stay in the download).
        var extras = Path.Combine(source.Content, "GameData", "eXoDOS");
        if (Directory.Exists(extras))
            await Once(destination, "videos", extras, () =>
            {
                var zips = Directory.GetFiles(extras, "*.zip");
                for (var i = 0; i < zips.Length; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    if (i % 50 == 0)
                        progress.Report(new CollectionProgress($"Unpacking videos · {i:N0} of {zips.Length:N0} games", 0.06 + 0.04 * i / zips.Length));
                    try
                    {
                        ExtractAll(zips[i], destination, e => e.FullName.StartsWith("Videos/", StringComparison.OrdinalIgnoreCase), ct, skipSameSize: true);
                    }
                    catch (InvalidDataException)
                    {
                        // A damaged extras zip only costs that game its video.
                    }
                }
            }, ct);

        if (games != ExoDosGames.Leave)
            await CopyGamesAsync(source, Path.Combine(eXo, "eXoDOS"), games == ExoDosGames.Move, progress, ct);
    }

    /// <summary>Runs a step unless the marker says it was done for this same file.</summary>
    private static async Task Once(string destination, string step, string from, Action action, CancellationToken ct)
    {
        var markers = Path.Combine(destination, ".retromania");
        Directory.CreateDirectory(markers);
        var marker = Path.Combine(markers, step + ".done");
        var stamp = Directory.Exists(from)
            ? Directory.EnumerateFiles(from).Count().ToString(CultureInfo.InvariantCulture)
            : new FileInfo(from).Length.ToString(CultureInfo.InvariantCulture);
        if (File.Exists(marker) && File.ReadAllText(marker) == stamp)
            return;
        await Task.Run(action, ct);
        File.WriteAllText(marker, stamp);
    }

    private static void ExtractAll(string zipPath, string destination, Func<ZipArchiveEntry, bool> take, CancellationToken ct, bool skipSameSize = false)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        foreach (var entry in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            if (entry.FullName.EndsWith('/') || !take(entry))
                continue;
            var target = Path.Combine(destination, entry.FullName.Replace('/', Path.DirectorySeparatorChar));
            if (skipSameSize && File.Exists(target) && new FileInfo(target).Length == entry.Length)
                continue;
            Extract(entry, target);
        }
    }

    private static void Extract(ZipArchiveEntry entry, string target)
    {
        if (entry.FullName.Split('/', '\\').Contains(".."))
            return;
        var full = Path.GetFullPath(target);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        entry.ExtractToFile(full, overwrite: true);
    }

    /// <summary>
    /// Copies (or moves) the game zips into the library. A zip already there at full size is skipped, and each is
    /// copied under a temporary name first, so a copy that is stopped part way never leaves a broken game behind.
    /// </summary>
    private static async Task CopyGamesAsync(Source source, string target, bool move, IProgress<CollectionProgress> progress, CancellationToken ct)
    {
        Directory.CreateDirectory(target);
        var files = Directory.GetFiles(source.Games, "*.zip").Select(f => new FileInfo(f)).ToList();
        var total = Math.Max(1, files.Sum(f => f.Length));
        long done = 0;
        var buffer = new byte[4 << 20];
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < files.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var file = files[i];
            var to = Path.Combine(target, file.Name);
            if (!(File.Exists(to) && new FileInfo(to).Length == file.Length))
            {
                var temp = to + ".copying";
                await using (var input = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan | FileOptions.Asynchronous))
                await using (var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 1, FileOptions.Asynchronous))
                {
                    int read;
                    while ((read = await input.ReadAsync(buffer, ct)) > 0)
                    {
                        await output.WriteAsync(buffer.AsMemory(0, read), ct);
                        done += read;
                    }
                }
                File.Move(temp, to, overwrite: true);
            }
            else
            {
                done += file.Length;
            }
            if (move)
                file.Delete();
            if (i % 10 == 0 || i == files.Count - 1)
            {
                var left = clock.Elapsed.TotalSeconds > 30 && done > 0 ? Remaining(clock.Elapsed, done, total) : "";
                progress.Report(new CollectionProgress(
                    $"{(move ? "Moving" : "Copying")} games · {i + 1:N0} of {files.Count:N0} · {done / 1e9:N0} of {total / 1e9:N0} GB{left}",
                    0.1 + 0.85 * done / total));
            }
        }
    }

    private static string Remaining(TimeSpan elapsed, long done, long total)
    {
        var left = TimeSpan.FromSeconds(elapsed.TotalSeconds * (total - done) / done);
        return left.TotalHours >= 1 ? $" · about {left.TotalHours:N1} hours left" : $" · about {Math.Max(1, (int)left.TotalMinutes)} minutes left";
    }

    /// <summary>One game from the collection's list.</summary>
    public sealed record Entry(string Title, string Script, string? Developer, string? Publisher, int? Year,
        string? Genre, string? Notes, int? Players, string? Series);

    /// <summary>Reads the collection's game list (LaunchBox's MS-DOS.xml). Script is relative to the collection folder.</summary>
    public static IReadOnlyList<Entry> ReadList(string collectionFolder)
    {
        var doc = XDocument.Load(Path.Combine(collectionFolder, ListFile));
        var result = new List<Entry>();
        foreach (var g in doc.Root!.Elements("Game"))
        {
            string? Text(string name) => g.Element(name)?.Value is { Length: > 0 } v ? v.Trim() : null;
            if (Text("Title") is not { } title || Text("ApplicationPath") is not { } app)
                continue;
            // eXo\eXoDOS\!dos\doom\Doom (1993).bat
            if (!app.StartsWith(@"eXo\eXoDOS\!dos\", StringComparison.OrdinalIgnoreCase) || !app.EndsWith(".bat", StringComparison.OrdinalIgnoreCase))
                continue;
            int? year = DateTime.TryParse(Text("ReleaseDate"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date.Year : null;
            int? players = int.TryParse(Text("MaxPlayers"), out var p) && p > 0 ? p : null;
            result.Add(new Entry(title, app, Text("Developer"), Text("Publisher"), year, Text("Genre"), Text("Notes"), players, Text("Series")));
        }
        return result;
    }

    /// <summary>
    /// Adds the collection's games to the library under MS-DOS, with its info, artwork and videos. Games already
    /// added are left alone, so running it again after an update only adds what is new.
    /// </summary>
    public static CollectionResult Import(LibraryDatabase db, ImageStore images, string collectionFolder,
        IReadOnlyCollection<string> mediaTypes, IProgress<CollectionProgress> progress, CancellationToken ct)
    {
        var platform = PlatformCatalog.Find("dos")!;
        var split = Volumes.Split(collectionFolder) ?? throw new IOException($"Can't identify the drive that holds {collectionFolder}.");
        var root = db.GetOrCreateRoot(split.Volume.Serial, split.Volume.Label, split.PathOnVolume, split.Volume.DriveRoot, true);
        var known = db.GetKnownFileKeys();
        var entries = ReadList(collectionFolder);
        var artwork = Path.Combine(collectionFolder, "Artwork");
        var videos = Path.Combine(collectionFolder, "Videos", "MS-DOS");
        var dataFolder = images.FullPath("");
        var local = new LocalMedia();
        var problems = new List<string>();
        int added = 0, already = 0, withArt = 0;

        for (var i = 0; i < entries.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var e = entries[i];
            if (i % 25 == 0)
                progress.Report(new CollectionProgress($"Adding {Name} games · {i:N0} of {entries.Count:N0}", 0.95 + 0.05 * i / entries.Count));
            if (known.Contains(LibraryDatabase.FileKey(root.Id, e.Script)))
            {
                already++;
                continue;
            }
            var full = Path.Combine(collectionFolder, e.Script);
            if (!File.Exists(full))
            {
                problems.Add($"{e.Title}: {e.Script} is missing");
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
                Emulator = EmulatorKind.ExoDos.ToString(),
            };
            var file = new GameFileRecord { RootId = root.Id, RelativePath = e.Script, Size = new FileInfo(full).Length };
            db.AddGames([(game, [file])]);
            db.AddUserCategory(game.Id, CategoryKind.Tag, Name);

            var media = new List<MediaRecord>();
            if (Directory.Exists(artwork))
            {
                var probe = new GameRecord { Title = e.Title, DbName = C64Dreams.ArtworkName(e.Title), PlatformId = platform.Id };
                foreach (var found in local.Find([artwork], new LookupRequest(probe, platform, null, null, null), "Europe"))
                {
                    // Only this game's own pictures, not another game with a similar name.
                    if (found.Type == MediaType.Video || !mediaTypes.Contains(found.Type) || !SameName(found.Url, probe.DbName))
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
            // The video is named after the game's launch file: Videos\MS-DOS\Doom (1993).mp4.
            var video = Path.Combine(videos, Path.GetFileNameWithoutExtension(e.Script) + ".mp4");
            if (mediaTypes.Contains(MediaType.Video) && File.Exists(video))
            {
                var underData = Path.GetRelativePath(dataFolder, video);
                media.Add(new MediaRecord
                {
                    Type = MediaType.Video,
                    File = underData.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(underData) ? video : underData,
                    Source = Name,
                });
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

    /// <summary>
    /// Fetches a game that isn't on disk yet (eXoDOS Lite has none to start with) from the eXoDOS torrent, with
    /// the downloader and index the collection brings, as its installer does: the game zip into eXo\eXoDOS, and
    /// its extras (video, manual, music) unpacked beside the collection.
    /// </summary>
    public static async Task DownloadAsync(string eXo, string name, IProgress<string>? status, CancellationToken ct)
    {
        var aria = Path.Combine(eXo, "util", "aria");
        var exe = Path.Combine(aria, "aria2c.exe");
        var torrent = Path.Combine(aria, "eXoDOS.torrent");
        var indexFile = Path.Combine(aria, "index.txt");
        if (!File.Exists(exe) || !File.Exists(torrent) || !File.Exists(indexFile))
            throw new FileNotFoundException($"{name} isn't downloaded, and the eXoDOS downloader is missing from {aria}.");
        var (game, extras) = FindInIndex(File.ReadLines(indexFile), name);
        if (game is null)
            throw new FileNotFoundException($"{name} isn't downloaded, and the eXoDOS torrent doesn't list it.");

        var work = Path.Combine(eXo, "DOWNLOAD");
        if (Directory.Exists(work))
            Directory.Delete(work, true);
        Directory.CreateDirectory(work);
        var start = new System.Diagnostics.ProcessStartInfo(exe)
        {
            WorkingDirectory = work,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        string[] args =
        [
            "--select-file=" + string.Join(',', new[] { game, extras }.OfType<int>()),
            $"--index-out={game}={name}.zip",
            .. extras is { } x ? new[] { $"--index-out={x}=GameData/{name}.zip" } : [],
            "--file-allocation=none", "--allow-overwrite=true", "--seed-time=0", "--summary-interval=1",
            "--console-log-level=error", "--show-console-readout=true", "--enable-color=false", "--dir=" + work, torrent,
        ];
        foreach (var a in args)
            start.ArgumentList.Add(a);
        status?.Report($"Downloading {name} from the eXoDOS torrent");
        using var process = System.Diagnostics.Process.Start(start) ?? throw new IOException("The eXoDOS downloader did not start.");
        process.ErrorDataReceived += (_, _) => { };
        process.BeginErrorReadLine();
        var reader = Task.Run(async () =>
        {
            while (await process.StandardOutput.ReadLineAsync(CancellationToken.None) is { } line)
                if (Readout().Match(line) is { Success: true } m)
                    status?.Report($"Downloading {name} · {m.Groups["done"].Value} of {m.Groups["total"].Value} ({m.Groups["pct"].Value}%)"
                        + (m.Groups["speed"].Success ? $" · {m.Groups["speed"].Value}/s" : ""));
        }, CancellationToken.None);
        try
        {
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }
            throw;
        }
        await reader;
        var downloaded = Path.Combine(work, name + ".zip");
        if (process.ExitCode != 0 || !File.Exists(downloaded) || new FileInfo(downloaded).Length == 0)
            throw new IOException($"{name} could not be downloaded (the downloader stopped with code {process.ExitCode}). Check your internet connection and try again.");
        File.Move(downloaded, Path.Combine(eXo, "eXoDOS", name + ".zip"), overwrite: true);
        var extra = Path.Combine(work, "GameData", name + ".zip");
        if (File.Exists(extra))
        {
            status?.Report($"Unpacking {name}'s video and manual");
            try
            {
                ExtractAll(extra, Path.GetDirectoryName(eXo)!, _ => true, ct, skipSameSize: true);
            }
            catch (InvalidDataException)
            {
            }
        }
        Directory.Delete(work, true);
    }

    /// <summary>
    /// The torrent's file numbers for a game and its extras, from the collection's index.txt, whose lines read
    /// "9849:Ishar 2 - Messengers of Doom (1993).zip:2.5MiB (2,686,166)" and "2916:./GameData/eXoDOS/Ishar 2 ….zip:…".
    /// </summary>
    internal static (int? Game, int? Extras) FindInIndex(IEnumerable<string> lines, string name)
    {
        int? game = null, extras = null;
        var file = name + ".zip";
        foreach (var line in lines)
        {
            var parts = line.Split(':');
            if (parts.Length < 3 || !int.TryParse(parts[0], out var number))
                continue;
            var path = parts[1].Trim();
            if (path.Equals(file, StringComparison.OrdinalIgnoreCase) || path.Equals("./eXoDOS/" + file, StringComparison.OrdinalIgnoreCase))
                game ??= number;
            else if (path.Equals("./GameData/eXoDOS/" + file, StringComparison.OrdinalIgnoreCase))
                extras ??= number;
        }
        return (game, extras);
    }

    [GeneratedRegex(@"(?<done>[\d.]+[KMG]?i?B)/(?<total>[\d.]+[KMG]?i?B)\((?<pct>\d+)%\)(?:.*?DL:(?<speed>[\d.]+[KMG]?i?B))?")]
    private static partial Regex Readout();

    /// <summary>The eXo folder a game's launch file belongs to: eXo for eXo\eXoDOS\!dos\doom\Doom (1993).bat.</summary>
    public static string ExoFolderOf(string script) =>
        Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(script)!)!)!)!;

    /// <summary>
    /// Unzips a game the first time it is played, as eXoDOS's installer would, without its questions: the game
    /// zip, then saves backed up when it was last removed, then any update the collection has for it.
    /// </summary>
    public static async Task EnsureInstalledAsync(string script, CancellationToken ct, IProgress<string>? status = null)
    {
        var games = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(script)!)!)!; // eXo\eXoDOS
        var folder = Path.GetFileName(Path.GetDirectoryName(script)!);
        if (Directory.Exists(Path.Combine(games, folder)))
            return;
        var name = Path.GetFileNameWithoutExtension(script);
        var zip = Path.Combine(games, name + ".zip");
        var eXo = Path.GetDirectoryName(games)!;
        if (!File.Exists(zip) || new FileInfo(zip).Length == 0)
            await DownloadAsync(eXo, name, status, ct);
        status?.Report($"Unpacking {name}");
        await Task.Run(() =>
        {
            ZipFile.ExtractToDirectory(zip, games, overwriteFiles: true);
            foreach (var extra in new[]
            {
                Path.Combine(games, "!save", name + ".zip"),
                Path.Combine(eXo, "Update", "!dos", name + ".zip"),
            })
            {
                if (File.Exists(extra))
                    ZipFile.ExtractToDirectory(extra, games, overwriteFiles: true);
            }
        }, ct);
    }
}
