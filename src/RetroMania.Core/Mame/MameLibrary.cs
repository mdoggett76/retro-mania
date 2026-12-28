using System.Globalization;
using System.Text.Json;
using RetroMania.Core.Data;
using RetroMania.Core.Import;
using RetroMania.Core.Library;

namespace RetroMania.Core.Mame;

public sealed record MameCandidate(MameMachine Machine, MameSetResult Set);

public sealed record MameScanProgress(string Stage, int Done, int Total);

/// <summary>What a scan found: the games the filters keep, and sets that are there but won't run.</summary>
public sealed record MameScanResult(
    string? MameVersion,
    int Machines,
    IReadOnlyList<MameCandidate> Games,
    IReadOnlyList<MameCandidate> Problems,
    int MissingSets,
    IReadOnlyDictionary<string, int> Hidden)
{
    /// <summary>
    /// CHDs missing from sets the filters would show whose ROMs are complete. With one version of each game,
    /// those for other versions of a game that is already shown are marked <see cref="MissingChd.OtherVersion"/>.
    /// </summary>
    public IReadOnlyList<MissingChd> MissingChds { get; init; } = [];

    /// <summary>Sound sample sets the games shown need and MAME's samples folder lacks, or has only part of.</summary>
    public IReadOnlyList<MissingSamples> MissingSamples { get; init; } = [];

    public int Complete => Games.Count(g => g.Set.State == MameSetState.Complete);
}

public sealed record MameImportResult(int Added, int Removed, int Kept);

/// <summary>
/// Builds the arcade library from MAME's own machine list: which sets the user has, whether each is
/// complete (ROMs by CRC, CHDs by name), and which are real arcade games worth showing. Categories
/// come from catver.ini (progettoSNAPS, via the AntoPISA/MAME_SupportFiles repository).
/// </summary>
public sealed class MameLibrary(LibraryDatabase db, AppPaths paths, HttpClient http)
{
    public const string PlatformId = "arcade";

    /// <summary>What an arcade game that loads a CHD (a hard disk, CD or laserdisc image) carries in <see cref="GameRecord.Chipset"/>.</summary>
    public const string NeedsChd = "CHD";
    private const string CatverUrl = "https://raw.githubusercontent.com/AntoPISA/MAME_SupportFiles/main/catver.ini/catver.ini";

    private string CatverFile => Path.Combine(paths.DataFolder, "cache", "catver.ini");

    /// <summary>
    /// catver.ini for this MAME version. Downloaded once, and again when MAME is newer than the copy
    /// or the copy is a month old. An old copy still works when offline.
    /// </summary>
    public async Task<Dictionary<string, string>> LoadCatverAsync(string? mameVersion, CancellationToken ct)
    {
        var file = new FileInfo(CatverFile);
        var stale = !file.Exists || file.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-30)
            || MameAdapter.VersionNumber(CatverVersion(file.FullName)) < MameAdapter.VersionNumber(mameVersion);
        if (stale)
        {
            try
            {
                var text = await http.GetStringAsync(CatverUrl, ct).ConfigureAwait(false);
                if (text.Contains("[Category]", StringComparison.Ordinal))
                {
                    Directory.CreateDirectory(file.DirectoryName!);
                    await File.WriteAllTextAsync(file.FullName, text, ct).ConfigureAwait(false);
                }
            }
            catch (HttpRequestException)
            {
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
            }
        }
        if (!File.Exists(CatverFile))
            return [];
        using var reader = new StreamReader(CatverFile);
        return MameXml.ReadCatver(reader);
    }

    /// <summary>The MAME version in catver.ini's header: ";; catver.ini 0.289 / ...".</summary>
    private static string? CatverVersion(string path)
    {
        if (!File.Exists(path))
            return null;
        foreach (var line in File.ReadLines(path).Take(20))
        {
            var i = line.IndexOf("catver.ini ", StringComparison.Ordinal);
            if (i >= 0)
                return line[(i + 11)..].Split(' ')[0];
        }
        return null;
    }

    public async Task<MameScanResult> ScanAsync(MameAdapter mame, MameFilters filters, IProgress<MameScanProgress>? progress, CancellationToken ct)
    {
        progress?.Report(new MameScanProgress("Getting the category list", 0, 0));
        var catver = await LoadCatverAsync(mame.Version, ct).ConfigureAwait(false);
        progress?.Report(new MameScanProgress($"Reading MAME {mame.Version}'s machine list", 0, 0));
        var machines = await mame.ListMachinesAsync(catver, ct).ConfigureAwait(false);
        // Which games have more than one screen, so a bezel made for one can show them all.
        db.SetSetting(MameBezels.ScreensSetting, JsonSerializer.Serialize(machines.Where(m => m.Screens > 1).ToDictionary(m => m.Name, m => m.Screens)));
        var byName = machines.ToDictionary(m => m.Name, StringComparer.Ordinal);
        var checker = new MameSetChecker(mame.AllRomFolders, byName);

        // Clones are judged on everything but being a clone, so a family can be shown by its best member.
        var everythingButClones = filters with { HideClones = false };
        var hidden = new Dictionary<string, int>(StringComparer.Ordinal);
        var wanted = new List<MameMachine>();
        foreach (var m in machines)
        {
            if (everythingButClones.Excludes(m) is { } why)
            {
                if (why != "system" && checker.ContainerOf(m) is not null)
                    hidden[why] = hidden.GetValueOrDefault(why) + 1;
                continue;
            }
            wanted.Add(m);
        }

        var done = 0;
        var checkedSets = new MameCandidate[wanted.Count];
        await Task.Run(() => Parallel.For(0, wanted.Count, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, i =>
        {
            checkedSets[i] = new MameCandidate(wanted[i], checker.Check(wanted[i]));
            var n = Interlocked.Increment(ref done);
            if (n % 250 == 0)
                progress?.Report(new MameScanProgress("Checking your sets", n, wanted.Count));
        }), ct).ConfigureAwait(false);

        var present = checkedSets.Where(c => c.Set.State != MameSetState.Missing).ToList();
        var missing = checkedSets.Length - present.Count;
        var problems = present.Where(c => c.Set.State == MameSetState.Incomplete).OrderBy(c => c.Machine.Description, StringComparer.OrdinalIgnoreCase).ToList();
        var keep = filters.HideIncomplete ? present.Where(c => c.Set.State == MameSetState.Complete).ToList() : present;

        if (filters.HideClones)
        {
            var families = keep.GroupBy(c => c.Machine.CloneOf ?? c.Machine.Name, StringComparer.Ordinal);
            var best = new List<MameCandidate>();
            foreach (var family in families)
            {
                var pick = family.OrderByDescending(c => FamilyScore(c)).First();
                best.Add(pick);
                if (family.Count() > 1)
                    hidden["clone"] = hidden.GetValueOrDefault("clone") + family.Count() - 1;
            }
            keep = best;
        }
        if (filters.HideIncomplete && problems.Count > 0)
            hidden["incomplete"] = problems.Count;

        // Only ROM-complete sets: a CHD is no use to a set whose ROMs are missing too.
        var needChd = problems.Where(c => c.Set.MissingDisks > 0 && c.Set.MissingRoms == 0).ToList();
        var missingChds = MameChds.Missing(needChd.Select(c => c.Machine), checker);
        if (filters.HideClones)
        {
            // The version of each game that would be shown if its CHD were there; the rest are other versions.
            var shown = keep.Select(c => c.Machine.CloneOf ?? c.Machine.Name).ToHashSet(StringComparer.Ordinal);
            var first = needChd.GroupBy(c => c.Machine.CloneOf ?? c.Machine.Name, StringComparer.Ordinal)
                .Where(family => !filters.HideIncomplete || !shown.Contains(family.Key))
                .Select(family => family.OrderByDescending(FamilyScore).First().Machine);
            var wantedChds = MameChds.Missing(first, checker).Select(c => c.RelativePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
            missingChds = [.. missingChds.Select(c => c with { OtherVersion = !wantedChds.Contains(c.RelativePath) })];
        }

        return new MameScanResult(mame.Version, machines.Count, [.. keep.OrderBy(c => c.Machine.Description, StringComparer.OrdinalIgnoreCase)], problems, missing, hidden)
        {
            MissingChds = missingChds,
            MissingSamples = MameSamples.Missing(keep.Select(c => c.Machine), MameSamples.Folders(mame.InstallFolder)),
        };
    }

    /// <summary>
    /// The member of a parent/clone family to show: complete and working first, then an English
    /// language release (World, USA, Europe) over a Japanese one, then the parent.
    /// </summary>
    private static int FamilyScore(MameCandidate c)
    {
        var m = c.Machine;
        var score = c.Set.State == MameSetState.Complete ? 1000 : 0;
        score += m.Status switch { "good" => 300, "imperfect" => 150, _ => 0 };
        var d = m.Description;
        if (d.Contains("(World", StringComparison.Ordinal) || d.Contains("World)", StringComparison.Ordinal))
            score += 60;
        else if (d.Contains("US", StringComparison.Ordinal) || d.Contains("Midway", StringComparison.Ordinal))
            score += 50;
        else if (d.Contains("Europe", StringComparison.Ordinal) || d.Contains("Euro", StringComparison.Ordinal))
            score += 40;
        else if (d.Contains("Japan", StringComparison.Ordinal))
            score -= 20;
        if (d.Contains("bootleg", StringComparison.OrdinalIgnoreCase) || d.Contains("hack", StringComparison.OrdinalIgnoreCase))
            score -= 200;
        if (!m.IsClone)
            score += 30;
        return score;
    }

    /// <summary>
    /// Brings the arcade library in line with a scan: adds new games, and removes arcade games the
    /// scan no longer includes unless they've been played or made a favourite.
    /// </summary>
    public MameImportResult Import(MameScanResult scan, MameFilters filters)
    {
        var existing = db.GetGamesBySerial(PlatformId);
        var roots = new Dictionary<string, LibraryRootRecord>(StringComparer.OrdinalIgnoreCase);
        var batch = new List<(GameRecord, IReadOnlyList<GameFileRecord>)>();
        var keepNames = new HashSet<string>(StringComparer.Ordinal);
        var kept = 0;
        var updates = new List<GameRecord>();
        foreach (var (m, set) in scan.Games)
        {
            keepNames.Add(m.Name);
            if (existing.TryGetValue(m.Name, out var have))
            {
                // Refresh what MAME says about it (a new MAME can rename or redate a game); leave looked-up info alone.
                var info = ToGame(m);
                info.Id = have.Id;
                updates.Add(info);
                kept++;
                continue;
            }
            if (set.ZipPath is not { } zip || RootFor(Path.GetDirectoryName(zip)!, roots) is not { } root)
                continue;
            var rootPath = Path.Combine(root.LastDriveRoot, root.PathOnVolume);
            batch.Add((ToGame(m), [new GameFileRecord
            {
                RootId = root.Id,
                RelativePath = Path.GetRelativePath(rootPath, zip),
                Size = new FileInfo(zip).Length,
            }]));
        }
        var added = db.AddGames(batch);
        db.UpdateArcadeInfo(updates);
        var remove = existing.Where(e => !keepNames.Contains(e.Key) && e.Value.PlayCount == 0 && !e.Value.IsFavourite).Select(e => e.Value.Id).ToList();
        var removed = db.DeleteGames(remove);
        db.SetSetting("mame.filters", JsonSerializer.Serialize(filters));
        db.SetSetting("mame.importedversion", scan.MameVersion);
        return new MameImportResult(added, removed, kept);
    }

    public MameFilters LoadFilters()
    {
        try
        {
            return db.GetSetting("mame.filters") is { } json ? JsonSerializer.Deserialize<MameFilters>(json) ?? new() : new();
        }
        catch (JsonException)
        {
            return new();
        }
    }

    /// <summary>The MAME version the arcade library was last checked against.</summary>
    public string? ImportedVersion => db.GetSetting("mame.importedversion");

    private LibraryRootRecord? RootFor(string folder, Dictionary<string, LibraryRootRecord> cache)
    {
        if (cache.TryGetValue(folder, out var root))
            return root;
        if (Volumes.Split(folder) is not { } split)
            return null;
        root = db.GetOrCreateRoot(split.Volume.Serial, split.Volume.Label, split.PathOnVolume, split.Volume.DriveRoot, false);
        cache[folder] = root;
        return root;
    }

    /// <summary>"Street Fighter II: The World Warrior (World 910522)" → title, plus the bracket as a tag.</summary>
    public static GameRecord ToGame(MameMachine m)
    {
        var description = m.Description;
        var cut = description.IndexOf(" (", StringComparison.Ordinal);
        var title = cut > 0 ? description[..cut] : description;
        var note = cut > 0 ? description[(cut + 2)..].TrimEnd(')') : null;
        // MAME writes "Title, The": put the article back in front.
        if (title.EndsWith(", The", StringComparison.Ordinal))
            title = "The " + title[..^5];
        var region = note switch
        {
            null => null,
            _ when note.Contains("World", StringComparison.Ordinal) => "World",
            _ when note.Contains("Japan", StringComparison.Ordinal) => "Japan",
            _ when note.Contains("Euro", StringComparison.Ordinal) => "Europe",
            _ when note.Contains("US", StringComparison.Ordinal) => "USA",
            _ => null,
        };
        return new GameRecord
        {
            PlatformId = PlatformId,
            Title = title,
            SortTitle = GameName.MakeSortTitle(title),
            Region = region,
            Tags = note,
            Year = m.Year is { Length: >= 4 } y && int.TryParse(y[..4], NumberStyles.None, CultureInfo.InvariantCulture, out var year) ? year : null,
            Publisher = m.Manufacturer,
            Genre = m.Genre?.Split(" / ")[0],
            Players = m.Players is > 0 ? m.Players : null,
            Serial = m.Name,
            DbName = m.Description,
            Chipset = m.Disks.Any(d => !d.NoDump) ? NeedsChd : null,
        };
    }

    /// <summary>
    /// Folders on this PC that look like MAME ROM collections: a folder with "MAME" in its name,
    /// at a drive's root or one level down, holding zip files.
    /// </summary>
    public static IReadOnlyList<string> DetectRomFolders(string? mameInstall)
    {
        var found = new List<string>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady || drive.DriveType is not (DriveType.Fixed or DriveType.Removable or DriveType.Network))
                    continue;
                foreach (var top in Directory.EnumerateDirectories(drive.RootDirectory.FullName))
                {
                    Consider(top);
                    var name = Path.GetFileName(top);
                    if (name.Contains("rom", StringComparison.OrdinalIgnoreCase) || name.Contains("game", StringComparison.OrdinalIgnoreCase))
                    {
                        foreach (var sub in Directory.EnumerateDirectories(top))
                            Consider(sub);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
        return found;

        void Consider(string folder)
        {
            if (!Path.GetFileName(folder).Contains("mame", StringComparison.OrdinalIgnoreCase))
                return;
            if (mameInstall is not null && EmulatorsFolderMatch(folder, mameInstall))
                return;
            try
            {
                if (Directory.EnumerateFiles(folder, "*.zip").Take(20).Count() >= 20)
                    found.Add(folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private static bool EmulatorsFolderMatch(string folder, string install) =>
        string.Equals(Path.GetFullPath(folder).TrimEnd('\\'), Path.GetFullPath(install).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
}
