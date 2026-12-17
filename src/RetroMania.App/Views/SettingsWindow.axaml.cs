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

    private async void Reset_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not SettingsViewModel vm)
            return;
        var sure = await MessageWindow.AskAsync(this, "Reset Retro Mania",
            "Reset Retro Mania to how it was when first installed?",
            "This empties your library (games list, favourites, play history and categories) and puts every setting back to its default, "
            + "including emulator folders, controller and arcade choices and your ScreenScraper login.\n\n"
            + "Your game files, downloaded artwork and videos, BIOS files, save states and the emulators Retro Mania installed are not deleted. "
            + "Retro Mania will restart and then list what is still on your PC and where.\n\n"
            + "This cannot be undone.",
            "Yes, reset Retro Mania");
        if (sure)
            vm.ResetEverything();
    }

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
