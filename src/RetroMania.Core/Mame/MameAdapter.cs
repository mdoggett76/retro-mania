using System.Diagnostics;
using System.Globalization;
using RetroMania.Core.Emulators;

namespace RetroMania.Core.Mame;

/// <summary>
/// Standalone MAME. Runs from its own folder so its artwork, samples, cfg and sta folders work as
/// the user set them up. Retro Mania passes ROM folders, the look and rotation for each launch
/// only; it never writes mame.ini.
/// </summary>
public sealed class MameAdapter(string installFolder)
{
    public const string Name = "MAME";
    public const string ExeName = "mame.exe";

    private string? _version;

    public string InstallFolder => installFolder;
    public string Executable => Path.Combine(installFolder, ExeName);
    public bool IsInstalled => File.Exists(Executable);

    /// <summary>ROM folders to search besides MAME's own, such as a drive of sets.</summary>
    public IReadOnlyList<string> RomFolders { get; init; } = [];

    /// <summary>Save a state on exit and restore it next time, for games whose driver supports it.</summary>
    public bool AutoSaveAndResume { get; init; }

    public static string? Detect() => EmulatorDetection.Find(ExeName, ["MAME", "mame64", "mame"]);

    /// <summary>The MAME version, such as 0.289, from <c>mame -version</c>.</summary>
    public string? Version => _version ??= ReadVersion();

    private string? ReadVersion()
    {
        if (!IsInstalled)
            return null;
        try
        {
            var psi = new ProcessStartInfo(Executable, "-version")
            {
                WorkingDirectory = installFolder,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var p = Process.Start(psi);
            if (p is null)
                return null;
            var text = p.StandardOutput.ReadToEnd();
            p.WaitForExit(10_000);
            // "0.289 (mame0289)"
            var first = text.Trim().Split(' ')[0];
            return first.StartsWith("0.", StringComparison.Ordinal) ? first : null;
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Version as a number for comparing, such as 289 for 0.289.</summary>
    public static int VersionNumber(string? version) =>
        version is not null && int.TryParse(version.Replace("0.", "", StringComparison.Ordinal).Replace("mame0", "", StringComparison.Ordinal).TrimEnd('b'),
            NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0;

    /// <summary>MAME's own roms folder plus the extra folders, in that order.</summary>
    public IReadOnlyList<string> AllRomFolders =>
        [Path.Combine(installFolder, "roms"), .. RomFolders.Where(f => !string.Equals(f, Path.Combine(installFolder, "roms"), StringComparison.OrdinalIgnoreCase))];

    public string StatesFolder => Path.Combine(installFolder, "sta");

    /// <param name="setFolder">The folder the set was found in on this launch, in case its drive letter changed.</param>
    /// <param name="screen">The monitor to play on, such as \\.\DISPLAY1: the one Retro Mania is on.</param>
    public LaunchPlan Plan(string setName, string? setFolder, DisplaySettings display, int? stateSlot, string? screen = null)
    {
        if (!IsInstalled)
            throw new LaunchException($"MAME was not found at {installFolder}. Set its folder in Settings → Emulators.");
        // MAME is a console program: without CreateNoWindow a terminal window opens behind the game.
        var psi = new ProcessStartInfo(Executable) { WorkingDirectory = installFolder, UseShellExecute = false, CreateNoWindow = true };
        psi.ArgumentList.Add(setName);
        psi.ArgumentList.Add("-rompath");
        var folders = AllRomFolders.ToList();
        if (setFolder is not null && !folders.Contains(setFolder, StringComparer.OrdinalIgnoreCase))
            folders.Insert(1, setFolder);
        psi.ArgumentList.Add(string.Join(';', folders));
        psi.ArgumentList.Add("-skip_gameinfo");
        psi.ArgumentList.Add("-nowindow");
        if (screen is not null)
        {
            psi.ArgumentList.Add("-screen");
            psi.ArgumentList.Add(screen);
        }
        foreach (var arg in display.MameArgs())
            psi.ArgumentList.Add(arg);
        if (stateSlot is { } slot)
        {
            psi.ArgumentList.Add("-state");
            psi.ArgumentList.Add(slot.ToString(CultureInfo.InvariantCulture));
        }
        // Saves on exit; it also loads the automatic save when one is there, which is how that save is carried on from.
        else if (AutoSaveAndResume)
        {
            psi.ArgumentList.Add("-autosave");
        }
        return new LaunchPlan(Name, psi, StatesFolder, setName);
    }

    /// <summary>
    /// MAME's states for a set: sta\set\1.sta for the slot saved with Shift+F7 then 1, and
    /// sta\set\auto.sta for the one written on exit.
    /// </summary>
    public static IReadOnlyList<SaveState> ListStates(string statesFolder, string setName)
    {
        var folder = Path.Combine(statesFolder, setName);
        if (!Directory.Exists(folder))
            return [];
        var states = new List<SaveState>();
        foreach (var file in Directory.EnumerateFiles(folder, "*.sta"))
        {
            var stem = Path.GetFileNameWithoutExtension(file);
            int slot;
            if (stem.Equals("auto", StringComparison.OrdinalIgnoreCase))
                slot = -1;
            else if (!int.TryParse(stem, NumberStyles.None, CultureInfo.InvariantCulture, out slot))
                continue;
            states.Add(new SaveState(slot, file, File.GetLastWriteTime(file), null));
        }
        return [.. states.OrderByDescending(s => s.SavedAt)];
    }

    /// <summary>Runs <c>mame -listxml</c> and streams the machines it describes.</summary>
    public async Task<List<MameMachine>> ListMachinesAsync(IReadOnlyDictionary<string, string>? catver, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(Executable, "-listxml")
        {
            WorkingDirectory = installFolder,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using var p = Process.Start(psi) ?? throw new LaunchException("MAME did not start.");
        _ = p.StandardError.ReadToEndAsync(ct);
        var list = await Task.Run(() =>
        {
            var result = new List<MameMachine>(50_000);
            foreach (var m in MameXml.Read(p.StandardOutput.BaseStream))
            {
                ct.ThrowIfCancellationRequested();
                if (catver is not null && catver.TryGetValue(m.Name, out var cat))
                    m.Category = cat;
                // The CRCs are only needed to check sets; keeping 47,000 machines' worth is fine (about 150 MB while importing).
                result.Add(m);
            }
            return result;
        }, ct).ConfigureAwait(false);
        await p.WaitForExitAsync(ct).ConfigureAwait(false);
        if (list.Count == 0)
            throw new LaunchException("MAME didn't list any machines. Check that its folder is complete.");
        return list;
    }
}
