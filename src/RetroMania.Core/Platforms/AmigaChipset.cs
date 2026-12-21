using System.Text.RegularExpressions;

namespace RetroMania.Core.Platforms;

/// <summary>
/// Which Amiga graphics chips a game was made for. OCS is the original set (A500, A1000, A2000), ECS the
/// revised one (A500 Plus, A600, A3000) and AGA the later one (A1200, A4000, CD32). An AGA game needs an AGA
/// machine; OCS and ECS games run on almost anything.
/// </summary>
public static partial class AmigaChipset
{
    public const string Ocs = "OCS";
    public const string Ecs = "ECS";
    public const string Aga = "AGA";

    [GeneratedRegex(@"(?<![A-Za-z0-9])(AGA|ECS|OCS)(?![A-Za-z0-9])")]
    private static partial Regex Tag();

    /// <summary>
    /// The chipset a game says it is for. ROM sets write "(AGA)", "(ECS)" or "(OCS)" in the name, and leave it
    /// out for the ordinary A500 game, which is taken as OCS. An Amiga Forever package names the machine it runs on.
    /// </summary>
    /// <param name="names">The game's tags, its database name and its file name: whichever are known.</param>
    /// <param name="rp9System">The machine in an .rp9 package's manifest ("a-1200"), when the game is one.</param>
    public static string Of(IEnumerable<string?> names, string? rp9System = null)
    {
        string? found = null;
        foreach (var name in names)
        {
            if (name is null)
                continue;
            foreach (Match m in Tag().Matches(name))
            {
                // A name can carry two ("(AGA)" on an ECS-compatible re-release): the most demanding wins.
                if (m.Value == Aga)
                    return Aga;
                found = m.Value == Ecs || found == Ecs ? Ecs : Ocs;
            }
        }
        if (found is not null)
            return found;
        return rp9System?.ToLowerInvariant() switch
        {
            "a-1200" or "a-4000" or "a-4xxx" or "a-cd32" or "a-walker" => Aga,
            "a-500plus" or "a-600" or "a-3000" => Ecs,
            _ => Ocs,
        };
    }

    /// <summary>What to show for a stored value: OCS and ECS games are shown as one group unless ECS is known.</summary>
    public static string Label(string chipset) => chipset == Ocs ? "OCS/ECS" : chipset;
}
