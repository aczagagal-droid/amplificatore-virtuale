using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using AmpliVirtuale.Dsp;

namespace AmpliVirtuale.UI;

/// <summary>
/// Griglia del ritmo: righe = strumenti, colonne = step.
/// Clic = colpo on/off, Shift+clic = colpo leggero, clic destro = accento.
/// </summary>
public sealed class DrumGrid : FrameworkElement
{
    const double LabelW = 104, CellW = 28, CellH = 21, Pad = 2;
    DrumPattern? pattern;
    int playStep = -1;

    public event Action? Edited;

    public DrumPattern? Pattern
    {
        get => pattern;
        set { pattern = value; InvalidateMeasure(); InvalidateVisual(); }
    }

    public void SetPlayStep(int s)
    {
        if (s == playStep) return;
        playStep = s;
        InvalidateVisual();
    }

    static Brush B(byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromRgb(r, g, b)); x.Freeze(); return x; }
    static readonly Brush Off = B(0x26, 0x2b, 0x32), OffBeat = B(0x31, 0x37, 0x40), Ghost = B(0x4f, 0x6e, 0x8e),
        Normal = B(0x3d, 0x9b, 0xff), Accent = B(0xff, 0xb3, 0x40), Label = B(0xc8, 0xcd, 0xd4), Head = B(0xff, 0xff, 0xff);

    protected override Size MeasureOverride(Size availableSize)
    {
        int steps = pattern?.Steps ?? 16;
        return new Size(LabelW + steps * CellW, DrumMachine.DisplayOrder.Length * CellH + 16);
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (pattern == null) return;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var tf = new Typeface("Segoe UI");
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));

        // numeri dei movimenti
        for (int s = 0; s < pattern.Steps; s += pattern.StepsPerBeat)
        {
            var t = new FormattedText((s / pattern.StepsPerBeat + 1).ToString(), CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight, tf, 10, Label, dpi);
            dc.DrawText(t, new Point(LabelW + s * CellW + 3, 0));
        }

        var headPen = new Pen(Head, 2); headPen.Freeze();
        for (int row = 0; row < DrumMachine.DisplayOrder.Length; row++)
        {
            var (instr, label) = DrumMachine.DisplayOrder[row];
            double y = 16 + row * CellH;
            var lt = new FormattedText(label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, 11.5, Label, dpi);
            dc.DrawText(lt, new Point(0, y + (CellH - lt.Height) / 2));
            var vel = pattern.Vel[(int)instr];
            for (int s = 0; s < pattern.Steps; s++)
            {
                float v = vel[s];
                Brush b = v <= 0 ? ((s / pattern.StepsPerBeat) % 2 == 0 ? OffBeat : Off)
                        : v < 0.5f ? Ghost : v < 0.9f ? Normal : Accent;
                var r = new Rect(LabelW + s * CellW + Pad / 2, y + Pad / 2, CellW - Pad, CellH - Pad);
                dc.DrawRoundedRectangle(b, s == playStep ? headPen : null, r, 3, 3);
            }
        }
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        if (pattern == null) return;
        var p = e.GetPosition(this);
        int col = (int)((p.X - LabelW) / CellW);
        int row = (int)((p.Y - 16) / CellH);
        if (p.X < LabelW || col < 0 || col >= pattern.Steps || row < 0 || row >= DrumMachine.DisplayOrder.Length) return;

        var vel = pattern.Vel[(int)DrumMachine.DisplayOrder[row].Instr];
        if (e.ChangedButton == MouseButton.Right) vel[col] = vel[col] >= 0.9f ? 0.75f : 1f;
        else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) vel[col] = vel[col] > 0 && vel[col] < 0.5f ? 0 : 0.35f;
        else vel[col] = vel[col] > 0 ? 0 : 0.75f;

        e.Handled = true;
        InvalidateVisual();
        Edited?.Invoke();
    }
}
