using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using SDL;

namespace RetroMania.App.Services;

/// <summary>A connected game controller.</summary>
public sealed record PadInfo(uint Id, string Name, string Kind, string Guid, int PlayerIndex);

public enum PadButton
{
    A,
    B,
    X,
    Y,
    Back,
    Start,
    Up,
    Down,
    Left,
    Right,
    LeftShoulder,
    RightShoulder,
}

/// <summary>
/// Reads game controllers with SDL3 on a background thread: lists connected pads, turns button
/// presses into events for navigating Retro Mania, and, while a game runs, closes the emulator when
/// Select (Back) and Start are held together for a second. SDL keeps reading pads while another
/// window has focus, so the quit combo works over any emulator without changing its settings.
/// </summary>
public sealed unsafe class ControllerService : IDisposable
{
    private static readonly TimeSpan QuitHold = TimeSpan.FromSeconds(1);

    private readonly Thread _thread;
    private readonly Dictionary<uint, nint> _open = [];
    private volatile bool _stop;
    private Process? _watched;
    private IReadOnlyList<PadInfo> _pads = [];

    public ControllerService()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "Controllers" };
    }

    public event EventHandler? PadsChanged;

    /// <summary>A button went down on any pad. Raised on the controller thread.</summary>
    public event EventHandler<PadButton>? ButtonPressed;

    /// <summary>The quit combo closed the running emulator.</summary>
    public event EventHandler? QuitRequested;

    /// <summary>View + Y was pressed while a game runs: open or close the Game Companion.</summary>
    public event EventHandler? CompanionRequested;

    public IReadOnlyList<PadInfo> Pads => _pads;

    public bool Available { get; private set; }

    public void Start() => _thread.Start();

    /// <summary>Watches <paramref name="process"/> for the quit combo until it exits.</summary>
    public void Watch(Process? process) => _watched = process;

    private void Run()
    {
        try
        {
            SDL3.SDL_SetHint(SDL3.SDL_HINT_JOYSTICK_ALLOW_BACKGROUND_EVENTS, "1"u8);
            if (!SDL3.SDL_Init(SDL_InitFlags.SDL_INIT_GAMEPAD))
                return;
        }
        catch (DllNotFoundException)
        {
            return;
        }
        Available = true;

        var held = new Dictionary<uint, HashSet<SDL_GamepadButton>>();
        var comboSince = (DateTime?)null;
        var companionHeld = false;
        while (!_stop)
        {
            SDL_Event e;
            while (SDL3.SDL_PollEvent(&e))
            {
                switch (e.Type)
                {
                    case SDL_EventType.SDL_EVENT_GAMEPAD_ADDED:
                        var pad = SDL3.SDL_OpenGamepad(e.gdevice.which);
                        if (pad is not null)
                            _open[(uint)e.gdevice.which] = (nint)pad;
                        RefreshPads();
                        break;
                    case SDL_EventType.SDL_EVENT_GAMEPAD_REMOVED:
                        if (_open.Remove((uint)e.gdevice.which, out var gone))
                            SDL3.SDL_CloseGamepad((SDL_Gamepad*)gone);
                        RefreshPads();
                        break;
                    case SDL_EventType.SDL_EVENT_GAMEPAD_BUTTON_DOWN:
                        var b = (SDL_GamepadButton)e.gbutton.button;
                        if (!held.TryGetValue((uint)e.gbutton.which, out var set))
                            held[(uint)e.gbutton.which] = set = [];
                        set.Add(b);
                        if (_watched is null && Map(b) is { } mapped)
                            ButtonPressed?.Invoke(this, mapped);
                        break;
                    case SDL_EventType.SDL_EVENT_GAMEPAD_BUTTON_UP:
                        if (held.TryGetValue((uint)e.gbutton.which, out var up))
                            up.Remove((SDL_GamepadButton)e.gbutton.button);
                        break;
                }
            }

            var companion = held.Values.Any(s => s.Contains(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_BACK) && s.Contains(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_NORTH));
            if (companion && !companionHeld && _watched is not null)
                CompanionRequested?.Invoke(this, EventArgs.Empty);
            companionHeld = companion;

            var combo = held.Values.Any(s => s.Contains(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_BACK) && s.Contains(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_START));
            if (combo && _watched is { } process)
            {
                comboSince ??= DateTime.UtcNow;
                if (DateTime.UtcNow - comboSince >= QuitHold)
                {
                    comboSince = null;
                    held.Clear();
                    Close(process);
                }
            }
            else
            {
                comboSince = null;
            }
            Thread.Sleep(16);
        }

        foreach (var p in _open.Values)
            SDL3.SDL_CloseGamepad((SDL_Gamepad*)p);
        SDL3.SDL_Quit();
    }

    /// <summary>Asks the emulator to close as if its window's close button was pressed, so it saves on exit; ends it if it won't.</summary>
    public void Close(Process process)
    {
        try
        {
            if (process.HasExited)
                return;
            QuitRequested?.Invoke(this, EventArgs.Empty);
            // A collection's script has no window of its own: end it and the game it started straight away.
            if (!process.CloseMainWindow() || !process.WaitForExit(8000))
                process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }
    }

    private void RefreshPads()
    {
        var list = new List<PadInfo>();
        foreach (var (id, ptr) in _open)
        {
            var jid = (SDL_JoystickID)id;
            var name = SDL3.SDL_GetGamepadNameForID(jid) ?? "Controller";
            var type = SDL3.SDL_GetGamepadTypeForID(jid);
            var guid = SDL3.SDL_GetGamepadGUIDForID(jid);
            list.Add(new PadInfo(id, name, KindName(type), GuidString(guid), SDL3.SDL_GetGamepadPlayerIndex((SDL_Gamepad*)ptr)));
        }
        _pads = list.OrderBy(p => p.PlayerIndex < 0 ? 99 : p.PlayerIndex).ThenBy(p => p.Id).ToList();
        PadsChanged?.Invoke(this, EventArgs.Empty);
    }

    private static string GuidString(SDL_GUID guid)
    {
        var bytes = new byte[16];
        for (var i = 0; i < 16; i++)
            bytes[i] = guid.data[i];
        return Convert.ToHexStringLower(bytes);
    }

    private static string KindName(SDL_GamepadType type) => type switch
    {
        SDL_GamepadType.SDL_GAMEPAD_TYPE_XBOX360 => "Xbox 360",
        SDL_GamepadType.SDL_GAMEPAD_TYPE_XBOXONE => "Xbox",
        SDL_GamepadType.SDL_GAMEPAD_TYPE_PS3 => "PlayStation 3",
        SDL_GamepadType.SDL_GAMEPAD_TYPE_PS4 => "PlayStation 4",
        SDL_GamepadType.SDL_GAMEPAD_TYPE_PS5 => "PlayStation 5",
        SDL_GamepadType.SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_PRO => "Switch Pro",
        _ => "Controller",
    };

    private static PadButton? Map(SDL_GamepadButton b) => b switch
    {
        SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH => PadButton.A,
        SDL_GamepadButton.SDL_GAMEPAD_BUTTON_EAST => PadButton.B,
        SDL_GamepadButton.SDL_GAMEPAD_BUTTON_WEST => PadButton.X,
        SDL_GamepadButton.SDL_GAMEPAD_BUTTON_NORTH => PadButton.Y,
        SDL_GamepadButton.SDL_GAMEPAD_BUTTON_BACK => PadButton.Back,
        SDL_GamepadButton.SDL_GAMEPAD_BUTTON_START => PadButton.Start,
        SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_UP => PadButton.Up,
        SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_DOWN => PadButton.Down,
        SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_LEFT => PadButton.Left,
        SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_RIGHT => PadButton.Right,
        SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_SHOULDER => PadButton.LeftShoulder,
        SDL_GamepadButton.SDL_GAMEPAD_BUTTON_RIGHT_SHOULDER => PadButton.RightShoulder,
        _ => null,
    };

    public void Dispose()
    {
        _stop = true;
        if (_thread.IsAlive)
            _thread.Join(500);
    }
}
