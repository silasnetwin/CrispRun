using System.Diagnostics;
using System.Net;

namespace CrispRun.Plugins;

internal static class WebSearchPlugin
{
    public static SearchResult? TryMatch(string query, AppSettings settings)
    {
        if (string.IsNullOrWhiteSpace(query)) return null;
        var q = query.Trim();

        if (TryPrefix(q, settings.SearchEnginePrefix, "Google", "https://www.google.com/search?q={0}", out var r)) return r;
        if (TryPrefix(q, settings.YouTubePrefix, "YouTube", "https://www.youtube.com/results?search_query={0}", out r)) return r;
        if (TryPrefix(q, settings.GitHubPrefix, "GitHub", "https://github.com/search?q={0}", out r)) return r;

        return null;
    }

    public static SearchResult Fallback(string query, AppSettings settings)
    {
        var q = query.Trim();
        return new SearchResult
        {
            Title = $"Search the web for \"{q}\"",
            Subtitle = "Open Google search in your browser",
            Kind = ResultKind.WebSearch,
            Score = 10,
            Execute = () => OpenUrl($"https://www.google.com/search?q={WebUtility.UrlEncode(q)}")
        };
    }

    private static bool TryPrefix(string query, string prefix, string name, string urlTemplate, out SearchResult? result)
    {
        result = null;
        if (string.IsNullOrWhiteSpace(prefix)) return false;
        var p = prefix.Trim();
        if (query.Equals(p, StringComparison.OrdinalIgnoreCase))
        {
            result = new SearchResult
            {
                Title = $"Search {name}...",
                Subtitle = $"Type: {p} <search term>",
                Kind = ResultKind.WebSearch,
                Score = 900
            };
            return true;
        }

        if (query.StartsWith(p + " ", StringComparison.OrdinalIgnoreCase))
        {
            var term = query[(p.Length + 1)..].Trim();
            if (string.IsNullOrEmpty(term)) return false;
            result = new SearchResult
            {
                Title = $"Search {name} for \"{term}\"",
                Subtitle = $"Open {name} in your browser",
                Kind = ResultKind.WebSearch,
                Score = 900,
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
