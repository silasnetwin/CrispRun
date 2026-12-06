using System.Collections.Concurrent;
using System.Drawing;
using System.Runtime.InteropServices;

namespace CrispRun;

internal static class IconCache
{
    private static readonly ConcurrentDictionary<string, Bitmap?> _cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Bitmap _fallback = CreateFallback();

    public static Bitmap Get(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return _fallback;
        return _cache.GetOrAdd(path, key =>
        {
            try
            {
                // For shell:AppsFolder items, try SHGetFileInfo directly
                var sh = new NativeMethods.SHFILEINFO();
                uint flags = NativeMethods.SHGFI_ICON | NativeMethods.SHGFI_LARGEICON;
                IntPtr result = NativeMethods.SHGetFileInfo(key, 0, ref sh, (uint)Marshal.SizeOf(sh), flags);
                if (result != IntPtr.Zero && sh.hIcon != IntPtr.Zero)
                {
                    try
                    {
                        using var icon = (Icon)Icon.FromHandle(sh.hIcon).Clone();
                        return icon.ToBitmap();
                    }
                    finally
                    {
                        NativeMethods.DestroyIcon(sh.hIcon);
                    }
                }

                // Fallback: try extracting associated icon
                if (File.Exists(key))
                {
                    using var icon = Icon.ExtractAssociatedIcon(key);
                    if (icon != null) return icon.ToBitmap();
                }
            }
            catch { }
            return null;
        }) ?? _fallback;
    }

    private static Bitmap CreateFallback()
    {
        var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        using var brush = new SolidBrush(Color.FromArgb(60, 100, 140, 170));
        g.FillEllipse(brush, 4, 4, 24, 24);
        using var pen = new Pen(Color.FromArgb(180, 103, 232, 249), 2f);
        g.DrawEllipse(pen, 10, 9, 10, 10);
        g.DrawLine(pen, 18.5f, 17.5f, 23f, 22f);
        return bmp;
    }
}
