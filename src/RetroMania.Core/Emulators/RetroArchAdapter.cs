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

    public string ShadersFolder => Path.Combine(options.InstallFolder, "shaders");

    /// <summary>The main retroarch.cfg, read for a few settings and never written.</summary>
    public string ConfigFile => Path.Combine(options.InstallFolder, "retroarch.cfg");

    /// <summary>RetroArch's own system (BIOS) folder, as its config sets it.</summary>
    public string SystemFolder
    {
        get
        {
            var value = ReadConfig("system_directory");
            if (string.IsNullOrEmpty(value) || value == "default")
                return Path.Combine(options.InstallFolder, "system");
            // ":\system" means relative to the RetroArch folder.
            return value.StartsWith(":\\", StringComparison.Ordinal) || value.StartsWith(":/", StringComparison.Ordinal)
                ? Path.Combine(options.InstallFolder, value[2..])
                : value;
        }
    }

    /// <summary>The folder RetroArch keeps each core's options in, as its config sets it.</summary>
    public string ConfigFolder
    {
        get
        {
            var value = ReadConfig("rgui_config_directory");
            if (string.IsNullOrEmpty(value) || value == "default")
                return Path.Combine(options.InstallFolder, "config");
            return value.StartsWith(":\\", StringComparison.Ordinal) || value.StartsWith(":/", StringComparison.Ordinal)
                ? Path.Combine(options.InstallFolder, value[2..])
                : value;
        }
    }

    /// <summary>The folder RetroArch keeps its remap files in, as its config sets it.</summary>
    public string RemapFolder
    {
        get
        {
            var value = ReadConfig("input_remapping_directory");
            if (string.IsNullOrEmpty(value) || value == "default")
                return Path.Combine(ConfigFolder, "remaps");
            return value.StartsWith(":\\", StringComparison.Ordinal) || value.StartsWith(":/", StringComparison.Ordinal)
                ? Path.Combine(options.InstallFolder, value[2..])
                : value;
        }
    }

    /// <summary>
    /// The remap file RetroArch will load for a game: the game's own when there is one, else its folder's, else
    /// the core's (which may not exist yet). RetroArch loads only the first of these it finds.
    /// </summary>
    public string RemapFileFor(string coreName, string contentStem, string? contentFolderName)
    {
        var folder = Path.Combine(RemapFolder, coreName);
        var game = Path.Combine(folder, contentStem + ".rmp");
        if (File.Exists(game))
            return game;
        if (!string.IsNullOrEmpty(contentFolderName) && Path.Combine(folder, contentFolderName + ".rmp") is var dir && File.Exists(dir))
            return dir;
        return Path.Combine(folder, coreName + ".rmp");
    }

    /// <summary>
    /// Makes the remap file a game will load say which kind of controller is in each port. A port Retro Mania set
    /// before and no longer asks for gets back what the file said (or the line is taken out); every other line of
    /// the file is left alone. What was there before is remembered beside Retro Mania's launch config.
    /// </summary>
    public void SetPortDevices(string coreName, string contentStem, string? contentFolderName, IReadOnlyDictionary<string, string> devices)
    {
        // With remaps kept per controller the file's place depends on the pad's name, which is not known here.
        if (ReadConfig("input_remap_sort_by_controller_enable") == "true")
            return;
        var path = RemapFileFor(coreName, contentStem, contentFolderName);
        var notes = Path.Combine(options.WorkFolder, "retromania-remaps.json");
        Dictionary<string, Dictionary<string, string?>> before;
        try
        {
            before = File.Exists(notes)
                ? System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string?>>>(File.ReadAllText(notes)) ?? []
                : [];
        }
        catch (System.Text.Json.JsonException)
        {
            before = [];
        }
        before = new Dictionary<string, Dictionary<string, string?>>(before, StringComparer.OrdinalIgnoreCase);
        var mine = before.GetValueOrDefault(path) ?? [];
        if (devices.Count == 0 && mine.Count == 0)
            return;

        var lines = File.Exists(path) ? File.ReadAllLines(path).ToList() : [];
        int At(string key) => lines.FindIndex(l => l.Split('=', 2)[0].Trim() == key);
        void Set(string key, string? value)
        {
            var at = At(key);
            if (value is null)
            {
                if (at >= 0)
                    lines.RemoveAt(at);
            }
            else if (at >= 0)
            {
                lines[at] = $"{key} = \"{value}\"";
            }
            else
            {
                lines.Add($"{key} = \"{value}\"");
            }
        }
        foreach (var (key, value) in devices)
        {
            if (!mine.ContainsKey(key))
                mine[key] = At(key) is >= 0 and var at ? lines[at].Split('=', 2)[1].Trim().Trim('"') : null;
            Set(key, value);
        }
        foreach (var key in mine.Keys.Where(k => !devices.ContainsKey(k)).ToList())
        {
            Set(key, mine[key]);
            mine.Remove(key);
        }

        if (lines.Count == 0)
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        else
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllLines(path, lines, new UTF8Encoding(false));
        }
        if (mine.Count == 0)
            before.Remove(path);
        else
            before[path] = mine;
        File.WriteAllText(notes, System.Text.Json.JsonSerializer.Serialize(before));
    }

    /// <summary>OpenGL drivers take GLSL shaders; Vulkan and Direct3D take slang.</summary>
    public bool UsesGlsl => ReadConfig("video_driver") == "gl";

    public string? ReadConfig(string key)
    {
        try
        {
            if (!File.Exists(ConfigFile))
                return null;
            foreach (var line in File.ReadLines(ConfigFile))
            {
                var eq = line.IndexOf('=');
                if (eq > 0 && line[..eq].Trim() == key)
                    return line[(eq + 1)..].Trim().Trim('"');
            }
        }
        catch (IOException)
        {
        }
        return null;
    }

    /// <summary>Reads how many channels the default sound device has; replaced in tests.</summary>
    public static Func<int?> OutputChannels { get; set; } = AudioOutput.DefaultChannels;

    /// <summary>
    /// RetroArch's usual Windows sound drivers (WASAPI and XAudio2) fail to start on a device set to surround,
    /// as virtual-surround headset software sets it. The game then has no sound, and with no sound to keep time
    /// by it runs as fast as the screen refreshes: three times too fast on a 180 Hz screen. DirectSound plays on
    /// such a device, so it is used for that launch. A stereo device, or a driver the user chose, is left alone.
    /// </summary>
    public static IReadOnlyList<string> AudioLines(string? configuredDriver, int? channels) =>
        channels is > 2 && configuredDriver is null or "" or "wasapi" or "xaudio"
            ? ["audio_driver = \"dsound\""]
            : [];

    /// <summary>
    /// One line for each setting, the last one given winning, so it never rests on which of two lines RetroArch
    /// happens to take: a game's own fix beats its machine's, and a bezel's needs beat the display preset.
    /// </summary>
    public static IReadOnlyList<string> LastWins(IReadOnlyList<string> lines)
    {
        static string KeyOf(string line)
        {
            var eq = line.IndexOf('=', StringComparison.Ordinal);
            return eq > 0 ? line[..eq].Trim() : line;
        }
        var last = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < lines.Count; i++)
            last[KeyOf(lines[i])] = i;
        return [.. lines.Where((line, i) => last[KeyOf(line)] == i)];
    }

    /// <summary>
    /// One-press disk swapping for a game on several disks: End takes the disk out and puts it back, Page Down and
    /// Page Up choose the next and the previous one. On a floppy machine the stick clicks do the same from the pad
    /// (left: out and in; right: next disk); disc consoles are left alone, as their games use those buttons.
    /// The button numbers are those of the XInput driver, so other drivers get the keys only.
    /// </summary>
    public static IReadOnlyList<string> DiskSwapLines(PlatformInfo platform, int disks, string? joypadDriver)
    {
        if (disks < 2)
            return [];
        var lines = new List<string>
        {
            "input_disk_eject_toggle = \"end\"",
            "input_disk_next = \"pagedown\"",
            "input_disk_prev = \"pageup\"",
        };
        if (!platform.IsDiscBased && string.Equals(joypadDriver, "xinput", StringComparison.OrdinalIgnoreCase))
        {
            lines.Add("input_disk_eject_toggle_btn = \"8\"");
            lines.Add("input_disk_next_btn = \"9\"");
        }
        return lines;
    }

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
    public LaunchPlan Plan(PlatformInfo platform, IReadOnlyList<string> contentPaths, string stem, string? preferredCore, int? stateSlot,
        DisplaySettings? display = null, IReadOnlyList<string>? extraConfig = null, bool resume = false)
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
        var lines = new List<string>
        {
            $"savestate_directory = \"{options.SaveStateFolder}\"",
            "sort_savestates_enable = \"true\"",
            "sort_savestates_by_content_enable = \"false\"",
            "savestate_thumbnail_enable = \"true\"",
            $"savestate_auto_save = \"{auto}\"",
            // The automatic save is only loaded when it was asked for: Play starts the game from the beginning.
            $"savestate_auto_load = \"{(resume ? "true" : "false")}\"",
            "video_fullscreen = \"true\"",
        };
        lines.AddRange(AudioLines(ReadConfig("audio_driver"), OutputChannels()));
        lines.AddRange(DiskSwapLines(platform, contentPaths.Count, ReadConfig("input_joypad_driver")));
        if (display is not null)
            lines.AddRange(display.RetroArchLines());
        if (extraConfig is not null)
            lines.AddRange(extraConfig);
        var final = LastWins(lines);
        // RetroArch reads the kind of controller in a port from its remap files only, never from this config.
        // A stick acting as the D-pad is read from a remap file first when the game has one, so it goes there too.
        var devices = final.Where(l => l.StartsWith("input_libretro_device_p", StringComparison.Ordinal) || l.Contains("_analog_dpad_mode", StringComparison.Ordinal))
            .Select(l => l.Split('=', 2)).ToDictionary(p => p[0].Trim(), p => p[1].Trim().Trim('"'), StringComparer.Ordinal);
        try
        {
            SetPortDevices(CoreDisplayName(core), Path.GetFileNameWithoutExtension(content), Path.GetFileName(Path.GetDirectoryName(contentPaths[0])), devices);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        File.WriteAllText(cfg, string.Join('\n', final.Where(l => !l.StartsWith("input_libretro_device_p", StringComparison.Ordinal))) + "\n", new UTF8Encoding(false));

        var psi = new ProcessStartInfo(Executable)
        {
            WorkingDirectory = options.InstallFolder,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add("-L");
        psi.ArgumentList.Add(CorePath(core));
        psi.ArgumentList.Add("--appendconfig");
        psi.ArgumentList.Add(cfg);
        if (display is not null && DisplaySettings.ShaderPreset(display.Shader, UsesGlsl) is { } preset &&
            File.Exists(Path.Combine(ShadersFolder, preset)))
        {
            psi.ArgumentList.Add("--set-shader");
            psi.ArgumentList.Add(Path.Combine(ShadersFolder, preset));
        }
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
