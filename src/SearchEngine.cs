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

        // 1. Web prefix search (explicit)
        var web = WebSearchPlugin.TryMatch(q, _settings);
        if (web != null)
        {
            results.Add(web);
            return results; // explicit intent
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

        // 6. Fallback web search if nothing strong
        if (results.Count == 0 || (!results.Any(r => r.Kind == ResultKind.App || r.Kind == ResultKind.Calculator || r.Kind == ResultKind.Converter || r.Kind == ResultKind.SystemCommand)))
        {
            // no local match
        }
        // Always offer web fallback at the end when there is a query
        if (calc == null && conv == null && web == null)
        {
            // Add fallback if no direct answer plugins matched
            bool hasGoodLocal = results.Any(r => r.Kind == ResultKind.App && r.Score > 700);
            if (!hasGoodLocal)
                results.Add(WebSearchPlugin.Fallback(q, _settings));
            else
                results.Add(WebSearchPlugin.Fallback(q, _settings)); // still useful at bottom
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
        if (target == query) return 400;
        if (target.StartsWith(query, StringComparison.Ordinal)) return 300 + (query.Length * 2);
        if (target.Contains(query, StringComparison.Ordinal)) return 220 + (query.Length * 2);

        // acronym / subsequence match
        int qi = 0;
        int lastMatch = -2;
        int consecutive = 0;
        int score = 0;
        for (int ti = 0; ti < target.Length && qi < query.Length; ti++)
        {
            if (target[ti] == query[qi])
            {
                score += 10;
                if (ti == lastMatch + 1) { consecutive++; score += 8 + consecutive * 2; }
                else consecutive = 0;
                // word boundary bonus
                if (ti == 0 || target[ti - 1] == ' ' || target[ti - 1] == '-' || target[ti - 1] == '_' || target[ti - 1] == '.')
                    score += 12;
                lastMatch = ti;
                qi++;
            }
        }

        if (qi != query.Length) return 0; // not all chars matched
        // prefer tighter matches
        score -= Math.Max(0, target.Length - query.Length);
        return score;
    }
}
