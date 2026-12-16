using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using RetroMania.App.ViewModels;

namespace RetroMania.App.Views;

public partial class SettingsWindow : Window
{
    public SettingsWindow()
    {
        InitializeComponent();
    }

    private async void Browse_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not SettingsViewModel vm)
            return;
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Choose the RetroArch folder" });
        if (picked.Select(f => f.TryGetLocalPath()).OfType<string>().FirstOrDefault() is { } path)
            vm.RetroArchFolder = path;
    }

    private void Done_Click(object? sender, RoutedEventArgs e) => Close();

    protected override void OnClosed(System.EventArgs e)
    {
        (DataContext as SettingsViewModel)?.SaveMetadataSettings();
        base.OnClosed(e);
    }
}
