using System.Collections.Generic;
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

    /// <summary>The rules in words, so the user can see what the AI made of the prompt.</summary>
    public IReadOnlyList<string> RuleLines => Rules.Describe(id => PlatformCatalog.Find(id)?.Name ?? id);
}
