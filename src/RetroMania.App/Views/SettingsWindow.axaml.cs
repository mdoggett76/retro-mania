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

    protected override void OnDataContextChanged(System.EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is not SettingsViewModel vm)
            return;
        vm.PickFolder = PickFolderAsync;
        foreach (var row in vm.Emulators)
            row.PickFolder = PickFolderAsync;
        vm.Arcade.PickFolder = PickFolderAsync;
    }

    private async System.Threading.Tasks.Task<string?> PickFolderAsync(string title)
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title });
        return picked.Select(f => f.TryGetLocalPath()).OfType<string>().FirstOrDefault();
    }

    private void Done_Click(object? sender, RoutedEventArgs e) => Close();

    protected override void OnClosed(System.EventArgs e)
    {
        if (DataContext is SettingsViewModel vm)
        {
            vm.SaveMetadataSettings();
            vm.Detach();
        }
        base.OnClosed(e);
    }
}
