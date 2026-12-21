using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Reflection;

namespace HwMonitor;

/// <summary>
/// Outcome of an update check. <see cref="Available"/> is true only when the
/// latest GitHub release is strictly newer than the running app AND a downloadable
/// .zip asset could be found on that release. <see cref="Message"/> is a short,
/// friendly, plain-language line suitable for the Options hint label.
/// </summary>
internal sealed record UpdateResult(bool Available, string Message, string? ZipUrl);

/// <summary>
/// "Check for updates": asks the GitHub Releases API whether the repository's latest
/// release tag is newer than the running app, then -- on the user's confirmation --
/// downloads the release .zip locally, extracts the installer, and launches it.
/// The current version comes from the assembly version set in HwMonitor.csproj
/// (<c>&lt;Version&gt;</c>), so bumping the csproj is all the app needs to stay in
/// sync with releases (see RELEASING.md).
///
/// Notes:
/// - The repo must be PUBLIC for this to work. The GitHub API answers 404 for private
///   repositories when called without a token, and we deliberately ship no token.
/// - Unauthenticated GitHub API calls are limited to 60/hour per IP; this button is
///   pressed manually and rarely, so that is far more than enough.
/// - Every failure mode (private repo, no network, rate limit, timeout) produces a
///   friendly message instead of an exception dialog.
/// - The downloaded .zip is fetched over HTTPS from GitHub's official asset CDN. The
///   setup exe inside is unsigned, so Windows SmartScreen may still show its usual
///   prompt -- the same prompt the manual download flow has always shown.
/// - The installer (OrionMonitor.iss) closes running instances itself before copying
///   files, so launching it is the app's final act; nothing here needs to wait.
/// </summary>
internal static class UpdateChecker
{
    private const string Repo = "nharris28/orion-monitor";

    private static readonly HttpClient Http = CreateClient();

    /// <summary>Generous ceiling for the ~65 MB update download. HttpClient.Timeout caps the
    /// WHOLE request (not per-read), so it must comfortably exceed the slowest realistic
    /// download (~15 min covers even a ~1 Mbps connection). Deliberately finite rather than
    /// infinite so a stalled connection eventually fails with the friendly error instead of
    /// hanging forever. Fixed 2026-12-21 after external review of 1.7.2.</summary>
    private static readonly HttpClient DownloadHttp = new() { Timeout = TimeSpan.FromMinutes(15) };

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
    /// Queries the latest release. Never throws; every failure becomes a friendly message.
    /// </summary>
    internal static async Task<UpdateResult> CheckAsync()
    {
        var current = CurrentVersion();
        try
        {
            using var resp = await Http.GetAsync($"https://api.github.com/repos/{Repo}/releases/latest").ConfigureAwait(false);

            if (resp.StatusCode == HttpStatusCode.NotFound || resp.StatusCode == HttpStatusCode.Forbidden)
                return new(false, "Can't check for updates: the repository is private or rate-limited. Try again later.", null);

            resp.EnsureSuccessStatusCode();
            var json = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);

            var tag = ExtractTagName(json);
            if (string.IsNullOrEmpty(tag))
                return new(false, "Can't check for updates: unexpected response from GitHub.", null);

            var latest = ParseVersion(tag);
            if (latest is null)
                return new(false, $"Latest release is '{tag}' but its version couldn't be read.", null);

            int cmp = Compare(latest, current);
            if (cmp > 0)
            {
                var zip = ExtractZipUrl(json);
                return zip is null
                    ? new(false, $"Update available: {tag} (you have v{current}), but the release has no downloadable installer. Get it from the GitHub Releases page.", null)
                    : new(true, $"Update available: {tag} (you have v{current}).", zip);
            }
            return cmp == 0
                ? new(false, $"You're up to date (v{current}).", null)
                : new(false, $"You're running v{current}, newer than the latest release ({tag}).", null);
        }
        catch (TaskCanceledException)
        {
            return new(false, "The update check timed out. Check your internet connection and try again.", null);
        }
        catch (HttpRequestException ex)
        {
            return new(false, $"Couldn't reach GitHub: {ex.Message}", null);
        }
    }

    /// <summary>
    /// Streams the release .zip to %TEMP%, reporting 0-100 percent progress. Returns the
    /// local file path. Throws on any failure or on cancellation (the caller shows the
    /// friendly message). The token lets app shutdown abort a stalled download.
    /// </summary>
    internal static async Task<string> DownloadZipAsync(string url, IProgress<int> progress, CancellationToken ct)
    {
        using var resp = await DownloadHttp.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        long? total = resp.Content.Headers.ContentLength;

        string dest = Path.Combine(Path.GetTempPath(), "OrionMonitor-Update.zip");
        using (var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
        using (var dst = File.Create(dest))
        {
            var buf = new byte[81_920];
            long done = 0;
            int read;
            while ((read = await src.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, read), ct).ConfigureAwait(false);
                done += read;
                if (total is > 0) progress.Report((int)Math.Min(100, done * 100 / total.Value));
            }
        }
        return dest;
    }

    /// <summary>
    /// Extracts the installer exe from the downloaded zip into a fresh temp folder.
    /// Returns the full path of the setup exe (the zip contains exactly one exe).
    /// </summary>
    internal static string ExtractInstaller(string zipPath)
    {
        string dir = Path.Combine(Path.GetTempPath(), "OrionMonitor-Update");
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        ZipFile.ExtractToDirectory(zipPath, dir);
        return Directory.GetFiles(dir, "*.exe").OrderBy(p => p, StringComparer.OrdinalIgnoreCase).First();
    }

    /// <summary>
    /// Starts the setup exe. The installer force-closes running instances itself
    /// (see OrionMonitor.iss CloseRunningInstances), so the caller can exit right after.
    /// </summary>
    internal static void LaunchInstaller(string setupExe)
        => Process.Start(new ProcessStartInfo(setupExe) { UseShellExecute = true });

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

    /// <summary>Scans the release JSON for the first asset whose browser_download_url ends in .zip.</summary>
    private static string? ExtractZipUrl(string json)
    {
        const string key = "\"browser_download_url\":";
        int i = 0;
        while ((i = json.IndexOf(key, i, StringComparison.Ordinal)) >= 0)
        {
            int q1 = json.IndexOf('"', i + key.Length);
            if (q1 < 0) break;
            int q2 = json.IndexOf('"', q1 + 1);
            if (q2 < 0) break;
            string url = json.Substring(q1 + 1, q2 - q1 - 1);
            if (url.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return url;
            i = q2 + 1;
        }
        return null;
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