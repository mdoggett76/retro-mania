using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using RetroMania.Core.Data;
using RetroMania.Core.Emulators;
using RetroMania.Core.Import;
using RetroMania.Core.Stores;

namespace RetroMania.Core.Remakes;

/// <summary>A remake on this PC: where it is and which program starts it.</summary>
public sealed record InstalledRemake
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public string Folder { get; init; } = "";

    /// <summary>The program that starts the game, relative to the folder.</summary>
    public string Program { get; init; } = "";
    public string? Arguments { get; init; }
    public string? Version { get; init; }
    public string? Source { get; init; }

    /// <summary>True when the user pointed at a game that was already on the PC: uninstalling leaves its files.</summary>
    public bool External { get; init; }
}

public sealed record RemakeProgress(string Text, double? Fraction);

/// <summary>
/// Installs remakes into the library's remakes folder and keeps the list of them. To the rest of Retro Mania
/// the list is the Windows platform, whose games start by running their own program.
/// </summary>
public sealed class RemakeLibrary(LibraryDatabase db, HttpClient http, string folder, string downloads) : IGameStore
{
    public const string PlatformId = "remakes";

    private readonly object _gate = new();

    public string Folder => folder;

    private string ListFile => Path.Combine(folder, "installed.json");

    // ---------- The store ----------

    public string Id => PlatformId;
    public string Name => "Windows";
    public bool IsPresent => true;
    public string DownloadUrl => "https://osgameclones.com";

    public IReadOnlyList<StoreGame> Installed() =>
        List().Where(r => Inside(r.Folder, r.Program) is { } program && File.Exists(program))
              .Select(r => new StoreGame(PlatformId, r.Id, r.Title, r.Folder)).ToList();

    public StoreLaunch Launch(string id, string? installFolder)
    {
        var remake = List().FirstOrDefault(r => r.Id == id);
        if (remake is null || Inside(remake.Folder, remake.Program) is not { } program || !File.Exists(program))
            return new StoreLaunch(Name, DownloadUrl, null, null);
        return new StoreLaunch(Name, program, remake.Arguments, remake.Folder);
    }

    // ---------- The list ----------

    public IReadOnlyList<InstalledRemake> List()
    {
        lock (_gate)
        {
            if (!File.Exists(ListFile))
                return [];
            try
            {
                // A remake installed here is found by its id, so the library folder can move or be restored elsewhere.
                return (JsonSerializer.Deserialize<List<InstalledRemake>>(File.ReadAllText(ListFile)) ?? [])
                    .ConvertAll(r => r.External ? r : r with { Folder = Path.Combine(folder, r.Id) });
            }
            catch (JsonException)
            {
                return [];
            }
        }
    }

    public bool IsInstalled(string id) => List().Any(r => r.Id == id);

    private void Save(Func<List<InstalledRemake>, List<InstalledRemake>> change)
    {
        lock (_gate)
        {
            var list = change(List().ToList());
            Directory.CreateDirectory(folder);
            File.WriteAllText(ListFile, JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true }));
        }
    }

    // ---------- Finding a download ----------

    /// <summary>
    /// The download for a remake: Scoop's recipe when it has one, else the Windows archive in the project's
    /// latest GitHub release. Null when the project offers neither.
    /// </summary>
    public async Task<RemakeDownload?> FindDownloadAsync(RemakeEntry entry, CancellationToken ct)
    {
        if (entry.Recipe is not null)
            return entry.Recipe;
        if (entry.GitHub is not { } repo)
            return null;
        try
        {
            // The newest releases, newest first: the first with a Windows archive is the one to install.
            using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{repo}/releases?per_page=6");
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return null;
            if (response.StatusCode is System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.TooManyRequests)
                throw new RemakeException("GitHub is limiting requests from this PC for now. Try again in an hour.");
            response.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return null;
            foreach (var release in doc.RootElement.EnumerateArray())
            {
                if (release.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True)
                    continue;
                var version = release.TryGetProperty("tag_name", out var tag) ? tag.GetString() : null;
                if (!release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
                    continue;
                var files = new List<(string Name, string Url, string? Sha256)>();
                foreach (var a in assets.EnumerateArray())
                {
                    var name = a.TryGetProperty("name", out var n) ? n.GetString() : null;
                    var url = a.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                    var digest = a.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
                    if (name is null || url is null || !url.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase))
                        continue;
                    files.Add((name, url, digest is not null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest[7..].ToLowerInvariant() : null));
                }
                if (PickWindowsFile(files) is { } pick)
                    return new RemakeDownload(pick.Url, pick.Sha256, null, null, null, version, "the project's GitHub releases");
            }
            return null;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException)
        {
            throw new RemakeException("GitHub couldn't be reached to look for a download: " + e.Message, e);
        }
    }

    private static readonly string[] NotWindows =
        ["linux", "mac", "osx", "darwin", "android", "ios", "arm", "aarch", "source", "src", "symbols", "pdb", "debug", "switch", "vita", "psp", "3ds", "wii", "wasm", "web", "html", "appimage", "flatpak", "ubuntu", "debian", "freebsd", "haiku", "amiga", "dos"];

    /// <summary>The release file that is a Windows build in a zip or 7z, preferring 64-bit. Null when none clearly is.</summary>
    public static (string Name, string Url, string? Sha256)? PickWindowsFile(IReadOnlyList<(string Name, string Url, string? Sha256)> files)
    {
        (string, string, string?)? best = null;
        var bestScore = 0;
        foreach (var f in files)
        {
            var name = f.Name.ToLowerInvariant();
            if (!RemakeCatalog.IsArchive(name))
                continue;
            var words = name.Split(['-', '_', '.', ' ', '+', '(', ')'], StringSplitOptions.RemoveEmptyEntries);
            if (words.Any(w => NotWindows.Any(n => w.StartsWith(n, StringComparison.Ordinal))))
                continue;
            var windows = name.Contains("win", StringComparison.Ordinal) || name.Contains("w64", StringComparison.Ordinal)
                          || name.Contains("mingw", StringComparison.Ordinal) || name.Contains("msvc", StringComparison.Ordinal);
            if (!windows)
                continue;
            var score = 10;
            if (name.Contains("64", StringComparison.Ordinal))
                score += 3;
            if (name.Contains("portable", StringComparison.Ordinal))
                score += 1;
            if (name.Contains("installer", StringComparison.Ordinal) || name.Contains("setup", StringComparison.Ordinal))
                score -= 5;
            if (score > bestScore)
            {
                bestScore = score;
                best = f;
            }
        }
        return best;
    }

    // ---------- Installing ----------

    /// <summary>
    /// Downloads a remake, checks it against its SHA-256 when one is known, unpacks it into the remakes folder
    /// and adds it to the library. Nothing from the download is run.
    /// </summary>
    public async Task<InstalledRemake> InstallAsync(RemakeEntry entry, RemakeDownload download, IProgress<RemakeProgress>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(downloads);
        var extension = download.Url.EndsWith(".7z", StringComparison.OrdinalIgnoreCase) ? ".7z" : ".zip";
        var archive = Path.Combine(downloads, $"remake-{entry.Id}{extension}");
        try
        {
            progress?.Report(new RemakeProgress("Downloading", 0));
            string hash;
            using (var response = await http.GetAsync(download.Url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                var total = response.Content.Headers.ContentLength;
                using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await using var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var output = File.Create(archive);
                var buffer = new byte[128 * 1024];
                long done = 0;
                int read;
                while ((read = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    sha.AppendData(buffer, 0, read);
                    done += read;
                    progress?.Report(new RemakeProgress($"Downloading {done / 1048576.0:N0} MB", total is > 0 ? (double)done / total.Value : null));
                }
                hash = Convert.ToHexStringLower(sha.GetHashAndReset());
            }
            if (download.Sha256 is { } expected && !string.Equals(expected, hash, StringComparison.OrdinalIgnoreCase))
                throw new RemakeException($"The download of {entry.Name} didn't match its published fingerprint, so it wasn't installed.");

            progress?.Report(new RemakeProgress("Unpacking", null));
            return await Task.Run(() => InstallArchive(archive, entry.Id, entry.Name, download, Describe(entry)), ct).ConfigureAwait(false);
        }
        catch (HttpRequestException e)
        {
            throw new RemakeException($"{entry.Name} couldn't be downloaded: {e.Message}", e);
        }
        finally
        {
            TryDelete(archive);
        }
    }

    /// <summary>Adds a remake the user downloaded themselves: a zip or 7z to unpack, or a program already on the PC.</summary>
    public InstalledRemake AddLocal(string path)
    {
        var name = GameName.Parse(Path.GetFileNameWithoutExtension(path)).Title;
        var id = Unique(RemakeCatalog.Slug(name));
        if (RemakeCatalog.IsArchive(path))
            return InstallArchive(path, id, name, new RemakeDownload(path, null, null, null, null, null, "a file you chose"), null);
        if (!path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
            throw new RemakeException("Choose a .zip or .7z to unpack, or the game's .exe.");
        var exeFolder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        if (name.Length < 3)
            name = Path.GetFileName(exeFolder);
        var remake = new InstalledRemake { Id = id, Title = name, Folder = exeFolder, Program = Path.GetFileName(path), Source = "a program you chose", External = true };
        Register(remake, null);
        return remake;
    }

    private string Unique(string id)
    {
        if (id.Length == 0)
            id = "remake";
        var taken = List().Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        var unique = id;
        for (var i = 2; taken.Contains(unique); i++)
            unique = $"{id}-{i}";
        return unique;
    }

    private InstalledRemake InstallArchive(string archive, string id, string title, RemakeDownload download, string? description)
    {
        var target = Path.Combine(folder, id);
        var temp = target + ".new";
        if (Directory.Exists(temp))
            Directory.Delete(temp, true);
        try
        {
            if (archive.EndsWith(".7z", StringComparison.OrdinalIgnoreCase))
                EmulatorInstaller.Extract7z(archive, temp);
            else
                ZipFile.ExtractToDirectory(archive, temp, overwriteFiles: true);

            // The game is in the folder the recipe names, or under a single top folder, or at the top.
            var root = temp;
            if (download.ExtractDir is { } dir && Inside(temp, dir) is { } named0 && Directory.Exists(named0))
                root = named0;
            else
                while (Directory.GetFiles(root).Length == 0 && Directory.GetDirectories(root) is { Length: 1 } only)
                    root = only[0];

            // A recipe's program name is only trusted when it stays inside the unpacked game.
            var program = download.Program is { } named && Inside(root, named) is { } inside && File.Exists(inside)
                ? Path.GetRelativePath(root, inside)
                : FindProgram(root, title)
                  ?? throw new RemakeException($"{title} was downloaded, but it has no Windows program inside, so it wasn't installed.");

            // A newer version goes over the one installed, so saves and settings kept in the game's folder stay.
            if (Directory.Exists(target))
                CopyOver(root, target);
            else
                Directory.Move(root, target);
            var remake = new InstalledRemake
            {
                Id = id,
                Title = title,
                Folder = target,
                Program = program,
                Arguments = download.Arguments,
                Version = download.Version,
                Source = download.Source,
            };
            Register(remake, description);
            return remake;
        }
        catch (Exception e) when (e is InvalidDataException or SharpCompress.Common.SharpCompressException)
        {
            throw new RemakeException($"{title} couldn't be unpacked: {e.Message}", e);
        }
        finally
        {
            if (Directory.Exists(temp))
                Directory.Delete(temp, true);
        }
    }

    private static void CopyOver(string from, string to)
    {
        foreach (var dir in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, dir)));
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)), overwrite: true);
    }

    /// <summary>The full path of a name inside a folder, or null when the name leads out of it.</summary>
    internal static string? Inside(string folder, string relative)
    {
        if (relative.Length == 0 || Path.IsPathRooted(relative))
            return null;
        var home = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(home, relative));
        return full.StartsWith(home, StringComparison.OrdinalIgnoreCase) ? full : null;
    }

    private static readonly string[] NotTheGame =
        ["unins", "setup", "install", "crash", "vcredist", "vc_redist", "dxsetup", "dxwebsetup", "update", "editor", "server", "dedicated", "config", "tool", "test", "benchmark", "oalinst", "7z"];

    /// <summary>The program most likely to be the game: named like it, near the top of the folder, and not a helper.</summary>
    public static string? FindProgram(string root, string title)
    {
        var want = RemakeCatalog.Slug(title).Replace("-", "", StringComparison.Ordinal);
        string? best = null;
        double bestScore = double.MinValue;
        foreach (var exe in Directory.EnumerateFiles(root, "*.exe", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(root, exe);
            var depth = relative.Count(c => c == Path.DirectorySeparatorChar);
            if (depth > 3)
                continue;
            var name = Path.GetFileNameWithoutExtension(exe).ToLowerInvariant();
            var plain = RemakeCatalog.Slug(name).Replace("-", "", StringComparison.Ordinal);
            double score = -depth * 4;
            if (NotTheGame.Any(n => name.Contains(n, StringComparison.Ordinal)))
                score -= 20;
            if (plain.Length > 2 && (want.Contains(plain, StringComparison.Ordinal) || plain.Contains(want, StringComparison.Ordinal)))
                score += 10;
            score += Math.Min(3, new FileInfo(exe).Length / 4_000_000.0);
            if (score > bestScore)
            {
                bestScore = score;
                best = relative;
            }
        }
        return best;
    }

    private static string? Describe(RemakeEntry entry)
    {
        var parts = new List<string>();
        if (entry.Originals.Count > 0)
            parts.Add($"A free {(entry.Type is "clone" ? "clone" : "remake")} of {string.Join(", ", entry.Originals)}.");
        if (entry.Info is not null)
            parts.Add(entry.Info.TrimEnd('.') + ".");
        if (entry.NeedsOriginal)
            parts.Add("It needs files from the original game to play.");
        if (entry.Notes is not null)
            parts.Add(entry.Notes);
        return parts.Count > 0 ? string.Join(" ", parts) : null;
    }

    /// <summary>Writes the remake to the list and makes sure the library has a game for it.</summary>
    private void Register(InstalledRemake remake, string? description)
    {
        Save(list =>
        {
            list.RemoveAll(r => r.Id == remake.Id);
            list.Add(remake);
            return list;
        });
        if (db.GetGamesBySerial(PlatformId).ContainsKey(remake.Id))
            return;
        db.AddGames([(new GameRecord
        {
            IsModern = true,
            PlatformId = PlatformId,
            Title = remake.Title,
            SortTitle = GameName.MakeSortTitle(remake.Title),
            Serial = remake.Id,
            Description = description,
        }, [])]);
    }

    /// <summary>Takes a remake out of the library. Files Retro Mania installed are deleted; a program the user pointed at stays.</summary>
    public void Uninstall(string id)
    {
        var remake = List().FirstOrDefault(r => r.Id == id);
        if (remake is null)
            return;
        var home = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
        if (!remake.External && Path.GetFullPath(remake.Folder).StartsWith(home, StringComparison.OrdinalIgnoreCase) && Directory.Exists(remake.Folder))
        {
            try
            {
                Directory.Delete(remake.Folder, true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new RemakeException($"{remake.Title} couldn't be removed. Close the game if it is running, then try again.", e);
            }
        }
        Save(list =>
        {
            list.RemoveAll(r => r.Id == id);
            return list;
        });
        if (db.GetGamesBySerial(PlatformId).TryGetValue(id, out var game))
            db.DeleteGames([game.Id]);
    }

    private static void TryDelete(string file)
    {
        try
        {
            if (File.Exists(file))
                File.Delete(file);
        }
        catch (IOException)
        {
        }
    }
}
