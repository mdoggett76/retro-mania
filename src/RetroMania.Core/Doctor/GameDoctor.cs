using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Mania.Common.Ai;
using RetroMania.Core.Ai;
using RetroMania.Core.Data;
using RetroMania.Core.Emulators;
using RetroMania.Core.Platforms;

namespace RetroMania.Core.Doctor;

/// <summary>The game a problem is about, with how it is run.</summary>
public sealed record DoctorTarget(
    GameRecord Game,
    PlatformInfo Platform,
    string EmulatorName,
    bool IsRetroArch,
    bool IsMame,
    string? Core,
    string? CoreName,
    string? ContentStem,
    IReadOnlyList<string> OtherCores)
{
    /// <summary>Whether Retro Mania can change how this game is drawn (RetroArch and MAME take its display settings).</summary>
    public bool TakesDisplay => IsRetroArch || IsMame;

    /// <summary>The emulator, when it is one that runs on its own with a settings file the assistant may change.</summary>
    public EmulatorKind? Standalone { get; init; }

    /// <summary>Where that emulator is installed; null when it is not on this PC.</summary>
    public string? EmulatorFolder { get; init; }

    /// <summary>That emulator's changeable settings; null for RetroArch, MAME and emulators with none.</summary>
    public EmulatorOptions? Options => Standalone is { } kind ? EmulatorSettings.For(kind) : null;

    /// <summary>The question is about every game on the machine, not this one: the game only stands for them.</summary>
    public bool AllGames { get; init; }
}

/// <summary>What the PC is like, where it bears on a game's speed and sound.</summary>
public sealed record PcFacts(int? ScreenHz, int? SoundChannels)
{
    /// <summary>The XInput slots (1 to 4) with a controller connected; null when not known.</summary>
    public IReadOnlyList<int>? Pads { get; init; }
}

/// <summary>
/// One change a fix makes. <paramref name="Kind"/> is "display", "retroarch", "mame" (a MAME option), "emu" (a setting
/// of an emulator that runs on its own), "option" (a core option) or "core" (use another core). <paramref name="Text"/> says it in words for the user.
/// </summary>
public sealed record DoctorChange(string Kind, string Key, string Value, string Text);

/// <summary>What the assistant makes of a problem: what to say, what to change, and what the user must do by hand.</summary>
public sealed record DoctorPlan(string Reply, IReadOnlyList<DoctorChange> Changes, IReadOnlyList<string> Steps, bool Wide)
{
    /// <summary>Every change is a RetroArch setting, so the fix can be given to every game RetroArch runs.</summary>
    public bool OnlyRetroArch => Changes.Count > 0 && Changes.All(c => c.Kind == "retroarch" && !CoreControllers.IsKey(c.Key));

    /// <summary>Whether any change can reach beyond the one game (another core is always the game's own).</summary>
    public bool CanWiden => Changes.Any(c => c.Kind != "core");
}

/// <summary>One earlier exchange about the same game, so "that didn't help" means something.</summary>
public sealed record DoctorTurn(string Problem, string Reply, IReadOnlyList<string> Changes, bool Applied);

/// <summary>What a fix replaced, so it can be put back.</summary>
public sealed class DoctorUndo
{
    internal List<(string Key, string? Value)> Settings { get; } = [];
    internal List<(string Path, string? Text)> Files { get; } = [];
    internal (string? Emulator, string? Core, string? Display)? Setup { get; set; }
}

/// <summary>
/// The Virtual Assistant's troubleshooting skill: given a game and a complaint in plain words, an AI reads how the
/// game is set up and proposes changes. It can only pick from what Retro Mania knows how to change safely: the
/// display settings, a fixed list of RetroArch settings, options the core already has, and another installed core.
/// Everything else comes back as steps for the user.
/// </summary>
public static partial class GameDoctor
{
    private static readonly string[] Shaders = ["keep", "off", "crt", "crt_light", "scanlines", "lcd"];
    private static readonly string[] Aspects = ["keep", "core", "4:3", "16:9", "fill"];

    public const string Schema = """
        {
          "type": "object",
          "additionalProperties": false,
          "properties": {
            "reply": { "type": "string" },
            "shader": { "type": "string", "enum": ["keep", "off", "crt", "crt_light", "scanlines", "lcd"] },
            "aspect": { "type": "string", "enum": ["keep", "core", "4:3", "16:9", "fill"] },
            "integer_scale": { "type": "string", "enum": ["keep", "on", "off"] },
            "bezel": { "type": "string", "enum": ["keep", "on", "off"] },
            "run_ahead": { "type": "integer" },
            "rotation": { "type": "integer" },
            "retroarch": {
              "type": "array",
              "items": {
                "type": "object",
                "additionalProperties": false,
                "properties": { "key": { "type": "string" }, "value": { "type": "string" } },
                "required": ["key", "value"]
              }
            },
            "core_options": {
              "type": "array",
              "items": {
                "type": "object",
                "additionalProperties": false,
                "properties": { "key": { "type": "string" }, "value": { "type": "string" } },
                "required": ["key", "value"]
              }
            },
            "mame": {
              "type": "array",
              "items": {
                "type": "object",
                "additionalProperties": false,
                "properties": { "key": { "type": "string" }, "value": { "type": "string" } },
                "required": ["key", "value"]
              }
            },
            "emulator": {
              "type": "array",
              "items": {
                "type": "object",
                "additionalProperties": false,
                "properties": { "key": { "type": "string" }, "value": { "type": "string" } },
                "required": ["key", "value"]
              }
            },
            "use_core": { "type": ["string", "null"] },
            "manual_steps": { "type": "array", "items": { "type": "string" } },
            "helps_all_games": { "type": "boolean" }
          },
          "required": ["reply", "shader", "aspect", "integer_scale", "bezel", "run_ahead", "rotation", "retroarch", "core_options", "mame", "emulator", "use_core", "manual_steps", "helps_all_games"]
        }
        """;

    public static string System()
    {
        var sb = new StringBuilder();
        sb.AppendLine("""
            You are the troubleshooting assistant inside Retro Mania, a Windows front end for retro game emulators.
            The user describes a problem with one game, or with every game on one machine, or how they would like
            it to look, sound or feel. You are given how the game is set up. Work out the most likely cause and answer with JSON only, matching the schema.

            You cannot run the game or see the screen. Propose the fewest changes that address what the user said,
            and change nothing that is unrelated. If the facts given don't explain the problem, say so and give the
            most likely things to try as manual_steps rather than guessing at settings.

            Fields:
            - reply: two or three short plain sentences for a non-technical user: what is probably wrong and what
              the changes below do. Do not list setting names here; the app lists the changes under your reply.
            - shader: the picture filter. "off" is sharp raw pixels; "crt" is a full old-television look; "crt_light"
              is a gentler television look; "scanlines" is thin dark lines only; "lcd" is a handheld screen grid.
              "keep" leaves it alone.
            - aspect: the picture's shape. "core" is the game's own shape, "4:3" and "16:9" force one, "fill"
              stretches to the whole screen. "keep" leaves it alone.
            - integer_scale: "on" keeps pixels evenly sized (sharper, with borders), "off" fills more of the screen.
            - bezel: the artwork around the picture, "on" or "off".
            - run_ahead: frames of run-ahead to cut input delay, 0 to 3; -1 to leave alone. Only for 8 and 16-bit machines.
            - rotation: quarter turns clockwise, 0 to 3; -1 to leave alone.
            - retroarch: RetroArch settings to change, only from the allowed list below, with a value it allows.
            - core_options: options of the game's core, only keys from the "Core options now" list, with a value
              that option really has. Never invent a key.
            - mame: MAME options to change, only from the allowed MAME list below, with a value it allows. Only
              when the emulator is MAME.
            - emulator: settings of the game's own emulator to change, only keys from the "Emulator settings you
              may change" list in the facts, with a value that list allows. Retro Mania makes these changes itself
              once the user agrees, so use this field, not manual_steps, for anything on that list.
            - use_core: another core to run this game with, only one from "Other cores installed"; otherwise null.
            - manual_steps: things the user must do themselves, each one short sentence, in order. Use these for
              anything you cannot change with the fields above: never for a setting you can change. When a controller does nothing, first say in one step what should work (which button is the
              coin, which starts) before sending the user to Windows or to menus.
            - helps_all_games: true when the cause is the PC, the emulator or the core, so the same fix would help
              the machine's other games; false when it is particular to this one game.

            Use "keep", -1, null and empty lists for everything you are not changing. Display fields (shader, aspect,
            integer_scale, bezel, run_ahead, rotation) work only where the facts say Retro Mania draws the display
            settings. The retroarch and core_options fields work only when the emulator is RetroArch.

            RetroArch settings you may change (key: meaning; allowed values):
            """);
        foreach (var s in RetroArchSettings.All)
            sb.Append("- ").Append(s.Key).Append(": ").Append(s.Meaning).Append("; ").AppendLine(s.Values);
        sb.AppendLine().AppendLine("MAME options you may change (key: meaning; allowed values):");
        foreach (var s in MameSettings.All)
            sb.Append("- ").Append(s.Key).Append(": ").Append(s.Meaning).Append("; ").AppendLine(s.Values);
        sb.AppendLine().AppendLine(MameSettings.Knowledge);
        return sb.ToString();
    }

    private static string ShaderName(ShaderChoice s) => s switch
    {
        ShaderChoice.Off => "off",
        ShaderChoice.Crt => "crt",
        ShaderChoice.CrtLight => "crt_light",
        ShaderChoice.Scanlines => "scanlines",
        ShaderChoice.Lcd => "lcd",
        _ => "RetroArch's own",
    };

    private static string AspectName(AspectChoice a) => a switch
    {
        AspectChoice.FourByThree => "4:3",
        AspectChoice.Wide => "16:9",
        AspectChoice.Fill => "fill",
        _ => "core",
    };

    /// <summary>The look the game starts with now: its own, its machine's, or the recommended one.</summary>
    public static DisplaySettings DisplayNow(DoctorTarget target, GameTweaks tweaks) =>
        DisplaySettings.FromJson(target.Game.Display) ?? tweaks.MachineDisplay(target.Platform.Id) ?? DisplaySettings.Recommended(target.Platform.Id);


    /// <summary>The options file RetroArch reads for this game: the game's own when it has one, else the core's.</summary>
    public static (string Core, string? Game) OptionFiles(RetroArchAdapter ra, DoctorTarget target)
    {
        var folder = Path.Combine(ra.ConfigFolder, target.CoreName ?? "");
        return (Path.Combine(folder, target.CoreName + ".opt"), target.ContentStem is null ? null : Path.Combine(folder, target.ContentStem + ".opt"));
    }

    private static CoreOptionsFile OptionsNow(RetroArchAdapter? ra, DoctorTarget target)
    {
        if (ra is null || !target.IsRetroArch || target.CoreName is null)
            return new CoreOptionsFile();
        var (core, game) = OptionFiles(ra, target);
        return game is not null && File.Exists(game) ? CoreOptionsFile.Load(game) : CoreOptionsFile.Load(core);
    }

    private const int MostOptions = 220;

    /// <summary>Everything the AI is told about the game and the PC. No account names, keys or folders are in it.</summary>
    public static string Facts(DoctorTarget target, RetroArchAdapter? ra, GameTweaks tweaks, PcFacts pc, IReadOnlyList<string> missingBios)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        var g = target.Game;
        sb.Append("Game: ").Append(g.Title).Append(" (").Append(target.Platform.Name);
        if (g.Year is { } year)
            sb.Append(", ").Append(year.ToString(inv));
        sb.AppendLine(")");
        sb.Append("Emulator: ").Append(target.EmulatorName);
        if (target.CoreName is not null)
            sb.Append(", core ").Append(target.CoreName);
        sb.AppendLine();
        sb.Append("Times played: ").AppendLine(g.PlayCount.ToString(inv));
        if (target.OtherCores.Count > 0)
            sb.Append("Other cores installed for this machine: ").AppendLine(string.Join(", ", target.OtherCores));
        if (missingBios.Count > 0)
            sb.Append("BIOS files missing: ").AppendLine(string.Join(", ", missingBios));

        sb.AppendLine();
        sb.AppendLine("PC:");
        if (pc.ScreenHz is { } hz)
        {
            sb.Append("- Screen refresh rate: ").Append(hz.ToString(inv)).AppendLine(" Hz");
            if (hz > 75)
                sb.AppendLine("  (Faster than a game's 50 or 60 frames a second. RetroArch keeps time by the sound, so a game that runs too fast on this screen usually has no working sound, or needs a higher video_swap_interval.)");
        }
        if (pc.SoundChannels is { } channels)
        {
            sb.Append("- Sound device channels: ").AppendLine(channels.ToString(inv));
            if (channels > 2)
                sb.AppendLine("  (A surround device. RetroArch's wasapi and xaudio drivers fail to start on it; Retro Mania already uses dsound for such a device.)");
        }

        if (pc.Pads is { } pads)
        {
            sb.Append("- Xbox-style (XInput) controllers connected right now: ")
                .AppendLine(pads.Count == 0 ? "none" : string.Join(", ", pads.Select(p => "slot " + p.ToString(inv))));
            sb.AppendLine(pads.Count == 0
                ? "  (Either no controller is switched on, or it is a PlayStation, Switch or generic pad, which does not show here.)"
                : pads.Count > 1 || pads[0] != 1
                    ? "  (More than one, or not in slot 1: the pad in the user's hands may not be the one a game treats as player 1.)"
                    : "  (This says what is connected now, not what was when the game was played.)");
        }

        if (target.IsMame)
        {
            var mine = tweaks.MameValues(g);
            sb.AppendLine();
            sb.AppendLine("MAME options now (MAME's own menu has not been used to change button assignments unless the user says so):");
            foreach (var s in MameSettings.All)
            {
                sb.Append("- ").Append(s.Key).Append(" = ").AppendLine(mine.TryGetValue(s.Key, out var set) ? set + " (set by an earlier fix)" : s.Default);
            }
        }

        if (target.AllGames)
        {
            sb.AppendLine();
            sb.Append("The user is asking about every ").Append(target.Platform.Name)
                .AppendLine(" game, not this one: the game above only stands for them. Answer for the machine as a whole and set helps_all_games true.");
        }

        if (target.Options is { } emulator)
        {
            var mine = EmulatorSettings.Values(tweaks, emulator, g);
            var file = target.EmulatorFolder is { } folder ? emulator.Now(folder) : new Dictionary<string, string>();
            sb.AppendLine();
            sb.Append("Emulator settings you may change in ").Append(emulator.Name).AppendLine(" (key: meaning; allowed values; value now):");
            foreach (var s in emulator.Settings)
            {
                sb.Append("- ").Append(s.Key).Append(": ").Append(s.Meaning).Append("; ").Append(s.Values).Append("; now ")
                    .AppendLine(mine.TryGetValue(s.Key, out var set) ? set + " (set by an earlier fix)" : file.TryGetValue(s.Key, out var has) ? has : "the emulator's default");
            }
            sb.AppendLine(emulator.Knowledge);
        }

        if (target.TakesDisplay)
        {
            var d = DisplayNow(target, tweaks);
            sb.AppendLine();
            sb.AppendLine("Retro Mania draws the display settings for this game. Now:");
            sb.Append("- shader: ").AppendLine(ShaderName(d.Shader));
            sb.Append("- aspect: ").AppendLine(AspectName(d.Aspect));
            sb.Append("- integer_scale: ").AppendLine(d.IntegerScale ? "on" : "off");
            sb.Append("- bezel: ").AppendLine(d.Bezel ? "on" : "off");
            sb.Append("- run_ahead: ").AppendLine(d.RunAhead.ToString(inv));
            sb.Append("- rotation: ").AppendLine(d.Rotation.ToString(inv));
        }
        else if (target.Options is null)
        {
            sb.AppendLine();
            sb.AppendLine("Retro Mania cannot change this emulator's settings: give manual_steps for its own menus.");
        }
        else
        {
            sb.AppendLine();
            sb.AppendLine("The display fields (shader, aspect, integer_scale, bezel, run_ahead, rotation) do not apply to this emulator: use the emulator settings above.");
        }

        if (target.IsRetroArch && ra is not null)
        {
            var mine = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var line in tweaks.RetroArchLines(g))
            {
                var eq = line.IndexOf(" = ", StringComparison.Ordinal);
                mine[line[..eq]] = line[(eq + 3)..].Trim('"');
            }
            if (CoreControllers.For(target.Core) is { Count: > 0 } kinds)
            {
                sb.AppendLine();
                sb.AppendLine("Kinds of controller this core can have in a port. Change one with the retroarch field, key input_libretro_device_p1 (port 1) or input_libretro_device_p2 (port 2), value the kind's name. Retro Mania makes this change itself, so never give it as manual_steps:");
                foreach (var k in kinds)
                    sb.Append("- ").AppendLine(k.Name);
                foreach (var port in new[] { 1, 2 })
                {
                    if (mine.TryGetValue(CoreControllers.Key(port), out var set) && CoreControllers.Find(target.Core, set) is { } now)
                        sb.Append("Port ").Append(port).Append(" is now: ").Append(now.Name).AppendLine(" (set by an earlier fix)");
                }
                sb.AppendLine(CoreControllers.Note(target.Core));
            }
            sb.AppendLine();
            sb.AppendLine("RetroArch settings now:");
            foreach (var s in RetroArchSettings.All)
            {
                var value = mine.TryGetValue(s.Key, out var changed) ? changed + " (set by an earlier fix)" : ra.ReadConfig(s.Key);
                if (!string.IsNullOrEmpty(value))
                    sb.Append("- ").Append(s.Key).Append(" = ").AppendLine(value);
            }
            var options = OptionsNow(ra, target).Lines;
            if (options.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Core options now:");
                foreach (var (key, value) in options.Take(MostOptions))
                    sb.Append("- ").Append(key).Append(" = ").AppendLine(value);
            }
        }
        return sb.ToString();
    }

    /// <summary>The complaint as the AI is given it: the facts, what has been tried in this conversation, then the user's words.</summary>
    public static string UserText(string facts, string problem, IReadOnlyList<DoctorTurn> history)
    {
        var sb = new StringBuilder(facts);
        if (history.Count > 0)
        {
            sb.AppendLine().AppendLine("Earlier in this conversation about the same game:");
            foreach (var t in history.TakeLast(4))
            {
                sb.Append("- The user said: \"").Append(t.Problem).AppendLine("\"");
                sb.Append("  You answered: ").AppendLine(t.Reply);
                if (t.Changes.Count > 0)
                    sb.Append("  Changes you proposed (").Append(t.Applied ? "the user applied them" : "not applied").Append("): ").AppendLine(string.Join("; ", t.Changes));
            }
        }
        return sb.AppendLine().Append("The user now says: ").Append(problem).ToString();
    }

    [GeneratedRegex(@"^[A-Za-z0-9_\-]{2,80}$")]
    private static partial Regex OptionKey();

    [GeneratedRegex(@"^[A-Za-z0-9 _\-\.,:%\(\)\+/x]{1,60}$")]
    private static partial Regex OptionValue();

    /// <summary>
    /// Reads the AI's JSON and keeps only what Retro Mania can safely do for this game. A change that is already
    /// so is dropped; a RetroArch setting off the allowed list becomes a step for the user.
    /// </summary>
    public static DoctorPlan Parse(string? json, DoctorTarget target, RetroArchAdapter? ra, GameTweaks tweaks)
    {
        var text = (json ?? "").Trim();
        if (text.StartsWith("```", StringComparison.Ordinal))
        {
            var first = text.IndexOf('\n', StringComparison.Ordinal);
            var last = text.LastIndexOf("```", StringComparison.Ordinal);
            if (first > 0 && last > first)
                text = text[(first + 1)..last];
        }
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(text);
        }
        catch (JsonException)
        {
            throw new AiChatException("The AI's answer wasn't one Retro Mania could read. Try describing the problem another way.");
        }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new AiChatException("The AI's answer wasn't one Retro Mania could read. Try describing the problem another way.");
            string? Str(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()?.Trim() : null;
            int Int(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : -1;
            IEnumerable<(string Key, string Value)> Pairs(string name)
            {
                if (!root.TryGetProperty(name, out var list) || list.ValueKind != JsonValueKind.Array)
                    yield break;
                foreach (var item in list.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("key", out var k) && k.ValueKind == JsonValueKind.String
                        && item.TryGetProperty("value", out var v) && v.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)
                        yield return (k.GetString()!.Trim(), (v.ValueKind == JsonValueKind.String ? v.GetString()! : v.GetRawText()).Trim().Trim('"'));
                }
            }

            var changes = new List<DoctorChange>();
            var steps = new List<string>();
            if (root.TryGetProperty("manual_steps", out var manual) && manual.ValueKind == JsonValueKind.Array)
            {
                steps.AddRange(manual.EnumerateArray().Where(s => s.ValueKind == JsonValueKind.String)
                    .Select(s => s.GetString()!.Trim()).Where(s => s.Length > 0).Take(8));
            }

            if (target.TakesDisplay)
            {
                var now = DisplayNow(target, tweaks);
                if (Str("shader") is { } shader && shader != "keep" && Shaders.Contains(shader) && shader != ShaderName(now.Shader))
                {
                    changes.Add(new("display", "shader", shader, "Picture filter: " + shader switch
                    {
                        "off" => "none (sharp pixels)",
                        "crt" => "old television",
                        "crt_light" => "light television look",
                        "scanlines" => "scanlines only",
                        _ => "handheld screen grid",
                    }));
                }
                if (Str("aspect") is { } aspect && aspect != "keep" && Aspects.Contains(aspect) && aspect != AspectName(now.Aspect))
                {
                    changes.Add(new("display", "aspect", aspect, "Picture shape: " + aspect switch
                    {
                        "core" => "the game's own",
                        "fill" => "stretched to fill the screen",
                        _ => aspect,
                    }));
                }
                if (Str("integer_scale") is "on" or "off" && Str("integer_scale") == "on" != now.IntegerScale)
                    changes.Add(new("display", "integer_scale", Str("integer_scale")!, now.IntegerScale ? "Even pixel sizes: off (fills more of the screen)" : "Even pixel sizes: on (sharper, with borders)"));
                if (Str("bezel") is "on" or "off" && Str("bezel") == "on" != now.Bezel)
                    changes.Add(new("display", "bezel", Str("bezel")!, now.Bezel ? "Artwork around the picture: off" : "Artwork around the picture: on"));
                if (Int("run_ahead") is >= 0 and <= 3 and var ahead && ahead != now.RunAhead)
                    changes.Add(new("display", "run_ahead", ahead.ToString(CultureInfo.InvariantCulture), ahead == 0 ? "Run-ahead: off" : $"Run-ahead: {ahead} frame{(ahead == 1 ? "" : "s")} (less input delay)"));
                if (Int("rotation") is >= 0 and <= 3 and var turns && turns != (now.Rotation & 3))
                    changes.Add(new("display", "rotation", turns.ToString(CultureInfo.InvariantCulture), turns == 0 ? "Picture turned: not at all" : $"Picture turned: {turns * 90} degrees clockwise"));
            }

            if (target.IsRetroArch)
            {
                var inForce = tweaks.RetroArchLines(target.Game).ToHashSet(StringComparer.Ordinal);
                foreach (var (key, raw) in Pairs("retroarch").Take(10))
                {
                    var value = raw.ToLowerInvariant();
                    // The kind of controller in a port: only one the game's core has, by its name or number.
                    if (CoreControllers.IsKey(key) && CoreControllers.Find(target.Core, raw) is { } kind)
                    {
                        var number = kind.Value.ToString(global::System.Globalization.CultureInfo.InvariantCulture);
                        if (!inForce.Contains($"{key} = \"{number}\"") && !changes.Any(c => c.Kind == "retroarch" && c.Key == key))
                            changes.Add(new("retroarch", key, number, $"Controller in port {key[^1]}: {kind.Name}"));
                        continue;
                    }
                    if (!RetroArchSettings.IsAllowed(key, value))
                    {
                        if (OptionKey().IsMatch(key) && OptionValue().IsMatch(raw))
                            steps.Add($"In RetroArch's own settings, set {key} to {raw}.");
                        continue;
                    }
                    if (inForce.Contains($"{key} = \"{value}\"") || changes.Any(c => c.Kind == "retroarch" && c.Key == key))
                        continue;
                    if (!inForce.Any(l => l.StartsWith(key + " = ", StringComparison.Ordinal)) && ra?.ReadConfig(key) == value)
                        continue;
                    var meaning = RetroArchSettings.All.First(s => s.Key == key).Meaning;
                    var semi = meaning.IndexOf(';', StringComparison.Ordinal);
                    changes.Add(new("retroarch", key, value, $"RetroArch {key}: {value} ({(semi > 0 ? meaning[..semi] : meaning)})"));
                }

                var options = OptionsNow(ra, target);
                foreach (var (key, value) in Pairs("core_options").Take(10))
                {
                    if (!options.Has(key) || !OptionValue().IsMatch(value))
                        continue;
                    if (options.Get(key) == value || changes.Any(c => c.Kind == "option" && c.Key == key))
                        continue;
                    changes.Add(new("option", key, value, $"{target.CoreName} option {key}: {value} (was {options.Get(key)})"));
                }

                if (Str("use_core") is { Length: > 0 } core && core != target.Core)
                {
                    var match = target.OtherCores.FirstOrDefault(c => c.Equals(core, StringComparison.OrdinalIgnoreCase)
                        || (ra?.CoreDisplayName(c).Equals(core, StringComparison.OrdinalIgnoreCase) ?? false));
                    if (match is not null)
                        changes.Add(new("core", "core", match, $"Run this game with the {ra?.CoreDisplayName(match) ?? match} core (this game only)"));
                }
            }

            if (target.IsMame)
            {
                var inForce = tweaks.MameValues(target.Game);
                foreach (var (rawKey, raw) in Pairs("mame").Take(8))
                {
                    var key = rawKey.TrimStart('-').ToLowerInvariant();
                    var value = raw.ToLowerInvariant() switch { "true" or "on" or "yes" => "1", "false" or "off" or "no" => "0", var v => v };
                    if (MameSettings.Find(key) is not { } setting || !setting.Accepts(value))
                    {
                        if (OptionKey().IsMatch(key) && OptionValue().IsMatch(raw))
                            steps.Add($"In MAME's own settings, set {key} to {raw}.");
                        continue;
                    }
                    var now = inForce.GetValueOrDefault(key, setting.Default);
                    if (now == value || changes.Any(c => c.Kind == "mame" && c.Key == key))
                        continue;
                    var semi = setting.Meaning.IndexOfAny([';', ':']);
                    changes.Add(new("mame", key, value, $"MAME {key}: {value} ({(semi > 0 ? setting.Meaning[..semi] : setting.Meaning)})"));
                }
            }

            if (target.Options is { } emulator)
            {
                var inForce = EmulatorSettings.Values(tweaks, emulator, target.Game);
                var file = target.EmulatorFolder is { } folder ? emulator.Now(folder) : new Dictionary<string, string>();
                foreach (var (key, raw) in Pairs("emulator").Take(10))
                {
                    if (emulator.Find(key) is not { } setting || setting.Spelt(raw) is not { } value)
                    {
                        if (OptionValue().IsMatch(key) && OptionValue().IsMatch(raw))
                            steps.Add($"In {emulator.Name}'s own settings, set {key} to {raw}.");
                        continue;
                    }
                    var now = inForce.TryGetValue(setting.Key, out var set) ? set : file.GetValueOrDefault(setting.Key);
                    if (now == value || changes.Any(c => c.Kind == "emu" && c.Key == setting.Key))
                        continue;
                    var semi = setting.Meaning.IndexOfAny([';', ':', ',']);
                    changes.Add(new("emu", setting.Key, value, $"{emulator.Name} {setting.Key}: {value} ({(semi > 0 ? setting.Meaning[..semi] : setting.Meaning)})"));
                }
            }

            var reply = Str("reply") is { Length: > 0 } r ? r : "Here is what I would try.";
            if (changes.Count == 0 && steps.Count == 0 && !reply.Contains('?', StringComparison.Ordinal))
                reply += " I couldn't find a setting to change for this, so nothing has been altered.";
            return new DoctorPlan(reply, changes, steps, root.TryGetProperty("helps_all_games", out var wide) && wide.ValueKind == JsonValueKind.True);
        }
    }

    /// <summary>Asks the AI about a problem with a game.</summary>
    public static async Task<DoctorPlan> AskAsync(IAiJson ai, DoctorTarget target, RetroArchAdapter? ra, GameTweaks tweaks, PcFacts pc,
        IReadOnlyList<string> missingBios, string problem, IReadOnlyList<DoctorTurn> history, CancellationToken ct)
    {
        var facts = Facts(target, ra, tweaks, pc, missingBios);
        var json = await ai.AskAsync(System(), UserText(facts, problem, history), "game_fix", Schema, ct).ConfigureAwait(false);
        return Parse(json, target, ra, tweaks);
    }

    private static DisplaySettings With(DisplaySettings d, DoctorChange c) => c.Key switch
    {
        "shader" => d with
        {
            Shader = c.Value switch
            {
                "off" => ShaderChoice.Off,
                "crt" => ShaderChoice.Crt,
                "crt_light" => ShaderChoice.CrtLight,
                "scanlines" => ShaderChoice.Scanlines,
                _ => ShaderChoice.Lcd,
            },
        },
        "aspect" => d with
        {
            Aspect = c.Value switch
            {
                "4:3" => AspectChoice.FourByThree,
                "16:9" => AspectChoice.Wide,
                "fill" => AspectChoice.Fill,
                _ => AspectChoice.Core,
            },
        },
        "integer_scale" => d with { IntegerScale = c.Value == "on" },
        "bezel" => d with { Bezel = c.Value == "on" },
        "run_ahead" => d with { RunAhead = int.Parse(c.Value, CultureInfo.InvariantCulture) },
        "rotation" => d with { Rotation = int.Parse(c.Value, CultureInfo.InvariantCulture) },
        _ => d,
    };

    private static void WriteFile(string path, string text, DoctorUndo undo)
    {
        undo.Files.Add((path, File.Exists(path) ? File.ReadAllText(path) : null));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, new UTF8Encoding(false));
    }

    /// <summary>
    /// Makes the changes for one game, its machine's games or every RetroArch game. Returns what to put back.
    /// A game's own display settings win over its machine's, so a machine-wide look does not reach a game that
    /// has its own. Another core is always the one game's.
    /// </summary>
    public static DoctorUndo Apply(LibraryDatabase db, GameTweaks tweaks, RetroArchAdapter? ra, DoctorTarget target,
        IReadOnlyList<DoctorChange> changes, FixScope scope)
    {
        var undo = new DoctorUndo();
        var game = target.Game;
        string? display = game.Display, core = game.Core;

        var looks = changes.Where(c => c.Kind == "display").ToList();
        if (looks.Count > 0 && scope != FixScope.Emulator)
        {
            if (scope == FixScope.Game)
            {
                display = looks.Aggregate(DisplayNow(target, tweaks), With).ToJson();
            }
            else
            {
                var key = GameTweaks.DisplayKey(target.Platform.Id);
                var machine = looks.Aggregate(tweaks.MachineDisplay(target.Platform.Id) ?? DisplaySettings.Recommended(target.Platform.Id), With);
                undo.Settings.Add((key, db.GetSetting(key)));
                db.SetSetting(key, machine == DisplaySettings.Recommended(target.Platform.Id) ? null : machine.ToJson());
                // This game too, when it has settings of its own that would otherwise hide the machine's.
                if (DisplaySettings.FromJson(game.Display) is { } own)
                    display = looks.Aggregate(own, With).ToJson();
            }
        }

        var settings = changes.Where(c => c.Kind == "retroarch"
            && (RetroArchSettings.IsAllowed(c.Key, c.Value) || (CoreControllers.IsKey(c.Key) && CoreControllers.Find(target.Core, c.Value) is not null))).ToList();
        if (settings.Count > 0)
        {
            var key = GameTweaks.KeyFor(scope, game);
            undo.Settings.Add((key, db.GetSetting(key)));
            var values = new Dictionary<string, string>(tweaks.Read(key), StringComparer.Ordinal);
            foreach (var c in settings)
                values[c.Key] = c.Value;
            tweaks.Write(key, values);
        }

        // MAME runs one machine's games, so "all of the machine's games" and "all of MAME's" are the same thing.
        var mame = changes.Where(c => c.Kind == "mame" && MameSettings.IsAllowed(c.Key, c.Value)).ToList();
        if (mame.Count > 0)
        {
            var key = scope == FixScope.Game ? GameTweaks.MameGameKey(game.Id) : GameTweaks.MameKey;
            undo.Settings.Add((key, db.GetSetting(key)));
            var values = new Dictionary<string, string>(tweaks.Read(key), StringComparer.Ordinal);
            foreach (var c in mame)
                values[c.Key] = c.Value;
            tweaks.Write(key, values);
        }

        // An emulator that runs on its own: the fix is kept here and written into its file when a game starts.
        var emu = changes.Where(c => c.Kind == "emu" && target.Options?.Find(c.Key)?.Accepts(c.Value) == true).ToList();
        if (emu.Count > 0)
        {
            var key = scope == FixScope.Game ? EmulatorSettings.GameKey(game.Id) : EmulatorSettings.MachineKey(game.PlatformId);
            undo.Settings.Add((key, db.GetSetting(key)));
            var values = new Dictionary<string, string>(tweaks.Read(key), StringComparer.Ordinal);
            foreach (var c in emu)
                values[c.Key] = c.Value;
            tweaks.Write(key, values);
        }

        var options = changes.Where(c => c.Kind == "option").ToList();
        if (options.Count > 0 && scope != FixScope.Emulator && ra is not null && target.CoreName is not null)
        {
            var (coreFile, gameFile) = OptionFiles(ra, target);
            // RetroArch reads a game's own options file in place of the core's, so one that exists is changed as
            // well as the core's for a machine-wide fix; for one game it is made from the core's.
            var files = scope == FixScope.Game ? [gameFile ?? coreFile]
                : gameFile is not null && File.Exists(gameFile) ? new[] { coreFile, gameFile } : [coreFile];
            foreach (var path in files)
            {
                var file = CoreOptionsFile.Load(File.Exists(path) ? path : coreFile);
                foreach (var c in options)
                    file.Set(c.Key, c.Value);
                WriteFile(path, file.ToString(), undo);
            }
        }

        // Another core is one game's own choice, so it is not made when the question was about the whole machine.
        if (changes.FirstOrDefault(c => c.Kind == "core") is { } other && !target.AllGames)
            core = other.Value;

        if (display != game.Display || core != game.Core)
        {
            undo.Setup = (game.Emulator, game.Core, game.Display);
            db.SaveGameSetup(game.Id, game.Emulator, core, display);
            game.Core = core;
            game.Display = display;
        }
        return undo;
    }

    /// <summary>Puts back what a fix replaced.</summary>
    public static void Undo(LibraryDatabase db, GameRecord game, DoctorUndo undo)
    {
        foreach (var (key, value) in undo.Settings)
            db.SetSetting(key, value);
        foreach (var (path, text) in undo.Files)
        {
            if (text is null)
                File.Delete(path);
            else
                File.WriteAllText(path, text, new UTF8Encoding(false));
        }
        if (undo.Setup is { } setup)
        {
            db.SaveGameSetup(game.Id, setup.Emulator, setup.Core, setup.Display);
            game.Core = setup.Core;
            game.Display = setup.Display;
        }
    }

    /// <summary>
    /// Takes away every fix kept in Retro Mania's library that reaches this game: its own, its machine's and
    /// RetroArch-wide settings, and the machine's look. Core option files and the game's own Game Settings stay.
    /// </summary>
    public static DoctorUndo RemoveEarlier(LibraryDatabase db, GameRecord game)
    {
        var undo = new DoctorUndo();
        foreach (var key in new[]
                 {
                     GameTweaks.GameKey(game.Id), GameTweaks.MachineKey(game.PlatformId), GameTweaks.EmulatorKey, GameTweaks.DisplayKey(game.PlatformId),
                     GameTweaks.MameGameKey(game.Id), GameTweaks.MameKey,
                     EmulatorSettings.GameKey(game.Id), EmulatorSettings.MachineKey(game.PlatformId),
                 })
        {
            if (db.GetSetting(key) is { Length: > 0 } value)
            {
                undo.Settings.Add((key, value));
                db.SetSetting(key, null);
            }
        }
        return undo;
    }

    [GeneratedRegex(@"no sound|no audio|silent|\bsound\b.*\b(crackl|stutter|wrong|delay|lag|out of sync)|crackl|too fast|too slow|runs? (very |really |way )?(fast|slow)|slow ?down|stutter|\blag(s|gy|ging)?\b|judder|tearing|\btears?\b|flicker|black screen|blank screen|won'?t (start|load|run|launch|boot|work)|doesn'?t (start|load|run|launch|boot|work)|not working|crash|freez|\bhangs?\b|glitch|blurry|blurred|too sharp|pixelated|kempston|joystick|gamepad|clearer|sharper|crisper|look(s)? (better|nicer|soft|fuzzy)|resolution|upscal|scanline|\bfilter\b|\bshader\b|stretched|squashed|aspect|wrong (shape|size|way up)|upside down|sideways|\bbezel\b|input (lag|delay)|controls? (don'?t|not|aren'?t)|\b(problem|issue|trouble|wrong|fix|broken)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ProblemWords();

    /// <summary>
    /// The machine a question names ("on the Vita", "my PS2 games", "in Dolphin"), when it names exactly one way
    /// of saying a machine; the longest name found wins. Null when none is named.
    /// </summary>
    public static PlatformInfo? MachineNamed(string question)
    {
        var text = question.ToLowerInvariant();
        PlatformInfo? best = null;
        var length = 0;
        void Try(string name, PlatformInfo? platform)
        {
            if (platform is not null && name.Length > length && name.Length >= 2 && HasWord(text, name.ToLowerInvariant()))
                (best, length) = (platform, name.Length);
        }
        foreach (var p in PlatformCatalog.All)
        {
            if (p.IsReading || p.IsStore)
                continue;
            Try(p.Name, p);
            foreach (var alias in p.FolderAliases)
                Try(alias, p);
        }
        foreach (var (name, id) in Lists.ListPrompt.Aliases)
            Try(name, PlatformCatalog.Find(id));
        // An emulator that runs one machine names that machine.
        foreach (var o in EmulatorSettings.All)
        {
            var runs = PlatformCatalog.All.Where(p => p.Emulator == o.Kind).ToList();
            if (runs.Count == 1)
                Try(o.Name.Split(' ')[0], runs[0]);
        }
        return best;
    }

    private static bool HasWord(string text, string word)
    {
        for (var at = text.IndexOf(word, StringComparison.Ordinal); at >= 0; at = text.IndexOf(word, at + 1, StringComparison.Ordinal))
        {
            var end = at + word.Length;
            if ((at == 0 || !char.IsLetterOrDigit(text[at - 1])) && (end == text.Length || !char.IsLetterOrDigit(text[end])))
                return true;
        }
        return false;
    }

    /// <summary>Whether a question reads as trouble with a game, or a wish to change how one looks or runs.</summary>
    public static bool LooksLikeProblem(string question) => ProblemWords().IsMatch(question);
}
