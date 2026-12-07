using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace CrispRun.Plugins;

internal static class SystemCommandPlugin
{
    public static List<SearchResult> GetAll(AppSettings settings, Action openSettings, Action reloadIndex)
    {
        return
        [
            Cmd("Lock", "Lock this PC", "lock", () => NativeMethods.LockWorkStation()),
            Cmd("Sleep", "Put the PC to sleep", "sleep", () =>
            {
                try { Application.SetSuspendState(PowerState.Suspend, force: false, disableWakeEvent: false); } catch { }
            }),
            Cmd("Restart", "Restart Windows", "restart", () =>
            {
                try { Process.Start(new ProcessStartInfo("shutdown.exe", "/r /t 0") { UseShellExecute = true, CreateNoWindow = true }); } catch { }
            }),
            Cmd("Shutdown", "Shut down Windows", "shutdown", () =>
            {
                try { Process.Start(new ProcessStartInfo("shutdown.exe", "/s /t 0") { UseShellExecute = true, CreateNoWindow = true }); } catch { }
            }),
            Cmd("Empty Recycle Bin", "Empty the Recycle Bin", "recycle empty trash", () =>
            {
                try { NativeMethods.SHEmptyRecycleBin(IntPtr.Zero, null, NativeMethods.SHERB_NOCONFIRMATION | NativeMethods.SHERB_NOPROGRESSUI | NativeMethods.SHERB_NOSOUND); } catch { }
            }),
            Cmd("CrispRun Settings", "Open CrispRun settings", "settings preferences options", () => openSettings()),
            Cmd("Reload Index", "Rebuild the app index", "reload index reindex refresh", () => reloadIndex()),
            Cmd("Show Local IP", "Copy your local IP address", "ip address network", () =>
            {
                var ip = GetLocalIp();
                CalculatorPlugin.CopyToClipboard(ip);
            }, dynamicSubtitle: () => $"Local IP: {GetLocalIp()} (Enter to copy)"),
        ];
    }

    private static SearchResult Cmd(string title, string subtitle, string keywords, Action action, Func<string>? dynamicSubtitle = null)
    {
        return new SearchResult
        {
            Title = title,
            Subtitle = dynamicSubtitle?.Invoke() ?? subtitle,
            Kind = ResultKind.SystemCommand,
            Execute = action,
            Score = 0,
            CopyText = null,
            IconPath = null,
            Badge = "system"
        };
    }

    public static List<SearchResult> Match(string query, AppSettings settings, Action openSettings, Action reloadIndex)
    {
        var q = query.Trim();
        bool prefix = q.StartsWith('>');
        string term = prefix ? q[1..].Trim() : q;
        if (string.IsNullOrWhiteSpace(term)) return prefix ? GetAll(settings, openSettings, reloadIndex) : [];

        var all = GetAll(settings, openSettings, reloadIndex);
        var results = new List<SearchResult>();
        foreach (var cmd in all)
        {
            string hay = (cmd.Title + " " + cmd.Subtitle).ToLowerInvariant();
            // also match keywords by checking common terms
            int score = ScoreMatch(term.ToLowerInvariant(), hay, cmd.Title.ToLowerInvariant());
            if (prefix) score += 50; // prefer commands when using > prefix
            if (score > 0)
            {
                results.Add(new SearchResult
                {
                    Title = cmd.Title,
                    Subtitle = cmd.Subtitle,
                    Kind = cmd.Kind,
                    Execute = cmd.Execute,
                    CopyText = cmd.CopyText,
                    Score = 800 + score,
                    Badge = "system"
                });
            }
        }

        // special: "ip" direct
        if (term.Equals("ip", StringComparison.OrdinalIgnoreCase))
        {
            var ip = GetLocalIp();
            return
            [
                new SearchResult
                {
                    Title = ip,
                    Subtitle = "Local IP address (Enter to copy)",
                    Kind = ResultKind.SystemCommand,
                    Score = 1000,
                    CopyText = ip,
                    Badge = "system",
                    Execute = () => CalculatorPlugin.CopyToClipboard(ip)
                }
            ];
        }

        return results;
    }

    private static int ScoreMatch(string term, string hay, string title)
    {
        if (title == term) return 200;
        if (title.StartsWith(term, StringComparison.Ordinal)) return 150;
        if (title.Contains(term, StringComparison.Ordinal)) return 120;
        if (hay.Contains(term, StringComparison.Ordinal)) return 80;
        // token match
        var tokens = term.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        int hits = 0;
        foreach (var t in tokens) if (hay.Contains(t, StringComparison.Ordinal)) hits++;
        if (hits == tokens.Length) return 60;
        return 0;
    }

    private static string GetLocalIp()
    {
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, 0);
            socket.Connect("8.8.8.8", 65530);
            if (socket.LocalEndPoint is IPEndPoint endPoint) return endPoint.Address.ToString();
        }
        catch { }
        try
        {
            var host = Dns.GetHostEntry(Dns.GetHostName());
            foreach (var ip in host.AddressList)
                if (ip.AddressFamily == AddressFamily.InterNetwork) return ip.ToString();
        }
        catch { }
        return "127.0.0.1";
    }
}
