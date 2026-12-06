namespace CrispRun;

internal static class Program
{
    private const string MutexName = "Local\\CrispRun_SingleInstance";

    [STAThread]
    private static void Main()
    {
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

        ApplicationConfiguration.Initialize();
        Application.SetColorMode(SystemColorMode.Dark);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Log(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log(e.ExceptionObject as Exception);

        using var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\CrispRun_Show");
        var settings = AppSettings.Load();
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
