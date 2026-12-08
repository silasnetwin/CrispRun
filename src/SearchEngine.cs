using System.Text.RegularExpressions;
using CrispRun.Plugins;

namespace CrispRun;

internal sealed class SearchEngine
{
    private readonly AppIndex _index;
    private readonly AppSettings _settings;
    private readonly Action _openSettings;
    private readonly Action _reloadIndex;
    private readonly MarketplacePluginService? _marketplace;

    public SearchEngine(AppIndex index, AppSettings settings, Action openSettings, Action reloadIndex, MarketplacePluginService? marketplace = null)
    {
        _index = index;
        _settings = settings;
        _openSettings = openSettings;
        _reloadIndex = reloadIndex;
        _marketplace = marketplace;
    }

    public List<SearchResult> Search(string query)
    {
        var results = new List<SearchResult>(16);
        if (string.IsNullOrWhiteSpace(query)) return results;
        var q = query.Trim();

        // 1. Marketplace plugin explicit trigger (e.g. "gh silasnetwin/CrispRun", "port 3000")
        var marketplaceDynamic = MarketplaceDynamicResults(q);
        if (marketplaceDynamic.Count > 0)
        {
            results.AddRange(marketplaceDynamic);
            return results.Take(10).ToList();
        }

        // 2. Web prefix search (explicit only when prefix + space + term)
        var web = WebSearchPlugin.TryMatch(q, _settings);
        if (web != null)
        {
            results.Add(web);
            return results; // explicit intent
        }

        // Emoji lookup (emoji ... or :...)
        var emojiResults = EmojiPlugin.TryMatch(q);
        if (emojiResults.Count > 0)
        {
            results.AddRange(emojiResults);
            return results.Take(10).ToList();
        }

        // Marketplace trigger typed but no term yet (e.g. "snip ", "port ")
        var marketplaceEmpty = TryMarketplaceEmpty(q);
        if (marketplaceEmpty != null)
        {
            results.Add(marketplaceEmpty);
            return results;
        }

        // Prefix typed but no search term yet (e.g. "g ")
        var emptyPrefix = WebSearchPlugin.TryEmptyPrefix(q, _settings);
        if (emptyPrefix != null)
        {
            results.Add(emptyPrefix);
            return results;
        }

        // 2. Calculator
        var calc = CalculatorPlugin.TryEvaluate(q);
        if (calc != null) results.Add(calc);

        // 3. Unit / currency conversion
        var conv = ConverterPlugin.TryConvert(q, _settings);
        if (conv != null) results.Add(conv);

        // 4. System commands (> prefix or keyword)
        var cmds = SystemCommandPlugin.Match(q, _settings, _openSettings, _reloadIndex);
        results.AddRange(cmds);

        // 5. App search
        var appResults = SearchApps(q);
        results.AddRange(appResults);

        // 6. Prefix hint (e.g. "g" -> show "Search Google..." below local matches)
        var prefixHint = WebSearchPlugin.TryPrefixHint(q, _settings);
        if (prefixHint != null)
            results.Add(prefixHint);

        // Marketplace prefix hints (e.g. "sn" -> "snip ...")
        results.AddRange(MarketplacePrefixHints(q));

        // 7. Fallback web search when no strong direct answer
        if (calc == null && conv == null && prefixHint == null && !results.Any(r => r.Kind == ResultKind.MarketplacePlugin))
        {
            results.Add(WebSearchPlugin.Fallback(q, _settings));
        }

        // Sort by score desc, stable-ish by title
        return results
            .OrderByDescending(r => r.Score)
            .ThenBy(r => r.Title, StringComparer.OrdinalIgnoreCase)
            .Take(10)
            .ToList();
    }

    private List<SearchResult> SearchApps(string query)
    {
        var list = new List<SearchResult>();
        var q = query.Trim();
        var qLower = q.ToLowerInvariant();
        foreach (var app in _index.Entries)
        {
            int score = FuzzyScore(qLower, app.LowerName);
            if (score <= 0) continue;

            // frequency boost
            if (_settings.LaunchCounts.TryGetValue(app.Name, out int count))
                score += Math.Min(count * 15, 150);

            // small bonus for short names (more precise)
            if (app.Name.Length <= q.Length + 3) score += 10;

            list.Add(new SearchResult
            {
                Title = app.Name,
                Subtitle = app.Kind,
                Kind = ResultKind.App,
                Score = 500 + score,
                IconPath = app.Path,
                Execute = () => AppIndex.Launch(app, _settings)
            });
        }

        return list.OrderByDescending(r => r.Score).Take(8).ToList();
    }

    private SearchResult? TryMarketplaceExact(string query)
    {
        if (_marketplace == null) return null;
        foreach (var plugin in _marketplace.Snapshot())
        {
            var prefix = (plugin.TriggerPrefix ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(prefix)) continue;

            // Accept "prefix term" (space) or "prefix:term" style; also "prefixterm" when prefix already ends with separator in config.
            string? term = null;
            if (query.StartsWith(prefix + " ", StringComparison.OrdinalIgnoreCase))
                term = query[(prefix.Length + 1)..].Trim();
            else if (prefix.EndsWith(":", StringComparison.Ordinal) && query.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                term = query[prefix.Length..].Trim();
            else if (query.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && query.Length > prefix.Length
                     && (char.IsWhiteSpace(query[prefix.Length]) || !char.IsLetterOrDigit(prefix[^1])))
                term = query[prefix.Length..].Trim();

            if (string.IsNullOrWhiteSpace(term)) continue;

            return BuildMarketplaceResult(plugin, query, term, 1050);
        }
        return null;
    }

    private SearchResult? TryMarketplaceEmpty(string query)
    {
        if (_marketplace == null) return null;
        var q = query.TrimEnd();
        if (!q.Contains(' ')) return null;
        var parts = q.Split(' ', 2, StringSplitOptions.None);
        if (parts.Length < 2 || !string.IsNullOrWhiteSpace(parts[1])) return null;
        string typedPrefix = parts[0];

        foreach (var plugin in _marketplace.Snapshot())
        {
            var prefix = (plugin.TriggerPrefix ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(prefix)) continue;
            if (string.Equals(typedPrefix, prefix, StringComparison.OrdinalIgnoreCase))
                return BuildMarketplaceHint(plugin);
        }
        return null;
    }

    private IEnumerable<SearchResult> MarketplacePrefixHints(string query)
    {
        if (_marketplace == null) yield break;
        var q = query.Trim();
        if (q.Contains(' ')) yield break; // only while typing the trigger token

        foreach (var plugin in _marketplace.Snapshot())
        {
            var prefix = (plugin.TriggerPrefix ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(prefix)) continue;

            bool exact = string.Equals(q, prefix, StringComparison.OrdinalIgnoreCase);
            bool partial = prefix.StartsWith(q, StringComparison.OrdinalIgnoreCase) ||
                           plugin.Name.StartsWith(q, StringComparison.OrdinalIgnoreCase);
            if (!exact && !partial) continue;

            // Don't duplicate if an exact trigger-with-term was already handled.
            yield return new SearchResult
            {
                Title = plugin.Name,
                Subtitle = $"Marketplace-Plugin: tippe \"{prefix} …\" und Enter · {plugin.Category}",
                Kind = ResultKind.MarketplacePlugin,
                Score = exact ? 420 : 280,
                Badge = "plugin",
                CopyText = prefix + " ",
                Execute = () => { /* hint only - selecting inserts prefix via Tab/Enter behavior handled by UI */ }
            };
        }
    }

    private static SearchResult BuildMarketplaceResult(MarketplacePlugin plugin, string query, string term, int score)
    {
        return new SearchResult
        {
            Title = plugin.Name,
            Subtitle = $"{plugin.Category} · {term}",
            Kind = ResultKind.MarketplacePlugin,
            Score = score,
            Badge = "plugin",
            CopyText = term,
            Execute = () => MarketplacePluginService.Execute(plugin, query)
        };
    }

    private static SearchResult BuildMarketplaceHint(MarketplacePlugin plugin)
    {
        var prefix = (plugin.TriggerPrefix ?? string.Empty).Trim();
        return new SearchResult
        {
            Title = plugin.Name,
            Subtitle = $"Marketplace-Plugin: tippe nach \"{prefix}\" deinen Begriff und drücke Enter",
            Kind = ResultKind.MarketplacePlugin,
            Score = 420,
            Badge = "plugin",
            CopyText = prefix + " "
        };
    }

    private List<SearchResult> MarketplaceDynamicResults(string query)
    {
        var results = new List<SearchResult>();
        if (_marketplace == null) return results;
        var q = query.Trim();
        var qLower = q.ToLowerInvariant();

        foreach (var plugin in _marketplace.Snapshot())
        {
            var prefix = (plugin.TriggerPrefix ?? string.Empty).Trim();
            var name = (plugin.Name ?? string.Empty).Trim();
            var id = (plugin.Id ?? "").ToLowerInvariant();

            bool prefixMatch = !string.IsNullOrEmpty(prefix) && (qLower.StartsWith((prefix + " ").ToLowerInvariant()) || (qLower.StartsWith(prefix.ToLowerInvariant()) && qLower.Length > prefix.Length && !char.IsLetterOrDigit(prefix[^1])));
            bool prefixExact = !string.IsNullOrEmpty(prefix) && string.Equals(qLower, prefix.ToLowerInvariant());
            bool nameMatch = !string.IsNullOrEmpty(name) && (name.ToLowerInvariant().Contains(qLower) || qLower.Contains(name.ToLowerInvariant()));

            // direct color input (#hex or rgb(...)) should also trigger color plugin
            bool isColorInput = (Regex.IsMatch(q, @"^#?[0-9a-fA-F]{6}\b") || Regex.IsMatch(q, @"^rgb\s*\(", RegexOptions.IgnoreCase));
            if (id == "crisprun-color-picker" && isColorInput)
            {
                var conv = MarketplacePluginService.ExecuteColor(q, copyOnly: false);
                if (!string.IsNullOrWhiteSpace(conv))
                {
                    results.Add(new SearchResult { Title = conv, Subtitle = "Farbe konvertieren · Enter kopiert HEX", Kind = ResultKind.MarketplacePlugin, Score = 1200, Badge = "plugin", CopyText = conv.Split('|')[0].Trim(), Execute = () => MarketplacePluginService.Execute(plugin, q) });
                    return results;
                }
            }

            // clean/dns/trash keywords for system cleanup plugin
            if (id == "crisprun-system-cleanup")
            {
                if (qLower == "clean" || qLower == "dns" || qLower == "trash" || qLower == "flushdns" || qLower.StartsWith("clean "))
                {
                    results.Add(new SearchResult { Title = "DNS-Cache leeren", Subtitle = "ipconfig /flushdns ausführen", Kind = ResultKind.MarketplacePlugin, Score = 1100, Badge = "plugin", Execute = () => MarketplacePluginService.Execute(plugin, "dns") });
                    results.Add(new SearchResult { Title = "Temp-Ordner bereinigen", Subtitle = "%TEMP% leeren", Kind = ResultKind.MarketplacePlugin, Score = 1090, Badge = "plugin", Execute = () => MarketplacePluginService.Execute(plugin, "temp") });
                    results.Add(new SearchResult { Title = "Papierkorb leeren", Subtitle = "Windows Papierkorb leeren", Kind = ResultKind.MarketplacePlugin, Score = 1080, Badge = "plugin", Execute = () => MarketplacePluginService.Execute(plugin, "trash") });
                    return results;
                }
            }

                        // clipboard history plugin
            if (id == "crisprun-clipboard-history")
            {
                if (prefixMatch || prefixExact || qLower == "clip" || qLower.StartsWith("clip "))
                {
                    var term = prefixMatch ? MarketplacePluginService.ExtractTerm(q, prefix) : (qLower.StartsWith("clip ") ? q.Substring(5).Trim() : string.Empty);
                    return BuildClipboardResults(plugin, q, term);
                }
            }

            // process manager plugin
            if (id == "crisprun-process-manager")
            {
                if (prefixMatch || prefixExact || qLower == "kill" || qLower.StartsWith("kill "))
                {
                    var term = prefixMatch ? MarketplacePluginService.ExtractTerm(q, prefix) : (qLower.StartsWith("kill ") ? q.Substring(5).Trim() : string.Empty);
                    return BuildProcessResults(plugin, q, term);
                }
            }
if (!prefixMatch && !prefixExact && !nameMatch) continue;

            // prefix typed with term
            if (prefixMatch)
            {
                var term = MarketplacePluginService.ExtractTerm(q, prefix);
                if (id == "crisprun-port-killer")
                {
                    return BuildPortResults(plugin, q, term);
                }
                if (id == "crisprun-color-picker")
                {
                    var conv = MarketplacePluginService.ExecuteColor(term, copyOnly: false);
                    if (!string.IsNullOrWhiteSpace(conv))
                    {
                        results.Add(new SearchResult { Title = conv, Subtitle = "HEX / RGB / HSL · Enter kopiert HEX", Kind = ResultKind.MarketplacePlugin, Score = 1200, Badge = "plugin", CopyText = conv.Split('|')[0].Trim(), Execute = () => MarketplacePluginService.Execute(plugin, q) });
                        return results;
                    }
                }
                // generic: single actionable result
                var payload = (plugin.ScriptOrPayload ?? "").Trim();
                bool isPs = payload.Contains("action", StringComparison.OrdinalIgnoreCase) && (payload.Contains("powershell", StringComparison.OrdinalIgnoreCase) || payload.Contains("script", StringComparison.OrdinalIgnoreCase) || payload.Contains("ps1", StringComparison.OrdinalIgnoreCase));
                if (!isPs && payload.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)) isPs = true;
                if (isPs)
                {
                    // Run script only when user provided a term (or explicit space) to avoid blocking UI on mere prefix hover.
                    bool hasTerm = q.StartsWith(prefix + " ", StringComparison.OrdinalIgnoreCase) || (q.Length > prefix.Length && !string.IsNullOrWhiteSpace(term));
                    if (!hasTerm)
                    {
                        results.Add(new SearchResult { Title = name, Subtitle = $"{plugin.Category} - tippe: {prefix} <text>", Kind = ResultKind.MarketplacePlugin, Score = 1100, Badge = "plugin", CopyText = prefix + " " });
                        return results;
                    }
                    var lines = MarketplacePluginService.RunPluginScriptLines(plugin, term);
                    if (lines.Count > 0)
                    {
                        int score = 1200;
                        foreach (var line in lines.Take(10))
                        {
                            var lineCopy = line;
                            results.Add(new SearchResult { Title = line, Subtitle = $"{plugin.Name} - Enter kopiert", Kind = ResultKind.MarketplacePlugin, Score = score--, Badge = "plugin", CopyText = lineCopy, Execute = () => MarketplacePluginService.CopyToClipboard(lineCopy) });
                        }
                        return results;
                    }
                }
                results.Add(new SearchResult { Title = name, Subtitle = $"{plugin.Category} - {term}", Kind = ResultKind.MarketplacePlugin, Score = 1100, Badge = "plugin", CopyText = term, Execute = () => MarketplacePluginService.Execute(plugin, q) });
                return results;
            }

            // name match or exact prefix without term: show as top result
            if (prefixExact || nameMatch)
            {
                results.Add(new SearchResult { Title = name, Subtitle = $"Marketplace-Plugin · tippe \"{prefix}\" + Begriff und Enter · {plugin.Category}", Kind = ResultKind.MarketplacePlugin, Score = nameMatch ? 900 : 700, Badge = "plugin", CopyText = string.IsNullOrEmpty(prefix) ? name : prefix + " ", Execute = prefixExact ? null : () => { } });
            }
        }

        // dedupe by title+subtitle
        return results.GroupBy(r => r.Title + "|" + r.Subtitle).Select(g => g.First()).Take(8).ToList();
    }

    private List<SearchResult> BuildPortResults(MarketplacePlugin plugin, string query, string term)
    {
        var results = new List<SearchResult>();
        var raw = (term ?? "").Trim();
        var parts = raw.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool wantsKill = parts.Any(p => string.Equals(p, "kill", StringComparison.OrdinalIgnoreCase));
        var portFilter = parts.FirstOrDefault(p => p.All(char.IsDigit));

        var ports = MarketplacePluginService.GetListeningPorts();
        if (!string.IsNullOrWhiteSpace(portFilter)) ports = ports.Where(p => p.port == portFilter).ToList();

        if (ports.Count == 0)
        {
            results.Add(new SearchResult { Title = string.IsNullOrWhiteSpace(portFilter) ? "Keine aktiven TCP-Ports gefunden" : $"Kein Prozess auf Port {portFilter}", Subtitle = "netstat -ano", Kind = ResultKind.MarketplacePlugin, Score = 1100, Badge = "plugin", Execute = () => MarketplacePluginService.Execute(plugin, query) });
            return results;
        }

        foreach (var p in ports.Take(8))
        {
            var title = $"Port {p.port}  ·  {p.name}";
            var subtitle = wantsKill ? $"PID {p.pid} · Enter beendet Prozess" : $"PID {p.pid} · Enter kopiert / tippe 'port kill {p.port}'";
            var portCopy = p.port;
            results.Add(new SearchResult { Title = title, Subtitle = subtitle, Kind = ResultKind.MarketplacePlugin, Score = 1100, Badge = "plugin", CopyText = portCopy, Execute = () => MarketplacePluginService.Execute(plugin, wantsKill ? $"port kill {portCopy}" : $"port {portCopy}") });
        }
        return results;
    }

    private List<SearchResult> BuildClipboardResults(MarketplacePlugin plugin, string query, string term)
    {
        var results = new List<SearchResult>();
        var items = ClipboardHistoryService.Search(term);
        if (items.Count == 0)
        {
            results.Add(new SearchResult
            {
                Title = string.IsNullOrWhiteSpace(term) ? "Clipboard-Verlauf ist leer" : $"Keine Treffer für \"{term}\"",
                Subtitle = "Kopiere etwas – CrispRun merkt sich die letzten 25 Texte",
                Kind = ResultKind.MarketplacePlugin,
                Score = 1100,
                Badge = "plugin"
            });
            return results;
        }

        int score = 1200;
        foreach (var item in items.Take(10))
        {
            var text = item.Text ?? string.Empty;
            var oneLine = text.Replace("\r", " ").Replace("\n", " ").Trim();
            var preview = oneLine.Length > 90 ? oneLine.Substring(0, 90) + "…" : oneLine;
            var age = FormatAge(item.CopiedAt);
            var textCopy = text;
            results.Add(new SearchResult
            {
                Title = preview,
                Subtitle = $"Zwischenablage · {age} · Enter kopiert & fügt ein",
                Kind = ResultKind.MarketplacePlugin,
                Score = score--,
                Badge = "clip",
                CopyText = textCopy,
                Execute = () => ClipboardHistoryService.CopyAndPaste(textCopy)
            });
        }
        return results;
    }

    private static string FormatAge(DateTime time)
    {
        var span = DateTime.Now - time;
        if (span.TotalSeconds < 10) return "gerade eben";
        if (span.TotalMinutes < 1) return $"{Math.Max(1, (int)span.TotalSeconds)} s";
        if (span.TotalHours < 1) return $"{(int)span.TotalMinutes} min";
        if (span.TotalDays < 1) return $"{(int)span.TotalHours} h";
        return time.ToString("dd.MM. HH:mm");
    }

    private List<SearchResult> BuildProcessResults(MarketplacePlugin plugin, string query, string term)
    {
        var results = new List<SearchResult>();
        var procs = ProcessManagerService.Search(term);
        if (procs.Count == 0)
        {
            results.Add(new SearchResult
            {
                Title = string.IsNullOrWhiteSpace(term) ? "Kein Prozess gefunden" : $"Kein Prozess für \"{term}\"",
                Subtitle = "Tippe 'kill <prozessname>' zum Filtern",
                Kind = ResultKind.MarketplacePlugin,
                Score = 1100,
                Badge = "plugin"
            });
            return results;
        }

        int score = 1200;
        foreach (var p in procs)
        {
            var name = p.Name;
            var ram = p.RamText;
            var pid = p.Pid;
            results.Add(new SearchResult
            {
                Title = name,
                Subtitle = $"PID {pid} · {ram} RAM · Enter beendet Prozess sauber",
                Kind = ResultKind.MarketplacePlugin,
                Score = score--,
                Badge = "kill",
                CopyText = name,
                Execute = () =>
                {
                    var (_, message) = ProcessManagerService.KillByName(name);
                    try { MarketplacePluginService.CopyToClipboard(message); } catch { }
                    MarketplacePluginService.ShowToastPublic(message);
                }
            });
        }
        return results;
    }
    internal static int FuzzyScore(string query, string target)
    {
        if (string.IsNullOrEmpty(query) || string.IsNullOrEmpty(target)) return 0;
        if (target == query) return 500;
        if (target.StartsWith(query, StringComparison.Ordinal)) return 400 + (query.Length * 3);

        // Word-boundary prefix (e.g. "ch" matches "Google Chrome" at "Chrome")
        int wordPrefix = WordPrefixScore(query, target);
        if (wordPrefix > 0) return 320 + wordPrefix;

        // Contiguous substring: strong only at word boundary, weak in middle
        int idx = target.IndexOf(query, StringComparison.Ordinal);
        if (idx >= 0)
        {
            bool boundary = idx == 0 || IsWordBoundary(target[idx - 1]);
            if (boundary) return 260 + (query.Length * 2);
            // mid-word substring (e.g. "gg" inside "debuggable") - keep low
            return 120 + query.Length;
        }

        // Acronym / subsequence match (e.g. "gg" -> Git GUI, "vsc" -> Visual Studio Code)
        int qi = 0;
        int lastMatch = -2;
        int consecutive = 0;
        int score = 0;
        int wordBoundaryHits = 0;
        for (int ti = 0; ti < target.Length && qi < query.Length; ti++)
        {
            if (target[ti] == query[qi])
            {
                score += 10;
                if (ti == lastMatch + 1)
                {
                    consecutive++;
                    score += 8 + consecutive * 2;
                }
                else
                {
                    consecutive = 0;
                }

                if (IsWordStart(target, ti))
                {
                    score += 20;
                    wordBoundaryHits++;
                }

                lastMatch = ti;
                qi++;
            }
        }

        if (qi != query.Length) return 0; // not all chars matched

        // Prefer acronym-like matches (all matched chars at word starts)
        if (wordBoundaryHits == query.Length)
            score += 180;

        // Prefer tighter matches
        score -= Math.Max(0, (target.Length - query.Length) / 2);
        return score;
    }

    private static int WordPrefixScore(string query, string target)
    {
        // Match query at start of any word in target
        for (int i = 0; i < target.Length; i++)
        {
            if (!IsWordStart(target, i)) continue;
            if (i + query.Length <= target.Length && string.Compare(target, i, query, 0, query.Length, StringComparison.Ordinal) == 0)
            {
                // earlier word = better
                return (query.Length * 3) - Math.Min(i, 20);
            }
        }
        return 0;
    }

    private static bool IsWordStart(string text, int index)
    {
        if (index == 0) return true;
        return IsWordBoundary(text[index - 1]);
    }

    private static bool IsWordBoundary(char c)
        => c == ' ' || c == '-' || c == '_' || c == '.' || c == '(' || c == ')' || c == '[' || c == ']';
}



