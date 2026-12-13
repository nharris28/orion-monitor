using System.IO;
using System.Text.Json;

namespace HwMonitor;

/// <summary>
/// The only thing the app persists is the user's custom card names. It reads once at
/// startup and writes only when the user explicitly renames a card -- nothing here
/// runs on a timer. A `version` field gives future migrations a hook without
/// breaking settings saved by older builds.
/// </summary>
internal static class Settings
{
    internal const int CurrentVersion = 2;

    private sealed class Doc
    {
        public int version = CurrentVersion;
        public Dictionary<string, string> names = new();
        public int ioWindow = 30; // storage read/write graph window length (seconds); one sample per tick
    }

    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Orion Monitor", "settings.json");

    public static void Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var doc = JsonSerializer.Deserialize<Doc>(File.ReadAllText(FilePath));
                if (doc == null) return;
                if (doc.version < CurrentVersion)
                {
                    // Future: migrate older settings shapes to the current one here.
                    // (v1 has no migrations to run -- we simply adopt it.)
                }
                if (doc.names != null) _names = doc.names;
                if (doc.ioWindow >= 5 && doc.ioWindow <= 300) _ioWindow = doc.ioWindow;
            }
        }
        catch { /* corrupt or missing settings should never block startup */ }
    }

    public static string? Get(string key) => _names.TryGetValue(key, out string? v) ? v : null;

    public static void Set(string key, string value)
    {
        if (string.IsNullOrWhiteSpace(value)) _names.Remove(key);
        else _names[key] = value.Trim();
        Save();
    }

    private static void Save()
    {
        try
        {
            var dir = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(
                new Doc { version = CurrentVersion, names = new Dictionary<string, string>(_names), ioWindow = _ioWindow }));
        }
        catch { /* persistence is best-effort */ }
    }

    private static Dictionary<string, string> _names = new();
    private static int _ioWindow = 30;

    public static int GetIoWindow() => _ioWindow;

    /// <summary>Sets the storage graph window in seconds. Skips the disk write when the value
    /// is unchanged so applying a persisted setting at startup never causes a write.</summary>
    public static void SetIoWindow(int seconds)
    {
        int v = Math.Clamp(seconds, 5, 300);
        if (v == _ioWindow) return;
        _ioWindow = v;
        Save();
    }

    /// <summary>
    /// Resets persisted settings to their defaults: clears every custom card name and
    /// returns the storage graph window to 30s. Triggered only by the user's "Restore
    /// Defaults" action, never on a timer, so it causes at most one small write.
    /// </summary>
    public static void ResetToDefaults()
    {
        _names.Clear();
        _ioWindow = 30;
        Save();
    }
}
