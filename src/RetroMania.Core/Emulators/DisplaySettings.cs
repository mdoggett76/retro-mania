using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RetroMania.Core.Emulators;

/// <summary>A look for the picture. Each maps to a RetroArch shader preset that ships with RetroArch.</summary>
public enum ShaderChoice
{
    /// <summary>Leave RetroArch's own shader setting alone.</summary>
    Unchanged,
    Off,
    Crt,
    CrtLight,
    Scanlines,
    Lcd,
}

public enum AspectChoice
{
    Core,
    FourByThree,
    Wide,
    Fill,
}

/// <summary>
/// How a game is drawn. Each platform has a recommended preset; a game can override any part.
/// Applied to RetroArch through the per-launch config, so the user's own RetroArch setup never changes.
/// </summary>
public sealed record DisplaySettings
{
    public ShaderChoice Shader { get; init; } = ShaderChoice.Unchanged;
    public bool IntegerScale { get; init; }
    public AspectChoice Aspect { get; init; } = AspectChoice.Core;

    /// <summary>Quarter turns clockwise, 0 to 3. Vertical arcade games use 1 or 3.</summary>
    public int Rotation { get; init; }

    /// <summary>Frames of run-ahead to hide input lag, 0 to switch it off.</summary>
    public int RunAhead { get; init; }

    /// <summary>MAME: show the cabinet's bezel and backdrop artwork when the game has some.</summary>
    public bool Bezel { get; init; } = true;

    private static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static DisplaySettings? FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        try
        {
            return JsonSerializer.Deserialize<DisplaySettings>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static readonly HashSet<string> Crt240p =
        ["nes", "snes", "megadrive", "mastersystem", "32x", "segacd", "pce", "atari2600", "amiga", "cd32", "c64", "arcade",
         "pcecd", "sg1000", "atari5200", "atari7800", "atari800", "atarist", "vic20", "neogeocd", "colecovision", "intellivision",
         "odyssey2", "channelf", "msx", "zxspectrum", "amstradcpc", "x68000"];

    private static readonly HashSet<string> Crt3D = ["n64", "psx", "saturn", "jaguar", "3do"];

    private static readonly HashSet<string> Lcd = ["gb", "gbc", "gba", "gamegear", "lynx", "pokemini", "ngp", "ngpc", "wonderswan", "wonderswancolor", "psp"];

    private static readonly HashSet<string> RunAheadFriendly =
        ["nes", "snes", "megadrive", "mastersystem", "pce", "atari2600", "gb", "gbc", "gamegear", "sg1000", "colecovision", "atari7800"];

    /// <summary>
    /// The recommended look: a CRT shader and whole-number scaling for 240p consoles and computers,
    /// a lighter CRT for 3D consoles of that era, an LCD grid for handhelds, nothing for 480p consoles.
    /// One frame of run-ahead for 8 and 16-bit systems.
    /// </summary>
    public static DisplaySettings Recommended(string platformId) => new()
    {
        Shader = Crt240p.Contains(platformId) ? ShaderChoice.Crt
            : Crt3D.Contains(platformId) ? ShaderChoice.CrtLight
            : Lcd.Contains(platformId) ? ShaderChoice.Lcd
            : ShaderChoice.Off,
        IntegerScale = Crt240p.Contains(platformId) || Lcd.Contains(platformId),
        RunAhead = RunAheadFriendly.Contains(platformId) ? 1 : 0,
    };

    /// <summary>
    /// A look chosen for every game on a machine in place of the recommended one (the assistant sets one when a
    /// fix is given to all of a machine's games), or null. Set once by the app.
    /// </summary>
    public static Func<string, DisplaySettings?>? MachineChoice { get; set; }

    /// <summary>What a machine's games start with when they have no settings of their own.</summary>
    public static DisplaySettings Default(string platformId) => MachineChoice?.Invoke(platformId) ?? Recommended(platformId);

    /// <summary>The settings a game launches with: its own, or its machine's.</summary>
    public static DisplaySettings For(string platformId, string? gameJson) => FromJson(gameJson) ?? Default(platformId);

    /// <summary>
    /// MAME command-line options for this look, for this launch only. Shaders use MAME's own BGFX
    /// chains, so the video output switches to BGFX whenever a shader is chosen.
    /// </summary>
    public IEnumerable<string> MameArgs()
    {
        var chain = Shader switch
        {
            ShaderChoice.Crt => "crt-geom-deluxe",
            ShaderChoice.CrtLight => "crt-geom",
            ShaderChoice.Scanlines => "hlsl",
            ShaderChoice.Lcd => "lcd-grid",
            ShaderChoice.Off => "unfiltered",
            _ => null,
        };
        if (chain is not null)
        {
            yield return "-video";
            yield return "bgfx";
            yield return "-bgfx_screen_chains";
            yield return chain;
        }
        yield return IntegerScale ? "-nounevenstretch" : "-unevenstretch";
        yield return Aspect == AspectChoice.Fill ? "-nokeepaspect" : "-keepaspect";
        switch (Rotation & 3)
        {
            case 1:
                yield return "-ror";
                break;
            case 2:
                yield return "-flipx";
                yield return "-flipy";
                break;
            case 3:
                yield return "-rol";
                break;
        }
        if (!Bezel)
        {
            // Every machine has built-in "Screen 0 ..." views; picking one hides the artwork.
            yield return "-view";
            yield return "Screen";
        }
    }

    /// <summary>Shader preset path relative to RetroArch's shaders folder, for slang (Vulkan, D3D) or GLSL (OpenGL).</summary>
    public static string? ShaderPreset(ShaderChoice shader, bool glsl) => shader switch
    {
        ShaderChoice.Crt => glsl ? "shaders_glsl/crt/crt-easymode.glslp" : "shaders_slang/crt/crt-guest-advanced-fast.slangp",
        ShaderChoice.CrtLight => glsl ? "shaders_glsl/crt/zfast-crt.glslp" : "shaders_slang/crt/zfast-crt.slangp",
        ShaderChoice.Scanlines => glsl ? "shaders_glsl/scanlines/scanline.glslp" : "shaders_slang/scanlines/scanline.slangp",
        ShaderChoice.Lcd => glsl ? "shaders_glsl/handheld/lcd-grid-v2.glslp" : "shaders_slang/handheld/lcd-grid-v2.slangp",
        _ => null,
    };

    /// <summary>RetroArch config lines for this look. The shader itself is passed with --set-shader.</summary>
    public IEnumerable<string> RetroArchLines()
    {
        static string B(bool v) => v ? "\"true\"" : "\"false\"";
        if (Shader == ShaderChoice.Off)
            yield return "video_shader_enable = \"false\"";
        else if (Shader != ShaderChoice.Unchanged)
            yield return "video_shader_enable = \"true\"";
        yield return $"video_scale_integer = {B(IntegerScale)}";
        // RetroArch's aspect_ratio_index: 0 is 4:3, 1 is 16:9, 22 is "core provided", 24 is "full".
        var aspect = Aspect switch { AspectChoice.FourByThree => 0, AspectChoice.Wide => 1, AspectChoice.Fill => 24, _ => 22 };
        yield return $"aspect_ratio_index = \"{aspect.ToString(CultureInfo.InvariantCulture)}\"";
        yield return $"video_rotation = \"{(Rotation & 3).ToString(CultureInfo.InvariantCulture)}\"";
        yield return $"run_ahead_enabled = {B(RunAhead > 0)}";
        if (RunAhead > 0)
        {
            yield return $"run_ahead_frames = \"{RunAhead.ToString(CultureInfo.InvariantCulture)}\"";
            yield return "run_ahead_secondary_instance = \"true\"";
        }
    }
}
