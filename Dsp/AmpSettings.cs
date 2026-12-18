using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace AmpliVirtuale.Dsp;

/// <summary>
/// Tutti i parametri regolabili. La UI li scrive, il thread audio li legge a ogni blocco
/// (ricalcola i filtri solo quando Version cambia). Le manopole vanno da 0 a 10.
/// </summary>
public sealed class AmpSettings : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    int _version;
    [JsonIgnore] public int Version => Volatile.Read(ref _version);

    void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Interlocked.Increment(ref _version);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    // Ingresso / uscita
    double _inputGain = 0;        public double InputGain { get => _inputGain; set => Set(ref _inputGain, value); }       // dB -12..+24
    double _outputVolume = 6;     public double OutputVolume { get => _outputVolume; set => Set(ref _outputVolume, value); }

    // Noise gate
    bool _gateOn = true;          public bool GateOn { get => _gateOn; set => Set(ref _gateOn, value); }
    double _gateThreshold = 4;    public double GateThreshold { get => _gateThreshold; set => Set(ref _gateThreshold, value); }

    // Compressore
    bool _compOn;                 public bool CompOn { get => _compOn; set => Set(ref _compOn, value); }
    double _compSustain = 5;      public double CompSustain { get => _compSustain; set => Set(ref _compSustain, value); }
    double _compLevel = 5;        public double CompLevel { get => _compLevel; set => Set(ref _compLevel, value); }

    // Wah
    bool _wahOn;                  public bool WahOn { get => _wahOn; set => Set(ref _wahOn, value); }
    bool _wahAuto = true;         public bool WahAuto { get => _wahAuto; set => Set(ref _wahAuto, value); }
    double _wahPosition = 3;      public double WahPosition { get => _wahPosition; set => Set(ref _wahPosition, value); }
    double _wahSensitivity = 5;   public double WahSensitivity { get => _wahSensitivity; set => Set(ref _wahSensitivity, value); }
    double _wahQ = 5;             public double WahQ { get => _wahQ; set => Set(ref _wahQ, value); }

    // Phaser
    bool _phaserOn;               public bool PhaserOn { get => _phaserOn; set => Set(ref _phaserOn, value); }
    double _phaserRate = 3;       public double PhaserRate { get => _phaserRate; set => Set(ref _phaserRate, value); }
    double _phaserDepth = 7;      public double PhaserDepth { get => _phaserDepth; set => Set(ref _phaserDepth, value); }
    double _phaserFeedback = 4;   public double PhaserFeedback { get => _phaserFeedback; set => Set(ref _phaserFeedback, value); }

    // Tremolo
    bool _tremoloOn;              public bool TremoloOn { get => _tremoloOn; set => Set(ref _tremoloOn, value); }
    double _tremoloRate = 4;      public double TremoloRate { get => _tremoloRate; set => Set(ref _tremoloRate, value); }
    double _tremoloDepth = 5;     public double TremoloDepth { get => _tremoloDepth; set => Set(ref _tremoloDepth, value); }
    double _tremoloShape = 2;     public double TremoloShape { get => _tremoloShape; set => Set(ref _tremoloShape, value); }

    // Overdrive
    bool _driveOn;                public bool DriveOn { get => _driveOn; set => Set(ref _driveOn, value); }
    double _driveGain = 5;        public double DriveGain { get => _driveGain; set => Set(ref _driveGain, value); }
    double _driveTone = 5;        public double DriveTone { get => _driveTone; set => Set(ref _driveTone, value); }
    double _driveLevel = 6;       public double DriveLevel { get => _driveLevel; set => Set(ref _driveLevel, value); }

    // Amplificatore
    int _ampModel;                public int AmpModel { get => _ampModel; set => Set(ref _ampModel, value); }
    double _gain = 4;             public double Gain { get => _gain; set => Set(ref _gain, value); }
    double _bass = 5;             public double Bass { get => _bass; set => Set(ref _bass, value); }
    double _mid = 5;              public double Mid { get => _mid; set => Set(ref _mid, value); }
    double _treble = 5;           public double Treble { get => _treble; set => Set(ref _treble, value); }
    double _presence = 4;         public double Presence { get => _presence; set => Set(ref _presence, value); }
    double _master = 5;           public double Master { get => _master; set => Set(ref _master, value); }

    // Cassa
    bool _cabOn = true;           public bool CabOn { get => _cabOn; set => Set(ref _cabOn, value); }
    int _cabinet;                 public int Cabinet { get => _cabinet; set => Set(ref _cabinet, value); }

    // Chorus
    bool _chorusOn;               public bool ChorusOn { get => _chorusOn; set => Set(ref _chorusOn, value); }
    double _chorusRate = 3;       public double ChorusRate { get => _chorusRate; set => Set(ref _chorusRate, value); }
    double _chorusDepth = 5;      public double ChorusDepth { get => _chorusDepth; set => Set(ref _chorusDepth, value); }
    double _chorusMix = 5;        public double ChorusMix { get => _chorusMix; set => Set(ref _chorusMix, value); }

    // Delay
    bool _delayOn;                public bool DelayOn { get => _delayOn; set => Set(ref _delayOn, value); }
    double _delayTime = 380;      public double DelayTime { get => _delayTime; set => Set(ref _delayTime, value); }     // ms
    double _delayFeedback = 3.5;  public double DelayFeedback { get => _delayFeedback; set => Set(ref _delayFeedback, value); }
    double _delayMix = 3;         public double DelayMix { get => _delayMix; set => Set(ref _delayMix, value); }

    // Riverbero
    bool _reverbOn = true;        public bool ReverbOn { get => _reverbOn; set => Set(ref _reverbOn, value); }
    double _reverbSize = 5;       public double ReverbSize { get => _reverbSize; set => Set(ref _reverbSize, value); }
    double _reverbDamp = 5;       public double ReverbDamp { get => _reverbDamp; set => Set(ref _reverbDamp, value); }
    double _reverbMix = 2.5;      public double ReverbMix { get => _reverbMix; set => Set(ref _reverbMix, value); }

    /// <summary>Copia i valori del suono, ma non il livello d'ingresso (dipende dalla scheda audio, non dal preset).</summary>
    public void CopySoundFrom(AmpSettings o)
    {
        foreach (var p in typeof(AmpSettings).GetProperties())
            if (p.CanRead && p.CanWrite && p.Name != nameof(InputGain))
                p.SetValue(this, p.GetValue(o));
    }

    public AmpSettings Clone()
    {
        var c = new AmpSettings();
        c.CopySoundFrom(this);
        c.InputGain = InputGain;
        return c;
    }
}
