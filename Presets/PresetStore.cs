using System.IO;
using System.Text.Json;
using AmpliVirtuale.Dsp;

namespace AmpliVirtuale.Presets;

public sealed record PresetEntry(string Name, bool BuiltIn, AmpSettings Settings)
{
    public override string ToString() => BuiltIn ? Name : "★ " + Name;
}

/// <summary>Configurazione audio e ultimo suono usato, salvati alla chiusura.</summary>
public sealed class AppConfig
{
    public string Driver { get; set; } = "WASAPI";
    public string? WasapiInput { get; set; }
    public int WasapiInputChannel { get; set; } = 0;
    public string? WasapiOutput { get; set; }
    public int LatencyMs { get; set; } = 10;
    public string? AsioDriver { get; set; }
    public int AsioInput { get; set; } = 0;
    public int AsioOutput { get; set; } = 0;
    public AmpSettings? LastSound { get; set; }
    public List<string> BackingFiles { get; set; } = new();
    public double BackingVolume { get; set; } = 0.8;
    public double A4 { get; set; } = 440;

    // Voce
    public string? WasapiVoice { get; set; }
    public int WasapiVoiceChannel { get; set; } = 0;
    public int AsioVoice { get; set; } = -1;
    public double VoiceGainDb { get; set; } = 12;
    public double VoiceMonitor { get; set; } = 0.6;

    // Registrazione
    public int RecSource { get; set; } = 0;
    public bool CountIn { get; set; } = true;
    public double? LatencyCompMs { get; set; }

    // Batteria
    public bool DrumsOn { get; set; }
    public string DrumStyle { get; set; } = "Rock";
    public double Bpm { get; set; } = 110;
    public double DrumVolume { get; set; } = 0.8;
    public bool DrumFill { get; set; } = true;
    public Dictionary<string, string[]> DrumEdits { get; set; } = new();
}

public static class PresetStore
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string BaseDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AmpliVirtuale");
    static string PresetDir => Path.Combine(BaseDir, "preset");
    static string ConfigPath => Path.Combine(BaseDir, "config.json");

    public static List<PresetEntry> LoadAll()
    {
        var list = BuiltIns().Select(b => new PresetEntry(b.Name, true, b.S)).ToList();
        if (Directory.Exists(PresetDir))
        {
            foreach (var f in Directory.GetFiles(PresetDir, "*.json").OrderBy(f => f))
            {
                try
                {
                    var s = JsonSerializer.Deserialize<AmpSettings>(File.ReadAllText(f), Json);
                    if (s != null) list.Add(new PresetEntry(Path.GetFileNameWithoutExtension(f), false, s));
                }
                catch { /* preset danneggiato: lo salto */ }
            }
        }
        return list;
    }

    public static string SafeName(string name) =>
        string.Concat(name.Trim().Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));

    public static void Save(string name, AmpSettings s)
    {
        Directory.CreateDirectory(PresetDir);
        File.WriteAllText(Path.Combine(PresetDir, SafeName(name) + ".json"), JsonSerializer.Serialize(s, Json));
    }

    public static void Delete(string name)
    {
        var p = Path.Combine(PresetDir, SafeName(name) + ".json");
        if (File.Exists(p)) File.Delete(p);
    }

    public static AppConfig LoadConfig()
    {
        try
        {
            if (File.Exists(ConfigPath))
                return JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(ConfigPath), Json) ?? new AppConfig();
        }
        catch { }
        return new AppConfig();
    }

    public static void SaveConfig(AppConfig c)
    {
        Directory.CreateDirectory(BaseDir);
        File.WriteAllText(ConfigPath, JsonSerializer.Serialize(c, Json));
    }

    static IEnumerable<(string Name, AmpSettings S)> BuiltIns()
    {
        yield return ("Clean cristallino", new AmpSettings
        {
            AmpModel = 0, Gain = 3, Bass = 5.5, Mid = 4.5, Treble = 6.5, Presence = 5, Master = 5.5, Cabinet = 0,
            CompOn = true, CompSustain = 4, CompLevel = 5,
            ChorusOn = true, ChorusRate = 2.5, ChorusDepth = 4, ChorusMix = 4,
            ReverbOn = true, ReverbSize = 6, ReverbDamp = 4, ReverbMix = 3,
        });
        yield return ("Blues spinto", new AmpSettings
        {
            AmpModel = 4, Gain = 5.5, Bass = 5, Mid = 6, Treble = 5, Presence = 3, Master = 6.5, Cabinet = 3,
            DriveOn = true, DriveGain = 3, DriveTone = 5, DriveLevel = 7,
            ReverbOn = true, ReverbSize = 4, ReverbMix = 2,
        });
        yield return ("Jangle britannico", new AmpSettings
        {
            AmpModel = 1, Gain = 4.5, Bass = 4.5, Mid = 5, Treble = 6.5, Presence = 5, Master = 6, Cabinet = 1,
            DelayOn = true, DelayTime = 320, DelayFeedback = 2.5, DelayMix = 2,
            ReverbOn = true, ReverbSize = 5, ReverbMix = 2.5,
        });
        yield return ("Rock classico", new AmpSettings
        {
            AmpModel = 2, Gain = 6.5, Bass = 5, Mid = 7, Treble = 6, Presence = 5, Master = 6, Cabinet = 2,
            GateOn = true, GateThreshold = 4,
            ReverbOn = true, ReverbSize = 4, ReverbMix = 1.5,
        });
        yield return ("Assolo con delay", new AmpSettings
        {
            AmpModel = 2, Gain = 8, Bass = 4.5, Mid = 7.5, Treble = 5.5, Presence = 5, Master = 6, Cabinet = 2,
            DriveOn = true, DriveGain = 2, DriveTone = 5, DriveLevel = 7,
            DelayOn = true, DelayTime = 450, DelayFeedback = 4, DelayMix = 3.5,
            ReverbOn = true, ReverbSize = 7, ReverbMix = 2.5,
        });
        yield return ("Metal moderno", new AmpSettings
        {
            AmpModel = 3, Gain = 7, Bass = 6, Mid = 4, Treble = 6, Presence = 6, Master = 5, Cabinet = 2,
            GateOn = true, GateThreshold = 6,
            DriveOn = true, DriveGain = 0.5, DriveTone = 6, DriveLevel = 8,
            ReverbOn = false,
        });
        yield return ("Ambient", new AmpSettings
        {
            AmpModel = 0, Gain = 2.5, Bass = 5, Mid = 5, Treble = 5.5, Presence = 4, Master = 5, Cabinet = 1,
            CompOn = true, CompSustain = 6,
            ChorusOn = true, ChorusRate = 1.5, ChorusDepth = 6, ChorusMix = 5,
            DelayOn = true, DelayTime = 620, DelayFeedback = 6, DelayMix = 4,
            ReverbOn = true, ReverbSize = 9.5, ReverbDamp = 3, ReverbMix = 5,
        });
    }
}
