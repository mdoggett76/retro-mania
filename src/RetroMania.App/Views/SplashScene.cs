using System;
using System.Collections.Generic;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace RetroMania.App.Views;

/// <summary>
/// The animated splash: a small software 3D renderer drawing a chequered plain rushing past under a
/// bright sky, bushes on the horizon and a spinning, lit cube, with the Retro Mania name on top.
/// Everything is projected by hand and drawn with Avalonia's own drawing calls, once per frame.
/// </summary>
public sealed class SplashScene : Control
{
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly List<(double X, double Size, double Height, bool Dark, bool Frond)> _bushes = [];
    private bool _running;

    /// <summary>Draws the scene as it is at this many seconds, in place of the clock: for saving frames.</summary>
    public double? FixedTime { get; set; }

    /// <summary>False leaves the logo off, for the still pictures that stand in for a missing cover.</summary>
    public bool ShowTitle { get; set; } = true;

    /// <summary>
    /// Draws stills of the scene (sky, land and cube, no logo) into a folder at several moments. Six are kept in
    /// Assets/Placeholders as wide1 to wide6, and their middles as tall1 to tall6, for games with no cover.
    /// </summary>
    public static void SaveStills(string folder)
    {
        System.IO.Directory.CreateDirectory(folder);
        foreach (var (name, width, height) in new[] { ("wide", 780, 504) })
        {
            for (var i = 0; i < 12; i++)
            {
                var scene = new SplashScene { ShowTitle = false, FixedTime = 1 + i * 0.7 };
                scene.Measure(new Size(width, height));
                scene.Arrange(new Rect(0, 0, width, height));
                using var target = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(width, height));
                target.Render(scene);
                using var file = System.IO.File.Create(System.IO.Path.Combine(folder, $"{name}{i:00}.png"));
                target.Save(file, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
            }
        }
    }

    private static readonly Color SkyTop = Color.Parse("#02D2D4");
    private static readonly Color SkyMid = Color.Parse("#B1D2D9");
    private static readonly Color SkyLow = Color.Parse("#F9D2D5");
    private static readonly Color LandLight = Color.Parse("#F3D1B3");
    private static readonly Color LandDark = Color.Parse("#C9A687");
    private static readonly Color BushLight = Color.Parse("#95BE98");
    private static readonly Color BushDark = Color.Parse("#5E9C74");
    private const double Floor = -1.2;
    private static readonly Color Magenta = Color.Parse("#FF3EA5");
    private static readonly Color Cyan = Color.Parse("#22E4F2");
    private static readonly Color Purple = Color.Parse("#8A5CFF");

    /// <summary>The pictures on the cube: the four sides in order round it, then the top, then the bottom. A missing one leaves a plain face.</summary>
    private readonly Bitmap?[] _faces = new Bitmap?[6];

    private readonly Bitmap? _logo;

    public SplashScene()
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri("avares://RetroMania/Assets/logo.png"));
            _logo = new Bitmap(stream);
        }
        catch (Exception)
        {
            _logo = null;
        }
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
        // Clumps of bushes along the horizon, with gaps between: the same every time.
        var rng = new Random(7);
        for (var clump = 0; clump < 13; clump++)
        {
            var middle = (clump + rng.NextDouble() * 0.7) / 13;
            var parts = 5 + rng.Next(6);
            for (var i = 0; i < parts; i++)
                _bushes.Add((middle + (rng.NextDouble() - 0.5) * 0.06, 0.5 + rng.NextDouble() * 0.7, 0.6 + rng.NextDouble() * 0.8, rng.Next(3) == 0, rng.Next(5) == 0));
        }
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

        // Sky: clear blue-green overhead, paling to a pink haze at the horizon.
        dc.FillRectangle(new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(SkyTop, 0), new GradientStop(SkyTop, 0.3), new GradientStop(SkyMid, 0.78), new GradientStop(SkyLow, 1) },
        }, new Rect(0, 0, w, horizon + 1));

        // Projection: camera at the origin looking down +z, y up.
        Point Project(double x, double y, double z) => new(cx + focal * x / z, horizon - focal * (y - 0.0) / z);

        DrawLand(dc, t, w, h, horizon, Project);
        DrawBushes(dc, w, h, horizon);

        // The cube's shadow on the land.
        var shadow = Project(0, Floor, 6.4);
        dc.DrawEllipse(new SolidColorBrush(Color.Parse("#5A3A22"), 0.35), null, shadow, focal * 0.9 / 6.4, focal * 0.9 / 6.4 * 0.22);

        DrawCube(dc, t, Project, _faces);
        if (ShowTitle)
            DrawTitle(dc, w, h);
    }

    /// <summary>
    /// The land: a chequered plain of pale and darker sand running to the horizon, rushing towards the viewer.
    /// Far away the squares melt into haze.
    /// </summary>
    private static void DrawLand(DrawingContext dc, double t, double w, double h, double horizon, Func<double, double, double, Point> project)
    {
        dc.FillRectangle(new SolidColorBrush(LandLight), new Rect(0, horizon, w, h - horizon));

        const double deep = 1.6;   // a square's depth
        const double wide = 2.4;   // and its width
        const double near = 0.9, far = 70;
        // The pattern repeats every two squares, so rolling by that much looks endless.
        var roll = t * 14 % (deep * 2);
        var dark = new StreamGeometry();
        using (var g = dark.Open())
        {
            for (var row = 0; row * deep - roll < far; row++)
            {
                double z0 = Math.Max(near, row * deep - roll), z1 = (row + 1) * deep - roll;
                if (z1 <= near)
                    continue;
                // How far to the side the screen reaches at the far edge of this row.
                var reach = (int)Math.Ceiling(w / 2 * z1 / (w * 0.9) / wide) + 1;
                for (var column = -reach; column < reach; column++)
                {
                    if (((column + row) & 1) != 0)
                        continue;
                    double x0 = column * wide, x1 = x0 + wide;
                    g.BeginFigure(project(x0, Floor, z1), true);
                    g.LineTo(project(x1, Floor, z1));
                    g.LineTo(project(x1, Floor, z0));
                    g.LineTo(project(x0, Floor, z0));
                    g.EndFigure(true);
                }
            }
        }
        using (dc.PushClip(new Rect(0, horizon, w, h - horizon)))
            dc.DrawGeometry(new SolidColorBrush(LandDark), null, dark);

        // Haze: the far squares fade into one colour before they get too small to draw cleanly.
        var haze = Color.Parse("#E6C4A6");
        dc.FillRectangle(new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(haze, 0), new GradientStop(Color.FromArgb(200, haze.R, haze.G, haze.B), 0.35), new GradientStop(Color.FromArgb(0, haze.R, haze.G, haze.B), 1) },
        }, new Rect(0, horizon, w, (h - horizon) * 0.2));
    }

    /// <summary>The bushes along the horizon. They stand still: they are too far away to seem to move.</summary>
    private void DrawBushes(DrawingContext dc, double w, double h, double horizon)
    {
        var unit = h * 0.022;
        var light = new SolidColorBrush(BushLight);
        var darker = new SolidColorBrush(BushDark);
        // A thin line of far-off green right along the horizon, then the clumps standing on it.
        dc.FillRectangle(new SolidColorBrush(BushLight, 0.7), new Rect(0, horizon - unit * 0.35, w, unit * 0.5));
        foreach (var (x, size, height, isDark, frond) in _bushes)
        {
            var at = new Point(x * w, horizon);
            if (frond)
            {
                // A taller, spiky plant: a few curved blades.
                var pen = new Pen(darker, Math.Max(1.2, unit * 0.14), lineCap: PenLineCap.Round);
                for (var blade = -2; blade <= 2; blade++)
                {
                    var tip = new Point(at.X + blade * unit * 0.55 * size, at.Y - unit * (2.1 - Math.Abs(blade) * 0.45) * height);
                    var geo = new StreamGeometry();
                    using (var g = geo.Open())
                    {
                        g.BeginFigure(at, false);
                        g.QuadraticBezierTo(new Point(at.X + blade * unit * 0.15, tip.Y), tip);
                        g.EndFigure(false);
                    }
                    dc.DrawGeometry(null, pen, geo);
                }
            }
            using (dc.PushClip(new Rect(0, 0, w, horizon + 1)))
                dc.DrawEllipse(isDark ? darker : light, null, at, unit * 1.1 * size, unit * 0.75 * height);
        }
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
        // It spins round and tumbles over at different speeds, so every face comes into view in turn.
        double ay = t * 0.9, ax = -0.5 + t * 0.6;
        var centre = (X: 0.0, Y: 0.4 + Math.Sin(t * 1.6) * 0.06, Z: 6.4);
        const double s = 0.63;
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
            GradientStops = { new GradientStop(Color.FromArgb(90, 255, 255, 255), 0), new GradientStop(Color.FromArgb(0, 255, 255, 255), 1) },
        }, null, mid, 175, 175);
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

    /// <summary>The Retro Mania logo: pixel art, so it is enlarged a whole number of times and kept sharp-edged.</summary>
    private void DrawTitle(DrawingContext dc, double w, double h)
    {
        if (_logo is null)
            return;
        var scale = Math.Max(1, Math.Round(w * 0.66 / _logo.Size.Width));
        double width = _logo.Size.Width * scale, height = _logo.Size.Height * scale;
        using (dc.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
            dc.DrawImage(_logo, new Rect(Math.Round((w - width) / 2), Math.Round(h * 0.035), width, height));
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
