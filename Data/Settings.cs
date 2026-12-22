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
        public int ioWindow = 300; // storage read/write graph window length (seconds); one sample per tick
        public int netWindow = 300; // network traffic graph window length (seconds)
        public List<string> cardOrder = new(); // slot index (0..3) -> card id, per the user's arrangement
        public bool startMinimized = false; // begin hidden in the system tray at launch
        public bool headerCollapsed = false; // the header bar (monitor/options tabs) is collapsed to just the chevron strip
        public bool powerLegendHidden = false; // the power card's legend strip is hidden (its chart expands to the bottom)
        public bool netIpHidden = false; // the network card's IP line is masked ("••••") until clicked
        public string tempUnit = "C"; // temperature display unit: "C", "F", or "K"
        public int trayCpuMode = 0; // CPU tray icon display: 0 = glyph, 1 = temperature text, 2 = both
        public int trayGpuMode = 0; // GPU tray icon display: 0 = glyph, 1 = temperature text, 2 = both
        public bool alwaysOnTop = false; // the main window stays above every other window
        public List<string> externalGpus = new(); // real names of GPUs on an external PSU (eGPU): excluded from the Power card's estimated internal total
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
                if (doc.netWindow >= 5 && doc.netWindow <= 300) _netWindow = doc.netWindow;
                if (doc.cardOrder != null && IsValidCardOrder(doc.cardOrder)) _cardOrder = doc.cardOrder.ToArray();
                _startMinimized = doc.startMinimized; // absent in older files -> false (default)
                _headerCollapsed = doc.headerCollapsed; // absent in older files -> false (default)
                _powerLegendHidden = doc.powerLegendHidden; // absent in older files -> false (legend visible by default)
                _netIpHidden = doc.netIpHidden; // absent in older files -> false (IP visible by default)
                _tempUnit = doc.tempUnit is "F" or "K" ? doc.tempUnit : "C"; // absent or hand-edited junk -> Celsius
                _trayModes[0] = doc.trayCpuMode is >= 0 and <= 2 ? doc.trayCpuMode : 0;
                _trayModes[1] = doc.trayGpuMode is >= 0 and <= 2 ? doc.trayGpuMode : 1; // GPU defaults to temp text: the 16px GPU glyph reads poorly (shelved per user request)
                _alwaysOnTop = doc.alwaysOnTop; // absent in older files -> false (off by default)
                if (doc.externalGpus != null) _externalGpus = doc.externalGpus.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).Distinct(StringComparer.Ordinal).ToList();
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
            var json = JsonSerializer.Serialize(
                new Doc { version = CurrentVersion, names = new Dictionary<string, string>(_names), ioWindow = _ioWindow, netWindow = _netWindow, cardOrder = new List<string>(_cardOrder), startMinimized = _startMinimized, headerCollapsed = _headerCollapsed, powerLegendHidden = _powerLegendHidden, netIpHidden = _netIpHidden, tempUnit = _tempUnit, trayCpuMode = _trayModes[0], trayGpuMode = _trayModes[1], alwaysOnTop = _alwaysOnTop, externalGpus = new List<string>(_externalGpus) }, JsonOpts);
            // Atomic write (external review of 1.7.3, fixed in 1.7.5): serialize to a temp
            // file in the same directory, then replace the live file in one move. If the
            // process is killed mid-write, the previous good settings survive instead of
            // being left truncated/corrupt.
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, FilePath, true);
        }
        catch { /* persistence is best-effort */ }
    }

    private static Dictionary<string, string> _names = new();
    private static int _ioWindow = 300;
    private static int _netWindow = 300;
    private static bool _startMinimized;
    private static bool _headerCollapsed;
    private static bool _powerLegendHidden;
    private static bool _netIpHidden;
    private static bool _alwaysOnTop;
    private static string _tempUnit = "C";
    // GPUs the user has marked as being on an external PSU (eGPU enclosures have their own
    // power supply, so their draw is NOT part of this machine's internal wall draw). Keyed by
    // the GPU's real hardware name, consistent with the "gpu::" + real convention used elsewhere.
    private static List<string> _externalGpus = new();

    /// <summary>True when the user has marked this GPU as running on an external PSU.</summary>
    internal static bool IsExternalGpu(string? realName) =>
        !string.IsNullOrEmpty(realName) && _externalGpus.Contains(realName, StringComparer.Ordinal);

    /// <summary>Marks (or unmarks) a GPU as external-PSU. Always writes: the toggle is a
    /// deliberate user action, and the list stays small.</summary>
    internal static void SetExternalGpu(string? realName, bool external)
    {
        if (string.IsNullOrWhiteSpace(realName)) return;
        realName = realName.Trim();
        bool was = _externalGpus.Contains(realName, StringComparer.Ordinal);
        if (external && !was) _externalGpus.Add(realName);
        else if (!external && was) _externalGpus.RemoveAll(n => string.Equals(n, realName, StringComparison.Ordinal));
        else return; // unchanged: skip the write
        Save();
    }
    // Tray icon display modes, index 0 = CPU, 1 = GPU: 0 = glyph, 1 = temperature text, 2 = both.
    private static readonly int[] _trayModes = new int[2];

    // Card arrangement: index = grid slot (0=top-left, 1=bottom-left, 2=top-right, 3=bottom-right),
    // value = card id. Validated on load and on save so a hand-edited settings file can never
    // produce an arrangement that references unknown or missing cards.
    private static readonly string[] DefaultCardOrder = { "cpu", "ram", "gpu", "storage" };
    private static string[] _cardOrder = (string[])DefaultCardOrder.Clone();

    public static int GetIoWindow() => _ioWindow;
    public static int GetNetWindow() => _netWindow;

    /// <summary>Sets the storage graph window in seconds. Skips the disk write when the value
    /// is unchanged so applying a persisted setting at startup never causes a write.</summary>
    public static void SetIoWindow(int seconds)
    {
        int v = Math.Clamp(seconds, 5, 300);
        if (v == _ioWindow) return;
        _ioWindow = v;
        Save();
    }

    /// <summary>Sets the network graph window in seconds. Skips the disk write when the value
    /// is unchanged so applying a persisted setting at startup never causes a write.</summary>
    public static void SetNetWindow(int seconds)
    {
        int v = Math.Clamp(seconds, 5, 300);
        if (v == _netWindow) return;
        _netWindow = v;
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
        var expected = new HashSet<string>(DefaultCardOrder) { "health", "net", "cpucore", "power" }; // add-on card types: valid if present, never in the default arrangement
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
        _netWindow = 300;
        _cardOrder = (string[])DefaultCardOrder.Clone();
        _startMinimized = false;
        _headerCollapsed = false;
        _netIpHidden = false;
        _alwaysOnTop = false;
        _tempUnit = "C";
        _trayModes[0] = 0;
        _trayModes[1] = 1; // GPU defaults to temp text while its glyph tray icon is shelved
        _externalGpus.Clear();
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

    /// <summary>True when the main window should stay above all other windows.</summary>
    public static bool GetAlwaysOnTop() => _alwaysOnTop;

    /// <summary>Persists the always-on-top preference. Skips the disk write when the value
    /// is unchanged, so toggling it repeatedly never spams the disk.</summary>
    public static void SetAlwaysOnTop(bool value)
    {
        if (value == _alwaysOnTop) return;
        _alwaysOnTop = value;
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

    /// <summary>The persisted tray-icon display mode for one component (0 = CPU, 1 = GPU):
    /// 0 = glyph only, 1 = temperature text only, 2 = both.</summary>
    public static int GetTrayMode(int index) => _trayModes[index];

    /// <summary>Persists a tray icon's display mode. Skips the disk write when unchanged.</summary>
    public static void SetTrayMode(int index, int mode)
    {
        mode = Math.Clamp(mode, 0, 2);
        if (_trayModes[index] == mode) return;
        _trayModes[index] = mode;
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

    /// <summary>True when the power card's legend strip should be hidden (its chart expanded).</summary>
    public static bool GetPowerLegendHidden() => _powerLegendHidden;

    /// <summary>Persists the power card legend hidden/shown preference. Skips the disk write
    /// when the value is unchanged, so toggling it repeatedly never spams the disk.</summary>
    public static void SetPowerLegendHidden(bool value)
    {
        if (value == _powerLegendHidden) return;
        _powerLegendHidden = value;
        Save();
    }
}
