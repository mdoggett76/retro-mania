using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using RetroMania.Core.Platforms;

namespace RetroMania.Core.Emulators;

public sealed class RetroArchOptions
{
    /// <summary>Folder that holds retroarch.exe.</summary>
    public required string InstallFolder { get; init; }

    /// <summary>Retro Mania's own save-state folder; RetroArch is pointed here for every launch.</summary>
    public required string SaveStateFolder { get; init; }

    /// <summary>Folder for generated multi-disc playlists and per-launch config.</summary>
    public required string WorkFolder { get; init; }

    /// <summary>Save a state on exit and load it on the next launch.</summary>
    public bool AutoSaveAndResume { get; init; }
}

/// <summary>
/// Launches RetroArch with a chosen core: retroarch.exe -L cores\x_libretro.dll "rom".
/// Settings Retro Mania needs go in an --appendconfig file, so the user's retroarch.cfg is never changed.
/// </summary>
public sealed partial class RetroArchAdapter(RetroArchOptions options)
{
    public const string Name = "RetroArch";

    public string Executable => Path.Combine(options.InstallFolder, "retroarch.exe");
    public string CoresFolder => Path.Combine(options.InstallFolder, "cores");
    public string RdbFolder => Path.Combine(options.InstallFolder, "database", "rdb");
    public string SaveStatesFolder => options.SaveStateFolder;
    public string InstallFolder => options.InstallFolder;

    /// <summary>Common places RetroArch lives, newest first. Returns the folder holding retroarch.exe.</summary>
    public static string? Detect(IEnumerable<string>? extraCandidates = null)
    {
        var candidates = new List<string>(extraCandidates ?? []);
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
        {
            var r = drive.RootDirectory.FullName;
            candidates.Add(Path.Combine(r, "RetroArch-Win64"));
            candidates.Add(Path.Combine(r, "RetroArch"));
            candidates.Add(Path.Combine(r, "LaunchBox", "Emulators", "RetroArch"));
            candidates.Add(Path.Combine(r, "Emulators", "RetroArch"));
            candidates.Add(Path.Combine(r, "Program Files", "RetroArch"));
            candidates.Add(Path.Combine(r, "Program Files (x86)", "Steam", "steamapps", "common", "RetroArch"));
            candidates.Add(Path.Combine(r, "SteamLibrary", "steamapps", "common", "RetroArch"));
        }
        candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RetroArch"));
        return candidates.FirstOrDefault(c => File.Exists(Path.Combine(c, "retroarch.exe")));
    }

    public bool IsInstalled => File.Exists(Executable);

    public bool HasCore(string core) => File.Exists(CorePath(core));

    public string CorePath(string core) => Path.Combine(CoresFolder, core + "_libretro.dll");

    /// <summary>The first installed core from the platform's preference list (or the game's own choice).</summary>
    public string? ChooseCore(PlatformInfo platform, string? preferred = null)
    {
        if (preferred is not null && HasCore(preferred))
            return preferred;
        return platform.Cores.FirstOrDefault(HasCore);
    }

    [GeneratedRegex("^\\s*corename\\s*=\\s*\"(.*)\"\\s*$", RegexOptions.Multiline)]
    private static partial Regex CoreNameLine();

    /// <summary>The core's display name, which RetroArch uses as the save-state sub-folder.</summary>
    public string CoreDisplayName(string core)
    {
        var info = Path.Combine(options.InstallFolder, "info", core + "_libretro.info");
        try
        {
            if (File.Exists(info) && CoreNameLine().Match(File.ReadAllText(info)) is { Success: true } m)
                return m.Groups[1].Value;
        }
        catch (IOException)
        {
        }
        return core;
    }

    /// <summary>
    /// Builds the launch. <paramref name="contentPaths"/> holds one path, or several discs in order.
    /// <paramref name="stem"/> names the generated playlist so save states stay tied to the game.
    /// </summary>
    public LaunchPlan Plan(PlatformInfo platform, IReadOnlyList<string> contentPaths, string stem, string? preferredCore, int? stateSlot)
    {
        if (!IsInstalled)
            throw new LaunchException($"RetroArch was not found at {options.InstallFolder}. Set its folder in Settings.");
        var core = ChooseCore(platform, preferredCore)
            ?? throw new LaunchException($"No RetroArch core for {platform.Name} is installed. Install one of: {string.Join(", ", platform.Cores)}.");

        Directory.CreateDirectory(options.WorkFolder);
        Directory.CreateDirectory(options.SaveStateFolder);

        string content;
        if (contentPaths.Count > 1)
        {
            // Multi-disc: RetroArch swaps discs through an m3u playlist. Written fresh each launch so
            // a changed drive letter is always right.
            content = Path.Combine(options.WorkFolder, stem + ".m3u");
            File.WriteAllLines(content, contentPaths, new UTF8Encoding(false));
        }
        else
        {
            content = contentPaths[0];
        }

        var cfg = Path.Combine(options.WorkFolder, "retromania-append.cfg");
        var auto = options.AutoSaveAndResume ? "true" : "false";
        File.WriteAllText(cfg, string.Join('\n',
            $"savestate_directory = \"{options.SaveStateFolder}\"",
            "sort_savestates_enable = \"true\"",
            "sort_savestates_by_content_enable = \"false\"",
            "savestate_thumbnail_enable = \"true\"",
            $"savestate_auto_save = \"{auto}\"",
            $"savestate_auto_load = \"{auto}\"",
            "video_fullscreen = \"true\"",
            ""), new UTF8Encoding(false));

        var psi = new ProcessStartInfo(Executable)
        {
            WorkingDirectory = options.InstallFolder,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add("-L");
        psi.ArgumentList.Add(CorePath(core));
        psi.ArgumentList.Add("--appendconfig");
        psi.ArgumentList.Add(cfg);
        if (stateSlot is { } slot)
        {
            psi.ArgumentList.Add("-e");
            psi.ArgumentList.Add(slot.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        psi.ArgumentList.Add(content);

        return new LaunchPlan(
            $"{Name} · {CoreDisplayName(core)}",
            psi,
            Path.Combine(options.SaveStateFolder, CoreDisplayName(core)),
            Path.GetFileNameWithoutExtension(content));
    }

    /// <summary>Save states for <paramref name="contentStem"/> in one core's folder, newest first.</summary>
    public static IReadOnlyList<SaveState> ListStates(string? folder, string? contentStem)
    {
        if (folder is null || contentStem is null || !Directory.Exists(folder))
            return [];
        var states = new List<SaveState>();
        foreach (var file in Directory.EnumerateFiles(folder, contentStem + ".state*"))
        {
            var suffix = Path.GetFileName(file)[(contentStem.Length + ".state".Length)..];
            int slot;
            if (suffix.Length == 0)
                slot = 0;
            else if (suffix == ".auto")
                slot = -1;
            else if (!int.TryParse(suffix, out slot))
                continue; // .png thumbnails and others
            var png = file + ".png";
            states.Add(new SaveState(slot, file, File.GetLastWriteTime(file), File.Exists(png) ? png : null));
        }
        return states.OrderByDescending(s => s.SavedAt).ToList();
    }
}
