namespace CrispRun;

internal static class Program
{
    private const string MutexName = "Local\\CrispRun_SingleInstance";

    [System.Runtime.InteropServices.DllImport("uxtheme.dll", EntryPoint = "#135", SetLastError = true)]
    private static extern int SetPreferredAppMode(int preferredAppMode);

    [System.Runtime.InteropServices.DllImport("uxtheme.dll", EntryPoint = "#136", SetLastError = true)]
    private static extern void FlushMenuThemes();

    internal static void EnableNativeDarkMenus()
    {
        try
        {
            SetPreferredAppMode(2); // ForceDark
            FlushMenuThemes();
        }
        catch { }
    }

    internal static void ApplyThemeFromSettings(AppSettings settings)
    {
        Theme.Apply(settings.ThemeMode);
        ApplyColorMode();
    }

    internal static void ApplyColorMode()
    {
        try
        {
            bool dark = Theme.Current.Bg.R < 80;
            Application.SetColorMode(dark ? SystemColorMode.Dark : SystemColorMode.Classic);
        }
        catch { }
    }

    [STAThread]
    private static void Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        if (args.Any(a => string.Equals(a, "--settings", StringComparison.OrdinalIgnoreCase)))
        {
            // Maintenance/testing entry point: open the settings dialog directly.
            var directSettings = AppSettings.Load();
            ApplyThemeFromSettings(directSettings);
            using var dialog = new SettingsForm(directSettings);
            Application.Run(dialog);
            return;
        }

        using var mutex = new Mutex(true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            // Signal existing instance to show by posting a custom message via named event.
            try
            {
                using var ev = EventWaitHandle.OpenExisting("Local\\CrispRun_Show");
                ev.Set();
            }
            catch { }
            return;
        }

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Log(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log(e.ExceptionObject as Exception);

        var settings = AppSettings.Load();
        ApplyThemeFromSettings(settings);

        using var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\CrispRun_Show");
        using var context = new TrayAppContext(settings, showEvent);
        Application.Run(context);
    }

    internal static void Log(Exception? ex)
    {
        if (ex is null) return;
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CrispRun");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "error.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n\n");
        }
        catch { }
    }
}
