using System.Linq;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using RetroMania.App.ViewModels;

namespace RetroMania.App.Views;

/// <summary>The theme editor's own window, shown beside the main window while a theme is being edited.</summary>
public partial class ThemeEditorWindow : Window
{
    private bool _done;

    public ThemeEditorWindow()
    {
        InitializeComponent();
        Closing += (_, e) =>
        {
            // The window's own close button asks the editor to close, which checks for unsaved changes first.
            if (_done || DataContext is not ThemeEditorViewModel vm)
                return;
            e.Cancel = true;
            vm.CloseCommand.Execute(null);
        };
    }

    protected override void OnDataContextChanged(System.EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is not ThemeEditorViewModel vm)
            return;
        vm.Confirm = (title, heading, body, yes) => MessageWindow.AskAsync(this, title, heading, body, yes);
        vm.PickPicture = async () =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Choose a background picture",
                FileTypeFilter = [new FilePickerFileType("Pictures") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp"] }],
            });
            return files.Select(f => f.TryGetLocalPath()).OfType<string>().FirstOrDefault();
        };
    }

    /// <summary>Closes the window once the editor has finished, without asking again.</summary>
    public void Finish()
    {
        _done = true;
        Close();
    }
}
