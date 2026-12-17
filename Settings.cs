using System.IO;
using System.Text.Json;

namespace HwMonitor;

/// <summary>
/// What the app persists: custom card names, the card arrangement (move-mode order),
/// and the storage-graph window length. It reads once at startup and writes only on
/// explicit user actions -- nothing here runs on a timer. A `version` field gives
/// future migrations a hook without breaking settings saved by older builds.
/// </summary>
internal static class Settings
{
    internal const int CurrentVersion = 2;

    private sealed class Doc
    {
        public int version = CurrentVersion;
        public Dictionary<string, string> names = new();
        public int ioWindow = 30; // storage read/write graph window length (seconds); one sample per tick
        public List<string> cardOrder = new(); // slot index (0..3) -> card id, per the user's arrangement
        public bool startMinimized = false; // begin hidden in the system tray at launch
        public bool headerCollapsed = false; // the header bar (monitor/options tabs) is collapsed to just the chevron strip
        public bool netIpHidden = false; // the network card's IP line is masked ("••••") until clicked
        public string tempUnit = "C"; // temperature display unit: "C", "F", or "K"
    }

    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Orion Monitor", "settings.json");

    // Doc uses public fields; System.Text.Json ignores fields by default, so options
    // with IncludeFields=true are required in BOTH directions or nothing persists.
    private static readonly JsonSerializerOptions JsonOpts = new() { IncludeFields = true };

    public static void Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var doc = JsonSerializer.Deserialize<Doc>(File.ReadAllText(FilePath), JsonOpts);
                if (doc == null) return;
                if (doc.version < CurrentVersion)
                {
                    // Future: migrate older settings shapes to the current one here.
                    // (v1 has no migrations to run -- we simply adopt it.)
                }
                if (doc.names != null) _names = doc.names;
                if (doc.ioWindow >= 5 && doc.ioWindow <= 300) _ioWindow = doc.ioWindow;
                if (doc.cardOrder != null && IsValidCardOrder(doc.cardOrder)) _cardOrder = doc.cardOrder.ToArray();
                _startMinimized = doc.startMinimized; // absent in older files -> false (default)
                _headerCollapsed = doc.headerCollapsed; // absent in older files -> false (default)
                _netIpHidden = doc.netIpHidden; // absent in older files -> false (IP visible by default)
                _tempUnit = doc.tempUnit is "F" or "K" ? doc.tempUnit : "C"; // absent or hand-edited junk -> Celsius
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
                new Doc { version = CurrentVersion, names = new Dictionary<string, string>(_names), ioWindow = _ioWindow, cardOrder = new List<string>(_cardOrder), startMinimized = _startMinimized, headerCollapsed = _headerCollapsed, netIpHidden = _netIpHidden, tempUnit = _tempUnit }, JsonOpts));
        }
        catch { /* persistence is best-effort */ }
    }

    private static Dictionary<string, string> _names = new();
    private static int _ioWindow = 300;
    private static bool _startMinimized;
    private static bool _headerCollapsed;
    private static bool _netIpHidden;
    private static string _tempUnit = "C";

    // Card arrangement: index = grid slot (0=top-left, 1=bottom-left, 2=top-right, 3=bottom-right),
    // value = card id. Validated on load and on save so a hand-edited settings file can never
    // produce an arrangement that references unknown or missing cards.
    private static readonly string[] DefaultCardOrder = { "cpu", "ram", "gpu", "storage" };
    private static string[] _cardOrder = (string[])DefaultCardOrder.Clone();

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

    /// <summary>Current card arrangement (a fresh copy the caller may mutate freely).</summary>
    public static string[] GetCardOrder() => (string[])_cardOrder.Clone();

    /// <summary>Saves a new card arrangement. Validates every id is a known card id
    /// (duplicates are allowed on purpose — the user can add several cards of the same
    /// type, e.g. two storage cards on different drives) and skips the disk write when
    /// the value is unchanged, so re-applying the same order never touches the disk.</summary>
    public static void SetCardOrder(string[] order)
    {
        if (!IsValidCardOrder(order)) return;
        if (order.Length == _cardOrder.Length && order.SequenceEqual(_cardOrder)) return;
        _cardOrder = (string[])order.Clone();
        Save();
    }

    /// <summary>True when <paramref name="order"/> is a valid card arrangement: every id is a
    /// known card id and at least one card remains (users can remove cards with the in-card
    /// X button while move mode is on). Duplicates are allowed on purpose: the user can add
    /// several cards of the same type, e.g. two storage cards pointing at different drives.</summary>
    private static bool IsValidCardOrder(IEnumerable<string> order)
    {
        var expected = new HashSet<string>(DefaultCardOrder) { "health", "net" }; // "health"/"net" are add-on card types: valid if present, never in the default arrangement
        var count = 0;
        foreach (var id in order)
        {
            if (!expected.Contains(id)) return false;
            count++;
        }
        return count >= 1;
    }

    /// <summary>
    /// Resets persisted settings to their defaults: clears every custom card name,
    /// returns the storage graph window to 30s, and restores the default card
    /// arrangement. Triggered only by the user's "Restore Defaults" action, never on
    /// a timer, so it causes at most one small write.
    /// </summary>
    public static void ResetToDefaults()
    {
        _names.Clear();
        _ioWindow = 300;
        _cardOrder = (string[])DefaultCardOrder.Clone();
        _startMinimized = false;
        _headerCollapsed = false;
        _netIpHidden = false;
        _tempUnit = "C";
        Save();
        // "Run at startup" lives in the Windows registry, not in settings.json --
        // a reset must remove that entry too so the app stops launching at logon.
        StartupEntry.Apply(false);
    }

    /// <summary>True when the app should begin hidden in the system tray at launch.</summary>
    public static bool GetStartMinimized() => _startMinimized;

    /// <summary>Persists the start-minimized-to-tray preference. Skips the disk write
    /// when the value is unchanged, so applying it at startup never touches the disk.</summary>
    public static void SetStartMinimized(bool value)
    {
        if (value == _startMinimized) return;
        _startMinimized = value;
        Save();
    }

    /// <summary>True when the network card's IP line should be masked ("••••").</summary>
    public static bool GetNetIpHidden() => _netIpHidden;

    /// <summary>Persists the IP-hidden preference. Skips the disk write when the value is
    /// unchanged, so toggling it repeatedly never spams the disk.</summary>
    public static void SetNetIpHidden(bool value)
    {
        if (value == _netIpHidden) return;
        _netIpHidden = value;
        Save();
    }

    /// <summary>The persisted temperature display unit: "C", "F", or "K".</summary>
    public static string GetTempUnit() => _tempUnit;

    /// <summary>Persists the temperature display unit. Skips the disk write when the
    /// value is unchanged so applying a persisted setting at startup never causes a write.</summary>
    public static void SetTempUnit(string unit)
    {
        if (unit is not ("C" or "F" or "K")) return;
        if (unit == _tempUnit) return;
        _tempUnit = unit;
        Save();
    }

    /// <summary>True when the header bar (monitor/options tabs) should boot collapsed.</summary>
    public static bool GetHeaderCollapsed() => _headerCollapsed;

    /// <summary>Persists the header collapsed/expanded preference. Skips the disk write
    /// when the value is unchanged, so toggling it repeatedly never spams the disk.</summary>
    public static void SetHeaderCollapsed(bool value)
    {
        if (value == _headerCollapsed) return;
        _headerCollapsed = value;
        Save();
    }
}
