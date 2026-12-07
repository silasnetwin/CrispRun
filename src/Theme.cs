namespace CrispRun;

internal enum ThemeMode
{
    Dark,
    Light,
    System
}

internal sealed class ThemePalette
{
    public required Color Bg { get; init; }
    public required Color Surface { get; init; }
    public required Color InputBg { get; init; }
    public required Color Border { get; init; }
    public required Color Selection { get; init; }
    public required Color Text { get; init; }
    public required Color Muted { get; init; }
    public required Color Accent { get; init; }
    public required Color BadgeKeyBg { get; init; }
    public required Color BadgeKeyBorder { get; init; }
    public required Color BadgeKeyText { get; init; }
    public required Color InputPlaceholder { get; init; }
    public required Color ScrollThumb { get; init; }
    public required Color SearchIcon { get; init; }

    public static ThemePalette Dark { get; } = new()
    {
        Bg = ColorTranslator.FromHtml("#141820"),
        Surface = ColorTranslator.FromHtml("#141820"),
        InputBg = ColorTranslator.FromHtml("#1E2634"),
        Border = ColorTranslator.FromHtml("#2A3447"),
        Selection = ColorTranslator.FromHtml("#1E2634"),
        Text = Color.White,
        Muted = ColorTranslator.FromHtml("#8A96A8"),
        Accent = ColorTranslator.FromHtml("#4DD6E8"),
        BadgeKeyBg = Color.FromArgb(36, 44, 58),
        BadgeKeyBorder = Color.FromArgb(64, 78, 98),
        BadgeKeyText = Color.FromArgb(170, 185, 200),
        InputPlaceholder = Color.FromArgb(120, 150, 165, 185),
        ScrollThumb = Color.FromArgb(70, 140, 155, 175),
        SearchIcon = ColorTranslator.FromHtml("#8A96A8")
    };

    // Apple-inspired light mode: airy, clean, soft contrast
    public static ThemePalette Light { get; } = new()
    {
        Bg = ColorTranslator.FromHtml("#F5F5F7"),
        Surface = Color.White,
        InputBg = Color.White,
        Border = ColorTranslator.FromHtml("#D2D2D7"),
        Selection = ColorTranslator.FromHtml("#E8E8ED"),
        Text = ColorTranslator.FromHtml("#1D1D1F"),
        Muted = ColorTranslator.FromHtml("#6E6E73"),
        Accent = ColorTranslator.FromHtml("#007AFF"),
        BadgeKeyBg = ColorTranslator.FromHtml("#E5E7EB"),
        BadgeKeyBorder = ColorTranslator.FromHtml("#D1D5DB"),
        BadgeKeyText = ColorTranslator.FromHtml("#374151"),
        InputPlaceholder = Color.FromArgb(140, 110, 110, 115),
        ScrollThumb = Color.FromArgb(80, 60, 60, 67),
        SearchIcon = ColorTranslator.FromHtml("#86868B")
    };
}

internal static class Theme
{
    public static ThemePalette Current { get; private set; } = ThemePalette.Dark;
    public static ThemeMode Mode { get; private set; } = ThemeMode.Dark;

    public static event Action? Changed;

    public static void Apply(ThemeMode mode)
    {
        Mode = mode;
        Current = Resolve(mode);
        ApplyNativeMenuTheme();
        Changed?.Invoke();
    }

    public static void ApplyNativeMenuTheme()
    {
        try
        {
            // 2 = ForceDark, 3 = ForceLight (uxtheme #135)
            bool dark = Current.Bg.R < 80;
            SetPreferredAppMode(dark ? 2 : 3);
            FlushMenuThemes();
        }
        catch { }
    }

    [System.Runtime.InteropServices.DllImport("uxtheme.dll", EntryPoint = "#135", SetLastError = true)]
    private static extern int SetPreferredAppMode(int preferredAppMode);

    [System.Runtime.InteropServices.DllImport("uxtheme.dll", EntryPoint = "#136", SetLastError = true)]
    private static extern void FlushMenuThemes();

    public static void Apply(string? mode)
    {
        if (Enum.TryParse<ThemeMode>(mode, true, out var m))
            Apply(m);
        else
            Apply(ThemeMode.Dark);
    }

    public static ThemePalette Resolve(ThemeMode mode)
    {
        if (mode == ThemeMode.System)
            return IsWindowsLightMode() ? ThemePalette.Light : ThemePalette.Dark;
        return mode == ThemeMode.Light ? ThemePalette.Light : ThemePalette.Dark;
    }

    private static bool IsWindowsLightMode()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var val = key?.GetValue("AppsUseLightTheme");
            if (val is int i) return i == 1;
        }
        catch { }
        return false;
    }
}
