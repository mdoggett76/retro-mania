using RetroMania.Core.Data;
using RetroMania.Core.Import;
using RetroMania.Core.Platforms;

namespace RetroMania.Core.Library;

/// <summary>What became of a request to delete games.</summary>
/// <param name="Removed">Games taken out of the library.</param>
/// <param name="FilesDeleted">Game files deleted from the drive.</param>
/// <param name="Skipped">Games left alone, with why: store games and Windows games are removed where they were installed.</param>
/// <param name="Errors">Files that couldn't be deleted. Their games are still taken out of the library.</param>
public sealed record GameRemoval(int Removed, int FilesDeleted, IReadOnlyList<string> Skipped, IReadOnlyList<string> Errors);

/// <summary>
/// Deletes games the user picked: the library entry alone, or the game's files and its downloaded pictures
/// and video as well.
/// </summary>
public sealed class GameRemover(LibraryDatabase db, RootResolver roots, string dataFolder, Action<string> deleteFile)
{
    /// <summary>True for a game that can be deleted here: not a store game, and not a Windows game with its own uninstall.</summary>
    public static bool CanRemove(GameRecord game) => PlatformCatalog.Find(game.PlatformId) is not { IsStore: true };

    /// <summary>True for a game whose files belong to a collection (C64 Dreams, eXoDOS): only its entry is ever removed.</summary>
    public static bool FilesBelongToCollection(GameRecord game) =>
        game.Emulator is nameof(EmulatorKind.C64Dreams) or nameof(EmulatorKind.ExoDos);

    public GameRemoval Remove(IReadOnlyList<GameRecord> games, bool deleteFiles)
    {
        var skipped = new List<string>();
        var errors = new List<string>();
        var remove = new List<GameRecord>();
        foreach (var game in games)
        {
            if (CanRemove(game))
                remove.Add(game);
            else
                skipped.Add(game.Title);
        }

        var filesDeleted = 0;
        var media = new List<string>();
        if (deleteFiles)
        {
            foreach (var game in remove)
            {
                media.AddRange(db.GetMedia(game.Id).SelectMany(m => new[] { m.File, m.Thumb }).OfType<string>());
                if (FilesBelongToCollection(game))
                    continue;
                foreach (var path in GameFiles(game))
                {
                    try
                    {
                        if (File.Exists(path))
                        {
                            deleteFile(path);
                            filesDeleted++;
                        }
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException)
                    {
                        errors.Add($"{Path.GetFileName(path)}: {e.Message}");
                    }
                }
            }
        }

        var removed = db.DeleteGames(remove.Select(g => g.Id).ToList());

        // Pictures are shared between games that look alike, so one goes only when no game left uses it, and
        // only from Retro Mania's own media folders: a video in the user's own media library stays.
        if (media.Count > 0)
        {
            var used = db.GetMediaFilesInUse();
            var root = Path.GetFullPath(dataFolder) + Path.DirectorySeparatorChar;
            foreach (var relative in media.Distinct(StringComparer.OrdinalIgnoreCase).Where(m => !used.Contains(m) && !Path.IsPathRooted(m)))
            {
                var full = Path.GetFullPath(Path.Combine(dataFolder, relative));
                var inside = full.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                    && (relative.StartsWith("media", StringComparison.OrdinalIgnoreCase) || relative.StartsWith("thumbs", StringComparison.OrdinalIgnoreCase));
                if (!inside)
                    continue;
                try
                {
                    File.Delete(full);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // A leftover picture does no harm.
                }
            }
        }
        return new GameRemoval(removed, filesDeleted, skipped, errors);
    }

    /// <summary>The game's files on the drive, with the tracks a cue, gdi or m3u sheet points to.</summary>
    private IEnumerable<string> GameFiles(GameRecord game)
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in db.GetFiles(game.Id))
        {
            if (roots.Resolve(file) is not { } path)
                continue;
            if (DiscSheet.SheetExtensions.Contains(Path.GetExtension(path).ToLowerInvariant()))
                foreach (var track in DiscSheet.ReferencedFiles(path))
                    paths.Add(track);
            // The WAV copy of a disc's MP3 music, made the first time the game was played.
            if (Emulators.CueAudio.WavSheetOf(path) is var wavSheet && File.Exists(wavSheet))
            {
                foreach (var track in DiscSheet.ReferencedFiles(wavSheet))
                    paths.Add(track);
                paths.Add(wavSheet);
            }
            paths.Add(path);
        }
        return paths;
    }
}
