using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HwMonitor;

/// <summary>One reading of one device over a whole session.</summary>
internal sealed class SessionSeries
{
    public string metric = "";   // AlertMetric.Id
    public string key = "";      // which device
    public string device = "";   // its name
    public double average, peak; // peak is the lowest value for "or lower" metrics
    public double peakAt;        // seconds into the session
    public double seconds;       // how long the reading was available
    public double limit;         // the alert limit at the end of the session...
    public double pastLimit;     // ...and the seconds spent at or past it
    public List<float> points = new(); // highest value per time slot; NaN = no reading

    internal AlertMetric? Metric => Array.Find(AlertMetric.All, m => m.Id == metric);
}

internal sealed class SessionAlert
{
    public double at;
    public string text = "";
}

/// <summary>A finished (or saved-so-far) session: everything the summary shows. Written to disk as is.</summary>
internal sealed class SessionReport
{
    public string name = "";
    public string hardware = "";
    public DateTime started, ended;  // local time
    public double seconds;           // time actually recorded: sleep and gaps are left out
    public double slotSeconds = 1;   // length of one graph point
    public double energyWh;          // from the estimated total power; 0 = not measured
    public bool recovered;           // the app closed without finishing it
    public List<SessionSeries> series = new();
    public List<SessionAlert> alerts = new();
}

/// <summary>
/// Turns sensor readings into a session. It keeps running totals and a fixed number of graph
/// points rather than every reading, so a session of any length stays small: when the points
/// fill up, neighbours are merged and each then covers twice the time.
/// Fed by the poll thread, started and stopped by the UI, hence the lock.
/// </summary>
internal sealed class SessionRecorder
{
    internal const int MaxPoints = 720;

    private readonly object _gate = new();
    private SessionReport? _now;
    private readonly Dictionary<(string metric, string key), (SessionSeries series, double sum)> _open = new();
    private double _last;

    internal bool Recording { get { lock (_gate) return _now is not null; } }
    internal DateTime Started { get { lock (_gate) return _now?.started ?? default; } }

    internal void Start(DateTime clock)
    {
        lock (_gate)
        {
            _now = new SessionReport { started = clock, ended = clock };
            _open.Clear();
            _last = double.NaN;
        }
    }

    /// <summary>Adds one poll. <paramref name="now"/> is a running clock in seconds. Each
    /// reading stands for the time since the previous poll; after a long gap (sleep, sensors
    /// lost) that time is unknown, so it isn't counted at all.</summary>
    internal void Add(IReadOnlyList<(AlertMetric metric, AlertReading reading, double limit)> readings, double now, DateTime clock, string hardware)
    {
        lock (_gate)
        {
            if (_now is not { } s) return;
            double step = now - _last;
            _last = now;
            s.ended = clock;
            if (hardware.Length > 0) s.hardware = hardware;
            if (!(step > 0) || step > AlertEngine.MaxGapSec) return; // also true for the first poll

            double from = s.seconds;
            s.seconds += step;
            while (s.seconds / s.slotSeconds > MaxPoints) Merge(s);
            foreach (var (metric, r, limit) in readings)
            {
                var id = (metric.Id, r.Key);
                if (!_open.TryGetValue(id, out var open))
                {
                    open.series = new SessionSeries { metric = metric.Id, key = r.Key, device = r.Device, peak = r.Value, peakAt = s.seconds };
                    s.series.Add(open.series);
                }
                var x = open.series;
                open.sum += r.Value * step;
                x.seconds += step;
                x.average = open.sum / x.seconds;
                if (metric.Below ? r.Value < x.peak : r.Value > x.peak) (x.peak, x.peakAt) = (r.Value, s.seconds);
                x.limit = limit;
                if (metric.IsPast(r.Value, limit)) x.pastLimit += step;
                if (metric.Id == AlertMetric.TotalPowerId) s.energyWh += r.Value * step / 3600;

                var value = (float)Math.Round(r.Value, metric.Unit == AlertUnit.Rate ? 3 : 1);
                int first = (int)(from / s.slotSeconds), last = Math.Max(first, (int)Math.Ceiling(s.seconds / s.slotSeconds) - 1);
                while (x.points.Count <= last) x.points.Add(float.NaN);
                for (int i = first; i <= last; i++) x.points[i] = Higher(x.points[i], value);
                _open[id] = open;
            }
        }
    }

    internal void AddAlert(string text)
    {
        lock (_gate) _now?.alerts.Add(new SessionAlert { at = _now.seconds, text = text });
    }

    /// <summary>Ends the session. Null when nothing was measured.</summary>
    internal SessionReport? Stop()
    {
        lock (_gate)
        {
            var done = _now;
            _now = null;
            return done is { series.Count: > 0 } ? done : null;
        }
    }

    /// <summary>The session so far as file text, or null when not recording.</summary>
    internal string? Save()
    {
        lock (_gate) return _now is null ? null : SessionStore.Write(_now);
    }

    private static void Merge(SessionReport s)
    {
        s.slotSeconds *= 2;
        foreach (var x in s.series)
            x.points = x.points.Chunk(2).Select(p => p.Aggregate(Higher)).ToList();
    }

    private static float Higher(float a, float b) => float.IsNaN(a) ? b : float.IsNaN(b) ? a : Math.Max(a, b);
}

/// <summary>Saved sessions: one small file each beside settings.json, newest kept.</summary>
internal static class SessionStore
{
    internal const int Keep = 50;
    internal const double AutosaveSec = 60;

    private static readonly string Folder = Path.Combine(Settings.Folder, "Sessions");
    private static readonly string Unfinished = Path.Combine(Folder, "recording.tmp");
    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true, NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };

    internal static string Write(SessionReport report) => JsonSerializer.Serialize(report, Json);

    /// <summary>Reads a saved session, dropping anything damaged or no longer known. Null if unusable.</summary>
    internal static SessionReport? Read(string text)
    {
        try
        {
            var r = JsonSerializer.Deserialize<SessionReport>(text, Json);
            if (r?.series is null || !(r.slotSeconds > 0) || !(r.seconds > 0)) return null;
            r.series.RemoveAll(s => s?.Metric is null || s.points is null || s.points.Count > SessionRecorder.MaxPoints * 2);
            r.alerts ??= new();
            r.alerts.RemoveAll(a => a?.text is null);
            r.name ??= "";
            r.hardware ??= "";
            return r.series.Count > 0 ? r : null;
        }
        catch (JsonException) { return null; }
    }

    private static string PathOf(SessionReport r) => Path.Combine(Folder, $"{r.started:yyyyMMdd-HHmmss}.json");

    internal static void Save(SessionReport report)
    {
        Directory.CreateDirectory(Folder);
        Settings.WriteWhole(PathOf(report), Write(report));
        File.Delete(Unfinished);
        foreach (var old in Files().Skip(Keep)) File.Delete(old);
    }

    /// <summary>Keeps the session in progress safe, so a crash or power cut loses a minute at most.</summary>
    internal static void Autosave(string text)
    {
        Directory.CreateDirectory(Folder);
        Settings.WriteWhole(Unfinished, text);
    }

    internal static void DropUnfinished() => File.Delete(Unfinished);

    /// <summary>Turns a session that was cut short last time into a normal one.</summary>
    internal static void Recover()
    {
        if (!File.Exists(Unfinished)) return;
        if (Read(File.ReadAllText(Unfinished)) is { } report)
        {
            report.recovered = true;
            Save(report);
        }
        else File.Delete(Unfinished);
    }

    private static IEnumerable<string> Files() =>
        Directory.Exists(Folder) ? Directory.GetFiles(Folder, "*.json").OrderDescending(StringComparer.Ordinal) : Array.Empty<string>();

    /// <summary>The latest sessions, newest first.</summary>
    internal static List<SessionReport> Recent(int count)
    {
        var list = new List<SessionReport>();
        foreach (var file in Files().Take(count))
        {
            try { if (Read(File.ReadAllText(file)) is { } r) list.Add(r); }
            catch (IOException) { /* in use or gone: show the others */ }
        }
        return list;
    }
}
