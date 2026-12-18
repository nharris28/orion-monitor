using System;
using System.IO;
using System.Reflection;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Forms;
using System.Drawing;
using System.Drawing.Drawing2D;
using LibreHardwareMonitor.Hardware;

namespace HwMonitor;

public sealed partial class MainForm : Form, IMessageFilter
{
    // ---- palette (aliases to the shared Theme so moved-out controls share one source) ----
    private static readonly Color Bg = Theme.Bg;
    private static readonly Color Card = Theme.Card;
    private static readonly Color Line = Theme.Line;
    private static readonly Color Hi = Theme.Hi;
    private static readonly Color Md = Theme.Md;
    private static readonly Color Lo = Theme.Lo;
    private static readonly FontFamily LightFace = Theme.LightFace;

    public enum TempUnit { C, F, K }
    private static TempUnit _tempUnit = TempUnit.C;

    // Converts a Celsius reading to the active unit. Display-only; sensors are always read in °C.
    internal static string TempStr(double celsius)
    {
        double v; string suf;
        switch (_tempUnit)
        {
            case TempUnit.F: v = celsius * 9.0 / 5.0 + 32.0; suf = "°"; break;
            case TempUnit.K: v = celsius + 273.15;           suf = " K"; break;
            default:         v = celsius;                     suf = "°"; break;
        }
        return $"{(int)Math.Round(v)}{suf}";
    }

    // Bar length (0..1) across a device's temperature headroom; 0 when there's no reading.
    internal static double TempBarValue(double celsius, double maxTemp)
        => (celsius > 0 && maxTemp > 0) ? Math.Clamp(celsius / maxTemp, 0d, 1d) : 0d;


    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    private readonly System.Windows.Forms.Timer _animTimer = new() { Interval = 33 };
    private Computer? _computer;
    private volatile bool _busy;

    // Render-harness only: when true the live sensor poll is disabled so a deterministic
    // demo snapshot can be captured. Never set in the normal running app.
    private bool _pollSuspended;
    internal void SuspendPolling() { _pollSuspended = true; _timer.Stop(); }

    // Consecutive gather failures since the last success. After 3 in a row the hardware
    // handle set is reopened (driver update / undock can leave it dead) so refresh resumes
    // automatically instead of silently stopping.
    private int _consecutiveFailures;

    // Diagnostics log (OFF by default): when enabled, a compact line is appended per
    // tick to a small, size-rotated file. When off the app writes nothing to disk.
    private bool _recordLog;

    // Drag log (OFF by default, session-only): when enabled, card drag/move events are
    // appended to a small diagnostic file. Off = zero writes, no mouse tracking at all.
    private bool _dragLogEnabled;
    private readonly string _logPath = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Orion Monitor", "orion.log");

    // header
    private Panel _headerLine = null!;
    private ChevronCircleButton _chevronBtn = null!;
    private bool _headerCollapsed; // true = header bar (tabs/status) hidden, just the chevron strip

    // cards: a dynamic set (at most one per type), built from the persisted card order.
    // Cards are added/removed at runtime via the footer "+" button and the in-card X.
    private PlusButton _plusBtn = null!;
    private bool _addMenuOpen;
    private int _rowPitch = 257;   // client-height delta of one grid row (recomputed in the ctor)
    private int _displayRows = 2;  // grid rows currently laid out; the window height follows it

    // footer
    private Panel _footerLine = null!;
    private Label _footerLeft = null!;

    // The monitor panel holds the sensor cards. All options now live in the separate
    // Settings window (opened by the header gear button), so the in-form tab/panel
    // fields are gone; these two remain to bridge that window.
    private Panel _monitorPanel = null!;
    private SettingsWindow? _settingsWindow;
    private GearButton _gearBtn = null!;
    private NotifyIcon? _trayIcon;
    private TempTrayIcon? _cpuTray, _gpuTray;
    private bool _checkingUpdates;
    private Snapshot _lastSnap;
    private bool _hasSnap;

    // RAM temperature: history used to prefer a live/fluctuating reading over a single
    // dead sensor that reports one constant value (the "stuck at 85" symptom).
    private readonly Dictionary<string, double> _ramHist = new();
    private readonly Dictionary<string, int> _ramChangedTick = new();
    private readonly HashSet<string> _ramActiveKeys = new();
    private int _ramTickCount;

    public MainForm()
    {
        Settings.Load();
        // Adopt the persisted temperature unit BEFORE any card is painted, so the app
        // reopens in the unit the user last chose (this used to reset to C every launch).
        _tempUnit = Settings.GetTempUnit() switch { "F" => TempUnit.F, "K" => TempUnit.K, _ => TempUnit.C };
        Application.AddMessageFilter(this); // drag-to-swap filter must see all messages
        _cardOrder = Settings.GetCardOrder(); // validated list of the active card ids
#if ORION_TEST
        // QA hook: append extra card types for visual QA of cards not in the default layout
        // (comma-separated ids, e.g. "net,health"). Test builds only; never affects releases.
        var extraTestCards = Environment.GetEnvironmentVariable("ORION_TEST_EXTRA_CARDS");
        if (!string.IsNullOrEmpty(extraTestCards))
            _cardOrder = _cardOrder.Concat(extraTestCards.Split(',').Select(t => t.Trim()).Where(t => t.Length > 0 && CardTypes.Any(ct => ct.Id == t))).ToArray();
#endif
        Text = "Orion Monitor";
        BackColor = Bg;
        ForeColor = Hi;
        Font = new Font("Segoe UI", 9.5f);
        FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(820, 600);
        MinimumSize = new Size(680, 600);
        // One grid row is worth this many client pixels at the default window size; the
        // window grows/shrinks by whole row pitches when cards are added or removed so
        // cards keep their standard proportions.
        _rowPitch = Math.Max(120, (600 - UiLayout.HeaderH - UiLayout.FooterH - 14 + UiLayout.Gap) / 2);
        DoubleBuffered = true;
        try { var appIcon = LoadIcon(); if (appIcon != null) Icon = appIcon; } catch { }
        BuildUi();
        ResizeForCardCount(); // shrink/grow the window to match the restored card count
        SetupTrayIcon();      // system-tray icon: the anchor for "start minimized to tray"
        SetupTempTrayIcons(); // per-component tray icons showing live, heat-coloured temps
        if (Settings.GetStartMinimized())
        {
            // "Start minimized to tray": begin hidden. The sensor engine starts on the
            // first real show (OnShown), so nothing is wasted while hidden; the tray's
            // Open menu (or a double-click on the tray icon) brings the window back.
            Load += (s, e) => Hide();
        }
        // "Always on top": the persisted preference is applied once here at startup;
        // the Settings-window toggle flips TopMost live while the app runs.
        TopMost = Settings.GetAlwaysOnTop();
#if ORION_TEST
        // QA harness hook: boot directly into move mode so the unlocked-state visuals
        // (X buttons, "+" button) can be captured without any user interaction.
        if (Environment.GetEnvironmentVariable("ORION_TEST_UNLOCK") == "1") ToggleMoveMode();
        if (Environment.GetEnvironmentVariable("ORION_TEST_MENU") == "1") Shown += (s, e) => ShowAddCardMenu();
#endif

        // Wire the refresh timer to the update handler. Without this the engine does a
        // single read at startup and then never refreshes again (data looks "static").
        _timer.Tick += OnTick;
        _animTimer.Tick += AnimTick;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Release the refresh timer and the hardware handle set promptly instead of
        // relying on process exit. This frees WMI / NVML / native sensor handles and
        // guarantees no tick can fire during or after shutdown.
        try { _timer.Stop(); } catch { }
        try { _animTimer.Stop(); } catch { }
        try { _computer?.Close(); } catch { }   // releases WMI / NVML / native sensor handles
        _computer = null;
        // Remove the tray icons so a stale ghost icon never lingers after exit.
        try { _trayIcon?.Dispose(); } catch { }
        _trayIcon = null;
        try { _cpuTray?.Dispose(); } catch { }
        try { _gpuTray?.Dispose(); } catch { }
        _cpuTray = null;
        _gpuTray = null;
        // Close the Settings window (if open) so it can't outlive its owner form.
        try { _settingsWindow?.Close(); } catch { }
        _settingsWindow = null;
        base.OnFormClosing(e);
    }

    // ---------------- system tray ----------------

    /// <summary>Creates the tray icon that gives "start minimized to tray" somewhere to
    /// hide and provides an always-available way back into the app (Open / Exit).
    /// Disposed in OnFormClosing so no ghost icon survives the app.</summary>
    private void SetupTrayIcon()
    {
        Icon? icon = null;
        try { icon = LoadIcon(); } catch { }
        _trayIcon = new NotifyIcon
        {
            Icon = icon ?? new Icon(SystemIcons.Application, SystemIcons.Application.Size),
            Text = "Orion Monitor",
            Visible = true
        };
        var menu = new ContextMenuStrip { BackColor = Theme.Card, ForeColor = Theme.Hi };
        menu.Items.Add("Open Orion Monitor", null, (s, e) => ShowFromTray());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (s, e) => { if (_trayIcon != null) _trayIcon.Visible = false; Close(); });
        _trayIcon.ContextMenuStrip = menu;
        _trayIcon.DoubleClick += (s, e) => ShowFromTray();
    }

    /// <summary>Creates the CPU + GPU tray icons that show the live temperature beside
    /// the component glyph, tinted with the same heat palette as the in-app temperature
    /// bars. Both are disposed in OnFormClosing so no ghost icons survive the app.</summary>
    private void SetupTempTrayIcons()
    {
        _cpuTray = new TempTrayIcon(GlyphKind.Cpu, "CPU", ShowFromTray);
        _gpuTray = new TempTrayIcon(GlyphKind.Gpu, "GPU", ShowFromTray);
    }

    /// <summary>Brings the window back from the tray (Open menu or tray double-click).</summary>
    private void ShowFromTray()
    {
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        BringToFront();
    }

    protected override void OnShown(EventArgs e) { if (!_pollSuspended) Task.Run(Start); }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        LayoutUi();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var b = Gfx.Brush(Bg);
        e.Graphics.FillRectangle(b, ClientRectangle);
    }

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        try
        {
            int useDark = 1;
            DwmSetWindowAttribute(Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDark, sizeof(int));
        }
        catch { }
    }

    // ---------------- sensor engine ----------------

    private void Start()
    {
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
            try { computer.Close(); } catch { } // release any partially-opened native handles rather than relying on GC
            Interlocked.Exchange(ref _consecutiveFailures, 0); // re-arm: allow the next failure cycle to retry
            try { if (!IsDisposed) Invoke(() => SetStatus("sensors unavailable", false)); } catch { /* form is closing */ }
            // Self-heal a transient launch failure (WMI/driver hiccup, sensor service not ready yet)
            // instead of staying stuck at "sensors unavailable" forever: retry from the background.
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
                OnTick(this, EventArgs.Empty);
                if (!_pollSuspended) _timer.Start();
            });
        }
        catch { /* form is closing */ }
    }

    private void SetFooter()
    {
        var hw = _computer!.Hardware;
        string cpu = CleanChipName(hw.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu)?.Name);
        string gpu = CleanChipName(hw.FirstOrDefault(h => h.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel)?.Name);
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
        int ssds = hw.Count(h => h.HardwareType == HardwareType.Storage);
        _footerLeft.Text = $"cpu {cpu}   ·   gpu {gpu}   ·   {ssds} drive{(ssds == 1 ? "" : "s")}".ToLowerInvariant();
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

    private void OnTick(object? sender, EventArgs e)
    {
        if (_busy || _computer is null) return;
        _busy = true;
        var computer = _computer;
        Task.Run(() =>
        {
            bool ok = true;
            string message = "updated";
            Snapshot snap = default;
            try
            {
                // Refresh only the hardware we actually display. The Computer object is
                // already scoped to CPU/GPU/Memory/Storage, but keep the filter explicit so a
                // stray extra type never triggers a costly native/WMI update on every tick.
                foreach (var h in computer.Hardware)
                {
                    if (h.HardwareType is HardwareType.Cpu
                        or HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel
                        or HardwareType.Memory
                        or HardwareType.Storage
                        or HardwareType.Motherboard)
                    {
                        try { h.Update(); } catch { }
                    }
                }
                snap = Gather(computer);
            }
            catch
            {
                ok = false;
                message = "update failed";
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
                    try { if (ok) Apply(snap); } catch { }
                    try { SetStatus(message, ok); } catch { }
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

    // The header status text/square dot were removed with the settings restructure (the
    // "updated" label was constant and added clutter). Call sites remain harmless no-ops.
    private void SetStatus(string text, bool ok) { }

    public struct Snapshot
    {
        public double CpuTemp, CpuCoreMax, CpuCoreAvg, CpuVolt, CpuPower, CpuLoad, CpuCurrent;
        public int RamDimms;
        public double RamTempMax, RamLoad, RamGb;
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
    private static int ParseCoreIndex(string name)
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
    /// (per-core threads share one bar) and classifies groups with ≥2 samples as P-cores
    /// and singleton groups as E-cores on hybrid Intel parts. Returns distinct sample
    /// count plus the summary statistics. Mutates the form-owned buffers in place.</summary>
    private static (int distinct, int p, int e, double max, double pAvg, double eAvg, double avg) SummarizeCores(int[] keys, float[] vals, int count)
    {
        if (count == 0) return (0, 0, 0, 0, 0, 0, 0);
        for (int i = 1; i < count; i++)
        {
            int k = keys[i];
            float v = vals[i];
            int j = i - 1;
            while (j >= 0 && keys[j] > k) { keys[j + 1] = keys[j]; vals[j + 1] = vals[j]; j--; }
            keys[j + 1] = k;
            vals[j + 1] = v;
        }
        double pSum = 0, eSum = 0, allSum = 0, max = 0;
        int p = 0, e = 0, write = 0;
        for (int i = 0; i < count;)
        {
            int j = i;
            while (j < count && keys[j] == keys[i]) j++;
            float mx = 0;
            for (int t = i; t < j; t++) if (vals[t] > mx) mx = vals[t];
            vals[write++] = mx;
            allSum += mx;
            if (mx > max) max = mx;
            if (j - i >= 2) { p++; pSum += mx; } else { e++; eSum += mx; }
            i = j;
        }
        return (write, p, e, max, p > 0 ? pSum / p : 0, e > 0 ? eSum / e : 0, allSum / write);
    }

    private Snapshot Gather(Computer computer)
    {
        var s = new Snapshot();

        var cpu = computer.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu);
        if (cpu != null)
            foreach (var sensor in cpu.Sensors)
            {
                float v = sensor.Value ?? 0f;
                string n = sensor.Name ?? "";
                switch (sensor.SensorType)
                {
                    case SensorType.Temperature:
                        if (n.Contains("Distance")) break;
                        if (n.Contains("Package") || n.Contains("Tdie") || n.Contains("Die"))
                        {
                            // Main readout = package temperature (the CPU as a whole).
                            s.CpuTemp = Math.Max(s.CpuTemp, v);
                        }
                        else if (n.Contains("Core"))
                        {
                            // "core avg" is the driver's average-across-cores reading — a
                            // distinct, lower value than the peak. Captured on its own so it
                            // does not pollute the max.
                            if (n.Contains("Average") || n.Contains("Avg"))
                            {
                                if (s.CpuCoreAvg <= 0) s.CpuCoreAvg = v;
                            }
                            else
                            {
                                // "core max" = the hottest individual core (or the driver's
                                // "Core Max" aggregate) — distinct from the package reading.
                                s.CpuCoreMax = Math.Max(s.CpuCoreMax, v);
                            }
                        }
                        break;
                    case SensorType.Power:
                        if (n.Contains("Total") || n.Contains("Package") || n.Contains("CPU"))
                            s.CpuPower = Math.Max(s.CpuPower, v);
                        break;
                    case SensorType.Load:
                        // Per-core / per-thread loads feed the CPU Core & Clock card's
                        // strip; aggregate "Load" still fills the overall CpuLoad.
                        int ci = ParseCoreIndex(n);
                        if (ci >= 0) { AddCoreSample(ci, v); break; }
                        if (n.Contains("Core") || n.Contains("Thread") || n.Contains("Package")) break;
                        // First matching sensor wins — typically the one simply named "Load".
                        if (s.CpuLoad <= 0) s.CpuLoad = v;
                        break;
                    case SensorType.Clock:
                        // Only per-core named clocks feed the card; "Bus Speed" and
                        // other aggregates are excluded (ParseCoreIndex rejects them).
                        int ki = ParseCoreIndex(n);
                        if (ki >= 0) AddClockSample(ki, v);
                        break;
                    case SensorType.Voltage:
                        s.CpuVolt = Math.Max(s.CpuVolt, v);
                        break;
                }
            }

        // Some CPUs expose no package sensor; fall back to the hottest core so the
        // main readout is never blank when we do have temperature data.
        if (s.CpuTemp <= 0) s.CpuTemp = s.CpuCoreMax;

        // ---- Per-core summary for the CPU Core & Clock card --------------------------
        var (cd, cp, ce, cmax, cpavg, ceavg, cavg) = SummarizeCores(_coreKeys, _coreLoads, _coreCount);
        _coreCount = cd;
        s.CoreLoads = cd > 0 ? _coreLoads : null;
        s.CoreCount = cd;
        s.CoresHybrid = cp > 0 && ce > 0;
        s.CoreHybridP = cp;
        s.CoreHybridE = ce;

        var (kd, kp, ke, kmax, kpavg, keavg, kavg) = SummarizeCores(_clockKeys, _coreClocksMHz, _clockCount);
        _clockCount = kd;
        s.ClockCount = kd;
        s.ClockMaxMHz = kmax;
        s.ClockPavgMHz = kpavg;
        s.ClockEavgMHz = keavg;
        s.ClockAvgMHz = kavg;
        s.ClocksHybrid = kp > 0 && ke > 0;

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
                    case SensorType.Load:
                        s.RamLoad = Math.Max(s.RamLoad, v);
                        break;
                }
                rsi++;
            }
            rmi++;
        }
        s.RamTempMax = PickRamTemp(memTemps);

        // ---- Motherboard fallback (cross-platform robustness) -------------------
        // AMD Ryzen boards -- and many others -- publish the CPU package temperature
        // only through the motherboard's Super I/O chip, not via the CPU object; and
        // some boards report a DRAM/memory-area temperature there. These readings are
        // used ONLY as a fallback, so a genuine CPU or memory reading always wins.
        foreach (var mb in computer.Hardware.Where(h => h.HardwareType == HardwareType.Motherboard))
        {
            foreach (var sensor in mb.Sensors)
            {
                if (sensor.SensorType != SensorType.Temperature) continue;
                float v = sensor.Value ?? 0f;
                if (v <= 0) continue;
                string n = (sensor.Name ?? "").ToLowerInvariant();
                if (s.CpuTemp <= 0 &&
                    (n.Contains("cpu") || n.Contains("package") || n.Contains("tdie") || n.Contains("tcase")))
                {
                    s.CpuTemp = v;
                }
                if (s.RamTempMax <= 0 &&
                    (n.Contains("dram") || n.Contains("memory") || n.Contains("dimm")))
                {
                    s.RamTempMax = v;
                }
            }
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

    /// <summary>Re-anchors a basic card's usage ring under its big temperature label.
    /// The ring's X is fixed at the card padding so it never shifts as the reading's
    /// digit width changes; this call only re-derives its Y/size from the live layout.</summary>
    private static void RepositionCardRing(CardEntry ce)
    {
        if (ce.Panel is null || ce.Big is null || ce.Bar is null || ce.Ring is null) return;
        UiLayout.PlaceRing(ce.Ring, ce.Big, ce.Bar, CardScale.Factor(ce.Panel.ClientSize.Width, ce.Panel.ClientSize.Height));
    }

    private void Apply(Snapshot s)
    {
        _lastSnap = s;
        _hasSnap = true;

        foreach (var ce in FindCards("cpu"))
        {
            ce.Big!.Text = s.CpuTemp > 0 ? TempStr(s.CpuTemp) : "–";
            // Three single-line, right-aligned labels — one metric per line so nothing can
            // clip: core max (peak), core avg (mean of all cores), then volts/watts/amps.
            ce.Sub1!.Text = s.CpuCoreMax > 0 ? $"core max   {TempStr(s.CpuCoreMax)}" : "core max   –";
            ce.Sub2!.Text = s.CpuCoreAvg > 0 ? $"core avg   {TempStr(s.CpuCoreAvg)}" : "";
            ce.Sub3!.Text = Metrics(s.CpuVolt, s.CpuPower, s.CpuCurrent);
            ce.Bar!.Value = TempBarValue(s.CpuTemp, 100);
            ce.Ring!.Value = (float)Math.Clamp(s.CpuLoad / 100.0, 0, 1);
            RepositionCardRing(ce);
        }

        foreach (var re in FindCards("ram"))
        {
            re.Big!.Text = s.RamTempMax > 0 ? TempStr(s.RamTempMax) : "–";
            re.Sub1!.Text = "";
            re.Sub2!.Text = "";
            re.Sub3!.Text = "";
            re.Bar!.Value = TempBarValue(s.RamTempMax, 100);
            re.Ring!.Value = (float)Math.Clamp(s.RamLoad / 100.0, 0, 1);
            RepositionCardRing(re);
        }

        // Live device pickers (GPU + drives) read the selected hardware's sensors directly,
        // so refresh them here on every tick to keep the big readouts, detail lines, and
        // list labels current.
        foreach (var g in FindCardPanels<GpuSelector>("gpu")) g.RefreshTemps();
        foreach (var d in FindCardPanels<DriveSelector>("storage")) d.RefreshTemps();
        foreach (var hc in FindCardPanels<HealthCard>("health")) hc.RefreshHealth();
        foreach (var n in FindCardPanels<NetworkCard>("net")) n.RefreshNet();
        foreach (var cc in FindCardPanels<CpuCoreCard>("cpucore")) cc.UpdateCores(s);

        // Mirror the live temps into the system-tray icons (only re-render when the
        // displayed reading actually changes, so this stays cheap).
        _cpuTray?.Update(s.CpuTemp);
        double gpuTrayTemp = 0;
        foreach (var g in FindCardPanels<GpuSelector>("gpu")) { gpuTrayTemp = g.LastMainTemp; break; }
        _gpuTray?.Update(gpuTrayTemp);

        if (_recordLog) WriteSensorLine(s);

        // Kick the animation timer so bars/rings smoothly transition to new values.
        _animTimer.Stop();
        _animTimer.Start();
    }

    /// <summary>30 fps tick that eases every animated control toward its target. Stops when all settle.</summary>
    private void AnimTick(object? sender, EventArgs e)
    {
        bool any = false;
        foreach (CardEntry entry in _cards)
        {
            any |= entry.Bar?.Animate() ?? false;
            any |= entry.Ring?.Animate() ?? false;
            any |= entry.Strip?.Animate() ?? false;
        }
        if (!any) _animTimer.Stop();
    }

    // Builds a HWMonitor-style metric line (e.g. "0.92 V  ·  36 W  ·  39 A"),
    // omitting any unit whose sensor is not exposed by this driver.
    // Usage % is shown in the ring gauge, not here.
    internal static string Metrics(double volt, double watts, double amps)
    {
        List<string> parts = new();
        if (volt > 0) parts.Add($"{volt:0.00} V");
        if (watts > 0) parts.Add($"{watts:0} W");
        if (amps > 0) parts.Add($"{amps:0.0} A");
        return string.Join("   ·   ", parts);
    }

    // Renders a representative snapshot without touching real hardware (used by --render for visual QA).
    internal void PreviewDemo()
    {
        Apply(new Snapshot
        {
            CpuTemp = 52, CpuCoreMax = 58, CpuCoreAvg = 47, CpuVolt = 1.18, CpuPower = 41, CpuLoad = 33,
            RamLoad = 84,
            CoreLoads = new float[] { 92, 87, 45, 12, 95, 8, 88, 3, 91, 6, 85, 11, 90, 5, 86, 9, 89, 7, 84, 10 },
            CoreCount = 20, CoresHybrid = true, CoreHybridP = 8, CoreHybridE = 12,
            ClockMaxMHz = 5600, ClockPavgMHz = 5200, ClockEavgMHz = 4100, ClockAvgMHz = 4800,
            ClockCount = 20, ClocksHybrid = true
        });
        foreach (var d in FindCardPanels<DriveSelector>("storage")) d.DemoPopulate();
        foreach (var hc in FindCardPanels<HealthCard>("health")) hc.DemoPopulate();
        foreach (var n in FindCardPanels<NetworkCard>("net")) n.DemoPopulate();
        foreach (var ce in FindCards("cpu")) if (ce.Title != null) ce.Title.Text = "Intel Core i7-14700K";
        foreach (var ce in FindCards("cpucore")) if (ce.Title != null) ce.Title.Text = "Intel Core i7-14700K";
        foreach (var g in FindCardPanels<GpuSelector>("gpu")) g.DemoPopulate();
        foreach (var re in FindCards("ram")) if (re.Title != null) re.Title.Text = "Samsung DDR5 \u00b7 32 GB";
        SetStatus("preview", true);
    }

    // Opens the Settings window. Also used by the QA hooks in Program.cs.
    internal void ShowOptionsTab() => OpenSettings();

    // Test-only: open the GPU device menu (a real top-level popup) for a screen capture.
    internal Form? OpenGpuPickerForTest() => FindCardPanel<GpuSelector>("gpu")?.OpenPickerForTest();

    // ---------------- ui ----------------

    private void BuildUi()
    {
        // header (separator line + gear button; branding lives in the title bar)
        _headerLine = new Panel { BackColor = Line, Height = 1 };
        Controls.Add(_headerLine);

        // Gear button (header, top-right): opens the Settings window (replaces the old
        // Monitor/Options tabs).
        _gearBtn = new GearButton(OpenSettings);
        Controls.Add(_gearBtn);

        // Chevron button (header, centred): collapses/expands the header bar. The
        // collapsed state is persisted, so the app reopens however the user left it.
        _headerCollapsed = Settings.GetHeaderCollapsed();
        if (Environment.GetEnvironmentVariable("ORION_TEST_COLLAPSE") == "1") _headerCollapsed = true; // QA hook: boot collapsed for screenshot verification
        _chevronBtn = new ChevronCircleButton(ToggleHeaderCollapse);
        _chevronBtn.SetCollapsed(_headerCollapsed);
        Controls.Add(_chevronBtn);

        // monitor panel holds the sensor cards (a dynamic set) + footer
        _monitorPanel = new Panel { BackColor = Bg };
        Controls.Add(_monitorPanel);

        // Cards are built from the persisted card order, so the set the user left behind
        // last time is restored exactly. Drag/swap handling is driven by the
        // application-wide message filter (see MainForm.Cards.cs), which sees every
        // raw mouse message in the app's queue — no per-control wiring, no dead spots.
        foreach (string id in _cardOrder) CreateAndRegisterCard(id);

        _monitorPanel.Controls.Add(_footerLine = new Panel { BackColor = Line, Height = 1 });
        _monitorPanel.Controls.Add(_footerLeft = new Label { Text = "", AutoSize = true, Font = new Font("Segoe UI", 8.5f), ForeColor = Lo, BackColor = Bg });
        // Lock icon button (footer, bottom-right): closed padlock = cards locked, open
        // padlock = move mode on. Toggling lets the user drag any card onto another slot;
        // the two cards swap places and the order is remembered.
        _lockBtn = new LockButton(ToggleMoveMode);
        _monitorPanel.Controls.Add(_lockBtn);
        // "+" icon button (footer, next to the padlock): always visible, greyed out
        // while locked; opens the add-card menu.
        _plusBtn = new PlusButton(ShowAddCardMenu); // always visible; greyed out while locked
        _monitorPanel.Controls.Add(_plusBtn);
        ApplyMoveModeVisuals(); // boot in locked state: "+" greyed, no X buttons on cards

    }

    private CardPanel MakeCard(string titleText, GlyphKind kind, out Label titleL, out Label big, out Label sub1, out Label sub2, out Label sub3, out LoadBar bar, out UsageRing ring)
    {
        // Build at a representative size so right/bottom anchors compute correct offsets.
        var card = new CardPanel { Size = new Size(360, 210) };

        // Fixed-height title band (not AutoSize): ScaleCard centres the text on the band's
        // midline so every card title sits at the same vertical position at any DPI, and the
        // band is never shorter than the font (descenders can never clip at high DPI).
        titleL = new Label { Text = titleText, AutoSize = false, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, Font = new Font("Segoe UI", 8f), ForeColor = Lo, Location = new Point(UiLayout.Padding, UiLayout.TitleTop), BackColor = Card };
        var glyph = new Glyph { Kind = kind, Size = new Size(UiLayout.GlyphSize, UiLayout.GlyphSize), Location = new Point(card.Width - UiLayout.GlyphSize - UiLayout.Padding, UiLayout.GlyphTop), BackColor = Card };
        big = new Label { Text = "–", AutoSize = true, Font = new Font(LightFace, 30f), ForeColor = Hi, Location = new Point(UiLayout.Padding, UiLayout.BigTempTop), BackColor = Card };
        sub1 = MakeSubLabel(); sub1.Bounds = new Rectangle(UiLayout.Padding, UiLayout.Sub1Top, card.Width - 28, UiLayout.SubHeight);
        sub2 = MakeSubLabel(); sub2.Bounds = new Rectangle(UiLayout.Padding, UiLayout.Sub2Top, card.Width - 28, UiLayout.SubHeight);
        sub3 = MakeSubLabel(); sub3.Bounds = new Rectangle(UiLayout.Padding, UiLayout.Sub3Top, card.Width - 28, UiLayout.SubHeight);
        bar = new LoadBar { Height = UiLayout.BarHeight, Width = card.Width - 32, Location = new Point(UiLayout.Padding + 2, card.Height - UiLayout.BarBottom) };
        // Ring positioned directly below the temperature number, centred on the number's
        // centre line; PlaceRing derives its Y from the label's real rendered height so it
        // never overlaps or clips at any DPI scale, and Apply re-centres it on every tick.
        ring = new UsageRing { Size = new Size(UiLayout.RingSize, UiLayout.RingSize), Location = new Point(UiLayout.Padding, UiLayout.RingTop) };
        var ringRef = ring;

        card.Controls.AddRange(new Control[] { titleL, glyph, big, sub1, sub2, sub3, bar, ring });
        glyph.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        sub1.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        sub2.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        sub3.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        bar.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        ringRef.Anchor = AnchorStyles.Top;
        ringRef.BringToFront();
        // Scale the whole card interior (text, glyph, ring, bar) with its size on every resize.
        Panel cCard = card; Label cTitle = titleL, cBig = big, cS1 = sub1, cS2 = sub2, cS3 = sub3; Glyph cGlyph = glyph; LoadBar cBar = bar;
        card.SizeChanged += (s, e) => UiLayout.ScaleCard(cCard, cTitle, cGlyph, cBig, cS1, cS2, cS3, cBar, ringRef);
        UiLayout.ScaleCard(card, titleL, glyph, big, sub1, sub2, sub3, bar, ring);

        return card;
    }

    private static Label MakeSubLabel() => new() { Text = "", AutoSize = false, TextAlign = ContentAlignment.MiddleRight, Font = new Font("Segoe UI", 9f), ForeColor = Md, BackColor = Card };

    // Flips the header bar between expanded (tabs/status visible) and collapsed
    // (just the thin strip with the chevron). The choice is persisted so the app
    // reopens however the user left it. Cards reflow automatically because their
    // bounds derive from the monitor panel, which is positioned below the header.
    private void ToggleHeaderCollapse()
    {
        _headerCollapsed = !_headerCollapsed;
        _chevronBtn.SetCollapsed(_headerCollapsed);
        Settings.SetHeaderCollapsed(_headerCollapsed);
        LayoutUi();
    }

    private void LayoutUi()
    {
        if (_monitorPanel is null) return;

        int w = ClientSize.Width;
        int h = ClientSize.Height;
        int headerH = _headerCollapsed ? UiLayout.CollapsedHeaderH : UiLayout.HeaderH;

        // header (hidden while collapsed; the chevron button stays visible)
        bool hdr = !_headerCollapsed;
        _headerLine.Visible = hdr;
        _gearBtn.Visible = hdr;
        if (hdr)
        {
            _headerLine.Bounds = new Rectangle(0, headerH - 2, w, 1);
            // Gear button (settings) sits at the header's top-right.
            const int gearS = 28;
            _gearBtn.Bounds = new Rectangle(w - UiLayout.Margin - gearS, (headerH - gearS) / 2, gearS, gearS);
        }

        // chevron button: centred horizontally on the header strip in both states
        _chevronBtn.Bounds = new Rectangle((w - _chevronBtn.Width) / 2, (headerH - _chevronBtn.Height) / 2, _chevronBtn.Width, _chevronBtn.Height);

        // the card panel fills everything below the header strip
        _monitorPanel.Bounds = new Rectangle(0, headerH, w, h - headerH);
        LayoutMonitorPanel();
    }

    private void LayoutMonitorPanel()
    {
        int w = _monitorPanel.ClientSize.Width;
        int h = _monitorPanel.ClientSize.Height;
        int margin = UiLayout.Margin, footerH = UiLayout.FooterH, gap = UiLayout.Gap;

        int contentTop = 8;
        int contentBottom = h - footerH - 6;
        int contentHeight = Math.Max(160, contentBottom - contentTop);

        // The grid adapts to however many cards are in use: 1 card -> full width;
        // 2+ cards -> two columns, with rows distributed evenly down each column.
        int n = _cardOrder.Length;
        int cols = n <= 1 ? 1 : 2;
        int rows = (n + cols - 1) / cols;
        int colW = (w - margin * 2 - (cols - 1) * gap) / cols;
        int rowH = (contentHeight - (rows - 1) * gap) / rows;

        // Slot rects, filled column-first: 0 = top-left, 1 = below it, ... then the next column.
        _slotRects.Clear();
        for (int i = 0; i < n; i++)
        {
            int col = i / rows, row = i % rows;
            // The last row in each column absorbs the leftover pixels so columns stay flush.
            int hgt = row == rows - 1 ? contentHeight - row * (rowH + gap) : rowH;
            _slotRects.Add(new Rectangle(margin + col * (colW + gap), contentTop + row * (rowH + gap), colW, hgt));
        }

        // Each card occupies the slot named by the user's arrangement (_cardOrder).
        for (int i = 0; i < n; i++)
            _cards[i].Panel.Bounds = _slotRects[i];

        _footerLine.Bounds = new Rectangle(0, h - footerH, w, 1);
        _footerLeft.Location = new Point(UiLayout.Margin, h - footerH + 10);

        // Lock and "+" icons sit at the footer's bottom-right, vertically centred in the footer strip.
        const int lockS = 28;
        _lockBtn.Bounds = new Rectangle(w - UiLayout.Margin - lockS, h - footerH + (footerH - lockS) / 2, lockS, lockS);
        if (_plusBtn != null)
            _plusBtn.Bounds = new Rectangle(w - UiLayout.Margin - lockS * 2 - 6, h - footerH + (footerH - lockS) / 2, lockS, lockS);
    }

    // ---- Settings-window bridges ----
    // The options moved to the Settings window; the toggles below stay here (they own the
    // real state) and mirror the result back into the window's buttons when it is open.

    internal void ToggleRunAtStartup()
    {
        // Apply returns the real registry state after the write, so the button can never
        // drift out of sync with what Windows actually has configured.
        bool enabled = StartupEntry.Apply(!StartupEntry.IsEnabled());
        _settingsWindow?.SyncStartup(enabled);
    }

    internal void ToggleStartMinimized()
    {
        bool next = !Settings.GetStartMinimized();
        Settings.SetStartMinimized(next);
        _settingsWindow?.SyncTray(next);
    }

    internal void ToggleAlwaysOnTop()
    {
        bool next = !Settings.GetAlwaysOnTop();
        Settings.SetAlwaysOnTop(next);
        TopMost = next;
        if (next) Activate(); // bring the window forward immediately so the effect is visible
        _settingsWindow?.SyncAlwaysOnTop(next);
    }

    /// <summary>Opens (or re-raises) the Settings window and syncs its controls to current state.</summary>
    private void OpenSettings()
    {
        if (_settingsWindow is null || _settingsWindow.IsDisposed)
        {
            _settingsWindow = new SettingsWindow(this) { Owner = this };
            _settingsWindow.FormClosed += (s, e) => _settingsWindow = null;
        }
        SyncSettingsWindow();
        _settingsWindow.Show();
        _settingsWindow.BringToFront();
        _settingsWindow.Activate();
    }

    /// <summary>Pushes every persisted/in-memory setting value into the open Settings window.</summary>
    private void SyncSettingsWindow()
    {
        var w = _settingsWindow;
        if (w is null || w.IsDisposed) return;
        w.SyncUnitSelection(_tempUnit);
        w.SyncIoWindow(Settings.GetIoWindow());
        w.SyncNetWindow(Settings.GetNetWindow());
        w.SyncRecordLog(_recordLog);
        w.SyncDragLog(_dragLogEnabled);
        w.SyncStartup(StartupEntry.IsEnabled());
        w.SyncTray(Settings.GetStartMinimized());
        w.SyncAlwaysOnTop(Settings.GetAlwaysOnTop());
    }

    /// <summary>
    /// "Check for updates": asks GitHub whether the latest release tag is newer than the
    /// running app. When an update is available and the release carries a downloadable
    /// installer, offers to download and run it locally (same MessageBox style as the
    /// PawnIO driver offer). The await resumes on the UI thread (WinForms sync context),
    /// so no Invoke is needed; a guard flag ignores repeated clicks while busy.
    /// </summary>
    internal async void CheckForUpdates()
    {
        if (_checkingUpdates) return;
        _checkingUpdates = true;
        _settingsWindow?.SetUpdateBusy(true);
        try
        {
            _settingsWindow?.SetUpdateHint($"Checking GitHub for updates (running v{UpdateChecker.CurrentVersion()})\u2026");
            var result = await UpdateChecker.CheckAsync();
            _settingsWindow?.SetUpdateHint(result.Message);

            if (result.Available && result.ZipUrl != null)
            {
                var answer = MessageBox.Show(
                    result.Message + "\n\n" +
                    "Download and install it now?\n" +
                    "Orion Monitor will close itself while the installer runs, " +
                    "then reopen from the updated copy.",
                    "Update available",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question);

                if (answer == DialogResult.Yes)
                    await InstallUpdateAsync(result.ZipUrl);
            }
        }
        finally
        {
            _checkingUpdates = false;
            _settingsWindow?.SetUpdateBusy(false);
        }
    }

    /// <summary>
    /// Downloads the release .zip, extracts the setup exe, and launches it. Progress is
    /// shown on the hint line. Settings are written to disk immediately on every change,
    /// so the installer force-closing this process mid-flow loses nothing.
    /// </summary>
    private async Task InstallUpdateAsync(string zipUrl)
    {
        _settingsWindow?.SetUpdateBusy(false); // re-enable in case the window closes mid-flow
        try
        {
            _settingsWindow?.SetUpdateHint("Downloading update\u2026");
            string zip = await UpdateChecker.DownloadZipAsync(
                zipUrl,
                new Progress<int>(p => _settingsWindow?.SetUpdateHint($"Downloading update\u2026 {p}%")),
                System.Threading.CancellationToken.None);

            _settingsWindow?.SetUpdateHint("Extracting installer\u2026");
            await Task.Yield(); // let the hint repaint before the synchronous extract
            string setup = UpdateChecker.ExtractInstaller(zip);
            File.Delete(zip);

            _settingsWindow?.SetUpdateHint("Starting installer \u2014 Orion Monitor will close now.");
            await Task.Delay(400); // brief pause so the message is actually seen
            UpdateChecker.LaunchInstaller(setup);

            // The installer takes it from here (it closes running instances itself).
            Environment.Exit(0);
        }
        catch (Exception ex)
        {
            _settingsWindow?.SetUpdateHint($"Update failed: {ex.Message} \u2014 you can still install manually from the GitHub Releases page.");
            _settingsWindow?.SetUpdateBusy(false);
        }
    }

    internal void ToggleRecordLog()
    {
        _recordLog = !_recordLog;
        _settingsWindow?.SyncRecordLog(_recordLog);
        // A single marker line when enabling so the log has a clear start; disabling
        // writes nothing -- the moment it is off, the app writes no disk at all.
        if (_recordLog) WriteMarker("Record Log enabled");
    }

    internal void ToggleDragLog()
    {
        _dragLogEnabled = !_dragLogEnabled;
        _settingsWindow?.SyncDragLog(_dragLogEnabled);
        // A single marker line when enabling so the log has a clear start; disabling
        // writes nothing -- the moment it is off, the app writes no disk at all.
        if (_dragLogEnabled) DragLog("Drag Log enabled");
    }

    /// <summary>
    /// "Export Sensor Report": one click writes a plain-text file listing every sensor the
    /// running (elevated) app currently sees, so a non-technical user can share it with us and
    /// we can pinpoint the exact sensor names on their machine. It reuses the app's own live
    /// Computer instance (already admin) rather than opening a fresh non-elevated one, so the
    /// reading is reliable. Reads the current cached values (the tick refreshes them every
    /// second) instead of forcing a blocking native/WMI update on the UI thread.
    /// </summary>
    internal void ExportSensorReport()
    {
        var computer = _computer;
        if (computer is null)
        {
            MessageBox.Show(this,
                "The sensor engine is not running yet. Please try again in a few seconds.",
                "Export Sensor Report", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var sb = new System.Text.StringBuilder();
        sb.AppendLine("Orion Monitor - sensor report");
        sb.AppendLine($"Generated: {DateTime.Now:o}");
        sb.AppendLine();

        try
        {
            foreach (var hw in computer.Hardware)
            {
                sb.AppendLine($"=== {hw.HardwareType} | {hw.Name}");
                foreach (var s in hw.Sensors.OrderBy(x => x.SensorType).ThenBy(x => x.Name))
                {
                    string val;
                    try { val = s.Value?.ToString() ?? "n/a"; }
                    catch (Exception ex) { val = $"<error: {ex.Message}>"; }
                    sb.AppendLine($"    {s.SensorType,-13} {s.Name,-45} {val}");
                }
                sb.AppendLine();
            }
        }
        catch (Exception ex)
        {
            sb.AppendLine("FATAL: " + ex);
        }

        // PawnIO driver status: without it, every hardware-level reading (CPU /
        // memory temps, including the Super I/O fallback below) is unavailable.
        sb.AppendLine("PawnIO sensor driver: " + (PawnIoCheck.IsPresent() ? "present" : "MISSING — install it to enable CPU/memory temperatures"));
        sb.AppendLine();

        // Super I/O CPU-temperature fallback diagnostic. On some AMD boards (e.g. X570)
        // the CPU package temperature is exposed only via the Super I/O chip, and the
        // library's one-shot detection can miss it. This step-by-step trace shows exactly
        // where that read succeeds or fails (and which monitoring tools are running), so
        // a blank CPU card can be diagnosed without guessing.
        try
        {
            sb.Append(SuperIoCpuTemp.DiagnosticReport());
            sb.AppendLine();
        }
        catch
        {
            sb.AppendLine("(Super I/O diagnostic unavailable)");
            sb.AppendLine();
        }

        // Network adapter snapshot: which adapter the app considers active, its link speed,
        // connectivity state, and per-adapter byte counters. OS-level, so it works on any
        // system without extra drivers — useful when diagnosing a missing/glowing glyph.
        try
        {
            sb.Append(NetworkCard.DescribeNetwork());
            sb.AppendLine();
        }
        catch
        {
            sb.AppendLine("(Network diagnostic unavailable)");
            sb.AppendLine();
        }

        // Prefer the Desktop (easiest for a non-technical user to find and share); fall back
        // to %TEMP% if the Desktop path is unavailable.
        string target = string.Empty;
        try
        {
            string desktop = System.Environment.GetFolderPath(System.Environment.SpecialFolder.DesktopDirectory);
            if (!string.IsNullOrEmpty(desktop))
                target = System.IO.Path.Combine(desktop, "Orion_Sensor_Report.txt");
        }
        catch { }
        if (string.IsNullOrEmpty(target))
            target = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Orion_Sensor_Report.txt");

        try
        {
            System.IO.File.WriteAllText(target, sb.ToString());
            MessageBox.Show(this,
                "Sensor report saved to:\n\n" + target + "\n\nYou can attach or email this file.",
                "Export Sensor Report", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this,
                "Could not save the sensor report.\n\n" + ex.Message,
                "Export Sensor Report", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void WriteSensorLine(Snapshot s)
    {
        try
        {
            var dir = System.IO.Path.GetDirectoryName(_logPath);
            if (!string.IsNullOrEmpty(dir) && !System.IO.Directory.Exists(dir))
                System.IO.Directory.CreateDirectory(dir);
            RotateIfBig(_logPath, 512 * 1024);
            string line = $"{DateTime.Now:HH:mm:ss} cpu={s.CpuTemp:0.0} ram={s.RamTempMax:0.0} " +
                          $"cpuW={s.CpuPower:0.0} cpuV={s.CpuVolt:0.00} " +
                          $"cpu%={(int)Math.Round(s.CpuLoad)} ram%={(int)Math.Round(s.RamLoad)}\n";
            System.IO.File.AppendAllText(_logPath, line);
        }
        catch { /* logging must never affect the app */ }
    }

    private void WriteMarker(string msg)
    {
        try
        {
            var dir = System.IO.Path.GetDirectoryName(_logPath);
            if (!string.IsNullOrEmpty(dir) && !System.IO.Directory.Exists(dir))
                System.IO.Directory.CreateDirectory(dir);
            RotateIfBig(_logPath, 512 * 1024);
            System.IO.File.AppendAllText(_logPath, $"{DateTime.Now:HH:mm:ss} {msg}\n");
        }
        catch { }
    }

    private static void RotateIfBig(string path, long cap)
    {
        try
        {
            var fi = new FileInfo(path);
            if (!fi.Exists || fi.Length <= cap) return;
            string bak = path + ".1";
            if (File.Exists(bak)) File.Delete(bak);
            File.Move(path, bak);
        }
        catch { }
    }

    // Keeps the Settings window's unit buttons in step with the live unit (no-op when closed).
    private void UpdateUnitSelection() => _settingsWindow?.SyncUnitSelection(_tempUnit);

    /// <summary>
    /// "Restore Defaults" action: after a confirmation, resets every user customization
    /// (custom card names, temperature unit, activity graph window, record log) back to the
    /// built-in defaults and refreshes the whole UI to match.
    /// </summary>
    internal void RestoreDefaults()
    {
        var res = MessageBox.Show(this,
            "Restore default settings?\n\nThis resets your custom card names, card arrangement (including any cards you removed), temperature unit, both graph windows, and launch options to their defaults. This can't be undone.",
            "Restore Defaults", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
        if (res != DialogResult.Yes) return;

        Settings.ResetToDefaults();
        _cardOrder = Settings.GetCardOrder();
        SyncCardsToOrder();    // recreate any cards the user removed
        ResizeForCardCount();  // window height follows the restored row count
        LayoutMonitorPanel(); // snap the cards back into their default slots
        ApplyMoveModeVisuals(); // lock visuals back to the default state

        // Reflect the defaults in the in-memory UI state so the app matches immediately.
        _tempUnit = TempUnit.C;
        UpdateUnitSelection();
        SetIoWindow(300);
        SetNetWindow(300);
        if (_recordLog)
        {
            _recordLog = false;
            WriteMarker("Record Log disabled");
        }
        if (_dragLogEnabled)
        {
            _dragLogEnabled = false;
        }
        // Launch options: ResetToDefaults removes the registry Run entry and clears the
        // start-minimized flag, so the window's toggles simply reflect "off".
        _settingsWindow?.SyncRecordLog(false);
        _settingsWindow?.SyncDragLog(false);
        _settingsWindow?.SyncStartup(false);
        _settingsWindow?.SyncTray(false);

        // Snap card titles back to their hardware names and refresh the GPU/storage dropdowns.
        SetFooter();
        foreach (var g in FindCardPanels<GpuSelector>("gpu")) g.RefreshTemps();
        foreach (var d in FindCardPanels<DriveSelector>("storage")) d.RefreshTemps();

        // Re-render the latest snapshot so bars, rings, and temps stay in sync with the unit reset.
        if (_hasSnap) Apply(_lastSnap);
    }

    internal void SetTempUnit(TempUnit u)
    {
        if (_tempUnit == u) { UpdateUnitSelection(); return; }
        _tempUnit = u;
        Settings.SetTempUnit(u.ToString()); // persist the user's choice across launches
        UpdateUnitSelection();
        if (_hasSnap) Apply(_lastSnap);
        foreach (var d in FindCardPanels<DriveSelector>("storage")) d.RefreshTemps();
    }

    // Storage activity-graph window length (seconds). Applied live to the storage chart
    // and persisted; the Settings window mirrors it while open. Network graphs have their
    // own independent window (SetNetWindow).
    internal void SetIoWindow(int seconds)
    {
        foreach (var d in FindCardPanels<DriveSelector>("storage")) d.SetGraphWindow(seconds);
        Settings.SetIoWindow(seconds);
        _settingsWindow?.SyncIoWindow(seconds);
    }

    // Network traffic-graph window length (seconds). Independent of the storage window;
    // Settings.SetNetWindow clamps it to 5-300 s and persists it.
    internal void SetNetWindow(int seconds)
    {
        foreach (var n in FindCardPanels<NetworkCard>("net")) n.SetGraphWindow(seconds);
        Settings.SetNetWindow(seconds);
        _settingsWindow?.SyncNetWindow(seconds);
    }

    // ---------------- dynamic cards: add / remove / resize ----------------

    // Card lookup helpers. Duplicate cards are allowed, so a type id is not unique:
    // FindCard returns the first match (one-off uses), while FindCards/FindCardPanels
    // return every card of that type (live sensor updates must reach ALL duplicates).
    private CardEntry? FindCard(string id)
    {
        foreach (var e in _cards) if (string.Equals(e.Id, id, StringComparison.Ordinal)) return e;
        return null;
    }
    private List<CardEntry> FindCards(string id)
    {
        var list = new List<CardEntry>();
        foreach (var e in _cards) if (string.Equals(e.Id, id, StringComparison.Ordinal)) list.Add(e);
        return list;
    }
    private T? FindCardPanel<T>(string id) where T : CardPanel => FindCard(id)?.Panel as T;
    private IEnumerable<T> FindCardPanels<T>(string id) where T : CardPanel => FindCards(id).Select(e => e.Panel).OfType<T>();

    private CardEntry CreateCardEntry(string id) => id switch
    {
        "cpu" => CreateBasicCard("cpu", GlyphKind.Cpu),
        "cpucore" => CreateSelectorCard(new CpuCoreCard(), "cpucore"),
        "ram" => CreateBasicCard("ram", GlyphKind.Ram),
        "gpu" => CreateSelectorCard(new GpuSelector(), "gpu"),
        "storage" => CreateSelectorCard(new DriveSelector(), "storage"),
        "health" => CreateSelectorCard(new HealthCard(), "health"),
        "net" => CreateSelectorCard(new NetworkCard(), "net"),
        _ => throw new ArgumentOutOfRangeException(nameof(id), id, "Unknown card id")
    };

    /// <summary>The simple line-art cards (CPU / RAM): text, glyph, temperature bar, and
    /// usage ring, wired through the shared ScaleCard resize pass.</summary>
    private CardEntry CreateBasicCard(string id, GlyphKind kind)
    {
        var entry = new CardEntry();
        entry.Panel = MakeCard(id, kind, out Label titleL, out Label big, out Label sub1, out Label sub2, out Label sub3, out LoadBar bar, out UsageRing ring);
        entry.Title = titleL; entry.Big = big; entry.Sub1 = sub1; entry.Sub2 = sub2; entry.Sub3 = sub3;
        entry.Bar = bar; entry.Ring = ring;
        // Right-click the title to rename it; the name is remembered across launches.
        titleL.MouseClick += (s, e) => { if (e.Button == MouseButtons.Right) RenameCardTitle(titleL, id, titleL.Text, n => titleL.Text = n); };
        return entry;
    }

    /// <summary>The selector cards (GPU / storage drive): they own their internals, so
    /// only the bar and ring are registered for the shared animation pass.</summary>
    private CardEntry CreateSelectorCard(CardPanel panel, string id)
    {
        var entry = new CardEntry { Panel = panel };
        switch (panel)
        {
            case GpuSelector g:
                entry.Bar = g.GetBar();
                entry.Ring = g.GetRing();
                g.RenameRequested += () => RenameDevice(g.Picker, g.SelectedRealName, "gpu", g.SelectedDisplayName(), g.RefreshTemps);
                if (_computer != null) g.Populate(_computer.Hardware);
                break;
            case DriveSelector d:
                entry.Bar = d.GetBar();
                entry.Ring = d.GetRing();
                d.RenameRequested += () => RenameDevice(d.Picker, d.SelectedRealName, "storage", d.SelectedDisplayName(), d.RefreshTemps);
                if (_computer != null) d.Populate(_computer.Hardware);
                break;
            case HealthCard hc:
                entry.Ring = hc.GetRing(); // no temperature bar — the health ring is this card's gauge
                hc.Populate();
                break;
            case CpuCoreCard cc:
                entry.Title = cc.TitleLabel;
                entry.Ring = cc.GetRing(); // average-load ring gauge
                entry.Strip = cc.GetStrip(); // per-core utilisation strip
                cc.TitleLabel.MouseClick += (s, e) => { if (e.Button == MouseButtons.Right) { cc.UserRenamed = true; RenameCardTitle(cc.TitleLabel, id, cc.TitleLabel.Text, n => cc.TitleLabel.Text = n); } };
                break;
            case NetworkCard:
                break; // no bar or ring — the network card paints its own glyph, metrics, and graph
        }
        return entry;
    }

    private void CreateAndRegisterCard(string id)
    {
        CardEntry entry = CreateCardEntry(id);
        entry.Id = id;
        _cards.Add(entry); // _cards stays index-aligned with _cardOrder
        _monitorPanel.Controls.Add(entry.Panel);
        AttachCloseButton(entry);
    }

    /// <summary>Attaches the circled-X remove button (visible only in move mode) and keeps
    /// it pinned to the card's upper-right corner through every resize.</summary>
    private void AttachCloseButton(CardEntry entry)
    {
        var x = new CloseCircleButton(() => RemoveCard(entry));
        entry.CloseBtn = x;
        entry.Panel.Controls.Add(x);
        x.BringToFront();
        entry.Panel.SizeChanged += (s, e) => PositionCloseButton(entry);
        PositionCloseButton(entry);
    }

    private static void PositionCloseButton(CardEntry entry)
    {
        if (entry.CloseBtn == null) return;
        int s = entry.CloseBtn.Width;
        entry.CloseBtn.Bounds = new Rectangle(entry.Panel.ClientSize.Width - s - 6, 6, s, s);
    }

    private void AddCard(string id)
    {
        // Duplicates are allowed: the same card type may appear more than once
        // (e.g. two storage cards, each showing a different drive).
        CreateAndRegisterCard(id);
        _cardOrder = _cardOrder.Concat(new[] { id }).ToArray();
        Settings.SetCardOrder(_cardOrder);
        ResizeForCardCount();
        LayoutMonitorPanel();
        ApplyMoveModeVisuals();
        if (_computer != null) SetFooter();
    }

    private void RemoveCard(CardEntry entry)
    {
        if (_cardOrder.Length <= 1) return; // the last card can never be removed
        int idx = _cards.IndexOf(entry);   // reference equality: CardEntry doesn't override Equals
        if (idx < 0) return;               // already removed
        CancelDrag(); // defensive: the card being removed may be mid-drag
        _cards.RemoveAt(idx);
        _monitorPanel.Controls.Remove(entry.Panel);
        entry.Panel.Dispose();
        _cardOrder = _cardOrder.Where((_, i) => i != idx).ToArray();
        Settings.SetCardOrder(_cardOrder);
        ResizeForCardCount();
        LayoutMonitorPanel();
        ApplyMoveModeVisuals();
    }

    /// <summary>Makes the live card set match the given order: removes unlisted cards and
    /// recreates any that are missing. Used by Restore Defaults.</summary>
    private void SyncCardsToOrder()
    {
        // Rebuild from scratch so the live cards match _cardOrder exactly, duplicates
        // included: index i of _cards always pairs with _cardOrder[i].
        foreach (CardEntry e in _cards)
        {
            _monitorPanel.Controls.Remove(e.Panel);
            e.Panel.Dispose();
        }
        _cards.Clear();
        foreach (string id in _cardOrder) CreateAndRegisterCard(id);
    }

    /// <summary>Grows/shrinks the window by whole row pitches so the card grid keeps its
    /// standard proportions when cards are added or removed (height stays within the
    /// 600px default; MinimumSize still governs the user's own resizing).</summary>
    private void ResizeForCardCount()
    {
        int n = _cardOrder.Length;
        int cols = n <= 1 ? 1 : 2;
        int rows = (n + cols - 1) / cols;
        if (rows == _displayRows) return;
        int deltaRows = rows - _displayRows;
        _displayRows = rows;
        int targetH = Math.Max(300, ClientSize.Height + deltaRows * _rowPitch);
        MinimumSize = new Size(MinimumSize.Width, Math.Min(targetH, 600));
        ClientSize = new Size(ClientSize.Width, targetH);
    }

    /// <summary>Card types grouped by hardware family for the nested "+" menu: a small
    /// dimmed heading row per family, with that family's cards listed beneath it.
    /// Order here is the order shown in the menu.</summary>
    private static readonly (string Heading, (string Id, string Label)[] Items)[] CardGroups =
    {
        ("CPU",        new[] { ("cpu", "CPU Temp"), ("cpucore", "CPU Cores") }),
        ("GPU",        new[] { ("gpu", "GPU Temp") }),
        ("MEMORY",     new[] { ("ram", "RAM Temp") }),
        ("STORAGE",    new[] { ("storage", "Storage Temp"), ("health", "Drive Health") }),
        ("NETWORK",    new[] { ("net", "Network") }),
        ("SYS TRAY",   new[] { ("cpu", "CPU Sys Tray"), ("gpu", "GPU Sys Tray") }),
    };

    /// <summary>Flat list of every addable card type (derived from <see cref="CardGroups"/>).
    /// Used by the QA hook validation; the menu itself renders the grouped view.</summary>
    private static readonly (string Id, string Label)[] CardTypes =
        Array.ConvertAll(CardGroups, g => g.Items).SelectMany(items => items).ToArray();

    /// <summary>The menu shown by the footer "+" button: a nested list — dimmed, non-
    /// interactive heading rows group cards by hardware family, with the clickable cards
    /// indented beneath them. Duplicates are allowed; tray entries dim while live.
    /// Only reachable while the app is unlocked.</summary>
    private Form? _addMenuForm;

    /// <summary>QA hook: the live add-card menu form, or null when closed.</summary>
    internal Form? AddMenuFormForTest => _addMenuForm;

    /// <summary>QA hook: opens the add-card menu on demand (must be unlocked).</summary>
    internal void OpenAddCardMenuForTest() => ShowAddCardMenu();

    private void ShowAddCardMenu()
    {
        if (_addMenuOpen || !_moveMode) return;
        _addMenuOpen = true;
        try
        {
            // ONE rounded surface, same pattern as CardPanel: the form's own Region is the
            // curved boundary, and a 1px Line-coloured border is painted along the same path
            // in the form's Paint handler. No square inner layers, so the curved corner is
            // the final visual containment at every corner.
            const int rowH = 30, headH = 24, groupGap = 6;

            // Total height: per group — one heading row + its item rows, plus a small gap
            // between groups. Computed from the group table so the menu stays in sync
            // automatically if groups are ever added or removed.
            int contentH = groupGap;
            foreach (var grp in CardGroups) contentH += headH + grp.Items.Length * rowH + groupGap;

            var face = Theme.Surface;
            var form = new Form
            {
                FormBorderStyle = FormBorderStyle.None,
                StartPosition = FormStartPosition.Manual,
                ShowInTaskbar = false,
                TopMost = true,
                BackColor = face,
                Size = new Size(176, contentH)
            };
            var regionRect = new Rectangle(Point.Empty, form.Size);
            regionRect.Inflate(2, 2); // slightly larger than the painted shape, so the AA edge isn't hard-clipped
            using (var path = CardPanel.RoundedRect(regionRect, UiLayout.CardRadius + 2f))
                form.Region = new Region(path);
            form.Paint += (s, e) =>
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                var b = form.ClientRectangle;
                b.Inflate(-1, -1);
                using var path = CardPanel.RoundedRect(b, UiLayout.CardRadius);
                var pen = Gfx.Pen(Line, 1f);
                e.Graphics.DrawPath(pen, path);
            };
            _addMenuForm = form;

            bool closed = false;
            Action close = () => { if (!closed) { closed = true; form.Close(); } };
            form.FormClosed += (s, e) => _addMenuForm = null;
            form.Deactivate += (s, e) => close();
            form.KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) close(); };

            // Build rows top-down, tracking rowY as we go. Headings are dimmed, smaller and
            // inert (no hover, default cursor) so they read clearly as grouping, not items;
            // card rows are indented beneath their heading and keep the hover/click feel.
            int rowY = 2;

            void AddHeading(string text)
            {
                var h = new Label
                {
                    Text = text,
                    AutoSize = false,
                    Bounds = new Rectangle(2, rowY, form.Width - 4, headH),
                    TextAlign = ContentAlignment.MiddleLeft,
                    Padding = new Padding(10, 0, 0, 0),
                    Font = new Font("Segoe UI", 7.5f),
                    ForeColor = Theme.Lo,
                    BackColor = face
                };
                form.Controls.Add(h);
                rowY += headH;
            }

            void AddCardRow(string label, Action onClick)
            {
                // Card rows are always clickable — duplicates are allowed. Rows are inset 2px
                // so the painted border line stays visible around the whole list.
                var item = new Label
                {
                    Text = label,
                    AutoSize = false,
                    Bounds = new Rectangle(2, rowY, form.Width - 4, rowH),
                    TextAlign = ContentAlignment.MiddleLeft,
                    Padding = new Padding(22, 0, 0, 0),
                    Font = new Font("Segoe UI", 9f),
                    ForeColor = Theme.Hi,
                    BackColor = face,
                    Cursor = Cursors.Hand
                };
                item.MouseEnter += (s, e) => item.BackColor = Theme.Hover;
                item.MouseLeave += (s, e) => item.BackColor = face;
                item.Click += (s, e) => { onClick(); close(); };
                form.Controls.Add(item);
                rowY += rowH;
            }

            void AddTrayRow(string label, TempTrayIcon? icon)
            {
                // Tray rows: "add" means putting a removed icon back in the tray. While an
                // icon is live the row is dimmed and inert; removal happens via the icon's
                // own right-click menu ("Remove from System Tray").
                bool live = icon != null && !icon.Removed;
                var item = new Label
                {
                    Text = label,
                    AutoSize = false,
                    Bounds = new Rectangle(2, rowY, form.Width - 4, rowH),
                    TextAlign = ContentAlignment.MiddleLeft,
                    Padding = new Padding(22, 0, 0, 0),
                    Font = new Font("Segoe UI", 9f),
                    ForeColor = live ? Theme.Lo : Theme.Hi,
                    BackColor = face,
                    Cursor = live ? Cursors.Default : Cursors.Hand
                };
                if (!live)
                {
                    item.MouseEnter += (s, e) => item.BackColor = Theme.Hover;
                    item.MouseLeave += (s, e) => item.BackColor = face;
                    item.Click += (s, e) => { icon?.Restore(); close(); };
                }
                form.Controls.Add(item);
                rowY += rowH;
            }

            // The flat CardTypes list feeds the QA hook; the menu renders the grouped view.
            // Tray rows come from the live instance fields, matched by id against the group.
            foreach (var (heading, items) in CardGroups)
            {
                AddHeading(heading);
                foreach (var (id, label) in items)
                {
                    if (id == "cpu" && heading == "SYS TRAY") AddTrayRow(label, _cpuTray);
                    else if (id == "gpu" && heading == "SYS TRAY") AddTrayRow(label, _gpuTray);
                    else AddCardRow(label, () => AddCard(id));
                }
            }

            // Position: right edge aligned under the "+" button, opening downward; flips
            // above the button if it would overflow the bottom of the monitor.
            Point sp = _plusBtn.PointToScreen(Point.Empty);
            int fh = form.Height;
            int y = sp.Y + _plusBtn.Height + 4;
            var wa = Screen.FromPoint(sp).WorkingArea;
            if (y + fh > wa.Bottom) y = sp.Y - fh - 4;
            form.Location = new Point(sp.X + _plusBtn.Width - form.Width, y);
            form.Show();
            form.Activate(); // take focus so clicking away raises Deactivate and closes the menu
        }
        finally
        {
            _addMenuOpen = false;
        }
    }

    internal static Icon? LoadIcon()
    {
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            string? name = asm.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith(".ico", StringComparison.OrdinalIgnoreCase));
            if (name != null)
            {
                using var stream = asm.GetManifestResourceStream(name);
                if (stream != null) return new Icon(stream);
            }
        }
        catch { }
        return null;
    }

    // ---------------- rename card titles (right-click) ----------------

    private void RenameCardTitle(Control anchor, string key, string current, Action<string> apply)
    {
        string? result = RenamePrompt(anchor, current);
        if (result == null) return;
        Settings.Set(key, result);
        apply(result);
    }

    private void RenameDevice(Control anchor, string? realName, string prefix, string current, Action refresh)
    {
        if (string.IsNullOrEmpty(realName)) return;
        string key = prefix + "::" + realName;
        string? result = RenamePrompt(anchor, current);
        if (result == null) return;
        Settings.Set(key, result);
        refresh();
    }

    // A compact, on-theme inline editor anchored just below the title.
    // Enter commits, Esc cancels, clicking away commits if the text changed.
    private string? RenamePrompt(Control anchor, string current)
    {
        string? result = null;
        bool decided = false;

        int w = Math.Max(180, anchor.Width);
        var form = new Form
        {
            FormBorderStyle = FormBorderStyle.None,
            StartPosition = FormStartPosition.Manual,
            ShowInTaskbar = false,
            TopMost = true,
            BackColor = Theme.Surface,
            Size = new Size(w + 2, 36)
        };
        var border = new Panel { Dock = DockStyle.Fill, BackColor = Line, Padding = new Padding(1) };
        var box = new TextBox
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Input,
            ForeColor = Hi,
            BorderStyle = BorderStyle.None,
            Font = new Font("Segoe UI", 9f),
            Text = current
        };
        border.Controls.Add(box);
        form.Controls.Add(border);
        form.Location = anchor.PointToScreen(new Point(0, anchor.Height + 3));

        Action<bool> finish = commit =>
        {
            if (decided) return;
            decided = true;
            if (commit)
            {
                string t = box.Text.Trim();
                result = (!string.IsNullOrWhiteSpace(t) && t != current.Trim()) ? t : null;
            }
            form.Close();
        };

        box.KeyDown += (s, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; finish(true); }
            else if (e.KeyCode == Keys.Escape) finish(false);
        };

        form.Shown += (s, e) => { box.Focus(); box.SelectAll(); };
        form.ShowDialog(this);
        return result;
    }
}
