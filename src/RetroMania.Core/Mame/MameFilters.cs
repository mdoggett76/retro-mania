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

    private static readonly string[] NonArcade =
    [
        "Game Console", "Handheld", "Computer", "Calculator", "System", "Utilities", "Board Game", "Electromechanical",
        "Misc.", "Music / Instruments", "Tablet", "Telephone", "Printer", "Device", "Watch", "Medical Equipment",
        "Home Mahjong",
    ];

    /// <summary>Why a machine is left out, or null to import it.</summary>
    public string? Excludes(MameMachine m)
    {
        if (m.IsBios || m.IsDevice || !m.Runnable || !m.HasMedia)
            return "system";
        var cat = m.Category ?? "";
        if (HideNonArcade && NonArcade.Any(n => cat.StartsWith(n, StringComparison.Ordinal) || cat.Contains("/ " + n, StringComparison.Ordinal)))
            return "not arcade";
        if (HideMechanical && (m.IsMechanical || cat.StartsWith("Electromechanical", StringComparison.Ordinal)))
            return "mechanical";
        if (HideCasino && (cat.StartsWith("Slot Machine", StringComparison.Ordinal) || cat.StartsWith("Casino", StringComparison.Ordinal)))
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
