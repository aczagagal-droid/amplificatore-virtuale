namespace AmpliVirtuale.Dsp;

/// <summary>Wah: filtro passa-banda risonante (state variable TPT). Manuale o pilotato dalla dinamica (auto-wah).</summary>
public sealed class Wah
{
    double fs, ic1, ic2, env, att, rel, pos, posSmooth, k = 0.2, manual, sens, outGain = 3;
    bool auto;

    public void Setup(double fs)
    {
        this.fs = fs;
        att = DspUtil.OnePoleCoef(fs, 2);
        rel = DspUtil.OnePoleCoef(fs, 150);
        posSmooth = 1 - DspUtil.OnePoleCoef(fs, 12);
        ic1 = ic2 = env = 0;
    }

    public void Set(bool autoMode, double position, double sensitivity, double q)
    {
        auto = autoMode;
        manual = position / 10;
        sens = sensitivity / 10;
        k = 1.0 / (2 + q / 10 * 8);
        outGain = 3.0 * (1 + q / 10);
    }

    public float Process(float x)
    {
        double target;
        if (auto)
        {
            double a = Math.Abs(x);
            env = a + (a > env ? att : rel) * (env - a);
            target = Math.Clamp(manual * 0.4 + env * sens * 25, 0, 1);
        }
        else target = manual;
        pos += (target - pos) * posSmooth;

        double fc = 350 * Math.Pow(2200.0 / 350.0, pos);
        double g = Math.Tan(Math.PI * fc / fs);
        double a1 = 1 / (1 + g * (g + k)), a2 = g * a1, a3 = g * a2;
        double v3 = x - ic2;
        double v1 = a1 * ic1 + a2 * v3;
        double v2 = ic2 + a2 * ic1 + a3 * v3;
        ic1 = 2 * v1 - ic1;
        ic2 = 2 * v2 - ic2;
        return (float)(v1 * k * outGain + v2 * 0.1);
    }
}

/// <summary>Phaser a 6 stadi allpass con feedback.</summary>
public sealed class Phaser
{
    const int Stages = 6;
    readonly double[] x1 = new double[Stages], y1 = new double[Stages];
    double fs, phase, inc, depth, fb, last;

    public void Setup(double fs) { this.fs = fs; Array.Clear(x1); Array.Clear(y1); last = 0; phase = 0; }

    public void Set(double rate, double depthK, double feedback)
    {
        inc = 0.05 * Math.Pow(100, rate / 10) / fs;   // 0,05..5 Hz
        depth = depthK / 10;
        fb = feedback / 10 * 0.85;
    }

    public float Process(float x)
    {
        double lfo = 0.5 + 0.5 * Math.Sin(2 * Math.PI * phase);
        phase += inc; if (phase >= 1) phase -= 1;
        double f = 180 * Math.Pow(10, 0.15 * (1 - depth) + lfo * depth);
        double t = Math.Tan(Math.PI * Math.Min(f, fs * 0.45) / fs);
        double a = (t - 1) / (t + 1);

        double v = x + last * fb;
        for (int s = 0; s < Stages; s++)
        {
            double y = a * v + x1[s] - a * y1[s];
            x1[s] = v; y1[s] = y;
            v = y;
        }
        last = v;
        return (float)((x + v) * 0.6);
    }
}

/// <summary>Tremolo: modulazione d'ampiezza, forma da sinusoidale a quadra.</summary>
public sealed class Tremolo
{
    double fs, phase, inc, depth, shape;

    public void Setup(double fs) { this.fs = fs; phase = 0; }

    public void Set(double rate, double depthK, double shapeK)
    {
        inc = (1 + rate / 10 * 11) / fs;    // 1..12 Hz
        depth = depthK / 10;
        shape = 1 + shapeK / 10 * 12;
    }

    public void Process(ref float l, ref float r)
    {
        double s = Math.Tanh(Math.Sin(2 * Math.PI * phase) * shape) / Math.Tanh(shape);
        phase += inc; if (phase >= 1) phase -= 1;
        float g = (float)(1 - depth * (0.5 + 0.5 * s));
        l *= g; r *= g;
    }
}

