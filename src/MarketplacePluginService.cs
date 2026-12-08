using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CrispRun;

internal sealed class MarketplacePlugin
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string TargetApp { get; set; } = "";
    public string Version { get; set; } = "";
    public string EntryType { get; set; } = "";
    public string TriggerPrefix { get; set; } = "";
    public string ScriptOrPayload { get; set; } = "";
    public string Category { get; set; } = "";
    public string Author { get; set; } = "";
    public bool Enabled { get; set; } = true;
}

internal class MarketplacePluginService : IDisposable
{
    private static readonly string SuiteDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CrispSuite");
    private static readonly string ActivePluginsPath = Path.Combine(SuiteDir, "active-plugins.json");

    private readonly object _gate = new();
    private List<MarketplacePlugin> _plugins = new();
    private FileSystemWatcher? _watcher;
    private System.Threading.Timer? _debounce;
    private readonly SynchronizationContext? _sync;
    private volatile bool _initialized;

    public event Action? Changed;
    public MarketplacePluginService()
    {
        _sync = SynchronizationContext.Current;
        // Lazy: load/watch on first EnsureLoaded() (search window open).
    }

    /// <summary>Loads plugins and starts watcher once. Safe to call multiple times.</summary>
    public void EnsureLoaded()
    {
        if (_initialized) return;
        lock (_gate)
        {
            if (_initialized) return;
            _initialized = true;
        }
        Reload();
        TryStartWatcher();
    }

    public int Count { get { lock (_gate) return _plugins.Count; } }
    public List<MarketplacePlugin> Snapshot() { lock (_gate) return _plugins.ToList(); }

    public void Reload()
    {
        try
        {
            if (!File.Exists(ActivePluginsPath)) { lock (_gate) _plugins = new List<MarketplacePlugin>(); return; }
            var json = File.ReadAllText(ActivePluginsPath);
            var list = JsonSerializer.Deserialize<List<MarketplacePlugin>>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new List<MarketplacePlugin>();
            var filtered = list.Where(p => string.Equals(p.TargetApp, "CrispRun", StringComparison.OrdinalIgnoreCase))
                               .Where(p => p.Enabled)
                               .Where(p => !string.IsNullOrWhiteSpace(p.Name) || !string.IsNullOrWhiteSpace(p.TriggerPrefix))
                               .ToList();
            lock (_gate) _plugins = filtered;
        }
        catch (Exception ex) { Program.Log(ex); lock (_gate) _plugins = new List<MarketplacePlugin>(); }
    }

    private void TryStartWatcher()
    {
        try
        {
            Directory.CreateDirectory(SuiteDir);
            _watcher = new FileSystemWatcher(SuiteDir, "active-plugins.json") { NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime, IncludeSubdirectories = false, EnableRaisingEvents = true };
            _watcher.Changed += OnFileChanged; _watcher.Created += OnFileChanged; _watcher.Renamed += OnFileChanged; _watcher.Deleted += OnFileChanged;
        }
        catch (Exception ex) { Program.Log(ex); }
    }

    private void OnFileChanged(object sender, FileSystemEventArgs e)
    {
        _debounce?.Dispose();
        _debounce = new System.Threading.Timer(_ => { Reload(); var handler = Changed; if (handler == null) return; if (_sync != null) _sync.Post(__ => handler(), null); else handler(); }, null, 250, Timeout.Infinite);
    }

    public void Clear()
    {
        lock (_gate) _plugins = new List<MarketplacePlugin>();
        try { _watcher?.Dispose(); } catch { }
        try { _debounce?.Dispose(); } catch { }
        _watcher = null;
        _debounce = null;
        _initialized = false;
    }

    public void Dispose() { _watcher?.Dispose(); _debounce?.Dispose(); }

    public static void OpenInCrispLauncher()
    {
        string? path = FindCrispLauncher();
        try { if (!string.IsNullOrWhiteSpace(path) && File.Exists(path)) { Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(path) ?? "" }); return; } } catch (Exception ex) { Program.Log(ex); }
        try { Directory.CreateDirectory(SuiteDir); Process.Start(new ProcessStartInfo { FileName = SuiteDir, UseShellExecute = true }); } catch (Exception ex) { Program.Log(ex); }
    }

    private static string? FindCrispLauncher()
    {
        string exe = "CrispLauncher.exe";
        var candidates = new[] {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "CrispLauncher", exe),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CrispLauncher", exe),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "CrispLauncher", exe),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "CrispLauncher", exe),
        };
        foreach (var c in candidates) if (File.Exists(c)) return c; return null;
    }

    public static void Execute(MarketplacePlugin plugin, string query)
    {
        var payload = (plugin.ScriptOrPayload ?? string.Empty).Trim();
        var term = ExtractTerm(query, plugin.TriggerPrefix);
        var id = (plugin.Id ?? "").ToLowerInvariant();

        // Handle special curated plugins first
        if (id == "crisprun-clipboard-history")
        {
            var items = ClipboardHistoryService.Search(term);
            var first = items.FirstOrDefault();
            if (first != null) { ClipboardHistoryService.CopyAndPaste(first.Text); }
            else ShowToast("Clipboard-Verlauf ist leer.");
            return;
        }
        if (id == "crisprun-process-manager")
        {
            var t = (term ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(t)) { ShowToast("Tippe: kill <prozessname>"); return; }
            var (_, message) = ProcessManagerService.KillByName(t);
            ShowToast(message);
            return;
        }
        if (id == "crisprun-github-quick-open")
        {
            var q = term.Trim();
            if (string.IsNullOrWhiteSpace(q)) { OpenUrl("https://github.com"); return; }
            // if looks like owner/repo open directly, else search
            if (Regex.IsMatch(q, "^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$")) OpenUrl("https://github.com/" + q);
            else OpenUrl("https://github.com/search?q=" + WebUtility.UrlEncode(q));
            return;
        }
        if (id == "crisprun-port-killer")
        {
            ExecutePortCommand(term);
            return;
        }
        if (id == "crisprun-color-picker")
        {
            ExecuteColor(term, copyOnly: true);
            return;
        }
        if (id == "crisprun-snippets")
        {
            if (TryExecuteSnippet(payload, term)) return;
            CopyAndPaste(term);
            return;
        }
        if (id == "crisprun-system-cleanup")
        {
            ExecuteCleanup(term);
            return;
        }

        if (string.IsNullOrWhiteSpace(payload)) return;

        // JSON action payloads (generic)
        if (TryExecuteJsonAction(payload, term, query, plugin)) return;

        // URL payloads
        var url = ExtractUrl(payload);
        if (url != null) { OpenUrl(Substitute(url, term)); return; }

        // JSON snippets
        if (TryExecuteSnippet(payload, term)) return;

        // Shell commands
        if (LooksLikeShellCommand(payload)) { RunShellCommand(BuildShellCommand(plugin, payload, term), keepOpen: true); return; }

        // Fallback: copy/paste
        CopyAndPaste(Substitute(payload, term));
    }

    private static bool TryExecuteJsonAction(string payload, string term, string query, MarketplacePlugin plugin)
    {
        try
        {
            using var doc = JsonDocument.Parse(payload);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return false;
            var root = doc.RootElement;
            if (root.TryGetProperty("action", out var actionEl))
            {
                var action = (actionEl.GetString() ?? "").ToLowerInvariant();
                switch (action)
                {
                    case "openurl":
                        {
                            var url = root.TryGetProperty("url", out var u) ? u.GetString() ?? "" : "";
                            if (string.IsNullOrWhiteSpace(url)) url = "https://www.google.com/search?q={query}";
                            OpenUrl(Substitute(url, term));
                            return true;
                        }
                    case "copytext":
                    case "copy":
                        {
                            var text = root.TryGetProperty("text", out var t) ? t.GetString() ?? "" : term;
                            CopyToClipboard(Substitute(text, term));
                            return true;
                        }
                    case "process":
                    case "run":
                        {
                            var file = root.TryGetProperty("file", out var f) ? f.GetString() ?? "" : (root.TryGetProperty("path", out var p) ? p.GetString() ?? "" : (root.TryGetProperty("exe", out var e) ? e.GetString() ?? "" : ""));
                            var args = root.TryGetProperty("args", out var a) ? a.GetString() ?? "" : "";
                            file = Substitute(file, term);
                            args = Substitute(args, term);
                            if (!string.IsNullOrWhiteSpace(file))
                                Process.Start(new ProcessStartInfo { FileName = file, Arguments = args, UseShellExecute = true });
                            return true;
                        }
                    case "powershell":
                    case "ps1":
                    case "script":
                        {
                            var script = root.TryGetProperty("scriptFile", out var sf) ? sf.GetString() ?? "" : (root.TryGetProperty("file", out var f2) ? f2.GetString() ?? "" : (root.TryGetProperty("path", out var p2) ? p2.GetString() ?? "" : ""));
                            RunPowerShellScriptForPlugin(plugin, script, term);
                            return true;
                        }
                    case "ports":
                        ExecutePortCommand(term); return true;
                    case "color":
                        ExecuteColor(term, copyOnly: true); return true;
                    case "cleanup":
                        ExecuteCleanup(term); return true;
                }
            }
            // generic command plugin format: { command, action, url } or {type:"url/powershell/cmd/snippet"}
            if (root.TryGetProperty("type", out var typeEl))
            {
                var type = (typeEl.GetString() ?? "").ToLowerInvariant();
                if (type == "url") { var url = root.TryGetProperty("url", out var u) ? u.GetString() ?? "" : ""; if (!string.IsNullOrWhiteSpace(url)) OpenUrl(Substitute(url, term)); return true; }
                if (type == "powershell") { var cmd = root.TryGetProperty("command", out var c) ? c.GetString() ?? "" : ""; if (!string.IsNullOrWhiteSpace(cmd)) RunPowerShell(Substitute(cmd, term)); return true; }
                if (type == "cmd" || type == "shell") { var cmd = root.TryGetProperty("command", out var c) ? c.GetString() ?? "" : ""; if (!string.IsNullOrWhiteSpace(cmd)) RunShellCommand(Substitute(cmd, term), keepOpen: false); return true; }
                if (type == "snippet") { var txt = root.TryGetProperty("text", out var t) ? t.GetString() ?? "" : payload; CopyAndPaste(Substitute(txt, term)); return true; }
            }
            if (root.TryGetProperty("url", out var url2) && !root.TryGetProperty("snippets", out _))
            {
                var u = url2.GetString() ?? "";
                if (u.StartsWith("http", StringComparison.OrdinalIgnoreCase)) { OpenUrl(Substitute(u, term)); return true; }
            }
            if (root.TryGetProperty("command", out var cmd2))
            {
                var cmd = cmd2.GetString() ?? "";
                if (!string.IsNullOrWhiteSpace(cmd))
                {
                    var shell = root.TryGetProperty("shell", out var sh) ? (sh.GetString() ?? "cmd").ToLowerInvariant() : "cmd";
                    if (shell.Contains("powershell") || shell == "pwsh") RunPowerShell(Substitute(cmd, term));
                    else RunShellCommand(Substitute(cmd, term), keepOpen: false);
                    return true;
                }
            }
            // snippets object
            if (root.TryGetProperty("snippets", out _)) return TryExecuteSnippet(payload, term);
        }
        catch { }
        return false;
    }

    private static void ExecuteCleanup(string term)
    {
        var t = (term ?? "").Trim().ToLowerInvariant();
        try
        {
            if (t.Contains("dns") || t == "" || t == "clean")
            {
                RunShellCommand("ipconfig /flushdns & echo. & echo CrispRun: DNS-Cache geleert.", keepOpen: false);
                ShowToast("DNS-Cache wurde geleert.");
                return;
            }
            if (t.Contains("temp"))
            {
                RunPowerShell("$p=$env:TEMP; Get-ChildItem -LiteralPath $p -Force -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue; Write-Host 'Temp-Ordner bereinigt.'");
                ShowToast("Temp-Ordner Bereinigung gestartet.");
                return;
            }
            if (t.Contains("trash") || t.Contains("papier") || t.Contains("recycle"))
            {
                RunPowerShell("Clear-RecycleBin -Force -ErrorAction SilentlyContinue; Write-Host 'Papierkorb geleert.'");
                ShowToast("Papierkorb geleert.");
                return;
            }
            // default
            RunShellCommand("ipconfig /flushdns & echo. & echo CrispRun: DNS-Cache geleert.", keepOpen: false);
            ShowToast("DNS-Cache wurde geleert.");
        }
        catch (Exception ex) { Program.Log(ex); }
    }

    private static void ExecutePortCommand(string term)
    {
        var raw = (term ?? "").Trim();
        var parts = raw.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool wantsKill = parts.Any(p => string.Equals(p, "kill", StringComparison.OrdinalIgnoreCase));
        var port = parts.FirstOrDefault(p => p.All(char.IsDigit));
        if (wantsKill && port != null)
        {
            // kill process on port
            var pids = GetPidsForPort(port);
            foreach (var pid in pids)
            {
                try { Process.Start(new ProcessStartInfo { FileName = "taskkill", Arguments = $"/PID {pid} /F", UseShellExecute = false, CreateNoWindow = true }); } catch { }
            }
            ShowToast(pids.Count > 0 ? $"Port {port}: {pids.Count} Prozess(e) beendet." : $"Kein Prozess auf Port {port} gefunden.");
            return;
        }
        if (port != null)
        {
            RunShellCommand($"netstat -ano | findstr :{port}", keepOpen: true);
            return;
        }
        // list listening ports
        RunShellCommand("netstat -ano | findstr LISTENING", keepOpen: true);
    }

    public static List<(string port, string pid, string name)> GetListeningPorts()
    {
        var result = new List<(string port, string pid, string name)>();
        try
        {
            var psi = new ProcessStartInfo { FileName = "netstat", Arguments = "-ano -p tcp", UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
            using var proc = Process.Start(psi);
            if (proc == null) return result;
            var output = proc.StandardOutput.ReadToEnd();
            proc.WaitForExit(2000);
            var lines = output.Split('\n');
            var seen = new HashSet<string>();
            foreach (var line in lines)
            {
                if (!line.Contains("LISTENING", StringComparison.OrdinalIgnoreCase)) continue;
                var parts = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 5) continue;
                var local = parts[1];
                var pid = parts[^1];
                var portIdx = local.LastIndexOf(':');
                if (portIdx < 0) continue;
                var port = local[(portIdx + 1)..];
                var key = port + "|" + pid;
                if (!seen.Add(key)) continue;
                string name = "";
                try { using var p = Process.GetProcessById(int.Parse(pid)); name = p.ProcessName; } catch { }
                result.Add((port, pid, name));
            }
        }
        catch { }
        return result.OrderBy(r => int.TryParse(r.port, out var n) ? n : int.MaxValue).ToList();
    }

    private static List<string> GetPidsForPort(string port)
    {
        var pids = new List<string>();
        try
        {
            var psi = new ProcessStartInfo { FileName = "netstat", Arguments = "-ano -p tcp", UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
            using var proc = Process.Start(psi);
            if (proc == null) return pids;
            var output = proc.StandardOutput.ReadToEnd();
            proc.WaitForExit(2000);
            foreach (var line in output.Split('\n'))
            {
                if (!line.Contains("LISTENING", StringComparison.OrdinalIgnoreCase)) continue;
                var parts = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 5) continue;
                var local = parts[1];
                var pid = parts[^1];
                if (local.EndsWith(":" + port)) { if (!pids.Contains(pid)) pids.Add(pid); }
            }
        }
        catch { }
        return pids;
    }

    public static string? ExecuteColor(string term, bool copyOnly)
    {
        var t = (term ?? "").Trim();
        if (string.IsNullOrWhiteSpace(t)) return null;
        // parse hex
        var hexMatch = Regex.Match(t, @"#?([0-9a-fA-F]{6})\b");
        var rgbMatch = Regex.Match(t, @"rgb\s*\(\s*(\d{1,3})\s*,\s*(\d{1,3})\s*,\s*(\d{1,3})\s*\)", RegexOptions.IgnoreCase);
        int r, g, b;
        if (rgbMatch.Success)
        {
            r = Clamp255(int.Parse(rgbMatch.Groups[1].Value)); g = Clamp255(int.Parse(rgbMatch.Groups[2].Value)); b = Clamp255(int.Parse(rgbMatch.Groups[3].Value));
        }
        else if (hexMatch.Success)
        {
            var hex = hexMatch.Groups[1].Value;
            r = int.Parse(hex[..2], NumberStyles.HexNumber);
            g = int.Parse(hex.Substring(2, 2), NumberStyles.HexNumber);
            b = int.Parse(hex.Substring(4, 2), NumberStyles.HexNumber);
        }
        else return null;

        var hexOut = $"#{r:X2}{g:X2}{b:X2}";
        var rgbOut = $"rgb({r}, {g}, {b})";
        // HSL
        double rd = r / 255.0, gd = g / 255.0, bd = b / 255.0;
        double max = Math.Max(rd, Math.Max(gd, bd)), min = Math.Min(rd, Math.Min(gd, bd));
        double h = 0, s, l = (max + min) / 2;
        if (max == min) { h = 0; s = 0; }
        else { var d = max - min; s = l > 0.5 ? d / (2 - max - min) : d / (max + min); if (max == rd) h = (gd - bd) / d + (gd < bd ? 6 : 0); else if (max == gd) h = (bd - rd) / d + 2; else h = (rd - gd) / d + 4; h /= 6; }
        var hslOut = $"hsl({Math.Round(h * 360)}, {Math.Round(s * 100)}%, {Math.Round(l * 100)}%)";
        var result = $"{hexOut}  |  {rgbOut}  |  {hslOut}";
        if (copyOnly) { CopyToClipboard(hexOut); ShowToast($"Kopiert: {result}"); }
        return result;
    }

    private static int Clamp255(int v) => Math.Max(0, Math.Min(255, v));

    public static string ExtractTerm(string query, string triggerPrefix)
    {
        var q = (query ?? string.Empty).Trim();
        var prefix = (triggerPrefix ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(prefix)) return q;
        if (q.StartsWith(prefix + " ", StringComparison.OrdinalIgnoreCase)) return q[(prefix.Length + 1)..].Trim();
        if (q.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return q[prefix.Length..].TrimStart();
        return q;
    }

    private static string Substitute(string template, string term)
    {
        var encoded = WebUtility.UrlEncode(term ?? string.Empty);
        var raw = term ?? string.Empty;
        return template.Replace("{query}", encoded).Replace("{term}", encoded).Replace("{q}", encoded).Replace("{query:raw}", raw).Replace("{term:raw}", raw).Replace("{port}", raw).Replace("{pid}", raw)
                       .Replace("{clipboard}", GetClipboardText());
    }

    private static string GetClipboardText() { try { return Clipboard.GetText(); } catch { return ""; } }

    private static string? ExtractUrl(string payload)
    {
        if (Uri.TryCreate(payload, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)) return payload;
        var match = Regex.Match(payload, @"https?://[^\s""'<>)}\]]+");
        if (match.Success) return match.Value.TrimEnd('.', ',', ';');
        return null;
    }

    private static bool TryExecuteSnippet(string payload, string term)
    {
        try
        {
            using var doc = JsonDocument.Parse(payload);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return false;
            if (doc.RootElement.TryGetProperty("snippets", out var snippets) && snippets.ValueKind == JsonValueKind.Object)
            {
                string? value = null;
                if (!string.IsNullOrWhiteSpace(term))
                {
                    foreach (var prop in snippets.EnumerateObject()) if (string.Equals(prop.Name, term, StringComparison.OrdinalIgnoreCase)) { value = prop.Value.GetString(); break; }
                    if (value == null) foreach (var prop in snippets.EnumerateObject()) if (prop.Name.Contains(term, StringComparison.OrdinalIgnoreCase)) { value = prop.Value.GetString(); break; }
                }
                if (value == null)
                {
                    var names = snippets.EnumerateObject().Select(p => p.Name).ToList();
                    value = names.Count > 0 ? string.Join(Environment.NewLine, names.Select(n => $"{n}: {snippets.GetProperty(n).GetString()}")) : payload;
                }
                value = Substitute(value ?? string.Empty, term);
                CopyAndPaste(value);
                return true;
            }
        }
        catch { }
        return false;
    }

    private static bool LooksLikeShellCommand(string payload)
    {
        if (payload.Contains('\n')) return true;
        string[] tokens = ["ipconfig", "netstat", "taskkill", "powershell", "pwsh", "cmd ", "cmd.exe", "winget", "choco", "scoop", "shutdown", "reg ", "schtasks", "wmic", "curl ", "wget ", "git ", "npm ", "dotnet ", "code ", "notepad "];
        var lower = payload.ToLowerInvariant();
        if (tokens.Any(t => lower.Contains(t))) return true;
        if (payload.Contains("&&") || payload.Contains(" | ")) return true;
        return false;
    }

    private static string BuildShellCommand(MarketplacePlugin plugin, string payload, string term)
    {
        var id = (plugin.Id ?? string.Empty).ToLowerInvariant();
        var rawTerm = (term ?? string.Empty).Trim();
        if (id == "crisprun-port-killer")
        {
            if (string.IsNullOrWhiteSpace(rawTerm)) return "netstat -ano | findstr LISTENING";
            var parts = rawTerm.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            string? port = parts.FirstOrDefault(p => p.All(char.IsDigit));
            bool wantsKill = rawTerm.Contains("kill", StringComparison.OrdinalIgnoreCase);
            if (wantsKill && port != null) return $"for /f \"tokens=5\" %a in ('netstat -ano ^| findstr :{port} ^| findstr LISTENING') do taskkill /PID %a /F";
            if (port != null) return $"netstat -ano | findstr :{port}";
            return "netstat -ano | findstr " + rawTerm;
        }
        if (id == "crisprun-system-cleanup") return "ipconfig /flushdns & echo. & echo CrispRun: DNS-Cache geleert.";
        return Substitute(payload, rawTerm);
    }

    private static void RunShellCommand(string command, bool keepOpen)
    {
        try { string args = keepOpen ? "/k " + command : "/c " + command; Process.Start(new ProcessStartInfo { FileName = "cmd.exe", Arguments = args, UseShellExecute = true, WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) }); }
        catch (Exception ex) { Program.Log(ex); }
    }

    private static void RunPowerShell(string command)
    {
        try { Process.Start(new ProcessStartInfo { FileName = "powershell.exe", Arguments = "-NoProfile -ExecutionPolicy Bypass -Command \"" + command.Replace("\"", "\\\"") + "\"", UseShellExecute = false, CreateNoWindow = true }); }
        catch (Exception ex) { Program.Log(ex); }
    }

    private static void OpenUrl(string url) { try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch (Exception ex) { Program.Log(ex); } }

    public static List<string> RunPluginScriptLines(MarketplacePlugin plugin, string term)
    {
        var lines = new List<string>();
        try
        {
            var payload = (plugin.ScriptOrPayload ?? "").Trim();
            string script = "";
            if (payload.StartsWith("{") && payload.EndsWith("}"))
            {
                using var doc = JsonDocument.Parse(payload);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    var root = doc.RootElement;
                    script = root.TryGetProperty("scriptFile", out var sf) ? sf.GetString() ?? "" : (root.TryGetProperty("file", out var f) ? f.GetString() ?? "" : (root.TryGetProperty("path", out var p) ? p.GetString() ?? "" : ""));
                }
            }
            else if (payload.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase))
            {
                script = payload;
            }
            if (string.IsNullOrWhiteSpace(script)) return lines;

            var pluginDir = Path.Combine(SuiteDir, "plugins", plugin.Id ?? "");
            Directory.CreateDirectory(pluginDir);
            var full = Path.IsPathRooted(script) ? script : Path.GetFullPath(Path.Combine(pluginDir, script));
            if (!File.Exists(full)) { lines.Add("[Plugin-Fehler] Script nicht gefunden: " + script); return lines; }

            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + full + "\" \"" + (term ?? "").Replace("\"", "`\"") + "\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = pluginDir,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
                StandardErrorEncoding = System.Text.Encoding.UTF8
            };
            using var proc = Process.Start(psi);
            if (proc == null) return lines;
            if (!proc.WaitForExit(4000))
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                lines.Add("[Plugin-Fehler] Script Timeout (4s).");
                return lines;
            }
            var stdout = proc.StandardOutput.ReadToEnd();
            foreach (var line in stdout.Replace("\r\n", "\n").Split('\n'))
            {
                var t = line.TrimEnd();
                if (!string.IsNullOrWhiteSpace(t)) lines.Add(t);
            }
        }
        catch (Exception ex) { Program.Log(ex); lines.Add("[Plugin-Fehler] " + ex.Message); }
        return lines;
    }

    private static void RunPowerShellScriptForPlugin(MarketplacePlugin plugin, string script, string term)
    {
        try
        {
            var pluginDir = Path.Combine(SuiteDir, "plugins", plugin.Id ?? "");
            Directory.CreateDirectory(pluginDir);
            var full = Path.IsPathRooted(script) ? script : Path.GetFullPath(Path.Combine(pluginDir, script));
            if (!File.Exists(full)) { ShowToast("Plugin-Script nicht gefunden: " + script); return; }
            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + full + "\" \"" + (term ?? "").Replace("\"", "`\"") + "\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = pluginDir
            };
            Process.Start(psi);
        }
        catch (Exception ex) { Program.Log(ex); ShowToast("Plugin-Fehler: " + ex.Message); }
    }

    public static void CopyToClipboard(string text) { try { Clipboard.SetText(text ?? string.Empty); } catch (Exception ex) { Program.Log(ex); } }

    private static void CopyAndPaste(string text)
    {
        try { Clipboard.SetText(text ?? string.Empty); } catch (Exception ex) { Program.Log(ex); return; }
        try
        {
            var psi = new ProcessStartInfo { FileName = "powershell.exe", Arguments = "-NoProfile -Sta -Command \"Start-Sleep -Milliseconds 120; Add-Type -AssemblyName System.Windows.Forms; [System.Windows.Forms.SendKeys]::SendWait('^v')\"", UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
            Process.Start(psi);
        }
        catch (Exception ex) { Program.Log(ex); }
    }

    public static void ShowToastPublic(string message) => ShowToast(message);
    private static void ShowToast(string message)
    {
        try
        {
            // lightweight non-blocking toast via balloon-less tray is not wired here; use a tiny message form
            var t = new System.Threading.Thread(() =>
            {
                try { MessageBox.Show(message, "CrispRun", MessageBoxButtons.OK, MessageBoxIcon.Information); } catch { }
            });
            t.IsBackground = true; t.SetApartmentState(System.Threading.ApartmentState.STA); t.Start();
        }
        catch { }
    }
}
