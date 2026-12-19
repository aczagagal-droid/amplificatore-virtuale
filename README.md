# Amplificatore Virtuale

**Italiano** · [English](README.en.md)

Un amplificatore per chitarra elettrica nel PC, con pedaliera, basi musicali, batteria e registrazione.
Gratuito, per Windows.

**[⬇️ Scarica l'ultima versione](../../releases/latest)**

![La finestra del programma](immagini/finestra.png)

## Cosa fa
- **5 ampli**: pulito americano, classe A britannico, crunch britannico, alto guadagno e combo vintage.
- **Pedaliera**: noise gate, compressore, wah (anche automatico), overdrive, phaser, chorus, tremolo,
  delay e riverbero.
- **Basi musicali**: carica MP3, WAV, FLAC, M4A e WMA, anche come tracce separate, con loop A-B per
  esercitarti.
- **MIDI e karaoke**: carica file MIDI e KAR, divisi in batteria, basso, chitarre e altri strumenti, con il
  testo che si colora a tempo.
- **Batteria integrata**: 13 stili con griglia modificabile, sempre a tempo con le basi.
- **Registrazione** di chitarra e voce in WAV.
- **Accordatore** cromatico.
- Preset pronti e preset tuoi.

## Installazione
1. Scarica lo zip dalla pagina [Releases](../../releases/latest) e decomprimilo.
2. Avvia `AmpliVirtuale.exe`. Non serve installare altro.

Serve Windows 10 o 11 a 64 bit. L'exe non è firmato digitalmente, quindi Windows può mostrare «Windows
ha protetto il PC»: premi «Ulteriori informazioni» e poi «Esegui comunque».

## Collegare la chitarra
- **Consigliato:** una scheda audio USB con ingresso strumento (Hi-Z) e driver **ASIO**. La latenza è di
  pochi millisecondi.
- **Senza scheda:** un cavo jack → USB per chitarra con **WASAPI**. La latenza è circa 20–40 ms e si
  sente.
- L'ingresso microfono del PC è sconsigliato: il suono è spento e rumoroso.

**Usa le cuffie e parti con il volume basso.** Con le casse del PC rischi il fischio (feedback).

Poi scegli ingresso e uscita nella barra in alto e premi **ACCENDI**. Regola il guadagno della scheda
audio in modo che la barra INGRESSO arrivi in zona arancione sulle pennate forti, senza accendere la
spia rossa.

## Basi musicali
Premi «Aggiungi basi…» o trascina i file sulla finestra. Puoi caricare una base completa o tracce
separate (batteria, basso, tastiere): suonano sincronizzate, ognuna con volume e muto. Barra spaziatrice
= Play/Pausa. Le basi vengono ricaricate al prossimo avvio. Serve l'ampli acceso, perché l'audio esce
dallo stesso driver.

### MIDI e KAR
Ogni file viene diviso in un massimo di quattro tracce: batteria, basso, chitarre e altri strumenti. Per
suonare tu la parte di chitarra, metti in muto «Chitarre». Se il file contiene il testo, compare sotto le
basi. La divisione segue gli strumenti indicati nel file. I suoni sono quelli General MIDI già presenti in
Windows.

## Cuffie Bluetooth
Vanno bene per ascoltare le basi, ma ritardano il suono: per suonare usa casse o cuffie con il filo. Non
scegliere il loro microfono come ingresso, perché la qualità dell'ascolto può peggiorare molto.

## Batteria
Rock, Pop, Funk, Blues shuffle, Hard rock, Metal, Punk, Reggae, Bossa nova, Disco, Ballata 6/8, Jazz
swing e Metronomo. BPM da 40 a 240, anche con «Tap», e un fill ogni 4 battute.

Nella griglia: clic = colpo, Shift+clic = colpo leggero, clic destro = accento. Le modifiche vengono
ricordate per ogni stile. I suoni sono sintetizzati, senza campioni da scaricare.

## Registrazione
**● REGISTRA** parte dal punto attuale, o dall'inizio del loop A-B, con una battuta di conteggio. Puoi
registrare chitarra con effetti, chitarra pulita (DI), voce, oppure chitarra e voce. Il file WAV va in
`Musica\AmpliVirtuale\Registrazioni` e viene aggiunto subito alle basi.

- **Voce:** scegli un secondo ingresso nella barra in alto, poi accendi. «Ascolto in cuffia» regola
  quanto ti senti.
- **Compensa latenza:** se le riprese suonano in ritardo sulla base aumenta il valore, se sono in
  anticipo diminuiscilo.

## Catena del segnale
Noise gate → Compressore → Wah → Overdrive → Phaser → **Ampli** → **Cassa** → Chorus → Tremolo → Delay →
Riverbero → Volume → + Basi → Limitatore

Preset e configurazione stanno in `%AppData%\AmpliVirtuale`.

## Per chi programma
C# / WPF / .NET 10. Con l'SDK di .NET 10 installato: `dotnet run -c Release`.

- `Dsp/`: filtri, effetti, ampli, cassa, batteria e catena del segnale
- `Audio/`: WASAPI, ASIO, basi, MIDI/KAR e registrazione
- `UI/`: manopole, griglia della batteria e accordatore
- `Presets/`: preset e configurazione

## Licenza
MIT, vedi [LICENSE](LICENSE). Usa NAudio, MeltySynth e .NET, vedi [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
ASIO è un marchio di Steinberg Media Technologies GmbH.
