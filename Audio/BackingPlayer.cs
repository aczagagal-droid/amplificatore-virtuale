using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using AmpliVirtuale.Dsp;
using NAudio.Wave;

namespace AmpliVirtuale.Audio;

/// <summary>Una traccia di base decodificata interamente in memoria (così il thread audio non legge mai dal disco).</summary>
public sealed class BackingTrack : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name { get; }
    public string FilePath { get; }
    public float[] L { get; }
    public float[] R { get; }
    public int SampleRate { get; }
    public bool IsRecording { get; }
    /// <summary>Testo del karaoke (vuoto se il file non ne ha).</summary>
    public IReadOnlyList<LyricLine> Lyrics { get; private init; } = [];
    /// <summary>Per i MIDI, quale parte del brano è questa traccia (batteria, basso…).</summary>
    public string? Part { get; private init; }
    public double Duration => (double)L.Length / SampleRate;
    public string DurationText => BackingPlayer.FormatTime(Duration);

    double _volume = 0.8;
    public double Volume { get => _volume; set { _volume = value; Notify(); } }

    bool _muted;
    public bool Muted { get => _muted; set { _muted = value; Notify(); } }

    void Notify([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));

    /// <summary>Come la traccia viene ricordata nella configurazione: "file" oppure "file*parte" (* non è ammesso nei nomi di file).</summary>
    public string SavedAs => Part == null ? FilePath : FilePath + "*" + Part;

    BackingTrack(string path, float[] l, float[] r, int rate, bool isRecording, string? part = null)
    {
        FilePath = path;
        Part = part;
        Name = Path.GetFileNameWithoutExtension(path) + (part == null ? "" : " — " + part);
        L = l; R = r; SampleRate = rate; IsRecording = isRecording;
    }

    /// <summary>Carica un file: una traccia sola per l'audio, una per ogni parte per i MIDI e KAR.</summary>
    public static List<BackingTrack> LoadAll(string path)
    {
        if (!MidiRenderer.IsMidi(path)) return [Load(path)];
        var (parts, lyrics) = MidiRenderer.Render(path);
        return parts.Select(p => new BackingTrack(path, p.L, p.R, MidiRenderer.Rate, false, p.Name) { Lyrics = lyrics }).ToList();
    }

    /// <summary>Decodifica WAV direttamente, e MP3, FLAC, M4A/AAC, WMA… tramite Media Foundation di Windows.</summary>
    public static BackingTrack Load(string path, bool isRecording = false)
    {
        using WaveStream reader = Path.GetExtension(path).Equals(".wav", StringComparison.OrdinalIgnoreCase)
            ? new WaveFileReader(path)
            : new MediaFoundationReader(path);
        var sp = reader.ToSampleProvider();
        int ch = sp.WaveFormat.Channels;
        int rate = sp.WaveFormat.SampleRate;

        int cap = (int)Math.Min(int.MaxValue - 1, reader.TotalTime.TotalSeconds * rate + rate);
        var l = new float[Math.Max(cap, rate)];
        var r = ch > 1 ? new float[l.Length] : null;
        var buf = new float[rate * ch];
        int frames = 0, read;
        while ((read = sp.Read(buf, 0, buf.Length)) > 0)
        {
            int f = read / ch;
            if (frames + f > l.Length)
            {
                Array.Resize(ref l, (frames + f) * 2);
                if (r != null) Array.Resize(ref r, l.Length);
            }
            for (int k = 0; k < f; k++)
            {
                l[frames + k] = buf[k * ch];
                if (r != null) r[frames + k] = buf[k * ch + 1];
            }
            frames += f;
        }
        if (frames == 0) throw new InvalidDataException("Il file non contiene audio.");
        Array.Resize(ref l, frames);
        if (r != null) Array.Resize(ref r, frames);
        return new BackingTrack(path, l, r ?? l, rate, isRecording);
    }
}

/// <summary>
/// Trasporto comune: basi multitraccia, batteria e registrazione, tutti agganciati alla stessa posizione
/// e mescolati nel thread audio.
/// </summary>
public sealed class BackingPlayer
{
    BackingTrack[] tracks = [];
    double duration;
    double fs = 48000, pos, seekReq = double.NaN;
    volatile bool playing;

    Recorder? recorder;
    volatile bool recArmed;
    double recStart;
    bool countIn;

    public DrumMachine Drums { get; } = new();

    /// <summary>Volume generale delle basi (0..1,2).</summary>
    public double Volume { get; set; } = 0.8;
    public bool Loop { get; set; }
    public double LoopA { get; set; } = double.NaN;
    public double LoopB { get; set; } = double.NaN;

    public bool IsPlaying => playing;
    public bool IsRecording => recArmed;
    /// <summary>Vero durante il conteggio iniziale (la registrazione non è ancora partita).</summary>
    public bool IsCountingIn => recArmed && Position < recStart;
    public double Position => Volatile.Read(ref pos);
    public double Duration => Volatile.Read(ref duration);
    public bool HasTracks => tracks.Length > 0;

    public static string FormatTime(double s)
    {
        if (double.IsNaN(s) || s < 0) s = 0;
        var t = TimeSpan.FromSeconds(s);
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
    }

    public void SetTracks(IEnumerable<BackingTrack> list)
    {
        var arr = list.ToArray();
        Volatile.Write(ref duration, arr.Length == 0 ? 0 : arr.Max(t => t.Duration));
        Volatile.Write(ref tracks, arr);
    }

    public void Prepare(double sampleRate)
    {
        fs = sampleRate;
        Drums.Setup(fs);
    }

    public bool CanPlay => HasTracks || Drums.Enabled;

    public void Play()
    {
        if (!CanPlay) return;
        if (Duration > 0 && Position >= Duration - 0.05) Seek(double.IsNaN(LoopA) ? 0 : LoopA);
        Drums.ResetPosition();
        playing = true;
    }

    public void Pause() => playing = false;

    public void Stop() { playing = false; Seek(0); Drums.CurrentStep = -1; }

    public void Seek(double seconds)
    {
        double d = Duration;
        seconds = Math.Max(0, d > 0 ? Math.Min(seconds, d) : seconds);
        Interlocked.Exchange(ref seekReq, seconds);
        Volatile.Write(ref pos, seconds); // aggiorna subito la UI anche ad audio spento
    }

    /// <summary>
    /// Avvia la registrazione dal punto <paramref name="start"/> della timeline, partendo
    /// <paramref name="preRoll"/> secondi prima (conteggio e/o pre-ascolto).
    /// </summary>
    public void StartRecording(Recorder rec, double start, double preRoll, bool withCountIn)
    {
        recorder = rec;
        recStart = start;
        countIn = withCountIn;
        Interlocked.Exchange(ref seekReq, start - preRoll);
        Volatile.Write(ref pos, start - preRoll);
        Drums.ResetPosition();
        recArmed = true;
        playing = true;
    }

    /// <summary>Smette di passare campioni al registratore (dopo questa chiamata si può chiudere il file).</summary>
    public void StopRecording()
    {
        recArmed = false;
        Thread.Sleep(60); // lascia finire un eventuale blocco audio in corso
        recorder = null;
    }

    public void Mix(Span<float> outL, Span<float> outR, ReadOnlySpan<float> recL, ReadOnlySpan<float> recR)
    {
        double sr = Interlocked.Exchange(ref seekReq, double.NaN);
        if (!double.IsNaN(sr)) Volatile.Write(ref pos, sr);

        var drums = Drums;
        if (!playing)
        {
            // solo le code dei colpi di batteria già partiti
            for (int i = 0; i < outL.Length; i++)
            {
                drums.Process(0, false, double.NaN, out float dl, out float dr);
                outL[i] += dl; outR[i] += dr;
            }
            return;
        }

        var t = tracks;
        double p = pos, step = 1.0 / fs, dur = duration;
        float master = (float)Volume;
        double a = LoopA, b = LoopB;
        bool rec = recArmed;
        var recorderLocal = recorder;
        bool loop = Loop && !rec, ab = !double.IsNaN(a) && !double.IsNaN(b) && b > a;
        double rs = recStart;
        bool ci = countIn;

        for (int i = 0; i < outL.Length; i++)
        {
            float sl = 0, srr = 0;
            if (p >= 0)
            {
                for (int k = 0; k < t.Length; k++)
                {
                    var tr = t[k];
                    if (tr.Muted) continue;
                    double fi = p * tr.SampleRate;
                    int i0 = (int)fi;
                    if (i0 + 1 >= tr.L.Length) continue;
                    float fr = (float)(fi - i0), g = (float)tr.Volume * master;
                    float[] L = tr.L, R = tr.R;
                    sl += (L[i0] + (L[i0 + 1] - L[i0]) * fr) * g;
                    srr += (R[i0] + (R[i0 + 1] - R[i0]) * fr) * g;
                }
            }

            double countRel = rec && ci && p < rs ? p - rs : double.NaN;
            drums.Process(p, true, countRel, out float dl, out float dr);
            outL[i] += sl + dl; outR[i] += srr + dr;

            if (rec && p >= rs && recorderLocal != null) recorderLocal.Write(recL[i], recR[i]);

            p += step;
            if (loop && ab && p >= b) p = a;
            else if (!rec && dur > 0 && p >= dur)
            {
                if (loop) p = ab ? a : 0;
                else { playing = false; p = 0; drums.CurrentStep = -1; break; }
            }
        }
        Volatile.Write(ref pos, p);
    }
}
