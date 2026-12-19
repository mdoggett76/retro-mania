using System;
using Avalonia.Controls;
using Avalonia.Input;
using RetroMania.App.ViewModels;

namespace RetroMania.App.Views.Panes;

public partial class GamesPane : UserControl
{
    private const double MinTileWidth = 160;
    private const double TileSpacing = 18;

    public GamesPane()
    {
        InitializeComponent();
    }

    private MainViewModel? Vm => DataContext as MainViewModel;

    /// <summary>Scrolls the covers to a row.</summary>
    public void Reveal(GameRowViewModel row) => GameGrid.ScrollIntoView(row);

    /// <summary>Scrolls the list to a game.</summary>
    public void Reveal(GameTileViewModel tile) => GameList.ScrollIntoView(tile);

    private void GameGrid_SizeChanged(object? sender, SizeChangedEventArgs e)
    {
        // Leave room for the scroll bar, then fit as many 160 px tiles as possible.
        var usable = e.NewSize.Width - 16;
        var columns = (int)Math.Floor((usable + TileSpacing) / (MinTileWidth + TileSpacing));
        Vm?.SetColumns(columns);
    }

    private void Tile_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: GameTileViewModel tile })
            Vm?.PlayCommand.Execute(tile);
    }
}
