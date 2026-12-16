using System.Diagnostics;
using System.Globalization;
using System.Text;
using RetroMania.Core.Platforms;

namespace RetroMania.Core.Emulators;

/// <summary>
/// Standalone Dolphin for GameCube and Wii: Dolphin.exe -b -e "game". Batch mode (-b) means Dolphin
/// exits when the game stops. Fullscreen and no stop prompt are passed with -C for this launch only,
/// so the user's Dolphin settings are never changed.
/// </summary>
public sealed class DolphinAdapter(string installFolder, string workFolder)
{
    public const string Name = "Dolphin";
    public const string ExeName = "Dolphin.exe";

    public string InstallFolder => installFolder;
    public string Executable => Path.Combine(installFolder, ExeName);
    public bool IsInstalled => File.Exists(Executable);

    public static string? Detect() => EmulatorDetection.Find(ExeName, ["Dolphin", "Dolphin-x64", "Dolphin Emulator"]);

    /// <summary>
    /// Dolphin's user folder: beside the exe for portable installs (portable.txt), otherwise
    /// %APPDATA%\Dolphin Emulator, or Documents\Dolphin Emulator on older setups.
    /// </summary>
    public string UserFolder
    {
        get
        {
            if (File.Exists(Path.Combine(installFolder, "portable.txt")))
                return Path.Combine(installFolder, "User");
            var docs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Dolphin Emulator");
            return Directory.Exists(docs)
                ? docs
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Dolphin Emulator");
        }
    }

    public string StatesFolder => Path.Combine(UserFolder, "StateSaves");

    public LaunchPlan Plan(IReadOnlyList<string> contentPaths, string stem, string? stateFile)
    {
        if (!IsInstalled)
            throw new LaunchException($"Dolphin was not found at {installFolder}. Set its folder in Settings → Emulators.");

        string content;
        if (contentPaths.Count > 1)
        {
            // Two-disc games: Dolphin changes discs through an m3u playlist.
            Directory.CreateDirectory(workFolder);
            content = Path.Combine(workFolder, stem + ".m3u");
            File.WriteAllLines(content, contentPaths, new UTF8Encoding(false));
        }
        else
        {
            content = contentPaths[0];
        }

        var psi = new ProcessStartInfo(Executable) { WorkingDirectory = installFolder, UseShellExecute = false };
        psi.ArgumentList.Add("-b");
        psi.ArgumentList.Add("-C");
        psi.ArgumentList.Add("Dolphin.Display.Fullscreen=True");
        psi.ArgumentList.Add("-C");
        psi.ArgumentList.Add("Dolphin.Interface.ConfirmStop=False");
        if (stateFile is not null)
        {
            psi.ArgumentList.Add("-s");
            psi.ArgumentList.Add(stateFile);
        }
        psi.ArgumentList.Add("-e");
        psi.ArgumentList.Add(content);
        return new LaunchPlan(Name, psi, StatesFolder, null);
    }

    /// <summary>
    /// The six-character game ID (for example GTEE01) that names Dolphin's save states. Plain disc
    /// images carry it in their first six bytes; compressed formats are read with DolphinTool.
    /// </summary>
    public string? GameId(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        try
        {
            if (ext is ".iso" or ".gcm")
            {
                Span<byte> head = stackalloc byte[6];
                using var fs = File.OpenRead(path);
                if (fs.Read(head) == 6 && IsGameId(head))
                    return Encoding.ASCII.GetString(head);
                return null;
            }
            var tool = Path.Combine(installFolder, "DolphinTool.exe");
            if (!File.Exists(tool))
                return null;
            var psi = new ProcessStartInfo(tool) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            psi.ArgumentList.Add("header");
            psi.ArgumentList.Add("-i");
            psi.ArgumentList.Add(path);
            using var p = Process.Start(psi);
            if (p is null)
                return null;
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(10_000);
            foreach (var line in output.Split('\n'))
            {
                if (line.StartsWith("Game ID:", StringComparison.Ordinal))
                    return line["Game ID:".Length..].Trim() is { Length: 6 } id ? id : null;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
        }
        return null;
    }

    private static bool IsGameId(ReadOnlySpan<byte> id)
    {
        foreach (var b in id)
        {
            if (!(b is >= (byte)'A' and <= (byte)'Z' || b is >= (byte)'0' and <= (byte)'9'))
                return false;
        }
        return true;
    }

    /// <summary>Dolphin's save states for a game: StateSaves\GTEE01.s01 to .s10.</summary>
    public static IReadOnlyList<SaveState> ListStates(string folder, string? gameId)
    {
        if (gameId is null || !Directory.Exists(folder))
            return [];
        var states = new List<SaveState>();
        foreach (var file in Directory.EnumerateFiles(folder, gameId + ".s*"))
        {
            var ext = Path.GetExtension(file);
            if (ext.Length == 4 && int.TryParse(ext.AsSpan(2), NumberStyles.None, CultureInfo.InvariantCulture, out var slot))
                states.Add(new SaveState(slot, file, File.GetLastWriteTime(file), null));
        }
        return states.OrderByDescending(s => s.SavedAt).ToList();
    }
}
