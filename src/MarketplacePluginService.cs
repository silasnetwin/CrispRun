using System.Diagnostics;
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
}

internal sealed class MarketplacePluginService : IDisposable
{
    private static readonly string SuiteDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CrispSuite");
    private static readonly string ActivePluginsPath = Path.Combine(SuiteDir, "active-plugins.json");

    private readonly object _gate = new();
    private List<MarketplacePlugin> _plugins = new();
    private FileSystemWatcher? _watcher;
    private System.Threading.Timer? _debounce;
    private readonly SynchronizationContext? _sync;

    public event Action? Changed;

    public MarketplacePluginService()
    {
        _sync = SynchronizationContext.Current;
        Reload();
        TryStartWatcher();
    }

    public int Count
    {
        get { lock (_gate) return _plugins.Count; }
    }

    public List<MarketplacePlugin> Snapshot()
    {
        lock (_gate) return _plugins.ToList();
    }

    public void Reload()
    {
        try
        {
            if (!File.Exists(ActivePluginsPath))
            {
                lock (_gate) _plugins = new List<MarketplacePlugin>();
                return;
            }

            var json = File.ReadAllText(ActivePluginsPath);
            var list = JsonSerializer.Deserialize<List<MarketplacePlugin>>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            }) ?? new List<MarketplacePlugin>();

            var filtered = list
                .Where(p => string.Equals(p.TargetApp, "CrispRun", StringComparison.OrdinalIgnoreCase))
                .Where(p => !string.IsNullOrWhiteSpace(p.Name) || !string.IsNullOrWhiteSpace(p.TriggerPrefix))
                .ToList();

            lock (_gate) _plugins = filtered;
        }
        catch (Exception ex)
        {
            Program.Log(ex);
            lock (_gate) _plugins = new List<MarketplacePlugin>();
        }
    }

    private void TryStartWatcher()
    {
        try
        {
            Directory.CreateDirectory(SuiteDir);
            _watcher = new FileSystemWatcher(SuiteDir, "active-plugins.json")
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime,
                IncludeSubdirectories = false,
                EnableRaisingEvents = true
            };
            _watcher.Changed += OnFileChanged;
            _watcher.Created += OnFileChanged;
            _watcher.Renamed += OnFileChanged;
            _watcher.Deleted += OnFileChanged;
        }
        catch (Exception ex)
        {
            Program.Log(ex);
        }
    }

    private void OnFileChanged(object sender, FileSystemEventArgs e)
    {
        // Debounce: editors/writeers may fire multiple events per save.
        _debounce?.Dispose();
        _debounce = new System.Threading.Timer(_ =>
        {
            Reload();
            var handler = Changed;
            if (handler == null) return;
            if (_sync != null) _sync.Post(__ => handler(), null);
            else handler();
        }, null, 250, Timeout.Infinite);
    }

    public void Dispose()
    {
        _watcher?.Dispose();
        _debounce?.Dispose();
    }

    public static void OpenInCrispLauncher()
    {
        // Try to launch CrispLauncher so the user can manage plugins.
        string? path = FindCrispLauncher();
        try
        {
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = path,
                    UseShellExecute = true,
                    WorkingDirectory = Path.GetDirectoryName(path) ?? ""
                });
                return;
            }
        }
        catch (Exception ex) { Program.Log(ex); }

        // Fallback: open the CrispSuite folder where plugins live.
        try
        {
            Directory.CreateDirectory(SuiteDir);
            Process.Start(new ProcessStartInfo { FileName = SuiteDir, UseShellExecute = true });
        }
        catch (Exception ex) { Program.Log(ex); }
    }

    private static string? FindCrispLauncher()
    {
        string exe = "CrispLauncher.exe";
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "CrispLauncher", exe),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CrispLauncher", exe),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "CrispLauncher", exe),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "CrispLauncher", exe),
        };
        foreach (var c in candidates) if (File.Exists(c)) return c;
        return null;
    }

    /// <summary>
    /// Executes a marketplace plugin payload. Returns true if handled.
    /// </summary>
    public static void Execute(MarketplacePlugin plugin, string query)
    {
        var payload = (plugin.ScriptOrPayload ?? string.Empty).Trim();
        var term = ExtractTerm(query, plugin.TriggerPrefix);

        if (string.IsNullOrWhiteSpace(payload))
            return;

        // 1) URL payloads: open in browser (supports {query}/{term} placeholders).
        var url = ExtractUrl(payload);
        if (url != null)
        {
            var finalUrl = Substitute(url, term);
            OpenUrl(finalUrl);
            return;
        }

        // 2) JSON snippets: copy/paste selected snippet.
        if (TryExecuteSnippet(payload, term))
            return;

        // 3) Real shell commands: run in a terminal window.
        if (LooksLikeShellCommand(payload))
        {
            RunShellCommand(BuildShellCommand(plugin, payload, term), keepOpen: true);
            return;
        }

        // 4) Fallback: copy text payload to clipboard and paste into previous app.
        var text = Substitute(payload, term);
        CopyAndPaste(text);
    }

    private static string ExtractTerm(string query, string triggerPrefix)
    {
        var q = (query ?? string.Empty).Trim();
        var prefix = (triggerPrefix ?? string.Empty).Trim();

        if (string.IsNullOrEmpty(prefix))
            return q;

        if (q.StartsWith(prefix + " ", StringComparison.OrdinalIgnoreCase))
            return q[(prefix.Length + 1)..].Trim();
        if (q.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            var rest = q[prefix.Length..].TrimStart();
            return rest;
        }
        return q;
    }

    private static string Substitute(string template, string term)
    {
        var encoded = WebUtility.UrlEncode(term ?? string.Empty);
        var raw = term ?? string.Empty;
        return template
            .Replace("{query}", encoded)
            .Replace("{term}", encoded)
            .Replace("{q}", encoded)
            .Replace("{query:raw}", raw)
            .Replace("{term:raw}", raw)
            .Replace("{port}", raw)
            .Replace("{pid}", raw);
    }

    private static string? ExtractUrl(string payload)
    {
        // Direct URL
        if (Uri.TryCreate(payload, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            return payload;

        // Common pattern: "Open https://... in default browser."
        var match = Regex.Match(payload, @"https?://[^\s""'<>)}\]]+");
        if (match.Success)
        {
            var url = match.Value.TrimEnd('.', ',', ';');
            return url;
        }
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
                    foreach (var prop in snippets.EnumerateObject())
                    {
                        if (string.Equals(prop.Name, term, StringComparison.OrdinalIgnoreCase))
                        {
                            value = prop.Value.GetString();
                            break;
                        }
                    }

                    // partial match
                    if (value == null)
                    {
                        foreach (var prop in snippets.EnumerateObject())
                        {
                            if (prop.Name.Contains(term, StringComparison.OrdinalIgnoreCase))
                            {
                                value = prop.Value.GetString();
                                break;
                            }
                        }
                    }
                }

                // no term / not found: copy a helpful list
                if (value == null)
                {
                    var names = snippets.EnumerateObject().Select(p => p.Name).ToList();
                    value = names.Count > 0
                        ? string.Join(Environment.NewLine, names.Select(n => $"{n}: {snippets.GetProperty(n).GetString()}"))
                        : payload;
                }

                CopyAndPaste(value ?? string.Empty);
                return true;
            }
        }
        catch
        {
            // not JSON
        }
        return false;
    }

    private static bool LooksLikeShellCommand(string payload)
    {
        // Heuristic: real commands / shell operators / known tools.
        if (payload.Contains('\n')) return true;
        string[] tokens = ["ipconfig", "netstat", "taskkill", "powershell", "pwsh", "cmd ", "cmd.exe",
            "winget", "choco", "scoop", "shutdown", "reg ", "schtasks", "wmic", "curl ", "wget ",
            "git ", "npm ", "dotnet ", "code ", "notepad "];
        var lower = payload.ToLowerInvariant();
        if (tokens.Any(t => lower.Contains(t))) return true;
        // Looks like "command && command" / "command; command"
        if (payload.Contains("&&") || payload.Contains(" | ")) return true;
        return false;
    }

    private static string BuildShellCommand(MarketplacePlugin plugin, string payload, string term)
    {
        var id = (plugin.Id ?? string.Empty).ToLowerInvariant();
        var rawTerm = (term ?? string.Empty).Trim();

        // Known curated plugins: map pseudo-payloads to real, safe commands.
        if (id == "crisprun-port-killer")
        {
            if (string.IsNullOrWhiteSpace(rawTerm))
                return "netstat -ano | findstr LISTENING";
            // "3000 kill" or "kill 3000"
            var parts = rawTerm.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            string? port = parts.FirstOrDefault(p => p.All(char.IsDigit));
            bool wantsKill = rawTerm.Contains("kill", StringComparison.OrdinalIgnoreCase);
            if (wantsKill && port != null)
            {
                return $"for /f \"tokens=5\" %a in ('netstat -ano ^| findstr :{port} ^| findstr LISTENING') do taskkill /PID %a /F";
            }
            if (port != null)
                return $"netstat -ano | findstr :{port}";
            return "netstat -ano | findstr " + rawTerm;
        }

        if (id == "crisprun-system-cleanup")
        {
            var t = rawTerm.ToLowerInvariant();
            if (t.Contains("dns")) return "ipconfig /flushdns";
            if (t.Contains("temp")) return "del /q /f /s \"%TEMP%\\*\" 2>nul & echo Temp bereinigt.";
            if (t.Contains("recycle") || t.Contains("papier")) return "powershell -NoProfile -Command \"Clear-RecycleBin -Force -ErrorAction SilentlyContinue; echo 'Papierkorb geleert.'\"";
            // default: dns flush (safe, common)
            return "ipconfig /flushdns & echo. & echo CrispRun: DNS-Cache geleert.";
        }

        return Substitute(payload, rawTerm);
    }

    private static void RunShellCommand(string command, bool keepOpen)
    {
        try
        {
            // Use cmd.exe for broad compatibility. /k keeps the window open so the user sees output.
            string args = keepOpen ? "/k " + command : "/c " + command;
            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = args,
                UseShellExecute = true,
                WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            });
        }
        catch (Exception ex) { Program.Log(ex); }
    }

    private static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex) { Program.Log(ex); }
    }

    private static void CopyAndPaste(string text)
    {
        try
        {
            Clipboard.SetText(text ?? string.Empty);
        }
        catch (Exception ex)
        {
            Program.Log(ex);
            return;
        }

        // Best-effort paste into the previously focused app (launcher is already hidden).
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = "-NoProfile -Sta -Command \"Start-Sleep -Milliseconds 120; Add-Type -AssemblyName System.Windows.Forms; [System.Windows.Forms.SendKeys]::SendWait('^v')\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            Process.Start(psi);
        }
        catch (Exception ex) { Program.Log(ex); }
    }
}
