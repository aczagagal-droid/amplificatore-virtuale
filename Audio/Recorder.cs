using NAudio.Wave;

namespace AmpliVirtuale.Audio;

public enum RecSource { GuitarWet, GuitarDry, Voice, GuitarAndVoice }

/// <summary>
/// Registra su file WAV (float 32 bit). Il thread audio scrive in un buffer circolare,
/// un thread separato svuota il buffer sul disco: il thread audio non tocca mai il file.
/// </summary>
public sealed class Recorder
{
    readonly FloatRing ring = new(1 << 22);   // ~43 s di stereo a 48 kHz di margine
    readonly WaveFileWriter writer;
    readonly bool stereo;
    readonly Thread thread;
    readonly int rate;
    long skip, frames;
    volatile bool running = true;

    public string FilePath { get; }
    public bool Overflow { get; private set; }
    public double Seconds => Interlocked.Read(ref frames) / (double)rate;

    /// <param name="padFrames">silenzio da mettere in testa (positivo) o campioni da scartare (negativo),
    /// così la ripresa resta allineata alla timeline delle basi compensando la latenza.</param>
    public Recorder(string path, int sampleRate, bool stereo, long padFrames)
    {
        FilePath = path;
        rate = sampleRate;
        this.stereo = stereo;
        writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, stereo ? 2 : 1));
        if (padFrames > 0)
        {
            var zeros = new float[8192];
            long left = padFrames * (stereo ? 2 : 1);
            while (left > 0) { int n = (int)Math.Min(left, zeros.Length); writer.WriteSamples(zeros, 0, n); left -= n; }
        }
        else skip = -padFrames;

        thread = new Thread(Drain) { IsBackground = true, Name = "Registrazione", Priority = ThreadPriority.AboveNormal };
        thread.Start();
    }

    /// <summary>Chiamato dal thread audio, un fotogramma alla volta.</summary>
    public void Write(float l, float r)
    {
        if (!ring.Write(l) | !ring.Write(r)) Overflow = true;
    }

    void Drain()
    {
        var buf = new float[16384];
        var outBuf = new float[16384];
        while (true)
        {
            bool last = !running;
            int avail = ring.Count & ~1;
            if (avail == 0)
            {
                if (last) break;
                Thread.Sleep(15);
                continue;
            }
            int n = Math.Min(avail, buf.Length);
            for (int i = 0; i < n; i++) ring.TryRead(out buf[i]);

            int o = 0;
            for (int i = 0; i < n; i += 2)
            {
                if (skip > 0) { skip--; continue; }
                if (stereo) { outBuf[o++] = buf[i]; outBuf[o++] = buf[i + 1]; }
                else outBuf[o++] = buf[i];
            }
            if (o > 0) writer.WriteSamples(outBuf, 0, o);
            Interlocked.Add(ref frames, n / 2);
        }
    }

    /// <summary>Ferma e chiude il file. Da chiamare dopo che il thread audio ha smesso di scrivere.</summary>
    public void Stop()
    {
        running = false;
        thread.Join();
        writer.Dispose();
    }
}
