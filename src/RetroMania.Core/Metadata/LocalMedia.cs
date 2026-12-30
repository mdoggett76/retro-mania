using System.Collections.Concurrent;
using RetroMania.Core.Data;
using RetroMania.Core.Platforms;

namespace RetroMania.Core.Metadata;

/// <summary>
/// The user's own collection of artwork and videos, searched before any website. Each folder is read
/// once per run and indexed by machine, media type and game name. Most layouts work, because the machine
/// and the media type are worked out from the folder names on the way down to each file:
/// "Media Library\SNES\Box - Front\Super Metroid (Europe).png", "snes\boxart\...", "Nintendo - Super Nintendo
/// Entertainment System\Named_Snaps\...", "videos\snes\..." and so on. Files match a game by its
/// No-Intro/Redump name, then its ROM file name, then a loose title match in the preferred region.
/// </summary>
public sealed class LocalMedia
{
    public const string SourceName = "local";

    public static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp"];
    public static readonly string[] VideoExtensions = [".mp4", ".mkv", ".avi", ".webm", ".flv", ".mov", ".m4v", ".wmv"];

    /// <summary>
    /// Folder names for each kind of media, as front ends and scrapers name them (compared without spaces,
    /// dashes or underscores). Second-best sources of a kind come after "|" and are used only when nothing
    /// better is found, such as LaunchBox's reconstructed boxes.
    /// </summary>
    private static readonly (string Type, string[] Names)[] TypeFolders =
    [
        (MediaType.BoxFront, ["|boxfrontreconstructed", "||fanartboxfront"]),
        (MediaType.BoxBack, ["|boxbackreconstructed", "||fanartboxback"]),
        (MediaType.Logo, ["||arcademarquee"]),
        (MediaType.BoxFront, ["box", "boxes", "boxart", "boxarts", "namedboxarts", "boxfront", "box2dfront", "box2d", "2dboxes", "2dbox", "covers", "cover", "front", "boxes2d"]),
        (MediaType.BoxBack, ["boxback", "box2dback", "back", "backcovers", "backcover"]),
        (MediaType.Title, ["title", "titles", "namedtitles", "titlescreen", "titlescreens", "screenshotgametitle", "sstitle", "wheeltitle"]),
        (MediaType.Snap, ["snap", "snaps", "namedsnaps", "screenshot", "screenshots", "screenshotgameplay", "ss", "ingame", "gameplay"]),
        (MediaType.Logo, ["logo", "logos", "wheel", "wheels", "clearlogo", "clearlogos", "marquee", "marquees"]),
        (MediaType.Fanart, ["fanart", "fanarts", "background", "backgrounds", "fanartbackground"]),
        (MediaType.Video, ["video", "videos", "videosnap", "videosnaps", "snapvideos", "movies", "movie", "videosnapsnormalized"]),
    ];

    private readonly ConcurrentDictionary<string, Lazy<Index>> _indexes = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Forget what was read, after the folders change or new files are copied in.</summary>
    public void Refresh() => _indexes.Clear();

    /// <summary>Finds the user's own files for a game, one per media type, best match first.</summary>
    public IReadOnlyList<MediaCandidate> Find(IEnumerable<string> folders, LookupRequest request, string preferredRegion)
    {
        var result = new Dictionary<string, MediaCandidate>(StringComparer.Ordinal);
        foreach (var folder in folders)
        {
            if (!Directory.Exists(folder))
                continue;
            var index = _indexes.GetOrAdd(folder, f => new Lazy<Index>(() => new Index(f))).Value;
            foreach (var (type, path) in index.Find(request, preferredRegion))
                result.TryAdd(type, new MediaCandidate(type, path, SourceName));
        }
        return [.. result.Values];
    }

    /// <summary>How many pictures and videos a folder holds for each machine, for Settings.</summary>
    public IReadOnlyDictionary<string, int> Counts(string folder)
    {
        if (!Directory.Exists(folder))
            return new Dictionary<string, int>();
        var index = _indexes.GetOrAdd(folder, f => new Lazy<Index>(() => new Index(f))).Value;
        return index.Counts;
    }

    internal static string Squash(string name)
    {
        var chars = name.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray();
        return new string(chars);
    }

    internal static string? TypeOfFolder(string folderName) => KindOfFolder(folderName)?.Type;

    /// <summary>The kind of media a folder holds, and how good a source of it it is (0 is best).</summary>
    internal static (string Type, int Rank)? KindOfFolder(string folderName)
    {
        var key = Squash(folderName);
        foreach (var (type, names) in TypeFolders)
            foreach (var name in names)
                if (name.TrimStart('|') == key)
                    return (type, name.Length - name.TrimStart('|').Length);
        return null;
    }

    /// <summary>LaunchBox keeps pictures in a folder per region: these become the "(Region)" of the file's name.</summary>
    private static readonly Dictionary<string, string> RegionFolders = new(StringComparer.Ordinal)
    {
        ["europe"] = "Europe",
        ["unitedkingdom"] = "UK",
        ["northamerica"] = "USA",
        ["unitedstates"] = "USA",
        ["world"] = "World",
        ["japan"] = "Japan",
        ["germany"] = "Germany",
        ["france"] = "France",
        ["spain"] = "Spain",
        ["italy"] = "Italy",
        ["australia"] = "Australia",
        ["korea"] = "Korea",
        ["brazil"] = "Brazil",
        ["asia"] = "Asia",
        ["netherlands"] = "Netherlands",
        ["sweden"] = "Sweden",
        ["canada"] = "Canada",
        ["china"] = "China",
        ["taiwan"] = "Taiwan",
        ["russia"] = "Russia",
    };

    private static readonly System.Text.RegularExpressions.Regex CopyNumber = new(@"-\d{2}$", System.Text.RegularExpressions.RegexOptions.Compiled);

    private static readonly Lazy<Dictionary<string, string>> PlatformKeys = new(() =>
    {
        var keys = new Dictionary<string, string>(StringComparer.Ordinal);
        // Stores are left out: a folder called "Xbox" in an artwork collection means the console, not the PC app.
        foreach (var p in PlatformCatalog.All.Where(p => !p.IsStore && !p.IsReading))
        {
            IEnumerable<string> names = [p.Id, p.Name, .. p.FolderAliases, p.LibretroSystem ?? "", p.Maker + " " + p.Name];
            foreach (var n in names.Where(n => n.Length > 0))
                keys.TryAdd(Squash(n), p.Id);
        }
        // Names other front ends use for these machines.
        foreach (var (alias, id) in new[]
        {
            ("genesis", "megadrive"), ("segagenesis", "megadrive"), ("segamegadrive", "megadrive"), ("md", "megadrive"),
            ("sms", "mastersystem"), ("segamastersystem", "mastersystem"), ("gg", "gamegear"), ("segagamegear", "gamegear"),
            ("sega32x", "32x"), ("megacd", "segacd"), ("segamegacd", "segacd"), ("segasaturn", "saturn"), ("segadreamcast", "dreamcast"),
            ("dc", "dreamcast"), ("ps1", "psx"), ("playstation1", "psx"), ("sonyplaystation", "psx"), ("sonyplaystation2", "ps2"),
            ("tg16", "pce"), ("turbografx16", "pce"), ("turbografx", "pce"), ("pcengine", "pce"), ("necturbografx16", "pce"),
            ("necpcengine", "pce"), ("pcenginecd", "pce"), ("2600", "atari2600"), ("atarilynx", "lynx"), ("atarijaguar", "jaguar"),
            ("commodoreamiga", "amiga"), ("c64dreams", "c64"), ("exodos", "dos"), ("ibmpc", "dos"), ("amigacd32", "cd32"), ("commodoreamigacd32", "cd32"), ("commodore64", "c64"),
            ("sonyplaystation3", "ps3"), ("playstation3", "ps3"), ("sonyplaystationvita", "psvita"), ("playstationvita", "psvita"), ("sonypsvita", "psvita"), ("vita", "psvita"), ("microsoftxbox", "xboxog"), ("microsoftxbox360", "xbox360"), ("nintendowiiu", "wiiu"), ("nintendo3ds", "3ds"),
            ("sonypsp", "psp"), ("necturbografxcd", "pcecd"), ("turbografxcd", "pcecd"), ("necpcenginecd", "pcecd"), ("segasg1000", "sg1000"),
            ("snkneogeopocket", "ngp"), ("snkneogeopocketcolor", "ngpc"), ("snkneogeocd", "neogeocd"), ("gcevectrex", "vectrex"),
            ("mattelintellivision", "intellivision"), ("magnavoxodyssey2", "odyssey2"), ("philipsvideopac", "odyssey2"), ("microsoftmsx", "msx"), ("microsoftmsx2", "msx"),
            ("sinclairzxspectrum", "zxspectrum"), ("commodorevic20", "vic20"), ("sharpx68000", "x68000"), ("3dointeractivemultiplayer", "3do"),
            ("fairchildchannelf", "channelf"), ("nintendovirtualboy", "virtualboy"), ("nintendopokemonmini", "pokemini"), ("atarixegs", "atari800"),
            ("mame", "arcade"), ("fbneo", "arcade"), ("fba", "arcade"), ("finalburnneo", "arcade"), ("nintendoentertainmentsystem", "nes"),
            ("famicom", "nes"), ("supernintendo", "snes"), ("superfamicom", "snes"), ("sfc", "snes"), ("nintendogameboy", "gb"),
            ("gameboy", "gb"), ("nintendogameboycolor", "gbc"), ("nintendogameboyadvance", "gba"), ("nintendods", "nds"),
            ("nintendogamecube", "gc"), ("ngc", "gc"), ("nintendowii", "wii"), ("nintendo64", "n64"),
        })
            keys.TryAdd(alias, id);
        return keys;
    });

    internal static string? PlatformOfFolder(string folderName) =>
        PlatformKeys.Value.TryGetValue(Squash(folderName), out var id) ? id : null;

    /// <summary>One folder's files, by machine and type, then by exact and loose name.</summary>
    internal sealed class Index
    {
        private readonly Dictionary<(string Platform, string Type), Dictionary<string, (string Path, int Rank)>> _exact = [];
        private readonly Dictionary<(string Platform, string Type), Dictionary<string, List<string>>> _loose = [];
        private readonly Dictionary<string, string> _baseNames = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, int> Counts { get; } = new(StringComparer.Ordinal);

        public Index(string root)
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };
            foreach (var path in Directory.EnumerateFiles(root, "*", options))
                Add(root, path);
        }

        internal Index(string root, IEnumerable<string> paths)
        {
            foreach (var path in paths)
                Add(root, path);
        }

        private void Add(string root, string path)
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            var isVideo = VideoExtensions.Contains(ext);
            if (!isVideo && !ImageExtensions.Contains(ext))
                return;

            string? platform = null;
            (string Type, int Rank)? kind = null;
            string? region = null;
            var relative = Path.GetRelativePath(root, Path.GetDirectoryName(path)!);
            if (relative != ".")
            {
                foreach (var part in relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
                {
                    platform ??= PlatformOfFolder(part);
                    kind = KindOfFolder(part) ?? kind;
                    if (RegionFolders.TryGetValue(Squash(part), out var r))
                        region = r;
                }
            }
            platform ??= PlatformOfFolder(Path.GetFileName(root));
            if (platform is null)
                return;
            // A video in a "snaps" folder is a video snap; a picture in a "videos" folder is ignored.
            if (isVideo)
                kind = (MediaType.Video, 0);
            else if (kind is null || kind.Value.Type == MediaType.Video)
                return;
            var (type, rank) = kind.Value;

            // LaunchBox names files "Title-01.png" and keeps the region in the folder above.
            var name = CopyNumber.Replace(Path.GetFileNameWithoutExtension(path), "");
            var baseName = name;
            if (region is not null && !name.Contains('('))
                name = $"{name} ({region})";

            var key = (platform, type);
            if (!_exact.TryGetValue(key, out var exact))
            {
                _exact[key] = exact = new Dictionary<string, (string, int)>(StringComparer.OrdinalIgnoreCase);
                _loose[key] = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            }
            if (exact.TryGetValue(name, out var existing))
            {
                if (rank < existing.Rank)
                    exact[name] = (path, rank);
                return;
            }
            exact[name] = (path, rank);
            _baseNames[name] = baseName;
            var loose = TitleMatch.Key(name);
            if (!_loose[key].TryGetValue(loose, out var list))
                _loose[key][loose] = list = [];
            list.Add(name);
            Counts[platform] = Counts.GetValueOrDefault(platform) + 1;
        }

        public IEnumerable<(string Type, string Path)> Find(LookupRequest request, string preferredRegion)
        {
            var game = request.Game;
            var stem = request.FileName is { } f ? Path.GetFileNameWithoutExtension(f) : null;
            foreach (var ((platform, type), exact) in _exact)
            {
                if (platform != request.Platform.Id)
                    continue;
                string? hit = null;
                foreach (var name in new[] { game.DbName, game.DbName is null ? null : LibretroThumbnails.SafeName(game.DbName), stem })
                    if (name is not null && exact.TryGetValue(name, out var e) && e.Rank == 0)
                    {
                        hit = e.Path;
                        break;
                    }
                if (hit is null)
                {
                    var key = TitleMatch.Key(game.Title);
                    if (key.Length > 0 && _loose[(platform, type)].TryGetValue(key, out var candidates))
                    {
                        // The same name in a region folder comes first; then a real scan in another region beats a
                        // reconstructed one in the preferred region.
                        var best = candidates
                            .Select(c => (Name: c, Score: TitleMatch.Score(c, game.Region, preferredRegion, game.Tags)))
                            .Where(c => c.Score >= 0)
                            .OrderByDescending(c => game.DbName is { } db && _baseNames.GetValueOrDefault(c.Name) is { } b
                                && b.Equals(db, StringComparison.OrdinalIgnoreCase))
                            .ThenByDescending(c => c.Score - exact[c.Name].Rank * 200)
                            .ThenBy(c => c.Name.Length)
                            .Select(c => c.Name)
                            .FirstOrDefault();
                        if (best is not null)
                            hit = exact[best].Path;
                    }
                }
                if (hit is not null)
                    yield return (type, hit);
            }
        }
    }
}
