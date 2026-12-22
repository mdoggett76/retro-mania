using System.Globalization;
using SkiaSharp;

namespace RetroMania.Core.Library;

/// <summary>A game on the Year in Review picture: its name, machine, time played, and its cover if it has one.</summary>
public sealed record ReviewGame(string Title, string Machine, long Seconds, string? CoverFile);

/// <summary>
/// Year in Review: draws a period's play as one picture to share, 1080 by 1350, from the same numbers the
/// Summary screen shows. Nothing personal is on it but what was played and for how long.
/// </summary>
public static class YearInReview
{
    public const int Width = 1080, Height = 1350;

    private static readonly SKColor Ink = new(0xF4, 0xF2, 0xFF), Soft = new(0xB4, 0xB0, 0xD6), Faint = new(0x7C, 0x78, 0xA6),
        Pink = new(0xFF, 0x3D, 0xA5), Cyan = new(0x2D, 0xE2, 0xE6), Gold = new(0xFF, 0xC8, 0x57), Panel = new(0x1A, 0x18, 0x33), Track = new(0x2A, 0x27, 0x4D);

    /// <summary>The picture's heading for a period: "My 2026 in games", "My December 2026 in games", "My gaming so far".</summary>
    public static string Heading(StatsPeriod period) => period.Year is null ? "My gaming so far" : $"My {period.Name} in games";

    /// <summary>Time in words that read well in big type: "42 hours", "1 hour", "35 minutes".</summary>
    public static string Hours(long seconds)
    {
        if (seconds < 3600)
        {
            var minutes = Math.Max(1, seconds / 60);
            return minutes == 1 ? "1 minute" : $"{minutes} minutes";
        }
        var hours = (long)Math.Round(seconds / 3600.0, MidpointRounding.AwayFromZero);
        return hours == 1 ? "1 hour" : string.Format(CultureInfo.CurrentCulture, "{0:N0} hours", hours);
    }

    private static string Short(long seconds) => seconds < 3600
        ? $"{Math.Max(1, seconds / 60)}m"
        : seconds < 36000 ? $"{seconds / 3600}h {seconds % 3600 / 60:00}m" : string.Format(CultureInfo.CurrentCulture, "{0:N0}h", seconds / 3600);

    /// <summary>Draws the picture as a PNG.</summary>
    public static byte[] Render(PlayStats stats, IReadOnlyList<ReviewGame> topGames)
    {
        using var surface = SKSurface.Create(new SKImageInfo(Width, Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        var c = surface.Canvas;
        using var regular = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Normal) ?? SKTypeface.Default;
        using var bold = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold) ?? SKTypeface.Default;

        // A night sky over a neon grid.
        using (var sky = new SKPaint())
        {
            sky.Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, Height),
                [new SKColor(0x0B, 0x0A, 0x1C), new SKColor(0x1B, 0x0E, 0x3A), new SKColor(0x3A, 0x10, 0x4E)], [0f, 0.7f, 1f], SKShaderTileMode.Clamp);
            c.DrawRect(0, 0, Width, Height, sky);
        }
        using (var grid = new SKPaint { Color = Pink.WithAlpha(70), StrokeWidth = 2, IsAntialias = true, Style = SKPaintStyle.Stroke })
        {
            const float horizon = 1215;
            for (var i = 0; i < 7; i++)
            {
                var y = horizon + (Height - horizon) * (i * i / 36f);
                c.DrawLine(0, y, Width, y, grid);
            }
            for (var i = -8; i <= 8; i++)
                c.DrawLine(Width / 2f + i * 26, horizon, Width / 2f + i * 150, Height, grid);
        }

        void Text(string text, float x, float y, float size, SKColor color, bool strong = false, SKTextAlign align = SKTextAlign.Left, float maxWidth = 0)
        {
            using var font = new SKFont(strong ? bold : regular, size) { Subpixel = true };
            using var paint = new SKPaint { Color = color, IsAntialias = true };
            if (maxWidth > 0 && font.MeasureText(text) > maxWidth)
            {
                while (text.Length > 1 && font.MeasureText(text + "…") > maxWidth)
                    text = text[..^1];
                text = text.TrimEnd() + "…";
            }
            c.DrawText(text, x, y, align, font, paint);
        }

        void Box(float x, float y, float w, float h, SKColor color, float radius = 22)
        {
            using var paint = new SKPaint { Color = color, IsAntialias = true };
            c.DrawRoundRect(x, y, w, h, radius, radius, paint);
        }

        const float left = 64, right = Width - 64, wide = right - left;
        Text("R E T R O   M A N I A", left, 92, 26, Cyan, strong: true);
        Text(Heading(stats.Period), left, 172, 68, Ink, strong: true, maxWidth: wide);

        // Three headline numbers.
        (string Value, string Label)[] tiles =
        [
            (Hours(stats.TotalSeconds), "played"),
            (stats.Games.Count.ToString("N0", CultureInfo.CurrentCulture), stats.Games.Count == 1 ? "game played" : "games played"),
            (stats.DaysPlayed.ToString("N0", CultureInfo.CurrentCulture), stats.DaysPlayed == 1 ? "day with a game" : "days with a game"),
        ];
        var tileWidth = (wide - 2 * 20) / 3;
        for (var i = 0; i < tiles.Length; i++)
        {
            var x = left + i * (tileWidth + 20);
            Box(x, 216, tileWidth, 150, Panel);
            Text(tiles[i].Value, x + 24, 290, 46, i == 0 ? Pink : Ink, strong: true, maxWidth: tileWidth - 48);
            Text(tiles[i].Label, x + 24, 332, 24, Soft, maxWidth: tileWidth - 48);
        }

        // The games played most, each with its cover and a bar.
        Text("MOST PLAYED", left, 426, 22, Faint, strong: true);
        var most = Math.Max(1, topGames.Count == 0 ? 1 : topGames.Max(g => g.Seconds));
        var gameY = 452f;
        for (var i = 0; i < Math.Min(5, topGames.Count); i++)
        {
            var g = topGames[i];
            Box(left, gameY, wide, 104, Panel, 18);
            Text((i + 1).ToString(CultureInfo.InvariantCulture), left + 22, gameY + 66, 40, i == 0 ? Gold : Faint, strong: true);
            DrawCover(c, g.CoverFile, left + 72, gameY + 12, 80, 80);
            Text(g.Title, left + 172, gameY + 46, 32, Ink, strong: true, maxWidth: wide - 172 - 170);
            Text(g.Machine, left + 172, gameY + 80, 22, Soft, maxWidth: 300);
            Text(Short(g.Seconds), right - 22, gameY + 46, 30, Cyan, strong: true, align: SKTextAlign.Right);
            Box(left + 490, gameY + 66, 360, 10, Track, 5);
            Box(left + 490, gameY + 66, Math.Max(10, 360f * g.Seconds / most), 10, i == 0 ? Pink : Cyan, 5);
            gameY += 116;
        }
        if (topGames.Count == 0)
            Text("Nothing played in this time yet.", left, gameY + 40, 30, Soft);

        // Machines and genres side by side.
        var halfWidth = (wide - 24) / 2;
        var listY = 452f + 5 * 116 + 26;
        Shares("TOP MACHINES", stats.Machines, left, Pink);
        Shares("TOP GENRES", stats.Genres, left + halfWidth + 24, Cyan);

        void Shares(string title, IReadOnlyList<PlayAmount> amounts, float x, SKColor color)
        {
            Text(title, x, listY, 22, Faint, strong: true);
            var top = amounts.Take(3).ToList();
            var biggest = Math.Max(1, top.Count == 0 ? 1 : top.Max(a => a.Seconds));
            for (var i = 0; i < top.Count; i++)
            {
                var y = listY + 44 + i * 58;
                Text(top[i].Name, x, y, 26, Ink, maxWidth: halfWidth - 110);
                Text(Short(top[i].Seconds), x + halfWidth, y, 24, Soft, align: SKTextAlign.Right);
                Box(x, y + 12, halfWidth, 8, Track, 4);
                Box(x, y + 12, Math.Max(8, halfWidth * top[i].Seconds / biggest), 8, color, 4);
            }
        }

        // One line of records, where there are any.
        var facts = new List<string>();
        if (stats.LongestStreak > 1)
            facts.Add($"{stats.LongestStreak} days in a row");
        if (stats.LongestSession is { } session)
            facts.Add($"longest sitting {Short(session.Seconds)} of {session.Title}");
        if (facts.Count > 0)
            Text(string.Join("   ·   ", facts), left, 1290, 24, Soft, maxWidth: wide - 250);
        Text("Made with Retro Mania", right, 1290, 24, Ink, strong: true, align: SKTextAlign.Right);

        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>Draws a cover fitted inside a rounded square; a plain square when there is no cover or it can't be read.</summary>
    private static void DrawCover(SKCanvas c, string? file, float x, float y, float w, float h)
    {
        var area = new SKRect(x, y, x + w, y + h);
        using (var back = new SKPaint { Color = Track, IsAntialias = true })
            c.DrawRoundRect(area, 10, 10, back);
        if (file is null || !File.Exists(file))
            return;
        try
        {
            using var bitmap = SKBitmap.Decode(file);
            if (bitmap is null || bitmap.Width == 0 || bitmap.Height == 0)
                return;
            var scale = Math.Min(w / bitmap.Width, h / bitmap.Height);
            var (dw, dh) = (bitmap.Width * scale, bitmap.Height * scale);
            var into = new SKRect(x + (w - dw) / 2, y + (h - dh) / 2, x + (w + dw) / 2, y + (h + dh) / 2);
            using var image = SKImage.FromBitmap(bitmap);
            using var paint = new SKPaint { IsAntialias = true };
            c.DrawImage(image, into, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // A cover that can't be read is left as the plain square.
        }
    }
}
