using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using RetroMania.Core.Platforms;
using SharpCompress.Archives.SevenZip;
using SharpCompress.Common;
using SharpCompress.Readers;

namespace RetroMania.Core.Emulators;

public sealed record InstallProgress(string Stage, double Fraction);

public sealed record InstallResult(string Folder, string Version);

/// <summary>
/// Downloads an emulator from its official source and unpacks it into Retro Mania's emulators folder,
/// as a portable install so its settings stay beside it:
/// RetroArch from buildbot.libretro.com, Dolphin from dl.dolphin-emu.org, PCSX2 from its GitHub releases.
/// Nothing is installed system-wide and no admin rights are needed.
/// </summary>
public sealed partial class EmulatorInstaller(HttpClient http, string emulatorsFolder, string downloadsFolder)
{
    public string FolderFor(EmulatorKind kind) => Path.Combine(emulatorsFolder, kind switch
    {
        EmulatorKind.RetroArch => "RetroArch",
        EmulatorKind.Dolphin => "Dolphin",
        EmulatorKind.Pcsx2 => "PCSX2",
        EmulatorKind.Mame => "MAME",
        _ => StandaloneEmulators.For(kind)?.Folder ?? throw new ArgumentOutOfRangeException(nameof(kind)),
    });

    public static bool CanInstall(EmulatorKind kind) =>
        kind is EmulatorKind.RetroArch or EmulatorKind.Dolphin or EmulatorKind.Pcsx2 or EmulatorKind.Mame || StandaloneEmulators.Is(kind);

    /// <summary>Where the newest stable build is, and its version.</summary>
    public async Task<(string Url, string Version)> FindLatestAsync(EmulatorKind kind, CancellationToken ct)
    {
        switch (kind)
        {
            case EmulatorKind.RetroArch:
                {
                    var tag = await LatestGitHubTagAsync("libretro/RetroArch", ct);
                    var v = tag.TrimStart('v');
                    return ($"https://buildbot.libretro.com/stable/{v}/windows/x86_64/RetroArch.7z", v);
                }
            case EmulatorKind.Dolphin:
                {
                    // Dolphin's site is behind a bot check, so the newest release number comes from the
                    // project's GitHub tags (2609, 2609a, 2609b...) and the file from its download server.
                    using var doc = JsonDocument.Parse(await http.GetStringAsync("https://api.github.com/repos/dolphin-emu/dolphin/tags?per_page=40", ct));
                    var versions = doc.RootElement.EnumerateArray()
                        .Select(t => t.GetProperty("name").GetString() ?? "")
                        .Where(n => DolphinRelease().IsMatch(n))
                        .OrderByDescending(n => n, StringComparer.Ordinal)
                        .ToList();
                    foreach (var v in versions)
                    {
                        var url = $"https://dl.dolphin-emu.org/releases/{v}/dolphin-{v}-x64.7z";
                        using var head = new HttpRequestMessage(HttpMethod.Head, url);
                        using var res = await http.SendAsync(head, ct);
                        if (res.IsSuccessStatusCode)
                            return (url, v);
                    }
                    throw new InstallException("Couldn't find a Dolphin release to download.");
                }
            case EmulatorKind.Pcsx2:
                {
                    using var doc = JsonDocument.Parse(await http.GetStringAsync("https://api.github.com/repos/PCSX2/pcsx2/releases/latest", ct));
                    var tag = doc.RootElement.GetProperty("tag_name").GetString() ?? "";
                    foreach (var asset in doc.RootElement.GetProperty("assets").EnumerateArray())
                    {
                        var name = asset.GetProperty("name").GetString() ?? "";
                        if (name.EndsWith("windows-x64-Qt.7z", StringComparison.OrdinalIgnoreCase))
                            return (asset.GetProperty("browser_download_url").GetString()!, tag.TrimStart('v'));
                    }
                    throw new InstallException("PCSX2's latest release has no Windows download.");
                }
            case EmulatorKind.Mame:
                {
                    // mamedev publishes each release as a self-extracting 7z: mame0289b_x64.exe.
                    using var doc = JsonDocument.Parse(await http.GetStringAsync("https://api.github.com/repos/mamedev/mame/releases/latest", ct));
                    var tag = doc.RootElement.GetProperty("tag_name").GetString() ?? "";
                    foreach (var asset in doc.RootElement.GetProperty("assets").EnumerateArray())
                    {
                        var name = asset.GetProperty("name").GetString() ?? "";
                        if (name.EndsWith("_x64.exe", StringComparison.OrdinalIgnoreCase))
                            return (asset.GetProperty("browser_download_url").GetString()!, MameVersion(tag));
                    }
                    throw new InstallException("MAME's latest release has no Windows download.");
                }
            case var k when StandaloneEmulators.For(k) is { } spec:
                {
                    using var doc = JsonDocument.Parse(await http.GetStringAsync($"https://api.github.com/repos/{spec.Repository}/releases/latest", ct));
                    var tag = doc.RootElement.GetProperty("tag_name").GetString() ?? "";
                    var assets = doc.RootElement.GetProperty("assets").EnumerateArray()
                        .ToDictionary(a => a.GetProperty("name").GetString() ?? "", a => a.GetProperty("browser_download_url").GetString() ?? "");
                    if (spec.PickAsset(assets.Keys) is not { } name)
                        throw new InstallException($"{spec.Name}'s latest release has no Windows download.");
                    // Vita3K has one rolling release, so its build number in the notes is its version.
                    var notes = doc.RootElement.TryGetProperty("body", out var body) ? body.GetString() : null;
                    return (assets[name], k == EmulatorKind.Vita3K ? Vita3K.BuildOf(notes) ?? tag : StandaloneVersion(k, tag, name));
                }
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    /// <summary>RPCS3 tags its builds with a commit, so its version is read from the file name: "rpcs3-v0.0.44-20783-…" → "0.0.44-20783".</summary>
    public static string StandaloneVersion(EmulatorKind kind, string tag, string asset) =>
        kind == EmulatorKind.Rpcs3 && Rpcs3Build().Match(asset) is { Success: true } m ? m.Groups[1].Value : tag.TrimStart('v');

    [GeneratedRegex(@"^rpcs3-v([\d.]+-\d+)")]
    private static partial Regex Rpcs3Build();

    /// <summary>"mame0289" → "0.289".</summary>
    public static string MameVersion(string tag) =>
        tag.StartsWith("mame0", StringComparison.OrdinalIgnoreCase) && tag.Length > 5 ? "0." + tag[5..] : tag;

    [GeneratedRegex(@"^\d{4}[a-z]?$")]
    private static partial Regex DolphinRelease();

    private async Task<string> LatestGitHubTagAsync(string repo, CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(await http.GetStringAsync($"https://api.github.com/repos/{repo}/releases/latest", ct));
        return doc.RootElement.GetProperty("tag_name").GetString() ?? throw new InstallException($"No release found for {repo}.");
    }

    public async Task<InstallResult> InstallAsync(EmulatorKind kind, IProgress<InstallProgress>? progress = null, CancellationToken ct = default)
    {
        var name = GameLauncher.DisplayName(kind);
        progress?.Report(new InstallProgress($"Finding the latest {name}…", 0));
        var (url, version) = await FindLatestAsync(kind, ct);

        Directory.CreateDirectory(downloadsFolder);
        var archive = Path.Combine(downloadsFolder, Path.GetFileName(new Uri(url).LocalPath));
        await DownloadAsync(url, archive, $"Downloading {name} {version}", progress, ct);

        progress?.Report(new InstallProgress($"Unpacking {name}…", 0.95));
        var target = FolderFor(kind);
        await Task.Run(() =>
        {
            if (archive.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                // A self-extracting archive: unpack the 7z inside it rather than running it.
                var inner = UnwrapSelfExtractor(archive);
                try
                {
                    Extract7z(inner, target);
                }
                finally
                {
                    File.Delete(inner);
                }
            }
            else if (archive.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                ExtractZip(archive, target);
            }
            else
            {
                Extract7z(archive, target);
            }
        }, ct);
        File.Delete(archive);

        // Portable mode keeps each emulator's settings, saves and states beside it.
        switch (kind)
        {
            case EmulatorKind.Dolphin:
                File.WriteAllText(Path.Combine(target, "portable.txt"), "");
                break;
            case EmulatorKind.Pcsx2:
                File.WriteAllText(Path.Combine(target, "portable.ini"), "");
                break;
            case var k when StandaloneEmulators.For(k) is { PortableMarker: { } marker }:
                var at = Path.Combine(target, marker.TrimEnd('/'));
                if (marker.EndsWith('/'))
                    Directory.CreateDirectory(at);
                else if (!File.Exists(at))
                    File.WriteAllText(at, "");
                break;
        }
        progress?.Report(new InstallProgress($"{name} {version} installed.", 1));
        return new InstallResult(target, version);
    }

    /// <summary>Downloads RetroArch cores (from the libretro buildbot) into an install's cores folder.</summary>
    public async Task<IReadOnlyList<string>> InstallCoresAsync(string retroArchFolder, IEnumerable<string> cores, IProgress<InstallProgress>? progress = null, CancellationToken ct = default)
    {
        var list = cores.Distinct().ToList();
        var done = new List<string>();
        var coresFolder = Path.Combine(retroArchFolder, "cores");
        Directory.CreateDirectory(coresFolder);
        Directory.CreateDirectory(downloadsFolder);
        for (var i = 0; i < list.Count; i++)
        {
            var core = list[i];
            progress?.Report(new InstallProgress($"Downloading the {core} core ({i + 1} of {list.Count})…", (double)i / list.Count));
            var zip = Path.Combine(downloadsFolder, core + "_libretro.dll.zip");
            try
            {
                await DownloadAsync($"https://buildbot.libretro.com/nightly/windows/x86_64/latest/{core}_libretro.dll.zip", zip, null, null, ct);
                System.IO.Compression.ZipFile.ExtractToDirectory(zip, coresFolder, overwriteFiles: true);
                done.Add(core);
                await InstallSupportPackAsync(retroArchFolder, core, ct);
            }
            catch (HttpRequestException)
            {
                // That core isn't built for Windows any more: the next one in the list is tried by the caller.
            }
            finally
            {
                if (File.Exists(zip))
                    File.Delete(zip);
            }
        }
        progress?.Report(new InstallProgress($"{done.Count} cores installed.", 1));
        return done;
    }

    /// <summary>
    /// The support files a few cores can't run without, from the same libretro buildbot RetroArch's own
    /// "Core System Files Downloader" uses: PPSSPP's fonts and the MSX machine definitions. Not BIOS files.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> SupportPacks = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["ppsspp"] = "PPSSPP.zip",
        ["bluemsx"] = "blueMSX.zip",
    };

    /// <summary>Unpacks a core's support files into RetroArch's system folder. A failure leaves the core installed.</summary>
    private async Task InstallSupportPackAsync(string retroArchFolder, string core, CancellationToken ct)
    {
        if (!SupportPacks.TryGetValue(core, out var pack))
            return;
        var zip = Path.Combine(downloadsFolder, pack);
        try
        {
            await DownloadAsync("https://buildbot.libretro.com/assets/system/" + Uri.EscapeDataString(pack), zip, null, null, ct);
            var system = Path.Combine(retroArchFolder, "system");
            Directory.CreateDirectory(system);
            System.IO.Compression.ZipFile.ExtractToDirectory(zip, system, overwriteFiles: true);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            // The core is still there; RetroArch's own Online Updater can fetch the files later.
        }
        finally
        {
            if (File.Exists(zip))
                File.Delete(zip);
        }
    }

    private async Task DownloadAsync(string url, string path, string? stage, IProgress<InstallProgress>? progress, CancellationToken ct)
    {
        using var res = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!res.IsSuccessStatusCode)
            throw new HttpRequestException($"{url} returned {(int)res.StatusCode}.", null, res.StatusCode);
        var total = res.Content.Headers.ContentLength;
        var tmp = path + ".part";
        await using (var source = await res.Content.ReadAsStreamAsync(ct))
        await using (var file = File.Create(tmp))
        {
            var buffer = new byte[81920];
            long read = 0;
            int n;
            var lastReport = 0L;
            while ((n = await source.ReadAsync(buffer, ct)) > 0)
            {
                await file.WriteAsync(buffer.AsMemory(0, n), ct);
                read += n;
                if (stage is not null && read - lastReport > 512 * 1024)
                {
                    lastReport = read;
                    var mb = read / 1048576.0;
                    progress?.Report(total is > 0
                        ? new InstallProgress($"{stage}… {mb:0} of {total.Value / 1048576.0:0} MB", 0.9 * read / total.Value)
                        : new InstallProgress($"{stage}… {mb:0} MB", 0.5));
                }
            }
        }
        File.Move(tmp, path, overwrite: true);
    }

    private static readonly byte[] SevenZipSignature = [(byte)'7', (byte)'z', 0xBC, 0xAF, 0x27, 0x1C];

    /// <summary>Copies the 7z archive out of a 7-Zip self-extracting exe into a .7z file beside it.</summary>
    public static string UnwrapSelfExtractor(string exe)
    {
        var output = Path.ChangeExtension(exe, ".7z");
        using var input = File.OpenRead(exe);
        // The archive starts after the extractor stub, on a 512-byte boundary in mamedev's builds,
        // but search every byte in the first 4 MB to be safe.
        var head = new byte[Math.Min(input.Length, 4 * 1024 * 1024)];
        input.ReadExactly(head);
        var at = -1;
        for (var i = 1; i + SevenZipSignature.Length <= head.Length; i++)
        {
            if (head.AsSpan(i, SevenZipSignature.Length).SequenceEqual(SevenZipSignature) && head[i + 6] == 0)
            {
                at = i;
                break;
            }
        }
        if (at < 0)
            throw new InstallException($"{Path.GetFileName(exe)} isn't a 7-Zip self-extracting archive.");
        input.Position = at;
        using (var file = File.Create(output))
            input.CopyTo(file);
        return output;
    }

    /// <summary>Unpacks a 7z, dropping a single top-level folder (RetroArch-Win64\, Dolphin-x64\, …).</summary>
    /// <summary>Unpacks a zip into <paramref name="target"/>, leaving out a single folder that wraps everything.</summary>
    public static void ExtractZip(string archive, string target)
    {
        using var zip = System.IO.Compression.ZipFile.OpenRead(archive);
        var files = zip.Entries.Select(e => (Entry: e, Key: e.FullName.Replace('\\', '/'))).Where(x => !x.Key.EndsWith('/')).ToList();
        var first = files.Select(x => x.Key.Split('/')[0]).Distinct().ToList();
        var strip = first.Count == 1 && files.All(x => x.Key.Contains('/')) ? first[0] + "/" : "";

        Directory.CreateDirectory(target);
        var root = Path.GetFullPath(target) + Path.DirectorySeparatorChar;
        foreach (var (entry, key) in files)
        {
            var dest = Path.GetFullPath(Path.Combine(target, key[strip.Length..]));
            if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                continue; // never write outside the target folder
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            System.IO.Compression.ZipFileExtensions.ExtractToFile(entry, dest, overwrite: true);
        }
    }

    /// <summary>
    /// Unpacks a .7z into a folder, dropping a single wrapping folder. Windows' own tar does the work, since it takes
    /// seconds where the managed reader takes hours on an archive of many small files; the managed reader is the fallback.
    /// </summary>
    public static void Extract7z(string archive, string target)
    {
        if (!ExtractWithTar(archive, target))
            Extract7zManaged(archive, target);
    }

    /// <summary>False when Windows has no tar, or tar could not read the archive; the target is then left as it was.</summary>
    public static bool ExtractWithTar(string archive, string target)
    {
        var tar = Path.Combine(Environment.SystemDirectory, "tar.exe");
        if (!File.Exists(tar))
            return false;
        var staging = Path.GetFullPath(target).TrimEnd(Path.DirectorySeparatorChar) + ".unpacking";
        try
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
            Directory.CreateDirectory(staging);
            var start = new System.Diagnostics.ProcessStartInfo(tar)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
            };
            foreach (var a in new[] { "-xf", archive, "-C", staging })
                start.ArgumentList.Add(a);
            using var process = System.Diagnostics.Process.Start(start);
            if (process is null)
                return false;
            process.StandardError.ReadToEnd();
            process.WaitForExit();
            if (process.ExitCode != 0)
                return false;

            // One wrapping folder and nothing else beside it is dropped, as the managed reader does.
            var from = staging;
            if (Directory.GetFiles(staging).Length == 0 && Directory.GetDirectories(staging) is [var only])
                from = only;
            if (!Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories).Any())
                return false;
            MoveInto(from, target);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
        finally
        {
            try
            {
                if (Directory.Exists(staging))
                    Directory.Delete(staging, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>Moves a folder's contents into another, replacing files already there and keeping the rest.</summary>
    private static void MoveInto(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var dir in Directory.GetDirectories(from))
        {
            var dest = Path.Combine(to, Path.GetFileName(dir));
            if (Directory.Exists(dest))
                MoveInto(dir, dest);
            else
                Directory.Move(dir, dest);
        }
        foreach (var file in Directory.GetFiles(from))
            File.Move(file, Path.Combine(to, Path.GetFileName(file)), overwrite: true);
    }

    public static void Extract7zManaged(string archive, string target)
    {
        using var sz = SevenZipArchive.Open(archive);
        var files = sz.Entries.Where(e => !e.IsDirectory && e.Key is not null).Select(e => e.Key!.Replace('\\', '/')).ToList();
        var first = files.Select(k => k.Split('/')[0]).Distinct().ToList();
        var strip = first.Count == 1 && files.All(k => k.Contains('/')) ? first[0] + "/" : "";

        Directory.CreateDirectory(target);
        var root = Path.GetFullPath(target) + Path.DirectorySeparatorChar;
        using var reader = sz.ExtractAllEntries();
        while (reader.MoveToNextEntry())
        {
            if (reader.Entry.IsDirectory || reader.Entry.Key is null)
                continue;
            var key = reader.Entry.Key.Replace('\\', '/');
            if (strip.Length > 0 && key.StartsWith(strip, StringComparison.Ordinal))
                key = key[strip.Length..];
            var dest = Path.GetFullPath(Path.Combine(target, key));
            if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                continue; // never write outside the target folder
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            using var output = File.Create(dest);
            reader.WriteEntryTo(output);
        }
    }
}

public sealed class InstallException(string message) : Exception(message);
