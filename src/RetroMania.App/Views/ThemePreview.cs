using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using RetroMania.App.Services;
using RetroMania.Core.Themes;

namespace RetroMania.App.Views;

/// <summary>
/// A small picture of the main window as a theme would draw it: its colours, its two fonts and where its
/// panes sit. Drawn from the theme alone, so a theme can be looked at without switching to it.
/// </summary>
public sealed class ThemePreview : Control
{
    /// <summary>The window size the picture is a miniature of.</summary>
    private const double WindowWidth = 1456;
    private const double WindowHeight = 908;
    private const double StatusHeight = 40;

    public static readonly StyledProperty<Theme?> SourceProperty =
        AvaloniaProperty.Register<ThemePreview, Theme?>(nameof(Source));

    static ThemePreview()
    {
        AffectsRender<ThemePreview>(SourceProperty);
    }

    /// <summary>The theme to draw.</summary>
    public Theme? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : 480;
        return new Size(width, Math.Round(width * WindowHeight / WindowWidth));
    }

    public override void Render(DrawingContext context)
    {
        if (Source is not { } theme || Bounds.Width < 40)
            return;
        var colours = ThemePalette.Resolve(theme.Colours);
        var brushes = new Dictionary<string, IBrush>();
        IBrush B(string key) => brushes.TryGetValue(key, out var b) ? b : brushes[key] = new SolidColorBrush(Color.Parse(colours[key]));

        // Everything is measured in the real window's pixels and scaled down.
        var s = Math.Min(Bounds.Width / WindowWidth, Bounds.Height / WindowHeight);
        var w = WindowWidth * s;
        var h = WindowHeight * s;
        var display = new Typeface(ThemeService.Font(theme.Fonts.Display), FontStyle.Normal, FontWeight.Bold);
        var body = new Typeface(ThemeService.Font(theme.Fonts.Body));

        void Box(Rect r, IBrush? fill, IBrush? line = null, double radius = 0) =>
            context.DrawRectangle(fill, line is null ? null : new Pen(line, 1), r, radius * s, radius * s);
        void Bar(double x, double y, double width, IBrush fill, double height = 9) =>
            context.DrawRectangle(fill, null, new Rect(x, y, Math.Max(0, width), height * s), height * s / 2, height * s / 2);
        double Text(string text, Typeface face, double size, IBrush brush, double x, double y)
        {
            var ft = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, Math.Max(5, size * s), brush);
            context.DrawText(ft, new Point(x, y));
            return ft.Width;
        }

        var window = new Rect((Bounds.Width - w) / 2, 0, w, h);
        using var clip = context.PushClip(new RoundedRect(window, 8));
        Box(window, B("Background"));
        var area = new Rect(window.X, window.Y, w, h - StatusHeight * s);

        // The game list is always down the left, the window's whole height; the theme's panes share the rest.
        const double navigation = 248;
        var main = new Rect(area.X + navigation * s, area.Y, area.Width - navigation * s, area.Height);
        var cells = theme.AsPlaced(WindowWidth - navigation, WindowHeight - StatusHeight).Where(c => c.Pane != PaneId.Navigation)
            .Prepend(new PaneRect { Pane = PaneId.Navigation });
        foreach (var cell in cells)
        {
            if (!cell.Visible)
                continue;
            var r = cell.Pane == PaneId.Navigation
                ? new Rect(window.X, window.Y, navigation * s, h)
                : new Rect(
                    main.X + cell.X / PaneRect.Columns * main.Width, main.Y + cell.Y / PaneRect.Rows * main.Height,
                    cell.W / PaneRect.Columns * main.Width, cell.H / PaneRect.Rows * main.Height);
            using var paneClip = context.PushClip(r);
            var wide = r.Width > r.Height * 2;
            switch (cell.Pane)
            {
                case PaneId.Navigation:
                    {
                        Box(r, B("Sidebar"), B("SidebarBorder"));
                        var x = r.X + 22 * s;
                        var y = r.Y + 30 * s;
                        var logo = Text("RETRO", display, 20, B("TextStrong"), x, y);
                        Text(" MANIA", display, 20, B("Magenta"), x + logo, y);
                        if (wide)
                        {
                            // Along the top or bottom: the sections run in a row.
                            for (var i = 0; i < 6 && x + 300 * s + i * 150 * s < r.Right - 100 * s; i++)
                                Bar(x + 300 * s + i * 150 * s, r.Y + r.Height / 2 - 4 * s, 100 * s, B(i == 1 ? "Magenta" : "TextNav"));
                            break;
                        }
                        y += 50 * s;
                        Box(new Rect(x - 6 * s, y, r.Width - 32 * s, 36 * s), B("Input"), B("InputBorder"), 10);
                        y += 62 * s;
                        for (var i = 0; i < 12 && y < r.Bottom - 20 * s; i++, y += 40 * s)
                        {
                            if (i is 4 or 9)
                            {
                                Bar(x, y + 4 * s, r.Width * 0.34, B("Cyan"), 7);
                                continue;
                            }
                            if (i == 6)
                            {
                                Box(new Rect(x - 6 * s, y - 12 * s, r.Width - 32 * s, 36 * s), B("SelectedNav"), null, 8);
                                Box(new Rect(x - 6 * s, y - 4 * s, 3 * s, 20 * s), B("Magenta"));
                            }
                            Bar(x + 8 * s, y, r.Width * (0.38 + i % 3 * 0.09), B(i == 6 ? "TextStrong" : "TextNav"));
                        }
                        break;
                    }
                case PaneId.TitleBar:
                    {
                        var x = r.X + 32 * s;
                        var title = Text("Arcade", display, 28, B("TextStrong"), x, r.Y + r.Height / 2 - 12 * s);
                        Bar(x + title + 18 * s, r.Y + r.Height / 2 + 2 * s, 70 * s, B("TextSecondary"), 8);
                        Bar(r.Right - 430 * s, r.Y + 14 * s, 90 * s, B("Cyan"), 8);
                        Bar(r.Right - 310 * s, r.Y + 14 * s, 56 * s, B("TextPrimary"), 8);
                        Bar(r.Right - 230 * s, r.Y + 14 * s, 70 * s, B("TextPrimary"), 8);
                        break;
                    }
                case PaneId.Featured:
                    {
                        var card = r.Deflate(new Thickness(16 * s, 12 * s));
                        Box(card, B("Panel"), B("PanelBorder"), 14);
                        var pad = 22 * s;
                        var upright = card.Height > card.Width * 1.1;
                        var art = upright
                            ? new Rect(card.X + pad, card.Y + pad, card.Width - 2 * pad, Math.Min(card.Width - 2 * pad, card.Height * 0.45))
                            : new Rect(card.X + pad, card.Y + pad, Math.Min((card.Height - 2 * pad) * 0.78, card.Width * 0.3), card.Height - 2 * pad);
                        Box(art, B("Placeholder"), null, 8);
                        var x = upright ? card.X + pad : art.Right + 28 * s;
                        var y = upright ? art.Bottom + 22 * s : card.Y + pad + 8 * s;
                        var room = card.Right - pad - x;
                        Bar(x, y, Math.Min(90 * s, room), B("Cyan"), 7);
                        Text("Galaxy Raiders", display, 30, B("TextStrong"), x, y + 18 * s);
                        Bar(x, y + 74 * s, room * 0.5, B("TextSecondary"), 8);
                        Bar(x, y + 100 * s, room * 0.86, B("TextPrimary"), 8);
                        Bar(x, y + 122 * s, room * 0.7, B("TextPrimary"), 8);
                        var buttons = Math.Min(y + 160 * s, card.Bottom - pad - 40 * s);
                        Box(new Rect(x, buttons, 120 * s, 40 * s), B("Magenta"), null, 10);
                        Bar(x + 36 * s, buttons + 16 * s, 48 * s, B("OnAccent"), 8);
                        Box(new Rect(x + 134 * s, buttons, 120 * s, 40 * s), null, B("Outline"), 10);
                        Bar(x + 164 * s, buttons + 16 * s, 60 * s, B("TextPrimary"), 8);
                        break;
                    }
                case PaneId.Info:
                    {
                        var card = r.Deflate(new Thickness(12 * s, 12 * s, 16 * s, 12 * s));
                        Box(card, B("Panel"), B("PanelBorder"), 14);
                        var pad = 20 * s;
                        var picture = new Rect(card.X + pad, card.Y + pad, wide ? card.Height - 2 * pad : card.Width - 2 * pad, wide ? card.Height - 2 * pad : Math.Min(150 * s, card.Height * 0.4));
                        Box(picture, B("Input"), null, 8);
                        var x = wide ? picture.Right + 24 * s : card.X + pad;
                        var y = wide ? card.Y + pad : picture.Bottom + 20 * s;
                        var room = card.Right - pad - x;
                        Text("Arcade", display, 20, B("TextStrong"), x, y);
                        for (var i = 0; i < 6 && y + 50 * s + i * 30 * s < card.Bottom - pad; i++)
                            Bar(x, y + 50 * s + i * 30 * s, room * (i % 2 == 0 ? 0.45 : 0.8), B(i % 2 == 0 ? "TextLabel" : "TextPrimary"), i % 2 == 0 ? 6 : 8);
                        break;
                    }
                default:
                    {
                        var x = r.X + 32 * s;
                        var right = r.Right - 24 * s;
                        var y = r.Y + 24 * s;
                        for (var i = 0; i < 3; i++)
                            Box(new Rect(x + i * 160 * s, y, 146 * s, 32 * s), B("Input"), B("ChipBorder"), 16);
                        y += 60 * s;
                        double[] columns = [0.06, 0.38, 0.5, 0.62, 0.8];
                        foreach (var c in columns)
                            Bar(x + (right - x) * c, y, 60 * s, B("TextLabel"), 6);
                        y += 30 * s;
                        for (var i = 0; y < r.Bottom - 10 * s; i++, y += 42 * s)
                        {
                            if (i == 1)
                                Box(new Rect(x, y - 13 * s, right - x, 38 * s), B("Hover"), B("Cyan"), 8);
                            Box(new Rect(x + 12 * s, y - 6 * s, 18 * s, 24 * s), B("Placeholder"));
                            Bar(x + (right - x) * columns[0], y, (right - x) * (0.16 + i % 4 * 0.035), B(i == 1 ? "TextStrong" : "TextPrimary"));
                            for (var c = 1; c < columns.Length; c++)
                                Bar(x + (right - x) * columns[c], y, (right - x) * (0.05 + (i + c) % 3 * 0.02), B("TextSecondary"), 8);
                        }
                        break;
                    }
            }
        }

        // The status line, in the body font.
        Box(new Rect(window.X, area.Bottom, w, 1), B("SidebarBorder"));
        Text("Ready", body, 12, B("TextMuted"), window.X + 40 * s, area.Bottom + 12 * s);
    }
}
