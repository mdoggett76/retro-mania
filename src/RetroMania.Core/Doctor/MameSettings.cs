using Mania.Common.Ai.Skills;

namespace RetroMania.Core.Doctor;

/// <summary>
/// The MAME options the assistant may change, each with the values it may take, from the Retro Support skill. They are
/// added to MAME's command line when a game starts; MAME's own files (mame.ini, its cfg folder) are never written. No
/// paths, no cheats and no button assignments: anything else an AI asks for is shown to the user as a step to do by hand.
/// </summary>
public static class MameSettings
{
    public static IReadOnlyList<SkillSetting> All { get; } = GameDoctor.Skill.Part("mame-settings").Settings;

    private static readonly Dictionary<string, SkillSetting> ByKey = All.ToDictionary(s => s.Key, StringComparer.Ordinal);

    public static bool IsAllowed(string key, string value) => ByKey.TryGetValue(key, out var s) && s.Accepts(value);

    public static SkillSetting? Find(string key) => ByKey.GetValueOrDefault(key);

    /// <summary>The option as MAME's command line takes it. One that is on or off is "-name" or "-noname", with no value after it.</summary>
    public static IEnumerable<string> Args(this SkillSetting option, string value) =>
        option.Choices is ["0", "1"] ? [value == "1" ? "-" + option.Key : "-no" + option.Key] : ["-" + option.Key, value];
}
