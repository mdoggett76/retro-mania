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

    /// <summary>Folder names for each kind of media, as front ends and scrapers name them (compared without spaces, dashes or underscores).</summary>
    private static readonly (string Type, string[] Names)[] TypeFolders =
    [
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

    internal static string? TypeOfFolder(string folderName)
    {
        var key = Squash(folderName);
        foreach (var (type, names) in TypeFolders)
            if (names.Contains(key))
                return type;
        return null;
    }

    private static readonly Lazy<Dictionary<string, string>> PlatformKeys = new(() =>
    {
        var keys = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in PlatformCatalog.All)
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
            ("commodoreamiga", "amiga"), ("amigacd32", "cd32"), ("commodoreamigacd32", "cd32"), ("commodore64", "c64"),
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
        private readonly Dictionary<(string Platform, string Type), Dictionary<string, string>> _exact = [];
        private readonly Dictionary<(string Platform, string Type), Dictionary<string, List<string>>> _loose = [];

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
            string? type = null;
            var relative = Path.GetRelativePath(root, Path.GetDirectoryName(path)!);
            if (relative != ".")
            {
                foreach (var part in relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
                {
                    platform ??= PlatformOfFolder(part);
                    type = TypeOfFolder(part) ?? type;
                }
            }
            platform ??= PlatformOfFolder(Path.GetFileName(root));
            if (platform is null)
                return;
            // A video in a "snaps" folder is a video snap; a picture in a "videos" folder is ignored.
            if (isVideo)
                type = MediaType.Video;
            else if (type is null or MediaType.Video)
                return;

            var name = Path.GetFileNameWithoutExtension(path);
            var key = (platform, type);
            if (!_exact.TryGetValue(key, out var exact))
            {
                _exact[key] = exact = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                _loose[key] = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            }
            if (!exact.TryAdd(name, path))
                return;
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
                    if (name is not null && exact.TryGetValue(name, out hit))
                        break;
                if (hit is null)
                {
                    var key = TitleMatch.Key(game.Title);
                    if (key.Length > 0 && _loose[(platform, type)].TryGetValue(key, out var candidates))
                    {
                        var best = candidates
                            .Select(c => (Name: c, Score: TitleMatch.Score(c, game.Region, preferredRegion, game.Tags)))
                            .Where(c => c.Score >= 0)
                            .OrderByDescending(c => c.Score)
                            .ThenBy(c => c.Name.Length)
                            .Select(c => c.Name)
                            .FirstOrDefault();
                        if (best is not null)
                            hit = exact[best];
                    }
                }
                if (hit is not null)
                    yield return (type, hit);
            }
        }
    }
}
