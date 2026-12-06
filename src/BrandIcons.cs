using System.Reflection;

namespace CrispRun;

internal static class BrandIcons
{
    public static readonly Bitmap? Google = Load("CrispRun.Assets.Icons.google.png");
    public static readonly Bitmap? YouTube = Load("CrispRun.Assets.Icons.youtube.png");
    public static readonly Bitmap? GitHub = Load("CrispRun.Assets.Icons.github.png");

    private static Bitmap? Load(string name)
    {
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
            if (stream == null) return null;
            using var img = Image.FromStream(stream);
            return new Bitmap(img);
        }
        catch
        {
            return null;
        }
    }
}
