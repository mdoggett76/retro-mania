using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace RetroMania.App.Services;

/// <summary>What a pad button does in a window steered by <see cref="PadNavigation"/>.</summary>
public enum PadAction
{
    None,

    /// <summary>Move to the control before, or after.</summary>
    Previous,
    Next,

    /// <summary>Change the control's value, or move within it: the arrow keys.</summary>
    Left,
    Right,

    /// <summary>Press the button, tick the box or open the list.</summary>
    Activate,

    /// <summary>The window's Cancel or Back.</summary>
    Cancel,

    /// <summary>The window's own steps: the page before and the page after.</summary>
    PagePrevious,
    PageNext,
}

/// <summary>
/// Lets a window be worked with a game controller alone: the D-pad moves between its controls, A presses or
/// ticks, B cancels, and the shoulder buttons and Start turn its pages. Used by the setup wizard, Settings
/// and the questions they ask, so a PC with only a pad plugged in can be set up from the sofa.
/// </summary>
public static class PadNavigation
{
    /// <summary>The controllers, set once when the app starts.</summary>
    public static ControllerService? Controllers { get; set; }

    /// <summary>The words that explain the buttons, for a window to show.</summary>
    public const string Hint = "With a controller: D-pad up and down moves between the choices, left and right changes one, A presses or ticks, "
        + "B goes back, and LB, RB or Start turn the page. Boxes that need typing can be left for later.";

    public static bool AnyPad => Controllers is { Available: true, Pads.Count: > 0 };

    public static PadAction ActionFor(PadButton button) => button switch
    {
        PadButton.Up => PadAction.Previous,
        PadButton.Down => PadAction.Next,
        PadButton.Left => PadAction.Left,
        PadButton.Right => PadAction.Right,
        PadButton.A => PadAction.Activate,
        PadButton.B or PadButton.Back => PadAction.Cancel,
        PadButton.LeftShoulder => PadAction.PagePrevious,
        PadButton.RightShoulder or PadButton.Start => PadAction.PageNext,
        _ => PadAction.None,
    };

    /// <summary>
    /// Steers <paramref name="window"/> with the pad while it is the window in front, until it closes.
    /// <paramref name="page"/> handles the page buttons and Cancel when the window has its own meaning for
    /// them; it returns false to have Cancel press the window's Cancel button as usual.
    /// </summary>
    public static void Attach(Window window, Func<PadAction, bool>? page = null)
    {
        if (Controllers is not { } pads)
            return;
        void OnButton(object? sender, PadButton button) => Dispatcher.UIThread.Post(() =>
        {
            if (!window.IsActive || window.OwnedWindows.Count > 0)
                return;
            Do(window, ActionFor(button), page);
        });
        pads.ButtonPressed += OnButton;
        window.Closed += (_, _) => pads.ButtonPressed -= OnButton;
    }

    private static void Do(Window window, PadAction action, Func<PadAction, bool>? page)
    {
        var focused = window.FocusManager?.GetFocusedElement() as Control;
        switch (action)
        {
            case PadAction.Previous or PadAction.Next:
                // An open list is moved through with the same buttons.
                if (focused is ComboBox { IsDropDownOpen: true } || focused?.FindAncestorOfType<ComboBoxItem>() is not null || focused is ComboBoxItem)
                {
                    Key(focused!, action == PadAction.Next ? Avalonia.Input.Key.Down : Avalonia.Input.Key.Up);
                    return;
                }
                Move(window, focused, action == PadAction.Next);
                break;
            case PadAction.Left or PadAction.Right:
                if (focused is not null)
                    Key(focused, action == PadAction.Right ? Avalonia.Input.Key.Right : Avalonia.Input.Key.Left);
                break;
            case PadAction.Activate:
                Activate(focused);
                break;
            case PadAction.Cancel:
                if (focused is ComboBox { IsDropDownOpen: true } open)
                {
                    open.IsDropDownOpen = false;
                    return;
                }
                if (page?.Invoke(action) == true)
                    return;
                if (window.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.IsCancel && b.IsEffectivelyVisible && b.IsEffectivelyEnabled) is { } cancel)
                    Click(cancel);
                break;
            case PadAction.PagePrevious or PadAction.PageNext:
                page?.Invoke(action);
                break;
        }
    }

    /// <summary>Moves to the next or previous control that takes the keyboard, showing where it is.</summary>
    private static void Move(Window window, Control? from, bool forward)
    {
        if (from is not null && window.FocusManager is FocusManager manager
            && manager.TryMoveFocus(forward ? NavigationDirection.Next : NavigationDirection.Previous))
            return;
        // Nothing has the focus yet: start at the first thing that can be pressed, ticked or picked from.
        window.GetVisualDescendants().OfType<Control>()
            .FirstOrDefault(c => c is Button or CheckBox or ComboBox && c.Focusable && c.IsEffectivelyVisible && c.IsEffectivelyEnabled)
            ?.Focus(NavigationMethod.Tab);
    }

    private static void Activate(Control? focused)
    {
        switch (focused)
        {
            case null:
                break;
            case ComboBox combo:
                combo.IsDropDownOpen = !combo.IsDropDownOpen;
                break;
            case ToggleButton toggle:
                // A tick box, a switch or a radio button: space is what ticks it.
                Key(toggle, Avalonia.Input.Key.Space);
                break;
            case Button button:
                Click(button);
                break;
            default:
                Key(focused, Avalonia.Input.Key.Enter);
                break;
        }
    }

    private static void Click(Button button)
    {
        if (!button.IsEffectivelyEnabled)
            return;
        if (button.Flyout is { } flyout)
        {
            flyout.ShowAt(button);
            return;
        }
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (button.Command is { } command && command.CanExecute(button.CommandParameter))
            command.Execute(button.CommandParameter);
    }

    /// <summary>Gives a control a key press as though it came from the keyboard.</summary>
    private static void Key(Control target, Key key)
    {
        target.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, Source = target });
        target.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = key, Source = target });
    }
}
