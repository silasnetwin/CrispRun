using System.Diagnostics;
using Microsoft.Win32;

namespace CrispRun;

internal sealed class TrayAppContext : ApplicationContext
{
    private readonly AppSettings _settings;
    private readonly AppIndex _index;
    private readonly LauncherForm _launcher;
    private readonly NotifyIcon _tray;
    private readonly HotkeyManager _hotkey;
    private readonly EventWaitHandle _showEvent;
    private readonly SynchronizationContext? _sync;
    private readonly System.Threading.Timer _eventPoll;

    public TrayAppContext(AppSettings settings, EventWaitHandle showEvent)
    {
        _settings = settings;
        _showEvent = showEvent;
        _sync = SynchronizationContext.Current;
        _index = new AppIndex();

        _launcher = new LauncherForm(_settings, _index);
        _launcher.SettingsApplied += OnSettingsApplied;

        // Ensure handle is created
        _ = _launcher.Handle;

        _hotkey = new HotkeyManager(_launcher.Handle, 1);
        ApplyHotkey();

        _tray = new NotifyIcon
        {
            Text = "CrispRun",
            Icon = LoadTrayIcon(),
            Visible = true,
            ContextMenuStrip = BuildMenu()
        };
        _tray.DoubleClick += (_, _) => ToggleLauncher();

        // Poll the named event to show window from second instance
        _eventPoll = new System.Threading.Timer(_ =>
        {
            try
            {
                if (_showEvent.WaitOne(0))
                {
                    _sync?.Post(_ => ShowLauncher(), null);
                }
            }
            catch { }
        }, null, 200, 200);

        // Hook WndProc for hotkey via a message filter
        Application.AddMessageFilter(new HotkeyMessageFilter(_launcher.Handle, () => ToggleLauncher()));

        // Build index in background
        _ = Task.Run(() =>
        {
            try { _index.Build(); }
            catch (Exception ex) { Program.Log(ex); }
        });

        // Apply autostart setting
        ApplyAutostart(_settings.Autostart);

        // Prewarm: keep form ready but hidden
    }

    private ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Renderer = new DarkMenuRenderer();

        var open = new ToolStripMenuItem("CrispRun öffnen", null, (_, _) => ShowLauncher());
        open.Font = new Font(open.Font, FontStyle.Bold);
        var reload = new ToolStripMenuItem("Index neu laden", null, (_, _) => ReloadIndex());
        var settings = new ToolStripMenuItem("Einstellungen...", null, (_, _) => OpenSettings());
        var exit = new ToolStripMenuItem("Beenden", null, (_, _) => ExitApp());

        menu.Items.Add(open);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(reload);
        menu.Items.Add(settings);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(exit);
        return menu;
    }

    private static Icon LoadTrayIcon()
    {
        try
        {
            var exeIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            if (exeIcon != null) return exeIcon;
        }
        catch { }
        return SystemIcons.Application;
    }

    private void ShowLauncher()
    {
        try
        {
            if (_launcher.IsDisposed) return;
            _launcher.ShowLauncher();
        }
        catch (Exception ex) { Program.Log(ex); }
    }

    private void ToggleLauncher()
    {
        try
        {
            if (_launcher.IsDisposed) return;
            _launcher.ToggleVisibility();
        }
        catch (Exception ex) { Program.Log(ex); }
    }

    private void OpenSettings()
    {
        try
        {
            _launcher.OpenSettingsRequested();
        }
        catch (Exception ex) { Program.Log(ex); }
    }

    private void ReloadIndex()
    {
        _ = Task.Run(() =>
        {
            try { _index.Build(); }
            catch (Exception ex) { Program.Log(ex); }
        });
    }

    private void OnSettingsApplied()
    {
        ApplyHotkey();
        ApplyAutostart(_settings.Autostart);
    }

    private void ApplyHotkey()
    {
        if (!_hotkey.Register(_settings.Hotkey))
        {
            // Fallback to default
            if (!_settings.Hotkey.Equals("Ctrl+Space", StringComparison.OrdinalIgnoreCase))
            {
                _hotkey.Register("Ctrl+Space");
            }
        }
    }

    private static void ApplyAutostart(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
            if (key == null) return;
            const string name = "CrispRun";
            if (enable)
            {
                string exe = Application.ExecutablePath;
                key.SetValue(name, $"\"{exe}\"");
            }
            else
            {
                key.DeleteValue(name, false);
            }
        }
        catch (Exception ex) { Program.Log(ex); }
    }

    private void ExitApp()
    {
        _tray.Visible = false;
        _hotkey.Dispose();
        _eventPoll.Dispose();
        _launcher.AllowClose();
        _launcher.Close();
        _tray.Dispose();
        Application.Exit();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tray.Visible = false;
            _tray.Dispose();
            _hotkey.Dispose();
            _eventPoll.Dispose();
        }
        base.Dispose(disposing);
    }
}

internal sealed class HotkeyMessageFilter : IMessageFilter
{
    private readonly IntPtr _target;
    private readonly Action _onHotkey;

    public HotkeyMessageFilter(IntPtr target, Action onHotkey)
    {
        _target = target;
        _onHotkey = onHotkey;
    }

    public bool PreFilterMessage(ref Message m)
    {
        if (m.Msg == NativeMethods.WM_HOTKEY)
        {
            _onHotkey();
            return true;
        }
        return false;
    }
}

internal sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
{
    public DarkMenuRenderer() : base(new DarkMenuColors()) { }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = Color.FromArgb(230, 235, 242);
        base.OnRenderItemText(e);
    }
}

internal sealed class DarkMenuColors : ProfessionalColorTable
{
    private static readonly Color Bg = Color.FromArgb(30, 36, 48);
    private static readonly Color Sel = Color.FromArgb(45, 55, 72);
    private static readonly Color Border = Color.FromArgb(50, 60, 78);

    public override Color MenuItemSelected => Sel;
    public override Color MenuItemSelectedGradientBegin => Sel;
    public override Color MenuItemSelectedGradientEnd => Sel;
    public override Color MenuItemBorder => Border;
    public override Color MenuBorder => Border;
    public override Color ToolStripDropDownBackground => Bg;
    public override Color ImageMarginGradientBegin => Bg;
    public override Color ImageMarginGradientMiddle => Bg;
    public override Color ImageMarginGradientEnd => Bg;
    public override Color SeparatorDark => Border;
    public override Color SeparatorLight => Border;
}



