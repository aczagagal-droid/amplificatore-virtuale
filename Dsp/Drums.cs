namespace AmpliVirtuale.Dsp;

public enum DrumInstr { Crash, Ride, HatOpen, HatClosed, TomHi, TomMid, TomFloor, Snare, Rim, Kick }

/// <summary>Un ritmo: una riga di velocità per strumento, una colonna per step.</summary>
public sealed class DrumPattern
{
    public const int InstrCount = 10;
    public string Name { get; }
    public int Steps { get; }
    public int StepsPerBeat { get; }
    public int DefaultBpm { get; }
    public float[][] Vel { get; }
    public int BeatsPerBar => Steps / StepsPerBeat;

    public DrumPattern(string name, int steps, int stepsPerBeat, int bpm)
    {
        Name = name; Steps = steps; StepsPerBeat = stepsPerBeat; DefaultBpm = bpm;
        Vel = Enumerable.Range(0, InstrCount).Select(_ => new float[steps]).ToArray();
    }

    public override string ToString() => Name;

    static float CharVel(char c) => c switch { 'X' => 1f, 'x' => 0.75f, 'o' => 0.35f, _ => 0f };
    static char VelChar(float v) => v <= 0 ? '.' : v < 0.5f ? 'o' : v < 0.9f ? 'x' : 'X';

    public DrumPattern With(DrumInstr i, string row)
    {
        for (int s = 0; s < Steps && s < row.Length; s++) Vel[(int)i][s] = CharVel(row[s]);
        return this;
    }

    public string[] ToRows() => Vel.Select(r => new string(r.Select(VelChar).ToArray())).ToArray();

    public void LoadRows(string[] rows)
    {
        for (int i = 0; i < InstrCount && i < rows.Length; i++)
            for (int s = 0; s < Steps; s++) Vel[i][s] = s < rows[i].Length ? CharVel(rows[i][s]) : 0;
    }

    public DrumPattern Clone()
    {
        var p = new DrumPattern(Name, Steps, StepsPerBeat, DefaultBpm);
        for (int i = 0; i < InstrCount; i++) Array.Copy(Vel[i], p.Vel[i], Steps);
        return p;
    }

    /// <summary>Ritmi di fabbrica. X = accento, x = colpo, o = colpo leggero, . = pausa.</summary>
    public static IReadOnlyList<DrumPattern> Builtins { get; } = new[]
    {
        new DrumPattern("Rock", 16, 4, 110)
            .With(DrumInstr.HatClosed, "x.x.x.x.x.x.x.x.")
            .With(DrumInstr.Snare,     "....X.......X...")
            .With(DrumInstr.Kick,      "X.......x.x....."),
        new DrumPattern("Pop", 16, 4, 100)
            .With(DrumInstr.HatClosed, "xoxoxoxoxoxoxoxo")
            .With(DrumInstr.Snare,     "....X.......X...")
            .With(DrumInstr.Kick,      "X.....x...x....."),
        new DrumPattern("Funk", 16, 4, 98)
            .With(DrumInstr.HatClosed, "XoxoXoxoXoxoXoxo")
            .With(DrumInstr.Snare,     "....X..o.o..X..o")
            .With(DrumInstr.Kick,      "X.x...x...x..x.."),
        new DrumPattern("Blues shuffle", 12, 3, 92)
            .With(DrumInstr.Ride,      "x.xx.xx.xx.x")
            .With(DrumInstr.Snare,     "...X.....X..")
            .With(DrumInstr.Kick,      "X.....x....."),
        new DrumPattern("Hard rock", 16, 4, 128)
            .With(DrumInstr.Ride,      "X.x.x.x.X.x.x.x.")
            .With(DrumInstr.Snare,     "....X.......X...")
            .With(DrumInstr.Kick,      "X.x.....X.x....."),
        new DrumPattern("Metal", 16, 4, 150)
            .With(DrumInstr.HatClosed, "x.x.x.x.x.x.x.x.")
            .With(DrumInstr.Snare,     "....X.......X...")
            .With(DrumInstr.Kick,      "xxxxxxxxxxxxxxxx"),
        new DrumPattern("Punk", 16, 4, 180)
            .With(DrumInstr.HatClosed, "x.x.x.x.x.x.x.x.")
            .With(DrumInstr.Snare,     "..X...X...X...X.")
            .With(DrumInstr.Kick,      "X...x...X...x..."),
        new DrumPattern("Reggae (one drop)", 16, 4, 76)
            .With(DrumInstr.HatClosed, "o.x.o.x.o.x.o.x.")
            .With(DrumInstr.Rim,       "........X.......")
            .With(DrumInstr.Kick,      "........X......."),
        new DrumPattern("Bossa nova", 16, 4, 130)
            .With(DrumInstr.HatClosed, "oxoxoxoxoxoxoxox")
            .With(DrumInstr.Rim,       "x..x..x...x..x..")
            .With(DrumInstr.Kick,      "x..xx..xx..xx..x"),
        new DrumPattern("Disco", 16, 4, 120)
            .With(DrumInstr.HatClosed, "x...x...x...x...")
            .With(DrumInstr.HatOpen,   "..x...x...x...x.")
            .With(DrumInstr.Snare,     "....X.......X...")
            .With(DrumInstr.Kick,      "X...X...X...X..."),
        new DrumPattern("Ballata 6/8", 6, 3, 58)
            .With(DrumInstr.HatClosed, "xoxxox")
            .With(DrumInstr.Snare,     "...X..")
            .With(DrumInstr.Kick,      "X....x"),
        new DrumPattern("Jazz swing", 12, 3, 140)
            .With(DrumInstr.Ride,      "x..x.xx..x.x")
            .With(DrumInstr.HatClosed, "...x.....x..")
            .With(DrumInstr.Kick,      "o..o..o..o.."),
        new DrumPattern("Metronomo", 4, 1, 100)
            .With(DrumInstr.Rim,       "Xxxx"),
    };
}

// ---------------- Strumenti sintetizzati ----------------

abstract class DrumVoice
{
    protected double fs, t, env;
    public float Pan;                 // -1 sinistra .. +1 destra
    protected uint rnd = 0x9E3779B9;
    public bool Active => env > 1e-5;
    public virtual void Setup(double fs) { this.fs = fs; env = 0; }
    public virtual void Trigger(float vel) { env = vel; t = 0; }
    public void Choke() { env *= 0.02; }
    public abstract double Next();
    protected double Noise() { rnd ^= rnd << 13; rnd ^= rnd >> 17; rnd ^= rnd << 5; return rnd / 2147483648.0 - 1.0; }
    protected double Decay(double sec) => Math.Exp(-1.0 / (fs * sec));
}

sealed class KickVoice : DrumVoice
{
    double phase, amp, ka, kp, pitch, click, kc;
    public override void Setup(double fs) { base.Setup(fs); ka = Decay(0.32); kp = Decay(0.035); kc = Decay(0.003); }
    public override void Trigger(float vel) { base.Trigger(vel); amp = vel; pitch = 1; click = vel; phase = 0; }
    public override double Next()
    {
        double f = 48 + 120 * pitch;
        phase += 2 * Math.PI * f / fs;
        double y = Math.Sin(phase) * amp + Noise() * click * 0.25;
        amp *= ka; pitch *= kp; click *= kc; env = amp;
        return Math.Tanh(y * 1.6);
    }
}

sealed class SnareVoice : DrumVoice
{
    double p1, p2, tone, noise, kt, kn;
    readonly Biquad hp = new(), lp = new();
    public override void Setup(double fs) { base.Setup(fs); kt = Decay(0.07); kn = Decay(0.17); hp.HighPass(fs, 1200); lp.LowPass(fs, 9000); }
    public override void Trigger(float vel) { base.Trigger(vel); tone = vel; noise = vel; }
    public override double Next()
    {
        p1 += 2 * Math.PI * 185 / fs; p2 += 2 * Math.PI * 330 / fs;
        double y = (Math.Sin(p1) + 0.5 * Math.Sin(p2)) * tone * 0.5 + lp.Process(hp.Process(Noise())) * noise * 0.9;
        tone *= kt; noise *= kn; env = Math.Max(tone, noise);
        return y;
    }
}

sealed class RimVoice : DrumVoice
{
    double p1, p2, k;
    public override void Setup(double fs) { base.Setup(fs); k = Decay(0.018); }
    public override double Next()
    {
        p1 += 2 * Math.PI * 1700 / fs; p2 += 2 * Math.PI * 820 / fs;
        double y = (Math.Sin(p1) * 0.6 + Math.Sin(p2) * 0.4 + Noise() * 0.2) * env;
        env *= k;
        return y;
    }
}

/// <summary>Piatti: somma di onde quadre a frequenze non armoniche (tipo drum machine analogica) più rumore.</summary>
sealed class MetalVoice : DrumVoice
{
    static readonly double[] Freqs = { 205.3, 304.4, 369.6, 522.7, 540.0, 800.0 };
    readonly double[] ph = new double[6];
    readonly Biquad hp = new(), bp = new();
    readonly double decaySec, hpHz, bpHz, mult, noiseMix, gain;
    double k;

    public MetalVoice(double decaySec, double hpHz, double bpHz, double mult, double noiseMix, double gain)
    { this.decaySec = decaySec; this.hpHz = hpHz; this.bpHz = bpHz; this.mult = mult; this.noiseMix = noiseMix; this.gain = gain; }

    public override void Setup(double fs) { base.Setup(fs); k = Decay(decaySec); hp.HighPass(fs, hpHz); bp.Peak(fs, bpHz, 1.0, 6); }
    public override double Next()
    {
        double sq = 0;
        for (int i = 0; i < 6; i++)
        {
            ph[i] += Freqs[i] * mult / fs; if (ph[i] >= 1) ph[i] -= 1;
            sq += ph[i] < 0.5 ? 1 : -1;
        }
        double src = sq / 6 * (1 - noiseMix) + Noise() * noiseMix;
        double y = bp.Process(hp.Process(src)) * env * gain;
        env *= k;
        return y;
    }
}

sealed class TomVoice : DrumVoice
{
    readonly double f0, decaySec;
    double phase, pitch, kp, ka;
    public TomVoice(double f0, double decaySec) { this.f0 = f0; this.decaySec = decaySec; }
    public override void Setup(double fs) { base.Setup(fs); ka = Decay(decaySec); kp = Decay(0.06); }
    public override void Trigger(float vel) { base.Trigger(vel); pitch = 1; }
    public override double Next()
    {
        phase += 2 * Math.PI * f0 * (1 + 0.6 * pitch) / fs;
        double y = (Math.Sin(phase) + Noise() * 0.06) * env;
        env *= ka; pitch *= kp;
        return y;
    }
}

sealed class ClickVoice : DrumVoice
{
    double phase, freq = 1500, k;
    public override void Setup(double fs) { base.Setup(fs); k = Decay(0.02); }
    public void Trigger(float vel, bool accent) { Trigger(vel); freq = accent ? 2000 : 1400; }
    public override double Next()
    {
        phase += 2 * Math.PI * freq / fs;
        double y = Math.Sin(phase) * env;
        env *= k;
        return y;
    }
}

/// <summary>Batteria: sequencer agganciato alla posizione del trasporto, più gli strumenti sintetizzati.</summary>
public sealed class DrumMachine
{
    readonly DrumVoice[] voices = new DrumVoice[DrumPattern.InstrCount];
    readonly ClickVoice click = new();
    long lastStep = long.MinValue, lastBeat = long.MinValue;

    public DrumPattern Pattern { get; set; } = DrumPattern.Builtins[0].Clone();
    public double Bpm { get; set; } = 110;
    public double Volume { get; set; } = 0.8;
    public bool Fill { get; set; } = true;
    public volatile bool Enabled;
    /// <summary>Step corrente dentro la battuta (per evidenziarlo nella griglia), -1 se fermo.</summary>
    public volatile int CurrentStep = -1;

    public DrumMachine()
    {
        voices[(int)DrumInstr.Crash] = new MetalVoice(1.6, 3500, 6000, 1.9, 0.55, 0.55) { Pan = -0.35f };
        voices[(int)DrumInstr.Ride] = new MetalVoice(1.1, 2500, 5000, 1.45, 0.15, 0.35) { Pan = 0.4f };
        voices[(int)DrumInstr.HatOpen] = new MetalVoice(0.32, 7000, 10000, 1.0, 0.3, 0.6) { Pan = 0.3f };
        voices[(int)DrumInstr.HatClosed] = new MetalVoice(0.045, 7000, 10000, 1.0, 0.3, 0.6) { Pan = 0.3f };
        voices[(int)DrumInstr.TomHi] = new TomVoice(210, 0.3) { Pan = 0.3f };
        voices[(int)DrumInstr.TomMid] = new TomVoice(150, 0.35) { Pan = 0f };
        voices[(int)DrumInstr.TomFloor] = new TomVoice(100, 0.45) { Pan = -0.3f };
        voices[(int)DrumInstr.Snare] = new SnareVoice();
        voices[(int)DrumInstr.Rim] = new RimVoice();
        voices[(int)DrumInstr.Kick] = new KickVoice();
    }

    public static readonly (DrumInstr Instr, string Label)[] DisplayOrder =
    {
        (DrumInstr.Crash, "Crash"), (DrumInstr.Ride, "Ride"), (DrumInstr.HatOpen, "Hi-hat aperto"),
        (DrumInstr.HatClosed, "Hi-hat chiuso"), (DrumInstr.TomHi, "Tom alto"), (DrumInstr.TomMid, "Tom medio"),
        (DrumInstr.TomFloor, "Timpano"), (DrumInstr.Snare, "Rullante"), (DrumInstr.Rim, "Rimshot"), (DrumInstr.Kick, "Cassa"),
    };

    public void Setup(double fs)
    {
        foreach (var v in voices) v.Setup(fs);
        click.Setup(fs);
        ResetPosition();
    }

    public void ResetPosition() { lastStep = long.MinValue; lastBeat = long.MinValue; }

    /// <summary>Durata di una battuta in secondi.</summary>
    public double BarSeconds => Pattern.BeatsPerBar * 60.0 / Bpm;

    void Hit(DrumInstr i, float vel)
    {
        if (vel <= 0) return;
        if (i == DrumInstr.HatClosed) voices[(int)DrumInstr.HatOpen].Choke();
        voices[(int)i].Trigger(vel);
    }

    void TriggerStep(DrumPattern pat, long step)
    {
        int n = pat.Steps;
        long bar = step >= 0 ? step / n : (step - n + 1) / n;
        int s = (int)(step - bar * n);
        CurrentStep = s;
        int half = n / 2;
        bool fillBar = Fill && n >= 6 && bar % 4 == 3;

        for (int i = 0; i < DrumPattern.InstrCount; i++)
        {
            var instr = (DrumInstr)i;
            if (fillBar && s >= half && instr != DrumInstr.Kick && instr != DrumInstr.Crash && instr != DrumInstr.Ride) continue;
            Hit(instr, pat.Vel[i][s]);
        }
        if (fillBar && s >= half)
        {
            int q = (s - half) * 4 / (n - half);
            Hit(q switch { 0 => DrumInstr.Snare, 1 => DrumInstr.TomHi, 2 => DrumInstr.TomMid, _ => DrumInstr.TomFloor }, 0.85f);
        }
        if (Fill && n >= 6 && s == 0 && bar > 0 && bar % 4 == 0) Hit(DrumInstr.Crash, 0.9f);
    }

    /// <param name="pos">posizione del trasporto in secondi</param>
    /// <param name="playing">se falso suonano solo le code dei colpi già partiti</param>
    /// <param name="countInRel">tempo relativo all'inizio della registrazione (negativo durante il conteggio), NaN se nessun conteggio</param>
    public void Process(double pos, bool playing, double countInRel, out float l, out float r)
    {
        if (playing)
        {
            double bpm = Bpm;
            if (!double.IsNaN(countInRel))
            {
                long beat = (long)Math.Floor(countInRel * bpm / 60);
                if (beat != lastBeat)
                {
                    lastBeat = beat;
                    int bpb = Math.Max(1, Pattern.BeatsPerBar);
                    click.Trigger(0.6f, ((beat % bpb) + bpb) % bpb == 0);
                }
            }
            else if (Enabled && pos >= 0)
            {
                var pat = Pattern;
                long step = (long)Math.Floor(pos * bpm / 60 * pat.StepsPerBeat + 1e-9);
                if (step != lastStep) { lastStep = step; TriggerStep(pat, step); }
            }
        }

        double sl = 0, sr = 0;
        for (int i = 0; i < voices.Length; i++)
        {
            var v = voices[i];
            if (!v.Active) continue;
            double y = v.Next();
            sl += y * (1 - Math.Max(0, v.Pan));
            sr += y * (1 + Math.Min(0, v.Pan));
        }
        if (click.Active) { double c = click.Next(); sl += c; sr += c; }
        float vol = (float)(Volume * 0.38);
        l = (float)sl * vol;
        r = (float)sr * vol;
    }
}
