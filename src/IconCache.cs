using System.Collections.Concurrent;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace CrispRun;

internal static class IconCache
{
    private const int MaxEntries = 40;

    private static readonly Dictionary<string, Bitmap?> _cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly LinkedList<string> _lru = new();
    private static readonly object _lock = new();
    private static readonly HashSet<string> _loading = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Bitmap _fallback = CreateFallback();
    private static long _generation;

    /// <summary>Raised (on a background thread) after an icon finished loading.</summary>
    public static event Action<string>? IconLoaded;

    /// <summary>Returns the icon immediately if cached; otherwise starts a background load and returns null.</summary>
    public static Bitmap? Get(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return _fallback;

        lock (_lock)
        {
            if (_cache.TryGetValue(path, out var cached))
            {
                Touch(path);
                return cached ?? _fallback;
            }
        }

        QueueLoad(path);
        return null;
    }

    /// <summary>Clears all cached icons and disposes bitmaps. Keeps the fallback.</summary>
    public static void Clear()
    {
        List<Bitmap?> toDispose;
        lock (_lock)
        {
            _generation++;
            toDispose = new List<Bitmap?>(_cache.Count);
            foreach (var bmp in _cache.Values)
            {
                if (bmp != null && !ReferenceEquals(bmp, _fallback))
                    toDispose.Add(bmp);
            }
            _cache.Clear();
            _lru.Clear();
            _loading.Clear();
        }

        foreach (var bmp in toDispose)
        {
            try { bmp?.Dispose(); } catch { }
        }
    }

    private static void QueueLoad(string path)
    {
        long gen;
        lock (_lock)
        {
            if (_cache.ContainsKey(path)) return;
            if (!_loading.Add(path)) return;
            gen = _generation;
        }

        _ = Task.Run(() =>
        {
            Bitmap? bmp = null;
            try { bmp = Load(path); } catch { }

            bool loaded = false;
            lock (_lock)
            {
                _loading.Remove(path);
                // If cache was cleared while loading, drop the result to keep tray idle lean.
                if (gen != _generation)
                {
                    try { bmp?.Dispose(); } catch { }
                    return;
                }

                if (!_cache.ContainsKey(path))
                {
                    _cache[path] = bmp;
                    _lru.AddFirst(path);
                    TrimLocked();
                    loaded = true;
                }
                else
                {
                    try { bmp?.Dispose(); } catch { }
                }
            }

            if (loaded)
            {
                try { IconLoaded?.Invoke(path); } catch { }
            }
        });
    }

    private static void Touch(string path)
    {
        // Move key to front (MRU). Linear scan is fine for <= 40 items.
        var node = _lru.Find(path);
        if (node != null && node != _lru.First)
        {
            _lru.Remove(node);
            _lru.AddFirst(node);
        }
        else if (node == null)
        {
            _lru.AddFirst(path);
        }
    }

    private static void TrimLocked()
    {
        while (_cache.Count > MaxEntries && _lru.Last != null)
        {
            var key = _lru.Last.Value;
            _lru.RemoveLast();
            if (_cache.TryGetValue(key, out var bmp))
            {
                _cache.Remove(key);
                if (bmp != null && !ReferenceEquals(bmp, _fallback))
                {
                    try { bmp.Dispose(); } catch { }
                }
            }
        }
    }

    private static Bitmap? Load(string key)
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
                    return HBitmapToAlphaBitmap(hbm, size);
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

    private static Bitmap HBitmapToAlphaBitmap(IntPtr hbm, int fallbackSize)
    {
        try
        {
            var bm = new BITMAP();
            if (GetObject(hbm, Marshal.SizeOf<BITMAP>(), ref bm) == 0)
            {
                using var tmp = Image.FromHbitmap(hbm);
                return new Bitmap(tmp);
            }

            int width = bm.bmWidth;
            int height = bm.bmHeight;
            if (width <= 0 || height == 0)
            {
                using var tmp = Image.FromHbitmap(hbm);
                return new Bitmap(tmp);
            }

            // Create a top-down DIB section to read pixels with alpha
            var bih = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = width,
                biHeight = -Math.Abs(height), // top-down
                biPlanes = 1,
                biBitCount = 32,
                biCompression = BI_RGB
            };

            var bits = new byte[width * Math.Abs(height) * 4];
            IntPtr screenDc = GetDC(IntPtr.Zero);
            try
            {
                int lines = GetDIBits(screenDc, hbm, 0, (uint)Math.Abs(height), bits, ref bih, DIB_RGB_COLORS);
                if (lines == 0)
                {
                    using var tmp = Image.FromHbitmap(hbm);
                    return new Bitmap(tmp);
                }
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, screenDc);
            }

            var result = new Bitmap(width, Math.Abs(height), System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            var data = result.LockBits(new Rectangle(0, 0, result.Width, result.Height),
                System.Drawing.Imaging.ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                Marshal.Copy(bits, 0, data.Scan0, bits.Length);
            }
            finally
            {
                result.UnlockBits(data);
            }

            // If alpha is fully zero (some icons), try to restore by treating as opaque where RGB != 0
            if (IsFullyTransparent(result))
            {
                UnpremultiplyAndFixAlpha(result);
            }
            else
            {
                // GetDIBits returns premultiplied alpha for DIB section bitmaps from shell; unpremultiply for GDI+ draw
                UnpremultiplyAlpha(result);
            }

            return result;
        }
        catch
        {
            using var tmp = Image.FromHbitmap(hbm);
            return new Bitmap(tmp);
        }
    }

    private static unsafe bool IsFullyTransparent(Bitmap bmp)
    {
        var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height),
            System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            byte* p = (byte*)data.Scan0;
            int total = data.Stride * bmp.Height;
            for (int i = 3; i < total; i += 4)
            {
                if (p[i] != 0) return false;
            }
            return true;
        }
        finally { bmp.UnlockBits(data); }
    }

    private static unsafe void UnpremultiplyAndFixAlpha(Bitmap bmp)
    {
        var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height),
            System.Drawing.Imaging.ImageLockMode.ReadWrite, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            byte* p = (byte*)data.Scan0;
            int total = data.Stride * bmp.Height;
            for (int i = 0; i < total; i += 4)
            {
                byte b = p[i];
                byte g = p[i + 1];
                byte r = p[i + 2];
                p[i + 3] = (r == 0 && g == 0 && b == 0) ? (byte)0 : (byte)255;
            }
        }
        finally { bmp.UnlockBits(data); }
    }

    private static unsafe void UnpremultiplyAlpha(Bitmap bmp)
    {
        var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height),
            System.Drawing.Imaging.ImageLockMode.ReadWrite, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            byte* p = (byte*)data.Scan0;
            int total = data.Stride * bmp.Height;
            for (int i = 0; i < total; i += 4)
            {
                byte a = p[i + 3];
                if (a == 0 || a == 255) continue;
                p[i] = (byte)Math.Min(255, p[i] * 255 / a);       // B
                p[i + 1] = (byte)Math.Min(255, p[i + 1] * 255 / a); // G
                p[i + 2] = (byte)Math.Min(255, p[i + 2] * 255 / a); // R
            }
        }
        finally { bmp.UnlockBits(data); }
    }

    private const uint BI_RGB = 0;
    private const uint DIB_RGB_COLORS = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE { public int cx; public int cy; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAP
    {
        public int bmType;
        public int bmWidth;
        public int bmHeight;
        public int bmWidthBytes;
        public ushort bmPlanes;
        public ushort bmBitsPixel;
        public IntPtr bmBits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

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

    [DllImport("gdi32.dll")]
    private static extern int GetObject(IntPtr hObject, int nSize, ref BITMAP lpObject);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(IntPtr hdc, IntPtr hbmp, uint uStartScan, uint cScanLines, byte[] lpvBits, ref BITMAPINFOHEADER lpbi, uint uUsage);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
}
