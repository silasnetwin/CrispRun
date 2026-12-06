using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace CrispRun;

internal sealed class ResultsPanel : Control
{
    private List<SearchResult> _results = new();
    private int _scrollOffset;

    [System.ComponentModel.Browsable(false)]
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int SelectedIndex { get; set; }

    public int RowHeight => 48;
    public int VisibleRows => 7;

    private static readonly Color Bg = ColorTranslator.FromHtml("#141820");
    private static readonly Color Selection = ColorTranslator.FromHtml("#1E2634");
    private static readonly Color Muted = ColorTranslator.FromHtml("#8A96A8");
    private static readonly Color Accent = ColorTranslator.FromHtml("#4DD6E8");

    public event Action<int>? ResultClicked;
    public event Action<int>? ResultHover;

    public ResultsPanel()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw |
                 ControlStyles.UserPaint, true);
        BackColor = Bg;
        Cursor = Cursors.Hand;
    }

    public void SetResults(List<SearchResult> results, int selectedIndex)
    {
        _results = results;
        SelectedIndex = selectedIndex;
        if (_scrollOffset > Math.Max(0, _results.Count - 1)) _scrollOffset = 0;
        EnsureVisible();
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        ScrollBy(e.Delta);
    }

    public void ScrollBy(int wheelDelta)
    {
        if (_results.Count <= VisibleRows) return;
        int delta = wheelDelta > 0 ? -1 : 1;
        int maxOffset = Math.Max(0, _results.Count - VisibleRows);
        _scrollOffset = Math.Clamp(_scrollOffset + delta, 0, maxOffset);
        Invalidate();
    }

    public void EnsureVisible()
    {
        if (_results.Count == 0) { _scrollOffset = 0; return; }
        if (SelectedIndex < _scrollOffset) _scrollOffset = SelectedIndex;
        int maxVisible = VisibleRows;
        if (SelectedIndex >= _scrollOffset + maxVisible) _scrollOffset = SelectedIndex - maxVisible + 1;
        int maxOffset = Math.Max(0, _results.Count - maxVisible);
        _scrollOffset = Math.Clamp(_scrollOffset, 0, maxOffset);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Bg);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;

        int visibleCount = Math.Min(VisibleRows, Math.Max(0, _results.Count - _scrollOffset));
        for (int i = 0; i < visibleCount; i++)
        {
            int index = _scrollOffset + i;
            if (index >= _results.Count) break;
            var r = _results[index];
            int y = 6 + i * RowHeight;
            var rowRect = new Rectangle(8, y, Width - 16, RowHeight - 2);

            if (index == SelectedIndex)
            {
                using var selBrush = new SolidBrush(Selection);
                using var path = Rounded(rowRect, 10);
                g.FillPath(selBrush, path);

                // cyan accent bar on left
                var accentRect = new Rectangle(rowRect.X + 2, rowRect.Y + 8, 3, rowRect.Height - 16);
                using var accentBrush = new SolidBrush(Accent);
                using var accentPath = Rounded(accentRect, 2);
                g.FillPath(accentBrush, accentPath);
            }

            // icon / badge
            int iconX = 20;
            int iconY = y + (RowHeight - 24) / 2;
            var iconRect = new Rectangle(iconX, iconY, 24, 24);
            DrawIcon(g, r, iconRect);

            // text
            int textX = 56;
            var titleFont = Fonts.Title;
            var subFont = Fonts.Sub;
            var titleColor = (r.Kind == ResultKind.Calculator || r.Kind == ResultKind.Converter) ? Accent : Color.White;

            using (var b = new SolidBrush(titleColor))
            {
                g.DrawString(r.Title, titleFont, b, textX, y + 6);
            }

            if (!string.IsNullOrWhiteSpace(r.Subtitle))
            {
                using var b2 = new SolidBrush(Muted);
                string sub = TrimToWidth(g, r.Subtitle, subFont, Width - textX - 90);
                g.DrawString(sub, subFont, b2, textX, y + 26);
            }

            // kind badge on right
            string badge = r.Kind switch
            {
                ResultKind.Calculator => "Calculator",
                ResultKind.Converter => "Convert",
                ResultKind.SystemCommand => "Command",
                ResultKind.WebSearch => "Web",
                ResultKind.App => "App",
                _ => ""
            };
            if (!string.IsNullOrEmpty(badge))
            {
                var badgeSize = g.MeasureString(badge, subFont);
                float bx = Width - badgeSize.Width - 22;
                using var b3 = new SolidBrush(Color.FromArgb(120, Muted));
                g.DrawString(badge, subFont, b3, bx, y + 15);
            }
        }

        // subtle scroll indicator
        if (_results.Count > VisibleRows)
        {
            int maxOffset = _results.Count - VisibleRows;
            int trackH = VisibleRows * RowHeight;
            int thumbH = Math.Max(24, (int)(trackH * (VisibleRows / (float)_results.Count)));
            int thumbY = 6 + (int)((trackH - thumbH) * (_scrollOffset / (float)maxOffset));
            using var sb = new SolidBrush(Color.FromArgb(70, 140, 155, 175));
            var thumb = new Rectangle(Width - 6, thumbY, 3, thumbH);
            using var sp = Rounded(thumb, 1);
            g.FillPath(sb, sp);
        }
    }

    private static void DrawIcon(Graphics g, SearchResult r, Rectangle rect)
    {
        // Real app icon first
        if (r.Kind == ResultKind.App)
        {
            Bitmap? icon = r.Icon ?? (r.IconPath != null ? IconCache.Get(r.IconPath) : null);
            if (icon != null)
            {
                g.DrawImage(icon, rect);
                return;
            }
        }

        // Badge icons
        switch (r.Badge)
        {
            case "google":
                DrawGoogle(g, rect);
                return;
            case "youtube":
                DrawYouTube(g, rect);
                return;
            case "github":
                DrawGitHub(g, rect);
                return;
            case "calc":
                DrawCalc(g, rect);
                return;
            case "convert":
                DrawConvert(g, rect);
                return;
            case "system":
                DrawSystem(g, rect);
                return;
        }

        // fallback by kind
        if (r.Kind == ResultKind.WebSearch) { DrawWebFallback(g, rect); return; }
        if (r.Kind == ResultKind.Calculator) { DrawCalc(g, rect); return; }
        if (r.Kind == ResultKind.Converter) { DrawConvert(g, rect); return; }
        if (r.Kind == ResultKind.SystemCommand) { DrawSystem(g, rect); return; }

        // generic
        using var pen = new Pen(Color.FromArgb(90, Accent), 1.5f);
        using var bg = new SolidBrush(Color.FromArgb(40, 50, 65));
        using var p = Rounded(rect, 6);
        g.FillPath(bg, p);
        g.DrawPath(pen, p);
    }

    private static void DrawBadgeBg(Graphics g, Rectangle rect, Color bg, int radius = 6)
    {
        using var b = new SolidBrush(bg);
        using var p = Rounded(rect, radius);
        g.FillPath(b, p);
    }

    private static void DrawGoogle(Graphics g, Rectangle r)
    {
        DrawBadgeBg(g, r, Color.FromArgb(245, 247, 250));
        // Simplified multicolor G
        float cx = r.Left + r.Width / 2f;
        float cy = r.Top + r.Height / 2f;
        float rad = r.Width * 0.30f;
        float stroke = 2.4f;
        using (var penRed = new Pen(Color.FromArgb(234, 67, 53), stroke)) g.DrawArc(penRed, cx - rad, cy - rad, rad * 2, rad * 2, -45, -90);
        using (var penYellow = new Pen(Color.FromArgb(251, 188, 5), stroke)) g.DrawArc(penYellow, cx - rad, cy - rad, rad * 2, rad * 2, 135, 70);
        using (var penGreen = new Pen(Color.FromArgb(52, 168, 83), stroke)) g.DrawArc(penGreen, cx - rad, cy - rad, rad * 2, rad * 2, 45, 90);
        using (var penBlue = new Pen(Color.FromArgb(66, 133, 244), stroke)) g.DrawArc(penBlue, cx - rad, cy - rad, rad * 2, rad * 2, -45, 90);
        using (var penBlue2 = new Pen(Color.FromArgb(66, 133, 244), stroke))
        {
            g.DrawLine(penBlue2, cx, cy, cx + rad + 0.5f, cy);
        }
    }

    private static void DrawYouTube(Graphics g, Rectangle r)
    {
        DrawBadgeBg(g, r, Color.FromArgb(255, 0, 0));
        // play triangle
        float cx = r.Left + r.Width / 2f + 1;
        float cy = r.Top + r.Height / 2f;
        var pts = new PointF[]
        {
            new(cx - 4, cy - 5),
            new(cx - 4, cy + 5),
            new(cx + 6, cy)
        };
        using var wb = new SolidBrush(Color.White);
        g.FillPolygon(wb, pts);
    }

    private static void DrawGitHub(Graphics g, Rectangle r)
    {
        DrawBadgeBg(g, r, Color.FromArgb(36, 41, 47));
        // simple octocat mark: circle head + ears + body
        using var wb = new SolidBrush(Color.White);
        using var wp = new Pen(Color.White, 1.4f);
        float cx = r.Left + r.Width / 2f;
        float cy = r.Top + r.Height / 2f + 1;
        g.FillEllipse(wb, cx - 5.5f, cy - 6f, 11f, 9f);
        // ears
        g.FillEllipse(wb, cx - 6.5f, cy - 8.5f, 3.5f, 3.5f);
        g.FillEllipse(wb, cx + 3f, cy - 8.5f, 3.5f, 3.5f);
        // body
        g.FillRoundedRect(wb, new RectangleF(cx - 4.5f, cy + 1.5f, 9f, 6.5f), 2f);
        // eyes
        using var db = new SolidBrush(Color.FromArgb(36, 41, 47));
        g.FillEllipse(db, cx - 2.8f, cy - 2.8f, 1.8f, 2.2f);
        g.FillEllipse(db, cx + 1.0f, cy - 2.8f, 1.8f, 2.2f);
    }

    private static void DrawCalc(Graphics g, Rectangle r)
    {
        DrawBadgeBg(g, r, Color.FromArgb(34, 72, 120));
        using var p = new Pen(Color.FromArgb(130, 225, 255), 1.8f);
        float cx = r.Left + r.Width / 2f;
        float cy = r.Top + r.Height / 2f;
        // equals sign
        g.DrawLine(p, cx - 6, cy - 2.5f, cx + 6, cy - 2.5f);
        g.DrawLine(p, cx - 6, cy + 2.5f, cx + 6, cy + 2.5f);
    }

    private static void DrawConvert(Graphics g, Rectangle r)
    {
        DrawBadgeBg(g, r, Color.FromArgb(26, 92, 84));
        using var p = new Pen(Color.FromArgb(120, 240, 210), 1.8f);
        p.StartCap = LineCap.Round;
        p.EndCap = LineCap.ArrowAnchor;
        float cx = r.Left + r.Width / 2f;
        float cy = r.Top + r.Height / 2f;
        g.DrawLine(p, cx + 7, cy - 3, cx - 7, cy - 3);
        g.DrawLine(p, cx - 7, cy + 3, cx + 7, cy + 3);
    }

    private static void DrawSystem(Graphics g, Rectangle r)
    {
        DrawBadgeBg(g, r, Color.FromArgb(92, 58, 38));
        using var p = new Pen(Color.FromArgb(255, 190, 120), 1.8f);
        float x = r.Left + 6f;
        float cy = r.Top + r.Height / 2f;
        // >_
        g.DrawLine(p, x, cy - 5, x + 5, cy);
        g.DrawLine(p, x + 5, cy, x, cy + 5);
        g.DrawLine(p, x + 7, cy + 5, x + 13, cy + 5);
    }

    private static void DrawWebFallback(Graphics g, Rectangle r)
    {
        DrawBadgeBg(g, r, Color.FromArgb(45, 60, 85));
        using var p = new Pen(Color.FromArgb(160, 200, 255), 1.6f);
        float cx = r.Left + r.Width / 2f;
        float cy = r.Top + r.Height / 2f;
        g.DrawEllipse(p, cx - 6, cy - 6, 12, 12);
        g.DrawEllipse(p, cx - 3, cy - 6, 6, 12);
        g.DrawLine(p, cx - 6, cy, cx + 6, cy);
    }

    private static string TrimToWidth(Graphics g, string text, Font font, int maxWidth)
    {
        if (maxWidth <= 20) return string.Empty;
        if (g.MeasureString(text, font).Width <= maxWidth) return text;
        while (text.Length > 4 && g.MeasureString(text + "…", font).Width > maxWidth)
            text = text[..^1];
        return text + "…";
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int idx = IndexFromY(e.Y);
        if (idx >= 0 && idx < _results.Count && idx != SelectedIndex)
        {
            ResultHover?.Invoke(idx);
        }
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        int idx = IndexFromY(e.Y);
        if (idx >= 0 && idx < _results.Count)
        {
            ResultClicked?.Invoke(idx);
        }
    }

    private int IndexFromY(int y)
    {
        int row = (y - 6) / RowHeight;
        int idx = _scrollOffset + row;
        return idx;
    }

    private static GraphicsPath Rounded(Rectangle rect, int radius)
    {
        var path = new GraphicsPath();
        int d = radius * 2;
        d = Math.Min(d, Math.Min(rect.Width, rect.Height));
        if (d <= 0) d = 1;
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

internal static class GraphicsExtensions
{
    public static void FillRoundedRect(this Graphics g, Brush brush, RectangleF rect, float radius)
    {
        using var path = new GraphicsPath();
        float d = radius * 2;
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        g.FillPath(brush, path);
    }
}

internal static class Fonts
{
    public static readonly Font Title = new("Segoe UI Semibold", 10.5f, FontStyle.Regular, GraphicsUnit.Point);
    public static readonly Font Sub = new("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
}
