using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using RetroMania.App.Services;
using RetroMania.App.ViewModels;

namespace RetroMania.App.Views;

public partial class BigScreenWindow : Window
{
    private AppServices? _services;

    public BigScreenWindow()
    {
        InitializeComponent();
        // Tunnel, so Tab and the arrows reach Big Screen before focus navigation takes them.
        AddHandler(KeyDownEvent, OnKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Opened += (_, _) => WindowState = WindowState.FullScreen;
    }

    /// <summary>True when the user chose Quit Retro Mania from the menu.</summary>
    public bool QuitRequested { get; private set; }

    private BigScreenViewModel? Vm => DataContext as BigScreenViewModel;

    public void Attach(AppServices services)
    {
        _services = services;
        services.Controllers.ButtonPressed += OnPad;
        services.Controllers.PadsChanged += OnPadsChanged;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (Vm is not { } vm)
            return;
        vm.FocusMoved += (_, _) => Dispatcher.UIThread.Post(ScrollToFocus, DispatcherPriority.Background);
        vm.CloseRequested += (_, quit) =>
        {
            QuitRequested = quit;
            Close();
        };
        vm.GameStarting += (_, _) =>
        {
            VideoSnap.Suspended = true;
            WindowState = WindowState.Minimized;
        };
        vm.GameEnded += (_, _) =>
        {
            _services?.Controllers.Watch(null);
            VideoSnap.Suspended = false;
            WindowState = WindowState.FullScreen;
            Activate();
        };
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_services is not null)
        {
            _services.Controllers.ButtonPressed -= OnPad;
            _services.Controllers.PadsChanged -= OnPadsChanged;
        }
        base.OnClosed(e);
    }

    private void OnPad(object? sender, PadButton button) => Dispatcher.UIThread.Post(() =>
    {
        if (IsActive)
            Vm?.Navigate(button);
    });

    private void OnPadsChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(() => Vm?.RefreshPadStatus());

    /// <summary>The keyboard works like a pad: arrows, Enter, Escape, Tab to change tab.</summary>
    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        PadButton? button = e.Key switch
        {
            Key.Left => PadButton.Left,
            Key.Right => PadButton.Right,
            Key.Up => PadButton.Up,
            Key.Down => PadButton.Down,
            Key.Enter or Key.Space => PadButton.A,
            Key.Escape or Key.Back => PadButton.B,
            Key.I => PadButton.X,
            Key.F => PadButton.Y,
            Key.M or Key.F10 => PadButton.Start,
            Key.Tab when e.KeyModifiers.HasFlag(KeyModifiers.Shift) => PadButton.LeftShoulder,
            Key.Tab or Key.PageDown => PadButton.RightShoulder,
            Key.PageUp => PadButton.LeftShoulder,
            _ => null,
        };
        if (e.Key == Key.F11)
        {
            Close();
            e.Handled = true;
            return;
        }
        if (button is { } b)
        {
            Vm?.Navigate(b);
            e.Handled = true;
        }
    }

    /// <summary>Puts the current shelf at the top of the shelf area and the current game in view.</summary>
    private void ScrollToFocus()
    {
        if (Vm is not { } vm)
            return;
        if (ShelfList.ContainerFromIndex(vm.ShelfIndex) is Control shelfContainer)
        {
            var top = shelfContainer.TranslatePoint(new Point(0, 0), ShelfList)?.Y ?? 0;
            ShelfScroller.Offset = new Vector(0, top);
            var list = shelfContainer.GetVisualDescendantsOfType<ListBox>().FirstOrDefault();
            if (list is not null && vm.CurrentShelf is { } shelf && shelf.Games.Count > 0)
                list.ScrollIntoView(shelf.Position);
        }
        if (TabStrip.ContainerFromIndex(vm.TabIndex) is Control tab)
            tab.BringIntoView();
    }

    private void Tile_Tapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: GameTileViewModel tile })
            Vm?.PickCommand.Execute(tile);
    }

    private void Entry_Tapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: MenuEntry entry })
            entry.Run();
    }
}

internal static class VisualExtensions
{
    public static System.Collections.Generic.IEnumerable<T> GetVisualDescendantsOfType<T>(this Visual v) where T : Visual =>
        Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(v).OfType<T>();
}

