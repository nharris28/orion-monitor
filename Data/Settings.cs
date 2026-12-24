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

    // Graph window limits and shortcuts (seconds), shared by both graphs, the Settings
    // window and the saved file. The default is also a shortcut, so it always shows as lit.
    internal const int GraphMinSec = 5;
    internal const int GraphMaxSec = 300;
    internal const int GraphDefaultSec = GraphMaxSec;
    internal static readonly int[] GraphPresetsSec = { 30, 60, GraphDefaultSec };

    /// <summary>Every persisted setting with its default value. This is the only list of
    /// defaults: startup, loading and Restore Defaults all begin from a new Doc.</summary>
    internal sealed class Doc
    {
        public int version = CurrentVersion;
        public Dictionary<string, string> names = new();
        public int ioWindow = GraphDefaultSec; // storage read/write graph window length (seconds); one sample per tick
        public int netWindow = GraphDefaultSec; // network traffic graph window length (seconds)
        public List<string> cardOrder = new(); // slot index -> card id, per the user's arrangement; empty = the default set
        public List<string> cardDevices = new(); // chosen device per slot, aligned with cardOrder ("" = automatic)
        public bool startMinimized = false; // begin hidden in the system tray at launch
        public bool headerCollapsed = false; // the header bar (monitor/options tabs) is collapsed to just the chevron strip
        public bool powerLegendHidden = false; // the power card's legend strip is hidden (its chart expands to the bottom)
        public bool cpuClocksDetailed = true; // the CPU cores card shows the P/E clocks beside the headline clock
        public bool netIpHidden = false; // the network card's IP line is masked ("••••") until clicked
        public string tempUnit = "C"; // temperature display unit: "C", "F", or "K"
        public int trayCpuMode = 0; // CPU tray icon display: 0 = glyph, 1 = temperature text, 2 = both
        public int trayGpuMode = 1; // same modes; defaults to temperature text because the 16px GPU glyph reads poorly
        public UpdateSpeed updateSpeed = UpdateSpeed.Automatic; // how often readings refresh
        public bool alwaysOnTop = false; // the main window stays above every other window
        public bool showEgpuButton = false; // the GPU card shows its eGPU toggle (off by default: a specialist feature)
        public List<string> externalGpus = new(); // real names of GPUs on an external PSU (eGPU): excluded from the Power card's estimated internal total
        public Dictionary<string, AlertRule> alerts = new(); // alert id (AlertMetric.All) -> rule; absent = that alert's default, off
        public bool sessionAuto = false; // record a session whenever the app runs, instead of on request
        public bool sessionPdf = false; // save a PDF when a session ends
        public string reportFolder = ""; // where session PDFs go; empty = DefaultReportFolder
        public string? windowBounds = null; // last window position/size, "x,y,w,h" in physical pixels; absent/invalid -> CenterScreen
    }

    /// <summary>Where the app keeps its own files.</summary>
    internal static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Orion Monitor");

    private static readonly string FilePath = Path.Combine(Folder, "settings.json");

    // The live settings. The saved file is simply this object written out.
    private static Doc _doc = new();

    // Doc uses public fields; System.Text.Json ignores fields by default, so options
    // with IncludeFields=true are required in BOTH directions or nothing persists.
    private static readonly JsonSerializerOptions JsonOpts = new() { IncludeFields = true };

    // Test seams for SelfTest only: exercise the app's exact serializer options
    // against hostile inputs without touching the live settings file.
    internal static Doc? ParseDocForTest(string json)
    {
        try { return JsonSerializer.Deserialize<Doc>(json, JsonOpts); }
        catch { return null; }
    }

    internal static string WriteDocForTest(Doc doc) => JsonSerializer.Serialize(doc, JsonOpts);

    public static void Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return;
            var doc = JsonSerializer.Deserialize<Doc>(File.ReadAllText(FilePath), JsonOpts);
            if (doc != null) _doc = Sanitize(doc);
        }
        catch { /* corrupt or missing settings should never block startup */ }
    }

    /// <summary>Replaces anything missing, out of range or hand-edited into nonsense with
    /// its default, so the rest of the app can trust every value.</summary>
    internal static Doc Sanitize(Doc doc)
    {
        var defaults = new Doc();
        doc.version = CurrentVersion; // v1 needed no migration; future shapes migrate here
        doc.names ??= defaults.names;
        if (doc.ioWindow is < GraphMinSec or > GraphMaxSec) doc.ioWindow = defaults.ioWindow;
        if (doc.netWindow is < GraphMinSec or > GraphMaxSec) doc.netWindow = defaults.netWindow;
        if (doc.cardOrder is null || !IsValidCardOrder(doc.cardOrder)) doc.cardOrder = defaults.cardOrder;
        doc.cardDevices ??= defaults.cardDevices;
        if (doc.tempUnit is not ("C" or "F" or "K")) doc.tempUnit = defaults.tempUnit;
        if (!Enum.IsDefined(doc.updateSpeed)) doc.updateSpeed = defaults.updateSpeed;
        if (doc.trayCpuMode is < 0 or > 2) doc.trayCpuMode = defaults.trayCpuMode;
        if (doc.trayGpuMode is < 0 or > 2) doc.trayGpuMode = defaults.trayGpuMode;
        doc.externalGpus = (doc.externalGpus ?? defaults.externalGpus)
            .Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).Distinct(StringComparer.Ordinal).ToList();
        doc.alerts = AlertMetric.All
            .Where(m => doc.alerts?.GetValueOrDefault(m.Id) is not null)
            .ToDictionary(m => m.Id, m => m.Clamp(doc.alerts[m.Id]));
        doc.reportFolder ??= "";
        doc.windowBounds ??= "";
        return doc;
    }

    /// <summary>Puts every setting back to its default, including the Windows startup
    /// entry, which lives in the registry rather than in settings.json.</summary>
    public static void ResetToDefaults()
    {
        _doc = Sanitize(new Doc());
        Save();
        StartupEntry.Apply(false);
    }

    /// <summary>Stores one value and saves, skipping the disk write when nothing changed,
    /// so re-applying a saved setting never touches the disk.</summary>
    private static void Store<T>(ref T field, T value)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Save();
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            WriteWhole(FilePath, JsonSerializer.Serialize(_doc, JsonOpts));
        }
        catch { /* persistence is best-effort */ }
    }

    /// <summary>Atomic write: a temp file in the same folder replaces the live one in a single
    /// move, so a crash mid-write leaves the previous copy intact.</summary>
    internal static void WriteWhole(string path, string text)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, text);
        File.Move(tmp, path, true);
    }

    // ---- custom names ----

    public static string? Get(string key) => _doc.names.TryGetValue(key, out string? v) ? v : null;

    public static void Set(string key, string value)
    {
        if (string.IsNullOrWhiteSpace(value)) _doc.names.Remove(key);
        else _doc.names[key] = value.Trim();
        Save();
    }

    // ---- external-PSU GPUs (keyed by the GPU's real hardware name) ----

    /// <summary>True when the user has marked this GPU as running on an external PSU.</summary>
    internal static bool IsExternalGpu(string? realName) =>
        !string.IsNullOrEmpty(realName) && _doc.externalGpus.Contains(realName, StringComparer.Ordinal);

    /// <summary>Marks (or unmarks) a GPU as external-PSU.</summary>
    internal static void SetExternalGpu(string? realName, bool external)
    {
        if (string.IsNullOrWhiteSpace(realName) || IsExternalGpu(realName) == external) return;
        if (external) _doc.externalGpus.Add(realName);
        else _doc.externalGpus.Remove(realName);
        Save();
    }

    // ---- graph windows ----

    public static int GetIoWindow() => _doc.ioWindow;
    public static int GetNetWindow() => _doc.netWindow;
    public static void SetIoWindow(int seconds) => Store(ref _doc.ioWindow, ClampGraphWindow(seconds));
    public static void SetNetWindow(int seconds) => Store(ref _doc.netWindow, ClampGraphWindow(seconds));
    internal static int ClampGraphWindow(int seconds) => Math.Clamp(seconds, GraphMinSec, GraphMaxSec);

    // ---- alerts ----

    /// <summary>The saved rule for an alert, or its default (off).</summary>
    internal static AlertRule GetAlert(AlertMetric metric) => _doc.alerts.GetValueOrDefault(metric.Id) ?? metric.DefaultRule();

    /// <summary>Saves one rule. The table is replaced, never edited, because the poll thread
    /// may be reading it.</summary>
    internal static void SetAlert(AlertMetric metric, AlertRule rule)
    {
        rule = metric.Clamp(rule);
        if (rule == GetAlert(metric)) return;
        _doc.alerts = new(_doc.alerts) { [metric.Id] = rule };
        Save();
    }

    // ---- session reports ----

    private static readonly string DefaultReportFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Orion Monitor Reports");

    internal static bool GetSessionAuto() => _doc.sessionAuto;
    internal static void SetSessionAuto(bool value) => Store(ref _doc.sessionAuto, value);
    internal static bool GetSessionPdf() => _doc.sessionPdf;
    internal static void SetSessionPdf(bool value) => Store(ref _doc.sessionPdf, value);
    internal static string GetReportFolder() => _doc.reportFolder.Length > 0 ? _doc.reportFolder : DefaultReportFolder;
    internal static void SetReportFolder(string value) => Store(ref _doc.reportFolder, value);

    // ---- card arrangement ----

    private static readonly string[] DefaultCardOrder = { "cpu", "ram", "gpu", "storage" };

    /// <summary>Current card arrangement (a fresh copy the caller may change freely).</summary>
    public static string[] GetCardOrder() =>
        _doc.cardOrder.Count > 0 ? _doc.cardOrder.ToArray() : (string[])DefaultCardOrder.Clone();

    /// <summary>The device remembered for a slot, or null when it should be automatic.</summary>
    public static string? GetCardDevice(int slot) =>
        slot >= 0 && slot < _doc.cardDevices.Count && _doc.cardDevices[slot] is { Length: > 0 } key ? key : null;

    /// <summary>Saves the arrangement and the device each card shows, as one unit so the two
    /// can never fall out of step. Skips the disk write when nothing changed.</summary>
    public static void SetCards(string[] order, List<string> devices)
    {
        if (!IsValidCardOrder(order)) return;
        if (order.SequenceEqual(_doc.cardOrder) && devices.SequenceEqual(_doc.cardDevices)) return;
        _doc.cardOrder = order.ToList();
        _doc.cardDevices = devices;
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

    // ---- tray icons ----

    /// <summary>Tray display for one component (0 = CPU, 1 = GPU): 0 = glyph, 1 = temperature, 2 = both.</summary>
    public static int GetTrayMode(int index) => index == 0 ? _doc.trayCpuMode : _doc.trayGpuMode;
    public static void SetTrayMode(int index, int mode)
    {
        mode = Math.Clamp(mode, 0, 2);
        if (index == 0) Store(ref _doc.trayCpuMode, mode);
        else Store(ref _doc.trayGpuMode, mode);
    }

    // ---- simple preferences ----

    public static string GetTempUnit() => _doc.tempUnit;
    public static void SetTempUnit(string unit)
    {
        if (unit is "C" or "F" or "K") Store(ref _doc.tempUnit, unit);
    }

    /// <summary>Last window placement as "x,y,w,h" in physical pixels, or "" to centre it.
    /// MainForm checks it against the current monitors before using it.</summary>
    public static string GetWindowBounds() => _doc.windowBounds ?? "";
    public static void SetWindowBounds(string? bounds) => Store(ref _doc.windowBounds, (bounds ?? "").Trim());

    /// <summary>Begin hidden in the system tray at launch.</summary>
    public static bool GetStartMinimized() => _doc.startMinimized;
    public static void SetStartMinimized(bool value) => Store(ref _doc.startMinimized, value);

    /// <summary>How often readings refresh.</summary>
    public static UpdateSpeed GetUpdateSpeed() => _doc.updateSpeed;
    public static void SetUpdateSpeed(UpdateSpeed value) => Store(ref _doc.updateSpeed, value);

    /// <summary>Keep the main window above all others.</summary>
    public static bool GetAlwaysOnTop() => _doc.alwaysOnTop;
    public static void SetAlwaysOnTop(bool value) => Store(ref _doc.alwaysOnTop, value);

    /// <summary>Show the eGPU toggle on the GPU card.</summary>
    public static bool GetShowEgpuButton() => _doc.showEgpuButton;
    public static void SetShowEgpuButton(bool value) => Store(ref _doc.showEgpuButton, value);

    /// <summary>Mask the network card's IP address.</summary>
    public static bool GetNetIpHidden() => _doc.netIpHidden;
    public static void SetNetIpHidden(bool value) => Store(ref _doc.netIpHidden, value);

    /// <summary>Collapse the header strip.</summary>
    public static bool GetHeaderCollapsed() => _doc.headerCollapsed;
    public static void SetHeaderCollapsed(bool value) => Store(ref _doc.headerCollapsed, value);

    /// <summary>Hide the Power card's legend so its chart fills the space.</summary>
    public static bool GetPowerLegendHidden() => _doc.powerLegendHidden;
    public static void SetPowerLegendHidden(bool value) => Store(ref _doc.powerLegendHidden, value);

    /// <summary>Show the P/E clocks beside the CPU cores card's headline clock.</summary>
    public static bool GetCpuClocksDetailed() => _doc.cpuClocksDetailed;
    public static void SetCpuClocksDetailed(bool value) => Store(ref _doc.cpuClocksDetailed, value);
}
