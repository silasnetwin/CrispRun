namespace CrispRun;

internal static class LaunchSound
{
    private const uint SND_ASYNC = 0x0001;
    private const uint SND_MEMORY = 0x0004;
    private const uint SND_NODEFAULT = 0x0002;

    private static byte[]? _wav;

    [System.Runtime.InteropServices.DllImport("winmm.dll")]
    private static extern bool PlaySound(byte[]? pszSound, IntPtr hmod, uint fdwSound);

    public static void Play()
    {
        try
        {
            _wav ??= CreateSoftGlassPopWav();
            if (_wav == null) return;
            PlaySound(_wav, IntPtr.Zero, SND_ASYNC | SND_MEMORY | SND_NODEFAULT);
        }
        catch
        {
            // ignore sound errors
        }
    }

    // Procedurally generated "Soft Glass Pop" (16-bit PCM WAV, 44.1 kHz, mono, ~65 ms).
    // 0 external files / clean-room: warm 520->680 Hz glide + 1040 Hz harmonic at 25%,
    // 3 ms soft fade-in, velvety exponential fade-out, ~35% overall volume.
    private static byte[] CreateSoftGlassPopWav()
    {
        const int sampleRate = 44100;
        const double durationSec = 0.065;
        const int sampleCount = (int)(sampleRate * durationSec); // 2866 samples
        const short channels = 1;
        const short bitsPerSample = 16;
        const short blockAlign = channels * (bitsPerSample / 8);
        const int byteRate = sampleRate * blockAlign;
        int dataSize = sampleCount * blockAlign;

        byte[] bytes = new byte[44 + dataSize];
        using (var ms = new MemoryStream(bytes))
        using (var bw = new BinaryWriter(ms))
        {
            // WAV header
            bw.Write([(byte)'R', (byte)'I', (byte)'F', (byte)'F']);
            bw.Write(36 + dataSize);
            bw.Write([(byte)'W', (byte)'A', (byte)'V', (byte)'E']);
            bw.Write([(byte)'f', (byte)'m', (byte)'t', (byte)' ']);
            bw.Write(16);              // PCM fmt chunk size
            bw.Write((short)1);        // PCM
            bw.Write(channels);
            bw.Write(sampleRate);
            bw.Write(byteRate);
            bw.Write(blockAlign);
            bw.Write(bitsPerSample);
            bw.Write([(byte)'d', (byte)'a', (byte)'t', (byte)'a']);
            bw.Write(dataSize);

            const double baseFreqStart = 520.0;
            const double baseFreqEnd = 680.0;
            const double glideSec = 0.025;
            const double harmonicFreq = 1040.0;
            const double harmonicLevel = 0.25;
            const double fadeInSec = 0.003;
            const double volume = 0.35;

            double phaseBase = 0.0;
            double phaseHarmonic = 0.0;

            for (int i = 0; i < sampleCount; i++)
            {
                double t = (double)i / sampleRate;

                // Smooth pitch glide 520 -> 680 Hz over first 25 ms, then hold.
                double glideT = Math.Clamp(t / glideSec, 0.0, 1.0);
                // Smoothstep for a natural, non-linear glide.
                double glideSmooth = glideT * glideT * (3.0 - 2.0 * glideT);
                double freq = baseFreqStart + (baseFreqEnd - baseFreqStart) * glideSmooth;

                phaseBase += 2.0 * Math.PI * freq / sampleRate;
                phaseHarmonic += 2.0 * Math.PI * harmonicFreq / sampleRate;
                // Keep phases bounded.
                if (phaseBase > 1_000_000.0) phaseBase %= (2.0 * Math.PI);
                if (phaseHarmonic > 1_000_000.0) phaseHarmonic %= (2.0 * Math.PI);

                double sample = Math.Sin(phaseBase) + harmonicLevel * Math.Sin(phaseHarmonic);
                // Normalize combined amplitude (1 + 0.25) so we don't clip before volume.
                sample /= (1.0 + harmonicLevel);

                // Envelope: 3 ms gentle fade-in + velvety exponential fade-out over 60 ms.
                double env;
                if (t < fadeInSec)
                {
                    // Smooth fade-in (sine ease) to avoid clicks.
                    double inT = t / fadeInSec;
                    env = Math.Sin(inT * Math.PI * 0.5);
                }
                else
                {
                    // Exponential fade-out over the remaining ~60 ms.
                    double outT = (t - fadeInSec) / (durationSec - fadeInSec);
                    // Fast then velvety tail: exp curve shaped to be near-silent at end.
                    env = Math.Exp(-5.2 * outT);
                }

                double value = sample * env * volume;
                // Soft clip safety (shouldn't trigger at 35% but keeps it clean).
                value = Math.Clamp(value, -1.0, 1.0);

                short pcm = (short)Math.Round(value * short.MaxValue);
                bw.Write(pcm);
            }
        }

        return bytes;
    }
}
