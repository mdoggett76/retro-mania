using System.Globalization;
using System.Text.Json;
using RetroMania.Core.Data;
using RetroMania.Core.Platforms;

namespace RetroMania.Core.Doctor;

/// <summary>One setting of an emulator the assistant may change: where it lives in the emulator's file and what it may be.</summary>
/// <param name="Key">The setting's own name in the emulator's file, which is also what the AI calls it.</param>
/// <param name="File">Which of the emulator's files holds it.</param>
/// <param name="Section">The section, table or parent it sits under; empty at the top.</param>
public sealed record EmulatorSetting(string Key, string File, string Section, string Meaning, string Values, Func<string, bool> Accepts)
{
    /// <summary>The value as the file wants it, when it is allowed in some spelling ("true" for "True"); null when it is not.</summary>
    public string? Spelt(string value)
    {
        value = value.Trim();
        if (value.Length == 0)
            return null;
        foreach (var form in new[] { value, value.ToLowerInvariant(), char.ToUpperInvariant(value[0]) + value[1..].ToLowerInvariant(), value.ToUpperInvariant() })
        {
            if (Accepts(form))
                return form;
        }
        return null;
    }
}

/// <summary>The settings of one emulator that the assistant may change, and where its settings files are.</summary>
public sealed record EmulatorOptions(
    EmulatorKind Kind, string Name, ConfigFormat Format, Func<string, string, string> Locate, IReadOnlyList<EmulatorSetting> Settings, string Knowledge)
{
    public EmulatorSetting? Find(string key) => Settings.FirstOrDefault(s => s.Key.Equals(key, StringComparison.OrdinalIgnoreCase));

    /// <summary>What the emulator's files say now for each setting on the list that is written there.</summary>
    public IReadOnlyDictionary<string, string> Now(string installFolder)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        var texts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in Settings)
        {
            var path = Locate(installFolder, s.File);
            if (!texts.TryGetValue(path, out var text))
                texts[path] = text = EmulatorSettings.ReadText(path);
            if (ConfigText.Get(text, Format, s.Section, s.Key) is { Length: > 0 } value)
                values[s.Key] = value;
        }
        return values;
    }
}

/// <summary>
/// The settings the Virtual Assistant may change in the emulators that run on their own (Dolphin, PCSX2, RPCS3,
/// Xenia, xemu, Cemu, Azahar and Vita3K): picture quality, timing and volume, each with the values it may take.
/// No paths, accounts, network or button assignments. A fix is kept in Retro Mania's library and written into
/// the emulator's file when a game starts; what the file said before is remembered and put back when the fix goes.
/// </summary>
public static class EmulatorSettings
{
    private static bool Bool(string v) => v is "true" or "false";

    private static bool BigBool(string v) => v is "True" or "False";

    private static Func<string, bool> Int(int min, int max) =>
        v => int.TryParse(v, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) && n >= min && n <= max;

    private static Func<string, bool> Number(double min, double max) =>
        v => double.TryParse(v, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) && n >= min && n <= max;

    private static Func<string, bool> OneOf(params string[] values) => v => values.Contains(v, StringComparer.Ordinal);

    private static string AppData(params string[] parts) =>
        Path.Combine([Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), .. parts]);

    private static string Documents(params string[] parts) =>
        Path.Combine([Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), .. parts]);

    internal static string ReadText(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    private static string DolphinFile(string install, string file)
    {
        if (File.Exists(Path.Combine(install, "portable.txt")))
            return Path.Combine(install, "User", "Config", file);
        var roaming = AppData("Dolphin Emulator");
        return Path.Combine(Directory.Exists(roaming) ? roaming : Documents("Dolphin Emulator"), "Config", file);
    }

    private static string Pcsx2File(string install, string file) =>
        File.Exists(Path.Combine(install, "portable.ini")) || File.Exists(Path.Combine(install, "portable.txt"))
            ? Path.Combine(install, "inis", file)
            : Documents("PCSX2", "inis", file);

    private static string Rpcs3File(string install, string file)
    {
        var old = Path.Combine(install, file);
        var now = Path.Combine(install, "config", file);
        return File.Exists(old) && !File.Exists(now) ? old : now;
    }

    private static string XeniaFile(string install, string file)
    {
        var beside = Path.Combine(install, file);
        return File.Exists(beside) || File.Exists(Path.Combine(install, "portable.txt")) ? beside : Documents("Xenia", file);
    }

    private static string XemuFile(string install, string file)
    {
        var beside = Path.Combine(install, file);
        return File.Exists(beside) ? beside : AppData("xemu", "xemu", file);
    }

    private static string CemuFile(string install, string file)
    {
        if (Directory.Exists(Path.Combine(install, "portable")))
            return Path.Combine(install, "portable", file);
        var beside = Path.Combine(install, file);
        return File.Exists(beside) ? beside : AppData("Cemu", file);
    }

    private static string AzaharFile(string install, string file) =>
        Directory.Exists(Path.Combine(install, "user")) ? Path.Combine(install, "user", "config", file) : AppData("Azahar", "config", file);

    private static string Vita3KFile(string install, string file) =>
        Directory.Exists(Path.Combine(install, "portable")) ? Path.Combine(install, "portable", file) : Path.Combine(install, file);

    private const string Gfx = "GFX.ini";
    private const string Main = "Dolphin.ini";
    private const string Ps2 = "PCSX2.ini";
    private const string Yml = "config.yml";
    private const string Xenia = "xenia-canary.config.toml";
    private const string Xemu = "xemu.toml";
    private const string Cemu = "settings.xml";
    private const string Qt = "qt-config.ini";

    public static IReadOnlyList<EmulatorOptions> All { get; } =
    [
        new(EmulatorKind.Dolphin, "Dolphin", ConfigFormat.Ini, DolphinFile,
        [
            new("InternalResolution", Gfx, "Settings", "how finely 3D is drawn, as a multiple of the console's own; 1 is original, 2 is about 720p, 3 is 1080p, 4 is 1440p, 6 is 4K; 0 picks one to suit the window; higher is clearer and needs a faster graphics card", "0 to 12", Int(0, 12)),
            new("MSAA", Gfx, "Settings", "smoothing of jagged edges; higher is smoother and slower", "1, 2, 4, 8", OneOf("1", "2", "4", "8")),
            new("AspectRatio", Gfx, "Settings", "picture shape: 0 the game's own, 1 force 16:9, 2 force 4:3, 3 stretch to the window", "0 to 3", Int(0, 3)),
            new("wideScreenHack", Gfx, "Settings", "make a 4:3 game draw a wider view; can cause glitches", "True, False", BigBool),
            new("ShaderCompilationMode", Gfx, "Settings", "how effects are prepared: 0 as needed (stutters at first), 1 and 2 use ubershaders to avoid stutter, 3 skips drawing while preparing", "0 to 3", Int(0, 3)),
            new("ShowFPS", Gfx, "Settings", "show the frame rate on screen", "True, False", BigBool),
            new("MaxAnisotropy", Gfx, "Enhancements", "sharpness of textures seen at an angle: 0 off, 1 is 2x, 2 is 4x, 3 is 8x, 4 is 16x", "0 to 4", Int(0, 4)),
            new("ForceTextureFiltering", Gfx, "Enhancements", "texture smoothing: 0 the game's own, 1 sharp (nearest), 2 smooth (linear)", "0 to 2", Int(0, 2)),
            new("VSync", Gfx, "Hardware", "wait for the screen's refresh; cures tearing", "True, False", BigBool),
            new("CPUThread", Main, "Core", "dual core: faster, and a few games are less stable with it", "True, False", BigBool),
            new("GFXBackend", Main, "Core", "how the picture is drawn", "Vulkan, D3D, D3D12, OGL", OneOf("Vulkan", "D3D", "D3D12", "OGL")),
            new("EmulationSpeed", Main, "Core", "speed limit: 1 is normal, 0 is no limit", "0 to 2", Number(0, 2)),
            new("Volume", Main, "DSP", "volume, percent", "0 to 100", Int(0, 100)),
        ], "Dolphin runs GameCube and Wii games. A soft or blurry picture is nearly always the internal resolution being 1."),

        new(EmulatorKind.Pcsx2, "PCSX2", ConfigFormat.Ini, Pcsx2File,
        [
            new("upscale_multiplier", Ps2, "EmuCore/GS", "how finely 3D is drawn, as a multiple of the PS2's own; 1 is original, 2 is about 720p, 3 is 1080p, 4 is 1440p, 6 is 4K; higher is clearer and needs a faster graphics card", "1 to 8", Number(1, 8)),
            new("AspectRatio", Ps2, "EmuCore/GS", "picture shape", "Auto 4:3/3:2, 4:3, 16:9, 10:7, Stretch", OneOf("Auto 4:3/3:2", "4:3", "16:9", "10:7", "Stretch")),
            new("filter", Ps2, "EmuCore/GS", "texture smoothing: 0 sharp (nearest), 1 smooth everything, 2 as the PS2 did (recommended)", "0 to 2", Int(0, 2)),
            new("MaxAnisotropy", Ps2, "EmuCore/GS", "sharpness of textures seen at an angle; 0 is off", "0, 2, 4, 8, 16", OneOf("0", "2", "4", "8", "16")),
            new("fxaa", Ps2, "EmuCore/GS", "light smoothing of jagged edges", "true, false", Bool),
            new("CASMode", Ps2, "EmuCore/GS", "sharpening: 0 off, 1 sharpen only, 2 sharpen and resize", "0 to 2", Int(0, 2)),
            new("TVShader", Ps2, "EmuCore/GS", "television look: 0 none, 1 scanlines, 2 diagonal, 3 triangular, 4 wave, 5 Lottes CRT, 6 4xRGSS, 7 NxAGSS", "0 to 7", Int(0, 7)),
            new("linear_present_mode", Ps2, "EmuCore/GS", "how the finished picture is fitted to the screen: 0 sharp (nearest), 1 smooth, 2 sharp-smooth", "0 to 2", Int(0, 2)),
            new("deinterlace_mode", Ps2, "EmuCore/GS", "how flicker from interlaced games is removed: 0 automatic, 1 none; 2 to 9 are the weave, bob, blend and adaptive methods", "0 to 9", Int(0, 9)),
            new("IntegerScaling", Ps2, "EmuCore/GS", "keep pixels evenly sized (sharper, with borders)", "true, false", Bool),
            new("VsyncEnable", Ps2, "EmuCore/GS", "wait for the screen's refresh; cures tearing", "true, false", Bool),
            new("accurate_blending_unit", Ps2, "EmuCore/GS", "accuracy of blended effects: 0 lowest and fastest, 1 basic, 2 medium, up to 5 maximum and slowest", "0 to 5", Int(0, 5)),
            new("EnableWideScreenPatches", Ps2, "EmuCore", "use widescreen patches for games that have them", "true, false", Bool),
            new("EnableNoInterlacingPatches", Ps2, "EmuCore", "use no-interlacing patches for games that have them; steadier picture", "true, false", Bool),
            new("EECycleRate", Ps2, "EmuCore/Speedhacks", "the emulated processor's speed: 0 normal, below 0 eases a slow PC (may slow the game), above 0 can cure slowdown the real console had", "-3 to 3", Int(-3, 3)),
            new("StandardVolume", Ps2, "SPU2/Output", "volume, percent", "0 to 200", Int(0, 200)),
        ], "PCSX2 runs PlayStation 2 games. A soft or blurry picture is nearly always the upscale multiplier being 1."),

        new(EmulatorKind.Rpcs3, "RPCS3", ConfigFormat.Yaml, Rpcs3File,
        [
            new("Resolution Scale", Yml, "Video", "how finely the picture is drawn, as a percentage of 720p: 100 is 720p, 150 is 1080p, 200 is 1440p, 300 is 4K; higher is clearer and needs a faster graphics card", "25 to 800", Int(25, 800)),
            new("Anisotropic Filter Override", Yml, "Video", "sharpness of textures seen at an angle; 0 leaves it to the game", "0, 2, 4, 8, 16", OneOf("0", "2", "4", "8", "16")),
            new("MSAA", Yml, "Video", "smoothing of jagged edges", "Auto, Disabled", OneOf("Auto", "Disabled")),
            new("Aspect ratio", Yml, "Video", "picture shape", "16:9, 4:3", OneOf("16:9", "4:3")),
            new("Frame limit", Yml, "Video", "frame rate limit", "Auto, Off, 30, 50, 60, 120, Display, PS3 Native", OneOf("Auto", "Off", "30", "50", "60", "120", "Display", "PS3 Native")),
            new("VSync", Yml, "Video", "wait for the screen's refresh; cures tearing", "true, false", Bool),
            new("Stretch To Display Area", Yml, "Video", "stretch the picture to the whole window", "true, false", Bool),
            new("Output Scaling Mode", Yml, "Video", "how the finished picture is fitted to the screen", "Nearest, Bilinear, FidelityFX Super Resolution", OneOf("Nearest", "Bilinear", "FidelityFX Super Resolution")),
            new("FidelityFX CAS Sharpening Intensity", Yml, "Video", "sharpening strength with FidelityFX Super Resolution", "0 to 100", Int(0, 100)),
            new("Shader Mode", Yml, "Video", "how effects are prepared; the async ones avoid stutter",
                "Legacy Recompiler (single-threaded), Async Recompiler (multi-threaded), Async Recompiler with Shader Interpreter, Shader Interpreter only",
                OneOf("Legacy Recompiler (single-threaded)", "Async Recompiler (multi-threaded)", "Async Recompiler with Shader Interpreter", "Shader Interpreter only")),
            new("Master Volume", Yml, "Audio", "volume, percent", "0 to 200", Int(0, 200)),
        ], "RPCS3 runs PlayStation 3 games, which are 720p at heart. Raising Resolution Scale is what makes them clearer."),

        new(EmulatorKind.Xenia, "Xenia Canary", ConfigFormat.Toml, XeniaFile,
        [
            new("draw_resolution_scale_x", Xenia, "GPU", "how finely the picture is drawn across, as a multiple of the console's 720p; set the same as draw_resolution_scale_y; 2 is 1440p, 3 is 4K; higher is clearer, needs a faster graphics card and can cause glitches", "1 to 4", Int(1, 4)),
            new("draw_resolution_scale_y", Xenia, "GPU", "how finely the picture is drawn down; set the same as draw_resolution_scale_x", "1 to 4", Int(1, 4)),
            new("vsync", Xenia, "GPU", "wait for the screen's refresh; cures tearing", "true, false", Bool),
            new("postprocess_antialiasing", Xenia, "Display", "smoothing of jagged edges; empty for none", "fxaa, fxaa_extreme", OneOf("fxaa", "fxaa_extreme")),
            new("postprocess_scaling_and_sharpening", Xenia, "Display", "how the finished picture is fitted to the screen: cas sharpens, fsr resizes and sharpens", "cas, fsr", OneOf("cas", "fsr")),
            new("mute", Xenia, "APU", "no sound", "true, false", Bool),
        ], "Xenia Canary runs Xbox 360 games, which are 720p at heart."),

        new(EmulatorKind.Xemu, "xemu", ConfigFormat.Toml, XemuFile,
        [
            new("surface_scale", Xemu, "display.quality", "how finely the picture is drawn, as a multiple of the Xbox's own 480p; 2 is about 960p, 3 is 1440p, 4 is beyond 1080p; higher is clearer and needs a faster graphics card", "1 to 10", Int(1, 10)),
            new("filtering", Xemu, "display", "how the finished picture is fitted to the screen", "linear, nearest", OneOf("linear", "nearest")),
            new("vsync", Xemu, "display.window", "wait for the screen's refresh; cures tearing", "true, false", Bool),
            new("fit", Xemu, "display.ui", "how the picture fills the window", "center, scale, stretch", OneOf("center", "scale", "stretch")),
            new("aspect_ratio", Xemu, "display.ui", "picture shape", "native, auto, 4x3, 16x9", OneOf("native", "auto", "4x3", "16x9")),
            new("renderer", Xemu, "display", "how the picture is drawn", "OPENGL, VULKAN", OneOf("OPENGL", "VULKAN")),
        ], "xemu runs original Xbox games, which are 480p at heart."),

        new(EmulatorKind.Cemu, "Cemu", ConfigFormat.Xml, CemuFile,
        [
            new("VSync", Cemu, "Graphic", "wait for the screen's refresh: 0 off, 1 on", "0, 1", OneOf("0", "1")),
            new("UpscaleFilter", Cemu, "Graphic", "how a picture smaller than the window is enlarged: 0 bilinear (soft), 1 bicubic, 2 hermite, 3 nearest (sharp pixels)", "0 to 3", Int(0, 3)),
            new("DownscaleFilter", Cemu, "Graphic", "how a picture larger than the window is reduced: 0 bilinear, 1 bicubic, 2 hermite, 3 nearest", "0 to 3", Int(0, 3)),
            new("FullscreenScaling", Cemu, "Graphic", "0 keeps the picture's shape, 1 stretches it to the screen", "0, 1", OneOf("0", "1")),
            new("AsyncCompile", Cemu, "Graphic", "prepare effects in the background, which avoids stutter", "true, false", Bool),
            new("TVVolume", Cemu, "Audio", "volume, percent", "0 to 100", Int(0, 100)),
        ], "Cemu runs Wii U games. A higher drawing resolution in Cemu comes from a game's graphic pack (Options, Graphic packs, the game, Graphics), which only the user can turn on: give that as a manual step when the picture should be clearer."),

        new(EmulatorKind.Azahar, "Azahar", ConfigFormat.QtIni, AzaharFile,
        [
            new("resolution_factor", Qt, "Renderer", "how finely 3D is drawn, as a multiple of the 3DS's own tiny screen; 0 suits the window, 4 is a good start on a fast PC, up to 10; higher is clearer", "0 to 10", Int(0, 10)),
            new("texture_filter", Qt, "Renderer", "texture improvement: 0 none, 1 Anime4K, 2 bicubic, 3 ScaleForce, 4 xBRZ, 5 MMPX", "0 to 5", Int(0, 5)),
            new("use_vsync", Qt, "Renderer", "wait for the screen's refresh; cures tearing", "true, false", Bool),
            new("filter_mode", Qt, "Layout", "smooth the finished picture (true) or keep sharp pixels (false)", "true, false", Bool),
            new("swap_screen", Qt, "Layout", "swap the top and bottom screens", "true, false", Bool),
            new("volume", Qt, "Audio", "volume, from 0 to 1", "0 to 1", Number(0, 1)),
        ], "Azahar runs Nintendo 3DS games, whose own screens are only 400 by 240, so a higher resolution factor makes a large difference."),

        new(EmulatorKind.Vita3K, "Vita3K", ConfigFormat.Yaml, Vita3KFile,
        [
            new("resolution-multiplier", Yml, "", "how finely the picture is drawn, as a multiple of the Vita's own 960 by 544; 2 is about 1080p, 4 is about 4K; higher is clearer and needs a faster graphics card", "0.5 to 8", Number(0.5, 8)),
            new("anisotropic-filtering", Yml, "", "sharpness of textures seen at an angle; 1 is off", "1, 2, 4, 8, 16", OneOf("1", "2", "4", "8", "16")),
            new("screen-filter", Yml, "", "how the finished picture is fitted to the screen: Nearest is sharp pixels, Bilinear soft, Bicubic a little crisper, FXAA and SMAA smooth jagged edges, FSR resizes and sharpens", "Nearest, Bilinear, Bicubic, FXAA, SMAA, FSR", OneOf("Nearest", "Bilinear", "Bicubic", "FXAA", "SMAA", "FSR")),
            new("v-sync", Yml, "", "wait for the screen's refresh; cures tearing", "true, false", Bool),
            new("high-accuracy", Yml, "", "more accurate drawing: cures some graphical faults, slower", "true, false", Bool),
            new("disable-surface-sync", Yml, "", "faster drawing that can break some effects; false is slower and more correct", "true, false", Bool),
            new("stretch_the_display_area", Yml, "", "stretch the picture to the whole screen", "true, false", Bool),
            new("fullscreen_hd_res_pixel_perfect", Yml, "", "on a 1080p or 4K screen, use an exact multiple of the Vita's picture (sharper, with thin borders)", "true, false", Bool),
            new("backend-renderer", Yml, "", "how the picture is drawn", "Vulkan, OpenGL", OneOf("Vulkan", "OpenGL")),
            new("audio-volume", Yml, "", "volume, percent", "0 to 100", Int(0, 100)),
            new("pstv-mode", Yml, "", "pretend to be a PlayStation TV, which some games use to allow a controller in place of touch", "true, false", Bool),
        ], "Vita3K runs PlayStation Vita games. A soft picture on a large screen is the resolution multiplier being 1."),
    ];

    public static EmulatorOptions? For(EmulatorKind kind) => All.FirstOrDefault(o => o.Kind == kind);

    /// <summary>Fixes for every game on a machine that one of these emulators runs.</summary>
    public static string MachineKey(string platformId) => "tweaks.emu.platform." + platformId;

    /// <summary>Fixes for one game.</summary>
    public static string GameKey(long gameId) => "tweaks.emu.game." + gameId.ToString(CultureInfo.InvariantCulture);

    /// <summary>What an emulator's file said for each setting before a fix first changed it.</summary>
    public static string BaseKey(EmulatorKind kind) => "tweaks.emu.base." + kind;

    /// <summary>The settings in force for a game: its machine's, then its own. Only allowed ones.</summary>
    public static IReadOnlyDictionary<string, string> Values(GameTweaks tweaks, EmulatorOptions options, GameRecord game)
    {
        var merged = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var key in new[] { MachineKey(game.PlatformId), GameKey(game.Id) })
        {
            foreach (var (name, value) in tweaks.Read(key))
            {
                if (options.Find(name) is { } s && s.Accepts(value))
                    merged[s.Key] = value;
            }
        }
        return merged;
    }

    /// <summary>
    /// Makes the emulator's files say what this game's fixes ask for, just before it starts. A setting changed
    /// for the first time has its old value remembered; one no fix asks for any more gets that value back.
    /// Files are only written when something in them changes.
    /// </summary>
    public static void ApplyForLaunch(LibraryDatabase db, GameTweaks tweaks, EmulatorOptions options, string installFolder, GameRecord game)
    {
        var wanted = Values(tweaks, options, game);
        var before = ReadBase(db, options.Kind);
        if (wanted.Count == 0 && before.Count == 0)
            return;
        var texts = new Dictionary<string, (string Was, string Now)>(StringComparer.OrdinalIgnoreCase);
        var changedBase = false;
        foreach (var s in options.Settings)
        {
            var path = options.Locate(installFolder, s.File);
            if (!texts.TryGetValue(path, out var text))
            {
                var read = ReadText(path);
                texts[path] = text = (read, read);
            }
            var now = ConfigText.Get(text.Now, options.Format, s.Section, s.Key);
            if (wanted.TryGetValue(s.Key, out var want))
            {
                if (!before.ContainsKey(s.Key))
                {
                    before[s.Key] = now;
                    changedBase = true;
                }
                if (now != want)
                    texts[path] = (text.Was, ConfigText.Set(text.Now, options.Format, s.Section, s.Key, want));
            }
            else if (before.Remove(s.Key, out var old))
            {
                changedBase = true;
                if (now != old)
                    texts[path] = (text.Was, ConfigText.Set(text.Now, options.Format, s.Section, s.Key, old));
            }
        }
        foreach (var (path, text) in texts)
        {
            if (text.Now == text.Was)
                continue;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text.Now, new System.Text.UTF8Encoding(false));
        }
        if (changedBase)
            db.SetSetting(BaseKey(options.Kind), before.Count == 0 ? null : JsonSerializer.Serialize(before));
    }

    private static Dictionary<string, string?> ReadBase(LibraryDatabase db, EmulatorKind kind)
    {
        try
        {
            return db.GetSetting(BaseKey(kind)) is { Length: > 0 } json
                ? JsonSerializer.Deserialize<Dictionary<string, string?>>(json) ?? []
                : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
