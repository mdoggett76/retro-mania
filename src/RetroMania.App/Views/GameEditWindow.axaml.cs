using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using RetroMania.App.ViewModels;
using RetroMania.Core.Metadata;

namespace RetroMania.App.Views;

public partial class GameEditWindow : Window
{
    public GameEditWindow()
    {
        InitializeComponent();
    }

    private GameEditViewModel? Vm => DataContext as GameEditViewModel;

    private async void Choose_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || (sender as Control)?.DataContext is not EditMediaViewModel row)
            return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose the " + row.Label.ToLowerInvariant(),
            FileTypeFilter =
            [
                row.IsVideo
                    ? new FilePickerFileType("Videos") { Patterns = [.. ImageStore.VideoExtensions.Select(x => "*" + x)] }
                    : new FilePickerFileType("Pictures") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp", "*.gif", "*.bmp"] },
            ],
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
            vm.Choose(row, path);
    }

    private void Save_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm?.Save() == true)
            Close();
    }

    private void Undo_Click(object? sender, RoutedEventArgs e)
    {
        Vm?.Undo();
        Close();
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();
}
