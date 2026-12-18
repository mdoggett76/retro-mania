namespace RetroMania.Core.Lists;

/// <summary>A saved intelligent list: the user's prompt and the rules made from it.</summary>
public sealed class GameListRecord
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Prompt { get; set; } = "";
    public string Rules { get; set; } = "";
    public string CreatedAt { get; set; } = "";
    public int SortOrder { get; set; }

    public GameListRules? ParsedRules => GameListRules.FromJson(Rules);
}
