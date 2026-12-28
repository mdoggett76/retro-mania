using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using RetroMania.Core.Lists;
using RetroMania.Core.Themes;

namespace RetroMania.Core.Ai;

/// <summary>
/// Ollama kept inside Retro Mania's own folder: downloaded from Ollama's releases as its portable build,
/// unpacked, and started and stopped by Retro Mania. Its models are kept in the same folder, so everything
/// the AI takes up is in one place and nothing is installed into Windows. An Ollama the user installed
/// themselves is used as it is whenever it is running.
/// </summary>
public sealed class OllamaLocal(HttpClient http, string folder, string downloadsFolder, string baseUrl = "http://localhost:11434") : IDisposable
{
    /// <summary>
    /// Said when a model gave no answer in the time allowed. On a PC that normally answers in seconds the usual
    /// cause is another program (a 3D render, a game) keeping the graphics card busy.
    /// </summary>
    public const string TooSlow = "Ollama took too long to answer. Another program may be using the graphics card: try again when it has finished, or pick a smaller model in Settings > AI Engine.";

    /// <summary>Ollama's portable build for 64-bit Windows, in each release.</summary>
    public const string Asset = "ollama-windows-amd64.zip";

    /// <summary>Roughly what the program is to download and what it takes up unpacked, for telling the user before they start.</summary>
    public const string DownloadSize = "about 1.8 GB";
    public const string InstalledSize = "about 3.6 GB";

    private Process? _started;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public string Folder => folder;

    public string ExePath => Path.Combine(folder, "ollama.exe");

    /// <summary>Where the copy Retro Mania runs keeps its models.</summary>
    public string ModelsFolder => Path.Combine(folder, "models");

    /// <summary>True when Retro Mania has its own copy.</summary>
    public bool IsInstalled => File.Exists(ExePath);

    /// <summary>The space Retro Mania's copy and its models take up.</summary>
    public long UsedBytes()
    {
        try
        {
            return Directory.Exists(folder)
                ? new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length)
                : 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    /// <summary>True when an Ollama answers on this PC, whoever started it.</summary>
    public async Task<bool> IsRunningAsync(CancellationToken ct)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            using var response = await http.GetAsync(baseUrl.TrimEnd('/') + "/api/version", timeout.Token).ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch (Exception e) when (e is HttpRequestException || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            return false;
        }
    }

    /// <summary>
    /// Makes sure an Ollama is answering: one already running is left alone, otherwise Retro Mania's own
    /// copy is started. False when there is none to start, or it didn't come up.
    /// </summary>
    public async Task<bool> EnsureRunningAsync(CancellationToken ct)
    {
        if (await IsRunningAsync(ct).ConfigureAwait(false))
            return true;
        if (!IsInstalled)
            return false;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (await IsRunningAsync(ct).ConfigureAwait(false))
                return true;
            if (_started is null or { HasExited: true })
            {
                Directory.CreateDirectory(ModelsFolder);
                var start = new ProcessStartInfo(ExePath, "serve")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = folder,
                };
                start.Environment["OLLAMA_MODELS"] = ModelsFolder;
                try
                {
                    _started = Process.Start(start);
                }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
                {
                    return false;
                }
            }
            // It takes a moment to open its port.
            for (var i = 0; i < 40; i++)
            {
                if (await IsRunningAsync(ct).ConfigureAwait(false))
                    return true;
                if (_started is null or { HasExited: true })
                    return false;
                await Task.Delay(500, ct).ConfigureAwait(false);
            }
            return false;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Where the newest release's Windows build is, with its version and size.</summary>
    public async Task<(string Url, string Version, long Size)> FindLatestAsync(CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(await http.GetStringAsync("https://api.github.com/repos/ollama/ollama/releases/latest", ct).ConfigureAwait(false));
        return ParseRelease(doc.RootElement) ?? throw new ListWriterException("Ollama's latest release has no Windows download. Use Get Ollama to install it yourself.");
    }

    internal static (string Url, string Version, long Size)? ParseRelease(JsonElement release)
    {
        if (release.ValueKind != JsonValueKind.Object || !release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            return null;
        var version = release.TryGetProperty("tag_name", out var tag) ? (tag.GetString() ?? "").TrimStart('v') : "";
        foreach (var asset in assets.EnumerateArray())
        {
            if (asset.TryGetProperty("name", out var name) && name.GetString() == Asset
                && asset.TryGetProperty("browser_download_url", out var url) && url.GetString() is { } address
                // Only Ollama's own releases on GitHub are ever downloaded and run.
                && address.StartsWith("https://github.com/ollama/ollama/releases/download/", StringComparison.Ordinal))
                return (address, version, asset.TryGetProperty("size", out var size) && size.TryGetInt64(out var bytes) ? bytes : 0);
        }
        return null;
    }

    /// <summary>Downloads Ollama into Retro Mania's folder and starts it. Reports a stage and how far along it is (0 to 1).</summary>
    public async Task<string> InstallAsync(IProgress<(string Status, double Fraction)> progress, CancellationToken ct)
    {
        progress.Report(("Finding the newest Ollama…", 0));
        string url, version;
        try
        {
            (url, version, _) = await FindLatestAsync(ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException)
        {
            throw new ListWriterException("Couldn't reach Ollama's download page. Check your connection and try again.", e);
        }
        Directory.CreateDirectory(downloadsFolder);
        var zip = Path.Combine(downloadsFolder, Asset);
        try
        {
            using (var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                var total = response.Content.Headers.ContentLength ?? 0;
                await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var file = File.Create(zip + ".part");
                var buffer = new byte[1 << 17];
                long read = 0, reported = 0;
                int n;
                while ((n = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    await file.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
                    read += n;
                    if (read - reported > 4 << 20)
                    {
                        reported = read;
                        progress.Report(total > 0
                            ? ($"Downloading Ollama {version}: {read / 1048576.0:N0} of {total / 1048576.0:N0} MB", 0.85 * read / total)
                            : ($"Downloading Ollama {version}: {read / 1048576.0:N0} MB", 0.4));
                    }
                }
            }
            File.Move(zip + ".part", zip, overwrite: true);
            progress.Report(("Unpacking Ollama…", 0.88));
            // Ours must not be running while its files are replaced.
            Stop();
            await Task.Run(() =>
            {
                Directory.CreateDirectory(folder);
                ZipFile.ExtractToDirectory(zip, folder, overwriteFiles: true);
            }, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException e)
        {
            throw new ListWriterException("The download of Ollama stopped: " + e.Message, e);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            throw new ListWriterException("Ollama couldn't be unpacked: " + e.Message, e);
        }
        finally
        {
            foreach (var leftover in new[] { zip, zip + ".part" })
            {
                try
                {
                    File.Delete(leftover);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
        if (!IsInstalled)
            throw new ListWriterException("Ollama's download didn't hold the program. Use Get Ollama to install it yourself.");
        progress.Report(("Starting Ollama…", 0.97));
        if (!await EnsureRunningAsync(ct).ConfigureAwait(false))
            throw new ListWriterException("Ollama was installed but didn't start. Press Check again.");
        return version;
    }

    /// <summary>Stops the copy Retro Mania started, and only that one.</summary>
    public void Stop()
    {
        try
        {
            if (_started is { HasExited: false })
                _started.Kill(entireProcessTree: true);
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
        }
        _started?.Dispose();
        _started = null;
    }

    public void Dispose() => Stop();
}

/// <summary>A list writer that first makes sure its engine is running.</summary>
public sealed class StartedListWriter(IListWriter inner, Func<CancellationToken, Task> start) : IListWriter
{
    public string Name => inner.Name;

    public async Task<GameListRules> WriteAsync(string prompt, ListContext context, CancellationToken ct)
    {
        await start(ct).ConfigureAwait(false);
        return await inner.WriteAsync(prompt, context, ct).ConfigureAwait(false);
    }
}

/// <summary>A theme designer that first makes sure its engine is running.</summary>
public sealed class StartedThemeDesigner(IThemeDesigner inner, Func<CancellationToken, Task> start) : IThemeDesigner
{
    public string Name => inner.Name;

    public async Task<ThemeDesign> DesignAsync(string request, Theme theme, bool bigScreen, IReadOnlyList<DesignTurn> earlier, CancellationToken ct)
    {
        await start(ct).ConfigureAwait(false);
        return await inner.DesignAsync(request, theme, bigScreen, earlier, ct).ConfigureAwait(false);
    }
}
