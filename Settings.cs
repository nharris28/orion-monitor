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
                new Doc { version = CurrentVersion, names = new Dictionary<string, string>(_names), ioWindow = _ioWindow, cardOrder = new List<string>(_cardOrder) }, JsonOpts));
        }
        catch { /* persistence is best-effort */ }
    }

    private static Dictionary<string, string> _names = new();
    private static int _ioWindow = 30;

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
        var expected = new HashSet<string>(DefaultCardOrder) { "health" }; // "health" is an add-on card type: valid if present, never in the default arrangement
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
        _ioWindow = 30;
        _cardOrder = (string[])DefaultCardOrder.Clone();
        Save();
    }
}
