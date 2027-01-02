using Mania.Common.Ai.Skills;

namespace RetroMania.Core.Doctor;

/// <summary>
/// The MAME options the assistant may change, each with the values it may take, from the Retro Support skill. They are
/// added to MAME's command line when a game starts; MAME's own files (mame.ini, its cfg folder) are never written. No
/// paths, no cheats and no button assignments: anything else an AI asks for is shown to the user as a step to do by hand.
/// </summary>
public static class MameSettings
{
    /// <summary>As they are in the skill at this moment, the user's own among them.</summary>
    public static IReadOnlyList<SkillSetting> All => In(GameDoctor.SkillNow);

    public static IReadOnlyList<SkillSetting> In(AiSkill skill) => skill.Settings("mame-settings");

    public static bool IsAllowed(string key, string value) => All.Takes(key, value);

    public static bool IsOnOff(this SkillSetting option) => option.Choices is ["0", "1"] or ["1", "0"];

    /// <summary>The option as MAME's command line takes it. One that is on or off is "-name" or "-noname", with no value after it.</summary>
    public static IEnumerable<string> Args(this SkillSetting option, string value) =>
        option.IsOnOff() ? [value == "1" ? "-" + option.Key : "-no" + option.Key] : ["-" + option.Key, value];
}
