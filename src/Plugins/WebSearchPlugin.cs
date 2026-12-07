using System.Diagnostics;
using System.Net;

namespace CrispRun.Plugins;

internal static class WebSearchPlugin
{
    public static SearchResult? TryMatch(string query, AppSettings settings)
    {
        if (string.IsNullOrWhiteSpace(query)) return null;
        var q = query.Trim();

        if (TryPrefix(q, settings.SearchEnginePrefix, "Google", "google", "https://www.google.com/search?q={0}", out var r)) return r;
        if (TryPrefix(q, settings.YouTubePrefix, "YouTube", "youtube", "https://www.youtube.com/results?search_query={0}", out r)) return r;
        if (TryPrefix(q, settings.GitHubPrefix, "GitHub", "github", "https://github.com/search?q={0}", out r)) return r;

        return null;
    }

    public static SearchResult? TryPrefixHint(string query, AppSettings settings)
    {
        if (string.IsNullOrWhiteSpace(query)) return null;
        var q = query.Trim();
        if (q.Contains(' ')) return null; // only for single-token prefix like "g"

        if (IsPrefix(q, settings.SearchEnginePrefix))
            return Hint(q, "Google", "google");
        if (IsPrefix(q, settings.YouTubePrefix))
            return Hint(q, "YouTube", "youtube");
        if (IsPrefix(q, settings.GitHubPrefix))
            return Hint(q, "GitHub", "github");
        return null;
    }

    public static SearchResult? TryEmptyPrefix(string query, AppSettings settings)
    {
        if (string.IsNullOrWhiteSpace(query)) return null;
        var q = query.TrimEnd();
        if (!q.Contains(' ')) return null;

        var parts = q.Split(' ', 2, StringSplitOptions.None);
        if (parts.Length < 2 || !string.IsNullOrWhiteSpace(parts[1])) return null;

        string prefix = parts[0];
        if (IsPrefix(prefix, settings.SearchEnginePrefix))
            return Hint(prefix, "Google", "google");
        if (IsPrefix(prefix, settings.YouTubePrefix))
            return Hint(prefix, "YouTube", "youtube");
        if (IsPrefix(prefix, settings.GitHubPrefix))
            return Hint(prefix, "GitHub", "github");
        return null;
    }

    private static bool IsPrefix(string query, string prefix)
        => !string.IsNullOrWhiteSpace(prefix) && query.Equals(prefix.Trim(), StringComparison.OrdinalIgnoreCase);

    private static SearchResult Hint(string prefix, string name, string badge) => new()
    {
        Title = $"Search {name}...",
        Subtitle = $"Type a space to search {name} (e.g. {prefix} weather)",
        Kind = ResultKind.WebSearch,
        Score = 350,
        Badge = badge
    };

    public static SearchResult Fallback(string query, AppSettings settings)
    {
        var q = query.Trim();
        return new SearchResult
        {
            Title = $"Search the web for \"{q}\"",
            Subtitle = "Open Google search in your browser",
            Kind = ResultKind.WebSearch,
            Score = 10,
            Badge = "google",
            Execute = () => OpenUrl($"https://www.google.com/search?q={WebUtility.UrlEncode(q)}")
        };
    }

    private static bool TryPrefix(string query, string prefix, string name, string badge, string urlTemplate, out SearchResult? result)
    {
        result = null;
        if (string.IsNullOrWhiteSpace(prefix)) return false;
        var p = prefix.Trim();

        // Exclusive only when there is a space after the prefix (e.g. "g weather")
        if (query.StartsWith(p + " ", StringComparison.OrdinalIgnoreCase))
        {
            var term = query[(p.Length + 1)..].Trim();
            if (string.IsNullOrEmpty(term)) return false;
            result = new SearchResult
            {
                Title = $"Search {name} for \"{term}\"",
                Subtitle = $"Open {name} in your browser",
                Kind = ResultKind.WebSearch,
                Score = 1000,
                Badge = badge,
                Execute = () => OpenUrl(string.Format(urlTemplate, WebUtility.UrlEncode(term)))
            };
            return true;
        }

        return false;
    }

    public static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex) { Program.Log(ex); }
    }
}
