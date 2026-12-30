using System.Globalization;
using System.Text.Json;
using RetroMania.Core.Data;
using RetroMania.Core.Emulators;

namespace RetroMania.Core.Doctor;

/// <summary>How far a fix reaches: the one game, every game on its machine, or every game RetroArch runs.</summary>
public enum FixScope
{
    Game,
    Machine,
    Emulator,
}

/// <summary>
/// Settings the Virtual Assistant changed to fix a problem, kept in Retro Mania's own library and added to each
/// launch. RetroArch's own retroarch.cfg is never written: these go in the per-launch config with everything else.
/// </summary>
public sealed class GameTweaks(LibraryDatabase db)
{
    public static string GameKey(long gameId) => "tweaks.game." + gameId.ToString(CultureInfo.InvariantCulture);

    public static string MachineKey(string platformId) => "tweaks.platform." + platformId;

    public const string EmulatorKey = "tweaks.retroarch";

    public static string DisplayKey(string platformId) => "display.platform." + platformId;

    /// <summary>MAME options for one game.</summary>
    public static string MameGameKey(long gameId) => "tweaks.mame.game." + gameId.ToString(CultureInfo.InvariantCulture);

    /// <summary>MAME options for every game MAME runs.</summary>
    public const string MameKey = "tweaks.mame";

    /// <summary>
    /// The MAME command-line arguments for a game: those for every MAME game, then its own, a later one replacing
    /// an earlier one for the same option. Only options on the allowed list are ever passed.
    /// </summary>
    public IReadOnlyList<string> MameArgs(GameRecord game) => [.. MameValues(game).SelectMany(p => MameSettings.Find(p.Key)!.Args(p.Value))];

    /// <summary>The MAME options in force for a game, by name.</summary>
    public IReadOnlyDictionary<string, string> MameValues(GameRecord game)
    {
        var merged = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var key in new[] { MameKey, MameGameKey(game.Id) })
        {
            foreach (var (name, value) in Read(key))
            {
                if (MameSettings.IsAllowed(name, value))
                    merged[name] = value;
            }
        }
        return merged;
    }

    public static string KeyFor(FixScope scope, GameRecord game) => scope switch
    {
        FixScope.Game => GameKey(game.Id),
        FixScope.Machine => MachineKey(game.PlatformId),
        _ => EmulatorKey,
    };

    /// <summary>The RetroArch settings saved under a key, in the order they were made.</summary>
    public IReadOnlyDictionary<string, string> Read(string key)
    {
        try
        {
            return db.GetSetting(key) is { Length: > 0 } json
                ? JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? []
                : [];
        }
        catch (JsonException)
        {
            return new Dictionary<string, string>();
        }
    }

    public void Write(string key, IReadOnlyDictionary<string, string> values) =>
        db.SetSetting(key, values.Count == 0 ? null : JsonSerializer.Serialize(values));

    /// <summary>
    /// The RetroArch lines for a game: those for every RetroArch game, then its machine's, then its own, a later
    /// one replacing an earlier one for the same setting. Only settings on the allowed list are ever written.
    /// </summary>
    public IReadOnlyList<string> RetroArchLines(GameRecord game)
    {
        var merged = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var key in new[] { EmulatorKey, MachineKey(game.PlatformId), GameKey(game.Id) })
        {
            foreach (var (name, value) in Read(key))
            {
                if (RetroArchSettings.IsAllowed(name, value) || CoreControllers.IsStored(name, value))
                    merged[name] = value;
            }
        }
        return [.. merged.Select(p => $"{p.Key} = \"{p.Value}\"")];
    }

    /// <summary>The look chosen for every game on a machine, in place of the recommended one, or null.</summary>
    public DisplaySettings? MachineDisplay(string platformId) => DisplaySettings.FromJson(db.GetSetting(DisplayKey(platformId)));

    /// <summary>Whether any fix is in force for this game beyond its own Game Settings.</summary>
    public bool HasAny(GameRecord game) =>
        Read(GameKey(game.Id)).Count > 0 || Read(MachineKey(game.PlatformId)).Count > 0 || Read(EmulatorKey).Count > 0
        || db.GetSetting(DisplayKey(game.PlatformId)) is { Length: > 0 }
        || Read(MameGameKey(game.Id)).Count > 0 || Read(MameKey).Count > 0
        || Read(EmulatorSettings.GameKey(game.Id)).Count > 0 || Read(EmulatorSettings.MachineKey(game.PlatformId)).Count > 0;
}

/// <summary>
/// The RetroArch settings the assistant may change, each with the values it may take. Anything else an AI asks
/// for is shown to the user as a step to do by hand: no paths, accounts, network or input settings are ever written.
/// </summary>
public static class RetroArchSettings
{
    private static bool Bool(string v) => v is "true" or "false";

    private static Func<string, bool> Int(int min, int max) =>
        v => int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= min && n <= max;

    private static Func<string, bool> Number(double min, double max) =>
        v => double.TryParse(v, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) && n >= min && n <= max;

    private static Func<string, bool> OneOf(params string[] values) => v => values.Contains(v, StringComparer.Ordinal);

    public sealed record Setting(string Key, string Meaning, Func<string, bool> Accepts, string Values);

    public static IReadOnlyList<Setting> All { get; } =
    [
        new("audio_driver", "how sound reaches Windows", OneOf("wasapi", "xaudio", "dsound", "sdl2"), "wasapi, xaudio, dsound, sdl2"),
        new("audio_enable", "sound on or off", Bool, "true, false"),
        new("audio_sync", "keep the game in time with the sound", Bool, "true, false"),
        new("audio_latency", "sound buffer in milliseconds; higher cures crackling, lower cuts delay", Int(16, 512), "16 to 512"),
        new("audio_out_rate", "sound output rate in Hz", OneOf("44100", "48000", "96000"), "44100, 48000, 96000"),
        new("audio_volume", "volume change in decibels", Number(-40, 12), "-40 to 12"),
        new("audio_rate_control", "small speed changes to keep sound smooth", Bool, "true, false"),
        new("audio_wasapi_exclusive_mode", "WASAPI takes the sound device for itself", Bool, "true, false"),
        new("video_driver", "how the picture is drawn; some cores need gl or vulkan", OneOf("d3d11", "d3d12", "vulkan", "gl", "glcore"), "d3d11, d3d12, vulkan, gl, glcore"),
        new("video_vsync", "wait for the screen's refresh; cures tearing", Bool, "true, false"),
        new("video_swap_interval", "screen refreshes per game frame; 0 works it out, 2 or 3 suit a 120 or 180 Hz screen", Int(0, 4), "0 to 4"),
        new("video_threaded", "draw on a second thread; faster on weak PCs, less smooth", Bool, "true, false"),
        new("video_hard_sync", "tighter timing with the gl driver; cuts input delay", Bool, "true, false"),
        new("video_frame_delay", "milliseconds to wait before each frame; cuts input delay", Int(0, 19), "0 to 19"),
        new("video_frame_delay_auto", "choose the frame delay automatically", Bool, "true, false"),
        new("video_smooth", "bilinear smoothing: true is softer, false is sharp pixels", Bool, "true, false"),
        new("video_refresh_rate", "the screen's refresh rate as RetroArch believes it", Number(20, 400), "20 to 400"),
        new("video_black_frame_insertion", "black frames between game frames on a fast screen; cuts motion blur", Int(0, 5), "0 to 5"),
        new("video_max_swapchain_images", "frames queued for the screen; fewer cuts input delay", Int(1, 4), "1 to 4"),
        new("video_crop_overscan", "trim the rough edges of the picture", Bool, "true, false"),
        new("vrr_runloop_enable", "run at the game's exact rate on a G-Sync or FreeSync screen", Bool, "true, false"),
        new("fastforward_ratio", "top speed when fast-forwarding; 0 is no limit", Number(0, 20), "0 to 20"),
        new("rewind_enable", "rewind; costs speed", Bool, "true, false"),
        new("input_poll_type_behavior", "when the controller is read: 0 early, 1 normal, 2 late (least delay)", Int(0, 2), "0 to 2"),
        new("input_player1_analog_dpad_mode", "make a stick of pad 1 act as its D-pad, to steer with the stick: 0 off, 1 left stick, 2 right stick, 3 left stick always, 4 right stick always (use 3 or 4 when 1 or 2 does nothing)", Int(0, 4), "0 to 4"),
        new("input_player2_analog_dpad_mode", "the same for pad 2", Int(0, 4), "0 to 4"),
        new("menu_pause_libretro", "pause the game while RetroArch's menu is open", Bool, "true, false"),
    ];

    private static readonly Dictionary<string, Setting> ByKey = All.ToDictionary(s => s.Key, StringComparer.Ordinal);

    public static bool IsAllowed(string key, string value) => ByKey.TryGetValue(key, out var s) && s.Accepts(value);

    public static bool IsKnown(string key) => ByKey.ContainsKey(key);
}

/// <summary>
/// The kinds of controller a core can have in its two ports, for cores where the kind matters (a ZX Spectrum game
/// reads a Kempston, Sinclair or Cursor joystick). The numbers are the core's own, from its source.
/// </summary>
public static class CoreControllers
{
    public sealed record Kind(string Name, int Value);

    private static readonly IReadOnlyList<Kind> Amiga =
    [
        new("Automatic", 1), new("RetroPad", 257), new("CD32 Pad", 517), new("Analog Joystick", 773), new("Arcadia", 513),
        new("Trojan Phazer Lightgun", 260), new("Lightpen", 516), new("Joystick", 261), new("Keyboard", 259), new("None", 0),
    ];

    private const string AmigaNote = "Automatic suits most games. CD32 Pad gives the extra CD32 buttons (Retro Mania already uses it for CD32 games); Joystick is a plain one-button stick; Keyboard makes the pad press keys. To steer with the left stick instead of the D-pad, set the retroarch key input_player1_analog_dpad_mode to 3 and the core option puae_analogmouse to right (so the left stick stops moving the mouse pointer).";

    private static readonly IReadOnlyList<Kind> Commodore = [new("RetroPad", 1), new("Joystick", 257), new("Keyboard", 259), new("None", 0)];

    private const string CommodoreNote = "RetroPad gives the pad the core's extra shortcuts on its spare buttons; Joystick is a plain stick with fire only; Keyboard makes the pad press keys. Which of the computer's two joystick sockets a game reads is the core option for the joystick port, not this.";

    private static readonly Dictionary<string, (IReadOnlyList<Kind> Kinds, string Note)> ByCore = new(StringComparer.OrdinalIgnoreCase)
    {
        ["fuse"] = ([new("Cursor Joystick", 257), new("Kempston Joystick", 513), new("Sinclair 1 Joystick", 769), new("Sinclair 2 Joystick", 1025),
            new("Timex 1 Joystick", 1281), new("Timex 2 Joystick", 1537), new("Fuller Joystick", 1793), new("Sinclair Keyboard", 259)],
            "Unless changed, port 1 is a Cursor Joystick and port 2 a Kempston Joystick. The user's pad is port 1. Most games offer Kempston in their own menu; the user still has to pick it there."),
        ["cap32"] = ([new("Amstrad Joystick", 513), new("Amstrad Keyboard", 259), new("Amstrad Lightgun", 260), new("None", 0)], "Amstrad Keyboard makes the pad press keys, for games with no joystick support."),
        ["crocods"] = ([new("RetroPad", 1), new("RetroKeyboard", 3)], ""),
        ["puae"] = (Amiga, AmigaNote),
        ["puae2021"] = (Amiga, AmigaNote),
        ["vice_x64sc"] = (Commodore, CommodoreNote),
        ["vice_x64"] = (Commodore, CommodoreNote),
        ["vice_xvic"] = (Commodore, CommodoreNote),
        ["atari800"] = ([new("ATARI Joystick", 513), new("ATARI 5200 Joystick", 769), new("ATARI Keyboard", 259), new("ATARI Light Gun (XG-1)", 260)],
            "ATARI Joystick is for the 400, 800, XL and XE computers; ATARI 5200 Joystick is for 5200 console games."),
        ["bluemsx"] = ([new("RetroPad", 1), new("RetroKeyboard", 3), new("RetroPad Keyboard Map", 513)],
            "RetroPad is an MSX joystick; RetroPad Keyboard Map makes the pad press keys (cursor keys and space), for games that only read the keyboard."),
        ["fmsx"] = ([new("Joystick + Emulated Keyboard", 257), new("Emulated Keyboard", 513), new("Custom Keyboard", 769), new("Keyboard", 3), new("Joystick", 1)],
            "These are for port 1 only; port 2 is always a Joystick, so never change port 2. Emulated Keyboard makes the pad press keys, for games that only read the keyboard."),
        ["px68k"] = ([new("2-button joystick", 1), new("CPSF-MD (8 Buttons)", 513), new("CPSF-SFC (8 Buttons)", 769), new("Cyberstick (Digital)", 1025),
            new("Cyberstick (Analog)", 1281), new("Joy2Key Remap", 1537), new("RetroKeyboard", 3), new("None", 0)],
            "Cyberstick (Analog) is for port 1 only. Joy2Key Remap makes the pad press keys."),
    };

    /// <summary>The RetroArch setting for a port's controller.</summary>
    public static string Key(int port) => $"input_libretro_device_p{port}";

    public static bool IsKey(string key) => key is "input_libretro_device_p1" or "input_libretro_device_p2";

    public static IReadOnlyList<Kind> For(string? core) => core is not null && ByCore.TryGetValue(core, out var c) ? c.Kinds : [];

    public static string Note(string? core) => core is not null && ByCore.TryGetValue(core, out var c) ? c.Note : "";

    /// <summary>The kind a core has by that name or number; null when it has none.</summary>
    public static Kind? Find(string? core, string value) =>
        For(core).FirstOrDefault(k => k.Name.Equals(value.Trim(), StringComparison.OrdinalIgnoreCase) || k.Value.ToString(CultureInfo.InvariantCulture) == value.Trim());

    /// <summary>A stored value is only passed on when it is a port's key with a plain number.</summary>
    public static bool IsStored(string key, string value) =>
        IsKey(key) && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n <= 9999;
}

/// <summary>A core's options file (config\Core\Core.opt): lines of key = "value", kept in order.</summary>
public sealed class CoreOptionsFile
{
    private readonly List<(string Key, string Value)> _lines = [];

    public static CoreOptionsFile Parse(string? text)
    {
        var file = new CoreOptionsFile();
        foreach (var raw in (text ?? "").Split('\n'))
        {
            var line = raw.Trim();
            var eq = line.IndexOf('=', StringComparison.Ordinal);
            if (eq <= 0 || line.StartsWith('#'))
                continue;
            file._lines.Add((line[..eq].Trim(), line[(eq + 1)..].Trim().Trim('"')));
        }
        return file;
    }

    public static CoreOptionsFile Load(string path)
    {
        try
        {
            return Parse(File.Exists(path) ? File.ReadAllText(path) : null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new CoreOptionsFile();
        }
    }

    public IReadOnlyList<(string Key, string Value)> Lines => _lines;

    public string? Get(string key) => _lines.Where(l => l.Key == key).Select(l => l.Value).FirstOrDefault();

    public bool Has(string key) => _lines.Any(l => l.Key == key);

    public void Set(string key, string value)
    {
        var at = _lines.FindIndex(l => l.Key == key);
        if (at >= 0)
            _lines[at] = (key, value);
        else
            _lines.Add((key, value));
    }

    public override string ToString() => string.Concat(_lines.Select(l => $"{l.Key} = \"{l.Value}\"\n"));
}
