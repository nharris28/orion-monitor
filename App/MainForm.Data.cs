using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using LibreHardwareMonitor.Hardware;

namespace HwMonitor;

public sealed partial class MainForm
{

    public enum TempUnit { C, F, K }
    private static TempUnit _tempUnit = TempUnit.C;

    // Converts a Celsius reading to the active unit. Display-only; sensors are always read in °C.
    internal static string TempStr(double celsius)
    {
        string suf = _tempUnit == TempUnit.K ? " K" : "°";
        return $"{(int)Math.Round(ToTempUnit(celsius))}{suf}";
    }

    internal static double ToTempUnit(double celsius) => _tempUnit switch
    {
        TempUnit.F => celsius * 9.0 / 5.0 + 32.0,
        TempUnit.K => celsius + 273.15,
        _ => celsius
    };

    internal static double FromTempUnit(double shown) => _tempUnit switch
    {
        TempUnit.F => (shown - 32.0) * 5.0 / 9.0,
        TempUnit.K => shown - 273.15,
        _ => shown
    };

    /// <summary>The unit spelled out ("°C", "°F", "K"), for places where a bare "°" is ambiguous.</summary>
    internal static string TempSuffix => _tempUnit == TempUnit.K ? "K" : "°" + _tempUnit;

    /// <summary>The widest reading the current unit normally shows. Layout reserves this
    /// width, so nothing beside a temperature moves as its digits change.</summary>
    internal static string WidestTemp => TempStr(100);

    // Bar length (0..1) across a device's temperature headroom; 0 when there's no reading.
    internal static double TempBarValue(double celsius, double maxTemp)
        => (celsius > 0 && maxTemp > 0) ? Math.Clamp(celsius / maxTemp, 0d, 1d) : 0d;



    private readonly System.Windows.Forms.Timer _timer = new() { Interval = Pace.FullSec * 1000 };
    private readonly System.Windows.Forms.Timer _animTimer = new() { Interval = Motion.FrameMs };
    private readonly System.Diagnostics.Stopwatch _animClock = new();
    private Computer? _computer;
    private volatile bool _busy;

    // Sensor-engine lifecycle (Audit Protocol rule 4, implemented 2026-12-21): _shuttingDown
    // is set at the top of OnFormClosing so every background path (Start guards, the self-heal
    // retry, gather callbacks) stops touching hardware instead of racing the close. _pollTask
    // tracks the in-flight gather so the native handle set is closed only AFTER it completes,
    // never concurrently with it.
    private volatile bool _shuttingDown;
    private Task? _pollTask;

    // Audit #2 (UI-thread I/O): cards whose per-tick OS queries (SMART ioctls, adapter
    // enumeration, DriveInfo volume scans) now run on the poll thread implement IFetchable.
    // Rebuilt on the UI thread during Apply() — enumerating the control tree is UI-affine.
    private readonly List<IFetchable> _fetchTargets = new();
    private readonly object _fetchGate = new();

    // Render-harness only: when true the live sensor poll is disabled so a deterministic
    // demo snapshot can be captured. Never set in the normal running app.
    private bool _pollSuspended;
    internal void SuspendPolling() { _pollSuspended = true; _timer.Stop(); }

    // Consecutive gather failures since the last success. After 3 in a row the hardware
    // handle set is reopened (driver update / undock can leave it dead) so refresh resumes
    // automatically instead of silently stopping.
    private int _consecutiveFailures;

    // False while the window is in the tray or minimised: cards nobody can see aren't redrawn.
    private volatile bool _cardsShown;
    private readonly SampleClock _sampleClock = new();

    private Snapshot _lastSnap;
    private bool _hasSnap;

    // RAM temperature: history used to prefer a live/fluctuating reading over a single
    // dead sensor that reports one constant value (the "stuck at 85" symptom).
    private readonly Dictionary<string, double> _ramHist = new();
    private readonly Dictionary<string, int> _ramChangedTick = new();
    private readonly HashSet<string> _ramActiveKeys = new();
    private int _ramTickCount;

    // ---------------- sensor engine ----------------

    // Serializes sensor-engine (re)opens. Start() is only ever invoked from
    // thread-pool threads (OnShown's Task.Run, the self-heal retry, and
    // HandleGatherFailure), so locking here can never deadlock against the
    // UI-thread Invoke inside it. Without the gate, two concurrent openers
    // could both assign _computer, orphaning one Computer's native handles.
    private readonly object _startGate = new();

    private void Start()
    {
        lock (_startGate)
        {
        if (IsDisposed || _shuttingDown || _computer != null) return; // guard polarity (Audit Protocol II rule 8): this returns early when the form is dead, shutdown has begun, or the engine is already open. The previous '!IsDisposed && ...' form was the exact inverse and leaked native handles on the dispose path.
        var computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMemoryEnabled = true,
            IsStorageEnabled = true,
            IsMotherboardEnabled = true
        };

        Exception? openError = null;
        try { computer.Open(); }
        catch (Exception ex) { openError = ex; }

        if (openError != null)
        {
            ErrLog("engine-open", openError); // visible in %TEMP%\orion_err.txt - e.g. mismatched runtime assemblies in the deploy folder
            try { computer.Close(); } catch { } // release any partially-opened native handles rather than relying on GC
            Interlocked.Exchange(ref _consecutiveFailures, 0); // re-arm: allow the next failure cycle to retry
            try { if (!IsDisposed) Invoke(() => SetStatus(StatusNoSensors)); } catch { /* form is closing */ }
            // Self-heal a transient launch failure (WMI/driver hiccup, sensor service not ready yet)
            // instead of staying stuck in that state forever: retry from the background.
            _ = Task.Run(async () =>
            {
                await Task.Delay(3000).ConfigureAwait(false);
                if (IsDisposed || _computer != null) return; // app closed, or a retry already succeeded
                try { Start(); } catch { /* ignore */ }
            });
            return;
        }

        Interlocked.Exchange(ref _consecutiveFailures, 0);
        _computer = computer;
        // Guard: Start() can be re-invoked from a background retry task at the exact
        // moment the form is closing; Invoke would then throw ObjectDisposedException
        // on the thread pool. Same treatment the failure path above already uses.
        try
        {
            Invoke(() =>
            {
                SetFooter();
                foreach (var d in FindCardPanels<DriveSelector>("storage")) d.Populate(computer.Hardware);
                foreach (var g in FindCardPanels<GpuSelector>("gpu")) g.Populate(computer.Hardware);
                foreach (var pw in FindCardPanels<PowerCard>("power")) pw.Populate(computer.Hardware);
                RebuildFetchTargets(); // so the very first tick already fetches for live cards (no dash flash)
                OnTick(this, EventArgs.Empty);
                if (!_pollSuspended) _timer.Start();
                SessionsAtStartup();
            });
        }
        catch { /* form is closing */ }
        } // _startGate
    }

    private void SetFooter()
    {
        var hw = _computer!.Hardware;
        string cpu = CleanChipName(hw.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu)?.Name);
        string gpu = CleanChipName(hw.FirstOrDefault(GpuSelector.IsGpu)?.Name);
        string ram = RamName();
        foreach (var ce in FindCards("cpu"))
            if (ce.Title != null) ce.Title.Text = Settings.Get("cpu") is { Length: > 0 } cpuR ? cpuR : cpu;
        foreach (var cc in FindCardPanels<CpuCoreCard>("cpucore"))
        {
            // The card composes its own title (hardware name + core count) in UpdateCores;
            // a saved user rename replaces the whole title and disables auto-composition.
            string? ccSaved = Settings.Get("cpucore");
            cc.BaseTitle = cpu;
            cc.UserRenamed = ccSaved is { Length: > 0 };
            if (cc.UserRenamed) cc.TitleLabel.Text = ccSaved!;
        }
        foreach (var re in FindCards("ram"))
            if (re.Title != null) re.Title.Text = Settings.Get("ram") is { Length: > 0 } ramR ? ramR : ram;
        foreach (var pw in FindCardPanels<PowerCard>("power"))
            if (Settings.Get("power") is { Length: > 0 } pwR) pw.TitleLabel.Text = pwR;
        SetFooterSummary(cpu, gpu, hw.Count(h => h.HardwareType == HardwareType.Storage));
    }

    internal static string CleanChipName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        string n = raw.Replace("(R)", "").Replace("(TM)", "").Replace("(tm)", "");
        int idx = n.IndexOf("CPU @", StringComparison.OrdinalIgnoreCase);
        if (idx > 0) n = n.Substring(0, idx);
        return n.Trim();
    }

    private string RamName()
    {
        try
        {
            var devs = _computer?.SMBios?.MemoryDevices;
            if (devs is null) return "ram";
            long bytes = 0;
            string type = "", mfr = "";
            foreach (var d in devs)
            {
                bytes += d.Size;
                if (type.Length == 0 && d.Type != MemoryType.Unknown) type = d.Type.ToString();
                if (mfr.Length == 0 && !string.IsNullOrWhiteSpace(d.ManufacturerName)
                    && !d.ManufacturerName.Contains("Unknown", StringComparison.OrdinalIgnoreCase)) mfr = d.ManufacturerName;
            }
            long gb = bytes / (1024L * 1024L * 1024L);
            string name = (mfr.Length > 0 ? mfr + " " : "") + type;
            if (name.Length == 0) name = "ram";
            if (gb > 0) name += $" \u00b7 {gb} GB";
            return name;
        }
        catch { return "ram"; }
    }

    /// <summary>Sets how often the sensors are read, from the setting and the power source.
    /// Checked on every tick, so plugging in or unplugging takes effect by itself.</summary>
    private void ApplyPace()
    {
        int ms = Pace.Seconds(Settings.GetUpdateSpeed(), Pace.OnBattery) * 1000;
        if (_timer.Interval != ms) _timer.Interval = ms;
    }

    /// <summary>Catches the cards up as soon as the window can be seen again.</summary>
    private void UpdateCardsShown()
    {
        bool shown = Visible && WindowState != FormWindowState.Minimized;
        if (shown == _cardsShown) return;
        _cardsShown = shown;
        if (shown && _hasSnap) Apply(_lastSnap);
    }

    private void OnTick(object? sender, EventArgs e)
    {
        ApplyPace();
        if (_busy || _computer is null || _shuttingDown) return;
        _busy = true;
        var computer = _computer;
        _pollTask = Task.Run(() =>
        {
            bool ok = true;
            Snapshot snap = default;
            List<string> alerts = new();
            try
            {
                // Refresh only the hardware we actually display. The Computer object is
                // already scoped to CPU/GPU/Memory/Storage, but keep the filter explicit so a
                // stray extra type never triggers a costly native/WMI update on every tick.
                foreach (var h in computer.Hardware)
                {
                    if (GpuSelector.IsGpu(h) || h.HardwareType is HardwareType.Cpu
                        or HardwareType.Memory
                        or HardwareType.Storage
                        or HardwareType.Motherboard)
                    {
                        try
                        {
                            if (h.HardwareType == HardwareType.Storage) DriveReads.Update(h);
                            else h.Update();
                        }
                        catch { }
                    }
                }
                snap = Gather(computer);

                // Audit #2 (UI-thread I/O): run every card's pure data-acquisition phase
                // here, on this background thread. The UI callback below only paints values
                // that Fetch() already gathered.
                if (ok) FetchCards();
                alerts = CheckMetrics(computer, snap);
            }
            catch (Exception ex)
            {
                ok = false;
                ErrLog("gather", ex); // silent-swallow diagnostics: see %TEMP%\orion_err.txt
                HandleGatherFailure();
            }

            if (ok) Interlocked.Exchange(ref _consecutiveFailures, 0);

            // If the window is being torn down, don't marshal a callback onto a disposed form;
            // that would raise an unobserved exception on the thread pool.
            if (IsDisposed || !IsHandleCreated)
            {
                _busy = false;
                return;
            }
            try
            {
                Invoke(() =>
                {
                    // Apply and status are guarded independently so one failure can't freeze the
                    // refresh, and _busy is ALWAYS reset -- otherwise a single throw would make
                    // every later tick early-return and the readouts would appear stuck.
                    try
                    {
                        if (ok)
                        {
                            Apply(snap);
                            if (_recordLog) WriteSensorLine(snap);
                        }
                    }
                    catch (Exception ex) { ErrLog("apply", ex); }
                    try { SetStatus(ok ? null : StatusUpdateFailed); } catch { }
                    if (alerts.Count > 0) Notify(alerts.Count == 1 ? "Orion Monitor alert" : $"{alerts.Count} Orion Monitor alerts", string.Join("\n", alerts));
                    _busy = false;
                });
            }
            catch
            {
                _busy = false; // form vanished mid-update; don't wedge the next tick
            }
        });
    }

    // Stale hardware recovery: a driver update or a dock/undock event can leave the
    // opened handle set unusable. After 3 consecutive failed gathers, close and
    // re-open the Computer object in the background so the next tick reads fresh handles.
    private void HandleGatherFailure()
    {
        if (Interlocked.Increment(ref _consecutiveFailures) < 3) return;
        try { _computer?.Close(); } catch { }
        _computer = null;
        Interlocked.Exchange(ref _consecutiveFailures, 0);
        Task.Run(Start);
    }

    // Audit #2: the background half of the card refresh. Snapshots the target list under
    // the gate (the UI thread may rebuild it when cards are added/removed) and runs each
    // card's pure-acquisition Fetch(). A throwing card is logged and skipped — it must not
    // take down the gather.
    private void FetchCards()
    {
        IFetchable[] targets;
        lock (_fetchGate) targets = _fetchTargets.ToArray();
        foreach (var t in targets)
        {
            if (!_cardsShown && !t.HasHistory) continue;
            try { t.Fetch(); }
            catch (Exception ex) { ErrLog("fetch", ex); }
        }
    }

    // UI-thread only: rebuild the fetch-target list. Called after Apply() and after the
    // startup Populate pass so the target set tracks card add/remove (1-tick staleness is
    // harmless — the first tick after a change simply paints the previous fetch).
    private void RebuildFetchTargets()
    {
        lock (_fetchGate)
        {
            _fetchTargets.Clear();
            foreach (var n in FindCardPanels<NetworkCard>("net")) _fetchTargets.Add(n);
            foreach (var hc in FindCardPanels<HealthCard>("health")) _fetchTargets.Add(hc);
            foreach (var d in FindCardPanels<DriveSelector>("storage")) _fetchTargets.Add(d);
        }
    }

    // ---- status line (footer) ----
    // Normally the footer names the hardware. When readings stop, it says so in plain words
    // instead of leaving the user with unexplained dashes.
    private const string StatusStarting = "Reading your sensors…";
    private const string StatusNoSensors = "Can't read your sensors. Retrying… If this continues, restart your PC.";
    private const string StatusUpdateFailed = "Sensor readings paused. Retrying…";
    private string _footerSummary = StatusStarting;
    private string? _problem;

    /// <summary>Shows a problem in the footer, or returns to the hardware summary (null).</summary>
    private void SetStatus(string? problem)
    {
        if (problem == _problem) return; // every healthy tick lands here
        _problem = problem;
        RenderFooter();
    }

    private void SetFooterSummary(string cpu, string gpu, int drives)
    {
        _footerSummary = $"cpu {cpu}   ·   gpu {gpu}   ·   {drives} drive{(drives == 1 ? "" : "s")}".ToLowerInvariant();
        RenderFooter();
    }

    private void RenderFooter()
    {
        _footerLeft.Text = _problem ?? _footerSummary;
        _footerLeft.ForeColor = _problem is null ? Lo : Theme.Danger;
    }

    public struct Snapshot
    {
        public double CpuTemp, CpuCoreMax, CpuCoreAvg, CpuVolt, CpuPower, CpuLoad;
        public bool CpuPerChiplet; // max and average are per chiplet: this CPU has no per-core temperatures
        public double RamTempMax, RamLoad;
        // Used/total physical GB from the OS (GlobalMemoryStatusEx) — generation-agnostic,
        // identical source on DDR4 and DDR5 systems.
        public double RamUsedGb, RamTotalGb;
        // Per-slot population map from the firmware's SMBIOS Type 17 table (static
        // firmware data; null when the table is unavailable). SizeMB: 0 = vacant,
        // 0xFFFF = unknown, otherwise the stick's capacity in MB.
        internal RamDimm[]? RamDimms;
        // Per-core data for the CPU Core & Clock card. CoreLoads points at a form-owned
        // reusable buffer — only the first CoreCount entries are valid, and the buffer is
        // never resized or refilled until the next tick (the _busy guard serialises ticks).
        public float[]? CoreLoads;
        public int CoreCount;
        public bool CoresHybrid;
        public int CoreHybridP, CoreHybridE;
        public double ClockMaxMHz, ClockPavgMHz, ClockEavgMHz, ClockAvgMHz; // MHz at the source; display divides by 1000
        public int ClockCount;
        public bool ClocksHybrid;
    }

    // ---- Per-core sample buffers (fixed capacity, grow-once, no per-tick allocation) ----
    private float[] _coreLoads = new float[64];
    private int[] _coreKeys = new int[64];
    private int _coreCount;
    private float[] _coreClocksMHz = new float[64];
    private int[] _clockKeys = new int[64];
    private int _clockCount;

    /// <summary>Parses the per-core index out of a sensor name like "Core #0",
    /// "Thread #12" or "Core 3" (case-insensitive). Returns -1 when the name carries
    /// no per-core index, so callers can tell per-core samples from aggregate ones.</summary>
    internal static int ParseCoreIndex(string name)
    {
        int i = name.IndexOf("core", StringComparison.OrdinalIgnoreCase);
        int kwLen = 4;
        if (i < 0)
        {
            i = name.IndexOf("thread", StringComparison.OrdinalIgnoreCase);
            kwLen = 6;
        }
        if (i < 0) return -1;
        int j = i + kwLen;
        while (j < name.Length && (name[j] == '#' || name[j] == ' ')) j++;
        if (j >= name.Length || !char.IsDigit(name[j])) return -1;
        int k = j;
        while (k < name.Length && char.IsDigit(name[k])) k++;
        return int.Parse(name.AsSpan(j, k - j));
    }

    /// <summary>Added to an E-core's number so "E-Core #1" and "P-Core #1" stay separate
    /// cores, with every P-core sorting ahead of every E-core.</summary>
    private const int ECoreKeyOffset = 1000;

    /// <summary>Unique, sortable key for one core, or -1 for an aggregate sensor. Hybrid
    /// Intel clocks number their P- and E-cores separately, so the number alone is not
    /// enough to identify a core.</summary>
    internal static int CoreKey(string name)
    {
        int index = ParseCoreIndex(name);
        return index >= 0 && IsECoreName(name) ? index + ECoreKeyOffset : index;
    }

    private static bool IsECoreName(string name) => name.Contains("E-Core", StringComparison.OrdinalIgnoreCase);

    /// <summary>P-core count stated by the sensor names themselves, from keys in ascending
    /// order. 0 when the driver doesn't label its E-cores.</summary>
    internal static int NamedPCores(int[] keys, int count)
    {
        int p = 0;
        while (p < count && keys[p] < ECoreKeyOffset) p++;
        return p < count ? p : 0;
    }

    /// <summary>Average clock of the first <paramref name="pCount"/> cores (P) and of the
    /// rest (E), from per-core clocks in core-key order. 0 for an empty tier.</summary>
    internal static (double p, double e) TierAverages(float[] clocks, int count, int pCount)
    {
        int p = Math.Clamp(pCount, 0, count);
        double pSum = 0, eSum = 0;
        for (int i = 0; i < p; i++) pSum += clocks[i];
        for (int i = p; i < count; i++) eSum += clocks[i];
        return (p > 0 ? pSum / p : 0, count > p ? eSum / (count - p) : 0);
    }

    private void AddCoreSample(int key, float value)
    {
        if (key < 0 || value < 0f) return;
        if (_coreCount >= _coreLoads.Length)
        {
            Array.Resize(ref _coreLoads, _coreLoads.Length * 2);
            Array.Resize(ref _coreKeys, _coreKeys.Length * 2);
        }
        _coreKeys[_coreCount] = key;
        _coreLoads[_coreCount] = value;
        _coreCount++;
    }

    private void AddClockSample(int key, float value)
    {
        if (key < 0 || value <= 0f) return;
        if (_clockCount >= _coreClocksMHz.Length)
        {
            Array.Resize(ref _coreClocksMHz, _coreClocksMHz.Length * 2);
            Array.Resize(ref _clockKeys, _clockKeys.Length * 2);
        }
        _clockKeys[_clockCount] = key;
        _coreClocksMHz[_clockCount] = value;
        _clockCount++;
    }

    /// <summary>Sorts the parallel key/value buffers by key (in-place insertion sort —
    /// counts are tiny), then collapses each group of same-key samples to its max
    /// (per-core threads share one bar). Returns the distinct core count, how many cores had
    /// two or more samples (hyper-threaded, so P-cores on hybrid Intel parts), and the
    /// max/average. Mutates the form-owned buffers in place: both end up compacted.</summary>
    internal static (int distinct, int threaded, double max, double avg) SummarizeCores(int[] keys, float[] vals, int count)
    {
        if (count == 0) return (0, 0, 0, 0);
        for (int i = 1; i < count; i++)
        {
            int k = keys[i];
            float v = vals[i];
            int j = i - 1;
            while (j >= 0 && keys[j] > k) { keys[j + 1] = keys[j]; vals[j + 1] = vals[j]; j--; }
            keys[j + 1] = k;
            vals[j + 1] = v;
        }
        double sum = 0, max = 0;
        int threaded = 0, write = 0;
        for (int i = 0; i < count;)
        {
            int j = i;
            while (j < count && keys[j] == keys[i]) j++;
            float mx = 0;
            for (int t = i; t < j; t++) if (vals[t] > mx) mx = vals[t];
            keys[write] = keys[i];
            vals[write++] = mx;
            sum += mx;
            if (mx > max) max = mx;
            if (j - i >= 2) threaded++;
            i = j;
        }
        return (write, threaded, max, sum / write);
    }

    private const int BoardMaxTries = 10;
    private int _boardTries;

    private Snapshot Gather(Computer computer)
    {
        var s = new Snapshot();
        // Reset the per-core sample buffers each cycle. The counters are form-owned and
        // persist between cycles; without this reset every cycle APPENDS to the previous
        // cycle's samples, so per-core readings decay toward historical maxima and hybrid
        // P/E classification is corrupted (every key ends up with >=2 samples). Fixed
        // 2026-12-21 after external review of 1.7.2.
        _coreCount = 0;
        _clockCount = 0;

        var cpu = computer.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu);
        if (cpu != null)
        {
            var sensors = SensorValue.Of(cpu).ToList();
            var r = CpuReading.From(sensors);
            (s.CpuTemp, s.CpuCoreMax, s.CpuCoreAvg, s.CpuPerChiplet) = (r.Temp, r.Hottest, r.Average, r.PerChiplet);
            (s.CpuVolt, s.CpuPower, s.CpuLoad) = (r.Volts, r.Watts, r.Load);
            // Per-core and per-thread values feed the CPU cores card. CoreKey rejects totals.
            foreach (var x in sensors)
                if (x.Type == SensorType.Load) AddCoreSample(CoreKey(x.Name), x.Value);
                else if (x.Type == SensorType.Clock) AddClockSample(CoreKey(x.Name), x.Value);
        }

        // ---- Per-core summary for the CPU Core & Clock card --------------------------
        var (cd, cp, _, _) = SummarizeCores(_coreKeys, _coreLoads, _coreCount);
        _coreCount = cd;
        s.CoreLoads = cd > 0 ? _coreLoads : null;
        s.CoreCount = cd;

        var (kd, _, kmax, kavg) = SummarizeCores(_clockKeys, _coreClocksMHz, _clockCount);
        _clockCount = kd;

        // One authoritative hybrid split for every element on the card: the strip divider,
        // the "8P + 12E" title and the P/E GHz line all read these same numbers. Best signal
        // first: the driver's own "P-Core"/"E-Core" names; then topology (a core with two threads
        // among cores with one is a P-core). Never guessed from clock speeds: cores of an
        // ordinary CPU also run at different speeds.
        int hybridP = NamedPCores(_clockKeys, kd);
        if (hybridP == 0) hybridP = cp;
        if (hybridP > cd) hybridP = cd;
        s.CoresHybrid = hybridP > 0 && hybridP < cd;
        s.CoreHybridP = s.CoresHybrid ? hybridP : 0;
        s.CoreHybridE = s.CoresHybrid ? cd - hybridP : 0;

        s.ClockCount = kd;
        s.ClockMaxMHz = kmax;
        s.ClockAvgMHz = kavg;
        // P/E averages follow the same split: per-core clocks sit compacted in core-key
        // order, which puts every P-core first.
        s.ClocksHybrid = s.CoresHybrid;
        if (s.CoresHybrid) (s.ClockPavgMHz, s.ClockEavgMHz) = TierAverages(_coreClocksMHz, kd, hybridP);

        // GPU sensors are read directly by GpuSelector.RefreshTemps() on the UI thread,
        // so no redundant parse here.

        // ---- RAM temperature -----------------------------------------------------
        // Collect candidate Memory temperature sensors, then pick a *live* reading.
        // A single dead/shorted sensor often reports one constant (frequently high)
        // value that would otherwise always win a naive max -- the "stuck at 85" case.
        // We (1) ignore sensors whose name marks them as a threshold, and (2) prefer
        // the hottest sensor that is actually fluctuating. Falls back to the max of
        // everything so a real reading is always surfaced (never worse than before).
        var memTemps = new List<(string key, string name, double val)>();
        int rmi = 0;
        foreach (var mem in computer.Hardware.Where(h => h.HardwareType == HardwareType.Memory))
        {
            int rsi = 0;
            foreach (var sensor in mem.Sensors)
            {
                float v = sensor.Value ?? 0f;
                switch (sensor.SensorType)
                {
                    case SensorType.Temperature:
                        if (v > 0)
                            memTemps.Add(($"{rmi}\u0001{rsi}\u0001{sensor.Name ?? ""}", sensor.Name ?? "", v));
                        break;
                    case SensorType.Load when !(mem.Name ?? "").Contains("Virtual"): // physical memory only
                        s.RamLoad = v;
                        break;
                }
                rsi++;
            }
            rmi++;
        }
        s.RamTempMax = PickRamTemp(memTemps);
        // Used/total physical memory comes from the OS, not sensors — works everywhere,
        // including boards (e.g. older AMD + DDR4) with no usable DRAM temperature sensor.
        if (SysMemory.TryGet(out double memUsed, out double memTotal))
        {
            (s.RamUsedGb, s.RamTotalGb) = (memUsed, memTotal);
            s.RamLoad = memUsed / memTotal * 100; // the same numbers the card prints, so ring and text agree
        }
        // Per-slot RAM population map (SMBIOS Type 17 via LHM — the same table the
        // card title summarises). Static firmware data; the widget ignores identical
        // models, so re-reading each tick costs only the array walk. Guarded: SMBIOS
        // access can fail on boards/permission levels where the rest of the gather
        // works fine, and a slot-map failure must never take down every card.
        try { s.RamDimms = RamSlots.FromMemoryDevices(computer.SMBios?.MemoryDevices); }
        catch (Exception ex) { s.RamDimms = null; ErrLog("smbios-memory-devices", ex); }

        // ---- Motherboard fallback -----------------------------------------------
        // Some CPUs and most memory have no temperature sensor of their own, but the board may
        // measure them. Used only as a fallback, so a genuine reading always wins, and given
        // up on when the board can't fill the gap, so its chips aren't read for nothing.
        if ((s.CpuTemp <= 0 || s.RamTempMax <= 0) && _boardTries < BoardMaxTries)
        {
            BoardReading board = default;
            try { board = BoardReading.Of(computer.Hardware); }
            catch (Exception ex) { ErrLog("motherboard", ex); }
            bool helped = (s.CpuTemp <= 0 && board.CpuTemp > 0) || (s.RamTempMax <= 0 && board.RamTemp > 0);
            if (s.CpuTemp <= 0) s.CpuTemp = board.CpuTemp;
            if (s.RamTempMax <= 0) s.RamTempMax = board.RamTemp;
            _boardTries = helped ? 0 : _boardTries + 1;
        }

        // ---- Super I/O CPU-temperature fallback (Nuvoton NCT6796D family) --------
        // Some AMD X570 boards (e.g. ASRock X570 Steel Legend) expose the CPU package
        // temperature ONLY via the Super I/O chip, and the library's one-shot detection
        // can fail to latch it -- leaving a blank reading even though HWMonitor shows it.
        // This reads the chip directly, but ONLY when we have no CPU temperature yet, so a
        // genuine CPU/motherboard reading always wins and working machines never regress.
        if (s.CpuTemp <= 0)
        {
            double? t = SuperIoCpuTemp.TryReadCelsius();
            if (t is > 0)
                s.CpuTemp = t.Value;
        }

        return s;
    }

    // Picks the RAM temperature to display from the candidate Memory temperature sensors.
    // See the RAM block in Gather() for the rationale.
    private double PickRamTemp(List<(string key, string name, double val)> temps)
    {
        if (temps.Count == 0)
        {
            _ramHist.Clear();
            _ramChangedTick.Clear();
            _ramActiveKeys.Clear();
            return 0;
        }

        // (1) Ignore sensors that are thresholds/limits, not live temperatures.
        var pool = temps.Where(t => !IsLimitName(t.name)).ToList();
        if (pool.Count == 0) pool = temps;

        // (2) Track which sensors are fluctuating (live) vs constant (likely dead).
        _ramTickCount++;
        const double eps = 0.2;
        _ramActiveKeys.Clear();
        foreach (var t in pool)
        {
            _ramActiveKeys.Add(t.key);
            if (_ramHist.TryGetValue(t.key, out double prev) && Math.Abs(t.val - prev) > eps)
                _ramChangedTick[t.key] = _ramTickCount;
            _ramHist[t.key] = t.val;
        }
        // Drop history for sensors that are no longer present (one O(n) pass, no O(n×m) scan).
        foreach (var k in _ramHist.Keys.Where(k => !_ramActiveKeys.Contains(k)).ToList())
        {
            _ramHist.Remove(k);
            _ramChangedTick.Remove(k);
        }

        // Prefer the hottest live sensor once we have a little history.
        if (_ramTickCount >= 2 && pool.Count >= 2)
        {
            double liveMax = pool
                .Where(t => _ramChangedTick.TryGetValue(t.key, out int tk) && (_ramTickCount - tk) <= 3)
                .Select(t => t.val).DefaultIfEmpty(0d).Max();
            if (liveMax > 0) return liveMax;
        }
        return pool.Max(t => t.val);
    }

    internal static bool IsLimitName(string name)
    {
        string n = name.ToLowerInvariant();
        return n.Contains("limit") || n.Contains("threshold") || n.Contains("throttle")
            || n.Contains("overheat") || n.Contains("shutdown") || n.Contains("warning")
            || n.Contains("critical");
    }

    private static void PlaceCardRing(CardEntry e) =>
        UiLayout.PlaceRing(e.Ring!, e.Big!, e.Bar!, CardScale.Factor(e.Panel.ClientSize.Width, e.Panel.ClientSize.Height));

    private void Apply(Snapshot s)
    {
        _lastSnap = s;
        _hasSnap = true;
        bool shown = _cardsShown || _pollSuspended;
        if (shown) ShowReadings(s);

        // Cards with a graph keep recording while hidden, so nothing is missing afterwards.
        // Each card's OS queries already ran on the poll thread (Fetch); here they only paint.
        int samples = _sampleClock.Due(Environment.TickCount64 / 1000.0);
        foreach (var pw in FindCardPanels<PowerCard>("power")) pw.Update(s, samples);
        foreach (var d in FindCardPanels<DriveSelector>("storage")) d.ApplyFetch(samples);
        foreach (var n in FindCardPanels<NetworkCard>("net")) n.ApplyFetch(samples);
        RebuildFetchTargets(); // control tree may have changed (card add/remove); UI thread only

        // Mirror the live temps into the system-tray icons (only re-render when the
        // displayed reading actually changes, so this stays cheap).
        _cpuTray?.Update(s.CpuTemp);
        _gpuTray?.Update(FindCardPanels<GpuSelector>("gpu").FirstOrDefault()?.MainTemp ?? 0);

        // Kick the animation timer so bars/rings smoothly transition to new values.
        // A running animation simply continues toward the new values: restarting the timer
        // here would drop a frame every second.
        if (shown && !_animTimer.Enabled)
        {
            _animClock.Restart();
            _animTimer.Start();
        }
    }

    /// <summary>Paints the cards that only show the latest reading.</summary>
    private void ShowReadings(Snapshot s)
    {
        foreach (var ce in FindCards("cpu"))
        {
            ce.Big!.Text = s.CpuTemp > 0 ? TempStr(s.CpuTemp) : "–";
            // Three single-line, right-aligned labels — one metric per line so nothing can
            // clip: core max (peak), core avg (mean of all cores), then volts/watts.
            string part = s.CpuPerChiplet ? "ccd" : "core";
            ce.Sub1!.Text = $"{part} max   {(s.CpuCoreMax > 0 ? TempStr(s.CpuCoreMax) : "–")}";
            ce.Sub2!.Text = s.CpuCoreAvg > 0 ? $"{part} avg   {TempStr(s.CpuCoreAvg)}" : "";
            ce.Sub3!.Text = Metrics(s.CpuVolt, s.CpuPower);
            ce.Bar!.Value = TempBarValue(s.CpuTemp, 100);
            ce.Ring!.Value = Percent.ToFraction(s.CpuLoad);
            PlaceCardRing(ce);
        }

        foreach (var re in FindCards("ram"))
        {
            try { re.Slots?.SetModel(s.RamDimms); } catch (Exception ex) { ErrLog("ram-slots", ex); }
            re.Big!.Text = s.RamTempMax > 0 ? TempStr(s.RamTempMax) : "–";
            re.Sub1!.Text = "";
            re.Sub2!.Text = "";
            re.Sub3!.Text = "";
            if (re.Hdr != null)
            {
                string hdrText = s.RamTotalGb > 0 ? $"{s.RamUsedGb:0.0} / {s.RamTotalGb:0.0} GB" : "";
                if (re.Hdr.Text != hdrText) { re.Hdr.Text = hdrText; re.Relayout?.Invoke(); }
            }
            re.Bar!.Value = TempBarValue(s.RamTempMax, 100);
            re.Ring!.Value = Percent.ToFraction(s.RamLoad);
            PlaceCardRing(re);
        }

        // The GPU card reads the selected device's sensors directly (no OS I/O).
        foreach (var g in FindCardPanels<GpuSelector>("gpu")) g.RefreshTemps();
        foreach (var hc in FindCardPanels<HealthCard>("health")) hc.ApplyFetch();
        foreach (var cc in FindCardPanels<CpuCoreCard>("cpucore")) cc.UpdateCores(s);
    }

    /// <summary>Moves every animated control on by the time since the last frame. Stops when all settle.</summary>
    private void AnimTick(object? sender, EventArgs e)
    {
        float dt = Math.Min(Motion.MaxStepSec, (float)_animClock.Elapsed.TotalSeconds);
        _animClock.Restart();
        bool any = false;
        foreach (CardEntry entry in _cards)
        {
            any |= entry.Bar?.Animate(dt) ?? false;
            any |= entry.Ring?.Animate(dt) ?? false;
            any |= entry.Strip?.Animate(dt) ?? false;
            any |= entry.Slots?.Animate(dt) ?? false;
        }
        if (!any || !_cardsShown) _animTimer.Stop();
    }

    // Builds a HWMonitor-style metric line (e.g. "0.92 V  ·  36 W"),
    // omitting any unit whose sensor is not exposed by this driver.
    // Usage % is shown in the ring gauge, not here. Shared by the CPU and GPU cards.
    internal static string Metrics(double volt, double watts)
    {
        List<string> parts = new();
        if (volt > 0) parts.Add($"{volt:0.00} V");
        if (watts > 0) parts.Add($"{watts:0} W");
        return string.Join("   ·   ", parts);
    }

    // Renders a representative snapshot without touching real hardware (used by --render for visual QA).
    internal void PreviewDemo()
    {
        // Harness fidelity: the live path (SetFooter) hands the clock card its BaseTitle and
        // lets UpdateCores compose "name · 8P + 12E cores". Set it here BEFORE Apply so the
        // composed-title state (the long title the user sees live) is exercised in --shot
        // renders too — otherwise the harness can never reproduce title-driven layout bugs.
        foreach (var cc in FindCardPanels<CpuCoreCard>("cpucore")) { cc.BaseTitle = "Intel Core i7-14700K"; cc.UserRenamed = false; }
        Apply(new Snapshot
        {
            CpuTemp = 52, CpuCoreMax = 58, CpuCoreAvg = 47, CpuVolt = 1.18, CpuPower = 41, CpuLoad = 33,
            RamLoad = 84, RamUsedGb = 18.4, RamTotalGb = 32.0,
            // Slot-map QA model: two populated 16 GB sticks + two vacant sockets,
            // in the board-silkscreen order a dual-channel install actually uses.
            RamDimms = new[] { new RamDimm("A1", 16384), new RamDimm("B1", 16384), new RamDimm("A2", 0), new RamDimm("B2", 0) },
            CoreLoads = new float[] { 92, 87, 45, 12, 95, 8, 88, 3, 91, 6, 85, 11, 90, 5, 86, 9, 89, 7, 84, 10 },
            CoreCount = 20, CoresHybrid = true, CoreHybridP = 8, CoreHybridE = 12,
            ClockMaxMHz = 5600, ClockPavgMHz = 5200, ClockEavgMHz = 4100, ClockAvgMHz = 4800,
            ClockCount = 20, ClocksHybrid = true
        });
        foreach (var d in FindCardPanels<DriveSelector>("storage")) d.DemoPopulate();
        foreach (var hc in FindCardPanels<HealthCard>("health")) hc.DemoPopulate();
        foreach (var n in FindCardPanels<NetworkCard>("net")) n.DemoPopulate();
        foreach (var ce in FindCards("cpu")) if (ce.Title != null) ce.Title.Text = "Intel Core i7-14700K";
        foreach (var g in FindCardPanels<GpuSelector>("gpu")) g.DemoPopulate();
        foreach (var pw in FindCardPanels<PowerCard>("power")) pw.DemoPopulate();
        foreach (var re in FindCards("ram")) if (re.Title != null) re.Title.Text = "Samsung DDR5 \u00b7 32 GB";
        SetFooterSummary("Intel Core i7-14700K", "NVIDIA GeForce RTX 4080 SUPER", 3);
    }

    // Opens the Settings window. Also used by the QA hooks in Program.cs.
    internal void ShowOptionsTab() => OpenSettings();

    // Test-only: open the GPU device menu (a real top-level popup) for a screen capture.
    internal Form? OpenGpuPickerForTest() => FindCardPanel<GpuSelector>("gpu")?.OpenPickerForTest();

}
