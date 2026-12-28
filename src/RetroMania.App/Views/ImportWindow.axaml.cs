using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using RetroMania.App.ViewModels;

namespace RetroMania.App.Views;

public partial class ImportWindow : Window
{
    public ImportWindow()
    {
        InitializeComponent();
    }

    public bool Imported => (DataContext as ImportViewModel)?.Imported ?? false;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is ImportViewModel vm)
        {
            vm.CloseRequested += (_, _) => Close();
            if (vm.Arcade is { } arcade)
            {
                arcade.PickFolders = async title =>
                {
                    var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = true });
                    return [.. picked.Select(f => f.TryGetLocalPath()).OfType<string>()];
                };
                arcade.CopyText = async text =>
                {
                    if (Clipboard is { } clipboard)
                        await clipboard.SetTextAsync(text);
                };
                arcade.SaveText = async (name, text) =>
                {
                    var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                    {
                        Title = "Save the list of missing CHDs",
                        SuggestedFileName = name,
                        DefaultExtension = "txt",
                    });
                    if (file?.TryGetLocalPath() is not { } path)
                        return false;
                    await System.IO.File.WriteAllTextAsync(path, text);
                    return true;
                };
            }
        }
    }

    private async void ImportCollection_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ImportViewModel vm)
            return;
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose the folder you downloaded C64 Dreams to",
        });
        if (folders.Select(f => f.TryGetLocalPath()).OfType<string>().FirstOrDefault() is { } path)
            await vm.ImportCollectionAsync(path);
    }

    private async void ImportExoDos_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ImportViewModel vm)
            return;
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose the folder you downloaded eXoDOS to (the one with Content and eXo in it), or the folder with its Media Pack",
        });
        if (folders.Select(f => f.TryGetLocalPath()).OfType<string>().FirstOrDefault() is { } path)
            await vm.ImportExoDosAsync(path);
    }

    private async void AddRemake_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ImportViewModel vm)
            return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Add a Windows game",
            FileTypeFilter = [new FilePickerFileType("A zip or 7z of the game, or the game's program") { Patterns = ["*.zip", "*.7z", "*.exe"] }],
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
            await vm.ImportRemakeAsync(path);
    }

    private async void AddFolder_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ImportViewModel vm)
            return;
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose folders that hold your games (hold Ctrl or Shift to pick several)",
            AllowMultiple = true,
        });
        foreach (var path in folders.Select(f => f.TryGetLocalPath()).OfType<string>())
            vm.AddFolder(path);
    }
}
