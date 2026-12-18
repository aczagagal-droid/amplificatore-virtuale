namespace AmpliVirtuale.Dsp;

/// <summary>Rilevamento dell'altezza con l'algoritmo YIN (de Cheveigné &amp; Kawahara).</summary>
public sealed class PitchDetector
{
    float[] dec = new float[2048];
    double[] cmnd = new double[1024];

    /// <returns>Frequenza in Hz, oppure 0 se il segnale è troppo debole o non intonato.</returns>
    public double Detect(float[] x, double fs)
    {
        // Decimazione 2:1 (la media fa anche da passa-basso): metà del calcolo, stessa precisione.
        int n = x.Length / 2;
        if (dec.Length < n) dec = new float[n];
        double mean = 0;
        for (int i = 0; i < n; i++) { dec[i] = (x[2 * i] + x[2 * i + 1]) * 0.5f; mean += dec[i]; }
        mean /= n;
        double rms = 0;
        for (int i = 0; i < n; i++) { dec[i] -= (float)mean; rms += dec[i] * dec[i]; }
        rms = Math.Sqrt(rms / n);
        if (rms < 0.002) return 0;

        double rate = fs / 2;
        int w = n / 2;
        int tauMin = Math.Max(2, (int)(rate / 1500));
        int tauMax = Math.Min(w - 2, (int)(rate / 50));
        if (cmnd.Length < tauMax + 2) cmnd = new double[tauMax + 2];

        cmnd[0] = 1;
        double running = 0;
        for (int tau = 1; tau <= tauMax + 1; tau++)
        {
            double sum = 0;
            for (int j = 0; j < w; j++) { double d = dec[j] - dec[j + tau]; sum += d * d; }
            running += sum;
            cmnd[tau] = running > 0 ? sum * tau / running : 1;
        }

        int best = -1;
        for (int tau = tauMin; tau <= tauMax; tau++)
        {
            if (cmnd[tau] < 0.15)
            {
                while (tau + 1 <= tauMax && cmnd[tau + 1] < cmnd[tau]) tau++;
                best = tau;
                break;
            }
        }
        if (best < 0)
        {
            double min = double.MaxValue;
            for (int tau = tauMin; tau <= tauMax; tau++) if (cmnd[tau] < min) { min = cmnd[tau]; best = tau; }
            if (min > 0.35) return 0;
        }

        double t = best;
        if (best > 1 && best < tauMax + 1)
        {
            double a = cmnd[best - 1], b = cmnd[best], c = cmnd[best + 1];
            double den = a - 2 * b + c;
            if (Math.Abs(den) > 1e-12) t = best + 0.5 * (a - c) / den;
        }
        return rate / t;
    }
}
