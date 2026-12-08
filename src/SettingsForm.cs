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
    private readonly MarketplacePluginService? _marketplace;
    private readonly Func<string, bool>? _tryRegisterHotkey;
    private readonly RoundedField _hotkeyField;
    private readonly ThemedButton _hotkeyResetBtn;
    private readonly ToggleSwitch _autostartToggle;
    private readonly ToggleSwitch _soundToggle;
    private readonly ToggleSwitch _suppressFullscreenToggle;
    private readonly ThemedButton _soundTestBtn;
    private readonly RoundedField _googleField;
    private readonly RoundedField _ytField;
    private readonly RoundedField _ghField;
    private readonly SegmentedControl _themeSegments;
    private readonly Label _status;
    private readonly Label _marketplaceStatus;
    private readonly LinkButton _marketplaceManageLink;
    private readonly ThemedButton _saveBtn;
    private readonly ThemedButton _cancelBtn;
    private readonly LinkButton _updateLink;
    private readonly LinkButton _uninstallLink;

    private readonly Panel _header;
    private readonly Panel _closeBtn;
    private bool _closeHover;

    private ThemePalette _palette;

    public SettingsForm(AppSettings settings, MarketplacePluginService? marketplace = null, Func<string, bool>? tryRegisterHotkey = null)
    {
        _settings = settings;
        _marketplace = marketplace;
        _tryRegisterHotkey = tryRegisterHotkey;
        _palette = Theme.Resolve(ParseThemeMode(settings.ThemeMode));

        Text = "CrispRun - Einstellungen";
        FormBorderStyle = FormBorderStyle.None;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(500, 608);
        Font = new Font("Segoe UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point);
        KeyPreview = true;
        DoubleBuffered = true;
        Padding = new Padding(1);

        // ---- Header -------------------------------------------------------
        _header = new BufferedPanel { Dock = DockStyle.Top, Height = 52 };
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
            BackColor = Color.Transparent
        };
        _closeBtn.Paint += CloseBtn_Paint;
        _closeBtn.MouseEnter += (_, _) => { _closeHover = true; _closeBtn.Invalidate(); };
        _closeBtn.MouseLeave += (_, _) => { _closeHover = false; _closeBtn.Invalidate(); };
        _closeBtn.Click += (_, _) => CancelAndClose();

        _header.Controls.Add(title);
        _header.Controls.Add(subtitle);
        _header.Controls.Add(_closeBtn);

        // Explicit layout: anchoring alone misplaces the panel under DPI scaling.
        void LayoutClose() => _closeBtn.Location = new Point(_header.Width - _closeBtn.Width - 8, 10);
        _header.Resize += (_, _) => LayoutClose();
        LayoutClose();

        // ---- Hotkey -------------------------------------------------------
        var hotkeyLabel = MakeLabel("Globaler Hotkey", 24, 78);
        _hotkeyField = new RoundedField(settings.Hotkey, readOnly: true) { Location = new Point(140, 72), Size = new Size(242, 32) };
        _hotkeyField.SuppressCaret = true;
        _hotkeyField.Box.KeyDown += HotkeyBox_KeyDown;

        _hotkeyResetBtn = new ThemedButton("Standard")
        {
            Location = new Point(390, 72),
            Size = new Size(82, 32),
            Font = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point)
        };

        var hint = new Label
        {
            Text = "Klicke das Feld an und drücke deine Kombination (z. B. Ctrl+Space).",
            AutoSize = true,
            Font = new Font("Segoe UI", 8.25f, FontStyle.Regular, GraphicsUnit.Point),
            Location = new Point(24, 112),
            BackColor = Color.Transparent
        };

        // ---- Options ------------------------------------------------------
        _autostartToggle = new ToggleSwitch { Location = new Point(24, 140) };
        _autostartToggle.IsOn = settings.Autostart;

        var autostartLabel = MakeLabel("Mit Windows starten (Autostart)", 74, 143);

        _soundToggle = new ToggleSwitch { Location = new Point(24, 170) };
        _soundToggle.IsOn = settings.PlayLaunchSound;

        var soundLabel = MakeLabel("Sound beim Starten von Apps abspielen", 74, 173);

        _soundTestBtn = new ThemedButton("Testen")
        {
            Location = new Point(390, 168),
            Size = new Size(82, 32),
            Font = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point)
        };
        _soundTestBtn.Click += (_, _) => LaunchSound.Play();

        _suppressFullscreenToggle = new ToggleSwitch { Location = new Point(24, 200) };
        _suppressFullscreenToggle.IsOn = settings.SuppressHotkeyInFullscreen;
        var suppressFullscreenLabel = MakeLabel("Hotkeys in Vollbild-Spielen automatisch pausieren", 74, 203);

        // ---- Web search ---------------------------------------------------
        var webSection = new SectionHeader("WEB-SUCHE") { Location = new Point(24, 250), Width = 452 };

        var googleLabel = MakeLabel("Google-Präfix", 24, 278);
        _googleField = new RoundedField(settings.SearchEnginePrefix) { Location = new Point(140, 272), Size = new Size(332, 32) };

        var ytLabel = MakeLabel("YouTube-Präfix", 24, 318);
        _ytField = new RoundedField(settings.YouTubePrefix) { Location = new Point(140, 312), Size = new Size(332, 32) };

        var ghLabel = MakeLabel("GitHub-Präfix", 24, 358);
        _ghField = new RoundedField(settings.GitHubPrefix) { Location = new Point(140, 352), Size = new Size(332, 32) };

        // ---- Marketplace plugins ------------------------------------------
        int pluginCount = _marketplace?.Count ?? 0;
        _marketplaceStatus = new Label
        {
            Text = MarketplaceStatusText(pluginCount),
            AutoSize = true,
            Location = new Point(24, 394),
            BackColor = Color.Transparent,
            Tag = "muted"
        };

        _marketplaceManageLink = new LinkButton("Im CrispLauncher verwalten")
        {
            Location = new Point(24, 395),
            Size = new Size(170, 18)
        };
        _marketplaceManageLink.Click += (_, _) => MarketplacePluginService.OpenInCrispLauncher();
        void LayoutMarketplaceLink() =>
            _marketplaceManageLink.Location = new Point(_marketplaceStatus.Right + 10, _marketplaceStatus.Top + 1);
        _marketplaceStatus.SizeChanged += (_, _) => LayoutMarketplaceLink();
        LayoutMarketplaceLink();

        // ---- Appearance ---------------------------------------------------
        var appearanceSection = new SectionHeader("DARSTELLUNG") { Location = new Point(24, 440), Width = 452 };

        var themeLabel = MakeLabel("Design", 24, 470);
        _themeSegments = new SegmentedControl(["Dunkel", "Hell", "System"])
        {
            Location = new Point(140, 464),
            Size = new Size(332, 30)
        };
        _themeSegments.SelectedIndex = ThemeModeToIndex(ParseThemeMode(settings.ThemeMode));
        _themeSegments.SelectionChanged += () =>
            ApplyTheme(Theme.Resolve(IndexToThemeMode(_themeSegments.SelectedIndex)));

        // ---- Footer -------------------------------------------------------
        _status = new Label
        {
            Name = "UpdateStatusLabel",
            Text = "",
            AutoSize = true,
            Location = new Point(24, 506),
            BackColor = Color.Transparent,
            Tag = "accent"
        };

        _hotkeyResetBtn.Click += (_, _) =>
        {
            _hotkeyField.Box.Text = "Ctrl+Space";
            _status.ForeColor = _palette.Accent;
            _status.Text = "Standard-Hotkey wiederhergestellt.";
        };

        var version = new Label
        {
            Text = "CrispRun v" + Updater.CurrentVersion,
            AutoSize = true,
            Location = new Point(24, 568),
            BackColor = Color.Transparent,
            Tag = "muted"
        };

        _saveBtn = new ThemedButton("Speichern", ThemedButtonLook.Accent)
        {
            Location = new Point(274, 522),
            Size = new Size(100, 34)
        };
        _saveBtn.Click += (_, _) => SaveSettings();

        _cancelBtn = new ThemedButton("Abbrechen")
        {
            Location = new Point(386, 522),
            Size = new Size(90, 34)
        };
        _cancelBtn.Click += (_, _) => CancelAndClose();

        _updateLink = new LinkButton("Nach Updates suchen")
        {
            Location = new Point(130, 570),
            Size = new Size(138, 18)
        };
        _updateLink.Click += (_, _) =>
        {
            _status.ForeColor = _palette.Accent;
            _status.Text = "Suche nach Updates...";
            _ = Updater.CheckAsync(this, interactive: true);
        };

        _uninstallLink = new LinkButton("Deinstallieren")
        {
            Location = new Point(276, 570),
            Size = new Size(96, 18)
        };
        _uninstallLink.Click += (_, _) =>
        {
            if (Uninstaller.Run(this))
            {
                Close();
                Application.Exit();
            }
        };

        AcceptButton = _saveBtn;
        CancelButton = _cancelBtn;

        Controls.AddRange([_header, hotkeyLabel, _hotkeyField, _hotkeyResetBtn, hint,
            _autostartToggle, autostartLabel,
            _soundToggle, soundLabel, _soundTestBtn,
            _suppressFullscreenToggle, suppressFullscreenLabel,
            webSection, googleLabel, _googleField, ytLabel, _ytField, ghLabel, _ghField,
            _marketplaceStatus, _marketplaceManageLink,
            appearanceSection, themeLabel, _themeSegments,
            _status, version, _saveBtn, _cancelBtn, _updateLink, _uninstallLink]);

        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        ApplyTheme(_palette);

        // Avoid blue selected-all text in the hotkey field on open.
        Shown += (_, _) =>
        {
            ActiveControl = null;
            _hotkeyField.Box.SelectionLength = 0;
            _hotkeyField.Box.SelectionStart = 0;
            LayoutMarketplaceLink();
        };

        if (_marketplace != null)
        {
            _marketplace.Changed += Marketplace_Changed;
            FormClosed += (_, _) => _marketplace.Changed -= Marketplace_Changed;
        }
    }

    private Label MakeLabel(string text, int x, int y) => new()
    {
        Text = text,
        AutoSize = true,
        Location = new Point(x, y),
        BackColor = Color.Transparent
    };

    // Note: WS_EX_COMPOSITED intentionally not used here.
    // It can cause GDI text overdraw artifacts in this mixed-control layout.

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
        bool light = Painting.IsLight(_palette.Bg);

        if (_closeHover)
        {
            using var bg = new SolidBrush(light ? Color.FromArgb(255, 232, 232) : Color.FromArgb(52, 40, 46));
            using var path = Painting.Rounded(rect, 6);
            g.FillPath(bg, path);
        }

        var color = _closeHover
            ? (light ? Color.FromArgb(255, 69, 58) : Color.FromArgb(255, 120, 130))
            : _palette.Muted;
        using var pen = new Pen(color, 1.7f);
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
                case SectionHeader section:
                    section.ApplyPalette(palette);
                    break;
                case RoundedField field:
                    field.ApplyPalette(palette);
                    break;
                case ToggleSwitch toggle:
                    toggle.ApplyPalette(palette);
                    break;
                case SegmentedControl segments:
                    segments.ApplyPalette(palette);
                    break;
                case ThemedButton button:
                    button.ApplyPalette(palette);
                    break;
                case LinkButton link:
                    link.ApplyPalette(palette);
                    break;
                case Label label:
                    label.ForeColor = (label.Tag as string) switch
                    {
                        "accent" => palette.Accent,
                        "muted" => palette.Muted,
                        _ => palette.Muted
                    };
                    break;
            }
        }

        foreach (Control control in _header.Controls)
        {
            if (control is Label label)
                label.ForeColor = label.Font.Size >= 12f ? palette.Text : palette.Muted;
        }

        ResumeLayout(true);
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

    private void Marketplace_Changed()
    {
        if (IsDisposed) return;
        int pluginCount = _marketplace?.Count ?? 0;
        _marketplaceStatus.Text = MarketplaceStatusText(pluginCount);
    }

    private static string MarketplaceStatusText(int count) =>
        count == 1
            ? "Crisp Marketplace: 1 aktives Plugin geladen"
            : $"Crisp Marketplace: {count} aktive Plugins geladen";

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
            _hotkeyField.Box.Text = string.Join("+", parts);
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
        var hotkey = _hotkeyField.Box.Text.Trim();
        if (!HotkeyManager.TryParse(hotkey, out _, out _))
        {
            _status.ForeColor = Color.Orange;
            _status.Text = "Ungültiger Hotkey. Beispiel: Ctrl+Space";
            return;
        }

        string normalizedHotkey = HotkeyManager.Normalize(hotkey);
        bool hotkeyChanged = !string.Equals(_settings.Hotkey, normalizedHotkey, StringComparison.OrdinalIgnoreCase);

        // Apply + persist settings first so the hotkey is saved even if registration fails.
        _settings.Hotkey = normalizedHotkey;
        _settings.SearchEnginePrefix = SanitizePrefix(_googleField.Box.Text, "g");
        _settings.YouTubePrefix = SanitizePrefix(_ytField.Box.Text, "yt");
        _settings.GitHubPrefix = SanitizePrefix(_ghField.Box.Text, "gh");
        _settings.Autostart = _autostartToggle.IsOn;
        _settings.PlayLaunchSound = _soundToggle.IsOn;
        _settings.SuppressHotkeyInFullscreen = _suppressFullscreenToggle.IsOn;
        _settings.ThemeMode = IndexToThemeMode(_themeSegments.SelectedIndex) switch
        {
            ThemeMode.Light => "Light",
            ThemeMode.System => "System",
            _ => "Dark"
        };
        _settings.Save();

        if (_tryRegisterHotkey != null)
        {
            bool ok = _tryRegisterHotkey(normalizedHotkey);
            if (!ok)
            {
                _status.ForeColor = Color.Orange;
                _status.Text = "Hotkey gespeichert, aber Registrierung fehlgeschlagen (belegt). Bitte andere Kombination wählen.";
                return;
            }
        }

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
}

// ---------------------------------------------------------------------------
// Small self-painted controls so the whole dialog shares one visual language.
// ---------------------------------------------------------------------------

internal static class Painting
{
    public static bool IsLight(Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) > 140;

    public static Color Mix(Color a, Color b, float t) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * t),
        (int)(a.G + (b.G - a.G) * t),
        (int)(a.B + (b.B - a.B) * t));

    public static GraphicsPath Rounded(Rectangle rect, int radius)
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

internal sealed class SectionHeader : Control
{
    private ThemePalette _palette = ThemePalette.Dark;

    public SectionHeader(string text)
    {
        Text = text;
        Height = 22;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        Font = new Font("Segoe UI Semibold", 8.25f, FontStyle.Bold, GraphicsUnit.Point);
    }

    public void ApplyPalette(ThemePalette palette)
    {
        _palette = palette;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        TextRenderer.DrawText(g, Text, Font, new Point(0, (Height - TextRenderer.MeasureText(Text, Font).Height) / 2),
            _palette.Muted, TextFormatFlags.NoPadding);
        int textWidth = TextRenderer.MeasureText(g, Text, Font, Size.Empty, TextFormatFlags.NoPadding).Width;
        int lineY = Height / 2 + 1;
        using var pen = new Pen(_palette.Border);
        g.DrawLine(pen, textWidth + 10, lineY, Width, lineY);
    }
}

internal sealed class RoundedField : Panel
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool HideCaret(IntPtr hWnd);

    public readonly TextBox Box;
    private ThemePalette _palette = ThemePalette.Dark;
    private bool _focused;

    /// <summary>Hides the blinking caret (e.g. for a shortcut recorder field).</summary>
    public bool SuppressCaret;

    public RoundedField(string text, bool readOnly = false)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        Height = 32;
        Box = new TextBox
        {
            Text = text,
            BorderStyle = BorderStyle.None,
            ReadOnly = readOnly,
            Anchor = AnchorStyles.Left | AnchorStyles.Right
        };
        Box.GotFocus += (_, _) => { _focused = true; HideBoxCaret(); Invalidate(); };
        Box.LostFocus += (_, _) => { _focused = false; Invalidate(); };
        Box.MouseDown += (_, _) => HideBoxCaret();
        Box.MouseUp += (_, _) => HideBoxCaret();
        Box.KeyUp += (_, _) => HideBoxCaret();
        Box.TextChanged += (_, _) => HideBoxCaret();
        Controls.Add(Box);
    }

    public void ApplyPalette(ThemePalette palette)
    {
        _palette = palette;
        Box.BackColor = palette.InputBg;
        Box.ForeColor = palette.Text;
        Invalidate();
    }

    private void HideBoxCaret()
    {
        if (!SuppressCaret || !Box.IsHandleCreated) return;
        try { HideCaret(Box.Handle); } catch { }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (Box != null)
            Box.SetBounds(11, Math.Max(0, (Height - Box.PreferredHeight) / 2), Math.Max(10, Width - 22), Box.PreferredHeight);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? _palette.Bg);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = Painting.Rounded(rect, 8);
        using var fill = new SolidBrush(_palette.InputBg);
        g.FillPath(fill, path);

        bool light = Painting.IsLight(_palette.Bg);
        var borderColor = _focused
            ? (light ? ColorTranslator.FromHtml("#007AFF") : ColorTranslator.FromHtml("#00E5FF"))
            : (light ? ColorTranslator.FromHtml("#D1D1D6") : ColorTranslator.FromHtml("#2A3241"));
        using var pen = new Pen(borderColor, _focused ? 1.5f : 1f);
        g.DrawPath(pen, path);
    }
}

internal enum ThemedButtonLook
{
    Subtle,
    Accent,
    Ghost
}

internal sealed class ThemedButton : Button
{
    private readonly ThemedButtonLook _look;
    private ThemePalette _palette = ThemePalette.Dark;
    private bool _hover;
    private bool _pressed;
    private bool _focused;

    public ThemedButton(string text, ThemedButtonLook look = ThemedButtonLook.Subtle)
    {
        Text = text;
        _look = look;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        FlatAppearance.MouseOverBackColor = Color.Transparent;
        FlatAppearance.MouseDownBackColor = Color.Transparent;
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.Selectable, true);
        Font = new Font("Segoe UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point);
    }

    public void ApplyPalette(ThemePalette palette)
    {
        _palette = palette;
        BackColor = palette.Bg;
        Invalidate();
    }

    protected override void OnGotFocus(EventArgs e) { _focused = true; Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { _focused = false; Invalidate(); base.OnLostFocus(e); }
    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs mevent) { _pressed = true; Invalidate(); base.OnMouseDown(mevent); }
    protected override void OnMouseUp(MouseEventArgs mevent) { _pressed = false; Invalidate(); base.OnMouseUp(mevent); }

    protected override void OnPaint(PaintEventArgs pevent)
    {
        var g = pevent.Graphics;
        g.Clear(Parent?.BackColor ?? _palette.Bg);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        bool light = Painting.IsLight(_palette.Bg);
        var accent = light ? ColorTranslator.FromHtml("#007AFF") : ColorTranslator.FromHtml("#00E5FF");
        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = Painting.Rounded(rect, _look == ThemedButtonLook.Ghost ? 6 : 8);

        Color fill;
        Color textColor;
        Color border;

        switch (_look)
        {
            case ThemedButtonLook.Accent:
                fill = _palette.Accent;
                if (_hover) fill = Painting.Mix(fill, Painting.IsLight(fill) ? Color.Black : Color.White, 0.08f);
                if (_pressed) fill = Painting.Mix(fill, Color.Black, 0.12f);
                textColor = Painting.IsLight(fill) ? Color.FromArgb(11, 18, 32) : Color.White;
                border = fill;
                break;

            case ThemedButtonLook.Ghost:
                fill = _hover ? Color.FromArgb(26, accent) : Color.Transparent;
                if (_pressed) fill = Color.FromArgb(44, accent);
                textColor = accent;
                border = Color.Transparent;
                break;

            default:
                fill = _hover ? _palette.Selection : _palette.Bg;
                if (_pressed) fill = Painting.Mix(fill, _palette.Text, 0.08f);
                textColor = _palette.Text;
                border = _palette.Border;
                break;
        }

        if (fill.A > 0)
        {
            using var brush = new SolidBrush(fill);
            g.FillPath(brush, path);
        }

        if (border.A > 0)
        {
            using var pen = new Pen(border);
            g.DrawPath(pen, path);
        }

        TextRenderer.DrawText(g, Text, Font, rect, textColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);

        // Clean, antialiased focus ring only for real keyboard focus (no leftover ring after mouse click).
        if (_focused && ShowFocusCues)
        {
            var ring = new Rectangle(1, 1, Width - 3, Height - 3);
            using var ringPath = Painting.Rounded(ring, _look == ThemedButtonLook.Ghost ? 5 : 7);
            using var ringPen = new Pen(accent, 1.5f);
            g.DrawPath(ringPen, ringPath);
        }
    }
}


internal sealed class LinkButton : Control
{
    private ThemePalette _palette = ThemePalette.Dark;
    private bool _hover;

    public LinkButton(string text)
    {
        Text = text;
        Cursor = Cursors.Hand;
        TabStop = false;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.Selectable, true);
        Font = new Font("Segoe UI", 8.75f, FontStyle.Regular, GraphicsUnit.Point);
    }

    public void ApplyPalette(ThemePalette palette)
    {
        _palette = palette;
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? _palette.Bg);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        bool light = Painting.IsLight(_palette.Bg);
        var accent = light ? ColorTranslator.FromHtml("#007AFF") : ColorTranslator.FromHtml("#00E5FF");
        var color = _hover ? Painting.Mix(accent, Painting.IsLight(accent) ? Color.Black : Color.White, 0.15f) : accent;

        using var font = _hover
            ? new Font(Font.FontFamily, Font.Size, FontStyle.Underline, Font.Unit)
            : new Font(Font.FontFamily, Font.Size, FontStyle.Regular, Font.Unit);
        TextRenderer.DrawText(g, Text, font, ClientRectangle, color,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
    }
}
internal sealed class BufferedPanel : Panel
{
    public BufferedPanel() => DoubleBuffered = true;
}

internal sealed class ToggleSwitch : Control
{
    private ThemePalette _palette = ThemePalette.Dark;
    private bool _hover;
    private bool _isOn;
    private float _t;
    private readonly System.Windows.Forms.Timer _anim;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool IsOn
    {
        get => _isOn;
        set
        {
            _isOn = value;
            _t = value ? 1f : 0f;
            _anim.Stop();
            Invalidate();
        }
    }

    public ToggleSwitch()
    {
        Size = new Size(44, 24);
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        _anim = new System.Windows.Forms.Timer { Interval = 15 };
        _anim.Tick += (_, _) => Animate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _anim.Dispose();
        base.Dispose(disposing);
    }

    public void ApplyPalette(ThemePalette palette)
    {
        _palette = palette;
        Invalidate();
    }

    private void Animate()
    {
        float target = _isOn ? 1f : 0f;
        float step = 0.18f;
        float next = _t + Math.Sign(target - _t) * step;
        if ((target - _t) * (target - next) <= 0f || Math.Abs(target - next) < 0.01f)
        {
            _t = target;
            _anim.Stop();
        }
        else
        {
            _t = next;
        }
        Invalidate();
    }

    protected override void OnClick(EventArgs e)
    {
        _isOn = !_isOn;
        _anim.Start();
        base.OnClick(e);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? _palette.Bg);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        // Inset track so rounded edges are never clipped.
        var track = new Rectangle(1, (Height - 20) / 2, Width - 3, 20);
        using var path = Painting.Rounded(track, 10);

        // Smooth color blend based on animated position.
        var offColor = _hover ? Painting.Mix(_palette.Border, _palette.Muted, 0.35f) : Painting.Mix(_palette.Border, _palette.Muted, 0.15f);
        var onColor = _palette.Accent;
        var trackColor = Painting.Mix(offColor, onColor, EaseOut(_t));
        using (var brush = new SolidBrush(trackColor)) g.FillPath(brush, path);

        int knob = 14;
        float xOff = track.X + 3;
        float xOn = track.Right - knob - 3;
        float knobX = xOff + (xOn - xOff) * EaseOut(_t);
        float knobY = track.Y + (track.Height - knob) / 2f;

        using (var shadow = new SolidBrush(Color.FromArgb(40, 0, 0, 0)))
            g.FillEllipse(shadow, knobX, knobY + 1f, knob, knob);
        using (var knobBrush = new SolidBrush(Color.White))
            g.FillEllipse(knobBrush, knobX, knobY, knob, knob);
    }

    private static float EaseOut(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return 1f - (1f - t) * (1f - t);
    }
}

internal sealed class SegmentedControl : Control
{
    private readonly string[] _items;
    private ThemePalette _palette = ThemePalette.Dark;
    private int _hoverIndex = -1;
    private Font _boldFont;
    private float _animIndex;
    private int _targetIndex;
    private readonly System.Windows.Forms.Timer _anim;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int SelectedIndex
    {
        get => _targetIndex;
        set
        {
            _targetIndex = Math.Clamp(value, 0, Math.Max(0, _items.Length - 1));
            _animIndex = _targetIndex;
            _anim.Stop();
            Invalidate();
        }
    }

    public event Action? SelectionChanged;

    public SegmentedControl(string[] items)
    {
        _items = items;
        Height = 30;
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        Font = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
        _boldFont = new Font(Font, FontStyle.Bold);
        _anim = new System.Windows.Forms.Timer { Interval = 15 };
        _anim.Tick += (_, _) => Animate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _anim.Dispose();
            _boldFont.Dispose();
        }
        base.Dispose(disposing);
    }

    public void ApplyPalette(ThemePalette palette)
    {
        _palette = palette;
        Invalidate();
    }

    private void Animate()
    {
        float diff = _targetIndex - _animIndex;
        if (Math.Abs(diff) < 0.01f)
        {
            _animIndex = _targetIndex;
            _anim.Stop();
            Invalidate();
            return;
        }

        float step = diff * 0.28f;
        if (Math.Abs(step) < 0.02f) step = Math.Sign(diff) * 0.02f;
        _animIndex += step;
        if (Math.Abs(_targetIndex - _animIndex) < 0.01f)
        {
            _animIndex = _targetIndex;
            _anim.Stop();
        }
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int index = e.X * _items.Length / Math.Max(1, Width);
        index = Math.Clamp(index, 0, _items.Length - 1);
        if (index != _hoverIndex) { _hoverIndex = index; Invalidate(); }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hoverIndex = -1;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        int index = Math.Clamp(e.X * _items.Length / Math.Max(1, Width), 0, _items.Length - 1);
        if (index == _targetIndex) return;
        _targetIndex = index;
        _anim.Start();
        SelectionChanged?.Invoke();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? _palette.Bg);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        bool light = Painting.IsLight(_palette.Bg);
        var accent = light ? ColorTranslator.FromHtml("#007AFF") : ColorTranslator.FromHtml("#00E5FF");
        var activeText = light ? Color.White : ColorTranslator.FromHtml("#091017");

        var track = new Rectangle(1, 1, Width - 3, Height - 3);
        using (var trackPath = Painting.Rounded(track, 8))
        using (var trackBrush = new SolidBrush(_palette.Selection))
            g.FillPath(trackBrush, trackPath);

        int segWidth = (Width - 2) / _items.Length;
        float pillX = 1 + _animIndex * segWidth + 3;
        var pill = new RectangleF(pillX, 4, segWidth - 6, Height - 9);
        using (var selPath = Painting.Rounded(Rectangle.Round(pill), 6))
        using (var selBrush = new SolidBrush(accent))
            g.FillPath(selBrush, selPath);

        for (int i = 0; i < _items.Length; i++)
        {
            var seg = new Rectangle(1 + i * segWidth, 1, segWidth, Height - 3);
            bool selected = i == _targetIndex;

            if (!selected && i == _hoverIndex)
            {
                var hoverRect = new Rectangle(seg.X + 3, 4, seg.Width - 6, Height - 9);
                using var hoverPath = Painting.Rounded(hoverRect, 6);
                using var hoverBrush = new SolidBrush(Color.FromArgb(28, _palette.Text));
                g.FillPath(hoverBrush, hoverPath);
            }

            float dist = Math.Abs(_animIndex - i);
            float t = Math.Clamp(1f - dist, 0f, 1f);
            var textColor = Painting.Mix(_palette.Muted, activeText, EaseOut(t));
            TextRenderer.DrawText(g, _items[i], selected ? _boldFont : Font, seg, textColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }
    }

    private static float EaseOut(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return 1f - (1f - t) * (1f - t);
    }
}


