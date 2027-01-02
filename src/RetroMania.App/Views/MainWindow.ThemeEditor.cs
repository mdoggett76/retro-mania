using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using RetroMania.App.ViewModels;

namespace RetroMania.App.Views;

/// <summary>
/// The theme editor's side of the main window. While a theme is edited the window shows the draft, with the
/// editor's frames over its panes, and the editor's own window sits beside it. Big Screen is edited on a
/// windowed preview of Big Screen, with the same frames over its parts.
/// </summary>
public partial class MainWindow
{
    private ThemeEditorViewModel? _editor;
    private LayoutEditOverlay? _overlay;
    private BigScreenWindow? _bigPreview;
    private LayoutEditOverlay? _bigOverlay;

    /// <summary>Opens Settings, on the Themes tab when asked, and starts the theme editor when Settings asks for it.</summary>
    private async Task ShowSettingsAsync(bool themes = false, string? themeId = null)
    {
        if (Services is null || _editor is not null)
            return;
        var window = new SettingsWindow { DataContext = new SettingsViewModel(Services) };
        if (themes)
            window.ShowThemes(themeId);
        await window.ShowDialog(this);
        if (window.EditRequest is { } edit)
        {
            StartThemeEditor(edit.Theme, edit.IsNew);
            return;
        }
        if (window.WizardRequest)
        {
            await ShowSetupWizardAsync();
            return;
        }
        if (Vm is { } vm)
        {
            await vm.LibraryChangedAsync();
            // A store switched on, or the Game Pass box ticked, shows its games without pressing Refresh.
            _ = vm.SyncStoresAsync();
        }
    }

    /// <summary>
    /// The setup wizard: the basic Settings pages, one step at a time. Shown the first time Retro Mania
    /// runs, and from Settings > Administration. However it is closed, it is not shown by itself again.
    /// </summary>
    public async Task ShowSetupWizardAsync()
    {
        if (Services is null || _editor is not null)
            return;
        // Marked as shown before it opens: the wizard runs by itself on the first launch only, however that launch ends.
        Services.Db.SetSetting(RetroMania.App.Services.AppServices.SetupDoneSetting, "1");
        var settings = new SettingsViewModel(Services) { InWizard = true };
        var window = new SettingsWindow { DataContext = settings };
        window.BeWizard();
        // Amiga Forever and C64 Forever come with games: when either is installed, they are added while the wizard is open.
        var forever = settings.ImportRetroPlatformAsync();
        await window.ShowDialog(this);
        await forever;
        if (Vm is { } vm)
        {
            await vm.LibraryChangedAsync();
            // The stores switched on or off in the wizard are looked at now.
            _ = vm.SyncStoresAsync();
        }
    }

    /// <summary>Starts editing a theme on this window.</summary>
    public void StartThemeEditor(RetroMania.Core.Themes.Theme theme, bool isNew)
    {
        if (Services is null || _editor is not null)
            return;
        var vm = _editor = new ThemeEditorViewModel(Services, theme, isNew) { CanvasSize = () => CanvasSize };
        IsEditingTheme = true;
        HideDrawers();

        _overlay = MakeOverlay(vm);
        _overlay.EmptyText = "A blank canvas. Press Add beside a pane in the editor's Panes list to put it here, then drag it where you want it.";
        EditLayer.Children.Add(_overlay);
        // The frames lie over the main display: not over the game list, which a theme doesn't lay out, nor the status line.
        EditLayer.Margin = new Thickness(_sidebarWidth, 0, 0, _status.Bounds.Height > 0 ? _status.Bounds.Height : 33);
        EditLayer.IsVisible = true;
        AssistantPop.IsVisible = AssistantButton.IsVisible = false;

        // The editor's panel is part of this window: a bar across the top moves the window, the panel sits
        // down the right, and the panes keep the rest. The window is made wider for it where the screen has room.
        vm.Confirm = (title, heading, body, yes) => MessageWindow.AskAsync(this, title, heading, body, yes);
        vm.PickPicture = async () =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
            {
                Title = "Choose a background picture",
                FileTypeFilter = [new Avalonia.Platform.Storage.FilePickerFileType("Pictures") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp"] }],
            });
            return files.Select(f => Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(f)).OfType<string>().FirstOrDefault();
        };
        EditSide.Child = new ThemeEditorPanel { DataContext = vm };
        EditBarTitle.Text = "Theme editor";
        EditBar.IsVisible = true;
        EditSide.IsVisible = true;
        MakeRoomForEditor();
        vm.Changed += ShowFrames;
        vm.SurfaceChanged += ShowSurface;
        vm.Finished += saved => EndThemeEditor(saved, vm.Draft.Id);
        // Once the window has been laid out with the panel in it, so the panes' sizes are the ones edited.
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (ReferenceEquals(_editor, vm))
                vm.Start();
        }, Avalonia.Threading.DispatcherPriority.Loaded);
    }

    private double _grownBy;
    private double _minWidthBefore;

    /// <summary>Widens the window by the width of the editor's panel, as far as the screen allows, so the panes keep their room.</summary>
    private void MakeRoomForEditor()
    {
        _grownBy = 0;
        _minWidthBefore = MinWidth;
        if (WindowState == WindowState.Normal && (Screens.ScreenFromWindow(this) ?? Screens.Primary) is { } screen)
        {
            var scale = RenderScaling;
            var area = screen.WorkingArea;
            var grow = Math.Clamp(area.Width / scale - Width, 0, EditSide.Width);
            if (grow > 0)
            {
                _grownBy = grow;
                Width += grow;
                // Keep the wider window on the screen.
                var over = Position.X + (int)(Width * scale) - area.Right;
                if (over > 0)
                    Position = new PixelPoint(Math.Max(area.X, Position.X - over), Position.Y);
            }
        }
        // The panes still need a sensible width beside the panel.
        MinWidth = Math.Min(_minWidthBefore + EditSide.Width, Math.Max(_minWidthBefore, Width));
    }

    private LayoutEditOverlay MakeOverlay(ThemeEditorViewModel vm)
    {
        var overlay = new LayoutEditOverlay();
        overlay.SelectionChanged += vm.Select;
        overlay.DragStarted += _ => vm.BeginDrag();
        overlay.Dragged += vm.Drag;
        overlay.DragEnded += (_, changed) => vm.EndDrag(changed);
        overlay.KeyDown += (_, e) => OnEditorKey(e);
        return overlay;
    }

    /// <summary>Keys while a frame has the keyboard: arrows nudge, Delete takes the part off, Ctrl+Z and Ctrl+Y undo and redo.</summary>
    private void OnEditorKey(KeyEventArgs e)
    {
        if (_editor is not { } vm)
            return;
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        switch (e.Key)
        {
            case Key.Left:
                vm.Nudge(-0.5, 0);
                break;
            case Key.Right:
                vm.Nudge(0.5, 0);
                break;
            case Key.Up:
                vm.Nudge(0, -0.5);
                break;
            case Key.Down:
                vm.Nudge(0, 0.5);
                break;
            case Key.Delete:
                vm.RemoveSelected();
                break;
            case Key.Z when ctrl && e.KeyModifiers.HasFlag(KeyModifiers.Shift):
            case Key.Y when ctrl:
                vm.RedoCommand.Execute(null);
                break;
            case Key.Z when ctrl:
                vm.UndoCommand.Execute(null);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void ShowFrames()
    {
        if (_editor is not { } vm)
            return;
        if (vm.IsBigScreen)
        {
            _overlay?.ShowNote("Big Screen is being edited in its preview window. Press Main window in the editor to come back here.");
            _bigOverlay?.Show(vm.Boxes(), vm.SelectedKey);
        }
        else
        {
            _overlay?.Show(vm.Boxes(), vm.SelectedKey);
        }
    }

    /// <summary>Opens the Big Screen preview when the editor turns to Big Screen, and closes it when it turns back.</summary>
    private void ShowSurface()
    {
        if (_editor is not { } vm || Services is null)
            return;
        if (!vm.IsBigScreen)
        {
            CloseBigPreview();
            return;
        }
        if (_bigPreview is not null)
            return;
        var bigVm = new BigScreenViewModel(Services);
        var preview = _bigPreview = new BigScreenWindow
        {
            IsPreview = true,
            DataContext = bigVm,
            Title = "Big Screen preview · Theme editor",
            WindowDecorations = WindowDecorations.Full,
            ShowInTaskbar = false,
            Width = 1120,
            Height = 630,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        _bigOverlay = MakeOverlay(vm);
        // The preview shows the 1600 by 900 picture at about two thirds of its size.
        _bigOverlay.Zoom = 1.5;
        preview.EditLayer.Children.Add(_bigOverlay);
        preview.EditLayer.IsVisible = true;
        preview.Closed += (_, _) =>
        {
            if (!ReferenceEquals(_bigPreview, preview))
                return;
            _bigPreview = null;
            _bigOverlay = null;
            // Closed by its own close button: the editor goes back to the main window.
            if (_editor is { IsBigScreen: true } editor)
                editor.IsBigScreen = false;
        };
        preview.Show(this);
        _ = bigVm.StartAsync();
    }

    private void CloseBigPreview()
    {
        if (_bigPreview is not { } preview)
            return;
        _bigPreview = null;
        _bigOverlay = null;
        preview.Close();
    }

    private async void EndThemeEditor(bool saved, string themeId)
    {
        if (_editor is null)
            return;
        _editor = null;
        CloseBigPreview();
        EditBar.IsVisible = false;
        EditSide.IsVisible = false;
        EditSide.Child = null;
        MinWidth = _minWidthBefore;
        if (_grownBy > 0 && WindowState == WindowState.Normal)
            Width = Math.Max(MinWidth, Width - _grownBy);
        _grownBy = 0;
        EditLayer.Children.Clear();
        EditLayer.IsVisible = false;
        AssistantButton.IsVisible = true;
        _overlay = null;
        IsEditingTheme = false;
        _layoutSignature = "";
        BuildLayout();
        Activate();
        // Back to where the editor was opened from.
        await ShowSettingsAsync(themes: true, themeId: saved ? themeId : null);
    }

    /// <summary>What has to happen before an update may close Retro Mania, in words that follow "as soon as"; null when nothing has to.</summary>
    public string? KeepsOpen => Vm?.IsPlaying == true ? "you have finished playing"
        : _editor is not null ? "you close the theme editor"
        : OwnedWindows.Count > 0 ? "you close the window that is open in Retro Mania" : null;

    public void Say(string words)
    {
        if (Vm is { } vm)
            vm.StatusText = words;
    }

    /// <summary>Closing the main window while a theme is being edited asks the editor to close first.</summary>
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (_editor is { } vm && !e.IsProgrammatic)
        {
            e.Cancel = true;
            vm.CloseCommand.Execute(null);
        }
        base.OnClosing(e);
    }
}
