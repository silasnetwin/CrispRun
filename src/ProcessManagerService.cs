using System.Diagnostics;

namespace CrispRun;

internal sealed class ProcessInfoEntry
{
    public int Pid { get; init; }
    public string Name { get; init; } = "";
    public long WorkingSetBytes { get; init; }
    public string RamText => WorkingSetBytes <= 0 ? "0 MB" : $"{Math.Max(1, WorkingSetBytes / 1024 / 1024)} MB";
}

internal static class ProcessManagerService
{
    public static List<ProcessInfoEntry> Search(string? term)
    {
        var t = (term ?? string.Empty).Trim();
        IEnumerable<Process> procs;
        try { procs = Process.GetProcesses(); }
        catch { return new List<ProcessInfoEntry>(); }

        var list = new List<ProcessInfoEntry>();
        foreach (var p in procs)
        {
            try
            {
                var name = p.ProcessName ?? "";
                if (string.IsNullOrWhiteSpace(name)) continue;
                if (!string.IsNullOrWhiteSpace(t) && name.IndexOf(t, StringComparison.OrdinalIgnoreCase) < 0) continue;
                long ws = 0;
                try { ws = p.WorkingSet64; } catch { }
                list.Add(new ProcessInfoEntry { Pid = p.Id, Name = name, WorkingSetBytes = ws });
            }
            catch { }
            finally { try { p.Dispose(); } catch { } }
        }

        return list
            .GroupBy(x => x.Name.ToLowerInvariant())
            .Select(g => new ProcessInfoEntry
            {
                Pid = g.OrderByDescending(x => x.WorkingSetBytes).First().Pid,
                Name = g.OrderByDescending(x => x.WorkingSetBytes).First().Name,
                WorkingSetBytes = g.Sum(x => x.WorkingSetBytes)
            })
            .OrderByDescending(x => x.WorkingSetBytes)
            .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .Take(12)
            .ToList();
    }

    public static (int killed, string message) KillByName(string name)
    {
        var killed = 0;
        var errors = new List<string>();
        try
        {
            var procs = Process.GetProcessesByName(name);
            if (procs.Length == 0) return (0, $"Kein Prozess '{name}' gefunden.");
            foreach (var p in procs)
            {
                try
                {
                    p.CloseMainWindow();
                    if (!p.WaitForExit(1200))
                    {
                        try { p.Kill(entireProcessTree: true); } catch { p.Kill(); }
                        p.WaitForExit(1500);
                    }
                    killed++;
                }
                catch (Exception ex) { errors.Add(ex.Message); }
                finally { try { p.Dispose(); } catch { } }
            }
        }
        catch (Exception ex) { return (0, ex.Message); }

        if (killed > 0 && errors.Count == 0) return (killed, $"{name} beendet ({killed}).");
        if (killed > 0) return (killed, $"{name}: {killed} beendet, {errors.Count} Fehler.");
        return (0, errors.FirstOrDefault() ?? $"Konnte '{name}' nicht beenden.");
    }
}
