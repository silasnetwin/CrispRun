using System.Diagnostics;
using Microsoft.Win32;

namespace CrispRun;

internal sealed class TrayAppContext : ApplicationContext
{
    private readonly AppSettings _settings;
    private readonly AppIndex _index;
    private readonly MarketplacePluginService _marketplace;
    private LauncherForm? _launcher;
    private readonly NotifyIcon _tray;
    private readonly HotkeyManager _hotkey;
    private readonly EventWaitHandle _showEvent;
    private readonly SynchronizationContext? _sync;
    private readonly Thread _showSignalThread;
    private readonly ManualResetEventSlim _stopEvent = new(false);
    private volatile bool _disposing;
    private readonly Form _menuOwner;
    private readonly HotkeyWindow _hotkeyWindow;

    public TrayAppContext(AppSettings settings, EventWaitHandle showEvent)
    {
        _settings = settings;
        _showEvent = showEvent;
        _sync = SynchronizationContext.Current;
        _index = new AppIndex();
        _marketplace = new MarketplacePluginService();

        _hotkeyWindow = new HotkeyWindow(() => ToggleLauncher(), ShouldSuppressHotkey);
        _hotkey = new HotkeyManager(_hotkeyWindow.Handle, 1);
        ApplyHotkey();

        _menuOwner = new Form
        {
            ShowInTaskbar = false,
            FormBorderStyle = FormBorderStyle.None,
            StartPosition = FormStartPosition.Manual,
            Location = new Point(-32000, -32000),
            Size = new Size(1, 1)
        };
        _ = _menuOwner.Handle; // force handle

        _tray = new NotifyIcon
        {
            Text = "CrispRun",
            Icon = LoadTrayIcon(),
            Visible = true
        };
        _tray.MouseUp += (_, e) =>
        {
            if (e.Button == MouseButtons.Right)
                ShowNativeMenu();
        };
        _tray.DoubleClick += (_, _) => ToggleLauncher();

        // Wait for second-instance show signal without polling/timers.
        _showSignalThread = new Thread(ShowSignalLoop) { IsBackground = true, Name = "CrispRun.ShowSignal" };
        _showSignalThread.Start();

        // Apply autostart setting
        ApplyAutostart(_settings.Autostart);

        // Keep startup ultra-light: do NOT build the app index here.
        // Index/marketplace are loaded lazily on first open (Ctrl+Space).
        _sync?.Post(_ =>
        {
            try { EnsureLauncher(); }
            catch (Exception ex) { Program.Log(ex); }
        }, null);

        // One-time startup trim: compact LOH and release JIT/startup working set.
        _ = Task.Run(async () =>
        {
            await Task.Delay(600).ConfigureAwait(false);
            try
            {
                System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                GC.WaitForPendingFinalizers();
                GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            }
            catch { }
            LauncherForm.ScheduleMemoryTrimStatic();
        });
    }

    private void ShowSignalLoop()
    {
        try
        {
            var handles = new WaitHandle[] { _showEvent, _stopEvent.WaitHandle };
            while (!_disposing)
            {
                int idx = WaitHandle.WaitAny(handles);
                if (idx != 0 || _disposing) break;
                _sync?.Post(_ => ShowLauncher(), null);
            }
        }
        catch { }
    }

    private bool _gameModeEnabled;

    private bool ShouldSuppressHotkey()
    {
        if (_gameModeEnabled) return true;
        if (_settings.SuppressHotkeyInFullscreen && NativeMethods.IsFullscreenAppActive()) return true;
        return false;
    }

    private void ShowNativeMenu()
    {
        const uint CMD_OPEN = 1;
        const uint CMD_RELOAD = 2;
        const uint CMD_SETTINGS = 3;
        const uint CMD_EXIT = 4;

        const uint CMD_UNINSTALL = 5;
        const uint CMD_UPDATE = 6;
        const uint CMD_GAMEMODE = 7;

        string hotkey = string.IsNullOrWhiteSpace(_settings.Hotkey) ? string.Empty : $"\t{_settings.Hotkey}";
        var selected = NativeTrayMenu.Show(_menuOwner.Handle,
            new NativeTrayMenu.MenuItem(CMD_OPEN, $"CrispRun öffnen{hotkey}"),
            new NativeTrayMenu.MenuItem(CMD_RELOAD, "Index neu laden"),
            new NativeTrayMenu.MenuItem(CMD_UPDATE, "Nach Updates suchen..."),
            new NativeTrayMenu.MenuItem(0, string.Empty, Separator: true),
            new NativeTrayMenu.MenuItem(CMD_GAMEMODE, "Spielmodus (Hotkeys pausieren)", Checked: _gameModeEnabled),
            new NativeTrayMenu.MenuItem(0, string.Empty, Separator: true),
            new NativeTrayMenu.MenuItem(CMD_SETTINGS, "Einstellungen..."),
            new NativeTrayMenu.MenuItem(CMD_UNINSTALL, "Deinstallieren..."),
            new NativeTrayMenu.MenuItem(0, string.Empty, Separator: true),
            new NativeTrayMenu.MenuItem(CMD_EXIT, "Beenden")
        );

        switch (selected)
        {
            case CMD_OPEN: ShowLauncher(); break;
            case CMD_RELOAD: ReloadIndex(); break;
            case CMD_SETTINGS: OpenSettings(); break;
            case CMD_UPDATE: _ = Updater.CheckAsync(EnsureLauncher(), interactive: true); break;
            case CMD_UNINSTALL: Uninstall(); break;
            case CMD_GAMEMODE: _gameModeEnabled = !_gameModeEnabled; break;
            case CMD_EXIT: ExitApp(); break;
        }
    }

    private static Icon LoadTrayIcon()
    {
        try
        {
            var exe = Application.ExecutablePath;
            if (!string.IsNullOrWhiteSpace(exe) && File.Exists(exe))
            {
                using var extracted = Icon.ExtractAssociatedIcon(exe);
                if (extracted != null)
                {
                    // Pick a crisp small icon size for the tray
                    var size = SystemInformation.SmallIconSize;
                    return new Icon(extracted, size);
                }
            }
        }
        catch { }
        return SystemIcons.Application;
    }

    private LauncherForm EnsureLauncher()
    {
        if (_launcher != null && !_launcher.IsDisposed)
            return _launcher;

        _launcher = new LauncherForm(_settings, _index, _marketplace)
        {
            // Keep the window alive for instant reopen. Hiding already trims memory.
            DisposeOnHide = false
        };
        _launcher.HotkeyRegistrar = (hotkey) => _hotkey.Register(hotkey);
        _launcher.SettingsApplied += OnSettingsApplied;
        _ = _launcher.Handle; // ensure handle exists so first show has no init lag
        return _launcher;
    }

    private void EnsureIndexWarm()
    {
        if (_index.Entries.Count > 0) return;
        // Build asynchronously so the hotkey path never blocks on filesystem/COM indexing.
        _ = _index.BuildAsync().ContinueWith(t =>
        {
            if (t.Exception != null) Program.Log(t.Exception.InnerException ?? t.Exception);
        }, TaskScheduler.Default);
    }

    private void ShowLauncher()
    {
        try
        {
            var launcher = EnsureLauncher();
            // Show immediately; index/marketplace warm up in background if needed.
            launcher.ShowLauncher();
            EnsureIndexWarm();
        }
        catch (Exception ex) { Program.Log(ex); }
    }

    private void ToggleLauncher()
    {
        try
        {
            if (_launcher != null && !_launcher.IsDisposed && _launcher.Visible)
            {
                _launcher.HideLauncher();
                return;
            }

            ShowLauncher();
        }
        catch (Exception ex) { Program.Log(ex); }
    }

    private void OpenSettings()
    {
        try
        {
            var launcher = EnsureLauncher();
            launcher.OpenSettingsRequested();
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
        Program.ApplyThemeFromSettings(_settings);
        if (_launcher != null && !_launcher.IsDisposed)
            _launcher.ApplyTheme();
    }

    private void ApplyHotkey()
    {
        if (_hotkey.Register(_settings.Hotkey))
            return;

        Program.Log(new InvalidOperationException($"Failed to register hotkey '{_settings.Hotkey}'."));

        // Fallback to default
        if (!_settings.Hotkey.Equals("Ctrl+Space", StringComparison.OrdinalIgnoreCase))
        {
            if (_hotkey.Register("Ctrl+Space"))
                return;

            Program.Log(new InvalidOperationException("Failed to register fallback hotkey 'Ctrl+Space'."));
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

    private void Uninstall()
    {
        var launcher = EnsureLauncher();
        if (Uninstaller.Run(launcher))
            ExitApp();
    }

    private void ExitApp()
    {
        _disposing = true;
        try { _stopEvent.Set(); } catch { }
        _tray.Visible = false;
        _hotkey.Dispose();
        _marketplace.Dispose();
        try
        {
            if (_launcher != null && !_launcher.IsDisposed)
            {
                _launcher.AllowClose();
                _launcher.Close();
                _launcher.Dispose();
            }
        }
        catch { }
        _launcher = null;
        _tray.Dispose();
        _menuOwner.Dispose();
        _hotkeyWindow.DestroyHandle();
        Application.Exit();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (_disposing) return;
            _disposing = true;
            try { _stopEvent.Set(); } catch { }
            _tray.Visible = false;
            _tray.Dispose();
            _hotkey.Dispose();
            _marketplace.Dispose();
            try { if (_launcher != null && !_launcher.IsDisposed) _launcher.Dispose(); } catch { }
            _menuOwner.Dispose();
            _hotkeyWindow.DestroyHandle();
            _stopEvent.Dispose();
        }
        base.Dispose(disposing);
    }
}

internal sealed class HotkeyWindow : NativeWindow, IDisposable
{
    private readonly Action _onHotkey;
    private readonly Func<bool>? _shouldSuppress;

    public HotkeyWindow(Action onHotkey, Func<bool>? shouldSuppress = null)
    {
        _onHotkey = onHotkey;
        _shouldSuppress = shouldSuppress;
        CreateHandle(new CreateParams());
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == NativeMethods.WM_HOTKEY)
        {
            if (_shouldSuppress?.Invoke() != true)
                _onHotkey();
            return;
        }
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        try { DestroyHandle(); } catch { }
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
