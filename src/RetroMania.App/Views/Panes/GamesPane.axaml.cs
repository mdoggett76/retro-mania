using System;
using System.Linq;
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

    private async void ImportRetro_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (Vm?.Remakes is not { } remakes || TopLevel.GetTopLevel(this) is not { } top)
            return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
        {
            Title = "Import a retro game you downloaded",
            AllowMultiple = true,
        });
        var paths = files.Select(f => Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(f)).OfType<string>().ToList();
        if (paths.Count > 0)
            await remakes.ImportRetroAsync(paths);
    }

    private async void ImportWindows_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (Vm?.Remakes is not { } remakes || TopLevel.GetTopLevel(this) is not { } top)
            return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
        {
            Title = "Import a Windows game",
            FileTypeFilter =
            [
                new Avalonia.Platform.Storage.FilePickerFileType("A zip or 7z of the game, or the game's program") { Patterns = ["*.zip", "*.7z", "*.exe"] },
            ],
        });
        if (files.Count > 0 && Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(files[0]) is { } path)
            await remakes.ImportWindowsAsync(path);
    }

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
