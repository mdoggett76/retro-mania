using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;

namespace RetroMania.App.Views.Panes;

public partial class InfoPane : UserControl
{
    private bool? _horizontal;

    public InfoPane()
    {
        InitializeComponent();
        SizeChanged += (_, e) => Fit(e.NewSize);
    }

    /// <summary>True while the pane's parts are side by side, for tests and the theme editor.</summary>
    public bool IsHorizontal => _horizontal == true;

    /// <summary>Wide and short, as along the top or bottom of the window: the parts go side by side.</summary>
    public static bool IsHorizontalFor(Size size) => size.Width >= 720 && size.Height <= 460;

    private void Fit(Size size)
    {
        if (size.Width <= 0 || size.Height <= 0)
            return;
        var horizontal = IsHorizontalFor(size);
        if (horizontal)
            // The picture is as tall as the pane has room for.
            MachinePicture.Height = System.Math.Clamp(size.Height - 60, 90, 240);
        if (horizontal == _horizontal)
            return;
        _horizontal = horizontal;

        // The machine: picture, then name and facts, then the description.
        MachineParts.RowDefinitions = new RowDefinitions(horizontal ? "Auto" : "Auto,16,Auto,16,Auto");
        MachineParts.ColumnDefinitions = new ColumnDefinitions(horizontal ? "240,24,300,24,*" : "*");
        Grid.SetRow(MachineFacts, horizontal ? 0 : 2);
        Grid.SetColumn(MachineFacts, horizontal ? 2 : 0);
        Grid.SetRow(MachineText, horizontal ? 0 : 4);
        Grid.SetColumn(MachineText, horizontal ? 4 : 0);
        MachinePicture.VerticalAlignment = horizontal ? Avalonia.Layout.VerticalAlignment.Top : Avalonia.Layout.VerticalAlignment.Stretch;
        if (!horizontal)
            MachinePicture.Height = 170;

        // Achievements: the game and your progress, then the achievements, several across.
        AchievementParts.RowDefinitions = new RowDefinitions(horizontal ? "Auto" : "Auto,14,Auto");
        AchievementParts.ColumnDefinitions = new ColumnDefinitions(horizontal ? "340,28,*" : "*");
        Grid.SetRow(AchievementList, horizontal ? 0 : 2);
        Grid.SetColumn(AchievementList, horizontal ? 2 : 0);
        AchievementRows.ItemsPanel = horizontal
            ? new FuncTemplate<Panel?>(() => new WrapPanel { ItemWidth = 330 })
            : new FuncTemplate<Panel?>(() => new StackPanel());
    }
}
