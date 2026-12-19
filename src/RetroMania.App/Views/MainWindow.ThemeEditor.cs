using System;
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
    private ThemeEditorWindow? _editorWindow;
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
        if (Vm is { } vm)
            await vm.LibraryChangedAsync();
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
        // The frames lie over the panes, not over the status line.
        EditLayer.Margin = new Thickness(0, 0, 0, _status.Bounds.Height > 0 ? _status.Bounds.Height : 33);
        EditLayer.IsVisible = true;

        var window = _editorWindow = new ThemeEditorWindow { DataContext = vm };
        PlaceEditorWindow(window);
        vm.Changed += ShowFrames;
        vm.SurfaceChanged += ShowSurface;
        vm.Finished += saved => EndThemeEditor(saved, vm.Draft.Id);
        window.Show(this);
        vm.Start();
    }

    /// <summary>Puts the editor's window beside this one where the screen has room, and over its right side where it hasn't.</summary>
    private void PlaceEditorWindow(Window window)
    {
        var scale = RenderScaling;
        var width = (int)(window.Width * scale);
        var height = (int)Math.Min(window.Height * scale, Math.Max(480 * scale, Bounds.Height * scale));
        var area = (Screens.ScreenFromWindow(this) ?? Screens.Primary)?.WorkingArea;
        var right = Position.X + (int)(Bounds.Width * scale);
        var x = right + 8;
        if (area is { } a && x + width > a.Right)
            x = Math.Max(a.X, Math.Min(right - width - 24, a.Right - width));
        var y = Position.Y + (int)(44 * scale);
        if (area is { } b)
            y = Math.Max(b.Y, Math.Min(y, b.Bottom - height));
        window.Height = height / scale;
        window.Position = new PixelPoint(x, y);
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
        _editorWindow?.Finish();
        _editorWindow = null;
        EditLayer.Children.Clear();
        EditLayer.IsVisible = false;
        _overlay = null;
        IsEditingTheme = false;
        _layoutSignature = "";
        BuildLayout();
        Activate();
        // Back to where the editor was opened from.
        await ShowSettingsAsync(themes: true, themeId: saved ? themeId : null);
    }

    /// <summary>Closing the main window while a theme is being edited asks the editor to close first.</summary>
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (_editor is { } vm && !e.IsProgrammatic)
        {
            e.Cancel = true;
            _editorWindow?.Activate();
            vm.CloseCommand.Execute(null);
        }
        base.OnClosing(e);
    }
}
