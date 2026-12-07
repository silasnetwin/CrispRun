using System.Collections.Concurrent;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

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
                // 1) Best quality: shell image factory (works for files, lnk, shell:AppsFolder, UWP)
                var bmp = TryShellImageFactory(key, 48);
                if (bmp != null) return bmp;

                // 2) For .lnk files, try resolving target/icon location
                if (key.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && File.Exists(key))
                {
                    var (target, iconLocation, iconIndex) = ResolveShortcut(key);
                    if (!string.IsNullOrWhiteSpace(iconLocation))
                    {
                        bmp = TryExtractIconFromLocation(ExpandEnv(iconLocation!), iconIndex, 48);
                        if (bmp != null) return bmp;
                    }
                    if (!string.IsNullOrWhiteSpace(target))
                    {
                        var t = ExpandEnv(target!);
                        bmp = TryShellImageFactory(t, 48);
                        if (bmp != null) return bmp;
                        if (File.Exists(t))
                        {
                            using var ico = Icon.ExtractAssociatedIcon(t);
                            if (ico != null) return ico.ToBitmap();
                        }
                    }
                }

                // 3) SHGetFileInfo
                bmp = TryShGetFileInfo(key);
                if (bmp != null) return bmp;

                // 4) ExtractAssociatedIcon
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

    private static Bitmap? TryShellImageFactory(string path, int size)
    {
        try
        {
            var iid = new Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"); // IShellItemImageFactory
            int hr = SHCreateItemFromParsingName(path, IntPtr.Zero, iid, out var factory);
            if (hr != 0 || factory == null) return null;
            try
            {
                var sz = new SIZE { cx = size, cy = size };
                // SIIGBF_ICONONLY = 0x00000004, SIIGBF_BIGGERSIZEOK = 0x00000001
                hr = factory.GetImage(sz, 0x00000005, out IntPtr hbm);
                if (hr != 0 || hbm == IntPtr.Zero) return null;
                try
                {
                    using var bmp = Image.FromHbitmap(hbm);
                    // Clone to detach from HBITMAP
                    return new Bitmap(bmp);
                }
                finally
                {
                    DeleteObject(hbm);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(factory);
            }
        }
        catch { }
        return null;
    }

    private static Bitmap? TryShGetFileInfo(string path)
    {
        try
        {
            var sh = new NativeMethods.SHFILEINFO();
            uint flags = NativeMethods.SHGFI_ICON | NativeMethods.SHGFI_LARGEICON;
            IntPtr result = NativeMethods.SHGetFileInfo(path, 0, ref sh, (uint)Marshal.SizeOf(sh), flags);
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
        }
        catch { }
        return null;
    }

    private static Bitmap? TryExtractIconFromLocation(string iconLocation, int iconIndex, int size)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(iconLocation)) return null;
            iconLocation = iconLocation.Trim().Trim('"');
            if (!File.Exists(iconLocation)) return null;

            // Try ExtractIconEx for better size control
            IntPtr[] large = new IntPtr[1];
            IntPtr[] small = new IntPtr[1];
            uint count = ExtractIconEx(iconLocation, iconIndex, large, small, 1);
            try
            {
                IntPtr hIcon = large[0] != IntPtr.Zero ? large[0] : small[0];
                if (hIcon == IntPtr.Zero) return null;
                using var icon = (Icon)Icon.FromHandle(hIcon).Clone();
                return icon.ToBitmap();
            }
            finally
            {
                if (large[0] != IntPtr.Zero) DestroyIconPInvoke(large[0]);
                if (small[0] != IntPtr.Zero) DestroyIconPInvoke(small[0]);
            }
        }
        catch { }
        return null;
    }

    private static (string? target, string? iconLocation, int iconIndex) ResolveShortcut(string lnkPath)
    {
        try
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return (null, null, 0);
            dynamic? shell = null;
            dynamic? shortcut = null;
            try
            {
                shell = Activator.CreateInstance(shellType);
                if (shell == null) return (null, null, 0);
                shortcut = shell.CreateShortcut(lnkPath);
                string? target = shortcut?.TargetPath as string;
                string? iconLocRaw = shortcut?.IconLocation as string;

                string? iconLoc = null;
                int iconIndex = 0;
                if (!string.IsNullOrWhiteSpace(iconLocRaw))
                {
                    // format: "path,index"
                    var parts = iconLocRaw.Split(',');
                    iconLoc = parts[0];
                    if (parts.Length > 1 && int.TryParse(parts[1].Trim(), out int idx))
                        iconIndex = idx;
                }

                // If icon location is empty or points to nowhere, ignore it
                if (string.IsNullOrWhiteSpace(iconLoc) || iconLoc == ",0")
                    iconLoc = null;

                return (target, iconLoc, iconIndex);
            }
            finally
            {
                if (shortcut != null) Marshal.FinalReleaseComObject(shortcut);
                if (shell != null) Marshal.FinalReleaseComObject(shell);
            }
        }
        catch { }
        return (null, null, 0);
    }

    private static string ExpandEnv(string s)
    {
        try { return Environment.ExpandEnvironmentVariables(s); } catch { return s; }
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

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE { public int cx; public int cy; }

    [ComImport]
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(SIZE size, int flags, out IntPtr phbm);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(
        [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
        IntPtr pbc,
        [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory ppv);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconEx(string lpszFile, int nIconIndex, IntPtr[] phiconLarge, IntPtr[] phiconSmall, uint nIcons);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIconPInvoke(IntPtr hIcon);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);
}

// Alias for DestroyIconPInvoke used above (keeps code explicit)
internal static partial class IconCacheCompat { }
