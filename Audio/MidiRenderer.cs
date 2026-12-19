using System.IO;
using System.Text;
using MeltySynth;

namespace AmpliVirtuale.Audio;

public sealed record MidiPart(string Name, float[] L, float[] R);

/// <summary>Suona un file MIDI/KAR con il set di suoni di Windows e lo trasforma in audio da usare come base.</summary>
static class MidiRenderer
{
    public const int Rate = 44100;
    const double TailSeconds = 2, MaxMinutes = 30;
    const float PeakLevel = 0.89f;

    static readonly string[] PartNames = ["Batteria", "Basso", "Chitarre", "Altri strumenti"];

    static readonly Lazy<SoundFont> Sounds = new(LoadSounds, LazyThreadSafetyMode.PublicationOnly);

    public static bool IsMidi(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".mid" or ".midi" or ".kar" or ".rmi";

    static SoundFont LoadSounds()
    {
        if (!File.Exists(DlsSoundSet.WindowsPath))
            throw new FileNotFoundException("manca il set di suoni MIDI di Windows (gm.dls), non posso suonare questo file.");
        return new SoundFont(new MemoryStream(DlsSoundSet.ToSoundFont(File.ReadAllBytes(DlsSoundSet.WindowsPath))));
    }

    /// <summary>Suona il file dividendolo in parti; quelle senza note non vengono restituite.</summary>
    public static (List<MidiPart> Parts, IReadOnlyList<LyricLine> Lyrics) Render(string path)
    {
        byte[] data = Unwrap(File.ReadAllBytes(path));
        MidiFile midi;
        try { midi = new MidiFile(new MemoryStream(data)); }
        catch (Exception ex) { throw new InvalidDataException("il file MIDI è danneggiato o di un tipo non supportato.", ex); }

        double secs = midi.Length.TotalSeconds;
        if (secs <= 0) throw new InvalidDataException("il file MIDI non contiene note.");
        if (secs > MaxMinutes * 60) throw new InvalidDataException($"il brano dura più di {MaxMinutes} minuti.");

        var sounds = Sounds.Value;
        int frames = (int)((secs + TailSeconds) * Rate);
        var rendered = new MidiPart?[PartNames.Length];
        Parallel.For(0, PartNames.Length, i => rendered[i] = RenderPart(sounds, midi, i, frames));
        var parts = rendered.OfType<MidiPart>().ToList();

        // I MIDI hanno volumi molto diversi fra loro: li porto al livello delle altre basi.
        // Il guadagno è uguale per tutte le parti, così l'equilibrio del brano non cambia.
        float peak = 0;
        for (int i = 0; i < frames; i++)
        {
            float l = 0, r = 0;
            foreach (var p in parts) { l += p.L[i]; r += p.R[i]; }
            peak = Math.Max(peak, Math.Max(Math.Abs(l), Math.Abs(r)));
        }
        if (peak < 1e-5f) throw new InvalidDataException("il file MIDI non contiene note.");
        float g = PeakLevel / peak;
        foreach (var p in parts)
            for (int i = 0; i < frames; i++) { p.L[i] *= g; p.R[i] *= g; }

        return (parts, MidiLyrics.Read(data, Path.GetExtension(path).Equals(".kar", StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Parte a cui appartiene una nota, secondo canale e strumento General MIDI.</summary>
    static int PartOf(int channel, int program) =>
        channel == 9 ? 0 :
        program is >= 32 and <= 39 ? 1 :
        program is >= 24 and <= 31 or 120 ? 2 :   // 120 = rumore delle dita sulle corde
        3;

    static MidiPart? RenderPart(SoundFont sounds, MidiFile midi, int part, int frames)
    {
        var synth = new Synthesizer(sounds, new SynthesizerSettings(Rate) { MaximumPolyphony = 128 });
        var programs = new int[16];   // lo strumento di un canale può cambiare durante il brano
        bool any = false;
        var seq = new MidiFileSequencer(synth)
        {
            OnSendMessage = (s, channel, command, data1, data2) =>
            {
                if (command == 0xC0) programs[channel] = data1;
                if (command == 0x90 && data2 > 0)
                {
                    if (PartOf(channel, programs[channel]) != part) return;
                    any = true;
                }
                s.ProcessMidiMessage(channel, command, data1, data2);
            },
        };
        seq.Play(midi, false);
        var l = new float[frames];
        var r = new float[frames];
        seq.Render(l, r);
        return any ? new MidiPart(PartNames[part], l, r) : null;
    }

    /// <summary>Alcuni file MIDI sono racchiusi in un contenitore RIFF: tengo solo il MIDI vero e proprio.</summary>
    static byte[] Unwrap(byte[] d)
    {
        if (d.Length < 20 || Encoding.ASCII.GetString(d, 0, 4) != "RIFF") return d;
        int i = d.AsSpan().IndexOf("MThd"u8);
        return i > 0 ? d[i..] : d;
    }
}
