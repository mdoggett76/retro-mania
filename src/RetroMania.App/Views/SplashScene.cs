using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace RetroMania.App.Views;

/// <summary>
/// The animated splash: a small software 3D renderer drawing a neon grid running to the horizon,
/// a striped sun, a starfield flying past and a spinning, lit cube, with the Retro Mania name on top.
/// Everything is projected by hand and drawn with Avalonia's own drawing calls, once per frame.
/// </summary>
public sealed class SplashScene : Control
{
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly List<(double X, double Y, double Z)> _stars = [];
    private bool _running;

    /// <summary>Draws the scene as it is at this many seconds, in place of the clock: for saving frames.</summary>
    public double? FixedTime { get; set; }

    private static readonly Color Background = Color.Parse("#0B0B14");
    private static readonly Color Magenta = Color.Parse("#FF3EA5");
    private static readonly Color Cyan = Color.Parse("#22E4F2");
    private static readonly Color Purple = Color.Parse("#8A5CFF");
    private static readonly Color Sun1 = Color.Parse("#FFD23E");

    /// <summary>The pictures on the cube: the four sides in order round it, then the top. A missing one leaves a plain face.</summary>
    private readonly Bitmap?[] _faces = new Bitmap?[5];

    public SplashScene()
    {
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);
        for (var i = 0; i < _faces.Length; i++)
        {
            try
            {
                using var stream = AssetLoader.Open(new Uri($"avares://RetroMania/Assets/Splash/cube{i + 1}.png"));
                _faces[i] = new Bitmap(stream);
            }
            catch (Exception)
            {
                _faces[i] = null;
            }
        }
        var rng = new Random(7);
        for (var i = 0; i < 160; i++)
            _stars.Add((rng.NextDouble() * 40 - 20, rng.NextDouble() * 14 - 2, rng.NextDouble() * 40 + 1));
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _running = true;
        RequestFrame();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _running = false;
        base.OnDetachedFromVisualTree(e);
    }

    private void RequestFrame() => TopLevel.GetTopLevel(this)?.RequestAnimationFrame(_ =>
    {
        if (!_running)
            return;
        InvalidateVisual();
        RequestFrame();
    });

    public override void Render(DrawingContext dc)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w < 10 || h < 10)
            return;
        var t = FixedTime ?? _clock.Elapsed.TotalSeconds;
        var focal = w * 0.9;
        var horizon = h * 0.62;
        var cx = w / 2;

        // Sky
        dc.FillRectangle(new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Color.Parse("#07070F"), 0), new GradientStop(Color.Parse("#1A0B2E"), 0.62), new GradientStop(Background, 0.621) },
        }, new Rect(0, 0, w, h));

        // Projection: camera at the origin looking down +z, y up.
        Point Project(double x, double y, double z) => new(cx + focal * x / z, horizon - focal * (y - 0.0) / z);

        // Stars fly towards the viewer and wrap round.
        foreach (var (sx, sy, sz0) in _stars)
        {
            var z = sz0 - t * 6 % 40;
            if (z < 1)
                z += 40;
            var p = Project(sx, sy + 0.6, z);
            if (p.Y > horizon - 2)
                continue;
            var near = 1 - z / 41;
            var size = 0.6 + near * 2.2;
            dc.DrawEllipse(new SolidColorBrush(Colors.White, 0.25 + near * 0.7), null, p, size, size);
        }

        // Sun on the horizon, cut by stripes that drift down.
        var sunR = h * 0.24;
        var sunC = new Point(cx, horizon - sunR * 0.35);
        dc.DrawEllipse(new RadialGradientBrush
        {
            GradientStops = { new GradientStop(Color.FromArgb(90, Magenta.R, Magenta.G, Magenta.B), 0.55), new GradientStop(Color.FromArgb(0, Magenta.R, Magenta.G, Magenta.B), 1) },
        }, null, sunC, sunR * 1.7, sunR * 1.7);
        using (dc.PushClip(new Rect(0, 0, w, horizon)))
        {
            dc.DrawEllipse(new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Sun1, 0), new GradientStop(Magenta, 0.75) },
            }, null, sunC, sunR, sunR);
            var stripe = sunR / 7;
            var drift = t * 10 % stripe;
            for (var y = sunC.Y + drift; y < sunC.Y + sunR; y += stripe)
            {
                var gap = 1.5 + (y - sunC.Y) / sunR * stripe * 0.5;
                dc.FillRectangle(new SolidColorBrush(Color.Parse("#1A0B2E")), new Rect(sunC.X - sunR, y, sunR * 2, gap));
            }
        }

        // Floor grid at y = -1.2, rolling towards the viewer.
        const double floor = -1.2;
        const double spacing = 1.4;
        var roll = t * 3.2 % spacing;
        for (var z = 40.0 - roll; z > 1.2; z -= spacing)
        {
            var a = Project(-60, floor, z);
            var b = Project(60, floor, z);
            var fade = Math.Clamp(1 - z / 40, 0, 1);
            dc.DrawLine(new Pen(new SolidColorBrush(Magenta, fade * 0.9), 1 + fade * 1.5), a, b);
        }
        for (var x = -30.0; x <= 30; x += spacing)
        {
            var a = Project(x, floor, 40);
            var b = Project(x, floor, 1.2);
            dc.DrawLine(new Pen(new LinearGradientBrush
            {
                StartPoint = new RelativePoint(a, RelativeUnit.Absolute),
                EndPoint = new RelativePoint(b, RelativeUnit.Absolute),
                GradientStops = { new GradientStop(Color.FromArgb(60, Magenta.R, Magenta.G, Magenta.B), 0), new GradientStop(Magenta, 1) },
            }, 1.4), a, b);
        }
        dc.DrawLine(new Pen(new SolidColorBrush(Cyan, 0.8), 1.5), new Point(0, horizon), new Point(w, horizon));

        DrawCube(dc, t, Project, _faces);
        DrawTitle(dc, w, h, t);
    }

    /// <summary>
    /// The cube's faces as corners seen from outside: top left, top right, bottom right, bottom left, so a picture
    /// sits the right way up. The four sides follow each other round the cube; then the top, then the bottom.
    /// </summary>
    private static readonly (double X, double Y, double Z)[][] FaceCorners =
    [
        [(-1, 1, -1), (1, 1, -1), (1, -1, -1), (-1, -1, -1)],
        [(1, 1, -1), (1, 1, 1), (1, -1, 1), (1, -1, -1)],
        [(1, 1, 1), (-1, 1, 1), (-1, -1, 1), (1, -1, 1)],
        [(-1, 1, 1), (-1, 1, -1), (-1, -1, -1), (-1, -1, 1)],
        [(-1, 1, 1), (1, 1, 1), (1, 1, -1), (-1, 1, -1)],
        [(-1, -1, -1), (1, -1, -1), (1, -1, 1), (-1, -1, 1)],
    ];

    private static void DrawCube(DrawingContext dc, double t, Func<double, double, double, Point> project, Bitmap?[] pictures)
    {
        double ay = t * 0.9, ax = -0.5 + Math.Sin(t * 0.7) * 0.2;
        var centre = (X: 0.0, Y: -0.15 + Math.Sin(t * 1.6) * 0.06, Z: 6.4);
        const double s = 0.5;
        // Rotate about y, then x.
        (double X, double Y, double Z) Turn((double X, double Y, double Z) p)
        {
            double x = p.X * s, y = p.Y * s, z = p.Z * s;
            double x1 = x * Math.Cos(ay) + z * Math.Sin(ay), z1 = -x * Math.Sin(ay) + z * Math.Cos(ay);
            double y2 = y * Math.Cos(ax) - z1 * Math.Sin(ax), z2 = y * Math.Sin(ax) + z1 * Math.Cos(ax);
            return (x1, y2, z2);
        }

        Color[] colours = [Magenta, Purple, Magenta, Purple, Cyan, Cyan];
        var light = Normalise((-0.4, 0.7, -0.6));
        var visible = new List<(double Depth, (double X, double Y, double Z)[] Corners, int Face, double Shade)>();
        for (var f = 0; f < FaceCorners.Length; f++)
        {
            var q = Array.ConvertAll(FaceCorners[f], Turn);
            var (a, b, c) = (q[0], q[1], q[2]);
            var n = Normalise(Cross((b.X - a.X, b.Y - a.Y, b.Z - a.Z), (c.X - a.X, c.Y - a.Y, c.Z - a.Z)));
            var centreOfFace = (X: 0.0, Y: 0.0, Z: 0.0);
            foreach (var p in q)
                centreOfFace = (centreOfFace.X + p.X / 4, centreOfFace.Y + p.Y / 4, centreOfFace.Z + p.Z / 4);
            // Outward normal: flip it if it points at the cube's middle.
            if (Dot(n, centreOfFace) < 0)
                n = (-n.X, -n.Y, -n.Z);
            var world = (X: centreOfFace.X + centre.X, Y: centreOfFace.Y + centre.Y, Z: centreOfFace.Z + centre.Z);
            if (Dot(n, world) >= 0)
                continue; // facing away from the camera
            var shade = 0.35 + 0.65 * Math.Max(0, Dot(n, light));
            visible.Add((world.Z, q, f, shade));
        }
        visible.Sort((p, q) => q.Depth.CompareTo(p.Depth));

        Point At((double X, double Y, double Z) p) => project(p.X + centre.X, p.Y + centre.Y, p.Z + centre.Z);

        // Glow underneath, then the faces, then bright edges.
        var mid = project(centre.X, centre.Y, centre.Z);
        dc.DrawEllipse(new RadialGradientBrush
        {
            GradientStops = { new GradientStop(Color.FromArgb(110, Cyan.R, Cyan.G, Cyan.B), 0), new GradientStop(Color.FromArgb(0, Cyan.R, Cyan.G, Cyan.B), 1) },
        }, null, mid, 140, 140);
        foreach (var (_, corners, face, shade) in visible)
        {
            var pts = Array.ConvertAll(corners, At);
            var geo = new StreamGeometry();
            using (var g = geo.Open())
            {
                g.BeginFigure(pts[0], true);
                for (var i = 1; i < pts.Length; i++)
                    g.LineTo(pts[i]);
                g.EndFigure(true);
            }
            var picture = face < pictures.Length ? pictures[face] : null;
            if (picture is null)
            {
                var colour = colours[face];
                var fill = Color.FromArgb(255, (byte)(colour.R * shade), (byte)(colour.G * shade), (byte)(colour.B * shade));
                dc.DrawGeometry(new SolidColorBrush(fill), null, geo);
            }
            else
            {
                dc.DrawGeometry(Brushes.Black, null, geo);
                using (dc.PushGeometryClip(geo))
                    DrawPicture(dc, picture, corners, At);
                // The light: a face turned away from it is darker. Pictures are dimmed less than plain colour, to stay readable.
                dc.DrawGeometry(new SolidColorBrush(Colors.Black, (1 - shade) * 0.75), null, geo);
            }
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(Colors.White, 0.25), 6, lineJoin: PenLineJoin.Round), geo);
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(Colors.White, 0.95), 1.6, lineJoin: PenLineJoin.Round), geo);
        }
    }

    /// <summary>
    /// Draws a picture on a face in perspective. The face is cut into a grid of small pieces; each piece's corners
    /// are placed exactly, and the piece itself is drawn straight, which is too small an error to see.
    /// </summary>
    private static void DrawPicture(DrawingContext dc, Bitmap picture, (double X, double Y, double Z)[] corners,
        Func<(double X, double Y, double Z), Point> at)
    {
        const int cells = 8;
        var (tl, tr, br, bl) = (corners[0], corners[1], corners[2], corners[3]);
        (double X, double Y, double Z) On(double u, double v)
        {
            var top = (X: tl.X + (tr.X - tl.X) * u, Y: tl.Y + (tr.Y - tl.Y) * u, Z: tl.Z + (tr.Z - tl.Z) * u);
            var bottom = (X: bl.X + (br.X - bl.X) * u, Y: bl.Y + (br.Y - bl.Y) * u, Z: bl.Z + (br.Z - bl.Z) * u);
            return (top.X + (bottom.X - top.X) * v, top.Y + (bottom.Y - top.Y) * v, top.Z + (bottom.Z - top.Z) * v);
        }

        var grid = new Point[cells + 1, cells + 1];
        for (var i = 0; i <= cells; i++)
            for (var j = 0; j <= cells; j++)
                grid[i, j] = at(On((double)i / cells, (double)j / cells));

        double w = picture.Size.Width, h = picture.Size.Height;
        double cw = w / cells, ch = h / cells;
        for (var i = 0; i < cells; i++)
            for (var j = 0; j < cells; j++)
            {
                Point p00 = grid[i, j], p10 = grid[i + 1, j], p01 = grid[i, j + 1];
                // Maps the piece's rectangle in the picture onto its place on the screen.
                var m = new Matrix((p10.X - p00.X) / cw, (p10.Y - p00.Y) / cw, (p01.X - p00.X) / ch, (p01.Y - p00.Y) / ch, p00.X, p00.Y);
                using (dc.PushTransform(m))
                {
                    // A little over the edge on each side, so no gaps show between pieces.
                    const double over = 0.6;
                    var source = new Rect(i * cw - over, j * ch - over, cw + over * 2, ch + over * 2).Intersect(new Rect(0, 0, w, h));
                    dc.DrawImage(picture, source, new Rect(source.X - i * cw, source.Y - j * ch, source.Width, source.Height));
                }
            }
    }

    private void DrawTitle(DrawingContext dc, double w, double h, double t)
    {
        var font = this.TryFindResource("DisplayFont", out var f) && f is FontFamily ff ? ff : FontFamily.Default;
        var face = new Typeface(font, FontStyle.Normal, FontWeight.Bold);
        var pulse = 0.75 + Math.Sin(t * 3) * 0.25;
        var size = h * 0.13;
        var text = new FormattedText("RETRO MANIA", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, size, null) { TextAlignment = TextAlignment.Left };
        var origin = new Point((w - text.Width) / 2, h * 0.06);
        // A soft neon glow: the text drawn several times, offset and faint, then crisp on top.
        for (var r = 6; r >= 2; r -= 2)
            foreach (var (dx, dy) in new[] { (-r, 0), (r, 0), (0, -r), (0, r) })
            {
                text.SetForegroundBrush(new SolidColorBrush(Magenta, 0.10 * pulse));
                dc.DrawText(text, origin + new Point(dx, dy));
            }
        text.SetForegroundBrush(new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Colors.White, 0), new GradientStop(Cyan, 1) },
        });
        dc.DrawText(text, origin);
    }

    private static (double X, double Y, double Z) Cross((double X, double Y, double Z) a, (double X, double Y, double Z) b) =>
        (a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

    private static double Dot((double X, double Y, double Z) a, (double X, double Y, double Z) b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

    private static (double X, double Y, double Z) Normalise((double X, double Y, double Z) v)
    {
        var l = Math.Sqrt(Dot(v, v));
        return l == 0 ? v : (v.X / l, v.Y / l, v.Z / l);
    }
}
