namespace CrispRun;

internal sealed class SettingsForm : Form
{
    private readonly AppSettings _settings;
    private readonly TextBox _hotkeyBox;
    private readonly CheckBox _autostartBox;
    private readonly TextBox _googleBox;
    private readonly TextBox _ytBox;
    private readonly TextBox _ghBox;
    private readonly ComboBox _themeBox;
    private readonly Label _status;

    private static Color Bg => Theme.Current.Bg;
    private static Color Panel => Theme.Current.Selection; // subtle panel surface
    private static Color Border => Theme.Current.Border;
    private static Color TextColor => Theme.Current.Text;
    private static Color Muted => Theme.Current.Muted;
    private static Color Accent => Theme.Current.Accent;

    public SettingsForm(AppSettings settings)
    {
        _settings = settings;

        Text = "CrispRun Settings";
        BackColor = Bg;
        ForeColor = TextColor;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(480, 514);
        Font = new Font("Segoe UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point);

        var title = new Label
        {
            Text = "CrispRun Settings",
            Font = new Font("Segoe UI Semibold", 16f, FontStyle.Regular, GraphicsUnit.Point),
            ForeColor = TextColor,
            AutoSize = true,
            Location = new Point(24, 20)
        };

        var subtitle = new Label
        {
            Text = "Customize your launcher hotkey, prefixes, and startup behavior.",
            ForeColor = Muted,
            AutoSize = true,
            Location = new Point(24, 54)
        };

        int y = 96;
        _hotkeyBox = AddLabeledBox("Global hotkey", _settings.Hotkey, y, out _);
        _hotkeyBox.ReadOnly = true;
        _hotkeyBox.PlaceholderText = "Press a key combination...";
        _hotkeyBox.KeyDown += HotkeyBox_KeyDown;
        _hotkeyBox.BackColor = Panel;
        _hotkeyBox.ForeColor = TextColor;

        var hint = new Label
        {
            Text = "Click the field and press your shortcut (e.g. Ctrl+Space).",
            ForeColor = Muted,
            AutoSize = true,
            Location = new Point(24, y + 54)
        };

        y += 92;
        _googleBox = AddLabeledBox("Google prefix", _settings.SearchEnginePrefix, y, out _);
        y += 58;
        _ytBox = AddLabeledBox("YouTube prefix", _settings.YouTubePrefix, y, out _);
        y += 58;
        _ghBox = AddLabeledBox("GitHub prefix", _settings.GitHubPrefix, y, out _);

        y += 62;
        _autostartBox = new CheckBox
        {
            Text = "Start CrispRun with Windows",
            Checked = _settings.Autostart,
            ForeColor = TextColor,
            AutoSize = true,
            Location = new Point(24, y)
        };

        y += 38;
        var themeLabel = new Label
        {
            Text = "Appearance",
            ForeColor = Muted,
            AutoSize = true,
            Location = new Point(24, y)
        };
        _themeBox = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Location = new Point(180, y - 3),
            Width = 260,
            BackColor = Panel,
            ForeColor = TextColor,
            FlatStyle = FlatStyle.Flat
        };
        _themeBox.Items.AddRange(new object[] { "Dark", "Light", "System" });
        _themeBox.SelectedItem = NormalizeThemeMode(_settings.ThemeMode);
        _themeBox.SelectedIndexChanged += (_, _) =>
            ApplyTheme(Theme.Resolve(ParseThemeMode(_themeBox.SelectedItem?.ToString())));
        Controls.Add(themeLabel);
        Controls.Add(_themeBox);

        // 20 px below the appearance row, 16 px above the bottom edge
        int buttonY = y + 45;

        _status = new Label
        {
            Text = "",
            ForeColor = Accent,
            AutoSize = true,
            Location = new Point(24, buttonY + 8),
            Tag = "accent"
        };

        var save = MakeButton("Save", 264, buttonY);
        save.Click += (_, _) => SaveSettings();

        var cancel = MakeButton("Cancel", 372, buttonY);
        cancel.Click += (_, _) => Close();

        var version = new Label
        {
            Text = "CrispRun v" + Updater.CurrentVersion,
            ForeColor = Muted,
            AutoSize = true,
            Location = new Point(388, buttonY + 8)
        };

        Controls.AddRange([title, subtitle, hint, _autostartBox, _status, save, cancel, version]);

        ApplyTheme(Theme.Resolve(ParseThemeMode(_settings.ThemeMode)));

        // Set icon if available
        try
        {
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        }
        catch { }
    }

    private void ApplyTheme(ThemePalette palette)
    {
        SuspendLayout();
        BackColor = palette.Bg;
        ForeColor = palette.Text;
        foreach (Control control in Controls)
            ApplyThemeTo(control, palette);
        ResumeLayout();
        Invalidate(true);
    }

    private static void ApplyThemeTo(Control control, ThemePalette palette)
    {
        switch (control)
        {
            case Label label:
                label.ForeColor = label.Tag as string == "accent"
                    ? palette.Accent
                    : label.Font.Size >= 12 ? palette.Text : palette.Muted;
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
            case Button button:
                button.BackColor = palette.InputBg;
                button.ForeColor = palette.Text;
                button.FlatAppearance.BorderColor = palette.Border;
                break;
        }

        foreach (Control child in control.Controls)
            ApplyThemeTo(child, palette);
    }

    private static ThemeMode ParseThemeMode(string? mode)
    {
        if (string.Equals(mode, "Light", StringComparison.OrdinalIgnoreCase)) return ThemeMode.Light;
        if (string.Equals(mode, "System", StringComparison.OrdinalIgnoreCase)) return ThemeMode.System;
        return ThemeMode.Dark;
    }

    private TextBox AddLabeledBox(string label, string value, int y, out Label lbl)
    {
        lbl = new Label
        {
            Text = label,
            ForeColor = Muted,
            AutoSize = true,
            Location = new Point(24, y)
        };
        var box = new TextBox
        {
            Text = value,
            Location = new Point(180, y - 3),
            Width = 260,
            BackColor = Panel,
            ForeColor = TextColor,
            BorderStyle = BorderStyle.FixedSingle
        };
        Controls.Add(lbl);
        Controls.Add(box);
        return box;
    }

    private Button MakeButton(string text, int x, int y)
    {
        var btn = new Button
        {
            Text = text,
            Location = new Point(x, y),
            Size = new Size(90, 32),
            FlatStyle = FlatStyle.Flat,
            BackColor = Panel,
            ForeColor = TextColor
        };
        btn.FlatAppearance.BorderColor = Border;
        Controls.Add(btn);
        return btn;
    }

    private void HotkeyBox_KeyDown(object? sender, KeyEventArgs e)
    {
        e.SuppressKeyPress = true;
        e.Handled = true;

        if (e.KeyCode == Keys.ControlKey || e.KeyCode == Keys.ShiftKey || e.KeyCode == Keys.Menu || e.KeyCode == Keys.LWin || e.KeyCode == Keys.RWin)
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
            _status.Text = "Use a modifier (Ctrl/Alt/Shift) + a key.";
        }
    }

    private void SaveSettings()
    {
        var hotkey = _hotkeyBox.Text.Trim();
        if (!HotkeyManager.TryParse(hotkey, out _, out _))
        {
            _status.ForeColor = Color.Orange;
            _status.Text = "Invalid hotkey. Example: Ctrl+Space";
            return;
        }

        _settings.Hotkey = HotkeyManager.Normalize(hotkey);
        _settings.SearchEnginePrefix = SanitizePrefix(_googleBox.Text, "g");
        _settings.YouTubePrefix = SanitizePrefix(_ytBox.Text, "yt");
        _settings.GitHubPrefix = SanitizePrefix(_ghBox.Text, "gh");
        _settings.Autostart = _autostartBox.Checked;
        _settings.ThemeMode = _themeBox.SelectedItem?.ToString() ?? "Dark";
        _settings.Save();

        _status.ForeColor = Accent;
        _status.Text = "Saved.";
        Close();
    }

    private static string SanitizePrefix(string value, string fallback)
    {
        var v = value.Trim();
        if (string.IsNullOrWhiteSpace(v)) return fallback;
        // single token
        v = v.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
        return v.ToLowerInvariant();
    }

    private static string NormalizeThemeMode(string? mode)
    {
        if (string.Equals(mode, "Light", StringComparison.OrdinalIgnoreCase)) return "Light";
        if (string.Equals(mode, "System", StringComparison.OrdinalIgnoreCase)) return "System";
        return "Dark";
    }
}
