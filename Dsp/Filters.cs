namespace AmpliVirtuale.Dsp;

public static class DspUtil
{
    public static double DbToLin(double db) => Math.Pow(10.0, db / 20.0);
    public static double LinToDb(double lin) => 20.0 * Math.Log10(Math.Max(lin, 1e-12));

    /// <summary>Coefficiente di un filtro a un polo con costante di tempo in millisecondi.</summary>
    public static double OnePoleCoef(double fs, double ms) => Math.Exp(-1.0 / (fs * ms * 0.001));

    /// <summary>Lettura con interpolazione lineare da una delay line circolare.</summary>
    public static float ReadFrac(float[] buf, int writeIndex, double delay)
    {
        double pos = writeIndex - delay;
        while (pos < 0) pos += buf.Length;
        int i0 = (int)pos;
        if (i0 >= buf.Length) i0 -= buf.Length;
        double fr = pos - Math.Floor(pos);
        int i1 = i0 + 1;
        if (i1 >= buf.Length) i1 = 0;
        return (float)(buf[i0] + (buf[i1] - buf[i0]) * fr);
    }
}

/// <summary>Filtro biquad (formule RBJ), forma diretta II trasposta, stato in double.</summary>
public sealed class Biquad
{
    double b0 = 1, b1, b2, a1, a2, z1, z2;

    public void Reset() { z1 = z2 = 0; }

    void Set(double nb0, double nb1, double nb2, double a0, double na1, double na2)
    {
        b0 = nb0 / a0; b1 = nb1 / a0; b2 = nb2 / a0; a1 = na1 / a0; a2 = na2 / a0;
    }

    static (double c, double s) W(double fs, double f)
    {
        f = Math.Clamp(f, 5, fs * 0.49);
        double w = 2 * Math.PI * f / fs;
        return (Math.Cos(w), Math.Sin(w));
    }

    public Biquad LowPass(double fs, double f, double q = 0.7071)
    {
        var (c, s) = W(fs, f); double al = s / (2 * q);
        Set((1 - c) / 2, 1 - c, (1 - c) / 2, 1 + al, -2 * c, 1 - al);
        return this;
    }

    public Biquad HighPass(double fs, double f, double q = 0.7071)
    {
        var (c, s) = W(fs, f); double al = s / (2 * q);
        Set((1 + c) / 2, -(1 + c), (1 + c) / 2, 1 + al, -2 * c, 1 - al);
        return this;
    }

    public Biquad Peak(double fs, double f, double q, double db)
    {
        var (c, s) = W(fs, f); double al = s / (2 * q); double A = Math.Pow(10, db / 40);
        Set(1 + al * A, -2 * c, 1 - al * A, 1 + al / A, -2 * c, 1 - al / A);
        return this;
    }

    public Biquad LowShelf(double fs, double f, double db)
    {
        var (c, s) = W(fs, f); double A = Math.Pow(10, db / 40);
        double al = s / 2 * Math.Sqrt(2); double sq = 2 * Math.Sqrt(A) * al;
        Set(A * ((A + 1) - (A - 1) * c + sq), 2 * A * ((A - 1) - (A + 1) * c), A * ((A + 1) - (A - 1) * c - sq),
            (A + 1) + (A - 1) * c + sq, -2 * ((A - 1) + (A + 1) * c), (A + 1) + (A - 1) * c - sq);
        return this;
    }

    public Biquad HighShelf(double fs, double f, double db)
    {
        var (c, s) = W(fs, f); double A = Math.Pow(10, db / 40);
        double al = s / 2 * Math.Sqrt(2); double sq = 2 * Math.Sqrt(A) * al;
        Set(A * ((A + 1) + (A - 1) * c + sq), -2 * A * ((A - 1) + (A + 1) * c), A * ((A + 1) + (A - 1) * c - sq),
            (A + 1) - (A - 1) * c + sq, 2 * ((A - 1) - (A + 1) * c), (A + 1) - (A - 1) * c - sq);
        return this;
    }

    public double Process(double x)
    {
        double y = b0 * x + z1;
        z1 = b1 * x - a1 * y + z2;
        z2 = b2 * x - a2 * y;
        return y;
    }
}

/// <summary>Passa-alto del primo ordine.</summary>
public sealed class OnePoleHp
{
    double a, xp, yp;
    public void Set(double fs, double f) { double rc = 1 / (2 * Math.PI * f); a = rc / (rc + 1 / fs); }
    public void Reset() { xp = yp = 0; }
    public double Process(double x) { double y = a * (yp + x - xp); xp = x; yp = y; return y; }
}

/// <summary>Oversampling 4x con filtri anti-aliasing Butterworth del sesto ordine, per le distorsioni.</summary>
public sealed class Oversampler4x
{
    public const int Factor = 4;
    static readonly double[] Qs = { 0.5176381928, 0.7071067812, 1.9318516526 };
    readonly Biquad[] up = { new(), new(), new() };
    readonly Biquad[] down = { new(), new(), new() };

    public void Setup(double fs)
    {
        double osFs = fs * Factor;
        double fc = Math.Min(20000, fs * 0.45);
        for (int i = 0; i < 3; i++) { up[i].LowPass(osFs, fc, Qs[i]); down[i].LowPass(osFs, fc, Qs[i]); }
        Reset();
    }

    public void Reset() { foreach (var b in up) b.Reset(); foreach (var b in down) b.Reset(); }

    public double Process(double x, Func<double, double> f)
    {
        double y = 0;
        for (int k = 0; k < Factor; k++)
        {
            double u = k == 0 ? x * Factor : 0.0;
            u = up[2].Process(up[1].Process(up[0].Process(u)));
            double v = f(u);
            v = down[2].Process(down[1].Process(down[0].Process(v)));
            if (k == Factor - 1) y = v;
        }
        return y;
    }
}
