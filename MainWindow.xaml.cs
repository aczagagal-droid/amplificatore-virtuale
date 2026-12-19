using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using System.Windows.Threading;
using AmpliVirtuale.Audio;
using AmpliVirtuale.Dsp;
using AmpliVirtuale.Presets;
using NAudio.CoreAudioApi;

namespace AmpliVirtuale;

public partial class MainWindow : Window
{
    static readonly int[] Latencies = { 3, 5, 10, 15, 20, 30, 50 };

    readonly AmpSettings settings = new();
    readonly SignalChain chain;
    readonly AudioEngine engine;
    readonly AppConfig config;
    readonly DispatcherTimer meterTimer;
    List<PresetEntry> presets = new();
    double inLevel, outLevel;
    int clipHold;
    bool loadingPreset;

    // Basi
    readonly ObservableCollection<BackingTrack> tracks = new();
    BackingPlayer Player => chain.Backing;
    bool seeking;
    int loadingCount;
    IReadOnlyList<LyricLine> lyrics = [];

    // Accordatore
    static readonly string[] NoteNames = { "C", "C♯", "D", "D♯", "E", "F", "F♯", "G", "G♯", "A", "A♯", "B" };
    static readonly string[] Solfege = { "Do", "Do♯", "Re", "Re♯", "Mi", "Fa", "Fa♯", "Sol", "Sol♯", "La", "La♯", "Si" };
    static readonly (int Midi, string Name)[] GuitarStrings =
        { (40, "6ª corda (Mi basso)"), (45, "5ª corda (La)"), (50, "4ª corda (Re)"), (55, "3ª corda (Sol)"), (59, "2ª corda (Si)"), (64, "1ª corda (Mi cantino)") };
    readonly PitchDetector pitch = new();
    readonly float[] tunerSamples = new float[4096];
    int tunerTick, lastNote = -1;
    double smoothCents;
    DateTime lastPitchTime;

    public MainWindow()
    {
        InitializeComponent();

        chain = new SignalChain(settings);
        engine = new AudioEngine(chain);
        engine.Faulted += msg => Dispatcher.BeginInvoke(() =>
        {
            engine.Stop();
            UpdatePowerUi();
            StatusText.Text = "Errore: " + msg;
            StatusText.Foreground = Brushes.IndianRed;
        });

        config = PresetStore.LoadConfig();
        if (config.LastSound != null) settings.CopySoundFrom(config.LastSound);
        if (config.LastSound != null) settings.InputGain = config.LastSound.InputGain;

        ModelList.ItemsSource = AmpSim.Models;
        CabCombo.ItemsSource = CabinetSim.Cabs;
        LatencyCombo.ItemsSource = Latencies.Select(l => $"{l} ms").ToList();
        LatencyCombo.SelectedIndex = Math.Max(0, Array.IndexOf(Latencies, config.LatencyMs));
        DataContext = settings;

        RefreshDevices();
        WatchDevices();
        DriverCombo.SelectedIndex = config.Driver == "ASIO" ? 1 : 0;
        ReloadPresets(null);

        TrackList.ItemsSource = tracks;
        tracks.CollectionChanged += (_, _) => OnTracksChanged();
        BackingVolume.Value = config.BackingVolume;
        Player.Volume = config.BackingVolume;
        A4Combo.ItemsSource = Enumerable.Range(430, 21).Select(f => $"{f} Hz").ToList();
        A4Combo.SelectedIndex = Math.Clamp((int)Math.Round(config.A4) - 430, 0, 20);
        _ = RestoreTracksAsync();

        // Voce e registrazione
        VoiceGainSlider.Value = config.VoiceGainDb;
        VoiceMonitorSlider.Value = config.VoiceMonitor;
        chain.VoiceGainDb = config.VoiceGainDb;
        chain.VoiceMonitor = config.VoiceMonitor;
        RecSourceCombo.SelectedIndex = Math.Clamp(config.RecSource, 0, 3);
        CountInCheck.IsChecked = config.CountIn;
        LatencyCompBox.Text = config.LatencyCompMs?.ToString("0") ?? "";

        // Batteria
        var drums = Player.Drums;
        drums.Volume = config.DrumVolume;
        drums.Fill = config.DrumFill;
        DrumVolumeSlider.Value = config.DrumVolume;
        FillCheck.IsChecked = config.DrumFill;
        DrumStyleCombo.ItemsSource = DrumPattern.Builtins;
        int si = DrumPattern.Builtins.ToList().FindIndex(p => p.Name == config.DrumStyle);
        DrumStyleCombo.SelectedIndex = Math.Max(0, si);   // carica il ritmo (e imposta i BPM di default)
        SetBpm(config.Bpm);
        DrumGridControl.Edited += () => config.DrumEdits[drums.Pattern.Name] = drums.Pattern.ToRows();
        DrumsToggle.IsChecked = config.DrumsOn;

        meterTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Render, (_, _) => OnTimer(), Dispatcher);
        meterTimer.Start();

        Closing += OnClosing;
    }

    // ---------- Dispositivi ----------

    readonly DeviceWatcher deviceWatcher = new();
    readonly DispatcherTimer deviceTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    /// <summary>Tiene aggiornati gli elenchi quando si collegano o scollegano cuffie, schede e microfoni.</summary>
    void WatchDevices()
    {
        // un collegamento genera più avvisi di fila: aspetto un secondo di calma
        deviceWatcher.Changed += () => Dispatcher.BeginInvoke(() => { deviceTimer.Stop(); deviceTimer.Start(); });
        deviceTimer.Tick += (_, _) =>
        {
            if (engine.IsRunning) return;   // riprova finché l'ampli non viene spento
            deviceTimer.Stop();
            RefreshWasapi();
        };
    }

    void RefreshWasapi()
    {
        List<DeviceInfo> ins, outs;
        try
        {
            ins = AudioEngine.ListWasapi(DataFlow.Capture);
            outs = AudioEngine.ListWasapi(DataFlow.Render);
        }
        catch (Exception ex)
        {
            StatusText.Text = "Impossibile elencare i dispositivi WASAPI: " + ex.Message;
            StatusText.Foreground = Brushes.IndianRed;
            return;
        }

        // mantiene le scelte già fatte, anche se l'ampli non è ancora stato acceso
        if (OutputCombo.ItemsSource is not List<DeviceInfo> oldOuts || !oldOuts.SequenceEqual(outs))
        {
            string? id = (OutputCombo.SelectedItem as DeviceInfo)?.Id ?? config.WasapiOutput;
            OutputCombo.ItemsSource = outs;
            SelectById(OutputCombo, id, DataFlow.Render);
        }
        if (InputCombo.ItemsSource is not List<DeviceInfo> oldIns || !oldIns.SequenceEqual(ins))
        {
            var oldIn = InputCombo.SelectedItem as DeviceInfo;
            var oldVoice = VoiceCombo.SelectedItem as DeviceInfo;
            int inCh = InChannelCombo.SelectedIndex, voiceCh = VoiceChannelCombo.SelectedIndex;

            InputCombo.ItemsSource = ins;
            SelectById(InputCombo, oldIn?.Id ?? config.WasapiInput, DataFlow.Capture);
            if (oldIn != null && oldIn.Equals(InputCombo.SelectedItem)) InChannelCombo.SelectedIndex = inCh;

            var voices = new List<DeviceInfo> { DeviceInfo.None };
            voices.AddRange(ins);
            VoiceCombo.ItemsSource = voices;
            VoiceCombo.SelectedIndex = Math.Max(0, voices.FindIndex(d => d.Id == (oldVoice?.Id ?? config.WasapiVoice ?? "")));
            if (oldVoice != null && oldVoice.Equals(VoiceCombo.SelectedItem)) VoiceChannelCombo.SelectedIndex = voiceCh;
        }
    }

    void RefreshDevices()
    {
        RefreshWasapi();

        var asioDrivers = AudioEngine.ListAsio();
        AsioDriverCombo.ItemsSource = asioDrivers;
        int ai = Array.IndexOf(asioDrivers, config.AsioDriver);
        AsioDriverCombo.SelectedIndex = ai >= 0 ? ai : (asioDrivers.Length > 0 ? 0 : -1);
    }

    /// <summary>Seleziona il dispositivo; se non c'è (più), quello predefinito di Windows.</summary>
    static void SelectById(ComboBox combo, string? id, DataFlow flow)
    {
        if (combo.ItemsSource is not List<DeviceInfo> list || list.Count == 0) return;
        int i = list.FindIndex(d => d.Id == id);
        if (i < 0)
        {
            string? def = AudioEngine.DefaultDeviceId(flow);
            i = list.FindIndex(d => d.Id == def);
        }
        combo.SelectedIndex = Math.Max(0, i);
    }

    void InputCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (InputCombo.SelectedItem is not DeviceInfo d) { InChannelCombo.ItemsSource = null; return; }
        var items = Enumerable.Range(1, d.Channels).Select(i => $"Canale {i}").ToList();
        if (d.Channels > 1) items.Add("Somma");
        InChannelCombo.ItemsSource = items;
        int sel = config.WasapiInputChannel < 0 ? items.Count - 1 : config.WasapiInputChannel;
        InChannelCombo.SelectedIndex = Math.Clamp(sel, 0, items.Count - 1);
    }

    void VoiceCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (VoiceCombo.SelectedItem is not DeviceInfo d || d.Channels == 0)
        {
            VoiceChannelCombo.ItemsSource = null;
            VoiceChannelCombo.IsEnabled = false;
            return;
        }
        VoiceChannelCombo.IsEnabled = true;
        var items = Enumerable.Range(1, d.Channels).Select(i => $"Canale {i}").ToList();
        if (d.Channels > 1) items.Add("Somma");
        VoiceChannelCombo.ItemsSource = items;
        int sel = config.WasapiVoiceChannel < 0 ? items.Count - 1 : config.WasapiVoiceChannel;
        VoiceChannelCombo.SelectedIndex = Math.Clamp(sel, 0, items.Count - 1);
    }

    void AsioDriverCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        AsioInCombo.ItemsSource = null;
        AsioOutCombo.ItemsSource = null;
        AsioVoiceCombo.ItemsSource = null;
        if (AsioDriverCombo.SelectedItem is not string drv || engine.IsRunning) return;
        try
        {
            var (ins, outs) = AudioEngine.ListAsioChannels(drv);
            AsioInCombo.ItemsSource = ins.Select((n, i) => $"{i + 1}: {n}").ToList();
            var pairs = new List<string>();
            for (int i = 0; i + 1 < outs.Length; i += 2) pairs.Add($"{outs[i]} / {outs[i + 1]}");
            AsioOutCombo.ItemsSource = pairs;
            AsioInCombo.SelectedIndex = Math.Clamp(config.AsioInput, 0, Math.Max(0, ins.Length - 1));
            var vch = new List<string> { "— nessuna —" };
            vch.AddRange(ins.Select((n, i) => $"{i + 1}: {n}"));
            AsioVoiceCombo.ItemsSource = vch;
            AsioVoiceCombo.SelectedIndex = Math.Clamp(config.AsioVoice + 1, 0, vch.Count - 1);
            AsioOutCombo.SelectedIndex = Math.Clamp(config.AsioOutput / 2, 0, Math.Max(0, pairs.Count - 1));
        }
        catch (Exception ex)
        {
            StatusText.Text = "Driver ASIO non disponibile: " + ex.Message;
            StatusText.Foreground = Brushes.IndianRed;
        }
    }

    void DriverCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        bool asio = DriverCombo.SelectedIndex == 1;
        WasapiPanel.Visibility = asio ? Visibility.Collapsed : Visibility.Visible;
        AsioPanel.Visibility = asio ? Visibility.Visible : Visibility.Collapsed;
        if (asio && AsioDriverCombo.Items.Count == 0)
        {
            StatusText.Text = "Nessun driver ASIO trovato: installa quello della tua scheda audio (o ASIO4ALL).";
            StatusText.Foreground = Brushes.Goldenrod;
        }
    }

    void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (engine.IsRunning) { StatusText.Text = "Spegni l'ampli prima di aggiornare i dispositivi."; return; }
        RefreshDevices();
    }

    void AsioPanel_Click(object sender, RoutedEventArgs e)
    {
        if (AsioDriverCombo.SelectedItem is not string drv) return;
        try { engine.ShowAsioPanel(drv); }
        catch (Exception ex) { ShowError(ex.Message); }
    }

    // ---------- Accensione ----------

    void Power_Click(object sender, RoutedEventArgs e)
    {
        if (engine.IsRunning)
        {
            if (recorder != null) _ = StopRecordingAsync();
            engine.Stop();
            UpdatePowerUi();
            StatusText.Text = "Spento";
            StatusText.Foreground = new SolidColorBrush(Color.FromRgb(0x8f, 0xbf, 0x8f));
            return;
        }

        try
        {
            if (DriverCombo.SelectedIndex == 1)
            {
                if (AsioDriverCombo.SelectedItem is not string drv) { ShowError("Scegli un driver ASIO."); return; }
                int inCh = Math.Max(0, AsioInCombo.SelectedIndex);
                int voiceCh = AsioVoiceCombo.SelectedIndex - 1;   // -1 = nessuna
                if (voiceCh == inCh) voiceCh = -1;
                int outOff = Math.Max(0, AsioOutCombo.SelectedIndex) * 2;
                engine.StartAsio(drv, inCh, voiceCh, outOff);
                config.AsioDriver = drv; config.AsioInput = inCh; config.AsioVoice = voiceCh; config.AsioOutput = outOff; config.Driver = "ASIO";
            }
            else
            {
                if (InputCombo.SelectedItem is not DeviceInfo inDev || OutputCombo.SelectedItem is not DeviceInfo outDev)
                { ShowError("Scegli un ingresso e un'uscita."); return; }
                int ch = InChannelCombo.SelectedIndex;
                if (inDev.Channels > 1 && ch == inDev.Channels) ch = -1; // "Somma"
                int lat = Latencies[Math.Max(0, LatencyCombo.SelectedIndex)];
                string? voiceId = null; int vch = 0;
                if (VoiceCombo.SelectedItem is DeviceInfo vd && vd.Channels > 0)
                {
                    voiceId = vd.Id;
                    vch = VoiceChannelCombo.SelectedIndex;
                    if (vd.Channels > 1 && vch == vd.Channels) vch = -1;
                    if (vd.Id == inDev.Id && vch == ch) { voiceId = null; } // stesso canale della chitarra: niente voce
                }
                engine.StartWasapi(inDev.Id, ch, voiceId, vch, outDev.Id, lat);
                config.WasapiInput = inDev.Id; config.WasapiOutput = outDev.Id;
                config.WasapiInputChannel = ch; config.LatencyMs = lat; config.Driver = "WASAPI";
                config.WasapiVoice = voiceId; config.WasapiVoiceChannel = vch;
            }
            if (string.IsNullOrWhiteSpace(LatencyCompBox.Text) || config.LatencyCompMs == null)
                LatencyCompBox.Text = engine.RoundTripMs.ToString("0");
            VoiceHint.Text = engine.HasVoice ? "" : "Scegli l'ingresso “Voce” nella barra in alto, poi riaccendi.";
            StatusText.Text = engine.Info;
            StatusText.Foreground = new SolidColorBrush(Color.FromRgb(0x8f, 0xdf, 0x8f));
        }
        catch (Exception ex)
        {
            ShowError("Impossibile avviare l'audio:\n" + ex.Message);
        }
        UpdatePowerUi();
    }

    void UpdatePowerUi()
    {
        bool on = engine.IsRunning;
        PowerButton.Content = on ? "■  SPEGNI" : "⏻  ACCENDI";
        PowerButton.Background = new SolidColorBrush(on ? Color.FromRgb(0x8a, 0x2a, 0x2a) : Color.FromRgb(0x2d, 0x5a, 0x2d));
        DriverCombo.IsEnabled = WasapiPanel.IsEnabled = AsioDriverCombo.IsEnabled =
            AsioInCombo.IsEnabled = AsioOutCombo.IsEnabled = AsioVoiceCombo.IsEnabled = RefreshButton.IsEnabled = !on;
    }

    // ---------- Meter ----------

    static double MeterPos(double lin) => Math.Clamp((DspUtil.LinToDb(lin) + 60) / 60, 0, 1);

    void OnTimer()
    {
        UpdateMeters();
        UpdateTransport();
        UpdateLyrics();
        UpdateRecordingUi();
        DrumGridControl.SetPlayStep(Player.IsPlaying && Player.Drums.Enabled && !Player.IsCountingIn ? Player.Drums.CurrentStep : -1);
        if (TunerPanel.Visibility == Visibility.Visible && ++tunerTick % 2 == 0) RunTuner();
    }

    // ---------- Registrazione ----------

    Recorder? recorder;
    bool loopBeforeRec;
    string recLabel = "";

    static string RecordingsDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "AmpliVirtuale", "Registrazioni");

    void Rec_Click(object sender, RoutedEventArgs e)
    {
        if (recorder != null) { _ = StopRecordingAsync(); return; }
        if (!engine.IsRunning) { ShowError("Accendi l'ampli prima di registrare."); return; }

        var src = (RecSource)Math.Max(0, RecSourceCombo.SelectedIndex);
        if ((src == RecSource.Voice || src == RecSource.GuitarAndVoice) && !engine.HasVoice)
        {
            ShowError("Per registrare la voce scegli un ingresso “Voce” nella barra in alto (un microfono o il secondo canale della scheda), poi spegni e riaccendi l'ampli.");
            return;
        }
        if (!double.TryParse(LatencyCompBox.Text, out double compMs)) compMs = engine.RoundTripMs;
        compMs = Math.Clamp(compMs, 0, 1000);
        LatencyCompBox.Text = compMs.ToString("0");

        double fs = chain.SampleRate;
        double start = Player.Position;
        if (Player.Duration > 0 && start >= Player.Duration - 0.05) start = 0;
        if (!double.IsNaN(Player.LoopA) && Player.Loop) start = Player.LoopA;

        bool countIn = CountInCheck.IsChecked == true;
        var drums = Player.Drums;
        double bar = drums.BarSeconds;
        if (drums.Pattern.BeatsPerBar < 3) bar *= 2;  // in 6/8 conto due battute
        double preRoll = countIn ? bar : 0;

        recLabel = src switch
        {
            RecSource.GuitarWet => "Chitarra",
            RecSource.GuitarDry => "Chitarra DI",
            RecSource.Voice => "Voce",
            _ => "Chitarra e voce",
        };
        bool stereo = src == RecSource.GuitarWet || src == RecSource.GuitarAndVoice;
        long pad = (long)Math.Round((start - compMs / 1000.0) * fs);

        try
        {
            Directory.CreateDirectory(RecordingsDir);
            string path = Path.Combine(RecordingsDir, $"{recLabel} {DateTime.Now:yyyy-MM-dd HH.mm.ss}.wav");
            recorder = new Recorder(path, (int)fs, stereo, pad);
        }
        catch (Exception ex) { ShowError("Impossibile creare il file di registrazione:\n" + ex.Message); recorder = null; return; }

        chain.RecordSource = src;
        loopBeforeRec = Player.Loop;
        Player.StartRecording(recorder, start, preRoll, countIn);
        RecButton.Content = "■  FERMA";
        RecButton.Background = new SolidColorBrush(Color.FromRgb(0x50, 0x10, 0x10));
        RecSourceCombo.IsEnabled = false;
        config.LatencyCompMs = compMs;
    }

    async Task StopRecordingAsync()
    {
        var rec = recorder;
        if (rec == null) return;
        recorder = null;
        Player.StopRecording();
        Player.Pause();
        Player.Loop = loopBeforeRec;
        RecButton.Content = "●  REGISTRA";
        RecButton.Background = new SolidColorBrush(Color.FromRgb(0x9a, 0x20, 0x20));
        RecSourceCombo.IsEnabled = true;
        RecStatus.Text = "Salvataggio…";

        double secs = rec.Seconds;
        bool overflow = rec.Overflow;
        try
        {
            await Task.Run(rec.Stop);
            if (secs < 0.2)
            {
                File.Delete(rec.FilePath);
                RecStatus.Text = "Registrazione annullata";
                return;
            }
            var t = await Task.Run(() => BackingTrack.Load(rec.FilePath, isRecording: true));
            t.Volume = 1.0;
            tracks.Add(t);
            RecStatus.Text = $"Salvata: {t.Name}";
            StatusText.Text = $"Registrazione salvata in {RecordingsDir}";
            if (overflow) ShowError("Il disco non ha tenuto il passo e alcuni campioni sono andati persi.");
        }
        catch (Exception ex)
        {
            ShowError("Errore nel salvataggio della registrazione:\n" + ex.Message);
            RecStatus.Text = "";
        }
    }

    void UpdateRecordingUi()
    {
        if (recorder != null)
        {
            if (Player.IsCountingIn) RecStatus.Text = "Conteggio…";
            else RecStatus.Text = $"● REC {BackingPlayer.FormatTime(recorder.Seconds)}";
            RecStatus.Foreground = (DateTime.Now.Millisecond < 500) ? Brushes.Red : new SolidColorBrush(Color.FromRgb(0xff, 0x80, 0x80));
        }
        double vp = chain.TakeVoicePeak();
        voiceLevel = Math.Max(vp, voiceLevel * 0.82);
        VoiceMeter.Value = MeterPos(voiceLevel);
        VoiceMeter.Foreground = voiceLevel > 0.7 ? Brushes.Orange : new SolidColorBrush(Color.FromRgb(0x3f, 0xd0, 0x6a));
    }

    double voiceLevel;

    void RecSourceCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (chain != null) chain.RecordSource = (RecSource)Math.Max(0, RecSourceCombo.SelectedIndex);
    }

    void VoiceGain_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        VoiceGainText.Text = $"{e.NewValue:+0;-0;0} dB";
        if (chain != null) chain.VoiceGainDb = e.NewValue;
    }

    void VoiceMonitor_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (chain != null) chain.VoiceMonitor = e.NewValue;
    }

    // ---------- Batteria ----------

    readonly List<DateTime> taps = new();

    void DrumsToggle_Changed(object sender, RoutedEventArgs e)
    {
        Player.Drums.Enabled = DrumsToggle.IsChecked == true;
        if (!Player.Drums.Enabled && !Player.HasTracks && Player.IsPlaying && recorder == null) Player.Stop();
    }

    void DrumStyleCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DrumStyleCombo.SelectedItem is not DrumPattern def) return;
        var p = def.Clone();
        if (config.DrumEdits.TryGetValue(def.Name, out var rows)) p.LoadRows(rows);
        Player.Drums.Pattern = p;
        DrumGridControl.Pattern = p;
        SetBpm(def.DefaultBpm);
    }

    void ResetPattern_Click(object sender, RoutedEventArgs e)
    {
        if (DrumStyleCombo.SelectedItem is not DrumPattern def) return;
        config.DrumEdits.Remove(def.Name);
        var p = def.Clone();
        Player.Drums.Pattern = p;
        DrumGridControl.Pattern = p;
    }

    void SetBpm(double bpm)
    {
        bpm = Math.Clamp(Math.Round(bpm), 40, 240);
        BpmSlider.Value = bpm;
        BpmText.Text = bpm.ToString("0");
        Player.Drums.Bpm = bpm;
    }

    void BpmSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (chain == null) return;
        BpmText.Text = e.NewValue.ToString("0");
        Player.Drums.Bpm = e.NewValue;
    }

    void BpmMinus_Click(object sender, RoutedEventArgs e) => SetBpm(BpmSlider.Value - 1);
    void BpmPlus_Click(object sender, RoutedEventArgs e) => SetBpm(BpmSlider.Value + 1);

    void Tap_Click(object sender, RoutedEventArgs e)
    {
        var now = DateTime.Now;
        if (taps.Count > 0 && (now - taps[^1]).TotalSeconds > 2) taps.Clear();
        taps.Add(now);
        if (taps.Count > 5) taps.RemoveAt(0);
        if (taps.Count >= 2)
        {
            double avg = (taps[^1] - taps[0]).TotalSeconds / (taps.Count - 1);
            SetBpm(60 / avg);
        }
    }

    void DrumVolume_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (chain != null) Player.Drums.Volume = e.NewValue;
    }

    void FillCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (chain != null) Player.Drums.Fill = FillCheck.IsChecked == true;
    }

    // ---------- Basi ----------

    static readonly string AudioFilter =
        "Basi musicali|*.mp3;*.wav;*.flac;*.m4a;*.aac;*.wma;*.ogg;*.aif;*.aiff;*.mid;*.midi;*.kar;*.rmi|MIDI e karaoke|*.mid;*.midi;*.kar;*.rmi|Tutti i file|*.*";

    void AddTracks_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = AudioFilter, Multiselect = true, Title = "Scegli le basi (anche più tracce insieme)" };
        if (dlg.ShowDialog(this) == true) _ = LoadTracksAsync(dlg.FileNames);
    }

    /// <summary>Ricarica le basi dell'ultima volta; dei MIDI solo le parti che non erano state tolte.</summary>
    Task RestoreTracksAsync()
    {
        var saved = config.BackingFiles.Select(s => s.Split('*', 2)).Where(s => File.Exists(s[0])).ToList();
        var files = saved.Select(s => s[0]).Distinct().ToArray();
        return LoadTracksAsync(files, quiet: true,
            keep: t => t.Part == null || saved.Any(s => s[0] == t.FilePath && (s.Length == 1 || s[1] == t.Part)));
    }

    async Task LoadTracksAsync(string[] files, bool quiet = false, Func<BackingTrack, bool>? keep = null)
    {
        if (files.Length == 0) return;
        var errors = new List<string>();
        foreach (var f in files)
        {
            loadingCount++;
            StatusText.Text = $"Caricamento di \"{Path.GetFileName(f)}\"…";
            StatusText.Foreground = Brushes.Goldenrod;
            try
            {
                foreach (var t in await Task.Run(() => BackingTrack.LoadAll(f)))
                    if (keep == null || keep(t)) tracks.Add(t);
            }
            catch (Exception ex) { errors.Add($"{Path.GetFileName(f)}: {ex.Message}"); }
            finally { loadingCount--; }
        }
        StatusText.Text = engine.IsRunning ? engine.Info : (tracks.Count > 0 ? "Basi pronte — accendi l'ampli per ascoltarle" : "Spento");
        StatusText.Foreground = new SolidColorBrush(Color.FromRgb(0x8f, 0xdf, 0x8f));
        if (errors.Count > 0 && !quiet) ShowError("Alcuni file non si possono aprire:\n\n" + string.Join("\n", errors));
    }

    void OnTracksChanged()
    {
        Player.SetTracks(tracks);
        lyrics = tracks.FirstOrDefault(t => t.Lyrics.Count > 0)?.Lyrics ?? [];
        LyricsPanel.Visibility = lyrics.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        DropHint.Visibility = tracks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClearAB();
    }

    void RemoveTrack_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is BackingTrack t) tracks.Remove(t);
    }

    void ClearTracks_Click(object sender, RoutedEventArgs e)
    {
        Player.Stop();
        tracks.Clear();
    }

    void Play_Click(object sender, RoutedEventArgs e) => TogglePlay();

    void TogglePlay()
    {
        if (recorder != null) { _ = StopRecordingAsync(); return; }
        if (!Player.CanPlay) { StatusText.Text = "Carica una base o accendi la batteria."; return; }
        if (Player.IsPlaying) { Player.Pause(); return; }
        if (!engine.IsRunning)
        {
            StatusText.Text = "Accendi l'ampli per sentire basi e batteria.";
            StatusText.Foreground = Brushes.Goldenrod;
        }
        Player.Play();
    }

    void Stop_Click(object sender, RoutedEventArgs e)
    {
        if (recorder != null) _ = StopRecordingAsync();
        Player.Stop();
    }

    void PosSlider_MouseDown(object sender, MouseButtonEventArgs e) => seeking = true;

    void PosSlider_MouseUp(object sender, MouseButtonEventArgs e)
    {
        seeking = false;
        Player.Seek(PosSlider.Value);
    }

    void LoopToggle_Changed(object sender, RoutedEventArgs e) => Player.Loop = LoopToggle.IsChecked == true;

    void SetA_Click(object sender, RoutedEventArgs e)
    {
        Player.LoopA = Player.Position;
        if (!double.IsNaN(Player.LoopB) && Player.LoopB <= Player.LoopA) Player.LoopB = double.NaN;
        UpdateAbText();
    }

    void SetB_Click(object sender, RoutedEventArgs e)
    {
        double p = Player.Position;
        if (double.IsNaN(Player.LoopA)) Player.LoopA = 0;
        if (p <= Player.LoopA) { StatusText.Text = "Il punto B deve venire dopo A."; return; }
        Player.LoopB = p;
        LoopToggle.IsChecked = true; // impostare B significa voler ripetere il tratto
        Player.Seek(Player.LoopA);
        UpdateAbText();
    }

    void ClearAB_Click(object sender, RoutedEventArgs e) => ClearAB();

    void ClearAB()
    {
        Player.LoopA = double.NaN;
        Player.LoopB = double.NaN;
        UpdateAbText();
    }

    void UpdateAbText()
    {
        double a = Player.LoopA, b = Player.LoopB;
        AbText.Text = double.IsNaN(a) ? "" :
            double.IsNaN(b) ? $"A {BackingPlayer.FormatTime(a)} → ?" :
            $"A {BackingPlayer.FormatTime(a)} → B {BackingPlayer.FormatTime(b)}";
    }

    void BackingVolume_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (engine != null) Player.Volume = e.NewValue;
    }

    void UpdateTransport()
    {
        double dur = Player.Duration, pos = Player.Position;
        PosSlider.Maximum = Math.Max(dur, 0.001);
        if (!seeking) PosSlider.Value = Math.Min(pos, PosSlider.Maximum);
        double shown = seeking ? PosSlider.Value : pos;
        TimeText.Text = dur > 0
            ? $"{BackingPlayer.FormatTime(shown)} / {BackingPlayer.FormatTime(dur)}"
            : BackingPlayer.FormatTime(shown);
        PlayButton.Content = DrumPlayButton.Content = Player.IsPlaying ? "❚❚" : "▶";
    }

    /// <summary>Mostra la riga da cantare, con le sillabe già cantate colorate, e quella successiva.</summary>
    void UpdateLyrics()
    {
        if (lyrics.Count == 0) return;
        double pos = seeking ? PosSlider.Value : Player.Position;

        // finita una riga, la successiva sale poco prima di iniziare
        int i = 0;
        while (i + 1 < lyrics.Count && pos >= lyrics[i + 1].Start - 0.3) i++;

        string sung = "", rest = "";
        foreach (var s in lyrics[i].Syllables)
            if (s.Time <= pos) sung += s.Text; else rest += s.Text;
        if (LyricSung.Text != sung) LyricSung.Text = sung;
        if (LyricRest.Text != rest) LyricRest.Text = rest;
        string next = i + 1 < lyrics.Count ? lyrics[i + 1].Text.Trim() : "";
        if (LyricNext.Text != next) LyricNext.Text = next;
    }

    void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files) _ = LoadTracksAsync(files);
    }

    void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && Keyboard.FocusedElement is not TextBox)
        {
            TogglePlay();
            e.Handled = true;
        }
    }

    // ---------- Accordatore ----------

    void TunerToggle_Changed(object sender, RoutedEventArgs e)
    {
        bool on = TunerToggle.IsChecked == true;
        TunerPanel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        chain.TunerActive = on;
        chain.MuteGuitar = on && TunerMuteCheck.IsChecked == true;
        lastNote = -1;
        Tuner.Clear(engine.IsRunning ? "Suona una corda" : "Accendi l'ampli per usare l'accordatore");
    }

    void TunerMute_Changed(object sender, RoutedEventArgs e)
    {
        if (chain != null) chain.MuteGuitar = TunerToggle.IsChecked == true && TunerMuteCheck.IsChecked == true;
    }

    void RunTuner()
    {
        if (!engine.IsRunning) return;
        chain.CopyTunerSamples(tunerSamples);
        double f = pitch.Detect(tunerSamples, chain.SampleRate);
        if (f > 0)
        {
            double a4 = 430 + Math.Max(0, A4Combo.SelectedIndex);
            double midi = 69 + 12 * Math.Log2(f / a4);
            int note = (int)Math.Round(midi);
            double cents = (midi - note) * 100;
            smoothCents = note == lastNote ? smoothCents * 0.6 + cents * 0.4 : cents;
            lastNote = note;
            lastPitchTime = DateTime.Now;

            int pc = ((note % 12) + 12) % 12;
            int octave = note / 12 - 1;
            string info = $"{f:0.0} Hz   ·   {smoothCents:+0;-0;0} cent";
            var str = GuitarStrings.FirstOrDefault(s => s.Midi == note);
            if (str.Name != null) info += "   ·   " + str.Name;
            Tuner.Show(NoteNames[pc], $"{Solfege[pc]} {octave}", smoothCents, info);
        }
        else if ((DateTime.Now - lastPitchTime).TotalSeconds > 1.5)
        {
            lastNote = -1;
            Tuner.Clear();
        }
    }

    void UpdateMeters()
    {
        float ip = chain.TakeInputPeak(), op = chain.TakeOutputPeak();
        inLevel = Math.Max(ip, inLevel * 0.82);
        outLevel = Math.Max(op, outLevel * 0.82);
        InMeter.Value = MeterPos(inLevel);
        OutMeter.Value = MeterPos(outLevel);
        if (ip >= 0.98f) clipHold = 30;
        ClipLed.Fill = clipHold-- > 0 ? Brushes.Red : new SolidColorBrush(Color.FromRgb(0x3a, 0x0d, 0x0d));
        InMeter.Foreground = inLevel > 0.7 ? Brushes.Orange : new SolidColorBrush(Color.FromRgb(0x3f, 0xd0, 0x6a));
    }

    // ---------- Preset ----------

    void ReloadPresets(string? select)
    {
        presets = PresetStore.LoadAll();
        loadingPreset = true;
        PresetCombo.ItemsSource = presets;
        PresetCombo.SelectedIndex = select == null ? -1 : presets.FindIndex(p => p.Name == select);
        loadingPreset = false;
    }

    void PresetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loadingPreset || PresetCombo.SelectedItem is not PresetEntry p) return;
        settings.CopySoundFrom(p.Settings);
        PresetName.Text = p.BuiltIn ? "" : p.Name;
    }

    void SavePreset_Click(object sender, RoutedEventArgs e)
    {
        string name = PresetStore.SafeName(PresetName.Text);
        if (name.Length == 0) { ShowError("Scrivi un nome per il preset."); return; }
        PresetStore.Save(name, settings);
        ReloadPresets(name);
        StatusText.Text = $"Preset \"{name}\" salvato";
    }

    void DeletePreset_Click(object sender, RoutedEventArgs e)
    {
        if (PresetCombo.SelectedItem is not PresetEntry p) return;
        if (p.BuiltIn) { ShowError("I preset di fabbrica non si possono eliminare."); return; }
        if (MessageBox.Show(this, $"Eliminare il preset \"{p.Name}\"?", "Elimina preset",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        PresetStore.Delete(p.Name);
        ReloadPresets(null);
    }

    // ---------- Chiusura ----------

    void OnClosing(object? sender, CancelEventArgs e)
    {
        string? closedRecording = null;
        meterTimer.Stop();
        deviceTimer.Stop();
        deviceWatcher.Dispose();
        if (recorder != null)
        {
            // chiude il file in modo pulito: la ripresa resta nella cartella delle registrazioni
            var rec = recorder; recorder = null;
            Player.StopRecording();
            try { rec.Stop(); closedRecording = rec.FilePath; } catch { }
        }
        engine.Dispose();
        config.Driver = DriverCombo.SelectedIndex == 1 ? "ASIO" : "WASAPI";
        config.LastSound = settings.Clone();
        config.BackingFiles = tracks.Select(t => t.SavedAs).ToList();
        if (closedRecording != null) config.BackingFiles.Add(closedRecording);
        config.BackingVolume = BackingVolume.Value;
        config.A4 = 430 + Math.Max(0, A4Combo.SelectedIndex);
        config.VoiceGainDb = VoiceGainSlider.Value;
        config.VoiceMonitor = VoiceMonitorSlider.Value;
        config.RecSource = Math.Max(0, RecSourceCombo.SelectedIndex);
        config.CountIn = CountInCheck.IsChecked == true;
        if (double.TryParse(LatencyCompBox.Text, out double comp)) config.LatencyCompMs = comp;
        config.DrumsOn = DrumsToggle.IsChecked == true;
        config.DrumStyle = Player.Drums.Pattern.Name;
        config.Bpm = BpmSlider.Value;
        config.DrumVolume = DrumVolumeSlider.Value;
        config.DrumFill = FillCheck.IsChecked == true;
        try { PresetStore.SaveConfig(config); } catch { }
    }

    void ShowError(string msg) => MessageBox.Show(this, msg, "Amplificatore Virtuale", MessageBoxButton.OK, MessageBoxImage.Warning);
}
