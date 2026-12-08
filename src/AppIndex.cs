using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace CrispRun;

internal sealed class AppIndex
{
    private readonly List<AppEntry> _entries = new();
    private readonly object _lock = new();
    private volatile bool _built;
    public bool IsBuilt => _built;
    public IReadOnlyList<AppEntry> Entries
    {
        get { lock (_lock) return _entries.ToList(); }
    }

    public Task BuildAsync() => Task.Run(Build);

    public void EnsureBuiltAsync(Action? onBuilt = null)
    {
        if (_built) { onBuilt?.Invoke(); return; }
        Task.Run(() =>
        {
            try { Build(); }
            finally { onBuilt?.Invoke(); }
        });
    }

    public void Clear()
    {
        lock (_lock)
        {
            _entries.Clear();
        }
        _built = false;
    }

    public void Build()
    {
        var candidates = new List<AppEntry>(256);

        void Add(string name, string path, string launchTarget, string? args = null, string kind = "App")
        {
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(launchTarget)) return;
            var normalized = NormalizeName(name);
            if (string.IsNullOrWhiteSpace(normalized)) return;
            if (IsSquirrelUpdate(name, launchTarget, path)) return;
            candidates.Add(new AppEntry { Name = name.Trim(), Path = path, LaunchTarget = launchTarget, Arguments = args, Kind = kind });
        }

        // 1) Start menu .lnk files
        var startMenuDirs = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu)
        };

        foreach (var dir in startMenuDirs)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(dir, "*.lnk", SearchOption.AllDirectories); }
            catch { continue; }
            foreach (var lnk in files)
            {
                try
                {
                    var name = Path.GetFileNameWithoutExtension(lnk);
                    if (ShouldSkipStartMenu(name, lnk)) continue;
                    var (target, _) = ResolveShortcut(lnk);
                    if (!string.IsNullOrWhiteSpace(target) && IsSquirrelUpdate(name, target, lnk)) continue;

                    // Skip broken shortcuts where the target is a local file path that no longer exists.
                    if (!string.IsNullOrWhiteSpace(target))
                    {
                        string t = target.Trim().Trim('"');
                        bool looksLikePath = t.Contains(":\\") || t.StartsWith("\\\\", StringComparison.Ordinal);
                        if (looksLikePath && !File.Exists(t) && !Directory.Exists(t))
                            continue;
                    }

                    Add(name, lnk, lnk, null, "App");
                }
                catch { }
            }
        }

        // 2) Registry App Paths
        ReadAppPaths(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths", Add);
        ReadAppPaths(Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths", Add);

        // 3) UWP / AppsFolder
        TryIndexAppsFolder(Add);

        // Deduplicate by normalized name, keep best entry
        var best = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in candidates)
        {
            var key = NormalizeName(c.Name);
            if (!best.TryGetValue(key, out var existing) || IsBetter(c, existing))
                best[key] = c;
        }

        var list = best.Values.ToList();
        list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));

        lock (_lock)
        {
            _entries.Clear();
            _entries.AddRange(list);
        }
        _built = true;
    }

    private static bool ShouldSkipStartMenu(string name, string path)
    {
        if (string.IsNullOrWhiteSpace(name)) return true;
        var lower = name.ToLowerInvariant();
        if (lower.Contains("uninstall") || lower.Contains("deinstall")) return true;
        if (lower.Contains("readme") || lower.Contains("help") || lower.Contains("documentation")) return true;
        if (lower.Contains("release notes")) return true;
        // Squirrel helper/update shortcuts
        if (lower == "update" || lower.Contains("squirrel")) return true;
        return false;
    }

    private static string NormalizeName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return string.Empty;
        var s = name.Trim().ToLowerInvariant();
        s = s.Replace(".exe", "", StringComparison.Ordinal);
        s = s.Replace(".lnk", "", StringComparison.Ordinal);
        // remove trailing duplicate markers like " (2)", " (3)"
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\s*\(\d+\)$", "");
        // collapse whitespace
        s = string.Join(' ', s.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return s;
    }

    private static bool IsSquirrelUpdate(string name, string launchTarget, string path)
    {
        string all = $"{name} {launchTarget} {path}".ToLowerInvariant();
        string fileName = System.IO.Path.GetFileName(launchTarget.Trim().Trim('"'));
        if (fileName.Equals("update.exe", StringComparison.OrdinalIgnoreCase)) return true;
        if (fileName.Equals("squirrel.exe", StringComparison.OrdinalIgnoreCase)) return true;
        // Common Squirrel layout: ...\app-1.2.3\Update.exe or package has Update.exe as launcher
        if (all.Contains("\\squirrel\\") || all.Contains("/squirrel/")) return true;
        return false;
    }

    private static bool IsBetter(AppEntry candidate, AppEntry existing)
    {
        return ScoreEntry(candidate) > ScoreEntry(existing);
    }

    private static int ScoreEntry(AppEntry e)
    {
        int score = 0;
        string p = e.Path ?? string.Empty;
        string t = e.LaunchTarget ?? string.Empty;

        bool pathIsLnk = p.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase);
        bool pathIsExe = p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
        bool targetIsLnk = t.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase);
        bool targetIsExe = t.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
        bool isAppsFolder = t.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase);

        // Prefer real .lnk / .exe targets (spec)
        if (targetIsLnk) score += 60;
        if (targetIsExe) score += 70;
        if (pathIsLnk) score += 40;
        if (pathIsExe) score += 30;
        if (isAppsFolder) score += 20;

        // Prefer entries whose icon source exists
        if (File.Exists(p)) score += 40;
        if (File.Exists(t)) score += 20;

        // Prefer non-generic icon candidates: .lnk usually carries app icon
        if (pathIsLnk) score += 20;

        // Penalize obvious helper names
        var name = e.Name.ToLowerInvariant();
        if (name.Contains("update")) score -= 200;
        if (name.Contains("helper")) score -= 50;
        if (name.Contains("uninstall")) score -= 200;

        // Slight preference for shorter/cleaner display names
        score -= Math.Min(e.Name.Length, 40);

        return score;
    }

    private static (string? target, string? args) ResolveShortcut(string lnkPath)
    {
        try
        {
            // Use WScript.Shell COM to resolve .lnk
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return (null, null);
            dynamic? shell = Activator.CreateInstance(shellType);
            if (shell == null) return (null, null);
            try
            {
                dynamic shortcut = shell.CreateShortcut(lnkPath);
                string target = shortcut.TargetPath;
                string arguments = shortcut.Arguments;
                return (string.IsNullOrWhiteSpace(target) ? null : target,
                        string.IsNullOrWhiteSpace(arguments) ? null : arguments);
            }
            finally
            {
                if (Marshal.IsComObject(shell)) Marshal.FinalReleaseComObject(shell);
            }
        }
        catch
        {
            return (null, null);
        }
    }

    private static void ReadAppPaths(RegistryKey root, string subKey, Action<string, string, string, string?, string> add)
    {
        try
        {
            using var key = root.OpenSubKey(subKey);
            if (key == null) return;
            foreach (var name in key.GetSubKeyNames())
            {
                try
                {
                    if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                    using var appKey = key.OpenSubKey(name);
                    var path = appKey?.GetValue(null) as string;
                    if (string.IsNullOrWhiteSpace(path)) continue;
                    path = path.Trim().Trim('"');
                    if (!File.Exists(path)) continue;
                    var display = Path.GetFileNameWithoutExtension(name);
                    if (display.Length <= 2) continue;
                    add(display, path, path, null, "App");
                }
                catch { }
            }
        }
        catch { }
    }

    private static void TryIndexAppsFolder(Action<string, string, string, string?, string> add)
    {
        try
        {
            var shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType == null) return;
            dynamic? shell = Activator.CreateInstance(shellType);
            if (shell == null) return;
            try
            {
                // "shell:AppsFolder" is the virtual folder containing all apps including UWP
                dynamic folder = shell.NameSpace("shell:AppsFolder");
                if (folder == null) return;
                dynamic items = folder.Items();
                foreach (dynamic item in items)
                {
                    try
                    {
                        string name = item.Name;
                        if (string.IsNullOrWhiteSpace(name)) continue;
                        // Path gives the AUMID / parsing name for UWP apps
                        string path = item.Path;
                        if (string.IsNullOrWhiteSpace(path)) continue;
                        // We only want to add entries that look like UWP AUMIDs or useful targets
                        // Start menu .lnks already cover classic apps; AppsFolder adds UWP
                        bool isUwp = path.Contains('!') || (!path.Contains('\\') && !path.Contains('/'));
                        if (!isUwp) continue;
                        string launch = "shell:AppsFolder\\" + path;
                        add(name, launch, launch, null, "App");
                    }
                    catch { }
                    finally
                    {
                        try { if (item != null && Marshal.IsComObject(item)) Marshal.FinalReleaseComObject(item); } catch { }
                    }
                }
            }
            finally
            {
                if (Marshal.IsComObject(shell)) Marshal.FinalReleaseComObject(shell);
            }
        }
        catch { }
    }

    public static void Launch(AppEntry entry, AppSettings settings)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = entry.LaunchTarget,
                UseShellExecute = true
            };
            if (!string.IsNullOrWhiteSpace(entry.Arguments)) psi.Arguments = entry.Arguments;
            Process.Start(psi);
            settings.RecordLaunch(entry.Name);
        }
        catch (Exception ex)
        {
            Program.Log(ex);
            // fallback: try explorer
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{entry.LaunchTarget}\"") { UseShellExecute = true });
            }
            catch { }
        }
    }
}
