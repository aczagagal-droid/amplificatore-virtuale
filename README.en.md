# Amplificatore Virtuale (Virtual Guitar Amp)

[Italiano](README.md) · **English**

An electric guitar amplifier in your PC, with pedalboard, backing tracks, drums and recording. Free, for
Windows.

**[⬇️ Download the latest version](../../releases/latest)**

![The program window](immagini/finestra.png)

**Note:** the interface is in Italian. Button names are given below as they appear on screen.

## Features
- **5 amps**: American clean, British class A, British crunch, high gain and vintage combo.
- **Pedalboard**: noise gate, compressor, wah (with auto mode), overdrive, phaser, chorus, tremolo, delay
  and reverb.
- **Backing tracks**: load MP3, WAV, FLAC, M4A and WMA, also as separate tracks, with A-B loop for
  practice.
- **MIDI and karaoke**: load MIDI and KAR files, split into drums, bass, guitars and other instruments, with
  lyrics highlighted in time.
- **Built-in drums**: 13 styles with an editable grid, always in time with the backing tracks.
- **Recording** of guitar and voice to WAV.
- Chromatic **tuner**.
- Factory presets and your own.

## Installation
1. Download the zip from the [Releases](../../releases/latest) page and unzip it.
2. Run `AmpliVirtuale.exe`. Nothing else to install.

You need 64-bit Windows 10 or 11. The exe is not digitally signed, so Windows may show "Windows protected
your PC": click "More info", then "Run anyway".

## Connecting the guitar
- **Recommended:** a USB audio interface with an instrument (Hi-Z) input and an **ASIO** driver. Latency
  is a few milliseconds.
- **Without an interface:** a jack-to-USB guitar cable with **WASAPI**. Latency is about 20–40 ms and you
  will notice it.
- The PC's microphone input is not recommended: the sound is dull and noisy.

**Use headphones and start with the volume low.** PC speakers can cause feedback.

Then choose input (**Chitarra**) and output (**Uscita**) in the top bar and press **ACCENDI** (power on).
Set the gain on your audio interface so that the INGRESSO (input) meter reaches orange on hard strums
without lighting the red LED.

## Backing tracks
Press «Aggiungi basi…» or drag files onto the window. You can load a full backing track or separate ones
(drums, bass, keyboards): they play in sync, each with its own volume and mute. Space bar = Play/Pause.
Tracks are reloaded at the next start. The amp must be on, because the sound goes through the same driver.

### MIDI and KAR
Each file is split into up to four tracks: drums (**Batteria**), bass (**Basso**), guitars (**Chitarre**)
and other instruments (**Altri strumenti**). To play the guitar part yourself, mute («Muto») "Chitarre". If
the file contains lyrics, they appear below the tracks. The split follows the instruments set in the file.
The sounds are the General MIDI ones already included in Windows.

## Bluetooth headphones
They are fine for listening to backing tracks, but they delay the sound: to play, use speakers or wired
headphones. Do not choose their microphone as the input, because playback quality can drop a lot.

## Drums
Rock, Pop, Funk, Blues shuffle, Hard rock, Metal, Punk, Reggae, Bossa nova, Disco, 6/8 ballad, Jazz swing
and Metronome. 40 to 240 BPM, with "Tap", and a fill every 4 bars.

On the grid: click = hit, Shift+click = soft hit, right click = accent. Changes are remembered for each
style. The sounds are synthesized, with no samples to download.

## Recording
**● REGISTRA** (record) starts from the current position, or from the start of the A-B loop, with a
one-bar count-in. You can record guitar with effects, dry guitar (DI), voice, or guitar and voice. The WAV
file goes to `AmpliVirtuale\Registrazioni` in your Music folder and is added to the tracks right away.

- **Voice:** choose a second input (**Voce**) in the top bar, then power on. «Ascolto in cuffia» sets how
  loud you hear yourself.
- **Latency compensation** («Compensa latenza»): if recordings sound late against the track, raise the
  value; if early, lower it.

## Signal chain
Noise gate → Compressor → Wah → Overdrive → Phaser → **Amp** → **Cabinet** → Chorus → Tremolo → Delay →
Reverb → Volume → + Backing tracks → Limiter

Presets and settings are stored in `%AppData%\AmpliVirtuale`.

## For developers
C# / WPF / .NET 10. With the .NET 10 SDK installed: `dotnet run -c Release`.

- `Dsp/`: filters, effects, amp, cabinet, drums and signal chain
- `Audio/`: WASAPI, ASIO, backing tracks, MIDI/KAR and recording
- `UI/`: knobs, drum grid and tuner
- `Presets/`: presets and settings

## License
MIT, see [LICENSE](LICENSE). It uses NAudio, MeltySynth and .NET, see
[THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt). ASIO is a trademark of Steinberg Media Technologies
GmbH.
