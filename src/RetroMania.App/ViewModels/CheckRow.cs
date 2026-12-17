using Avalonia.Media;
using RetroMania.App.Services;

namespace RetroMania.App.ViewModels;

/// <summary>One line of the start-up check results in Settings.</summary>
public sealed class CheckRow(CheckItem item)
{
    private static readonly IBrush OkBrush = new SolidColorBrush(Color.Parse("#22E4F2"));
    private static readonly IBrush FixedBrush = new SolidColorBrush(Color.Parse("#8A5CFF"));
    private static readonly IBrush WarningBrush = new SolidColorBrush(Color.Parse("#FFB13E"));

    public string Icon => item.Level switch { CheckLevel.Ok => "✓", CheckLevel.Fixed => "↻", _ => "!" };
    public IBrush Colour => item.Level switch { CheckLevel.Ok => OkBrush, CheckLevel.Fixed => FixedBrush, _ => WarningBrush };
    public string Text => $"{item.Area}: {item.Message}";
}
