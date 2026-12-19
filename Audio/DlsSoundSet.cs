using System.IO;
using System.Text;

namespace AmpliVirtuale.Audio;

/// <summary>
/// Converte in memoria il set di suoni General MIDI di Windows (gm.dls, formato DLS livello 1)
/// in un SoundFont 2, così può suonarlo il sintetizzatore. Il file di Windows viene solo letto.
/// </summary>
static class DlsSoundSet
{
    public static string WindowsPath => Path.Combine(Environment.SystemDirectory, "drivers", "gm.dls");

    // ---------- Lettura DLS ----------

    sealed record Loop(int Start, int Length);
    sealed record SampleInfo(int RootKey, int FineTune, double GainTenthDb, Loop? Loop);
    sealed record Wave(int Rate, int Offset, int Frames, SampleInfo? Info);
    sealed record Connection(int Source, int Control, int Destination, double Value);
    sealed record Region(int KeyLo, int KeyHi, int VelLo, int VelHi, int KeyGroup, int WaveIndex, SampleInfo? Info, List<Connection>? Art);
    sealed record Instrument(string Name, int Bank, int Program, List<Region> Regions, List<Connection> Art);

    sealed record Chunk(string Id, int Offset, int Size);

    /// <summary>Elenca i blocchi RIFF in un intervallo; per le LIST l'Id è il tipo di lista e l'intervallo il suo contenuto.</summary>
    static IEnumerable<Chunk> Chunks(byte[] d, int from, int size)
    {
        int end = Math.Min(d.Length, from + size);
        for (int o = from; o + 8 <= end;)
        {
            string id = Encoding.ASCII.GetString(d, o, 4);
            int n = BitConverter.ToInt32(d, o + 4);
            if (n < 0 || o + 8 + n > end) yield break;
            if (id is "LIST" or "RIFF" && n >= 4) yield return new Chunk(Encoding.ASCII.GetString(d, o + 8, 4), o + 12, n - 4);
            else yield return new Chunk(id, o + 8, n);
            o += 8 + n + (n & 1);
        }
    }

    static IEnumerable<Chunk> Chunks(byte[] d, Chunk c) => Chunks(d, c.Offset, c.Size);

    static SampleInfo ReadWsmp(byte[] d, int o)
    {
        int header = BitConverter.ToInt32(d, o);
        Loop? loop = BitConverter.ToInt32(d, o + 16) > 0
            ? new Loop(BitConverter.ToInt32(d, o + header + 8), BitConverter.ToInt32(d, o + header + 12))
            : null;
        return new SampleInfo(BitConverter.ToUInt16(d, o + 4), BitConverter.ToInt16(d, o + 6),
                              BitConverter.ToInt32(d, o + 8) / 65536.0, loop);
    }

    static List<Connection> ReadArticulation(byte[] d, Chunk lart)
    {
        var list = new List<Connection>();
        foreach (var c in Chunks(d, lart).Where(c => c.Id == "art1"))
        {
            int o = c.Offset + BitConverter.ToInt32(d, c.Offset), n = BitConverter.ToInt32(d, c.Offset + 4);
            for (int i = 0; i < n; i++, o += 12)
                list.Add(new Connection(BitConverter.ToUInt16(d, o), BitConverter.ToUInt16(d, o + 2),
                                        BitConverter.ToUInt16(d, o + 4), BitConverter.ToInt32(d, o + 8) / 65536.0));
        }
        return list;
    }

    static Instrument ReadInstrument(byte[] d, Chunk ins)
    {
        string name = "";
        uint bank = 0;
        int program = 0;
        var regions = new List<Region>();
        var art = new List<Connection>();
        foreach (var c in Chunks(d, ins))
        {
            switch (c.Id)
            {
                case "insh":
                    bank = BitConverter.ToUInt32(d, c.Offset + 4);
                    program = BitConverter.ToInt32(d, c.Offset + 8) & 0x7f;
                    break;
                case "INFO":
                    foreach (var i in Chunks(d, c).Where(i => i.Id == "INAM"))
                        name = Encoding.ASCII.GetString(d, i.Offset, i.Size).TrimEnd('\0', ' ');
                    break;
                case "lart": art = ReadArticulation(d, c); break;
                case "lrgn":
                    foreach (var r in Chunks(d, c).Where(r => r.Id == "rgn ")) regions.Add(ReadRegion(d, r));
                    break;
            }
        }
        // banco 128 = batterie nei SoundFont; gli altri seguono il Control Change 0
        int sfBank = (bank & 0x80000000) != 0 ? 128 : (int)((bank >> 8) & 0x7f);
        return new Instrument(name, sfBank, program, regions, art);
    }

    static Region ReadRegion(byte[] d, Chunk rgn)
    {
        int U16(int o) => BitConverter.ToUInt16(d, o);
        int keyLo = 0, keyHi = 127, velLo = 0, velHi = 127, group = 0, wave = 0;
        SampleInfo? info = null;
        List<Connection>? art = null;
        foreach (var c in Chunks(d, rgn))
        {
            switch (c.Id)
            {
                case "rgnh":
                    keyLo = U16(c.Offset); keyHi = U16(c.Offset + 2);
                    velLo = U16(c.Offset + 4); velHi = U16(c.Offset + 6);
                    group = U16(c.Offset + 10);
                    break;
                case "wsmp": info = ReadWsmp(d, c.Offset); break;
                case "wlnk": wave = BitConverter.ToInt32(d, c.Offset + 8); break;
                case "lart": art = ReadArticulation(d, c); break;
            }
        }
        return new Region(keyLo, keyHi, velLo, velHi, group, wave, info, art);
    }

    static Wave ReadWave(byte[] d, Chunk wave)
    {
        int rate = 22050, offset = 0, frames = 0;
        SampleInfo? info = null;
        foreach (var c in Chunks(d, wave))
        {
            switch (c.Id)
            {
                case "fmt ":
                    if (BitConverter.ToInt16(d, c.Offset) != 1 || BitConverter.ToInt16(d, c.Offset + 2) != 1 || BitConverter.ToInt16(d, c.Offset + 14) != 16)
                        throw new InvalidDataException("Formato dei campioni DLS non previsto.");
                    rate = BitConverter.ToInt32(d, c.Offset + 4);
                    break;
                case "wsmp": info = ReadWsmp(d, c.Offset); break;
                case "data": offset = c.Offset; frames = c.Size / 2; break;
            }
        }
        return new Wave(rate, offset, frames, info);
    }

    // ---------- Scrittura SF2 ----------

    static class Gen
    {
        public const int ModEnvToPitch = 7, VibLfoToPitch = 6, ModLfoToVolume = 13, Pan = 17, DelayModLfo = 21, FreqModLfo = 22,
            DelayVibLfo = 23, FreqVibLfo = 24, AttackModEnv = 26, DecayModEnv = 28, SustainModEnv = 29, ReleaseModEnv = 30,
            KeyToModEnvDecay = 32, AttackVolEnv = 34, DecayVolEnv = 36, SustainVolEnv = 37, ReleaseVolEnv = 38,
            KeyToVolEnvDecay = 40, Instrument = 41, KeyRange = 43, VelRange = 44, Attenuation = 48, SampleId = 53,
            SampleModes = 54, ExclusiveClass = 57;
    }

    static short S16(double v) => (short)Math.Clamp(Math.Round(v), short.MinValue, short.MaxValue);

    static List<(int Gen, short Value)> Articulate(List<Connection> art)
    {
        double Get(int dst, int src, double def)
        {
            foreach (var c in art) if (c.Destination == dst && c.Source == src && c.Control == 0) return c.Value;
            return def;
        }
        var g = new List<(int, short)>();
        void Add(int gen, double v) => g.Add((gen, S16(v)));
        bool Has(int dst) => art.Any(c => c.Destination == dst && c.Source == 0);

        // I tempi sono in timecent in entrambi i formati. La dinamica sull'attacco non esiste nei SoundFont:
        // uso il valore che avrebbe con una pennata medio-forte.
        const double Velocity = 100 / 128.0;
        void Envelope(int attack, int decay, int release, int sustain, int gA, int gD, int gR, int gS, int gKey)
        {
            if (Has(attack)) Add(gA, Math.Max(-12000, Get(attack, 0, -12000) + Get(attack, 2, 0) * Velocity));
            double key = Get(decay, 3, 0);
            if (Has(decay))
            {
                Add(gD, Math.Max(-12000, Get(decay, 0, -12000) + key * 60 / 128));
                if (key != 0) Add(gKey, Math.Clamp(-key / 128, -1200, 1200));
            }
            if (Has(release)) Add(gR, Math.Max(-12000, Get(release, 0, -12000)));
            if (Has(sustain)) Add(gS, Math.Clamp(1000 - Get(sustain, 0, 1000), 0, 1000));
        }
        Envelope(0x206, 0x207, 0x209, 0x20a, Gen.AttackVolEnv, Gen.DecayVolEnv, Gen.ReleaseVolEnv, Gen.SustainVolEnv, Gen.KeyToVolEnvDecay);
        Envelope(0x30a, 0x30b, 0x30d, 0x30e, Gen.AttackModEnv, Gen.DecayModEnv, Gen.ReleaseModEnv, Gen.SustainModEnv, Gen.KeyToModEnvDecay);

        if (Has(0x104)) { Add(Gen.FreqVibLfo, Get(0x104, 0, 0)); Add(Gen.FreqModLfo, Get(0x104, 0, 0)); }
        if (Has(0x105)) { Add(Gen.DelayVibLfo, Math.Max(-12000, Get(0x105, 0, -12000))); Add(Gen.DelayModLfo, Math.Max(-12000, Get(0x105, 0, -12000))); }
        Add(Gen.VibLfoToPitch, Get(3, 1, 0));
        Add(Gen.ModLfoToVolume, Get(1, 1, 0));
        Add(Gen.ModEnvToPitch, Get(3, 5, 0));
        Add(Gen.Pan, Math.Clamp(Get(4, 0, 0), -500, 500));
        return g;
    }

    static byte[] Build(Action<BinaryWriter> write)
    {
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms)) write(w);
        return ms.ToArray();
    }

    static void WriteChunk(BinaryWriter w, string id, byte[] data)
    {
        w.Write(Encoding.ASCII.GetBytes(id));
        w.Write(data.Length + (data.Length & 1));
        w.Write(data);
        if ((data.Length & 1) != 0) w.Write((byte)0);
    }

    static void WriteList(BinaryWriter w, string type, Action<BinaryWriter> content) =>
        WriteChunk(w, "LIST", Build(b => { b.Write(Encoding.ASCII.GetBytes(type)); content(b); }));

    static void WriteName(BinaryWriter w, string s)
    {
        var b = new byte[20];
        Encoding.ASCII.GetBytes(s.Length > 19 ? s[..19] : s).CopyTo(b, 0);
        w.Write(b);
    }

    public static byte[] ToSoundFont(byte[] d)
    {
        var root = Chunks(d, 0, d.Length).FirstOrDefault(c => c.Id == "DLS ")
                   ?? throw new InvalidDataException("Il set di suoni di Windows non è valido.");
        var top = Chunks(d, root).ToDictionary(c => c.Id);
        var instruments = Chunks(d, top["lins"]).Where(c => c.Id == "ins ").Select(c => ReadInstrument(d, c)).ToList();

        // la "pool table" collega l'indice usato dalle regioni alla posizione dell'onda
        int pt = top["ptbl"].Offset, cues = BitConverter.ToInt32(d, pt + 4), first = pt + BitConverter.ToInt32(d, pt);
        var waves = new Wave[cues];
        for (int i = 0; i < cues; i++)
        {
            int o = top["wvpl"].Offset + BitConverter.ToInt32(d, first + i * 4);
            waves[i] = ReadWave(d, new Chunk("wave", o + 12, BitConverter.ToInt32(d, o + 4) - 4));
        }

        // campioni uno dopo l'altro, separati dai 46 zeri richiesti dal formato
        var starts = new int[cues];
        byte[] smpl = Build(w =>
        {
            int pos = 0;
            for (int i = 0; i < cues; i++)
            {
                starts[i] = pos;
                w.Write(d, waves[i].Offset, waves[i].Frames * 2);
                w.Write(new byte[46 * 2]);
                pos += waves[i].Frames + 46;
            }
        });

        using var phdrS = new MemoryStream(); using var phdr = new BinaryWriter(phdrS);
        using var pbagS = new MemoryStream(); using var pbag = new BinaryWriter(pbagS);
        using var pgenS = new MemoryStream(); using var pgen = new BinaryWriter(pgenS);
        using var instS = new MemoryStream(); using var inst = new BinaryWriter(instS);
        using var ibagS = new MemoryStream(); using var ibag = new BinaryWriter(ibagS);
        using var igenS = new MemoryStream(); using var igen = new BinaryWriter(igenS);
        using var shdrS = new MemoryStream(); using var shdr = new BinaryWriter(shdrS);
        int zones = 0, gens = 0, samples = 0;
        void IGen(int gen, short v) { igen.Write((ushort)gen); igen.Write(v); gens++; }
        static short Range(int lo, int hi) => (short)((hi << 8) | lo);

        for (int n = 0; n < instruments.Count; n++)
        {
            var ins = instruments[n];
            WriteName(phdr, ins.Name);
            phdr.Write((ushort)ins.Program); phdr.Write((ushort)ins.Bank); phdr.Write((ushort)n);
            phdr.Write(0); phdr.Write(0); phdr.Write(0);
            pbag.Write((ushort)n); pbag.Write((ushort)0);
            pgen.Write((ushort)Gen.Instrument); pgen.Write((ushort)n);
            WriteName(inst, ins.Name);
            inst.Write((ushort)zones);

            foreach (var r in ins.Regions)
            {
                var wave = waves[r.WaveIndex];
                var info = r.Info ?? wave.Info ?? new SampleInfo(60, 0, 0, null);
                int start = starts[r.WaveIndex];

                ibag.Write((ushort)gens); ibag.Write((ushort)0); zones++;
                IGen(Gen.KeyRange, Range(r.KeyLo, r.KeyHi));
                IGen(Gen.VelRange, Range(r.VelLo, r.VelHi));
                foreach (var (gen, v) in Articulate(r.Art ?? ins.Art)) IGen(gen, v);
                // il sintetizzatore, come le schede originali, applica solo 0,4 dell'attenuazione scritta
                IGen(Gen.Attenuation, S16(-info.GainTenthDb / 0.4));
                if (info.Loop != null) IGen(Gen.SampleModes, 1);
                if (r.KeyGroup != 0) IGen(Gen.ExclusiveClass, (short)r.KeyGroup);
                IGen(Gen.SampleId, (short)samples++);

                // un'intestazione per regione: ognuna può avere loop e accordatura suoi
                WriteName(shdr, "s" + samples);
                shdr.Write(start); shdr.Write(start + wave.Frames);
                int ls = info.Loop?.Start ?? 0, le = ls + (info.Loop?.Length ?? wave.Frames);
                shdr.Write(start + ls); shdr.Write(start + Math.Min(le, wave.Frames));
                shdr.Write(wave.Rate);
                shdr.Write((byte)info.RootKey); shdr.Write((sbyte)Math.Clamp(info.FineTune, -99, 99));
                shdr.Write((ushort)0); shdr.Write((ushort)1);
            }
        }

        // record di chiusura
        WriteName(phdr, "EOP"); phdr.Write((ushort)0); phdr.Write((ushort)0); phdr.Write((ushort)instruments.Count);
        phdr.Write(0); phdr.Write(0); phdr.Write(0);
        pbag.Write((ushort)instruments.Count); pbag.Write((ushort)0);
        pgen.Write(0);
        WriteName(inst, "EOI"); inst.Write((ushort)zones);
        ibag.Write((ushort)gens); ibag.Write((ushort)0);
        igen.Write(0);
        WriteName(shdr, "EOS"); shdr.Write(new byte[26]);

        byte[] mod = new byte[10];
        return Build(w => WriteChunk(w, "RIFF", Build(b =>
        {
            b.Write(Encoding.ASCII.GetBytes("sfbk"));
            WriteList(b, "INFO", i =>
            {
                WriteChunk(i, "ifil", [2, 0, 1, 0]);
                WriteChunk(i, "isng", Encoding.ASCII.GetBytes("EMU8000\0"));
                WriteChunk(i, "INAM", Encoding.ASCII.GetBytes("Windows GM\0\0"));
            });
            WriteList(b, "sdta", s => WriteChunk(s, "smpl", smpl));
            WriteList(b, "pdta", p =>
            {
                WriteChunk(p, "phdr", phdrS.ToArray()); WriteChunk(p, "pbag", pbagS.ToArray());
                WriteChunk(p, "pmod", mod); WriteChunk(p, "pgen", pgenS.ToArray());
                WriteChunk(p, "inst", instS.ToArray()); WriteChunk(p, "ibag", ibagS.ToArray());
                WriteChunk(p, "imod", mod); WriteChunk(p, "igen", igenS.ToArray());
                WriteChunk(p, "shdr", shdrS.ToArray());
            });
        })));
    }
}
