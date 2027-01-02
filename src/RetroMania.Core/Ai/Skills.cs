using Mania.Common.Ai.Skills;
using Mania.Common.Suite;

namespace RetroMania.Core.Ai;

/// <summary>Retro Mania's skills, from the common library, with what the user added to them as it is at this moment.</summary>
internal static class Skills
{
    public static AiSkill Now(string skill) => SkillLibrary.Get(AiSetup.Program, skill, SharedFolder.Default);
}
