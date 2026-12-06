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

    private static readonly Color Bg = ColorTranslator.FromHtml("#141820");
    private static readonly Color Border = ColorTranslator.FromHtml("#2A3447");
    private static readonly Color InputBg = ColorTranslator.FromHtml("#141820");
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
        ForeColor = Color.White;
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
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 18f, FontStyle.Regular, GraphicsUnit.Point),
            Location = new Point(52, 22),
            Width = 560,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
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

        Deactivate += (_, _) =>
        {
            if (_suppressDeactivateClose) return;
            if (Visible) HideLauncher();
        };

        // Prevent initial white flash
        Opacity = 1;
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
        using var glyphPen = new Pen(Muted, 1.8f);
        g.DrawEllipse(glyphPen, 20, 24, 16, 16);
        g.DrawLine(glyphPen, 33.5f, 37.5f, 40f, 44f);

        // separator line when results visible
        if (_resultsPanel.Visible)
        {
            using var sepPen = new Pen(Border, 1);
            g.DrawLine(sepPen, 12, 71, Width - 12, 71);
        }
    }

    public void ToggleVisibility()
    {
        if (Visible) HideLauncher();
        else ShowLauncher();
    }

    public void ShowLauncher()
    {
        PositionOnActiveMonitor();
        _suppressTextEvents = true;
        _input.Text = string.Empty;
        _suppressTextEvents = false;
        _results = new List<SearchResult>();
        _selectedIndex = 0;
        UpdateResultsUI();
        Show();
        // Force activation reliably
        NativeMethods.ForceForeground(Handle);
        Activate();
        _input.Focus();
        _input.Select();
        Invalidate();
    }

    public void HideLauncher()
    {
        if (!Visible) return;
        _debounce.Stop();
        Hide();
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
        _input.Width = Width - 80;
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
        int panelH = _results.Count > 0 ? Math.Min(_results.Count, 8) * rowH + 12 : 0;
        _resultsPanel.Height = panelH;
        _resultsPanel.Visible = _results.Count > 0;
        int baseH = 72;
        Height = baseH + (_resultsPanel.Visible ? panelH + 2 : 0);
        _input.Width = Width - 80;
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

        if (e.KeyCode == Keys.Tab || (e.Control && e.KeyCode == Keys.C))
        {
            // Copy calculator/converter result
            if (_results.Count > 0)
            {
                var r = _results[Math.Clamp(_selectedIndex, 0, _results.Count - 1)];
                if (!string.IsNullOrEmpty(r.CopyText))
                {
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    CalculatorPlugin.CopyToClipboard(r.CopyText);
                    HideLauncher();
                    return;
                }
            }
            if (e.KeyCode == Keys.Tab)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        }
    }

    private void ExecuteSelected()
    {
        if (_results.Count == 0) return;
        var r = _results[Math.Clamp(_selectedIndex, 0, _results.Count - 1)];
        HideLauncher();
        try
        {
            r.Execute?.Invoke();
        }
        catch (Exception ex) { Program.Log(ex); }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_allowClose && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            HideLauncher();
            return;
        }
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





