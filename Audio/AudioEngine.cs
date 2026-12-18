using AmpliVirtuale.Dsp;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.Asio;
using NAudio.Wave.SampleProviders;

namespace AmpliVirtuale.Audio;

public sealed record DeviceInfo(string Id, string Name, int Channels)
{
    public override string ToString() => Name;
    public static readonly DeviceInfo None = new("", "— nessuna —", 0);
}

/// <summary>Buffer circolare lock-free a un produttore e un consumatore.</summary>
public sealed class FloatRing
{
    readonly float[] buf;
    readonly int mask;
    long w, r;

    public FloatRing(int sizePow2) { buf = new float[sizePow2]; mask = sizePow2 - 1; }

    public int Count => (int)(Volatile.Read(ref w) - Volatile.Read(ref r));

    /// <returns>falso se il buffer è pieno (campione scartato)</returns>
    public bool Write(float x)
    {
        long wi = w;
        if (wi - Volatile.Read(ref r) >= buf.Length) return false;
        buf[wi & mask] = x;
        Volatile.Write(ref w, wi + 1);
        return true;
    }

    public bool TryRead(out float x)
    {
        long ri = r;
        if (ri >= Volatile.Read(ref w)) { x = 0; return false; }
        x = buf[ri & mask];
        Volatile.Write(ref r, ri + 1);
        return true;
    }

    public void Skip(int n)
    {
        long ri = r, wi = Volatile.Read(ref w);
        Volatile.Write(ref r, Math.Min(ri + n, wi));
    }
}

/// <summary>Legge un ingresso dal suo ring: ricampiona se serve e tiene bassa la latenza (controllo della deriva).</summary>
sealed class InputStream
{
    readonly FloatRing ring;
    readonly double ratio;
    readonly int margin, checkEvery;
    double frac = 1;
    float prev, cur;
    int minFill = int.MaxValue, framesSinceCheck;

    public InputStream(FloatRing ring, int inRate, int outRate)
    {
        this.ring = ring;
        ratio = (double)inRate / outRate;
        margin = (int)(inRate * 0.003);
        checkEvery = outRate / 2;
    }

    float Next()
    {
        if (ratio == 1.0) { ring.TryRead(out float x); return x; }
        while (frac >= 1) { prev = cur; ring.TryRead(out cur); frac -= 1; }
        float y = prev + (cur - prev) * (float)frac;
        frac += ratio;
        return y;
    }

    public void Read(Span<float> dst)
    {
        int needed = (int)Math.Ceiling(dst.Length * ratio);
        int spare = ring.Count - needed;
        if (spare < minFill) minFill = spare;
        framesSinceCheck += dst.Length;
        if (framesSinceCheck >= checkEvery)
        {
            if (minFill > margin) ring.Skip(minFill - margin);
            minFill = int.MaxValue;
            framesSinceCheck = 0;
        }
        for (int i = 0; i < dst.Length; i++) dst[i] = Next();
    }
}

/// <summary>Sorgente per WasapiOut: legge chitarra (e voce), processa, produce l'uscita.</summary>
sealed class WasapiProvider : ISampleProvider
{
    readonly SignalChain chain;
    readonly InputStream guitar;
    readonly InputStream? voice;
    float[] g = new float[1024], v = new float[1024], l = new float[1024], r = new float[1024];

    public WaveFormat WaveFormat { get; }

    public WasapiProvider(SignalChain chain, InputStream guitar, InputStream? voice, int outRate, int outChannels)
    {
        this.chain = chain; this.guitar = guitar; this.voice = voice;
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(outRate, outChannels);
    }

    public int Read(float[] buffer, int offset, int count)
    {
        int ch = WaveFormat.Channels;
        int frames = count / ch;
        if (g.Length < frames) { g = new float[frames]; v = new float[frames]; l = new float[frames]; r = new float[frames]; }

        guitar.Read(g.AsSpan(0, frames));
        if (voice != null) voice.Read(v.AsSpan(0, frames));
        chain.Process(g.AsSpan(0, frames), voice != null ? v.AsSpan(0, frames) : ReadOnlySpan<float>.Empty,
                      l.AsSpan(0, frames), r.AsSpan(0, frames));

        for (int i = 0; i < frames; i++)
        {
            int o = offset + i * ch;
            buffer[o] = l[i];
            if (ch > 1) buffer[o + 1] = r[i];
            for (int c = 2; c < ch; c++) buffer[o + c] = 0;
        }
        return frames * ch;
    }
}

public sealed class AudioEngine : IDisposable
{
    static readonly Guid IeeeFloatSubtype = new("00000003-0000-0010-8000-00aa00389b71");

    sealed class Tap { public int Channel; public FloatRing Ring = new(1 << 16); }
    sealed class Capture { public string Id = ""; public WasapiCapture Cap = null!; public List<Tap> Taps = new(); }

    readonly SignalChain chain;
    readonly List<Capture> captures = new();
    WasapiOut? wasapiOut;
    AsioOut? asio;
    int asioInCount = 1, asioGuitarIdx, asioVoiceIdx = -1;
    float[] asioIn = new float[4096], asioG = new float[2048], asioV = new float[2048], asioL = new float[2048], asioR = new float[2048];

    public AudioEngine(SignalChain chain) { this.chain = chain; }

    public bool IsRunning => wasapiOut != null || asio != null;
    public string Info { get; private set; } = "";
    public bool HasVoice { get; private set; }
    /// <summary>Latenza andata-ritorno stimata (ingresso + uscita), per allineare le registrazioni.</summary>
    public double RoundTripMs { get; private set; }

    /// <summary>Errore dal thread audio (va riportato sul thread della UI).</summary>
    public event Action<string>? Faulted;

    // ---------- Elenco dispositivi ----------

    public static List<DeviceInfo> ListWasapi(DataFlow flow)
    {
        var list = new List<DeviceInfo>();
        using var en = new MMDeviceEnumerator();
        foreach (var d in en.EnumerateAudioEndPoints(flow, DeviceState.Active))
        {
            int ch = 2;
            try { ch = d.AudioClient.MixFormat.Channels; } catch { }
            list.Add(new DeviceInfo(d.ID, d.FriendlyName, ch));
        }
        return list;
    }

    public static string? DefaultDeviceId(DataFlow flow)
    {
        try
        {
            using var en = new MMDeviceEnumerator();
            return en.GetDefaultAudioEndpoint(flow, Role.Multimedia).ID;
        }
        catch { return null; }
    }

    public static string[] ListAsio()
    {
        try { return AsioOut.isSupported() ? AsioOut.GetDriverNames() : []; }
        catch { return []; }
    }

    public static (string[] Inputs, string[] Outputs) ListAsioChannels(string driver)
    {
        using var a = new AsioOut(driver);
        var ins = Enumerable.Range(0, a.DriverInputChannelCount).Select(i => a.AsioInputChannelName(i)).ToArray();
        var outs = Enumerable.Range(0, a.DriverOutputChannelCount).Select(i => a.AsioOutputChannelName(i)).ToArray();
        return (ins, outs);
    }

    // ---------- WASAPI ----------

    Tap AddTap(MMDeviceEnumerator en, string id, int channel, int latencyMs, out int rate)
    {
        var c = captures.FirstOrDefault(x => x.Id == id);
        if (c == null)
        {
            c = new Capture { Id = id, Cap = new WasapiCapture(en.GetDevice(id), true, Math.Max(3, latencyMs)) };
            var cc = c;
            c.Cap.DataAvailable += (_, e) => OnCaptureData(cc, e);
            c.Cap.RecordingStopped += (_, e) => { if (e.Exception != null) Faulted?.Invoke("Ingresso: " + e.Exception.Message); };
            captures.Add(c);
        }
        var tap = new Tap { Channel = channel };
        c.Taps.Add(tap);
        rate = c.Cap.WaveFormat.SampleRate;
        return tap;
    }

    public void StartWasapi(string guitarId, int guitarChannel, string? voiceId, int voiceChannel, string outputId, int latencyMs)
    {
        Stop();
        try
        {
            using var en = new MMDeviceEnumerator();
            var outDev = en.GetDevice(outputId);
            var outFmt = outDev.AudioClient.MixFormat;
            int outRate = outFmt.SampleRate;
            chain.Prepare(outRate);

            var gTap = AddTap(en, guitarId, guitarChannel, latencyMs, out int gRate);
            var guitar = new InputStream(gTap.Ring, gRate, outRate);
            InputStream? voice = null;
            if (!string.IsNullOrEmpty(voiceId))
            {
                var vTap = AddTap(en, voiceId, voiceChannel, latencyMs, out int vRate);
                voice = new InputStream(vTap.Ring, vRate, outRate);
            }
            HasVoice = voice != null;

            var provider = new WasapiProvider(chain, guitar, voice, outRate, outFmt.Channels);
            wasapiOut = new WasapiOut(outDev, AudioClientShareMode.Shared, true, latencyMs);
            wasapiOut.PlaybackStopped += (_, e) => { if (e.Exception != null) Faulted?.Invoke("Uscita: " + e.Exception.Message); };
            wasapiOut.Init(new SampleToWaveProvider(provider));

            foreach (var c in captures) c.Cap.StartRecording();
            wasapiOut.Play();

            RoundTripMs = latencyMs * 2 + 10;
            string rs = gRate == outRate ? $"{outRate} Hz" : $"{gRate}→{outRate} Hz (ricampionato)";
            Info = $"WASAPI · {rs} · latenza stimata ~{RoundTripMs:0} ms" + (HasVoice ? " · voce attiva" : "");
        }
        catch
        {
            Stop();
            throw;
        }
    }

    static void OnCaptureData(Capture c, WaveInEventArgs e)
    {
        var wf = c.Cap.WaveFormat;
        int ch = wf.Channels;
        int bytesPer = wf.BitsPerSample / 8;
        bool isFloat = wf.Encoding == WaveFormatEncoding.IeeeFloat ||
                       (wf is WaveFormatExtensible x && x.SubFormat == IeeeFloatSubtype);
        int frames = e.BytesRecorded / (bytesPer * ch);
        var b = e.Buffer;
        var taps = c.Taps;

        for (int f = 0; f < frames; f++)
        {
            int baseIdx = f * ch * bytesPer;
            for (int t = 0; t < taps.Count; t++)
            {
                var tap = taps[t];
                float v;
                if (tap.Channel < 0)
                {
                    float sum = 0;
                    for (int k = 0; k < ch; k++) sum += ReadSample(b, baseIdx + k * bytesPer, bytesPer, isFloat);
                    v = sum / ch;
                }
                else v = ReadSample(b, baseIdx + Math.Min(tap.Channel, ch - 1) * bytesPer, bytesPer, isFloat);
                tap.Ring.Write(v);
            }
        }
    }

    static float ReadSample(byte[] b, int i, int bytes, bool isFloat)
    {
        if (isFloat && bytes == 4) return BitConverter.ToSingle(b, i);
        return bytes switch
        {
            2 => BitConverter.ToInt16(b, i) / 32768f,
            3 => ((b[i] << 8) | (b[i + 1] << 16) | (b[i + 2] << 24)) / 2147483648f,
            4 => BitConverter.ToInt32(b, i) / 2147483648f,
            _ => 0f,
        };
    }

    // ---------- ASIO ----------

    public void StartAsio(string driver, int guitarChannel, int voiceChannel, int outputChannelOffset)
    {
        Stop();
        try
        {
            asio = new AsioOut(driver);
            int sr = asio.IsSampleRateSupported(48000) ? 48000 : 44100;

            int lo = voiceChannel >= 0 ? Math.Min(guitarChannel, voiceChannel) : guitarChannel;
            int hi = voiceChannel >= 0 ? Math.Max(guitarChannel, voiceChannel) : guitarChannel;
            asioInCount = hi - lo + 1;
            asioGuitarIdx = guitarChannel - lo;
            asioVoiceIdx = voiceChannel >= 0 ? voiceChannel - lo : -1;
            HasVoice = voiceChannel >= 0;

            asio.InputChannelOffset = lo;
            asio.ChannelOffset = outputChannelOffset;
            chain.Prepare(sr);

            // Il provider "silenzio" serve solo a far aprire a NAudio 2 canali d'uscita:
            // scriviamo noi direttamente nei buffer del driver in AudioAvailable.
            var dummy = new SilenceProvider(WaveFormat.CreateIeeeFloatWaveFormat(sr, 2));
            asio.InitRecordAndPlayback(dummy, asioInCount, sr);
            asio.AudioAvailable += OnAsioAudio;
            asio.Play();

            int fpb = asio.FramesPerBuffer;
            int outLat = fpb;
            try { outLat = Math.Max(fpb, asio.PlaybackLatency); } catch { }
            RoundTripMs = 2.0 * outLat * 1000 / sr + 1;
            Info = $"ASIO · {sr} Hz · buffer {fpb} campioni ({fpb * 1000.0 / sr:0.0} ms)" + (HasVoice ? " · voce attiva" : "");
        }
        catch
        {
            Stop();
            throw;
        }
    }

    void OnAsioAudio(object? sender, AsioAudioAvailableEventArgs e)
    {
        try
        {
            int n = e.SamplesPerBuffer;
            int cnt = asioInCount;
            if (asioIn.Length < n * cnt) asioIn = new float[n * cnt];
            if (asioG.Length < n) { asioG = new float[n]; asioV = new float[n]; asioL = new float[n]; asioR = new float[n]; }
            e.GetAsInterleavedSamples(asioIn);
            int gi = asioGuitarIdx, vi = asioVoiceIdx;
            for (int i = 0; i < n; i++)
            {
                asioG[i] = asioIn[i * cnt + gi];
                if (vi >= 0) asioV[i] = asioIn[i * cnt + vi];
            }
            chain.Process(asioG.AsSpan(0, n), vi >= 0 ? asioV.AsSpan(0, n) : ReadOnlySpan<float>.Empty,
                          asioL.AsSpan(0, n), asioR.AsSpan(0, n));
            if (e.OutputBuffers.Length >= 1) WriteAsio(e.OutputBuffers[0], asioL, n, e.AsioSampleType);
            if (e.OutputBuffers.Length >= 2) WriteAsio(e.OutputBuffers[1], asioR, n, e.AsioSampleType);
            e.WrittenToOutputBuffers = true;
        }
        catch (Exception ex)
        {
            Faulted?.Invoke("ASIO: " + ex.Message);
        }
    }

    static unsafe void WriteAsio(IntPtr dest, float[] src, int n, AsioSampleType type)
    {
        switch (type)
        {
            case AsioSampleType.Float32LSB:
            {
                float* p = (float*)dest;
                for (int i = 0; i < n; i++) p[i] = src[i];
                break;
            }
            case AsioSampleType.Int32LSB:
            {
                int* p = (int*)dest;
                for (int i = 0; i < n; i++) p[i] = (int)(Math.Clamp(src[i], -1f, 1f) * 2147483647.0);
                break;
            }
            case AsioSampleType.Int16LSB:
            {
                short* p = (short*)dest;
                for (int i = 0; i < n; i++) p[i] = (short)(Math.Clamp(src[i], -1f, 1f) * 32767f);
                break;
            }
            case AsioSampleType.Int24LSB:
            {
                byte* p = (byte*)dest;
                for (int i = 0; i < n; i++)
                {
                    int v = (int)(Math.Clamp(src[i], -1f, 1f) * 8388607f);
                    p[3 * i] = (byte)v; p[3 * i + 1] = (byte)(v >> 8); p[3 * i + 2] = (byte)(v >> 16);
                }
                break;
            }
            default:
                throw new NotSupportedException($"Formato ASIO {type} non supportato");
        }
    }

    public void ShowAsioPanel(string driver)
    {
        if (asio != null) { asio.ShowControlPanel(); return; }
        using var a = new AsioOut(driver);
        a.ShowControlPanel();
    }

    // ---------- Stop ----------

    public void Stop()
    {
        try { wasapiOut?.Stop(); } catch { }
        foreach (var c in captures) { try { c.Cap.StopRecording(); } catch { } }
        wasapiOut?.Dispose(); wasapiOut = null;
        foreach (var c in captures) c.Cap.Dispose();
        captures.Clear();
        if (asio != null)
        {
            try { asio.Stop(); } catch { }
            asio.AudioAvailable -= OnAsioAudio;
            asio.Dispose();
            asio = null;
        }
        HasVoice = false;
        Info = "";
    }

    public void Dispose() => Stop();
}
