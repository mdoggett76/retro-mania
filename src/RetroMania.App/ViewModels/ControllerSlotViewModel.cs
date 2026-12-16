using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;

namespace RetroMania.App.ViewModels;

public sealed record PadChoice(string Guid, string Name)
{
    public override string ToString() => Name;
}

/// <summary>Which controller plays as one player.</summary>
public sealed partial class ControllerSlotViewModel(int player, IReadOnlyList<PadChoice> choices, PadChoice selected) : ViewModelBase
{
    public string Label { get; } = $"Player {player}";
    public IReadOnlyList<PadChoice> Choices { get; } = choices;

    [ObservableProperty]
    public partial PadChoice Selected { get; set; } = selected;
}
