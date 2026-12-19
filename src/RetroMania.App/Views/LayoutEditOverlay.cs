using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using RetroMania.Core.Themes;

namespace RetroMania.App.Views;

/// <summary>One movable part in the theme editor: a pane of the main window, or a part of Big Screen.</summary>
public sealed class EditBox
{
    public required string Key { get; init; }
    public required string Name { get; init; }

    /// <summary>Where the part sits, in grid cells.</summary>
    public Rect Cells { get; init; }

    /// <summary>The smallest the part may be, in cells.</summary>
    public Size Min { get; init; }

    /// <summary>True when the part lies over another where that isn't allowed.</summary>
    public bool Problem { get; init; }
}

/// <summary>
/// The theme editor's frames, laid over the real panes. Each part has a frame and a name tag; the selected
/// one has handles. Dragging inside a frame moves the part, dragging its edge or a handle resizes it, both
/// snapping to half cells of the layout grid. The overlay takes every click, so the panes underneath stay still.
/// </summary>
public sealed class LayoutEditOverlay : Control
{
    [Flags]
    private enum Side
    {
        None = 0,
        Left = 1,
        Top = 2,
        Right = 4,
        Bottom = 8,
        Move = 16,
    }

    private static readonly IBrush Scrim = new SolidColorBrush(Color.FromArgb(0xB8, 0, 0, 0)).ToImmutable();
    private static readonly IPen Shadow = new Pen(new SolidColorBrush(Color.FromArgb(0x90, 0, 0, 0)), 4).ToImmutable();
    private static readonly IPen Frame = new Pen(new SolidColorBrush(Color.FromArgb(0xC0, 255, 255, 255)), 1.5, new DashStyle([4, 3], 0)).ToImmutable();
    private static readonly Color Pick = Color.FromRgb(0xFF, 0xD2, 0x3F);
    private static readonly IBrush PickBrush = new SolidColorBrush(Pick).ToImmutable();
    private static readonly IPen PickPen = new Pen(PickBrush, 2.5).ToImmutable();
    private static readonly IPen HandlePen = new Pen(Brushes.Black, 1).ToImmutable();
    private static readonly IBrush ProblemFill = new SolidColorBrush(Color.FromArgb(0x48, 0xFF, 0x4A, 0x4A)).ToImmutable();
    private static readonly IPen ProblemPen = new Pen(new SolidColorBrush(Color.FromRgb(0xFF, 0x5A, 0x5A)), 2.5).ToImmutable();
    private static readonly IPen GridPen = new Pen(new SolidColorBrush(Color.FromArgb(0x24, 255, 255, 255)), 1).ToImmutable();
    private static readonly Typeface Face = new("Segoe UI", FontStyle.Normal, FontWeight.SemiBold);

    private IReadOnlyList<EditBox> _boxes = [];
    private Side _drag = Side.None;
    private Point _dragFrom;
    private Rect _dragStart;
    private Rect _dragNow;
    private EditBox? _dragBox;
    private bool _dragChanged;

    public LayoutEditOverlay()
    {
        ClipToBounds = true;
        Focusable = true;
    }

    /// <summary>How much bigger to draw the name tags and handles, for a canvas that is shown scaled down.</summary>
    public double Zoom { get; set; } = 1;

    /// <summary>What to say in the middle of a canvas with nothing on it.</summary>
    public string EmptyText { get; set; } = "";

    /// <summary>The key of the selected part, or null.</summary>
    public string? Selected { get; private set; }

    /// <summary>The selection changed by a click on the canvas.</summary>
    public event Action<string?>? SelectionChanged;

    /// <summary>A drag has begun on this part.</summary>
    public event Action<string>? DragStarted;

    /// <summary>The part being dragged has moved to these cells.</summary>
    public event Action<string, Rect>? Dragged;

    /// <summary>The drag has ended; the flag says whether the part ended up anywhere new.</summary>
    public event Action<string, bool>? DragEnded;

    public void Show(IReadOnlyList<EditBox> boxes, string? selected)
    {
        _boxes = boxes;
        _note = "";
        Selected = selected;
        InvalidateVisual();
    }

    /// <summary>Shows no frames, only these words: this canvas is not the one being edited just now.</summary>
    public void ShowNote(string note)
    {
        _boxes = [];
        _note = note;
        Selected = null;
        InvalidateVisual();
    }

    private string _note = "";

    private double CellW => Bounds.Width / PaneRect.Columns;
    private double CellH => Bounds.Height / PaneRect.Rows;

    private Rect Pixels(Rect cells) => new(
        Math.Round(cells.X * CellW), Math.Round(cells.Y * CellH),
        Math.Round(cells.Right * CellW) - Math.Round(cells.X * CellW), Math.Round(cells.Bottom * CellH) - Math.Round(cells.Y * CellH));

    private Rect CellsOf(EditBox box) => _drag != Side.None && _dragBox?.Key == box.Key ? _dragNow : box.Cells;

    public override void Render(DrawingContext context)
    {
        // A see-through fill, so the whole canvas takes clicks.
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (_drag != Side.None)
        {
            for (var x = 1; x < PaneRect.Columns; x++)
                context.DrawLine(GridPen, new Point(Math.Round(x * CellW) + 0.5, 0), new Point(Math.Round(x * CellW) + 0.5, Bounds.Height));
            for (var y = 1; y < PaneRect.Rows; y++)
                context.DrawLine(GridPen, new Point(0, Math.Round(y * CellH) + 0.5), new Point(Bounds.Width, Math.Round(y * CellH) + 0.5));
        }
        var say = _note.Length > 0 ? _note : EmptyText;
        if (_boxes.Count == 0 && say.Length > 0)
        {
            var words = new FormattedText(say, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Face, 16 * Zoom, Brushes.White)
            {
                MaxTextWidth = Math.Max(100, Bounds.Width - 80),
                TextAlignment = TextAlignment.Center,
            };
            var box = new Rect((Bounds.Width - words.Width) / 2 - 18, (Bounds.Height - words.Height) / 2 - 12, words.Width + 36, words.Height + 24);
            context.DrawRectangle(Scrim, Frame, box, 10, 10);
            context.DrawText(words, new Point((Bounds.Width - words.MaxTextWidth) / 2, box.Y + 12));
        }
        // The selected part is drawn last, so its frame is never hidden by a neighbour's.
        foreach (var box in _boxes.OrderBy(b => b.Key == Selected))
        {
            var selected = box.Key == Selected;
            var r = Pixels(CellsOf(box)).Deflate(selected ? 2 : 1.5);
            if (r.Width <= 0 || r.Height <= 0)
                continue;
            if (box.Problem)
                context.FillRectangle(ProblemFill, r);
            context.DrawRectangle(null, Shadow, r);
            context.DrawRectangle(null, box.Problem ? ProblemPen : selected ? PickPen : Frame, r);

            var label = selected && _drag != Side.None
                ? string.Create(CultureInfo.InvariantCulture, $"{box.Name}  {CellsOf(box).Width:0.#} × {CellsOf(box).Height:0.#}")
                : box.Name;
            var text = new FormattedText(label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Face, 12 * Zoom, selected ? Brushes.Black : Brushes.White);
            var tag = new Rect(r.X + 6, r.Y + 6, text.Width + 14, text.Height + 6);
            context.DrawRectangle(selected ? PickBrush : Scrim, null, tag, 5, 5);
            context.DrawText(text, new Point(tag.X + 7, tag.Y + 3));

            if (!selected)
                continue;
            foreach (var p in Handles(r))
                context.DrawRectangle(PickBrush, HandlePen, new Rect(p.X - 4.5 * Zoom, p.Y - 4.5 * Zoom, 9 * Zoom, 9 * Zoom));
        }
    }

    private static IEnumerable<Point> Handles(Rect r)
    {
        var (cx, cy) = (r.X + r.Width / 2, r.Y + r.Height / 2);
        return
        [
            r.TopLeft, new Point(cx, r.Y), r.TopRight, new Point(r.Right, cy),
            r.BottomRight, new Point(cx, r.Bottom), r.BottomLeft, new Point(r.X, cy),
        ];
    }

    /// <summary>What a press at this point would take hold of: an edge of the selected part, or the body of the part under it.</summary>
    private (EditBox? Box, Side Side) Hit(Point at)
    {
        var grip = 7 * Zoom;
        if (_boxes.FirstOrDefault(b => b.Key == Selected) is { } selected)
        {
            var r = Pixels(selected.Cells);
            if (r.Inflate(grip).Contains(at))
            {
                var side = Side.None;
                if (Math.Abs(at.X - r.X) <= grip)
                    side |= Side.Left;
                else if (Math.Abs(at.X - r.Right) <= grip)
                    side |= Side.Right;
                if (Math.Abs(at.Y - r.Y) <= grip)
                    side |= Side.Top;
                else if (Math.Abs(at.Y - r.Bottom) <= grip)
                    side |= Side.Bottom;
                if (side != Side.None)
                    return (selected, side);
            }
        }
        // Later parts are drawn over earlier ones, and the selected one over all.
        var under = _boxes.OrderBy(b => b.Key == Selected).LastOrDefault(b => Pixels(b.Cells).Contains(at));
        return (under, under is null ? Side.None : Side.Move);
    }

    private static StandardCursorType CursorFor(Side side) => side switch
    {
        Side.Left or Side.Right => StandardCursorType.SizeWestEast,
        Side.Top or Side.Bottom => StandardCursorType.SizeNorthSouth,
        Side.Left | Side.Top or Side.Right | Side.Bottom => StandardCursorType.TopLeftCorner,
        Side.Right | Side.Top or Side.Left | Side.Bottom => StandardCursorType.TopRightCorner,
        Side.Move => StandardCursorType.SizeAll,
        _ => StandardCursorType.Arrow,
    };

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        e.Handled = true;
        Focus();
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        var at = e.GetPosition(this);
        var (box, side) = Hit(at);
        if (box?.Key != Selected)
        {
            Selected = box?.Key;
            SelectionChanged?.Invoke(Selected);
            InvalidateVisual();
        }
        if (box is null)
            return;
        _drag = side;
        _dragBox = box;
        _dragFrom = at;
        _dragStart = _dragNow = box.Cells;
        _dragChanged = false;
        e.Pointer.Capture(this);
        DragStarted?.Invoke(box.Key);
        // The boxes may have been replaced as the drag began (a docked layout becomes a free one).
        _dragBox = _boxes.FirstOrDefault(b => b.Key == box.Key) ?? box;
        _dragStart = _dragNow = _dragBox.Cells;
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var at = e.GetPosition(this);
        if (_drag == Side.None || _dragBox is null)
        {
            Cursor = new Cursor(CursorFor(Hit(at).Side));
            return;
        }
        static double Half(double v) => Math.Round(v * 2) / 2;
        var dx = (at.X - _dragFrom.X) / CellW;
        var dy = (at.Y - _dragFrom.Y) / CellH;
        var s = _dragStart;
        var min = _dragBox.Min;
        double x = s.X, y = s.Y, right = s.Right, bottom = s.Bottom;
        if (_drag == Side.Move)
        {
            x = Math.Clamp(Half(s.X + dx), 0, PaneRect.Columns - s.Width);
            y = Math.Clamp(Half(s.Y + dy), 0, PaneRect.Rows - s.Height);
            (right, bottom) = (x + s.Width, y + s.Height);
        }
        else
        {
            if (_drag.HasFlag(Side.Left))
                x = Math.Clamp(Half(s.X + dx), 0, s.Right - min.Width);
            if (_drag.HasFlag(Side.Right))
                right = Math.Clamp(Half(s.Right + dx), s.X + min.Width, PaneRect.Columns);
            if (_drag.HasFlag(Side.Top))
                y = Math.Clamp(Half(s.Y + dy), 0, s.Bottom - min.Height);
            if (_drag.HasFlag(Side.Bottom))
                bottom = Math.Clamp(Half(s.Bottom + dy), s.Y + min.Height, PaneRect.Rows);
        }
        var now = new Rect(x, y, right - x, bottom - y);
        if (now == _dragNow)
            return;
        _dragNow = now;
        _dragChanged = now != _dragStart;
        Dragged?.Invoke(_dragBox.Key, now);
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        EndDrag(e.Pointer);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        EndDrag(null);
    }

    private void EndDrag(IPointer? pointer)
    {
        if (_drag == Side.None || _dragBox is null)
            return;
        var key = _dragBox.Key;
        _drag = Side.None;
        _dragBox = null;
        pointer?.Capture(null);
        DragEnded?.Invoke(key, _dragChanged);
        InvalidateVisual();
    }
}
