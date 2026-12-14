using System.Net;
using System.Reflection;

namespace HwMonitor;

/// <summary>
/// "Check for updates": asks the GitHub Releases API whether the repository's latest
/// release tag is newer than the running app. The current version comes from the
/// assembly version set in HwMonitor.csproj (<c>&lt;Version&gt;</c>), so bumping the
/// csproj is all the app needs to stay in sync with releases (see RELEASING.md).
///
/// Notes:
/// - The repo must be PUBLIC for this to work. The GitHub API answers 404 for private
///   repositories when called without a token, and we deliberately ship no token.
/// - Unauthenticated GitHub API calls are limited to 60/hour per IP; this button is
///   pressed manually and rarely, so that is far more than enough.
/// - Every failure mode (private repo, no network, rate limit, timeout) produces a
///   friendly message instead of an exception dialog.
/// </summary>
internal static class UpdateChecker
{
    private const string Repo = "nharris28/orion-monitor";

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        // GitHub's API requires a User-Agent header; any value is accepted.
        c.DefaultRequestHeaders.UserAgent.ParseAdd("OrionMonitor-update-check");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return c;
    }

    /// <summary>The running app's version as Major.Minor.Build (from the csproj).</summary>
    internal static Version CurrentVersion()
    {
        var v = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0);
        return new Version(v.Major, v.Minor, v.Build);
    }

    /// <summary>
    /// Queries the latest release and returns a short, friendly status line for the
    /// Options tab. Never throws; every failure becomes a message.
    /// </summary>
    internal static async Task<string> CheckAsync()
    {
        var current = CurrentVersion();
        try
        {
            using var resp = await Http.GetAsync($"https://api.github.com/repos/{Repo}/releases/latest").ConfigureAwait(false);

            if (resp.StatusCode == HttpStatusCode.NotFound || resp.StatusCode == HttpStatusCode.Forbidden)
                return "Can't check for updates: the repository is private or rate-limited. Try again later.";

            resp.EnsureSuccessStatusCode();
            var json = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);

            var tag = ExtractTagName(json);
            if (string.IsNullOrEmpty(tag))
                return "Can't check for updates: unexpected response from GitHub.";

            var latest = ParseVersion(tag);
            if (latest is null)
                return $"Latest release is '{tag}' but its version couldn't be read.";

            int cmp = Compare(latest, current);
            return cmp > 0
                ? $"Update available: {tag} (you have v{current}). Get it from the GitHub Releases page."
                : cmp == 0
                    ? $"You're up to date (v{current})."
                    : $"You're running v{current}, newer than the latest release ({tag}).";
        }
        catch (TaskCanceledException)
        {
            return "The update check timed out. Check your internet connection and try again.";
        }
        catch (HttpRequestException ex)
        {
            return $"Couldn't reach GitHub: {ex.Message}";
        }
    }

    /// <summary>
    /// Minimal tag_name extraction without pulling in a JSON model: finds the value of
    /// the "tag_name" key. The GitHub API response for a single release is small and
    /// its shape is stable; a full deserialization model would be more code for no gain.
    /// </summary>
    private static string? ExtractTagName(string json)
    {
        const string key = "\"tag_name\":";
        int i = json.IndexOf(key, StringComparison.Ordinal);
        if (i < 0) return null;
        int q1 = json.IndexOf('"', i + key.Length);
        if (q1 < 0) return null;
        int q2 = json.IndexOf('"', q1 + 1);
        if (q2 < 0) return null;
        return json.Substring(q1 + 1, q2 - q1 - 1);
    }

    /// <summary>Parses a tag like "v1.2.1" (or "1.2.1", "1.2") into Major.Minor.Build. Returns null if unparseable.</summary>
    private static Version? ParseVersion(string tag)
    {
        var t = tag.Trim();
        if (t.Length > 0 && (t[0] == 'v' || t[0] == 'V')) t = t.Substring(1);
        var parts = t.Split('.');
        if (parts.Length == 0 || parts.Length > 3) return null;
        try
        {
            int major = parts.Length > 0 && int.TryParse(parts[0], out int a) ? a : 0;
            int minor = parts.Length > 1 && int.TryParse(parts[1], out int b) ? b : 0;
            int build = parts.Length > 2 && int.TryParse(parts[2], out int c) ? c : 0;
            return new Version(major, minor, build);
        }
        catch { return null; }
    }

    private static int Compare(Version a, Version b)
    {
        int c = a.Major.CompareTo(b.Major); if (c != 0) return c;
        c = a.Minor.CompareTo(b.Minor); if (c != 0) return c;
        return a.Build.CompareTo(b.Build);
    }
}