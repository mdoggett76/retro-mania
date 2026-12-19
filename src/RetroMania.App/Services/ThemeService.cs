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

    /// <summary>
    /// True while the theme on screen is one being worked on in the theme editor. It is shown exactly as it
    /// stands: panes not yet placed stay off the canvas, nothing is pinned away, and holes are not filled.
    /// </summary>
    public static bool IsDraft { get; private set; }

    private static string _look = "";

    public static void Apply(Theme theme, string? folder, bool draft = false)
    {
        IsDraft = draft;
        Current = draft ? theme.Clone() : theme.Clone().Normalise();
        Current.Id = theme.Id;
        Current.BuiltIn = theme.BuiltIn;
        CurrentFolder = folder is not null && Directory.Exists(folder) ? folder : null;
        Colours = ThemePalette.Resolve(Current.Colours);
        if (Application.Current is not { } app)
            return;
        // Moving a pane in the editor applies the theme many times a second: the colours and fonts are only
        // written again when they have changed.
        var look = string.Join('|', Colours.OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => c.Key + "=" + c.Value))
            + "|" + Current.Fonts.Display + "|" + Current.Fonts.Body;
        if (look != _look)
        {
            _look = look;
            Fill(app.Resources, Current.Colours, Current.Fonts);
        }

        if (app.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            foreach (var window in desktop.Windows.ToList())
                TitleBar.Apply(window);
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// Writes a set of colours and fonts into a resource dictionary under the names every screen looks up.
    /// The app's own dictionary themes everything; a window's own dictionary themes that window alone,
    /// which is how Big Screen can have colours of its own.
    /// </summary>
    public static void Fill(IResourceDictionary r, ThemeColours themeColours, ThemeFonts fonts)
    {
        var colours = ThemePalette.Resolve(themeColours);
        Color Colour(string key) => Color.Parse(colours[key]);
        foreach (var (key, hex) in colours)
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
            r[$"SystemAccentColorLight{n}"] = Color.Parse(ThemePalette.Mix(colours["Magenta"], "#FFFFFF", 0.15 * n));
            r[$"SystemAccentColorDark{n}"] = Color.Parse(ThemePalette.Mix(colours["Magenta"], "#000000", 0.15 * n));
        }

        r["DisplayFont"] = Font(fonts.Display);
        r["BodyFont"] = Font(fonts.Body);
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
