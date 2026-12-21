using System.IO.Compression;
using RetroMania.Core.Data;
using RetroMania.Core.Platforms;

namespace RetroMania.Core.Import;

/// <summary>What became of the files handed to <see cref="ModernImport"/>.</summary>
/// <param name="Added">The games added, each with the machine it was filed under.</param>
/// <param name="AlreadyThere">Games the library already had.</param>
/// <param name="Unknown">Files whose machine couldn't be worked out.</param>
public sealed record ModernImportResult(
    IReadOnlyList<(string Title, string Platform)> Added, IReadOnlyList<string> AlreadyThere, IReadOnlyList<string> Unknown,
    IReadOnlyList<string> Errors);

/// <summary>
/// Adds games the user downloaded for old machines (from itch.io, say): each file is copied aside, its machine
/// is worked out the way Import ROMs does, and the game is moved into the library, filed under that machine and
/// marked as a modern retro game. The files chosen are left where they are.
/// </summary>
public sealed class ModernImport(LibraryDatabase db, string managedRomsFolder, string tempFolder, string? rdbFolder)
{
    /// <summary>A download bigger than this is refused, as is a zip that unpacks to more.</summary>
    private const long MaxBytes = 4L << 30;

    /// <param name="files">The downloads: ROMs, disk and tape images, or zips holding them.</param>
    /// <param name="assume">The machine the user named, for files that don't say which they are for: it is used for every file given.</param>
    public async Task<ModernImportResult> AddAsync(
        IReadOnlyList<string> files, PlatformInfo? assume = null, CancellationToken ct = default)
    {
        var staging = Path.Combine(tempFolder, "modern-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(staging);
        try
        {
            var errors = new List<string>();
            foreach (var file in files)
            {
                ct.ThrowIfCancellationRequested();
                var info = new FileInfo(file);
                if (!info.Exists || info.Length > MaxBytes)
                {
                    errors.Add($"{info.Name}: {(info.Exists ? "too big to add" : "not found")}");
                    continue;
                }
                File.Copy(file, Unused(Path.Combine(staging, info.Name)));
            }

            var scanner = new RomScanner(db, new ScanOptions { RdbFolder = rdbFolder });
            var found = await scanner.ScanAsync([staging], null, ct).ConfigureAwait(false);
            // A zip that isn't a game by itself is often the game with its manual and notes: look inside it.
            var opened = false;
            foreach (var zip in found.Where(g => g.Platform is null).SelectMany(g => g.Files).Select(f => f.Path)
                         .Where(p => Path.GetExtension(p).Equals(".zip", StringComparison.OrdinalIgnoreCase)).ToList())
            {
                try
                {
                    using (var archive = ZipFile.OpenRead(zip))
                    {
                        if (archive.Entries.Sum(e => e.Length) > MaxBytes)
                            continue;
                    }
                    ZipFile.ExtractToDirectory(zip, Unused(Path.Combine(staging, Path.GetFileNameWithoutExtension(zip))));
                    File.Delete(zip);
                    opened = true;
                }
                catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
                {
                    errors.Add($"{Path.GetFileName(zip)}: {e.Message}");
                }
            }
            if (opened)
                found = await scanner.ScanAsync([staging], null, ct).ConfigureAwait(false);

            if (assume is not null)
                foreach (var game in found)
                    game.Platform = assume;

            var fresh = found.Where(g => g.Platform is { ImportSupported: true } && !g.IsKnown && !g.IsDuplicate).ToList();
            var result = await new LibraryImporter(db, managedRomsFolder)
                .ImportAsync(fresh, ImportMode.Move, null, ct, modern: true).ConfigureAwait(false);
            errors.AddRange(result.Errors);
            // Games the library already had are marked too, so the modern retro filter finds them.
            db.MarkModern(found.Where(g => g.Platform is not null && g.IsDuplicate)
                .SelectMany(g => g.Files).Select(f => f.Crc32?.ToString("X8")).OfType<string>().ToList());
            return new ModernImportResult(
                fresh.Select(g => (g.Title, g.Platform!.Name)).ToList(),
                found.Where(g => g.Platform is not null && (g.IsKnown || g.IsDuplicate)).Select(g => g.Title).Distinct().ToList(),
                found.Where(g => g.Platform is null).SelectMany(g => g.Files).Select(f => Path.GetFileName(f.Path)).ToList(),
                errors);
        }
        finally
        {
            try
            {
                Directory.Delete(staging, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Left in the temp folder, which is cleared another time.
            }
        }
    }

    private static string Unused(string path)
    {
        var candidate = path;
        for (var n = 2; File.Exists(candidate) || Directory.Exists(candidate); n++)
            candidate = Path.Combine(Path.GetDirectoryName(path)!, $"{Path.GetFileNameWithoutExtension(path)} ({n}){Path.GetExtension(path)}");
        return candidate;
    }
}
