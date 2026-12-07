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
    private readonly Form _menuOwner;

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

        // Silent update check in the background (prompts only when a newer release exists)
        _ = Updater.CheckAsync(_launcher, interactive: false);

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

    private void ShowNativeMenu()
    {
        const uint CMD_OPEN = 1;
        const uint CMD_RELOAD = 2;
        const uint CMD_SETTINGS = 3;
        const uint CMD_EXIT = 4;

        const uint CMD_UNINSTALL = 5;
        const uint CMD_UPDATE = 6;

        string hotkey = string.IsNullOrWhiteSpace(_settings.Hotkey) ? string.Empty : $"\t{_settings.Hotkey}";
        var selected = NativeTrayMenu.Show(_menuOwner.Handle,
            new NativeTrayMenu.MenuItem(CMD_OPEN, $"CrispRun öffnen{hotkey}"),
            new NativeTrayMenu.MenuItem(CMD_RELOAD, "Index neu laden"),
            new NativeTrayMenu.MenuItem(CMD_UPDATE, "Nach Updates suchen..."),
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
            case CMD_UPDATE: _ = Updater.CheckAsync(_launcher, interactive: true); break;
            case CMD_UNINSTALL: Uninstall(); break;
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
        Program.ApplyThemeFromSettings(_settings);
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
        try
        {
            var confirm = MessageBox.Show(
                "Do you want to uninstall CrispRun?\n\nThis will remove the autostart entry and Start Menu shortcut.",
                "Uninstall CrispRun",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2);

            if (confirm != DialogResult.Yes)
                return;

            var removeData = MessageBox.Show(
                "Also remove all CrispRun data (settings, cached rates, logs)?\n\nThis deletes: %AppData%\\CrispRun",
                "Remove CrispRun data?",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2);

            // Remove autostart
            try
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
                key?.DeleteValue("CrispRun", false);
            }
            catch { }

            // Remove Start Menu shortcut
            try
            {
                var shortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    @"Microsoft\Windows\Start Menu\Programs\CrispRun.lnk");
                if (File.Exists(shortcut)) File.Delete(shortcut);
            }
            catch { }

            // Remove app data
            if (removeData == DialogResult.Yes)
            {
                try
                {
                    var dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CrispRun");
                    if (Directory.Exists(dataDir))
                        Directory.Delete(dataDir, recursive: true);
                }
                catch { }
            }

            // Schedule self-delete of the running EXE (best effort)
            TryScheduleSelfDelete();

            MessageBox.Show(
                "CrispRun has been uninstalled.\n\nThe app will now exit.",
                "CrispRun",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);

            ExitApp();
        }
        catch (Exception ex)
        {
            Program.Log(ex);
            MessageBox.Show("Uninstall failed: " + ex.Message, "CrispRun", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static void TryScheduleSelfDelete()
    {
        try
        {
            string? exe = Application.ExecutablePath;
            if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe)) return;

            // Wait briefly for process exit, then delete the exe. Also remove empty publish dir if it becomes empty.
            string exeDir = Path.GetDirectoryName(exe) ?? string.Empty;
            string cmd = $"/c timeout /t 2 /nobreak >nul & del /f /q \"{exe}\" & rmdir \"{exeDir}\" 2>nul";
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = cmd,
                CreateNoWindow = true,
                UseShellExecute = false,
                WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden
            });
        }
        catch { }
    }

    private void ExitApp()
    {
        _tray.Visible = false;
        _hotkey.Dispose();
        _eventPoll.Dispose();
        _launcher.AllowClose();
        _launcher.Close();
        _tray.Dispose();
        _menuOwner.Dispose();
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
            _menuOwner.Dispose();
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

