using System.Text.RegularExpressions;
using RetroMania.Core.Data;
using RetroMania.Core.Platforms;

namespace RetroMania.Core.Library;

/// <summary>One kind of problem found in the library, with how many games it touches and what can be done.</summary>
/// <param name="Id">Which check found it; passed back to <see cref="SmartFix.Apply"/>.</param>
/// <param name="FixLabel">What pressing Fix does, in words; null when only the user can put it right.</param>
/// <param name="Advice">For problems Retro Mania can't fix itself: where to go to put it right.</param>
public sealed record Finding(string Id, string Title, string Detail, int Count, IReadOnlyList<string> Examples, string? FixLabel, string? Advice = null)
{
    public bool CanFix => FixLabel is not null;
}

/// <summary>
/// Smart Fix: looks across the whole library for problems and puts right the ones it safely can. A scan changes
/// nothing; each fix is applied only when asked for, and none of them deletes a game's files from disk.
/// </summary>
public sealed partial class SmartFix(
    LibraryDatabase db,
    RootResolver roots,
    DuplicateOptions duplicateOptions,
    Func<string, IReadOnlyList<string>> missingBios,
    Func<PlatformInfo, string?> emulatorProblem)
{
    public const string Split = "split", Copies = "copies", Sources = "sources", Info = "info", Media = "media",
        Gone = "gone", Bios = "bios", Emulators = "emulators", Unplugged = "unplugged", Unnamed = "unnamed";

    private IReadOnlyList<SplitGame> _split = [];
    private IReadOnlyList<DuplicateGroup> _copies = [];
    private List<long> _gone = [];

    [GeneratedRegex(@"^(data|disk|disc|game|rom|image|track|cd|untitled|unknown|new folder|setup|install|start|run|main)[ _-]?\d*$", RegexOptions.IgnoreCase)]
    private static partial Regex FileLikeName();

    private static string Machine(string platformId) => PlatformCatalog.Find(platformId)?.Name ?? platformId;

    private static List<string> Some(IEnumerable<string> names) => names.Take(6).ToList();

    private static string Games(int n) => n == 1 ? "1 game" : $"{n:N0} games";

    /// <summary>Looks for every kind of problem. Changes nothing.</summary>
    public IReadOnlyList<Finding> Scan(IProgress<string>? progress = null)
    {
        var found = new List<Finding>();
        var counts = db.GetPlatformCounts().Where(c => c.Games > 0 && PlatformCatalog.Find(c.PlatformId) is not null).ToList();

        progress?.Report("Looking for games split across disks…");
        _split = Duplicates.FindSplitDisks(db);
        if (_split.Count > 0)
            found.Add(new Finding(Split, "Games listed once for each disk",
                $"{Games(_split.Count)} with several disks {(_split.Count == 1 ? "has" : "have")} a separate entry for each disk, so the disks can't be swapped while playing.",
                _split.Count, Some(_split.Select(g => $"{g.Title} ({Machine(g.PlatformId)}): {g.Join.Count + 1} entries")),
                "Join each game's disks into one entry. No files are removed."));

        progress?.Report("Looking for duplicate copies…");
        _copies = Duplicates.Find(db, duplicateOptions);
        var extra = _copies.Sum(g => g.Remove.Count);
        if (extra > 0)
            found.Add(new Finding(Copies, "Duplicate copies",
                $"{Games(_copies.Count)} {(_copies.Count == 1 ? "is" : "are")} in the library more than once, with {extra:N0} extra {(extra == 1 ? "copy" : "copies")}.",
                extra, Some(_copies.Select(g => $"{g.Title} ({Machine(g.PlatformId)}): {g.Remove.Count + 1} copies")),
                "Keep the best copy of each and take the others out of the library. Favourites and games you've played stay. No files are deleted."));
        var sources = Duplicates.FindAcrossSources(db);
        if (sources.Count > 0)
            found.Add(new Finding(Sources, "The same game from different collections",
                $"{Games(sources.Count)} came in from more than one source, such as Amiga Forever and your own files.",
                sources.Count, Some(sources.Select(s => $"{s.Title} ({Machine(s.PlatformId)}): {string.Join(", ", s.Sources.Select(x => x.Source))}")),
                null, "Right-click the machine and choose Remove Duplicates: it asks which source to keep."));

        progress?.Report("Counting games without info or artwork…");
        var noInfo = db.CountGames(new GameQuery(MissingInfo: true));
        if (noInfo > 0)
            found.Add(new Finding(Info, "Games with no description",
                $"{Games(noInfo)} {(noInfo == 1 ? "has" : "have")} no description.", noInfo,
                Some(db.QueryGames(new GameQuery(MissingInfo: true, Limit: 6)).Select(g => $"{g.Title} ({Machine(g.PlatformId)})")),
                "Look them up again, using every source switched on in Settings."));
        var noMedia = db.CountGames(new GameQuery(MissingMedia: true));
        if (noMedia > 0)
            found.Add(new Finding(Media, "Games with no artwork",
                $"{Games(noMedia)} {(noMedia == 1 ? "has" : "have")} no pictures at all.", noMedia,
                Some(db.QueryGames(new GameQuery(MissingMedia: true, Limit: 6)).Select(g => $"{g.Title} ({Machine(g.PlatformId)})")),
                "Look their artwork up again."));

        progress?.Report("Checking that every game's files are still there…");
        _gone = [];
        var goneNames = new List<string>();
        var unplugged = 0;
        foreach (var f in db.GetFirstFiles())
        {
            if (roots.RootPath(f.RootId) is not { } root)
            {
                unplugged++;
                continue;
            }
            var path = Path.Combine(root, f.RelativePath);
            if (!File.Exists(path) && !Directory.Exists(path))
            {
                _gone.Add(f.GameId);
                if (goneNames.Count < 6)
                    goneNames.Add($"{f.Title} ({Machine(f.PlatformId)}): {f.RelativePath}");
            }
        }
        if (_gone.Count > 0)
            found.Add(new Finding(Gone, "Games whose files are gone",
                $"{Games(_gone.Count)} {(_gone.Count == 1 ? "points" : "point")} at a file that has been moved or deleted, so {(_gone.Count == 1 ? "it" : "they")} can't start.",
                _gone.Count, goneNames, "Take these entries out of the library. Import the games again if you still have them elsewhere."));
        if (unplugged > 0)
            found.Add(new Finding(Unplugged, "Games on a drive that isn't connected",
                $"{Games(unplugged)} {(unplugged == 1 ? "is" : "are")} on a drive that isn't plugged in, and can't start until it is.",
                unplugged, [], null, "Connect the drive. Nothing needs fixing."));

        progress?.Report("Checking emulators and BIOS files…");
        var bios = new List<string>();
        var emulators = new List<string>();
        int biosGames = 0, emulatorGames = 0;
        foreach (var c in counts)
        {
            var platform = PlatformCatalog.Find(c.PlatformId)!;
            if (platform.IsStore || platform.IsReading)
                continue;
            if (emulatorProblem(platform) is { } problem)
            {
                emulators.Add($"{platform.Name}: {problem}");
                emulatorGames += c.Games;
                continue;
            }
            var missing = missingBios(platform.Id);
            if (missing.Count > 0)
            {
                bios.Add($"{platform.Name}: {string.Join("; ", missing)}");
                biosGames += c.Games;
            }
        }
        if (emulators.Count > 0)
            found.Add(new Finding(Emulators, "Machines with no emulator set up",
                $"{Games(emulatorGames)} can't start because {(emulators.Count == 1 ? "their machine's emulator isn't" : "their machines' emulators aren't")} set up.",
                emulatorGames, emulators, null, "Open Settings, Emulators, to download or link the emulator."));
        if (bios.Count > 0)
            found.Add(new Finding(Bios, "Machines missing a BIOS file",
                $"{Games(biosGames)} need a BIOS file that Retro Mania can't find. BIOS files are copyrighted, so you supply your own.",
                biosGames, bios, null, "Open Settings, Emulators, and use Add BIOS on the machine."));

        progress?.Report("Looking for games named after their file…");
        var unnamed = db.QueryGames(new GameQuery(Limit: 100_000))
            .Where(g => PlatformCatalog.Find(g.PlatformId) is { IsReading: false } && FileLikeName().IsMatch(g.Title.Trim())).ToList();
        if (unnamed.Count > 0)
            found.Add(new Finding(Unnamed, "Games named after their file",
                $"{Games(unnamed.Count)} {(unnamed.Count == 1 ? "has" : "have")} a name such as \"data\" or \"disk1\", so nothing can be looked up for {(unnamed.Count == 1 ? "it" : "them")}.",
                unnamed.Count, Some(unnamed.Select(g => $"{g.Title} ({Machine(g.PlatformId)})")),
                null, "Use Edit on each game's card to give it its real name; its info and artwork are then looked up."));
        return found;
    }

    private static string Queued(int n, string what) => n == 0
        ? $"The games with no {what} are already waiting to be looked up."
        : $"Queued {Games(n)} for another look-up of {(n == 1 ? "its" : "their")} {what}. It runs in the background.";

    /// <summary>Applies one fix found by the last <see cref="Scan"/>. Returns what it did, in words.</summary>
    public string Apply(string id)
    {
        switch (id)
        {
            case Split:
                var joined = Duplicates.JoinSplitDisks(db, _split);
                _split = [];
                return $"Joined the disks of split games: {joined:N0} separate {(joined == 1 ? "entry" : "entries")} folded in.";
            case Copies:
                var removed = Duplicates.Remove(db, _copies);
                _copies = [];
                return $"Took {removed:N0} duplicate {(removed == 1 ? "copy" : "copies")} out of the library.";
            case Info:
                return Queued(db.RequeueGamesWithoutInfo(), "info");
            case Media:
                return Queued(db.RequeueGamesWithoutMedia(), "artwork");
            case Gone:
                var gone = db.DeleteGames(_gone);
                _gone = [];
                return $"Took {Games(gone)} with missing files out of the library.";
            default:
                return "";
        }
    }
}
