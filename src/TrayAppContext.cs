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
        var menu = new ContextMenuStrip
        {
            Renderer = new DarkMenuRenderer(),
            ShowImageMargin = false,
            ShowCheckMargin = false,
            BackColor = Color.FromArgb(22, 27, 36),
            ForeColor = Color.FromArgb(235, 240, 245),
            Padding = new Padding(4, 6, 4, 6)
        };

        ToolStripMenuItem Item(string text, Action action, bool bold = false)
        {
            var item = new ToolStripMenuItem(text, null, (_, _) => action());
            item.Font = new Font("Segoe UI", 9.5f, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Point);
            item.Padding = new Padding(10, 6, 10, 6);
            item.ForeColor = Color.FromArgb(235, 240, 245);
            return item;
        }

        var open = Item("CrispRun öffnen", ShowLauncher, bold: true);
        var reload = Item("Index neu laden", ReloadIndex);
        var settings = Item("Einstellungen...", OpenSettings);
        var exit = Item("Beenden", ExitApp);

        menu.Items.Add(open);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(reload);
        menu.Items.Add(settings);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(exit);

        menu.Opened += (_, _) =>
        {
            try
            {
                NativeMethods.ApplyDarkRoundCorners(menu.Handle);
            }
            catch { }
        };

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

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        using var pen = new Pen(Color.FromArgb(42, 52, 71), 1);
        var r = new Rectangle(0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
        e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        e.Graphics.DrawRectangle(pen, r);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (e.Item.Selected && e.Item.Enabled)
        {
            var rect = new Rectangle(4, 2, e.Item.Width - 8, e.Item.Height - 4);
            using var brush = new SolidBrush(Color.FromArgb(45, 55, 72));
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var path = new System.Drawing.Drawing2D.GraphicsPath();
            int d = 8;
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            e.Graphics.FillPath(brush, path);
        }
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        int y = e.Item.Height / 2;
        using var pen = new Pen(Color.FromArgb(42, 52, 71), 1);
        e.Graphics.DrawLine(pen, 10, y, e.Item.Width - 10, y);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = Color.FromArgb(235, 240, 245);
        base.OnRenderItemText(e);
    }
}

internal sealed class DarkMenuColors : ProfessionalColorTable
{
    private static readonly Color Bg = Color.FromArgb(22, 27, 36);
    private static readonly Color Sel = Color.FromArgb(45, 55, 72);
    private static readonly Color Border = Color.FromArgb(42, 52, 71);

    public override Color MenuItemSelected => Sel;
    public override Color MenuItemSelectedGradientBegin => Sel;
    public override Color MenuItemSelectedGradientEnd => Sel;
    public override Color MenuItemBorder => Color.Transparent;
    public override Color MenuBorder => Border;
    public override Color ToolStripDropDownBackground => Bg;
    public override Color ImageMarginGradientBegin => Bg;
    public override Color ImageMarginGradientMiddle => Bg;
    public override Color ImageMarginGradientEnd => Bg;
    public override Color SeparatorDark => Border;
    public override Color SeparatorLight => Border;
}



