using CrispRun.Plugins;

namespace CrispRun;

internal sealed class SearchEngine
{
    private readonly AppIndex _index;
    private readonly AppSettings _settings;
    private readonly Action _openSettings;
    private readonly Action _reloadIndex;

    public SearchEngine(AppIndex index, AppSettings settings, Action openSettings, Action reloadIndex)
    {
        _index = index;
        _settings = settings;
        _openSettings = openSettings;
        _reloadIndex = reloadIndex;
    }

    public List<SearchResult> Search(string query)
    {
        var results = new List<SearchResult>(16);
        if (string.IsNullOrWhiteSpace(query)) return results;
        var q = query.Trim();

        // 1. Web prefix search (explicit only when prefix + space + term)
        var web = WebSearchPlugin.TryMatch(q, _settings);
        if (web != null)
        {
            results.Add(web);
            return results; // explicit intent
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

        // 7. Fallback web search when no strong direct answer
        if (calc == null && conv == null && prefixHint == null)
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
            int score = FuzzyScore(qLower, app.Name.ToLowerInvariant());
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
