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
            _wav ??= LoadWav();
            if (_wav == null) return;
            PlaySound(_wav, IntPtr.Zero, SND_ASYNC | SND_MEMORY | SND_NODEFAULT);
        }
        catch
        {
            // ignore sound errors
        }
    }

    private static byte[]? LoadWav()
    {
        try
        {
            using var stream = typeof(LaunchSound).Assembly.GetManifestResourceStream("CrispRun.Assets.Sounds.launch.wav");
            if (stream == null) return null;
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            return ms.ToArray();
        }
        catch
        {
            return null;
        }
    }
}
