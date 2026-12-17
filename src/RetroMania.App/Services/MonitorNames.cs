using System;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Threading;

namespace RetroMania.App.Services;

/// <summary>Windows' device name (\\.\DISPLAY1) for the monitor a window is on, for emulators that take one.</summary>
public static partial class MonitorNames
{
    public static string? For(Window window)
    {
        if (!OperatingSystem.IsWindows())
            return null;
        if (!Dispatcher.UIThread.CheckAccess())
            return Dispatcher.UIThread.Invoke(() => For(window));
        if (window.Screens.ScreenFromWindow(window)?.TryGetPlatformHandle() is not { } handle || handle.Handle == IntPtr.Zero)
            return null;
        var info = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>() };
        return GetMonitorInfoW(handle.Handle, ref info) ? info.Device : null;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfoEx
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string Device;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfoEx info);
}
