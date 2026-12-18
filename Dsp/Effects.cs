namespace AmpliVirtuale.Dsp;

public sealed class NoiseGate
{
    double env, gain = 1, envRel, attCoef, relCoef, thrOpen, thrClose;
    int hold, holdSamples;

    public void Setup(double fs)
    {
        envRel = DspUtil.OnePoleCoef(fs, 20);
        attCoef = 1 - DspUtil.OnePoleCoef(fs, 1);
        relCoef = 1 - DspUtil.OnePoleCoef(fs, 60);
        holdSamples = (int)(fs * 0.05);
        env = 0; gain = 1; hold = 0;
    }

    /// <param name="knob">0..10 → soglia da -85 a -30 dB</param>
    public void Set(double knob)
    {
        thrOpen = DspUtil.DbToLin(-85 + knob * 5.5);
        thrClose = thrOpen * 0.5;
    }

    public float Process(float x)
    {
        double a = Math.Abs(x);
        env = a > env ? a : env * envRel;
        if (env > thrOpen) hold = holdSamples;
        else if (env < thrClose && hold > 0) hold--;
        double target = hold > 0 ? 1 : 0;
        gain += (target - gain) * (target > gain ? attCoef : relCoef);
        return (float)(x * gain);
    }
}

public sealed class Compressor
{
    double env, att, rel, thrDb, ratio, makeupDb;

    public void Setup(double fs) { att = DspUtil.OnePoleCoef(fs, 5); rel = DspUtil.OnePoleCoef(fs, 150); env = 0; }

    public void Set(double sustain, double level)
    {
        thrDb = -12 - sustain * 3;
        ratio = 3 + sustain * 0.5;
        makeupDb = -thrDb * (1 - 1 / ratio) * 0.5 + (level - 5) * 2.4;
    }

    public float Process(float x)
    {
        double a = Math.Abs(x);
        env = a + (a > env ? att : rel) * (env - a);
        double envDb = DspUtil.LinToDb(env);
        double gr = envDb > thrDb ? (thrDb - envDb) * (1 - 1 / ratio) : 0;
        return (float)(x * DspUtil.DbToLin(gr + makeupDb));
    }
}

/// <summary>Overdrive in stile "pedale verde": spinta sulle medie e clipping morbido.</summary>
public sealed class Overdrive
{
    readonly OnePoleHp hp = new();
    readonly Biquad tone = new();
    readonly Biquad lowCut = new();
    readonly Oversampler4x os = new();
    static readonly Func<double, double> Clip = v => v >= 0 ? Math.Tanh(v) : 0.85 * Math.Tanh(v / 0.85);
    double fs, drive, level;

    public void Setup(double fs) { this.fs = fs; os.Setup(fs); hp.Reset(); tone.Reset(); lowCut.Reset(); }

    public void Set(double gain, double toneKnob, double levelKnob)
    {
        double g = gain / 10;
        drive = 1 + 150 * g * g;
        hp.Set(fs, 720);
        lowCut.HighPass(fs, 40);
        tone.LowPass(fs, 700 * Math.Pow(10, toneKnob / 10), 0.6);
        level = DspUtil.DbToLin(-24 + levelKnob * 3);
    }

    public float Process(float x)
    {
        double h = hp.Process(x);
        double c = os.Process(h * drive, Clip);
        double y = x * 0.5 + c * 0.45;
        y = tone.Process(lowCut.Process(y));
        return (float)(y * level);
    }
}

public sealed class Chorus
{
    float[] buf = new float[4];
    int w;
    double fs, phase, inc, depthS, baseS, mix;

    public void Setup(double fs)
    {
        this.fs = fs;
        buf = new float[(int)(fs * 0.05) + 8];
        w = 0; phase = 0;
    }

    public void Set(double rate, double depth, double mixKnob)
    {
        double hz = 0.1 * Math.Pow(50, rate / 10);
        inc = hz / fs;
        depthS = depth / 10 * 0.004 * fs;
        baseS = 0.007 * fs;
        mix = mixKnob / 10;
    }

    public void Process(ref float l, ref float r)
    {
        float x = (l + r) * 0.5f;
        buf[w] = x;
        double ph = 2 * Math.PI * phase;
        float wl = DspUtil.ReadFrac(buf, w, baseS + depthS * 0.5 * (1 + Math.Sin(ph)));
        float wr = DspUtil.ReadFrac(buf, w, baseS + depthS * 0.5 * (1 + Math.Cos(ph)));
        if (++w >= buf.Length) w = 0;
        phase += inc; if (phase >= 1) phase -= 1;
        float dry = (float)(1 - 0.4 * mix), wet = (float)(0.7 * mix);
        l = l * dry + wl * wet;
        r = r * dry + wr * wet;
    }
}

public sealed class Delay
{
    float[] buf = new float[4];
    int w;
    double fs, timeS, targetS, feedback, mix, smooth;
    readonly Biquad lp = new(), hp = new();
    float denorm = 1e-18f;

    public void Setup(double fs)
    {
        this.fs = fs;
        buf = new float[(int)(fs * 2.1)];
        w = 0; timeS = -1;
        smooth = 1 - DspUtil.OnePoleCoef(fs, 60);
        lp.LowPass(fs, 4500, 0.6); hp.HighPass(fs, 100);
        lp.Reset(); hp.Reset();
    }

    public void Set(double timeMs, double fbKnob, double mixKnob)
    {
        targetS = Math.Clamp(timeMs, 20, 2000) * 0.001 * fs;
        if (timeS < 0) timeS = targetS;
        feedback = fbKnob / 10 * 0.92;
        mix = mixKnob / 10;
    }

    public void Process(ref float l, ref float r)
    {
        timeS += (targetS - timeS) * smooth;
        float d = DspUtil.ReadFrac(buf, w, timeS);
        double fb = hp.Process(lp.Process(d));
        denorm = -denorm;
        buf[w] = (float)((l + r) * 0.5 + fb * feedback) + denorm;
        if (++w >= buf.Length) w = 0;
        float wet = (float)(d * mix);
        l += wet; r += wet;
    }
}

/// <summary>Riverbero algoritmico (schema Freeverb: 8 comb + 4 allpass per canale).</summary>
public sealed class Reverb
{
    sealed class Comb
    {
        readonly float[] buf; int i; float store;
        public float Feedback, Damp1, Damp2;
        public Comb(int size) { buf = new float[Math.Max(size, 1)]; }
        public float Process(float x)
        {
            float o = buf[i];
            store = o * Damp2 + store * Damp1;
            buf[i] = x + store * Feedback;
            if (++i >= buf.Length) i = 0;
            return o;
        }
    }

    sealed class Allpass
    {
        readonly float[] buf; int i;
        public Allpass(int size) { buf = new float[Math.Max(size, 1)]; }
        public float Process(float x)
        {
            float b = buf[i];
            buf[i] = x + b * 0.5f;
            if (++i >= buf.Length) i = 0;
            return b - x;
        }
    }

    static readonly int[] CombT = { 1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617 };
    static readonly int[] ApT = { 556, 441, 341, 225 };
    const int Spread = 23;

    Comb[] cl = [], cr = [];
    Allpass[] al = [], ar = [];
    readonly Biquad inHp = new();
    double wet, dry;
    float denorm = 1e-18f;

    public void Setup(double fs)
    {
        double k = fs / 44100.0;
        cl = CombT.Select(t => new Comb((int)(t * k))).ToArray();
        cr = CombT.Select(t => new Comb((int)((t + Spread) * k))).ToArray();
        al = ApT.Select(t => new Allpass((int)(t * k))).ToArray();
        ar = ApT.Select(t => new Allpass((int)((t + Spread) * k))).ToArray();
        inHp.HighPass(fs, 150); inHp.Reset();
    }

    public void Set(double size, double damp, double mixKnob)
    {
        float room = (float)(0.70 + size / 10 * 0.28);
        float d = (float)(damp / 10 * 0.6);
        foreach (var c in cl.Concat(cr)) { c.Feedback = room; c.Damp1 = d; c.Damp2 = 1 - d; }
        double m = mixKnob / 10;
        wet = m * 3.0;
        dry = 1 - m * 0.35;
    }

    public void Process(ref float l, ref float r)
    {
        denorm = -denorm;
        float x = (float)(inHp.Process((l + r) * 0.5) * 0.03) + denorm;
        float ol = 0, or = 0;
        for (int i = 0; i < cl.Length; i++) { ol += cl[i].Process(x); or += cr[i].Process(x); }
        for (int i = 0; i < al.Length; i++) { ol = al[i].Process(ol); or = ar[i].Process(or); }
        l = (float)(l * dry + ol * wet);
        r = (float)(r * dry + or * wet);
    }
}
