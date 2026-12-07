using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace CrispRun;

internal sealed class SettingsForm : Form
{
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWCP_ROUND = 2;
    private const int WM_NCLBUTTONDOWN = 0xA1;
    private const int HTCAPTION = 0x2;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    private readonly AppSettings _settings;
    private readonly TextBox _hotkeyBox;
    private readonly CheckBox _autostartBox;
    private readonly TextBox _googleBox;
    private readonly TextBox _ytBox;
    private readonly TextBox _ghBox;
    private readonly ComboBox _themeBox;
    private readonly Label _status;
    private readonly Button _saveBtn;
    private readonly Button _cancelBtn;

    private readonly Panel _header;
    private readonly Panel _closeBtn;
    private bool _closeHover;

    private ThemePalette _palette;

    public SettingsForm(AppSettings settings)
    {
        _settings = settings;
        _palette = Theme.Resolve(ParseThemeMode(settings.ThemeMode));

        Text = "CrispRun - Einstellungen";
        FormBorderStyle = FormBorderStyle.None;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(500, 520);
        Font = new Font("Segoe UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point);
        KeyPreview = true;
        DoubleBuffered = true;
        Padding = new Padding(1);

        _header = new Panel { Dock = DockStyle.Top, Height = 52 };
        _header.Paint += Header_Paint;
        _header.MouseDown += Header_MouseDown;

        var title = new Label
        {
            Text = "CrispRun",
            Font = new Font("Segoe UI Semibold", 12.5f, FontStyle.Bold, GraphicsUnit.Point),
            AutoSize = true,
            Location = new Point(18, 14),
            BackColor = Color.Transparent
        };
        title.MouseDown += Header_MouseDown;

        var subtitle = new Label
        {
            Text = "Einstellungen",
            Font = new Font("Segoe UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point),
            AutoSize = true,
            Location = new Point(96, 17),
            BackColor = Color.Transparent
        };
        subtitle.MouseDown += Header_MouseDown;

        _closeBtn = new Panel
        {
            Size = new Size(40, 32),
            Location = new Point(ClientSize.Width - 46, 10),
            BackColor = Color.Transparent,
            Anchor = AnchorStyles.Top | AnchorStyles.Right
        };
        _closeBtn.Paint += CloseBtn_Paint;
        _closeBtn.MouseEnter += (_, _) => { _closeHover = true; _closeBtn.Invalidate(); };
        _closeBtn.MouseLeave += (_, _) => { _closeHover = false; _closeBtn.Invalidate(); };
        _closeBtn.Click += (_, _) => CancelAndClose();

        _header.Controls.Add(title);
        _header.Controls.Add(subtitle);
        _header.Controls.Add(_closeBtn);

        // Hotkey
        var hotkeyLabel = MakeLabel("Globaler Hotkey:", 24, 82);
        _hotkeyBox = new TextBox
        {
            Location = new Point(146, 78),
            Width = 330,
            ReadOnly = true,
            BorderStyle = BorderStyle.FixedSingle,
            Text = settings.Hotkey
        };
        _hotkeyBox.KeyDown += HotkeyBox_KeyDown;

        var hint = new Label
        {
            Text = "Klicke das Feld an und drücke deine Kombination (z. B. Ctrl+Space).",
            AutoSize = true,
            Font = new Font("Segoe UI", 8.25f, FontStyle.Regular, GraphicsUnit.Point),
            Location = new Point(24, 114),
            BackColor = Color.Transparent
        };

        // Web prefixes
        var googleLabel = MakeLabel("Google-Präfix:", 24, 154);
        _googleBox = MakeTextBox(settings.SearchEnginePrefix, 146, 150, 120);
        var ytLabel = MakeLabel("YouTube-Präfix:", 24, 192);
        _ytBox = MakeTextBox(settings.YouTubePrefix, 146, 188, 120);
        var ghLabel = MakeLabel("GitHub-Präfix:", 24, 230);
        _ghBox = MakeTextBox(settings.GitHubPrefix, 146, 226, 120);

        // Options
        _autostartBox = new CheckBox
        {
            Text = "Mit Windows starten (Autostart)",
            Checked = settings.Autostart,
            AutoSize = true,
            Location = new Point(24, 274),
            BackColor = Color.Transparent
        };

        var themeLabel = MakeLabel("Darstellung:", 24, 314);
        _themeBox = new ComboBox
        {
            Location = new Point(146, 310),
            Width = 170,
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat
        };
        _themeBox.Items.AddRange(["Dunkel", "Hell", "System"]);
        _themeBox.SelectedIndex = ThemeModeToIndex(ParseThemeMode(settings.ThemeMode));
        _themeBox.SelectedIndexChanged += (_, _) =>
            ApplyTheme(Theme.Resolve(IndexToThemeMode(_themeBox.SelectedIndex)));

        _status = new Label
        {
            Text = "",
            AutoSize = true,
            Location = new Point(24, 362),
            BackColor = Color.Transparent,
            Tag = "accent"
        };

        var version = new Label
        {
            Text = "CrispRun v" + Updater.CurrentVersion,
            AutoSize = true,
            Location = new Point(24, 478),
            BackColor = Color.Transparent
        };
        version.Tag = "muted";

        _saveBtn = new Button
        {
            Text = "Speichern",
            Location = new Point(274, 458),
            Size = new Size(100, 36),
            FlatStyle = FlatStyle.Flat
        };
        _saveBtn.FlatAppearance.BorderSize = 0;
        _saveBtn.Click += (_, _) => SaveSettings();

        _cancelBtn = new Button
        {
            Text = "Abbrechen",
            Location = new Point(386, 458),
            Size = new Size(90, 36),
            FlatStyle = FlatStyle.Flat
        };
        _cancelBtn.Click += (_, _) => CancelAndClose();

        AcceptButton = _saveBtn;
        CancelButton = _cancelBtn;

        Controls.AddRange([_header, hotkeyLabel, _hotkeyBox, hint,
            googleLabel, _googleBox, ytLabel, _ytBox, ghLabel, _ghBox,
            _autostartBox, themeLabel, _themeBox, _status, version, _saveBtn, _cancelBtn]);

        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        ApplyTheme(_palette);
    }

    private Label MakeLabel(string text, int x, int y) => new()
    {
        Text = text,
        AutoSize = true,
        Location = new Point(x, y),
        BackColor = Color.Transparent
    };

    private TextBox MakeTextBox(string value, int x, int y, int width) => new()
    {
        Text = value,
        Location = new Point(x, y),
        Width = width,
        BorderStyle = BorderStyle.FixedSingle
    };

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        try
        {
            int pref = DWMWCP_ROUND;
            DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
        }
        catch { }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(_palette.Border);
        e.Graphics.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
    }

    private void Header_Paint(object? sender, PaintEventArgs e)
    {
        e.Graphics.Clear(_palette.Bg);
        using var pen = new Pen(_palette.Border);
        e.Graphics.DrawLine(pen, 0, _header.Height - 1, _header.Width, _header.Height - 1);
    }

    private void Header_MouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        ReleaseCapture();
        SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
    }

    private void CloseBtn_Paint(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = _closeBtn.ClientRectangle;

        if (_closeHover)
        {
            using var bg = new SolidBrush(_palette.Border.R < 160 ? Color.FromArgb(52, 40, 46) : Color.FromArgb(255, 232, 232));
            using var path = Rounded(rect, 6);
            g.FillPath(bg, path);
        }

        var color = _closeHover
            ? (_palette.Border.R < 160 ? Color.FromArgb(255, 120, 130) : Color.FromArgb(255, 69, 58))
            : _palette.Muted;
        using var pen = new Pen(color, 1.6f);
        int cx = rect.Width / 2, cy = rect.Height / 2;
        g.DrawLine(pen, cx - 5, cy - 5, cx + 5, cy + 5);
        g.DrawLine(pen, cx + 5, cy - 5, cx - 5, cy + 5);
    }

    private void ApplyTheme(ThemePalette palette)
    {
        _palette = palette;
        SuspendLayout();
        BackColor = palette.Bg;
        ForeColor = palette.Text;
        _header.BackColor = palette.Bg;

        foreach (Control control in AllControls(this))
        {
            switch (control)
            {
                case Label label:
                    label.ForeColor = (label.Tag as string) switch
                    {
                        "accent" => palette.Accent,
                        "muted" => palette.Muted,
                        _ => label.Font.Size <= 9f ? palette.Muted : palette.Text
                    };
                    break;
                case TextBox box:
                    box.BackColor = palette.InputBg;
                    box.ForeColor = palette.Text;
                    break;
                case ComboBox combo:
                    combo.BackColor = palette.InputBg;
                    combo.ForeColor = palette.Text;
                    break;
                case CheckBox check:
                    check.ForeColor = palette.Text;
                    break;
                case Button button when button == _saveBtn:
                    button.BackColor = palette.Accent;
                    button.ForeColor = palette.Accent.R > 200 && palette.Accent.G > 200
                        ? Color.FromArgb(11, 18, 32)
                        : Color.White;
                    break;
                case Button button:
                    button.BackColor = palette.InputBg;
                    button.ForeColor = palette.Text;
                    button.FlatAppearance.BorderColor = palette.Border;
                    break;
            }
        }

        // Title/subtitle in the header
        foreach (Control control in _header.Controls)
        {
            if (control is Label label)
                label.ForeColor = label.Font.Size >= 12f ? palette.Text : palette.Muted;
        }

        ResumeLayout();
        _header.Invalidate();
        _closeBtn.Invalidate();
        Invalidate(true);
    }

    private static IEnumerable<Control> AllControls(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            yield return child;
            foreach (var nested in AllControls(child))
                yield return nested;
        }
    }

    private void HotkeyBox_KeyDown(object? sender, KeyEventArgs e)
    {
        e.SuppressKeyPress = true;
        e.Handled = true;

        if (e.KeyCode is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin)
            return;

        var parts = new List<string>();
        if (e.Control) parts.Add("Ctrl");
        if (e.Alt) parts.Add("Alt");
        if (e.Shift) parts.Add("Shift");
        if (e.KeyCode != Keys.None)
        {
            string key = e.KeyCode switch
            {
                Keys.Space => "Space",
                Keys.Escape => "Esc",
                Keys.Return => "Enter",
                Keys.Tab => "Tab",
                _ when e.KeyCode >= Keys.F1 && e.KeyCode <= Keys.F24 => e.KeyCode.ToString(),
                _ when e.KeyCode >= Keys.A && e.KeyCode <= Keys.Z => e.KeyCode.ToString(),
                _ when e.KeyCode >= Keys.D0 && e.KeyCode <= Keys.D9 => ((char)('0' + (e.KeyCode - Keys.D0))).ToString(),
                _ => e.KeyCode.ToString()
            };
            parts.Add(key);
        }

        if (parts.Count >= 2)
        {
            _hotkeyBox.Text = string.Join("+", parts);
            _status.Text = "";
        }
        else
        {
            _status.ForeColor = Color.Orange;
            _status.Text = "Nutze einen Modifier (Ctrl/Alt/Shift) + Taste.";
        }
    }

    private void SaveSettings()
    {
        var hotkey = _hotkeyBox.Text.Trim();
        if (!HotkeyManager.TryParse(hotkey, out _, out _))
        {
            _status.ForeColor = Color.Orange;
            _status.Text = "Ungültiger Hotkey. Beispiel: Ctrl+Space";
            return;
        }

        _settings.Hotkey = HotkeyManager.Normalize(hotkey);
        _settings.SearchEnginePrefix = SanitizePrefix(_googleBox.Text, "g");
        _settings.YouTubePrefix = SanitizePrefix(_ytBox.Text, "yt");
        _settings.GitHubPrefix = SanitizePrefix(_ghBox.Text, "gh");
        _settings.Autostart = _autostartBox.Checked;
        _settings.ThemeMode = IndexToThemeMode(_themeBox.SelectedIndex) switch
        {
            ThemeMode.Light => "Light",
            ThemeMode.System => "System",
            _ => "Dark"
        };
        _settings.Save();

        _status.ForeColor = _palette.Accent;
        _status.Text = "Gespeichert.";
        DialogResult = DialogResult.OK;
        Close();
    }

    private void CancelAndClose()
    {
        DialogResult = DialogResult.Cancel;
        Close();
    }

    private static string SanitizePrefix(string value, string fallback)
    {
        var v = value.Trim();
        if (string.IsNullOrWhiteSpace(v)) return fallback;
        v = v.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
        return v.ToLowerInvariant();
    }

    private static ThemeMode ParseThemeMode(string? mode)
    {
        if (string.Equals(mode, "Light", StringComparison.OrdinalIgnoreCase)) return ThemeMode.Light;
        if (string.Equals(mode, "System", StringComparison.OrdinalIgnoreCase)) return ThemeMode.System;
        return ThemeMode.Dark;
    }

    private static ThemeMode IndexToThemeMode(int index) => index switch
    {
        1 => ThemeMode.Light,
        2 => ThemeMode.System,
        _ => ThemeMode.Dark
    };

    private static int ThemeModeToIndex(ThemeMode mode) => mode switch
    {
        ThemeMode.Light => 1,
        ThemeMode.System => 2,
        _ => 0
    };

    private static GraphicsPath Rounded(Rectangle rect, int radius)
    {
        var path = new GraphicsPath();
        int d = Math.Min(radius * 2, Math.Min(rect.Width, rect.Height));
        if (d <= 0) d = 1;
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
