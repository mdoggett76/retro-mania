using System.Globalization;
using System.Text.Json;
using Mania.Common.Ai.Skills;
using RetroMania.Core.Data;
using RetroMania.Core.Platforms;

namespace RetroMania.Core.Doctor;

/// <summary>The settings of one emulator that the assistant may change, and where its settings files are.</summary>
public sealed record EmulatorOptions(
    EmulatorKind Kind, string Name, ConfigFormat Format, Func<string, string, string> Locate, IReadOnlyList<SkillSetting> Settings, string Knowledge)
{
    /// <summary>The topic of the Retro Support skill that is about this emulator.</summary>
    public string SkillPart => Kind.ToString().ToLowerInvariant();

    public SkillSetting? Find(string key) => Settings.FirstOrDefault(s => s.Key.Equals(key, StringComparison.OrdinalIgnoreCase));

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
/// Xenia, xemu, Cemu, Azahar and Vita3K), from the Retro Support skill: picture quality, timing and volume, each with the values it may take.
/// No paths, accounts, network or button assignments. A fix is kept in Retro Mania's library and written into
/// the emulator's file when a game starts; what the file said before is remembered and put back when the fix goes.
/// </summary>
public static class EmulatorSettings
{
    /// <summary>The value as the file wants it, when it is allowed in some spelling ("true" for "True"); null when it is not.</summary>
    public static string? Spelt(this SkillSetting setting, string value)
    {
        value = value.Trim();
        if (value.Length == 0)
            return null;
        return new[] { value, value.ToLowerInvariant(), char.ToUpperInvariant(value[0]) + value[1..].ToLowerInvariant(), value.ToUpperInvariant() }
            .FirstOrDefault(setting.Accepts);
    }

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

    public static IReadOnlyList<EmulatorOptions> All { get; } =
    [
        From("dolphin", EmulatorKind.Dolphin, ConfigFormat.Ini, DolphinFile),
        From("pcsx2", EmulatorKind.Pcsx2, ConfigFormat.Ini, Pcsx2File),
        From("rpcs3", EmulatorKind.Rpcs3, ConfigFormat.Yaml, Rpcs3File),
        From("xenia", EmulatorKind.Xenia, ConfigFormat.Toml, XeniaFile),
        From("xemu", EmulatorKind.Xemu, ConfigFormat.Toml, XemuFile),
        From("cemu", EmulatorKind.Cemu, ConfigFormat.Xml, CemuFile),
        From("azahar", EmulatorKind.Azahar, ConfigFormat.QtIni, AzaharFile),
        From("vita3k", EmulatorKind.Vita3K, ConfigFormat.Yaml, Vita3KFile),
    ];

    /// <summary>An emulator as the Retro Support skill has it: a topic with what the AI should know, and an action with the settings.</summary>
    private static EmulatorOptions From(string id, EmulatorKind kind, ConfigFormat format, Func<string, string, string> locate)
    {
        var topic = GameDoctor.Skill.Part(id);
        return new(kind, topic.Title, format, locate, GameDoctor.Skill.Part(id + "-settings").Settings, topic.Text);
    }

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
