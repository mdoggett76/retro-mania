using System.Collections.Generic;
using System.Linq;
using RetroMania.Core.Lists;
using RetroMania.Core.Platforms;

namespace RetroMania.App.ViewModels;

/// <summary>A saved intelligent list, as a tab on the lists page.</summary>
public sealed class GameListViewModel(GameListRecord record)
{
    public GameListRecord Record { get; } = record;
    public long Id => Record.Id;
    public string Name => Record.Name;
    public string Prompt => Record.Prompt;
    public GameListRules Rules { get; } = record.ParsedRules ?? new GameListRules();
    public string Summary => Rules.Summary;

    /// <summary>What the AI's check of this list's games came to; empty when it hasn't been checked.</summary>
    public string CheckLine => Rules.Checked.Count == 0 ? ""
        : Rules.Dropped.Count == 0 ? $"AI check: looked at {Rules.Checked.Count:N0} games and kept them all."
        : $"AI check: looked at {Rules.Checked.Count:N0} games and took out {Rules.Dropped.Count:N0}.";

    public bool HasCheckLine => Rules.Checked.Count > 0;

    public bool HasTakenOut => Rules.Dropped.Count > 0;

    public string TakenOutTip => "Taken out: " + string.Join(", ", Rules.Dropped.Order().Take(60)) + (Rules.Dropped.Count > 60 ? "…" : "");

    /// <summary>The rules in words, so the user can see what the AI made of the prompt.</summary>
    public IReadOnlyList<string> RuleLines => Rules.Describe(id => PlatformCatalog.Find(id)?.Name ?? id);
}
