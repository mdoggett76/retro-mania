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
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    });

    public static bool CanInstall(EmulatorKind kind) => kind is EmulatorKind.RetroArch or EmulatorKind.Dolphin or EmulatorKind.Pcsx2;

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
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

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
        await Task.Run(() => Extract7z(archive, target), ct);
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

    /// <summary>Unpacks a 7z, dropping a single top-level folder (RetroArch-Win64\, Dolphin-x64\, …).</summary>
    public static void Extract7z(string archive, string target)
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
