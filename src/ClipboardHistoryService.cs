using System.Runtime.InteropServices;
using System.Text;

namespace CrispRun;

internal sealed class ClipboardHistoryEntry
{
    public string Text { get; init; } = string.Empty;
    public DateTime CopiedAt { get; init; } = DateTime.Now;
}

internal static class ClipboardHistoryService
{
    private static readonly object _gate = new();
    private static readonly List<ClipboardHistoryEntry> _items = new();
    public const int MaxItems = 25;
    public const int MaxChars = 2048;
    private static string _lastText = string.Empty;

    public static void CaptureFromClipboard()
    {
        try
        {
            if (!Clipboard.ContainsText()) return;
            var text = Clipboard.GetText();
            if (string.IsNullOrWhiteSpace(text)) return;
            text = Normalize(text);
            if (string.IsNullOrWhiteSpace(text)) return;

            lock (_gate)
            {
                if (string.Equals(text, _lastText, StringComparison.Ordinal)) return;
                // de-dupe existing
                _items.RemoveAll(x => string.Equals(x.Text, text, StringComparison.Ordinal));
                _items.Insert(0, new ClipboardHistoryEntry { Text = text, CopiedAt = DateTime.Now });
                if (_items.Count > MaxItems) _items.RemoveRange(MaxItems, _items.Count - MaxItems);
                _lastText = text;
            }
        }
        catch { }
    }

    public static IReadOnlyList<ClipboardHistoryEntry> Snapshot()
    {
        lock (_gate) return _items.ToList();
    }

    public static IReadOnlyList<ClipboardHistoryEntry> Search(string? term)
    {
        var all = Snapshot();
        if (string.IsNullOrWhiteSpace(term)) return all;
        var t = term.Trim();
        return all.Where(x => x.Text.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
    }

    public static void CopyAndPaste(string text)
    {
        try { Clipboard.SetText(text ?? string.Empty); } catch { return; }
        try
        {
            // small delay then send Ctrl+V to the previously active window
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = "-NoProfile -Sta -Command \"Start-Sleep -Milliseconds 120; Add-Type -AssemblyName System.Windows.Forms; [System.Windows.Forms.SendKeys]::SendWait('^v')\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden
            };
            System.Diagnostics.Process.Start(psi);
        }
        catch { }
    }

    public static void CopyOnly(string text)
    {
        try { Clipboard.SetText(text ?? string.Empty); } catch { }
    }

    private static string Normalize(string text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        text = text.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        if (text.Length > MaxChars) text = text.Substring(0, MaxChars);
        return text;
    }
}
