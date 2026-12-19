using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using RetroMania.Core.Themes;

namespace RetroMania.App.Services;

/// <summary>
/// Puts a theme on screen while the app runs. Colours and fonts are the app's resources, which every screen
/// looks up live, so every open window follows at once; the main window lays its panes out from
/// <see cref="Current"/> when <see cref="Changed"/> fires.
/// </summary>
public static class ThemeService
{
    /// <summary>The theme on screen now. Before any is applied, the built-in default.</summary>
    public static Theme Current { get; private set; } = BuiltInThemes.NeonArcade();

    /// <summary>The folder holding the current theme's pictures, or null for a built-in theme.</summary>
    public static string? CurrentFolder { get; private set; }

    /// <summary>The current theme's colours by name (see <see cref="ThemePalette.Keys"/>).</summary>
    public static IReadOnlyDictionary<string, string> Colours { get; private set; } = ThemePalette.Resolve(Current.Colours);

    /// <summary>Raised on the UI thread after a theme has been applied.</summary>
    public static event Action? Changed;

    public static Color Colour(string key) => Color.Parse(Colours[key]);

    public static void Apply(Theme theme, string? folder)
    {
        Current = theme.Clone().Normalise();
        Current.Id = theme.Id;
        Current.BuiltIn = theme.BuiltIn;
        CurrentFolder = folder is not null && Directory.Exists(folder) ? folder : null;
        Colours = ThemePalette.Resolve(Current.Colours);
        if (Application.Current is not { } app)
            return;
        var r = app.Resources;
        foreach (var (key, hex) in Colours)
            r[key + "Brush"] = new SolidColorBrush(Color.Parse(hex)).ToImmutable();

        // Shades of the window's colour laid over pictures, and faint washes of the text colour.
        var bg = Colour("Background");
        var strong = Colour("TextStrong");
        r["BackgroundColor"] = bg;
        r["Scrim00Color"] = Faded(bg, 0x00);
        r["Scrim10Color"] = Faded(bg, 0x10);
        r["Scrim80Color"] = Faded(bg, 0x80);
        r["ScrimE0Color"] = Faded(bg, 0xE0);
        r["ScrimEEColor"] = Faded(bg, 0xEE);
        r["ScrimLabelBrush"] = new SolidColorBrush(Faded(bg, 0xCC)).ToImmutable();
        r["ScrimSplashBrush"] = new SolidColorBrush(Faded(bg, 0xC0)).ToImmutable();
        r["TintBrush"] = new SolidColorBrush(Faded(strong, 0x0F)).ToImmutable();
        r["TintStrongBrush"] = new SolidColorBrush(Faded(strong, 0x1F)).ToImmutable();
        // The Fluent theme's own selection marker.
        r["ListViewItemSelectionIndicatorFill"] = r["MagentaBrush"];

        // The Fluent theme's accent, which it uses for tick boxes, sliders, the focus ring and tab markers.
        var accent = Colour("Magenta");
        r["SystemAccentColor"] = accent;
        foreach (var n in new[] { 1, 2, 3 })
        {
            r[$"SystemAccentColorLight{n}"] = Color.Parse(ThemePalette.Mix(Colours["Magenta"], "#FFFFFF", 0.15 * n));
            r[$"SystemAccentColorDark{n}"] = Color.Parse(ThemePalette.Mix(Colours["Magenta"], "#000000", 0.15 * n));
        }

        r["DisplayFont"] = Font(Current.Fonts.Display);
        r["BodyFont"] = Font(Current.Fonts.Body);

        if (app.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            foreach (var window in desktop.Windows.ToList())
                TitleBar.Apply(window);
        }
        Changed?.Invoke();
    }

    private static Color Faded(Color c, byte alpha) => new(alpha, c.R, c.G, c.B);

    /// <summary>A font by its name in <see cref="ThemeFonts.Choices"/>: the two shipped with the app, or one Windows has.</summary>
    public static FontFamily Font(string name) => name switch
    {
        "Chakra Petch" => new FontFamily("avares://RetroMania/Assets/Fonts#Chakra Petch"),
        "Inter" => new FontFamily("fonts:Inter#Inter"),
        _ => new FontFamily(name),
    };
}
