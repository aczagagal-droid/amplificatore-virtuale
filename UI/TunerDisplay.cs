using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace AmpliVirtuale.UI;

/// <summary>Display dell'accordatore: nota grande e scala orizzontale -50..+50 cent.</summary>
public sealed class TunerDisplay : FrameworkElement
{
    string note = "—", sub = "", info = "Suona una corda";
    double cents;
    bool active;

    public void Show(string noteName, string subText, double centsValue, string infoText)
    {
        note = noteName; sub = subText; cents = Math.Clamp(centsValue, -50, 50); info = infoText; active = true;
        InvalidateVisual();
    }

    public void Clear(string message = "Suona una corda")
    {
        active = false; note = "—"; sub = ""; info = message;
        InvalidateVisual();
    }

    static Brush B(byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromRgb(r, g, b)); x.Freeze(); return x; }
    static readonly Brush Bg = B(0x0e, 0x10, 0x12), Dim = B(0x55, 0x5a, 0x60), Text = B(0xe8, 0xe8, 0xe8),
        Green = B(0x3c, 0xe0, 0x6e), Yellow = B(0xf0, 0xc0, 0x30), Red = B(0xf0, 0x4a, 0x3a);

    protected override Size MeasureOverride(Size availableSize) => new(560, 170);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        dc.DrawRoundedRectangle(Bg, new Pen(Brushes.Black, 2), new Rect(0, 0, w, h), 8, 8);

        double absC = Math.Abs(cents);
        Brush accent = !active ? Dim : absC <= 3 ? Green : absC <= 15 ? Yellow : Red;

        // Nota
        var tfBig = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        var big = new FormattedText(note, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tfBig, 54, active ? accent : Dim, dpi);
        double nx = w / 2 - big.Width / 2;
        dc.DrawText(big, new Point(nx, 2));
        if (sub.Length > 0)
        {
            var s = new FormattedText(sub, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 16, Text, dpi);
            dc.DrawText(s, new Point(nx + big.Width + 8, 36));
        }

        // Scala
        double y = 108, left = 50, right = w - 50, cx = (left + right) / 2, half = (right - left) / 2;
        dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x40, 0x3c, 0xe0, 0x6e)), null,
            new Rect(cx - half * 3 / 50, y - 16, half * 6 / 50, 32));
        var tick = new Pen(Dim, 1); tick.Freeze();
        var tickStrong = new Pen(Text, 2); tickStrong.Freeze();
        for (int c = -50; c <= 50; c += 5)
        {
            double x = cx + c / 50.0 * half;
            double len = c == 0 ? 16 : c % 25 == 0 ? 12 : c % 10 == 0 ? 8 : 4;
            dc.DrawLine(c == 0 ? tickStrong : tick, new Point(x, y - len), new Point(x, y + len));
        }
        var flat = new FormattedText("♭", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI Symbol"), 24, Dim, dpi);
        var sharp = new FormattedText("♯", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI Symbol"), 24, Dim, dpi);
        dc.DrawText(flat, new Point(18, y - flat.Height / 2));
        dc.DrawText(sharp, new Point(w - 32, y - sharp.Height / 2));

        if (active)
        {
            double x = cx + cents / 50.0 * half;
            dc.DrawRoundedRectangle(accent, null, new Rect(x - 4, y - 22, 8, 44), 3, 3);
        }

        var inf = new FormattedText(info, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 13, active ? Text : Dim, dpi);
        dc.DrawText(inf, new Point(w / 2 - inf.Width / 2, h - 26));
    }
}
