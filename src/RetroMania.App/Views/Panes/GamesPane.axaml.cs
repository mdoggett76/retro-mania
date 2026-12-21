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
        // Before a game's own click handler runs: Ctrl adds to the games picked, Shift picks a range.
        AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (Vm is not { } vm || e.InitialPressMouseButton != MouseButton.Left)
                return;
            vm.NextSelect = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? SelectMode.Range
                : e.KeyModifiers.HasFlag(KeyModifiers.Control) ? SelectMode.Toggle
                : SelectMode.One;
            // A click that wasn't on a game leaves nothing behind for the next one.
            Avalonia.Threading.Dispatcher.UIThread.Post(() => vm.NextSelect = SelectMode.One, Avalonia.Threading.DispatcherPriority.Background);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        AddHandler(ContextRequestedEvent, OnContextRequested);
    }

    /// <summary>Right-click on a game: look it up, its settings, edit it or delete it. With several picked, look-up and delete cover them all.</summary>
    private void OnContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (Vm is not { } vm || vm.IsRemakesPage)
            return;
        var source = e.Source as Avalonia.StyledElement;
        while (source is not null && source.DataContext is not GameTileViewModel)
            source = source.Parent;
        if (source is not Control { DataContext: GameTileViewModel tile } control)
            return;
        vm.SelectForMenu(tile);
        var many = vm.Selection.Count > 1;
        var menu = new MenuFlyout();
        menu.Items.Add(new MenuItem
        {
            Header = many ? $"Lookup Media and Game Info for {vm.Selection.Count:N0} games" : "Lookup Media and Game Info",
            Command = vm.RefreshInfoCommand,
        });
        menu.Items.Add(new MenuItem { Header = "Game Settings", Command = vm.OpenGameSettingsCommand });
        menu.Items.Add(new MenuItem { Header = "Edit", Command = vm.EditGameCommand });
        menu.Items.Add(new MenuItem { Header = many ? $"Delete {vm.Selection.Count:N0} games" : "Delete", Command = vm.DeleteSelectedCommand });
        menu.ShowAt(control, true);
        e.Handled = true;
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
