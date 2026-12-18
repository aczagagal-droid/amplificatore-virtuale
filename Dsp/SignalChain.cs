using AmpliVirtuale.Audio;

namespace AmpliVirtuale.Dsp;

/// <summary>
/// Catena completa: gate → comp → wah → drive → phaser → ampli → cassa → chorus → tremolo → delay → riverbero,
/// poi volume, basi musicali e limitatore finale.
/// </summary>
public sealed class SignalChain
{
    const int TunerSize = 8192;

    readonly AmpSettings s;
    readonly NoiseGate gate = new();
    readonly Compressor comp = new();
    readonly Wah wah = new();
    readonly Overdrive drive = new();
    readonly Phaser phaser = new();
    readonly AmpSim amp = new();
    readonly CabinetSim cab = new();
    readonly Chorus chorus = new();
    readonly Tremolo tremolo = new();
    readonly Delay delay = new();
    readonly Reverb reverb = new();
    readonly float[] tunerBuf = new float[TunerSize];

    int ver = -1, tunerW;
    double fs = 48000, inGain = 1, outVol, outVolTarget, volSmooth;
    float inPeak, outPeak;

    public SignalChain(AmpSettings settings) { s = settings; }

    public double SampleRate => fs;
    public BackingPlayer Backing { get; } = new();

    /// <summary>Se attivo, il segnale d'ingresso viene copiato per l'accordatore.</summary>
    public volatile bool TunerActive;
    /// <summary>Silenzia la chitarra (le basi continuano a suonare).</summary>
    public volatile bool MuteGuitar;

    // Voce (secondo ingresso)
    readonly Biquad voiceHp = new();
    double voiceGain = 1, voiceMon;
    float voicePeak;
    float[] recL = new float[8192], recR = new float[8192];

    /// <summary>Guadagno della voce in dB.</summary>
    public double VoiceGainDb { set => voiceGain = DspUtil.DbToLin(value); }
    /// <summary>Quanto si sente la voce in cuffia (0 = per niente).</summary>
    public double VoiceMonitor { set => voiceMon = value; }
    public volatile RecSource RecordSource = RecSource.GuitarWet;
    public float TakeVoicePeak() => Interlocked.Exchange(ref voicePeak, 0f);

    /// <summary>Da chiamare prima di avviare l'audio (non in concorrenza con Process).</summary>
    public void Prepare(double sampleRate)
    {
        fs = sampleRate;
        gate.Setup(fs); comp.Setup(fs); wah.Setup(fs); drive.Setup(fs); phaser.Setup(fs);
        amp.Setup(fs); cab.Setup(fs); chorus.Setup(fs); tremolo.Setup(fs); delay.Setup(fs); reverb.Setup(fs);
        Backing.Prepare(fs);
        voiceHp.HighPass(fs, 90); voiceHp.Reset();
        volSmooth = 1 - DspUtil.OnePoleCoef(fs, 20);
        ver = -1;
        outVol = 0;
    }

    public float TakeInputPeak() => Interlocked.Exchange(ref inPeak, 0f);
    public float TakeOutputPeak() => Interlocked.Exchange(ref outPeak, 0f);

    /// <summary>Copia gli ultimi dest.Length campioni d'ingresso (per l'accordatore).</summary>
    public void CopyTunerSamples(float[] dest)
    {
        int w = Volatile.Read(ref tunerW);
        int n = Math.Min(dest.Length, TunerSize);
        for (int i = 0; i < n; i++) dest[i] = tunerBuf[(w - n + i) & (TunerSize - 1)];
    }

    void Update()
    {
        inGain = DspUtil.DbToLin(s.InputGain);
        gate.Set(s.GateThreshold);
        comp.Set(s.CompSustain, s.CompLevel);
        wah.Set(s.WahAuto, s.WahPosition, s.WahSensitivity, s.WahQ);
        drive.Set(s.DriveGain, s.DriveTone, s.DriveLevel);
        phaser.Set(s.PhaserRate, s.PhaserDepth, s.PhaserFeedback);
        amp.Set(s.AmpModel, s.Gain, s.Bass, s.Mid, s.Treble, s.Presence, s.Master);
        cab.Set(s.Cabinet);
        chorus.Set(s.ChorusRate, s.ChorusDepth, s.ChorusMix);
        tremolo.Set(s.TremoloRate, s.TremoloDepth, s.TremoloShape);
        delay.Set(s.DelayTime, s.DelayFeedback, s.DelayMix);
        reverb.Set(s.ReverbSize, s.ReverbDamp, s.ReverbMix);
        outVolTarget = s.OutputVolume <= 0.01 ? 0 : DspUtil.DbToLin(-36 + s.OutputVolume * 4.5);
    }

    static float SoftLimit(float x)
    {
        float a = Math.Abs(x);
        if (a <= 0.8f) return x;
        float y = 0.8f + 0.2f * (float)Math.Tanh((a - 0.8f) / 0.2f);
        return x < 0 ? -y : y;
    }

    public void Process(ReadOnlySpan<float> input, ReadOnlySpan<float> voice, Span<float> outL, Span<float> outR)
    {
        int v = s.Version;
        if (v != ver) { ver = v; Update(); }
        if (recL.Length < input.Length) { recL = new float[input.Length]; recR = new float[input.Length]; }
        bool hasVoice = voice.Length >= input.Length;
        var src = RecordSource;
        float vGain = (float)voiceGain, vMon = (float)voiceMon, vp = 0;

        bool gateOn = s.GateOn, compOn = s.CompOn, wahOn = s.WahOn, driveOn = s.DriveOn, phaserOn = s.PhaserOn;
        bool cabOn = s.CabOn, chorusOn = s.ChorusOn, tremOn = s.TremoloOn, delayOn = s.DelayOn, reverbOn = s.ReverbOn;
        bool tuner = TunerActive;
        double volTarget = MuteGuitar ? 0 : outVolTarget;
        float ip = 0;
        float g = (float)inGain;
        int tw = tunerW;

        for (int i = 0; i < input.Length; i++)
        {
            float x = input[i] * g;
            float dry = x;
            float ax = Math.Abs(x); if (ax > ip) ip = ax;
            if (tuner) tunerBuf[tw++ & (TunerSize - 1)] = x;

            float vo = 0;
            if (hasVoice)
            {
                vo = (float)voiceHp.Process(voice[i] * vGain);
                float av = Math.Abs(vo); if (av > vp) vp = av;
            }

            if (gateOn) x = gate.Process(x);
            if (compOn) x = comp.Process(x);
            if (wahOn) x = wah.Process(x);
            if (driveOn) x = drive.Process(x);
            if (phaserOn) x = phaser.Process(x);
            x = amp.Process(x);
            if (cabOn) x = cab.Process(x);

            float l = x, r = x;
            if (chorusOn) chorus.Process(ref l, ref r);
            if (tremOn) tremolo.Process(ref l, ref r);
            if (delayOn) delay.Process(ref l, ref r);
            if (reverbOn) reverb.Process(ref l, ref r);

            switch (src)
            {
                case RecSource.GuitarWet: recL[i] = l; recR[i] = r; break;
                case RecSource.GuitarDry: recL[i] = recR[i] = dry; break;
                case RecSource.Voice: recL[i] = recR[i] = vo; break;
                default: recL[i] = l + vo; recR[i] = r + vo; break;
            }

            outVol += (volTarget - outVol) * volSmooth;
            outL[i] = (float)(l * outVol) + vo * vMon;
            outR[i] = (float)(r * outVol) + vo * vMon;
        }
        Volatile.Write(ref tunerW, tw);
        if (vp > voicePeak) voicePeak = vp;

        int n = input.Length;
        Backing.Mix(outL, outR, recL.AsSpan(0, n), recR.AsSpan(0, n));

        float op = 0;
        for (int i = 0; i < outL.Length; i++)
        {
            float l = SoftLimit(outL[i]), r = SoftLimit(outR[i]);
            outL[i] = l; outR[i] = r;
            float ao = Math.Max(Math.Abs(l), Math.Abs(r)); if (ao > op) op = ao;
        }

        if (ip > inPeak) inPeak = ip;
        if (op > outPeak) outPeak = op;
    }
}
