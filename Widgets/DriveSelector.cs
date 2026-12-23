using System.Drawing;
using System.Windows.Forms;
using LibreHardwareMonitor.Hardware;

namespace HwMonitor;

/// <summary>
/// Storage card: a title dropdown that lists every drive, with the selected drive
/// pinned to the top. Shows live temperature and a read/write readout.
/// </summary>
internal sealed class DriveSelector : CardPanel, IFetchable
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
    private readonly List<IHardware> _drives = new();

    public TitleDropdown Picker => _picker;
    public LoadBar GetBar() => _bar;
    public UsageRing GetRing() => _ring;
    /// <summary>Sets the read/write graph window length (seconds), applied live.</summary>
    public void SetGraphWindow(int seconds) => _graph.WindowSeconds = seconds;
    public string? SelectedRealName =>
        (_picker.SelectedIndex >= 0 && _picker.SelectedIndex < _drives.Count) ? _drives[_picker.SelectedIndex].Name : null;
    public string SelectedDisplayName()
    {
        if (_picker.SelectedIndex < 0 || _picker.SelectedIndex >= _drives.Count) return "";
        string real = _drives[_picker.SelectedIndex].Name;
        string? renamed = Settings.Get("storage::" + real);
        return string.IsNullOrWhiteSpace(renamed) ? CleanName(real) : renamed;
    }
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

    private void Relayout()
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

        UiLayout.FitBigTemp(_bigTemp, _picker.Bottom, _bar.Top, s, pad);
        // Ring sits directly below the temperature number at a FIXED position (card padding);
        // derived from the label's real height so it never overlaps or clips at any DPI.
        // Uses the standard RingSize so it matches the CPU/RAM/GPU gauges exactly.
        UiLayout.PlaceRing(_ring, _bigTemp, _bar, s);

        // _io is AutoSize + anchored Top|Right, so it tracks its right edge and fits any DPI automatically.
        _io.Font = f.Sub;
        _io.Location = new Point(w - pad - _io.PreferredWidth, CardScale.L(UiLayout.GlyphTop + UiLayout.GlyphSize + 4, s));

        // Activity graph: to the right of the ring, above the bar, and clear of the
        // read/write text. Derived from the already-positioned ring + bar so it can never
        // overlap them at any DPI or card size.
        int gl = _ring.Left + _ring.Width + CardScale.L(8, s);
        int gt = _ring.Top;
        int gr = w - pad;
        int gb = _bar.Top - CardScale.L(8, s);
        int gw = gr - gl, gh = gb - gt;
        if (gw >= 44 && gh >= 22)
        {
            _graph.Bounds = new Rectangle(gl, gt, gw, gh);
            _graph.Visible = true;
        }
        else
        {
            _graph.Visible = false;   // no room — hide rather than clip or overlap
        }

        AlignDots();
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
        _drives.Clear();
        // Collect each drive with a one-shot capacity estimate, then order them
        // largest volume first. Index 0 becomes the default selection, so the
        // biggest drive loads by default and the dropdown reads largest to smallest.
        var withCap = new List<(IHardware d, long cap)>();
        foreach (var d in hardware.Where(x => x.HardwareType == HardwareType.Storage))
            withCap.Add((d, DriveCapacity(d)));
        withCap.Sort((a, b) => b.cap.CompareTo(a.cap));
        foreach (var (d, _) in withCap) _drives.Add(d);

        _picker.SetItems(BuildItems(), _drives.Count > 0 ? 0 : -1);
        _graph.Clear();
        UpdateInfo();
    }

    /// <summary>Best estimate of a drive's total capacity in bytes, used to order the
    /// drive list from largest to smallest. Prefers the volume's real size (its drive
    /// letter(s)), then falls back to the capacity stated in the drive name
    /// ("256GB", "4TB"). Returns 0 when it can't be determined (sorts to the end).</summary>
    private static long DriveCapacity(IHardware d)
    {
        var letters = FindDriveLetters(d);
        if (letters.Count > 0)
        {
            try
            {
                long total = 0;
                foreach (var letter in letters)
                {
                    var di = new System.IO.DriveInfo(letter);
                    if (di.IsReady && di.TotalSize > 0) total += di.TotalSize;
                }
                if (total > 0) return total;
            }
            catch { }
        }
        var m = System.Text.RegularExpressions.Regex.Match(d.Name ?? "", @"(\d+(?:\.\d+)?)\s*(TB|GB)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (m.Success)
        {
            double gb = double.Parse(m.Groups[1].Value) * (m.Groups[2].Value.ToUpperInvariant() == "TB" ? 1000.0 : 1.0);
            return (long)(gb * 1e9);
        }
        return 0;
    }

    private List<string> BuildItems()
    {
        var list = new List<string>();
        for (int i = 0; i < _drives.Count; i++)
        {
            string real = _drives[i].Name;
            string? renamed = Settings.Get("storage::" + real);
            string label = string.IsNullOrWhiteSpace(renamed) ? CleanName(real) : renamed;
            list.Add(label);
        }
        return list;
    }

    // Populates the selector with sample drives for the --render visual-QA path.
    internal void DemoPopulate()
    {
        _drives.Clear();
        _picker.SetItems(new List<string>
        {
            "SSD 990 PRO 4TB",
            "NVMe SK hynix 256GB",
            "SSD 870 EVO 2TB"
        }, 0);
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
        if (index > 0 && index < _drives.Count)
        {
            var d = _drives[index];
            _drives.RemoveAt(index);
            _drives.Insert(0, d);
        }
        _picker.SetItems(BuildItems(), 0);
        Fetch(); // sync the ring's used-fraction to the newly selected drive (user-initiated; one-shot volume scan on the UI thread is fine here)
        _graph.Clear();
        UpdateInfo();
    }

    // UI-thread entry point (kept for one-shot callers, e.g. the temperature-unit change):
    // composes the two-phase pipeline used by MainForm's polling loop.
    public void RefreshTemps() { Fetch(); ApplyFetch(); }

    /// <summary>Fetch phase — runs on the MainForm poll (background) thread. Pre-computes
    /// the DriveInfo-backed used-space fraction for the usage ring so the UI thread never
    /// queries volumes. The SelectedIndex read is a plain int field read; safe cross-thread.</summary>
    private float _pendUsedFrac;
    public void Fetch()
    {
        int idx = _picker.SelectedIndex;
        _pendUsedFrac = idx >= 0 && idx < _drives.Count ? StorageUsedFraction(_drives[idx]) : 0f;
    }

    /// <summary>Apply phase — UI thread. Re-renders the drive menu labels and the big
    /// readout from pre-fetched values.</summary>
    public void ApplyFetch()
    {
        int sel = _picker.SelectedIndex;
        _picker.SetItems(BuildItems(), sel);
        UpdateInfo();
    }

    /// <summary>Re-anchors the usage ring under the big temperature label (fixed X at the
    /// card padding, so it never shifts as the reading changes).</summary>
    private void RepositionRing() => UiLayout.PlaceRing(_ring, _bigTemp, _bar, CardScale.Factor(ClientSize.Width, ClientSize.Height));

    public void UpdateInfo()
    {
        if (_picker.SelectedIndex < 0 || _picker.SelectedIndex >= _drives.Count)
        {
            _bigTemp.Text = "–";
            _io.Text = "select a drive";
            _bar.Value = 0;
            _ring.Value = 0;
            RepositionRing();
            return;
        }

        var d = _drives[_picker.SelectedIndex];
        float temp = -1f;
        foreach (var sensor in d.Sensors)
        {
            // First *live* temperature; skip threshold/limit sensors (e.g. "Critical Temperature 84").
            if (sensor.Value is float v && sensor.SensorType == SensorType.Temperature
                && temp < 0f && v > 0f && !MainForm.IsLimitName(sensor.Name ?? ""))
                temp = v;
        }

        _bigTemp.Text = temp >= 0f ? MainForm.TempStr(temp) : "n/a";
        var io = ReadIo(d);
        _io.Text = IoLine(io.read, io.write, io.throughput);
        _bar.Value = MainForm.TempBarValue(temp, 100);
        _ring.Value = _pendUsedFrac; // pre-fetched on the poll thread (audit #2: UI-thread I/O)
        // One sample per tick feeds the rolling activity chart (label + graph share the read).
        _graph.Push(io.read, io.write);
        RepositionRing();
        AlignDots();
    }

    /// <summary>Returns the fraction (0..1) of storage used on the selected drive.</summary>
    private static float StorageUsedFraction(IHardware d)
    {
        // 1) Preferred: the drive's own "Used Space" sensor (percentage) — the same
        //    source HWMonitor displays. Not every firmware exposes it.
        try
        {
            foreach (var s in d.Sensors)
            {
                if ((s.Name ?? "").IndexOf("Used Space", StringComparison.OrdinalIgnoreCase) >= 0
                    && s.Value is float v)
                {
                    return (float)Math.Clamp(v / 100.0, 0.0, 1.0);
                }
            }
        }
        catch { }

        // 2) Match the capacity stated in the drive name ("256GB", "4TB") to the
        //    closest Windows fixed volume — reliable when no sensor is exposed.
        if (TryCapacityFraction(d.Name ?? "", out float byCapacity))
            return byCapacity;

        // 3) In LibreHardwareMonitor, storage hardware may have child hardware (SubHardware)
        //    of type Volume whose Name contains a drive letter, either as "C:"
        //    or as "Local Disk (C:)".
        var letters = FindDriveLetters(d);
        if (letters.Count > 0)
        {
            try
            {
                double total = 0, used = 0;
                foreach (var letter in letters)
                {
                    var di = new System.IO.DriveInfo(letter);
                    if (di.IsReady && di.TotalSize > 0)
                    {
                        total += di.TotalSize;
                        used += di.TotalSize - di.TotalFreeSpace;
                    }
                }
                if (total > 0) return (float)(used / total);
            }
            catch { }
        }

        // Fallback: sum all fixed drives' used fraction
        try
        {
            double total = 0, used = 0;
            foreach (var di in GetFixedDrives())
            {
                if (!di.IsReady || di.DriveType != System.IO.DriveType.Fixed || di.TotalSize == 0) continue;
                total += di.TotalSize;
                used += di.TotalSize - di.TotalFreeSpace;
            }
            if (total > 0) return (float)(used / total);
        }
        catch { }
        return 0;
    }

    // Enumerating every drive (DriveInfo.GetDrives) touches all volumes -- including
    // disconnected and removable ones -- and ran once per tick on systems where the
    // SMART path is unavailable. The fixed-drive letter list is cached for a few
    // seconds; DriveInfo objects themselves are rebuilt per call so property reads
    // stay live. Both GetDrives() consumers below share this one source.
    private static string[] _fixedDriveLetters = Array.Empty<string>();
    private static DateTime _fixedDriveLettersAt = DateTime.MinValue;

    private static System.IO.DriveInfo[] GetFixedDrives()
    {
        if (_fixedDriveLetters.Length == 0 || (DateTime.UtcNow - _fixedDriveLettersAt).TotalSeconds >= 5)
        {
            try
            {
                _fixedDriveLetters = System.IO.DriveInfo.GetDrives()
                    .Where(d => d.IsReady && d.DriveType == System.IO.DriveType.Fixed)
                    .Select(d => d.Name)
                    .ToArray();
            }
            catch { _fixedDriveLetters = Array.Empty<string>(); }
            _fixedDriveLettersAt = DateTime.UtcNow;
        }
        var result = new List<System.IO.DriveInfo>(_fixedDriveLetters.Length);
        foreach (var letter in _fixedDriveLetters)
        {
            try
            {
                var di = new System.IO.DriveInfo(letter);
                if (di.IsReady && di.DriveType == System.IO.DriveType.Fixed) result.Add(di);
            }
            catch { /* drive vanished between refreshes; dropped until the next refresh */ }
        }
        return result.ToArray();
    }

    /// <summary>
    /// Parses the capacity out of a drive name ("256GB", "2TB", "4TB") and returns the used
    /// fraction of the closest ready fixed volume, within ~15% of that capacity.
    /// </summary>
    private static bool TryCapacityFraction(string name, out float fraction)
    {
        fraction = 0f;
        var m = System.Text.RegularExpressions.Regex.Match(name ?? "", "(\\d+(?:\\.\\d+)?)\\s*(TB|GB)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (!m.Success) return false;
        double gb = double.Parse(m.Groups[1].Value) * (m.Groups[2].Value.ToUpperInvariant() == "TB" ? 1000.0 : 1.0);

        DriveInfo? best = null;
        double bestDiff = double.MaxValue;
        foreach (var di in GetFixedDrives())
        {
            if (!di.IsReady || di.DriveType != System.IO.DriveType.Fixed || di.TotalSize <= 0) continue;
            double diGb = di.TotalSize / 1e9;
            double diff = Math.Abs(diGb - gb) / gb;
            if (diff < bestDiff) { bestDiff = diff; best = di; }
        }
        if (best == null || bestDiff > 0.15) return false;

        fraction = (float)((double)(best.TotalSize - best.TotalFreeSpace) / best.TotalSize);
        return true;
    }

    /// <summary>Finds all drive letters of a drive's volume children ("C:" or inside "Local Disk (C:)").</summary>
    private static System.Collections.Generic.List<string> FindDriveLetters(IHardware d)
    {
        var result = new System.Collections.Generic.List<string>();
        try
        {
            foreach (var child in d.SubHardware)
            {
                string cn = child.Name ?? "";
                for (int i = 0; i + 1 < cn.Length; i++)
                {
                    if (char.IsUpper(cn[i]) && cn[i + 1] == ':')
                    {
                        string letter = cn[i].ToString() + ":";
                        if (!result.Contains(letter)) result.Add(letter);
                        break;
                    }
                }
            }
        }
        catch { }
        return result;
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

    private static string CleanName(string name)
    {
        name = (name ?? "").Trim();
        name = System.Text.RegularExpressions.Regex.Replace(name, @"^\S+\s+", ""); // strip a leading "X:" drive letter, if present
        name = System.Text.RegularExpressions.Regex.Replace(name, @"^\s*Disk\s*#?\d*\s*", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return string.IsNullOrEmpty(name) ? "drive" : name;
    }
}
