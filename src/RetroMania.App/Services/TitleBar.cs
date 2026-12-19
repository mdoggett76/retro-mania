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
    /// <summary>A theme colour as Windows wants it: 0x00BBGGRR.</summary>
    private static uint Bgr(string key)
    {
        var c = ThemeService.Colour(key);
        return (uint)(c.B << 16 | c.G << 8 | c.R);
    }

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
        Set(handle.Handle, CaptionColor, Bgr("Sidebar"));
        Set(handle.Handle, BorderColor, Bgr("PanelBorder"));
        Set(handle.Handle, TextColor, Bgr("TextPrimary"));
    }

    private static void Set(IntPtr window, int attribute, uint value) =>
        _ = DwmSetWindowAttribute(window, attribute, ref value, sizeof(uint));

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(IntPtr window, int attribute, ref uint value, int size);
}
