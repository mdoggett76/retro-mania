using System.Buffers.Binary;

namespace RetroMania.Core.Mame;

/// <summary>
/// A CHD a game needs and the collection doesn't have. MAME looks for it at
/// <c>ROM folder\Folder\Disk.chd</c>: the folder is named after the set, the file after the disk.
/// </summary>
public sealed record MissingChd(string Set, string Title, string Folder, string Disk, string? Sha1, string? RomFolder)
{
    /// <summary>For another version of a game the library already shows a complete version of.</summary>
    public bool OtherVersion { get; init; }

    public string FileName => Disk + ".chd";

    /// <summary>The path under a ROM folder: <c>kinst\kinst.chd</c>.</summary>
    public string RelativePath => Folder + "\\" + FileName;
}

public enum ChdAddState
{
    Added,

    /// <summary>A file of the right name was found, but it isn't the version this MAME wants.</summary>
    WrongVersion,

    /// <summary>A file of the right name was found, but it isn't a CHD or couldn't be read or copied.</summary>
    Failed,

    NotFound,
}

public sealed record ChdAddResult(MissingChd Chd, ChdAddState State, string? Detail = null);

/// <summary>
/// Helps with missing CHDs without downloading anything: lists exactly which files are missing, and
/// takes them from a folder the user already has, checking each against the checksum MAME expects.
/// </summary>
public static class MameChds
{
    /// <summary>The CHDs these machines need and the checker can't find, each file once.</summary>
    public static List<MissingChd> Missing(IEnumerable<MameMachine> machines, MameSetChecker checker)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<MissingChd>();
        foreach (var m in machines)
        {
            foreach (var disk in m.Disks)
            {
                if (disk.NoDump || checker.FindChd(m, disk) is not null)
                    continue;
                // A disk a clone shares with its parent lives in the parent's folder.
                var folder = disk.Merge is not null && m.CloneOf is { } parent ? parent : m.Name;
                if (!seen.Add(folder + "\\" + disk.Name))
                    continue;
                var zip = checker.ContainerOf(m) is { } container ? checker.ZipPath(container) : null;
                result.Add(new MissingChd(m.Name, m.Description, folder, disk.Name, disk.Sha1?.ToLowerInvariant(), Path.GetDirectoryName(zip)));
            }
        }
        result.Sort((a, b) => string.Compare(a.RelativePath, b.RelativePath, StringComparison.OrdinalIgnoreCase));
        return result;
    }

    /// <summary>The list as text, one file a line: <c>kinst\kinst.chd</c>, a tab, then the game's name.</summary>
    public static string ListText(IEnumerable<MissingChd> missing) =>
        string.Join(Environment.NewLine, missing.Select(c => c.RelativePath + "\t" + c.Title));

    /// <summary>
    /// The checksum a CHD carries in its header, which is what MAME's machine list quotes for a disk.
    /// Null when the file isn't a CHD of a version that has one (3, 4 or 5).
    /// </summary>
    public static string? HeaderSha1(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            Span<byte> head = stackalloc byte[124];
            if (file.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) < 100 || !head[..8].SequenceEqual("MComprHD"u8))
                return null;
            var at = BinaryPrimitives.ReadUInt32BigEndian(head[12..]) switch { 5u => 84, 4u => 48, 3u => 80, _ => -1 };
            return at < 0 ? null : Convert.ToHexString(head.Slice(at, 20)).ToLowerInvariant();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Copies the missing CHDs that are somewhere under <paramref name="source"/> into place. A file
    /// is taken by its name, from a folder named after the set first; only one whose checksum is the
    /// one MAME expects is copied. Nothing in the source is changed.
    /// </summary>
    public static List<ChdAddResult> AddFrom(string source, IReadOnlyList<MissingChd> missing, string fallbackRomFolder,
        IProgress<(int Done, int Total, string Name)>? progress, CancellationToken ct)
    {
        var byName = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        foreach (var file in Directory.EnumerateFiles(source, "*.chd", options))
        {
            ct.ThrowIfCancellationRequested();
            var name = Path.GetFileName(file);
            if (!byName.TryGetValue(name, out var list))
                byName[name] = list = [];
            list.Add(file);
        }

        var results = new List<ChdAddResult>();
        for (var i = 0; i < missing.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var chd = missing[i];
            progress?.Report((i, missing.Count, chd.RelativePath));
            if (!byName.TryGetValue(chd.FileName, out var found))
            {
                results.Add(new ChdAddResult(chd, ChdAddState.NotFound));
                continue;
            }
            // Many games have a disk of the same name, so the one in a folder named after the set goes first.
            var candidates = found.OrderByDescending(f => string.Equals(Path.GetFileName(Path.GetDirectoryName(f)), chd.Folder, StringComparison.OrdinalIgnoreCase)).ToList();
            var sums = candidates.Select(f => (File: f, Sha1: HeaderSha1(f))).ToList();
            var pick = sums.FirstOrDefault(s => s.Sha1 is not null && (chd.Sha1 is null || s.Sha1 == chd.Sha1));
            if (pick.File is null)
            {
                results.Add(sums.Any(s => s.Sha1 is not null)
                    ? new ChdAddResult(chd, ChdAddState.WrongVersion, "a different version from the one this MAME needs")
                    : new ChdAddResult(chd, ChdAddState.Failed, "not a CHD file"));
                continue;
            }
            var target = Path.Combine(chd.RomFolder ?? fallbackRomFolder, chd.Folder, chd.FileName);
            var part = target + ".part";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                Copy(pick.File, part, ct);
                File.Move(part, target, overwrite: false);
                results.Add(new ChdAddResult(chd, ChdAddState.Added));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                TryDelete(part);
                results.Add(new ChdAddResult(chd, ChdAddState.Failed, ex.Message));
            }
            catch (OperationCanceledException)
            {
                TryDelete(part);
                throw;
            }
        }
        progress?.Report((missing.Count, missing.Count, ""));
        return results;
    }

    private static void Copy(string from, string to, CancellationToken ct)
    {
        using var input = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan);
        using var output = new FileStream(to, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20);
        var buffer = new byte[1 << 20];
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            output.Write(buffer, 0, read);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
