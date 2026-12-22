using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace RetroMania.App.Services;

/// <summary>
/// A keyboard shortcut, Ctrl+Shift+Q, that closes the running game from any emulator, for collections whose own
/// quit key is hard to reach (C64 Dreams uses Esc with the number pad's minus key held). Registered only while a
/// game is running, so it doesn't take the keys from other programs the rest of the time.
/// </summary>
public sealed partial class QuitKey : IDisposable
{
    public const string Shortcut = "Ctrl+Shift+Q";

    private const int HotkeyId = 0x524D, CompanionId = 0x524E;
    private const uint ModControl = 0x2, ModShift = 0x4, ModNoRepeat = 0x4000, VkQ = 0x51, VkH = 0x48;
    private const uint WmHotkey = 0x0312, WmQuit = 0x0012;

    private readonly Action<Process> _close;
    private Thread? _thread;
    private uint _threadId;

    public QuitKey(Action<Process> close) => _close = close;

    /// <summary>Ctrl+Shift+H was pressed while a game runs: open or close the Game Companion.</summary>
    public event EventHandler? CompanionRequested;

    /// <summary>Listens for the shortcut until <see cref="Stop"/>, closing <paramref name="process"/> when it is pressed.</summary>
    public void Watch(Process process)
    {
        Stop();
        var ready = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            _threadId = GetCurrentThreadId();
            var registered = RegisterHotKey(IntPtr.Zero, HotkeyId, ModControl | ModShift | ModNoRepeat, VkQ);
            var companion = RegisterHotKey(IntPtr.Zero, CompanionId, ModControl | ModShift | ModNoRepeat, VkH);
            ready.Set();
            if (!registered && !companion)
                return;
            while (GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                if (msg.Message == WmHotkey && (int)msg.WParam == HotkeyId)
                {
                    try
                    {
                        if (!process.HasExited)
                            _close(process);
                    }
                    catch (InvalidOperationException)
                    {
                    }
                }
                else if (msg.Message == WmHotkey && (int)msg.WParam == CompanionId)
                {
                    CompanionRequested?.Invoke(this, EventArgs.Empty);
                }
            }
            UnregisterHotKey(IntPtr.Zero, HotkeyId);
            UnregisterHotKey(IntPtr.Zero, CompanionId);
        })
        { IsBackground = true, Name = "Quit key" };
        _thread.Start();
        ready.Wait(2000);
        var watching = _thread;
        var threadId = _threadId;
        _ = process.WaitForExitAsync().ContinueWith(_ =>
        {
            // The game has ended: give the keys back, unless another game is already being watched.
            if (ReferenceEquals(_thread, watching))
                PostThreadMessageW(threadId, WmQuit, IntPtr.Zero, IntPtr.Zero);
        }, TaskScheduler.Default);
    }

    public void Stop()
    {
        if (_thread is { IsAlive: true } thread)
        {
            PostThreadMessageW(_threadId, WmQuit, IntPtr.Zero, IntPtr.Zero);
            thread.Join(2000);
        }
        _thread = null;
    }

    public void Dispose() => Stop();

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public IntPtr Hwnd;
        public uint Message;
        public IntPtr WParam;
        public IntPtr LParam;
        public uint Time;
        public int X;
        public int Y;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnregisterHotKey(IntPtr hWnd, int id);

    [LibraryImport("user32.dll")]
    private static partial int GetMessageW(out Msg msg, IntPtr hWnd, uint min, uint max);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostThreadMessageW(uint threadId, uint msg, IntPtr wParam, IntPtr lParam);

    [LibraryImport("kernel32.dll")]
    private static partial uint GetCurrentThreadId();
}
