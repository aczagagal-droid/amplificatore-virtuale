namespace AmpliVirtuale.Dsp;

/// <summary>Parametri che caratterizzano un modello di amplificatore.</summary>
public sealed record AmpType(
    string Name, string Description,
    double InputHp, double MinGainDb, double MaxGainDb, int Stages, double Asym, double StageLp,
    double BassHz, double MidHz, double MidQ, double TrebleHz, double MidBias, double BrightDb,
    double PowerDrive, double Sag, double OutGainDb)
{
    public override string ToString() => Name;
}

public sealed class AmpSim
{
    public static readonly AmpType[] Models =
    {
        new("US Clean", "Pulito americano anni '60: brillante, medie scavate, headroom altissimo.",
            60, 0, 26, 1, 0.10, 9000, 100, 500, 0.8, 2500, -4, 4, 1.0, 0.30, 3),
        new("UK Chime", "Classe A britannico: alti cristallini, si rompe presto e in modo dolce.",
            80, 0, 34, 2, 0.20, 8000, 120, 1000, 0.7, 3000, 1, 4, 1.6, 0.45, 0),
        new("UK Crunch", "Testata britannica anni '70: medie in avanti, crunch rock classico.",
            90, 6, 42, 2, 0.30, 7000, 110, 650, 0.7, 2800, 2, 2, 1.2, 0.30, -2),
        new("Hi-Gain", "Alto guadagno moderno: bassi stretti, saturazione densa, per metal.",
            160, 14, 60, 3, 0.25, 6500, 90, 750, 0.9, 3200, -3, 0, 1.0, 0.15, -5),
        new("Tweed", "Combo vintage anni '50: caldo, compresso, sporco quando si alza.",
            50, 0, 36, 2, 0.35, 5000, 150, 800, 0.6, 2200, 2, 0, 1.8, 0.60, 0),
    };

    readonly Oversampler4x os = new();
    readonly Func<double, double> preamp;
    readonly Biquad inHp = new(), bright = new(), bass = new(), mid = new(), treble = new(), presence = new();
    readonly Biquad[] stageLp = { new(), new(), new() };
    readonly Biquad[] stageHp = { new(), new(), new() };

    AmpType m = Models[0];
    int model = -1, stages = 1;
    double fs = 48000, stageGain = 1, asym, powerDrive = 1, outGain = 1, sag, sagEnv, sagAtt, sagRel;

    public AmpSim() { preamp = Preamp; }

    public void Setup(double fs)
    {
        this.fs = fs;
        os.Setup(fs);
        sagAtt = DspUtil.OnePoleCoef(fs, 15);
        sagRel = DspUtil.OnePoleCoef(fs, 250);
        model = -1;
    }

    void Reset()
    {
        os.Reset();
        foreach (var b in new[] { inHp, bright, bass, mid, treble, presence }) b.Reset();
        foreach (var b in stageLp) b.Reset();
        foreach (var b in stageHp) b.Reset();
        sagEnv = 0;
    }

    public void Set(int modelIdx, double gain, double bassK, double midK, double trebleK, double presenceK, double master)
    {
        modelIdx = Math.Clamp(modelIdx, 0, Models.Length - 1);
        if (modelIdx != model) { model = modelIdx; m = Models[modelIdx]; Reset(); }

        double osFs = fs * Oversampler4x.Factor;
        double g = gain / 10;
        double gainDb = m.MinGainDb + (m.MaxGainDb - m.MinGainDb) * g;
        stages = m.Stages;
        stageGain = Math.Pow(10, gainDb / 20 / stages);
        asym = m.Asym;
        sag = m.Sag;

        inHp.HighPass(fs, m.InputHp);
        bright.HighShelf(fs, 1800, m.BrightDb * (1 - g * 0.8));
        for (int i = 0; i < 3; i++)
        {
            stageLp[i].LowPass(osFs, m.StageLp);
            stageHp[i].HighPass(osFs, 25);
        }
        bass.LowShelf(fs, m.BassHz, (bassK - 5) * 2.4);
        mid.Peak(fs, m.MidHz, m.MidQ, m.MidBias + (midK - 5) * 2);
        treble.HighShelf(fs, m.TrebleHz, (trebleK - 5) * 2.4);
        presence.HighShelf(fs, 3500, presenceK * 0.9);

        powerDrive = m.PowerDrive * DspUtil.DbToLin(-18 + master * 3.2);
        outGain = DspUtil.DbToLin(m.OutGainDb);
    }

    static double Shape(double x, double a) => x >= 0 ? Math.Tanh(x) : (1 - a) * Math.Tanh(x / (1 - a));

    double Preamp(double u)
    {
        double v = u;
        for (int i = 0; i < stages; i++)
        {
            v = Shape(v * stageGain, asym);
            v = stageHp[i].Process(v);
            v = stageLp[i].Process(v);
        }
        return v;
    }

    public float Process(float input)
    {
        double x = inHp.Process(input);
        x = bright.Process(x);
        x = os.Process(x, preamp);
        x = treble.Process(mid.Process(bass.Process(x)));
        x = presence.Process(x);

        // Finale push-pull con "sag" dell'alimentazione: sotto carico il guadagno cala.
        double p = x * powerDrive / (1 + sag * sagEnv * 2);
        double y = Math.Tanh(p);
        double a = Math.Abs(y);
        sagEnv = a + (a > sagEnv ? sagAtt : sagRel) * (sagEnv - a);
        return (float)(y * outGain);
    }
}

public sealed record FilterSpec(char Kind, double Freq, double Q, double Db);

public sealed record CabType(string Name, FilterSpec[] Filters, double GainDb)
{
    public override string ToString() => Name;
}

/// <summary>Simulazione della cassa con una cascata di filtri (risonanza, cono, roll-off).</summary>
public sealed class CabinetSim
{
    public static readonly CabType[] Cabs =
    {
        new("1x12 aperta", new FilterSpec[]
        {
            new('H', 75, 0.7, 0), new('P', 110, 1.2, 3), new('P', 1000, 1.0, -2),
            new('P', 2400, 1.5, 4), new('L', 5500, 0.7, 0), new('L', 6500, 0.6, 0),
        }, 2),
        new("2x12 alnico", new FilterSpec[]
        {
            new('H', 85, 0.7, 0), new('P', 130, 1.0, 2), new('P', 1800, 1.2, 5),
            new('P', 3500, 2.0, 2), new('L', 6000, 0.7, 0), new('L', 7500, 0.6, 0),
        }, 0),
        new("4x12 chiusa", new FilterSpec[]
        {
            new('H', 65, 0.8, 0), new('P', 100, 1.3, 5), new('P', 450, 1.0, -4),
            new('P', 2600, 1.8, 5), new('L', 4800, 0.8, 0), new('L', 5500, 0.6, 0),
        }, 1),
        new("4x10 vintage", new FilterSpec[]
        {
            new('H', 60, 0.7, 0), new('P', 160, 1.0, 2), new('P', 1200, 0.8, 3),
            new('L', 4500, 0.7, 0), new('L', 6000, 0.6, 0),
        }, 2),
    };

    Biquad[] filters = [];
    int current = -1;
    double fs, gain = 1;

    public void Setup(double fs) { this.fs = fs; current = -1; }

    public void Set(int idx)
    {
        idx = Math.Clamp(idx, 0, Cabs.Length - 1);
        if (idx == current) return;
        current = idx;
        var c = Cabs[idx];
        filters = c.Filters.Select(f =>
        {
            var b = new Biquad();
            return f.Kind switch
            {
                'H' => b.HighPass(fs, f.Freq, f.Q),
                'L' => b.LowPass(fs, f.Freq, f.Q),
                _ => b.Peak(fs, f.Freq, f.Q, f.Db),
            };
        }).ToArray();
        gain = DspUtil.DbToLin(c.GainDb);
    }

    public float Process(float x)
    {
        double y = x;
        var f = filters;
        for (int i = 0; i < f.Length; i++) y = f[i].Process(y);
        return (float)(y * gain);
    }
}
