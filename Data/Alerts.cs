using LibreHardwareMonitor.Hardware;

namespace HwMonitor;

/// <summary>One saved alert: "if [metric] is [limit] or higher for [seconds], notify me".
/// The limit is kept in the unit's base value (temperatures always in °C).</summary>
internal sealed record AlertRule
{
    public bool on;
    public double limit;
    public int seconds;
}

/// <summary>How a limit is typed and shown. Values are stored in the base unit and only
/// converted at the edge, so changing the temperature unit never changes an alert.</summary>
internal sealed record AlertUnit(double Min, double Max, Func<string> Suffix, Func<double, double> ToShown, Func<double, double> FromShown, Func<double, string> Format)
{
    internal static readonly AlertUnit Temperature = new(20, 120, () => MainForm.TempSuffix, MainForm.ToTempUnit, MainForm.FromTempUnit, MainForm.TempStr);
    internal static readonly AlertUnit Percent = Plain(100, "%", "%");
    internal static readonly AlertUnit Watts = Plain(2000, "W", " W");
    internal static readonly AlertUnit Rate = Plain(20000, "MB/s", "") with { Format = v => RateFmt.Rate(v * 1e6) };

    private static AlertUnit Plain(double max, string suffix, string tail) =>
        new(1, max, () => suffix, v => v, v => v, v => $"{v:0}{tail}");

    internal int Shown(double value) => (int)Math.Round(ToShown(value));
}

/// <summary>One device's current value for a metric, in the metric's base unit.</summary>
internal readonly record struct AlertReading(string Key, string Device, double Value);

/// <summary>Everything an alert may read. Built once per poll, on the poll thread.</summary>
internal readonly record struct AlertSources(IList<IHardware> Hardware, MainForm.Snapshot Snapshot, NetworkSampler Network);

/// <summary>Something an alert can watch. <see cref="All"/> is the only list: the Settings
/// page, the saved file, the poll loop and session reports are all driven by it, so adding a
/// line there adds a complete alert, and a line in every report (InReport: false for values
/// that hardly move). Readers return nothing when a reading isn't available, so an unknown
/// value can never trigger an alert.</summary>
internal sealed record AlertMetric(string Id, string Card, string Name, AlertUnit Unit, double DefaultLimit,
    Func<AlertSources, IEnumerable<AlertReading>> Read, bool Below = false, bool InReport = true)
{
    internal const string TotalPowerId = "power.total";

    internal const int MinSec = 5;
    internal const int MaxSec = 3600;
    internal const int DefaultSec = 60;

    internal static readonly AlertMetric[] All =
    {
        new("cpu.temp",      "CPU",     "temperature", AlertUnit.Temperature, 90,   s => One("CPU", s.Snapshot.CpuTemp)),
        new("cpu.load",      "CPU",     "usage",       AlertUnit.Percent,     95,   s => One("CPU", s.Snapshot.CpuLoad)),
        new("cpu.power",     "CPU",     "power",       AlertUnit.Watts,       200,  s => One("CPU", s.Snapshot.CpuPower)),
        new("ram.load",      "RAM",     "usage",       AlertUnit.Percent,     90,   s => One("RAM", s.Snapshot.RamLoad)),
        new("ram.temp",      "RAM",     "temperature", AlertUnit.Temperature, 70,   s => One("RAM", s.Snapshot.RamTempMax)),
        new("gpu.temp",      "GPU",     "temperature", AlertUnit.Temperature, 85,   s => Gpus(s, g => GpuReading.Of(g).Temp)),
        new("gpu.hot",       "GPU",     "hot spot",    AlertUnit.Temperature, 100,  s => Gpus(s, g => GpuReading.Of(g).HotSpot)),
        new("gpu.load",      "GPU",     "usage",       AlertUnit.Percent,     95,   s => Gpus(s, g => GpuReading.Of(g).Load ?? 0)),
        new("gpu.power",     "GPU",     "power",       AlertUnit.Watts,       350,  s => Gpus(s, GpuSelector.GpuPowerWatts)),
        new("storage.temp",  "Storage", "temperature", AlertUnit.Temperature, 70,   s => Drives(s, d => DriveSelector.ReadTemp(d))),
        new("storage.read",  "Storage", "read speed",  AlertUnit.Rate,        1000, s => Drives(s, d => Megabytes(DriveSelector.ReadRates(d)?.read))),
        new("storage.write", "Storage", "write speed", AlertUnit.Rate,        1000, s => Drives(s, d => Megabytes(DriveSelector.ReadRates(d)?.write))),
        new("storage.used",  "Storage", "space used",  AlertUnit.Percent,     90,   s => Drives(s, d => DriveSelector.UsedFraction(d) * 100), InReport: false),
        new("net.down",      "Network", "download",    AlertUnit.Rate,        50,   s => Net(s, s.Network.Download)),
        new("net.up",        "Network", "upload",      AlertUnit.Rate,        20,   s => Net(s, s.Network.Upload)),
        new(TotalPowerId,    "Power",   "estimated total", AlertUnit.Watts,   600,  s => One("PC", PowerCard.EstimatedTotal(s.Snapshot.CpuPower, InternalGpuWatts(s)))),
        new("health.life",   "Drive Health", "health left", AlertUnit.Percent, 10,  s => Drives(s, d => DriveSelector.ReadHealth(d)), Below: true, InReport: false),
    };

    internal bool NeedsNetwork => Card == "Network";
    internal string Comparison => Below ? "or lower" : "or higher";
    internal string FullName => $"{Card} {Name}";
    internal AlertRule DefaultRule() => new() { limit = DefaultLimit, seconds = DefaultSec };

    /// <summary>Brings a saved or typed rule inside the allowed range.</summary>
    internal AlertRule Clamp(AlertRule r) => r with
    {
        limit = double.IsFinite(r.limit) ? Math.Clamp(r.limit, Unit.Min, Unit.Max) : DefaultLimit,
        seconds = Math.Clamp(r.seconds, MinSec, MaxSec)
    };

    internal bool IsPast(double value, double limit) => Below ? value <= limit : value >= limit;

    /// <summary>The notification line, e.g. "GPU temperature: RTX 5070 has been at 85° or higher for 60 s (now 88°)".</summary>
    internal string Describe(AlertReading r, AlertRule rule) =>
        $"{FullName}: {(r.Device == Card ? "" : r.Device + " has been ")}{Unit.Format(rule.limit)} {Comparison} for {rule.seconds} s (now {Unit.Format(r.Value)})";

    // ---- readers ----

    // The sensor engine reports 0 for "no reading", so 0 is never passed on as a value.
    private static IEnumerable<AlertReading> One(string device, double value)
    {
        if (value > 0) yield return new(device, device, value);
    }

    private static IEnumerable<AlertReading> Net(AlertSources s, double bytesPerSec) =>
        s.Network is { HasRates: true, Selected: { } adapter }
            ? new[] { new AlertReading(adapter.Id, adapter.Name, Megabytes(bytesPerSec)!.Value) }
            : Array.Empty<AlertReading>();

    private static IEnumerable<AlertReading> Gpus(AlertSources s, Func<IHardware, double> read) =>
        PerDevice(s.Hardware.Where(GpuSelector.IsGpu), "gpu", MainForm.CleanChipName, g => read(g) is > 0 and var v ? v : null);

    private static IEnumerable<AlertReading> Drives(AlertSources s, Func<IHardware, double?> read) =>
        PerDevice(s.Hardware.Where(h => h.HardwareType == HardwareType.Storage), "storage", DriveSelector.CleanName, read);

    /// <summary>Every device of a kind, so an alert covers them all whichever one a card shows.</summary>
    private static IEnumerable<AlertReading> PerDevice(IEnumerable<IHardware> devices, string card, Func<string, string> clean, Func<IHardware, double?> read)
    {
        foreach (var d in devices)
            if (read(d) is double v)
                yield return new(DeviceList.Key(d.Name, d.Identifier), DeviceList.Label(card, d.Name, clean), v);
    }

    private static double InternalGpuWatts(AlertSources s) =>
        s.Hardware.Where(h => GpuSelector.IsGpu(h) && !Settings.IsExternalGpu(h.Name)).Sum(GpuSelector.GpuPowerWatts);

    private static double? Megabytes(double? bytesPerSec) => bytesPerSec / 1e6;
}

/// <summary>
/// Decides when an alert fires. A reading must stay past its limit for the whole time set,
/// then it notifies once. It re-arms only after the reading has clearly recovered, and never
/// repeats within <see cref="QuietSec"/>, so a value hovering at its limit can't nag.
/// Pure logic (the caller supplies the clock); used by the poll thread only.
/// </summary>
internal sealed class AlertEngine
{
    internal const double QuietSec = 300;      // least time between two notifications for the same device and alert
    internal const double MaxGapSec = 10;      // readings further apart than this (sleep, lost sensor) restart the count
    internal const double RecoverMargin = 0.05; // how far back past the limit counts as recovered (share of the limit)

    private sealed class State
    {
        public AlertRule Rule = null!;
        public double LastSeen, Since, FiredAt = double.NegativeInfinity;
        public bool Counting, Fired;
    }

    private readonly Dictionary<string, Dictionary<string, State>> _states = new();

    /// <summary>Drops everything known about an alert (it was turned off).</summary>
    internal void Forget(AlertMetric metric) => _states.Remove(metric.Id);

    /// <summary>Feeds one reading in; true when the user should be notified now.</summary>
    internal bool Observe(AlertMetric metric, AlertRule rule, string device, double value, double now)
    {
        if (!_states.TryGetValue(metric.Id, out var devices)) _states[metric.Id] = devices = new();
        if (!devices.TryGetValue(device, out var st) || st.Rule != rule)
            devices[device] = st = new State { Rule = rule, LastSeen = now };

        if (now - st.LastSeen > MaxGapSec) st.Counting = false;
        st.LastSeen = now;

        if (!metric.IsPast(value, rule.limit))
        {
            st.Counting = false;
            double recovered = rule.limit * (metric.Below ? 1 + RecoverMargin : 1 - RecoverMargin);
            if (!metric.IsPast(value, recovered)) st.Fired = false;
            return false;
        }

        if (!st.Counting) { st.Counting = true; st.Since = now; }
        if (st.Fired || now - st.Since < rule.seconds || now - st.FiredAt < QuietSec) return false;
        st.Fired = true;
        st.FiredAt = now;
        return true;
    }
}
