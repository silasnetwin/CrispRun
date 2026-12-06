using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace CrispRun;

internal sealed class ResultsPanel : Control
{
    private List<SearchResult> _results = new();
    [System.ComponentModel.Browsable(false)]
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int SelectedIndex { get; set; }
    public int RowHeight => 48;

    private static readonly Color Bg = ColorTranslator.FromHtml("#141820");
    private static readonly Color Selection = ColorTranslator.FromHtml("#232C3A");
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
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Bg);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        for (int i = 0; i < _results.Count; i++)
        {
            var r = _results[i];
            int y = 6 + i * RowHeight;
            var rowRect = new Rectangle(8, y, Width - 16, RowHeight - 2);

            if (i == SelectedIndex)
            {
                using var selBrush = new SolidBrush(Selection);
                using var path = Rounded(rowRect, 8);
                g.FillPath(selBrush, path);
            }

            // icon
            int iconX = 18;
            int iconY = y + (RowHeight - 24) / 2;
            var icon = r.Icon ?? (r.IconPath != null ? IconCache.Get(r.IconPath) : null);
            if (icon != null)
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(icon, iconX, iconY, 24, 24);
            }
            else
            {
                // kind glyph
                using var glyphPen = new Pen(Accent, 1.5f);
                g.DrawRectangle(glyphPen, iconX + 3, iconY + 3, 18, 18);
            }

            // text
            int textX = 54;
            var titleFont = Fonts.Title;
            var subFont = Fonts.Sub;
            var titleColor = Color.White;
            var subColor = Muted;

            // If calculator/converter, highlight title
            if (r.Kind == ResultKind.Calculator || r.Kind == ResultKind.Converter)
                titleColor = Accent;

            var titleSize = g.MeasureString(r.Title, titleFont);
            using (var b = new SolidBrush(titleColor))
            {
                g.DrawString(r.Title, titleFont, b, textX, y + 6);
            }

            if (!string.IsNullOrWhiteSpace(r.Subtitle))
            {
                using var b2 = new SolidBrush(subColor);
                string sub = r.Subtitle;
                // trim to fit
                var maxW = Width - textX - 20;
                sub = TrimToWidth(g, sub, subFont, maxW);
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
    }

    private static string TrimToWidth(Graphics g, string text, Font font, int maxWidth)
    {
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
        int idx = (y - 6) / RowHeight;
        return idx;
    }

    private static GraphicsPath Rounded(Rectangle rect, int radius)
    {
        var path = new GraphicsPath();
        int d = radius * 2;
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

internal static class Fonts
{
    public static readonly Font Title = new("Segoe UI Semibold", 10.5f, FontStyle.Regular, GraphicsUnit.Point);
    public static readonly Font Sub = new("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
}

