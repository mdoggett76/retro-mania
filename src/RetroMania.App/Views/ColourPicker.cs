using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace RetroMania.App.Views;

/// <summary>
/// A button showing a colour, which opens a small picker: a square for how strong and how bright, a strip
/// for the hue, and a row of ready-made colours. Drawn in the app's own style so it follows the theme.
/// </summary>
public sealed class ColourPicker : Decorator
{
    public static readonly StyledProperty<Color> ColourProperty =
        AvaloniaProperty.Register<ColourPicker, Color>(nameof(Colour), Colors.Black, defaultBindingMode: BindingMode.TwoWay);

    private static readonly string[] Presets =
    [
        "#0B0B14", "#06131A", "#140C0A", "#101418", "#1B1030", "#0F1A12", "#F4F4FA", "#C9C9E3",
        "#FF2E9A", "#22E5FF", "#2DD4BF", "#FBBF24", "#FF7A2F", "#B388FF", "#7CFF6B", "#FF5C5C",
    ];

    private readonly Border _swatch;
    private readonly Spectrum _spectrum = new() { Width = 232, Height = 150 };
    private readonly HueStrip _hueStrip = new() { Width = 232, Height = 18 };
    private bool _syncing;

    public ColourPicker()
    {
        _swatch = new Border { Width = 58, Height = 24, CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(1) };
        _swatch.Bind(Border.BorderBrushProperty, _swatch.GetResourceObservable("OutlineBrush"));

        var presets = new UniformGrid { Columns = 8, Margin = new Thickness(0, 4, 0, 0) };
        foreach (var hex in Presets)
        {
            var colour = Color.Parse(hex);
            var preset = new Button
            {
                Width = 26,
                Height = 22,
                Margin = new Thickness(0, 0, 3, 3),
                Padding = default,
                CornerRadius = new CornerRadius(4),
                Background = new SolidColorBrush(colour),
                BorderThickness = new Thickness(1),
            };
            preset.Bind(Button.BorderBrushProperty, preset.GetResourceObservable("ChipBorderBrush"));
            AutomationProperties.SetName(preset, $"Colour {hex}");
            preset.Click += (_, _) => Colour = colour;
            presets.Children.Add(preset);
        }

        var panel = new StackPanel { Spacing = 10, Children = { _spectrum, _hueStrip, presets } };
        var flyout = new Flyout { Content = panel, Placement = PlacementMode.BottomEdgeAlignedRight };
        flyout.FlyoutPresenterClasses.Add("colour");
        var button = new Button
        {
            Content = _swatch,
            Padding = new Thickness(4),
            Background = Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Left,
            Flyout = flyout,
        };
        button.Bind(AutomationProperties.NameProperty, this.GetObservable(AutomationProperties.NameProperty));
        Child = button;

        _spectrum.Picked += FromPicker;
        _hueStrip.Picked += () =>
        {
            _spectrum.Hue = _hueStrip.Hue;
            _spectrum.InvalidateVisual();
            FromPicker();
        };
        Show(Colour);
    }

    public Color Colour
    {
        get => GetValue(ColourProperty);
        set => SetValue(ColourProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ColourProperty && !_syncing)
            Show(Colour);
    }

    /// <summary>Puts a colour set from outside onto the swatch and the picker.</summary>
    private void Show(Color colour)
    {
        _swatch.Background = new SolidColorBrush(Color.FromRgb(colour.R, colour.G, colour.B));
        var hsv = colour.ToHsv();
        // A grey has no hue of its own: keep the one the strip is on, so the square doesn't jump to red.
        if (hsv.S > 0.001 && hsv.V > 0.001)
        {
            _hueStrip.Hue = hsv.H;
            _spectrum.Hue = hsv.H;
        }
        _spectrum.Saturation = hsv.S;
        _spectrum.Brightness = hsv.V;
        _spectrum.InvalidateVisual();
        _hueStrip.InvalidateVisual();
    }

    private void FromPicker()
    {
        var colour = new HsvColor(1, _spectrum.Hue, _spectrum.Saturation, _spectrum.Brightness).ToRgb();
        _swatch.Background = new SolidColorBrush(colour);
        _syncing = true;
        Colour = colour;
        _syncing = false;
    }

    /// <summary>Follows the pointer while it is held down, reporting where it is as fractions of the control.</summary>
    private abstract class DragSurface : Control
    {
        public event Action? Picked;

        protected DragSurface()
        {
            Cursor = new Cursor(StandardCursorType.Cross);
        }

        protected abstract void Move(double x, double y);

        private void Track(PointerEventArgs e)
        {
            var p = e.GetPosition(this);
            Move(Math.Clamp(p.X / Math.Max(1, Bounds.Width), 0, 1), Math.Clamp(p.Y / Math.Max(1, Bounds.Height), 0, 1));
            InvalidateVisual();
            Picked?.Invoke();
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            e.Pointer.Capture(this);
            Track(e);
            e.Handled = true;
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            if (ReferenceEquals(e.Pointer.Captured, this))
                Track(e);
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            e.Pointer.Capture(null);
        }

        protected static void Marker(DrawingContext context, Point at)
        {
            context.DrawEllipse(null, new Pen(Brushes.Black, 3), at, 6, 6);
            context.DrawEllipse(null, new Pen(Brushes.White, 1.5), at, 6, 6);
        }
    }

    /// <summary>One hue, from pale (left) to strong (right) and bright (top) to dark (bottom).</summary>
    private sealed class Spectrum : DragSurface
    {
        public double Hue { get; set; }
        public double Saturation { get; set; }
        public double Brightness { get; set; }

        protected override void Move(double x, double y) => (Saturation, Brightness) = (x, 1 - y);

        public override void Render(DrawingContext context)
        {
            var r = new Rect(Bounds.Size);
            var across = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Colors.White, 0), new GradientStop(new HsvColor(1, Hue, 1, 1).ToRgb(), 1) },
            };
            var down = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Color.FromArgb(0, 0, 0, 0), 0), new GradientStop(Colors.Black, 1) },
            };
            context.DrawRectangle(across, null, r, 6, 6);
            context.DrawRectangle(down, null, r, 6, 6);
            Marker(context, new Point(Saturation * r.Width, (1 - Brightness) * r.Height));
        }
    }

    /// <summary>Every hue in a row.</summary>
    private sealed class HueStrip : DragSurface
    {
        public double Hue { get; set; }

        protected override void Move(double x, double y) => Hue = Math.Min(359.9, x * 360);

        public override void Render(DrawingContext context)
        {
            var r = new Rect(Bounds.Size);
            var hues = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
            };
            for (var i = 0; i <= 6; i++)
                hues.GradientStops.Add(new GradientStop(new HsvColor(1, i * 60 % 360, 1, 1).ToRgb(), i / 6.0));
            context.DrawRectangle(hues, null, r, 6, 6);
            Marker(context, new Point(Hue / 360 * r.Width, r.Height / 2));
        }
    }
}
