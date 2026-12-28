namespace RetroMania.Core.Mame;

/// <summary>What to leave out when importing arcade games. Changeable later, then the import runs again.</summary>
public sealed record MameFilters
{
    public bool HideNotWorking { get; init; } = true;
    public bool HideImperfect { get; init; }
    public bool HideClones { get; init; } = true;
    public bool HideIncomplete { get; init; } = true;
    public bool HideMechanical { get; init; } = true;
    public bool HideCasino { get; init; } = true;
    public bool HideMahjong { get; init; } = true;
    public bool HideQuiz { get; init; }
    public bool HideMature { get; init; } = true;

    /// <summary>MAME also emulates consoles, computers, handhelds and calculators; those aren't arcade games.</summary>
    public bool HideNonArcade { get; init; } = true;

    public bool HideVertical { get; init; }
    public bool HideHorizontal { get; init; }

    /// <summary>catver.ini's categories for things that aren't arcade games. "Tabletop" is not here: it is mahjong, cards and board games in arcade cabinets.</summary>
    private static readonly string[] NonArcade =
    [
        "Game Console", "Handheld", "Computer", "Calculator", "System", "Utilities", "Board Game", "Electromechanical",
        "Misc.", "Music / Instruments", "Musical Instrument", "Music Player", "Tablet", "Telephone", "Printer", "Device", "Watch",
        "Medical Equipment", "Home Mahjong", "Digital Camera", "Digital Simulator", "Player", "Radio", "Road Indicator", "Robot",
        "TV Bundle", "Non Arcade",
    ];

    /// <summary>
    /// catver.ini's categories for fruit machines and casino games. Most card, bingo, roulette and betting games
    /// are under "Gambling"; "Medal Game" is the Japanese token kind: coin pushers and betting games.
    /// </summary>
    private static readonly string[] Casino = ["Slot Machine", "Casino", "Gambling", "Medal Game"];

    /// <summary>
    /// True when a category is one of the kinds that aren't arcade games. Whole names are compared, so "Tablet"
    /// doesn't take "Tabletop" with it; and a "Misc." under a real genre ("Shooter / Misc.") is still that genre.
    /// </summary>
    private static bool IsNonArcade(string category)
    {
        var parts = category.Replace("* Mature *", "", StringComparison.Ordinal).Split(" / ", StringSplitOptions.TrimEntries);
        static bool Is(string part, string name) => part == name || part.StartsWith(name + " ", StringComparison.Ordinal)
            || part.StartsWith(name + "/", StringComparison.Ordinal);
        return NonArcade.Any(n => Is(parts[0], n) || (n != "Misc." && parts.Skip(1).Any(p => Is(p, n))));
    }

    /// <summary>Why a machine is left out, or null to import it.</summary>
    public string? Excludes(MameMachine m)
    {
        if (m.IsBios || m.IsDevice || !m.Runnable || !m.HasMedia)
            return "system";
        var cat = m.Category ?? "";
        if (HideNonArcade && IsNonArcade(cat))
            return "not arcade";
        if (HideMechanical && (m.IsMechanical || cat.StartsWith("Electromechanical", StringComparison.Ordinal)))
            return "mechanical";
        if (HideCasino && Casino.Any(c => cat.StartsWith(c, StringComparison.Ordinal)))
            return "casino";
        if (HideMahjong && cat.Contains("Mahjong", StringComparison.Ordinal))
            return "mahjong";
        if (HideQuiz && cat.StartsWith("Quiz", StringComparison.Ordinal))
            return "quiz";
        if (HideMature && m.IsMature)
            return "adult";
        if (HideNotWorking && m.Status == "preliminary")
            return "not working";
        if (HideImperfect && m.Status == "imperfect")
            return "imperfect";
        if (HideClones && m.IsClone)
            return "clone";
        if (HideVertical && m.IsVertical)
            return "vertical";
        if (HideHorizontal && !m.IsVertical)
            return "horizontal";
        return null;
    }
}
