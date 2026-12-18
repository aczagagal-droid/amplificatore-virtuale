using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace AmpliVirtuale.UI;

/// <summary>
/// Manopola rotativa: trascina in verticale (Shift = regolazione fine), rotellina del mouse,
/// doppio clic per tornare al valore predefinito.
/// </summary>
public sealed class Knob : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(Knob),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault | FrameworkPropertyMetadataOptions.AffectsRender,
            null, (d, v) => ((Knob)d).Clamp((double)v)));

    public static readonly DependencyProperty MinimumProperty = DependencyProperty.Register(
        nameof(Minimum), typeof(double), typeof(Knob), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(double), typeof(Knob), new FrameworkPropertyMetadata(10.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty DefaultValueProperty = DependencyProperty.Register(
        nameof(DefaultValue), typeof(double), typeof(Knob), new PropertyMetadata(5.0));

    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
        nameof(Label), typeof(string), typeof(Knob), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FormatProperty = DependencyProperty.Register(
        nameof(Format), typeof(string), typeof(Knob), new FrameworkPropertyMetadata("0.0", FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty UnitProperty = DependencyProperty.Register(
        nameof(Unit), typeof(string), typeof(Knob), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BodyColorProperty = DependencyProperty.Register(
        nameof(BodyColor), typeof(Color), typeof(Knob), new FrameworkPropertyMetadata(Color.FromRgb(0x2a, 0x2a, 0x2a), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty PointerColorProperty = DependencyProperty.Register(
        nameof(PointerColor), typeof(Color), typeof(Knob), new FrameworkPropertyMetadata(Colors.White, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LabelBrushProperty = DependencyProperty.Register(
        nameof(LabelBrush), typeof(Brush), typeof(Knob), new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(0xe8, 0xe8, 0xe8)), FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Minimum { get => (double)GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }
    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public double DefaultValue { get => (double)GetValue(DefaultValueProperty); set => SetValue(DefaultValueProperty, value); }
    public string Label { get => (string)GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
    public string Format { get => (string)GetValue(FormatProperty); set => SetValue(FormatProperty, value); }
    public string Unit { get => (string)GetValue(UnitProperty); set => SetValue(UnitProperty, value); }
    public Color BodyColor { get => (Color)GetValue(BodyColorProperty); set => SetValue(BodyColorProperty, value); }
    public Color PointerColor { get => (Color)GetValue(PointerColorProperty); set => SetValue(PointerColorProperty, value); }
    public Brush LabelBrush { get => (Brush)GetValue(LabelBrushProperty); set => SetValue(LabelBrushProperty, value); }

    const double KnobSize = 46;
    bool dragging, hover;
    double dragStartY, dragStartValue;

    public Knob()
    {
        Cursor = Cursors.SizeNS;
        Focusable = false;
        Margin = new Thickness(4, 2, 4, 2);
    }

    double Clamp(double v) => Math.Clamp(v, Math.Min(Minimum, Maximum), Math.Max(Minimum, Maximum));

    protected override Size MeasureOverride(Size availableSize) => new(62, KnobSize + 44);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth;
        double cx = w / 2, cy = KnobSize / 2 + 6, rad = KnobSize / 2 - 4;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, ActualHeight));

        double range = Maximum - Minimum;
        double t = range == 0 ? 0 : (Value - Minimum) / range;

        // Tacche della scala 0..10
        var tickPen = new Pen(LabelBrush, 1) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        tickPen.Freeze();
        for (int i = 0; i <= 10; i++)
        {
            double a = (-135 + 27 * i) * Math.PI / 180;
            double r1 = rad + 2.5, r2 = rad + (i % 5 == 0 ? 7 : 5);
            dc.DrawLine(tickPen, new Point(cx + Math.Sin(a) * r1, cy - Math.Cos(a) * r1),
                                 new Point(cx + Math.Sin(a) * r2, cy - Math.Cos(a) * r2));
        }

        // Corpo
        var bc = BodyColor;
        var body = new RadialGradientBrush
        {
            GradientOrigin = new Point(0.35, 0.3),
            GradientStops =
            {
                new GradientStop(Lighten(bc, 0.35), 0),
                new GradientStop(bc, 0.6),
                new GradientStop(Darken(bc, 0.5), 1),
            },
        };
        body.Freeze();
        var rim = new Pen(new SolidColorBrush(Color.FromRgb(0x08, 0x08, 0x08)), 1.5);
        rim.Freeze();
        dc.DrawEllipse(body, rim, new Point(cx, cy), rad, rad);

        // Indicatore
        double ang = (-135 + 270 * t) * Math.PI / 180;
        var ptr = new Pen(new SolidColorBrush(PointerColor), 2.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        ptr.Freeze();
        dc.DrawLine(ptr, new Point(cx + Math.Sin(ang) * rad * 0.3, cy - Math.Cos(ang) * rad * 0.3),
                         new Point(cx + Math.Sin(ang) * rad * 0.88, cy - Math.Cos(ang) * rad * 0.88));

        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var tf = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        var label = new FormattedText(Label.ToUpperInvariant(), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, 10.5, LabelBrush, dpi);
        dc.DrawText(label, new Point(cx - label.Width / 2, cy + rad + 9));

        string valText = Value.ToString(Format, CultureInfo.CurrentCulture) + Unit;
        var valBrush = dragging || hover ? LabelBrush : new SolidColorBrush(Color.FromArgb(0x90, 0xb0, 0xb0, 0xb0));
        var val = new FormattedText(valText, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 10, valBrush, dpi);
        dc.DrawText(val, new Point(cx - val.Width / 2, cy + rad + 23));
    }

    static Color Lighten(Color c, double k) => Color.FromRgb((byte)(c.R + (255 - c.R) * k), (byte)(c.G + (255 - c.G) * k), (byte)(c.B + (255 - c.B) * k));
    static Color Darken(Color c, double k) => Color.FromRgb((byte)(c.R * (1 - k)), (byte)(c.G * (1 - k)), (byte)(c.B * (1 - k)));

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) { Value = DefaultValue; e.Handled = true; return; }
        dragging = true;
        dragStartY = e.GetPosition(this).Y;
        dragStartValue = Value;
        CaptureMouse();
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!dragging) return;
        double dy = dragStartY - e.GetPosition(this).Y;
        double sens = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 0.0012 : 0.006;
        Value = Clamp(dragStartValue + dy * sens * (Maximum - Minimum));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!dragging) return;
        dragging = false;
        ReleaseMouseCapture();
        InvalidateVisual();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        double step = (Maximum - Minimum) / (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 200 : 50);
        Value = Clamp(Value + Math.Sign(e.Delta) * step);
        e.Handled = true;
    }

    protected override void OnMouseEnter(MouseEventArgs e) { hover = true; InvalidateVisual(); }
    protected override void OnMouseLeave(MouseEventArgs e) { hover = false; InvalidateVisual(); }
}
