using System;
using System.Runtime.InteropServices;
using Avalonia.Controls;

namespace RetroMania.App.Services;

/// <summary>
/// Colours the Windows title bar of Settings, the import screens and the other dialogs to match the app.
/// Left alone, Windows paints it in the user's accent colour, which can be anything. The main window draws its own.
/// </summary>
public static partial class TitleBar
{
    // Colours are 0x00BBGGRR.
    private const uint Caption = 0x001C0F0F; // #0F0F1C, the sidebar
    private const uint Border = 0x004A2525;  // #25254A, panel borders
    private const uint Text = 0x00F7ECEC;    // #ECECF7

    private const int UseDarkMode = 20;
    private const int BorderColor = 34;
    private const int CaptionColor = 35;
    private const int TextColor = 36;

    public static void Apply(Window window)
    {
        if (!OperatingSystem.IsWindows() || window.TryGetPlatformHandle() is not { } handle || handle.Handle == IntPtr.Zero)
            return;
        // Dark buttons and text on Windows 10; the colours themselves need Windows 11 and are ignored before it.
        Set(handle.Handle, UseDarkMode, 1);
        Set(handle.Handle, CaptionColor, Caption);
        Set(handle.Handle, BorderColor, Border);
        Set(handle.Handle, TextColor, Text);
    }

    private static void Set(IntPtr window, int attribute, uint value) =>
        _ = DwmSetWindowAttribute(window, attribute, ref value, sizeof(uint));

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(IntPtr window, int attribute, ref uint value, int size);
}
