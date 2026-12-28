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
        Opened += (_, _) =>
        {
            if (!IsPreview)
                WindowState = WindowState.FullScreen;
        };
        ThemeService.Changed += ApplyTheme;
        Closed += (_, _) => ThemeService.Changed -= ApplyTheme;
        ApplyTheme();
    }

    /// <summary>One grid cell of the 1600 by 900 picture, in its pixels.</summary>
    private const double Cell = 1600 / RetroMania.Core.Themes.PaneRect.Columns;

    /// <summary>
    /// Fits Big Screen to the theme. Colours and fonts of its own go into this window's resources, where they
    /// are found before the app's. Parts the theme places are put in their rectangles, drawn in the theme's
    /// order; otherwise each part keeps the place it has always had.
    /// </summary>
    private void ApplyTheme()
    {
        var theme = ThemeService.Current;
        var big = theme.BigScreen;
        Resources.Clear();
        if (big?.Colours is not null || big?.Fonts is not null)
            ThemeService.Fill(Resources, big.Colours ?? theme.Colours, big.Fonts ?? theme.Fonts);

        Control[] parts = [GamePart, TabsPart, ShelvesPart, HintsPart];
        if (big?.Panes is not { } panes)
        {
            foreach (var part in parts)
            {
                part.IsVisible = true;
                part.ZIndex = 0;
                part.Width = double.NaN;
                part.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
            }
            (GamePart.Height, GamePart.VerticalAlignment, GamePart.Margin) = (560, Avalonia.Layout.VerticalAlignment.Top, default);
            (TabsPart.Height, TabsPart.VerticalAlignment, TabsPart.Margin) = (52, Avalonia.Layout.VerticalAlignment.Top, new Thickness(56, 32, 56, 0));
            (ShelvesPart.Height, ShelvesPart.VerticalAlignment, ShelvesPart.Margin) = (double.NaN, Avalonia.Layout.VerticalAlignment.Stretch, new Thickness(0, 520, 0, 56));
            (HintsPart.Height, HintsPart.VerticalAlignment, HintsPart.Margin) = (56, Avalonia.Layout.VerticalAlignment.Bottom, default);
            FitGame(1600, underTabs: true);
            return;
        }
        for (var i = 0; i < panes.Count; i++)
        {
            var rect = panes[i];
            var part = parts[(int)rect.Pane];
            // The tabs keep a margin at each end, as they always have.
            var inset = rect.Pane == RetroMania.Core.Themes.BigPaneId.Tabs ? 56 : 0;
            part.IsVisible = rect.Visible;
            part.ZIndex = i;
            part.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
            part.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top;
            part.Margin = new Thickness(rect.X * Cell + inset, rect.Y * Cell, 0, 0);
            part.Width = Math.Max(0, rect.W * Cell - 2 * inset);
            part.Height = rect.H * Cell;
            if (rect.Pane == RetroMania.Core.Themes.BigPaneId.Game)
            {
                var tabs = panes.FirstOrDefault(p => p.Pane == RetroMania.Core.Themes.BigPaneId.Tabs);
                // The game's words start below the tabs when the tabs lie over the top of it.
                var underTabs = tabs is { Visible: true } && tabs.Y < rect.Y + 3 && tabs.Y + tabs.H > rect.Y
                    && tabs.X < rect.X + rect.W && tabs.X + tabs.W > rect.X;
                FitGame(rect.W * Cell, underTabs);
            }
        }
        // The overlays (details, menu) stay above every part.
    }

    /// <summary>Sizes the selected game's artwork and words to the width of its part.</summary>
    private void FitGame(double width, bool underTabs)
    {
        var art = Math.Round(width * 1100 / 1600);
        GameShot.Width = art;
        GameVideo.Width = art;
        GameBox.Margin = new Thickness(0, underTabs ? 90 : 40, Math.Round(width * 140 / 1600), 60);
        GameText.Width = Math.Min(700, Math.Round(width * 700 / 1600));
        GameText.Margin = new Thickness(64, underTabs ? 130 : 48, 0, 0);
    }

    /// <summary>True when the user chose Quit Retro Mania from the menu.</summary>
    public bool QuitRequested { get; private set; }

    private BigScreenViewModel? Vm => DataContext as BigScreenViewModel;

    /// <summary>
    /// True for the theme editor's preview of Big Screen: an ordinary window that shows the screen without
    /// being steered by keys or a pad.
    /// </summary>
    public bool IsPreview { get; init; }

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
        vm.PropertyChanged += (_, e) =>
        {
            // The question box takes the keyboard while the Virtual Assistant is open, and gives it back after.
            if (e.PropertyName == nameof(BigScreenViewModel.IsAskOpen))
                Dispatcher.UIThread.Post(() =>
                {
                    if (vm.IsAskOpen)
                        AskBox.Focus();
                    else
                        Focus();
                }, DispatcherPriority.Loaded);
        };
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
        if (IsPreview)
            return;
        // In the Virtual Assistant the keyboard types a question: only the keys that move, ask and leave are taken.
        if (Vm is { IsAskOpen: true } asking)
        {
            switch (e.Key)
            {
                case Key.Up:
                    asking.Navigate(PadButton.Up);
                    break;
                case Key.Down:
                    asking.Navigate(PadButton.Down);
                    break;
                case Key.Escape:
                    asking.Navigate(PadButton.B);
                    break;
                case Key.Enter:
                    asking.AskTyped();
                    break;
                case Key.Tab:
                    break;
                default:
                    return;
            }
            e.Handled = true;
            return;
        }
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

