using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using RetroMania.App.ViewModels;

namespace RetroMania.App.Views.Panes;

public partial class TitleBarPane : UserControl
{
    public TitleBarPane()
    {
        InitializeComponent();
    }

    /// <summary>Keeps the menu clear of the window's own buttons when the pane sits in the window's top right corner.</summary>
    public void SetBesideWindowButtons(bool beside) => Menu.Margin = new Avalonia.Thickness(0, 0, beside ? 150 : 16, 0);

    /// <summary>One game for an old machine, from a file the user picks. Asks for the machine only when the file doesn't say.</summary>
    private async void ImportRom_Click(object? sender, RoutedEventArgs e)
    {
        if ((DataContext as MainViewModel)?.Remakes is not { } remakes || TopLevel.GetTopLevel(this) is not Window window)
            return;
        var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Import a single ROM from File" });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path)
            return;
        var unknown = await remakes.ImportRetroAsync([path]);
        if (unknown && await PickMachineAsync(window, remakes, System.IO.Path.GetFileName(path)) is { } machine)
        {
            remakes.ImportMachine = machine;
            await remakes.ImportRetroAsync([path]);
        }
        await MessageWindow.ShowAsync(window, "Import a single ROM from File", remakes.StatusIsError ? "Not imported" : "Imported", remakes.Status);
    }

    private async void ImportWindows_Click(object? sender, RoutedEventArgs e)
    {
        if ((DataContext as MainViewModel)?.Remakes is not { } remakes || TopLevel.GetTopLevel(this) is not Window window)
            return;
        var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import a Windows Game",
            FileTypeFilter = [new FilePickerFileType("A zip or 7z of the game, or the game's program") { Patterns = ["*.zip", "*.7z", "*.exe"] }],
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path)
            return;
        await remakes.ImportWindowsAsync(path);
        await MessageWindow.ShowAsync(window, "Import a Windows Game", remakes.StatusIsError ? "Not imported" : "Imported", remakes.Status);
    }

    /// <summary>Asks which machine a file is for. Null when the user cancels.</summary>
    private static async Task<string?> PickMachineAsync(Window owner, RemakesViewModel remakes, string file)
    {
        var machines = new ComboBox { ItemsSource = remakes.ImportMachines.Skip(1).ToList(), SelectedIndex = 0, MinWidth = 280, MaxDropDownHeight = 420 };
        Avalonia.Automation.AutomationProperties.SetName(machines, "Machine of the game");
        var ok = new Button { Content = "Import", IsDefault = true, Classes = { "primary" } };
        var cancel = new Button { Content = "Cancel", IsCancel = true, Classes = { "outline" } };
        var dialog = new Window
        {
            Title = "Which machine is it for?",
            SizeToContent = SizeToContent.WidthAndHeight,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Avalonia.Thickness(24),
                Spacing = 14,
                MaxWidth = 460,
                Children =
                {
                    new TextBlock { Text = $"Retro Mania couldn't tell which machine {file} is for. Choose its machine to import it.", TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                    machines,
                    new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 10, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right, Children = { cancel, ok } },
                },
            },
        };
        var picked = false;
        ok.Click += (_, _) =>
        {
            picked = true;
            dialog.Close();
        };
        cancel.Click += (_, _) => dialog.Close();
        await dialog.ShowDialog(owner);
        return picked ? machines.SelectedItem as string : null;
    }
}
