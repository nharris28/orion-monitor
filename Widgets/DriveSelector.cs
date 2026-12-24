using System.Drawing;
using System.Windows.Forms;
using LibreHardwareMonitor.Hardware;

namespace HwMonitor;

/// <summary>
/// Storage card: a title dropdown that lists every drive, with the selected drive
/// pinned to the top. Shows live temperature and a read/write readout.
/// </summary>
internal sealed class DriveSelector : CardPanel, IFetchable, IDeviceCard
{
    private TitleDropdown _picker = null!;
    private Glyph _glyph = null!;
    private Label _bigTemp = null!;
    private Label _io = null!;
    private LoadBar _bar = null!;
    private UsageRing _ring = null!;
    private IoGraph _graph = null!;
    private LegendDot _readDot = null!;
    private LegendDot _writeDot = null!;
    private List<IHardware> _drives = new(); // replaced, never edited: the poll thread may be reading it
    private string? _preferred;

    public TitleDropdown Picker => _picker;
    public LoadBar GetBar() => _bar;
    public UsageRing GetRing() => _ring;
    /// <summary>Sets the read/write graph window length (seconds), applied live.</summary>
    public void SetGraphWindow(int seconds) => _graph.WindowSeconds = seconds;
    private IHardware? Selected =>
        _picker.SelectedIndex >= 0 && _picker.SelectedIndex < _drives.Count ? _drives[_picker.SelectedIndex] : null;
    public string? SelectedRealName => Selected?.Name;
    public string SelectedDisplayName() => Selected is { } d ? LabelOf(d) : "";
    private static string LabelOf(IHardware d) => DeviceList.Label("storage", d.Name, CleanName);

    public event Action? DeviceChanged;
    public void PreferDevice(string? key) => _preferred = key;
    public string DeviceKey => Selected is { } d ? KeyOf(d) : _preferred ?? "";
    private static string KeyOf(IHardware d) => DeviceList.Key(d.Name, d.Identifier);
    public event Action? RenameRequested
    {
        add { _picker.RenameRequested += value; }
        remove { _picker.RenameRequested -= value; }
    }

    public DriveSelector()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        // BackColor stays Theme.Bg (set by the CardPanel base) so the background-erase pass
        // can't leave a band of it outside the border at the rounded corners.
        Size = new Size(360, 210); // build at the standard card size so the bar's anchor math matches the other cards

        _picker = new TitleDropdown { Location = new Point(UiLayout.Padding, UiLayout.TitleTop), Width = 200, Height = 20 };
        _picker.Picked += OnPicked;
        Controls.Add(_picker);

        _glyph = new Glyph { Kind = GlyphKind.Drive, Size = new Size(UiLayout.DriveGlyphW, UiLayout.GlyphSize), BackColor = Theme.Card, Location = new Point(100, UiLayout.GlyphTop) };
        Controls.Add(_glyph);

        // Bottom bar, created exactly like the other cards so it resizes identically.
        _bar = new LoadBar { Height = UiLayout.BarHeight, Width = Width - 32, Location = new Point(UiLayout.Padding + 2, Height - UiLayout.BarBottom) };
        Controls.Add(_bar);
        _bar.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;

        _ring = new UsageRing { Size = new Size(UiLayout.RingSize, UiLayout.RingSize), Location = new Point(UiLayout.Padding, UiLayout.RingTop) };
        Controls.Add(_ring);
        _ring.Anchor = AnchorStyles.Top;
        _ring.BringToFront();

        // Live read/write activity chart. NB: WinForms z-order puts EARLIER-added controls
        // IN FRONT of later ones, so the graph must be explicitly sent to the back after
        // the text labels are added (see _io.BringToFront below) — otherwise this opaque
        // panel paints over the second read/write line. Relayout positions it right of the ring.
        _graph = new IoGraph { BackColor = Theme.Card };
        Controls.Add(_graph);

        _bigTemp = new Label { Text = "–", AutoSize = true, Font = new Font(Theme.LightFace, Theme.BigTempPt), ForeColor = Theme.Hi, BackColor = Theme.Card, Location = new Point(UiLayout.Padding, UiLayout.BigTempTop) };
        Controls.Add(_bigTemp);
        _ring.BringToFront();

        // AutoSize (not a fixed box) so the two read/write lines always fit at any DPI scale.
        _io = new Label { Text = "read –\nwrite –", AutoSize = true, Font = new Font("Segoe UI", 9f), ForeColor = Theme.Md, BackColor = Theme.Card };
        Controls.Add(_io);
        _io.BringToFront();   // sit above the opaque activity graph so BOTH lines render
        int ioW = _io.PreferredWidth > 0 ? _io.PreferredWidth : 60;
        _io.Location = new Point(Width - UiLayout.Padding - ioW, UiLayout.GlyphTop + UiLayout.GlyphSize + 4);
        _io.Anchor = AnchorStyles.Top | AnchorStyles.Right;

        // Colored legend dots (read = cyan, write = amber) — placed just left of the
        // "read"/"write" words in AlignDots. Added last + brought to front so they sit on top.
        _readDot = new LegendDot(IoGraph.ReadColor);
        _writeDot = new LegendDot(IoGraph.WriteColor);
        Controls.Add(_readDot);
        Controls.Add(_writeDot);
        _readDot.BringToFront();
        _writeDot.BringToFront();

        // Help-mode tooltips (hidden until the header's "?" turns help mode on).
        HelpTips.Register(_glyph, "Storage drive");
        HelpTips.Register(_ring, "Drive space used (percentage of capacity)");
        HelpTips.Register(_bar, "Drive temperature (0–100 °C scale)");
        HelpTips.Register(_graph, "Live read/write activity over the selected time window");

        SizeChanged += (s, e) => Relayout();
        Relayout();
    }

    internal void Relayout()
    {
        int w = ClientSize.Width;
        int h = ClientSize.Height;
        float s = CardScale.Factor(w, h);
        int pad = CardScale.L(UiLayout.Padding, s);
        var f = ScaledFonts.Get(s);

        _picker.Font = f.Title;
        _picker.Bounds = new Rectangle(pad, CardScale.L(UiLayout.TitleTop, s), Math.Max(120, w - CardScale.L(UiLayout.DriveGlyphW, s) - CardScale.L(40, s)), UiLayout.TitleBandH(s, f.Title));

        int ggw = CardScale.L(UiLayout.DriveGlyphW, s);
        int ggh = CardScale.L(UiLayout.GlyphSize, s);
        _glyph.Size = new Size(ggw, ggh);
        _glyph.Location = new Point(w - ggw - pad, CardScale.L(UiLayout.GlyphTop, s));

        // Bottom bar, sized exactly like the other cards so its height matches at every DPI
        // (previously it kept a fixed 12px anchor and looked thinner than the CPU/RAM/GPU bars).
        int bh = CardScale.L(UiLayout.BarHeight, s);
        _bar.Bounds = new Rectangle(pad + 2, h - CardScale.L(8, s) - bh, w - (pad + 2) * 2, bh);

        UiLayout.PlaceGauge(_bigTemp, _ring, _picker.Bottom, _bar, s, pad);

        // _io is AutoSize + anchored Top|Right, so it tracks its right edge and fits any DPI automatically.
        _io.Font = f.Sub;
        _io.Location = new Point(w - pad - _io.PreferredWidth, CardScale.L(UiLayout.GlyphTop + UiLayout.GlyphSize + 4, s));

        AlignDots();
        _graph.Bounds = GraphArea(s, pad);
        _graph.Visible = !_graph.Bounds.IsEmpty; // no room: hide rather than clip or overlap
    }

    private const int UnderTextMinH = 30; // least useful graph height below the read/write text

    /// <summary>Where the graph goes: right of the ring and under the read/write text, or, on
    /// a card too short for that, between the temperature and the text. Neither can touch the
    /// text. Empty when there is no room to draw.</summary>
    private Rectangle GraphArea(float s, int pad)
    {
        int gap = CardScale.L(8, s);
        int right = ClientSize.Width - pad, bottom = _bar.Top - gap;
        // Room for the longest rate, so the graph doesn't resize as the numbers change.
        int textW = TextRenderer.MeasureText(IoLine(999_900_000f, 999_900_000f, true), _io.Font).Width + (_io.Left - _readDot.Left);

        int underTop = Math.Max(_ring.Top, _io.Bottom + CardScale.L(4, s));
        int left = _ring.Right + gap;
        var under = Rectangle.FromLTRB(left, underTop, Math.Max(left, right), Math.Max(underTop, bottom));
        int besideTop = _picker.Bottom + CardScale.L(4, s);
        int besideLeft = Math.Max(left, pad + TextRenderer.MeasureText(MainForm.WidestTemp, _bigTemp.Font).Width + gap);
        var beside = Rectangle.FromLTRB(besideLeft, besideTop, Math.Max(besideLeft, right - textW - gap), Math.Max(besideTop, bottom));

        var best = under.Height >= CardScale.L(UnderTextMinH, s) ? under : beside;
        return best.Width >= IoGraph.MinPaintW && best.Height >= IoGraph.MinPaintH ? best : Rectangle.Empty;
    }

    /// <summary>Places the read/write legend dots just left of their words, vertically
    /// centred on the matching line of the auto-sized two-line readout label.</summary>
    private void AlignDots()
    {
        float s = CardScale.Factor(ClientSize.Width, ClientSize.Height);
        int gap = CardScale.L(5, s);
        int d = CardScale.L(7, s);
        int x = _io.Left - d - gap;
        int line = _io.Height / 4;                       // two-line label: read ~25%, write ~75%
        _readDot.Bounds = new Rectangle(x, _io.Top + line - d / 2, d, d);
        _writeDot.Bounds = new Rectangle(x, _io.Top + 3 * line - d / 2, d, d);
    }

    public void Populate(IEnumerable<IHardware> hardware)
    {
        // Largest first, then the remembered drive (if any) on top: index 0 is the selection.
        var found = hardware.Where(h => h.HardwareType == HardwareType.Storage).OrderByDescending(CapacityOf).ToList();
        _drives = DeviceList.Promote(found, _preferred, KeyOf);
        _picker.SetItems(BuildItems(), _drives.Count > 0 ? 0 : -1);
        _graph.Clear();
        UpdateInfo();
    }

    /// <summary>The physical drive behind a sensor device, or null if it exposes none.</summary>
    private static DiskInfoToolkit.Storage? PhysicalOf(IHardware d) =>
        (d as LibreHardwareMonitor.Hardware.Storage.StorageDevice)?.Storage;

    private static ulong CapacityOf(IHardware d) => PhysicalOf(d)?.TotalSize ?? 0;

    private List<string> BuildItems() => _drives.Select(LabelOf).ToList();

    // Populates the selector with sample drives for the --render visual-QA path.
    internal void DemoPopulate()
    {
        _drives = new List<IHardware>();
        _picker.SetItems(new[] { "Samsung SSD 990 PRO 4TB", "NVMe SK hynix 256GB", "Samsung SSD 870 EVO 2TB" }.Select(CleanName).ToList(), 0);
        _ring.Value = 0.63f;
        _bigTemp.Text = MainForm.TempStr(29);
        _io.Text = "read   12 MB/s\nwrite   3 MB/s";
        _bar.Value = MainForm.TempBarValue(29, 100);
        // Seed the activity graph with a wavy sample trace so the --render QA path shows it.
        for (int i = 0; i < 24; i++)
        {
            float t = i / 23f;
            _graph.Push(28e6f * (0.35f + 0.65f * (float)Math.Abs(Math.Sin(t * Math.PI * 2.0))),
                        5e6f * (0.30f + 0.70f * (float)Math.Abs(Math.Cos(t * Math.PI * 2.0))));
        }
        Relayout();
    }

    private void OnPicked(int index)
    {
        _drives = DeviceList.Promote(_drives, index);
        _picker.SetItems(BuildItems(), 0);
        Fetch(); // sync the ring to the newly selected drive (user-initiated, one-shot)
        _graph.Clear();
        UpdateInfo();
        DeviceChanged?.Invoke();
    }

    // UI-thread entry point (kept for one-shot callers, e.g. the temperature-unit change):
    // composes the two-phase pipeline used by MainForm's polling loop.
    public void RefreshTemps() { Fetch(); ApplyFetch(); }

    /// <summary>Fetch phase — runs on the MainForm poll (background) thread. Pre-computes
    /// the DriveInfo-backed used-space fraction for the usage ring so the UI thread never
    /// queries volumes. The SelectedIndex read is a plain int field read; safe cross-thread.</summary>
    private float _pendUsedFrac = -1f; // below 0 = the drive doesn't report it
    public void Fetch()
    {
        var drives = _drives; // one snapshot: the UI thread may swap the list at any moment
        int idx = _picker.SelectedIndex;
        _pendUsedFrac = idx >= 0 && idx < drives.Count ? UsedFraction(drives[idx]) ?? -1f : -1f;
    }

    /// <summary>Apply phase — UI thread. Re-renders the drive menu labels and the big
    /// readout from pre-fetched values.</summary>
    public void ApplyFetch(int samples = 0)
    {
        int sel = _picker.SelectedIndex;
        _picker.SetItems(BuildItems(), sel);
        UpdateInfo(samples);
    }

    private void UpdateInfo(int samples = 0)
    {
        if (_picker.SelectedIndex < 0 || _picker.SelectedIndex >= _drives.Count)
        {
            _bigTemp.Text = "–";
            _io.Text = IoLine(-1f, -1f, throughput: false);
            _bar.Value = 0;
            _ring.SetReading(null);
            return;
        }

        var d = _drives[_picker.SelectedIndex];
        float temp = ReadTemp(d) ?? -1f;
        _bigTemp.Text = temp >= 0f ? MainForm.TempStr(temp) : "n/a";
        var io = ReadIo(d);
        _io.Text = IoLine(io.read, io.write, io.throughput);
        _bar.Value = MainForm.TempBarValue(temp, 100);
        _ring.SetReading(_pendUsedFrac >= 0f ? _pendUsedFrac : null); // pre-fetched on the poll thread (audit #2: UI-thread I/O)
        // The label and the graph share the read.
        _graph.Push(io.read, io.write, samples);
        UiLayout.PlaceRing(_ring, _bigTemp, _bar, CardScale.Factor(ClientSize.Width, ClientSize.Height));
        AlignDots();
    }

    /// <summary>First live temperature (°C), skipping threshold sensors such as "Critical
    /// Temperature 84"; null when the drive doesn't report one.</summary>
    internal static float? ReadTemp(IHardware d)
    {
        foreach (var sensor in d.Sensors)
            if (sensor.SensorType == SensorType.Temperature && sensor.Value is > 0f and var v && !MainForm.IsLimitName(sensor.Name ?? ""))
                return v;
        return null;
    }

    /// <summary>Live read/write in bytes per second, or null when the drive reports activity only.</summary>
    internal static (float read, float write)? ReadRates(IHardware d) =>
        ReadIo(d) is { throughput: true } io ? (io.read, io.write) : null;

    /// <summary>SMART life remaining in percent, or null when the drive doesn't report it.</summary>
    internal static int? ReadHealth(IHardware d) => SmartHealth.LifePercent(PhysicalOf(d)?.Smart);

    /// <summary>Fraction (0..1) of the drive that is used, or null when it isn't known. Only
    /// ever this drive's own data: its "Used Space" sensor, or the volumes on its partitions.</summary>
    internal static float? UsedFraction(IHardware d)
    {
        foreach (var s in d.Sensors)
            if ((s.Name ?? "").Contains("Used Space", StringComparison.OrdinalIgnoreCase) && s.Value is float percent)
                return Percent.ToFraction(percent);

        var partitions = PhysicalOf(d)?.Partitions;
        if (partitions is null) return null;
        double total = 0, used = 0;
        foreach (var partition in partitions.ToArray())
        {
            if (partition.DriveLetter is not char letter) continue;
            try
            {
                var volume = new System.IO.DriveInfo(letter.ToString());
                if (!volume.IsReady) continue;
                total += volume.TotalSize;
                used += volume.TotalSize - volume.TotalFreeSpace;
            }
            catch { /* the volume went away or is locked: count the others */ }
        }
        return total > 0 ? (float)(used / total) : null;
    }

    private readonly struct IoSample
    {
        public readonly float read;
        public readonly float write;
        public readonly bool throughput;   // true => values are bytes/s, false => activity %
        public IoSample(float read, float write, bool throughput) { this.read = read; this.write = write; this.throughput = throughput; }
    }

    // Reads the drive's live read/write sensors once. Prefers a real throughput (bytes/s)
    // when the driver reports one, otherwise falls back to the read/write activity %. The
    // text readout and the activity graph share these numbers (a single sensor scan per tick).
    private static IoSample ReadIo(IHardware d)
    {
        float readRate = -1f, writeRate = -1f, readAct = -1f, writeAct = -1f;
        foreach (var sensor in d.Sensors)
        {
            if (sensor.Value is not float v) continue;
            string n = sensor.Name ?? "";
            bool isRead = n.IndexOf("Read", StringComparison.OrdinalIgnoreCase) >= 0;
            bool isWrite = n.IndexOf("Write", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!isRead && !isWrite) continue;
            switch (sensor.SensorType)
            {
                case SensorType.Throughput:
                    if (isRead) readRate = v; else if (isWrite) writeRate = v;
                    break;
                case SensorType.Load:
                    if (isRead) readAct = v; else if (isWrite) writeAct = v;
                    break;
            }
        }

        if (readRate >= 0f || writeRate >= 0f)
            return new IoSample(readRate, writeRate, true);
        if (readAct >= 0f || writeAct >= 0f)
            return new IoSample(readAct, writeAct, false);
        return new IoSample(-1f, -1f, false);
    }

    private static string IoLine(float read, float write, bool throughput)
    {
        if (read < 0f && write < 0f) return "read   –\nwrite   –";
        if (throughput)
            return $"read   {IoRate(read)}\nwrite   {IoRate(write)}";
        return $"read   {IoPct(read)}\nwrite   {IoPct(write)}";
    }

    // LibreHardwareMonitor reports storage throughput in bytes/s (the WMI DiskBytesPerSec counter).
    // The unit ladder itself is shared via Layout/RateFmt.cs (DRY rule #2); this wrapper
    // only adds the drive-specific zero/negative policies.
    private static string IoRate(float bytesPerSec)
    {
        if (bytesPerSec < 0f) return "–";
        if (bytesPerSec == 0f) return "0 B/s"; // idle drives show units, not a bare zero
        return RateFmt.Axis(bytesPerSec);
    }

    private static string IoPct(float v)
    {
        double p = v <= 1.5 ? v * 100.0 : v; // sensor may report a 0..1 fraction or a 0..100 percent
        return $"{Math.Clamp(p, 0, 100):0.#}%";
    }

    /// <summary>Tidies a drive's hardware name: drops a leading "C:" or "Disk 0", nothing else.</summary>
    internal static string CleanName(string name)
    {
        name = (name ?? "").Trim();
        name = System.Text.RegularExpressions.Regex.Replace(name, @"^[A-Za-z]:\s*", "");
        name = System.Text.RegularExpressions.Regex.Replace(name, @"^\s*Disk\s*#?\d*\s*", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return string.IsNullOrEmpty(name) ? "drive" : name;
    }
}
