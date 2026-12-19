using System.Buffers.Binary;
using System.Text;

namespace AmpliVirtuale.Audio;

public sealed record LyricSyllable(double Time, string Text);

/// <summary>Una riga di testo del karaoke, con il momento in cui si canta ogni sillaba.</summary>
public sealed record LyricLine(IReadOnlyList<LyricSyllable> Syllables)
{
    public double Start => Syllables[0].Time;
    public string Text => string.Concat(Syllables.Select(s => s.Text));
}

/// <summary>Estrae il testo dai file KAR (eventi "testo") e MIDI (eventi "lyric").</summary>
static class MidiLyrics
{
    const int LongLine = 45;
    const double LongPause = 4;

    sealed record RawText(long Tick, byte[] Data);

    public static IReadOnlyList<LyricLine> Read(byte[] d, bool isKar)
    {
        // il testo è un di più: se non si riesce a leggere, la base si carica lo stesso
        try { return Parse(d, isKar); }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException or OverflowException) { return []; }
    }

    static IReadOnlyList<LyricLine> Parse(byte[] d, bool isKar)
    {
        int division = BinaryPrimitives.ReadInt16BigEndian(d.AsSpan(12));
        if (division <= 0) return [];
        var tempos = new List<(long Tick, int MicrosPerBeat)>();
        List<RawText> lyrics = [], texts = [];

        int o = 8 + BinaryPrimitives.ReadInt32BigEndian(d.AsSpan(4));
        while (o + 8 <= d.Length)
        {
            bool isTrack = d.AsSpan(o, 4).SequenceEqual("MTrk"u8);
            int size = BinaryPrimitives.ReadInt32BigEndian(d.AsSpan(o + 4));
            if (size < 0) break;
            int end = (int)Math.Min(d.Length, (long)o + 8 + size);
            if (isTrack)
            {
                List<RawText> ly = [], tx = [];
                ReadTrack(d, o + 8, end, tempos, ly, tx);
                // il testo può essere ripetuto in più tracce: tengo quella più ricca
                if (ly.Count > lyrics.Count) lyrics = ly;
                if (tx.Count > texts.Count) texts = tx;
            }
            o = end;
        }

        // nei .mid gli eventi "testo" sono spesso commenti: valgono come parole solo con i segni tipici del karaoke
        bool karaoke = isKar || texts.Count(t => t.Data[0] is (byte)'\\' or (byte)'/') >= 4;
        var raw = karaoke && texts.Count > lyrics.Count ? texts : lyrics;
        if (raw.Count < 2) return [];
        var enc = PickEncoding(raw);
        return ToLines(raw.Select(t => (Seconds(t.Tick), enc.GetString(t.Data))));

        double Seconds(long tick)
        {
            double s = 0;
            long last = 0;
            int micros = 500000;
            foreach (var (t, m) in tempos.OrderBy(t => t.Tick))
            {
                if (t >= tick) break;
                s += (t - last) * (double)micros / division;
                last = t; micros = m;
            }
            return (s + (tick - last) * (double)micros / division) / 1e6;
        }
    }

    static void ReadTrack(byte[] d, int o, int end, List<(long, int)> tempos, List<RawText> lyrics, List<RawText> texts)
    {
        long tick = 0;
        int status = 0;
        int VarLen()
        {
            int v = 0, b;
            do { b = d[o++]; v = (v << 7) | (b & 0x7f); } while ((b & 0x80) != 0);
            return v;
        }
        while (o < end)
        {
            tick += VarLen();
            if ((d[o] & 0x80) != 0) status = d[o++];
            if (status == 0xff)
            {
                int type = d[o++], n = VarLen();
                if (type == 0x2f) return;
                if (type == 0x51 && n == 3) tempos.Add((tick, (d[o] << 16) | (d[o + 1] << 8) | d[o + 2]));
                else if (type == 0x05 && n > 0) lyrics.Add(new RawText(tick, d[o..(o + n)]));
                else if (type == 0x01 && n > 0 && d[o] != '@') texts.Add(new RawText(tick, d[o..(o + n)]));
                o += n;
            }
            else if (status is 0xf0 or 0xf7) { int n = VarLen(); o += n; }
            else if (status < 0x80) return;                       // dati fuori posto: traccia rovinata
            else o += (status & 0xf0) is 0xc0 or 0xd0 ? 1 : 2;
        }
    }

    /// <summary>Quasi tutti i KAR italiani sono in codifica Windows; i più recenti in UTF-8.</summary>
    static Encoding PickEncoding(List<RawText> raw)
    {
        try
        {
            new UTF8Encoding(false, true).GetCharCount(raw.SelectMany(t => t.Data).ToArray());
            return Encoding.UTF8;
        }
        catch (DecoderFallbackException) { return CodePagesEncodingProvider.Instance.GetEncoding(1252)!; }
    }

    static List<LyricLine> ToLines(IEnumerable<(double Time, string Text)> items)
    {
        var lines = new List<LyricLine>();
        var cur = new List<LyricSyllable>();
        int len = 0;
        void Break()
        {
            if (cur.Any(s => !string.IsNullOrWhiteSpace(s.Text))) lines.Add(new LyricLine(cur));
            cur = []; len = 0;
        }
        foreach (var (time, text) in items)
        {
            // a capo: "/" e "\" davanti alla sillaba nei KAR, ritorni a capo (prima o dopo) nei MIDI
            string t = text.TrimEnd('\r', '\n', '\0');
            bool after = t.Length < text.TrimEnd('\0').Length;
            string body = t.TrimStart('/', '\\', '\r', '\n');
            bool before = body.Length < t.Length;
            bool pause = cur.Count > 0 && time - cur[^1].Time > LongPause;
            bool tooLong = len > LongLine && (body.StartsWith(' ') || cur[^1].Text.EndsWith(' '));
            if (before || pause || tooLong) Break();
            if (body.Length > 0) { cur.Add(new LyricSyllable(time, body)); len += body.Length; }
            if (after) Break();
        }
        Break();
        return lines;
    }
}
