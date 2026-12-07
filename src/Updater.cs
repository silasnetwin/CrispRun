using System.Diagnostics;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;

namespace CrispRun;

internal sealed record ReleaseInfo(Version Version, string Tag, string? DownloadUrl, string? PageUrl);

internal static class Updater
{
    private const string Repo = "silasnetwin/CrispRun";
    private static readonly Lazy<HttpClient> HttpLazy = new(CreateClient);
    private static HttpClient Http => HttpLazy.Value;

    public static Version CurrentVersion { get; } = GetCurrentVersion();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CrispRun-Updater");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    private static Version GetCurrentVersion()
    {
        try
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            if (v != null) return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }
        catch { }
        return new Version(1, 0, 0);
    }

    /// <summary>Checks GitHub for the latest release. Prompts on the UI thread when an update exists.</summary>
    public static async Task CheckAsync(Form? uiOwner, bool interactive)
    {
        ReleaseInfo? release = null;
        string? error = null;
        try
        {
            release = await FetchLatestAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }

        void OnUi()
        {
            if (uiOwner.IsDisposed) return;

            if (error != null)
            {
                if (interactive)
                    MessageBox.Show(uiOwner, "Update check failed:\n" + error, "CrispRun",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (release == null || release.Version <= CurrentVersion)
            {
                if (interactive)
                    ShowUpToDate(uiOwner);
                return;
            }

            var answer = MessageBox.Show(uiOwner,
                $"CrispRun v{release.Version} is available (you have v{CurrentVersion}).\n\nInstall it now?",
                "Update available", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (answer != DialogResult.Yes) return;

            if (string.IsNullOrWhiteSpace(release.DownloadUrl))
            {
                OpenReleasePage(release);
                return;
            }

            DownloadAndInstall(uiOwner, release);
        }

        try
        {
            if (uiOwner.IsHandleCreated) uiOwner.BeginInvoke(OnUi);
        }
        catch { }
    }

    private static async void DownloadAndInstall(Form uiOwner, ReleaseInfo release)
    {
        string exe = Application.ExecutablePath;
        string tempExe = Path.Combine(Path.GetTempPath(), "CrispRun-update.exe");
        string scriptPath = Path.Combine(Path.GetTempPath(), "CrispRun-update.cmd");

        try
        {
            uiOwner.Cursor = Cursors.AppStarting;
            using (var response = await Http.GetAsync(release.DownloadUrl, HttpCompletionOption.ResponseHeadersRead))
            {
                response.EnsureSuccessStatusCode();
                await using var source = await response.Content.ReadAsStreamAsync();
                await using var target = File.Create(tempExe);
                await source.CopyToAsync(target);
            }
            uiOwner.Cursor = Cursors.Default;

            // Wait for this process to exit, swap the exe (retrying while it is still locked), restart it.
            string script = $"""
@echo off
timeout /t 2 /nobreak >nul
:retry
move /y "{tempExe}" "{exe}" >nul 2>&1
if errorlevel 1 (
  timeout /t 1 /nobreak >nul
  goto retry
)
start "" "{exe}"
del "%~f0"
""";
            File.WriteAllText(scriptPath, script);

            Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{scriptPath}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Hidden
            });

            Application.Exit();
        }
        catch (Exception ex)
        {
            uiOwner.Cursor = Cursors.Default;
            MessageBox.Show(uiOwner, "Update failed:\n" + ex.Message, "CrispRun",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static void ShowUpToDate(Form uiOwner)
    {
        // Prefer inline status label when the form exposes one (SettingsForm).
        var status = FindControl<Label>(uiOwner, "UpdateStatusLabel");
        if (status != null)
        {
            status.ForeColor = Theme.Current.Accent;
            status.Text = $"✓ CrispRun v{CurrentVersion} ist auf dem neuesten Stand";
            return;
        }

        MessageBox.Show(uiOwner, $"✓ CrispRun v{CurrentVersion} ist auf dem neuesten Stand", "CrispRun",
            MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private static T? FindControl<T>(Control root, string name) where T : Control
    {
        foreach (Control c in root.Controls)
        {
            if (c is T t && string.Equals(c.Name, name, StringComparison.Ordinal))
                return t;
            var nested = FindControl<T>(c, name);
            if (nested != null) return nested;
        }
        return null;
    }

    private static void OpenReleasePage(ReleaseInfo release)
    {
        try
        {
            Process.Start(new ProcessStartInfo(release.PageUrl ?? $"https://github.com/{Repo}/releases/latest")
            {
                UseShellExecute = true
            });
        }
        catch { }
    }

    private static async Task<ReleaseInfo?> FetchLatestAsync()
    {
        using var response = await Http.GetAsync($"https://api.github.com/repos/{Repo}/releases/latest")
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) return null;

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
        var root = doc.RootElement;

        string tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
        var version = ParseVersion(tag);
        if (version == null) return null;

        string? downloadUrl = null;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                string name = asset.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                downloadUrl = asset.TryGetProperty("browser_download_url", out var d) ? d.GetString() : null;
                if (string.Equals(name, "CrispRun.exe", StringComparison.OrdinalIgnoreCase)) break;
            }
        }

        string? pageUrl = root.TryGetProperty("html_url", out var h) ? h.GetString() : null;
        return new ReleaseInfo(version, tag, downloadUrl, pageUrl);
    }

    private static Version? ParseVersion(string tag)
    {
        var s = tag.Trim();
        if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase)) s = s[1..];
        int dash = s.IndexOf('-');
        if (dash >= 0) s = s[..dash];
        return Version.TryParse(s, out var v) ? v : null;
    }
}
