using System.Security.Cryptography;
using RetroMania.Core.Data;
using RetroMania.Core.Library;

namespace RetroMania.Core.Bios;

public enum BiosStatus
{
    Missing,
    Present,

    /// <summary>A file with the right name but different contents (another version, or a bad dump).</summary>
    WrongVersion,
}

public sealed record BiosFileStatus(BiosFile File, BiosStatus Status);

public sealed record BiosGroupStatus(BiosGroup Group, IReadOnlyList<BiosFileStatus> Files)
{
    public bool Satisfied => BiosCatalog.NeedsAll(Group)
        ? Files.All(f => f.Status == BiosStatus.Present)
        : Files.Any(f => f.Status == BiosStatus.Present);
}

public sealed record BiosImportResult(int Scanned, IReadOnlyList<string> Added);

/// <summary>
/// Keeps the BIOS checklist: loads the list of known files, checks what each emulator folder
/// already has, and imports the user's files by checksum into Retro Mania's bios folder and the
/// emulators' own folders.
/// </summary>
public sealed class BiosService(LibraryDatabase db, AppPaths paths, HttpClient http)
{
    private IReadOnlyList<BiosGroup>? _groups;

    private string CacheFile => Path.Combine(paths.DataFolder, "cache", "System.dat");

    /// <summary>Where matched files are copied: RetroArch's system folder and PCSX2's BIOS folder, when set up.</summary>
    public Func<IReadOnlyList<string>> SystemFolders { get; set; } = () => [];

    /// <summary>Folder PS2 BIOS files go to (without the pcsx2/bios/ prefix System.dat uses).</summary>
    public Func<string?> Ps2BiosFolder { get; set; } = () => null;

    public IReadOnlyList<BiosGroup> Groups => _groups ?? [];

    /// <summary>Loads the BIOS list, refreshing the cached copy from libretro-database once a month.</summary>
    public async Task<IReadOnlyList<BiosGroup>> LoadAsync(CancellationToken ct = default)
    {
        if (_groups is not null)
            return _groups;
        string? text = null;
        var info = new FileInfo(CacheFile);
        if (!info.Exists || info.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-30))
        {
            try
            {
                text = await http.GetStringAsync(BiosCatalog.SystemDatUrl, ct);
                Directory.CreateDirectory(info.DirectoryName!);
                await File.WriteAllTextAsync(CacheFile, text, ct);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
            {
                text = null;
            }
        }
        if (text is null && File.Exists(CacheFile))
            text = await File.ReadAllTextAsync(CacheFile, ct);
        if (text is null)
            return [];
        _groups = BiosCatalog.Parse(text);
        return _groups;
    }

    /// <summary>Where a BIOS file belongs in one emulator folder.</summary>
    private string? TargetPath(string folder, BiosFile file)
    {
        if (file.Name.StartsWith("pcsx2/bios/", StringComparison.OrdinalIgnoreCase) && folder == Ps2BiosFolder())
            return Path.Combine(folder, Path.GetFileName(file.Name));
        return Path.Combine(folder, file.Name.Replace('/', Path.DirectorySeparatorChar));
    }

    private IEnumerable<string> AllFolders()
    {
        var list = SystemFolders().ToList();
        if (Ps2BiosFolder() is { } ps2)
            list.Add(ps2);
        return list.Distinct(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The checklist, checking each file's MD5 where an emulator folder already holds it.</summary>
    public IReadOnlyList<BiosGroupStatus> Check(string? platformId = null)
    {
        var supplied = db.GetBiosFiles().Select(f => f.Md5).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var folders = AllFolders().ToList();
        var md5Cache = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var result = new List<BiosGroupStatus>();
        foreach (var g in Groups.Where(g => platformId is null || g.PlatformId == platformId))
        {
            var files = new List<BiosFileStatus>();
            foreach (var f in g.Files)
            {
                var status = BiosStatus.Missing;
                foreach (var folder in folders)
                {
                    if (folder == Ps2BiosFolder() && !f.Name.StartsWith("pcsx2/", StringComparison.OrdinalIgnoreCase))
                        continue;
                    var path = TargetPath(folder, f);
                    if (path is null || !File.Exists(path))
                        continue;
                    if (!md5Cache.TryGetValue(path, out var md5))
                        md5Cache[path] = md5 = Md5Of(path, f.Size);
                    if (md5 == f.Md5)
                    {
                        status = BiosStatus.Present;
                        break;
                    }
                    status = BiosStatus.WrongVersion;
                }
                if (status != BiosStatus.Present && supplied.Contains(f.Md5) && File.Exists(Path.Combine(paths.Bios, f.Md5)))
                    status = BiosStatus.Present; // stored, will be copied into place before launch
                files.Add(new BiosFileStatus(f, status));
            }
            result.Add(new BiosGroupStatus(g, files));
        }
        return result;
    }

    /// <summary>
    /// Required BIOS groups for a platform that nothing satisfies and that would stop the game running.
    /// Copies stored files into the emulator folders first, so a newly set-up emulator gets them.
    /// </summary>
    public IReadOnlyList<BiosGroupStatus> MissingBlocking(string platformId)
    {
        if (!Groups.Any(g => g.PlatformId == platformId && g.Blocking))
            return [];
        Deploy(platformId);
        return Check(platformId).Where(s => s.Group.Blocking && !s.Satisfied).ToList();
    }

    /// <summary>
    /// Hashes every file in <paramref name="folder"/> (and its sub-folders) and keeps those whose MD5
    /// matches a known BIOS, whatever they're called. Matches are stored in bios\ and copied into
    /// each emulator folder under the name the emulator expects.
    /// </summary>
    public async Task<BiosImportResult> ImportFolderAsync(string folder, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        await LoadAsync(ct);
        var wanted = Groups.SelectMany(g => g.Files).GroupBy(f => f.Md5).ToDictionary(g => g.Key, g => g.ToList());
        var sizes = Groups.SelectMany(g => g.Files).Select(f => f.Size).ToHashSet();
        var added = new List<string>();
        var scanned = 0;
        await Task.Run(() =>
        {
            Directory.CreateDirectory(paths.Bios);
            foreach (var file in SafeEnumerate(folder))
            {
                ct.ThrowIfCancellationRequested();
                long length;
                try
                {
                    length = new FileInfo(file).Length;
                }
                catch (IOException)
                {
                    continue;
                }
                if (!sizes.Contains(length))
                    continue; // only files of a known BIOS size are worth hashing
                scanned++;
                progress?.Report(Path.GetFileName(file));
                var md5 = Md5Of(file, length);
                if (md5 is null || !wanted.TryGetValue(md5, out var matches))
                    continue;
                var store = Path.Combine(paths.Bios, md5);
                if (!File.Exists(store))
                    File.Copy(file, store);
                db.SaveBiosFile(new BiosFileRecord
                {
                    Md5 = md5,
                    FileName = matches[0].Name,
                    Size = length,
                    SourcePath = file,
                    AddedAt = DateTime.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
                });
                added.AddRange(matches.Select(m => Path.GetFileName(m.Name)));
            }
        }, ct);
        Deploy(null);
        return new BiosImportResult(scanned, added.Distinct(StringComparer.OrdinalIgnoreCase).ToList());
    }

    /// <summary>Copies stored BIOS files into every emulator folder that lacks them. Never overwrites a file.</summary>
    public void Deploy(string? platformId)
    {
        var stored = db.GetBiosFiles().Select(f => f.Md5).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (stored.Count == 0)
            return;
        foreach (var group in Groups.Where(g => platformId is null || g.PlatformId == platformId))
        {
            foreach (var f in group.Files.Where(f => stored.Contains(f.Md5)))
            {
                var source = Path.Combine(paths.Bios, f.Md5);
                if (!File.Exists(source))
                    continue;
                foreach (var folder in AllFolders())
                {
                    var isPs2Folder = folder == Ps2BiosFolder();
                    var isPs2File = f.Name.StartsWith("pcsx2/", StringComparison.OrdinalIgnoreCase);
                    if (isPs2Folder && !isPs2File)
                        continue;
                    var target = TargetPath(folder, f);
                    if (target is null || File.Exists(target))
                        continue;
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                        File.Copy(source, target);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                    }
                }
            }
        }
    }

    private static IEnumerable<string> SafeEnumerate(string folder)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.System };
        return Directory.EnumerateFiles(folder, "*", options);
    }

    private static string? Md5Of(string path, long expectedSize)
    {
        try
        {
            using var fs = File.OpenRead(path);
            if (fs.Length != expectedSize && expectedSize > 0)
                return "size:" + fs.Length;
            return Convert.ToHexStringLower(MD5.HashData(fs));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
