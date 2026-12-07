using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using CrispRun.Plugins;

namespace CrispRun;

internal sealed class LauncherForm : Form
{
    private readonly AppSettings _settings;
    private readonly AppIndex _index;
    private readonly SearchEngine _engine;
    private readonly TextBox _input;
    private readonly ResultsPanel _resultsPanel;
    private readonly System.Windows.Forms.Timer _debounce;
    private List<SearchResult> _results = new();
    private int _selectedIndex;
    private bool _allowClose;
    private bool _suppressDeactivateClose;
    private bool _suppressTextEvents;
    private DateTime _shownAt = DateTime.MinValue;
    private IntPtr _mouseHook = IntPtr.Zero;
    private NativeMethods.LowLevelMouseProc? _mouseHookProc;

    private static Color Bg => Theme.Current.Bg;
    private static Color Border => Theme.Current.Border;
    private static Color InputBg => Theme.Current.Surface;
    private static readonly Color Muted = ColorTranslator.FromHtml("#8A96A8");
    private static readonly Color Accent = ColorTranslator.FromHtml("#4DD6E8");
    private static readonly Color Selection = ColorTranslator.FromHtml("#232C3A");

    public LauncherForm(AppSettings settings, AppIndex index)
    {
        _settings = settings;
        _index = index;
        _engine = new SearchEngine(_index, _settings, OpenSettingsRequested, TriggerReloadIndex);

        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = Bg;
        ForeColor = Theme.Current.Text;
        KeyPreview = true;
        DoubleBuffered = true;
        Width = 640;
        Height = 72;
        MinimumSize = new Size(640, 72);
        MaximumSize = new Size(640, 600);

        SetStyle(ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw |
                 ControlStyles.UserPaint |
                 ControlStyles.Opaque, true);

        _input = new TextBox
        {
            BorderStyle = BorderStyle.None,
            BackColor = InputBg,
            ForeColor = Theme.Current.Text,
            Font = new Font("Segoe UI", 18f, FontStyle.Regular, GraphicsUnit.Point),
            Location = new Point(52, 22),
            Width = 560,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            PlaceholderText = "Apps suchen, rechnen (12*8) oder Befehl (>) eingeben…"
        };

        _resultsPanel = new ResultsPanel
        {
            Location = new Point(1, 72),
            Width = 638,
            Height = 0,
            Visible = false
        };
        _resultsPanel.ResultClicked += index => { _selectedIndex = index; ExecuteSelected(); };
        _resultsPanel.ResultHover += index => { _selectedIndex = index; _resultsPanel.SelectedIndex = index; _resultsPanel.Invalidate(); };
        _input.MouseWheel += (_, e) => { if (_resultsPanel.Visible) _resultsPanel.ScrollBy(e.Delta); };

        Controls.Add(_input);
        Controls.Add(_resultsPanel);

        _debounce = new System.Windows.Forms.Timer { Interval = 80 };
        _debounce.Tick += (_, _) => { _debounce.Stop(); RunSearch(); };

        _input.TextChanged += (_, _) =>
        {
            if (_suppressTextEvents) return;
            _debounce.Stop();
            _debounce.Start();
        };
        _input.KeyDown += Input_KeyDown;
        _input.KeyPress += (_, e) =>
        {
            // Suppress the default Windows ding on Enter/Escape in a single-line TextBox.
            if (e.KeyChar == (char)Keys.Enter || e.KeyChar == (char)Keys.Escape)
                e.Handled = true;
        };

        Deactivate += (_, _) =>
        {
            if (ShouldIgnoreDeactivate()) return;
            if (Visible) HideLauncher();
        };

        // Prevent initial white flash
        Opacity = 1;

        Theme.Changed += ApplyTheme;
        ApplyTheme();
    }

    public void ApplyTheme()
    {
        if (IsDisposed) return;
        if (InvokeRequired) { try { BeginInvoke(ApplyTheme); } catch { } return; }
        BackColor = Theme.Current.Bg;
        ForeColor = Theme.Current.Text;
        _input.BackColor = Theme.Current.Surface;
        _input.ForeColor = Theme.Current.Text;
        _resultsPanel.ApplyTheme();
        Invalidate();
    }


    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            // WS_EX_TOOLWINDOW to avoid alt-tab clutter
            cp.ExStyle |= 0x00000080;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        NativeMethods.ApplyDarkRoundCorners(Handle);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        NativeMethods.ApplyDarkRoundCorners(Handle);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Bg);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        // border
        using (var pen = new Pen(Border, 1))
        {
            g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }

        // search glyph
        using var glyphPen = new Pen(Theme.Current.Muted, 1.8f);
        g.DrawEllipse(glyphPen, 20, 24, 16, 16);
        g.DrawLine(glyphPen, 33.5f, 37.5f, 40f, 44f);

        // separator line when results visible
        if (_resultsPanel.Visible)
        {
            using var sepPen = new Pen(Border, 1);
            g.DrawLine(sepPen, 12, 71, Width - 12, 71);
        }

        // keycap badges for active result
        if (_results.Count > 0)
        {
            DrawKeycaps(g);
        }
    }

    private void DrawKeycaps(Graphics g)
    {
        var labels = new[] { "Tab ⇥", "Enter ↵" };
        using var font = new Font("Segoe UI", 8.25f, FontStyle.Regular, GraphicsUnit.Point);
        using var textBrush = new SolidBrush(Theme.Current.BadgeKeyText);
        using var fill = new SolidBrush(Theme.Current.BadgeKeyBg);
        using var border = new Pen(Theme.Current.BadgeKeyBorder, 1);

        int right = Width - 14;
        int y = 24;
        for (int i = labels.Length - 1; i >= 0; i--)
        {
            var s = labels[i];
            var size = g.MeasureString(s, font);
            int w = (int)size.Width + 14;
            int h = 24;
            int x = right - w;
            var rect = new Rectangle(x, y, w, h);
            using (var path = RoundedRect(rect, 6))
            {
                g.FillPath(fill, path);
                g.DrawPath(border, path);
            }
            g.DrawString(s, font, textBrush, x + 7, y + 4);
            right = x - 8;
        }
    }

    private static GraphicsPath RoundedRect(Rectangle rect, int radius)
    {
        var path = new GraphicsPath();
        int d = radius * 2;
        d = Math.Min(d, Math.Min(rect.Width, rect.Height));
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public void ToggleVisibility()
    {
        if (Visible) HideLauncher();
        else ShowLauncher();
    }

    public void ShowLauncher()
    {
        _shownAt = DateTime.UtcNow;
        PositionOnActiveMonitor();
        _suppressTextEvents = true;
        _input.Text = string.Empty;
        _suppressTextEvents = false;
        _results = new List<SearchResult>();
        _selectedIndex = 0;
        UpdateResultsUI();

        if (!Visible) Show();
        InstallMouseHook();
        NativeMethods.ForceForeground(Handle);
        Activate();
        BringToFront();
        _input.Focus();
        _input.Select();
        ActiveControl = _input;
        Invalidate();

        BeginInvoke(() =>
        {
            if (IsDisposed || !Visible) return;
            NativeMethods.ForceForeground(Handle);
            Activate();
            _input.Focus();
            _input.Select();
        });
    }

    public void HideLauncher()
    {
        if (!Visible && _mouseHook == IntPtr.Zero) return;
        _debounce.Stop();
        UninstallMouseHook();
        if (Visible) Hide();
        _suppressTextEvents = true;
        _input.Text = string.Empty;
        _suppressTextEvents = false;
        _results.Clear();
        UpdateResultsUI();
    }

    private void PositionOnActiveMonitor()
    {
        var cursor = Cursor.Position;
        var screen = Screen.FromPoint(cursor);
        var area = screen.WorkingArea;
        int width = Math.Min(Width, area.Width - 40);
        if (width < 480) width = Math.Min(640, area.Width - 40);
        int x = area.Left + (area.Width - width) / 2;
        int y = area.Top + (int)(area.Height * 0.22);
        Width = width;
        Left = x;
        Top = y;
        _input.Width = Width - 220;
        _resultsPanel.Width = Width - 2;
    }

    private void RunSearch()
    {
        var query = _input.Text;
        if (string.IsNullOrWhiteSpace(query))
        {
            _results = new List<SearchResult>();
            _selectedIndex = 0;
            UpdateResultsUI();
            return;
        }

        // Run on background to avoid blocking on currency fetch
        Task.Run(() =>
        {
            List<SearchResult> found;
            try { found = _engine.Search(query); }
            catch (Exception ex) { Program.Log(ex); found = new List<SearchResult>(); }

            try
            {
                if (IsDisposed) return;
                BeginInvoke(() =>
                {
                    if (IsDisposed) return;
                    // Only apply if query still matches
                    if (_input.Text != query) return;
                    _results = found;
                    _selectedIndex = 0;
                    UpdateResultsUI();
                });
            }
            catch { }
        });
    }

    private void UpdateResultsUI()
    {
        _resultsPanel.SetResults(_results, _selectedIndex);
        int rowH = _resultsPanel.RowHeight;
        int visible = Math.Min(_results.Count, _resultsPanel.VisibleRows);
        int panelH = _results.Count > 0 ? visible * rowH + 12 : 0;
        _resultsPanel.Height = panelH;
        _resultsPanel.Visible = _results.Count > 0;
        int baseH = 72;
        Height = baseH + (_resultsPanel.Visible ? panelH + 2 : 0);
        _input.Width = Width - 220;
        _resultsPanel.Width = Width - 2;
        Invalidate();
    }

    private void Input_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape)
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            HideLauncher();
            return;
        }

        if (e.KeyCode == Keys.Down)
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            if (_results.Count > 0)
            {
                _selectedIndex = Math.Min(_selectedIndex + 1, _results.Count - 1);
                _resultsPanel.SelectedIndex = _selectedIndex;
                _resultsPanel.EnsureVisible();
                _resultsPanel.Invalidate();
            }
            return;
        }

        if (e.KeyCode == Keys.Up)
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            if (_results.Count > 0)
            {
                _selectedIndex = Math.Max(_selectedIndex - 1, 0);
                _resultsPanel.SelectedIndex = _selectedIndex;
                _resultsPanel.EnsureVisible();
                _resultsPanel.Invalidate();
            }
            return;
        }

        if (e.KeyCode == Keys.Enter)
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            ExecuteSelected();
            return;
        }

        if (e.Control && e.KeyCode == Keys.C)
        {
            if (_results.Count > 0)
            {
                var r = _results[Math.Clamp(_selectedIndex, 0, _results.Count - 1)];
                var copy = !string.IsNullOrEmpty(r.CopyText) ? r.CopyText : r.Title;
                e.Handled = true;
                e.SuppressKeyPress = true;
                CalculatorPlugin.CopyToClipboard(copy);
                return;
            }
        }

        if (e.KeyCode == Keys.Tab)
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            if (_results.Count > 0)
            {
                var r = _results[Math.Clamp(_selectedIndex, 0, _results.Count - 1)];
                string completion = GetCompletionText(r, _input.Text);
                if (!string.IsNullOrWhiteSpace(completion))
                {
                    _suppressTextEvents = true;
                    _input.Text = completion;
                    _input.SelectionStart = _input.Text.Length;
                    _input.SelectionLength = 0;
                    _suppressTextEvents = false;

                    // For calculator/converter results, keep the result visible (no re-search noise)
                    if (r.Kind == ResultKind.Calculator || r.Kind == ResultKind.Converter)
                    {
                        _debounce.Stop();
                    }
                    else
                    {
                        // Re-run search so the completed text filters further
                        _debounce.Stop();
                        RunSearch();
                    }
                }
            }
            return;
        }
    }

    private void InstallMouseHook()
    {
        if (_mouseHook != IntPtr.Zero) return;
        _mouseHookProc ??= MouseHookCallback;
        _mouseHook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL, _mouseHookProc, NativeMethods.GetModuleHandle(null), 0);
    }

    private void UninstallMouseHook()
    {
        if (_mouseHook == IntPtr.Zero) return;
        NativeMethods.UnhookWindowsHookEx(_mouseHook);
        _mouseHook = IntPtr.Zero;
    }

    private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && Visible)
        {
            int msg = (int)wParam;
            if (msg == NativeMethods.WM_LBUTTONDOWN || msg == NativeMethods.WM_RBUTTONDOWN ||
                msg == NativeMethods.WM_MBUTTONDOWN || msg == NativeMethods.WM_XBUTTONDOWN)
            {
                // Ignore clicks in the first 100ms after opening
                if ((DateTime.UtcNow - _shownAt).TotalMilliseconds >= 100 && !ShouldIgnoreDeactivate())
                {
                    int x = System.Runtime.InteropServices.Marshal.ReadInt32(lParam, 0);
                    int y = System.Runtime.InteropServices.Marshal.ReadInt32(lParam, 4);
                    var p = new Point(x, y);
                    if (!Bounds.Contains(p))
                    {
                        BeginInvoke(() =>
                        {
                            if (Visible && !ShouldIgnoreDeactivate()) HideLauncher();
                        });
                    }
                }
            }
        }
        return NativeMethods.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    private bool ShouldIgnoreDeactivate()
    {
        if (_suppressDeactivateClose) return true;
        if ((DateTime.UtcNow - _shownAt).TotalMilliseconds < 120) return true;
        return false;
    }

    private void ExecuteSelected()
    {
        if (_results.Count == 0) return;
        var r = _results[Math.Clamp(_selectedIndex, 0, _results.Count - 1)];
        LaunchSound.Play();
        HideLauncher();
        try
        {
            r.Execute?.Invoke();
        }
        catch (Exception ex) { Program.Log(ex); }
    }

    private static string GetCompletionText(SearchResult result, string currentQuery)
    {
        var q = currentQuery ?? string.Empty;
        bool hasCommandPrefix = q.TrimStart().StartsWith(">");

        return result.Kind switch
        {
            ResultKind.Calculator or ResultKind.Converter => result.CopyText ?? result.Title,
            ResultKind.SystemCommand => hasCommandPrefix ? ">" + GetCommandKeyword(result.Title) : GetCommandKeyword(result.Title),
            ResultKind.WebSearch => q, // keep as-is
            ResultKind.App => result.Title,
            _ => result.Title
        };
    }

    private static string GetCommandKeyword(string title)
    {
        return title.Trim().ToLowerInvariant() switch
        {
            "lock" => "lock",
            "sleep" => "sleep",
            "restart" => "restart",
            "shutdown" => "shutdown",
            "empty recycle bin" => "recycle",
            "crisprun settings" => "settings",
            "reload index" => "reload index",
            "show local ip" => "ip",
            _ => title.Trim()
        };
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_allowClose && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            HideLauncher();
            return;
        }
        UninstallMouseHook();
        base.OnFormClosing(e);
    }

    public void AllowClose() => _allowClose = true;

    public void OpenSettingsRequested()
    {
        _suppressDeactivateClose = true;
        try
        {
            using var dlg = new SettingsForm(_settings);
            dlg.StartPosition = FormStartPosition.CenterScreen;
            dlg.ShowDialog(this);
            // Hotkey may have changed - notify via event
            SettingsApplied?.Invoke();
        }
        finally
        {
            _suppressDeactivateClose = false;
        }
    }

    public void TriggerReloadIndex()
    {
        _ = _index.BuildAsync();
    }

    public event Action? SettingsApplied;

    protected override void WndProc(ref Message m)
    {
        const int WM_SYSCOMMAND = 0x0112;
        const int SC_KEYMENU = 0xF100;
        const int WM_ACTIVATE = 0x0006;
        const int WA_INACTIVE = 0;

        if (m.Msg == WM_SYSCOMMAND)
        {
            int cmd = (m.WParam.ToInt32() & 0xFFF0);
            if (cmd == SC_KEYMENU)
            {
                // Prevent Alt-based system menu stealing focus/opening
                m.Result = IntPtr.Zero;
                return;
            }
        }

        base.WndProc(ref m);

        if (m.Msg == WM_ACTIVATE)
        {
            int wa = m.WParam.ToInt32() & 0xFFFF;
            if (wa == WA_INACTIVE && Visible && !ShouldIgnoreDeactivate())
            {
                HideLauncher();
            }
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape)
        {
            HideLauncher();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}






