using RetroMania.Core.Data;
using RetroMania.Core.Library;

namespace RetroMania.Core.Import;

public enum ImportMode
{
    /// <summary>Catalogue files where they are.</summary>
    LeaveInPlace,

    /// <summary>Copy into the managed library folder (roms\&lt;platform&gt;).</summary>
    Copy,

    /// <summary>Move into the managed library folder.</summary>
    Move,
}

public sealed record ImportProgress(int Done, int Total, string? Current);

public sealed record ImportResult(int Added, int Skipped, IReadOnlyList<string> Errors);

/// <summary>Writes scanned games into the library, optionally copying or moving their files first.</summary>
public sealed class LibraryImporter(LibraryDatabase db, string managedRomsFolder)
{
    public async Task<ImportResult> ImportAsync(
        IReadOnlyList<ScannedGame> games, ImportMode mode,
        IProgress<ImportProgress>? progress = null, CancellationToken ct = default, bool modern = false)
    {
        var errors = new List<string>();
        var skipped = 0;
        var batch = new List<(GameRecord, IReadOnlyList<GameFileRecord>)>();
        var rootCache = new Dictionary<string, LibraryRootRecord>(StringComparer.OrdinalIgnoreCase);
        var added = 0;
        var done = 0;

        foreach (var game in games)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report(new ImportProgress(done++, games.Count, game.Title));

            if (game.Platform is null || game.IsKnown || game.IsDuplicate || !game.Platform.ImportSupported)
            {
                skipped++;
                continue;
            }

            try
            {
                var files = new List<GameFileRecord>();
                foreach (var file in game.Files)
                {
                    string finalPath;
                    string rootFolder;
                    bool managed;
                    if (mode == ImportMode.LeaveInPlace)
                    {
                        finalPath = file.Path;
                        rootFolder = game.ScanRoot;
                        managed = false;
                    }
                    else
                    {
                        rootFolder = managedRomsFolder;
                        managed = true;
                        finalPath = await TransferAsync(file, Path.Combine(managedRomsFolder, game.Platform.Id, game.Subfolder ?? ""), mode, ct);
                    }

                    var root = GetRoot(rootFolder, managed, rootCache);
                    var rootPath = Path.Combine(root.LastDriveRoot, root.PathOnVolume);
                    files.Add(new GameFileRecord
                    {
                        RootId = root.Id,
                        RelativePath = Path.GetRelativePath(rootPath, finalPath),
                        Size = file.Size,
                        Crc32 = file.Crc32?.ToString("X8"),
                        DiscNumber = file.Disc,
                    });
                }

                batch.Add((new GameRecord
                {
                    PlatformId = game.Platform.Id,
                    Title = game.Title,
                    SortTitle = GameName.MakeSortTitle(game.Title),
                    Region = game.Region,
                    Tags = game.Tags,
                    Year = game.Year,
                    Publisher = game.Publisher,
                    Developer = game.Developer,
                    Genre = game.Genre,
                    Players = game.Players,
                    Serial = game.Serial,
                    Description = game.Description,
                    DbName = game.DbName,
                    IsModern = modern,
                    Chipset = game.Platform.Id == "amiga" ? game.Chipset ?? Platforms.AmigaChipset.Of([game.DbName, game.Tags]) : null,
                }, files));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                errors.Add($"{game.Title}: {ex.Message}");
            }

            if (batch.Count >= 500)
            {
                added += db.AddGames(batch);
                batch.Clear();
            }
        }

        added += db.AddGames(batch);
        progress?.Report(new ImportProgress(games.Count, games.Count, null));
        return new ImportResult(added, skipped, errors);
    }

    private LibraryRootRecord GetRoot(string folder, bool managed, Dictionary<string, LibraryRootRecord> cache)
    {
        if (cache.TryGetValue(folder, out var root))
            return root;
        Directory.CreateDirectory(folder);
        var split = Volumes.Split(folder) ?? throw new IOException($"Can't identify the drive that holds {folder}.");
        root = db.GetOrCreateRoot(split.Volume.Serial, split.Volume.Label, split.PathOnVolume, split.Volume.DriveRoot, managed);
        cache[folder] = root;
        return root;
    }

    /// <summary>Copies or moves a file and its sheet companions, keeping their layout relative to the file.</summary>
    private static async Task<string> TransferAsync(ScannedFile file, string destFolder, ImportMode mode, CancellationToken ct)
    {
        Directory.CreateDirectory(destFolder);
        var sourceDir = Path.GetDirectoryName(file.Path)!;
        var target = Path.Combine(destFolder, Path.GetFileName(file.Path));

        foreach (var companion in file.Companions.Where(File.Exists))
        {
            var rel = Path.GetRelativePath(sourceDir, companion);
            if (rel.StartsWith("..", StringComparison.Ordinal))
                rel = Path.GetFileName(companion);
            await TransferOneAsync(companion, Path.Combine(destFolder, rel), mode, ct);
        }
        await TransferOneAsync(file.Path, target, mode, ct);
        return target;
    }

    private static async Task TransferOneAsync(string source, string target, ImportMode mode, CancellationToken ct)
    {
        if (string.Equals(Path.GetFullPath(source), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
            return;
        if (File.Exists(target))
            throw new IOException($"{target} already exists in the library folder.");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);

        if (mode == ImportMode.Move &&
            string.Equals(Path.GetPathRoot(source), Path.GetPathRoot(target), StringComparison.OrdinalIgnoreCase))
        {
            File.Move(source, target);
            return;
        }

        await using (var src = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, true))
        await using (var dst = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20, true))
            await src.CopyToAsync(dst, ct);

        File.SetLastWriteTimeUtc(target, File.GetLastWriteTimeUtc(source));
        if (mode == ImportMode.Move)
            File.Delete(source);
    }
}
