using System.Drawing;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>
/// Drive Health card: a title dropdown that lists every physical drive (model + bus +
/// health). Shows the selected drive's SMART health percentage in a ring gauge
/// (100% = blue/cool, 0% = red), plus power-on hours, power cycle count and
/// host writes. All data comes from direct SMART ioctls — nothing is fabricated;
/// any field the drive doesn't expose is shown honestly as "n/a".
/// </summary>
internal sealed class HealthCard : CardPanel, IFetchable, IDeviceCard
{
    private TitleDropdown _picker = null!;
    private Glyph _glyph = null!;
    private Label _caption = null!;
    private SpacedLabel _sub = null!;
    private UsageRing _ring = null!;
    private List<PhysicalDrive> _drives = new(); // replaced, never edited: the poll thread reads it
    private string? _preferred;
    private int _subY, _subPad; // cached from Relayout so UpdateInfo can reposition after text changes

    public UsageRing GetRing() => _ring;
    public event Action? DeviceChanged;
    public void PreferDevice(string? key) => _preferred = key;
    public string DeviceKey => _picker.SelectedIndex >= 0 && _picker.SelectedIndex < _drives.Count
        ? KeyOf(_drives[_picker.SelectedIndex]) : _preferred ?? "";
    private static string KeyOf(PhysicalDrive d) => DeviceList.Key(d.Model, d.Number);

    public HealthCard()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Size = new Size(360, 210); // standard card size so the layout math matches the other cards

        _picker = new TitleDropdown { Location = new Point(UiLayout.Padding, UiLayout.TitleTop), Width = 200, Height = 20 };
        _picker.Picked += OnPicked;
        Controls.Add(_picker);

        _glyph = new Glyph { Kind = GlyphKind.Drive, Size = new Size(UiLayout.DriveGlyphW, UiLayout.GlyphSize), BackColor = Theme.Card, Location = new Point(100, UiLayout.GlyphTop) };
        Controls.Add(_glyph);

        // "Drive Health" caption: sits directly above the hero gauge, centred on the
        // gauge's centre line so the gauge reads as centred beneath the text (the same
        // rule every other card follows for its ring).
        _caption = new Label { Text = "Drive Health", AutoSize = true, Font = new Font("Segoe UI", 8f), ForeColor = Theme.Lo, BackColor = Theme.Card };
        Controls.Add(_caption);

        // AutoSize (not a fixed box) so the detail lines always fit at any DPI scale.
        _sub = new SpacedLabel { Text = "", AutoSize = true, Font = new Font("Segoe UI", 9f), ForeColor = Theme.Md, BackColor = Theme.Card };
        Controls.Add(_sub);

        _ring = new UsageRing { Size = new Size(UiLayout.RingSize, UiLayout.RingSize), ColorFn = t => LoadBar.HeatColor(1f - t) };
        Controls.Add(_ring);
        _ring.BringToFront();

        // Help-mode tooltips (hidden until the header's "?" turns help mode on).
        HelpTips.Register(_ring, "Drive health (SMART) — 100% perfect, 0% failed");
        HelpTips.Register(_glyph, "Drive health indicator");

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

        // The health gauge IS the hero element on this card: the large ring carries the
        // % at the gauge's 6 o'clock break. The ring fills the content area below the
        // title, vertically centred.
        int titleBottom = CardScale.L(UiLayout.TitleTop, s) + UiLayout.TitleBandH(s, f.Title);
        int availTop = titleBottom + CardScale.L(4, s);
        int bottomPad = CardScale.L(8, s);

        // Reserve one caption line ("Drive Health") above the gauge, then give the
        // remainder to the hero ring. The caption is centred on the gauge's centre
        // line, so the gauge always sits centred directly beneath the text.
        _caption.Font = f.Title;
        _caption.Size = new Size(0, _caption.PreferredHeight); // AutoSize refresh at the current font
        int capH = _caption.Height;
        int capGap = CardScale.L(2, s);
        int ringSize = (int)Math.Min(Math.Max(20, h - bottomPad - availTop - capH - capGap), CardScale.L(UiLayout.RingSizeStorage, s) * 2.4); // hero gauge: up to 2.4x the storage ring size (drive gauges excluded from the +5% bump)
        ringSize = Math.Max(20, Math.Min(ringSize, w - pad * 2));
        _ring.Size = new Size(ringSize, ringSize);

        // Detail lines (power on / cycles / writes) sit top-right, under the glyph —
        // mirroring the storage card's read/write block position so the two cards read
        // as a pair. Sub font shrinks only if the lines would overflow the card's
        // bottom edge (FitSubStack solves the true constraint, so nothing can spill
        // past the card boundary).
        int subY = CardScale.L(UiLayout.GlyphTop + UiLayout.GlyphSize + 4, s);
        _sub.Font = UiLayout.FitSubStack(f.Sub, h - subY - bottomPad).font;
        _sub.ExtraLineSpacing = CardScale.L(3, s); // slight extra breathing room between the three detail lines (user request)
        _sub.Size = new Size(0, _sub.PreferredHeight); // AutoSize refresh at the chosen font
        int subH = _sub.Height;

        // Visual balance: the grid gives the last row's cards the leftover pixels, so
        // the natural content often ends well above the card's bottom edge. Split that
        // slack in half — half above the body, half as bottom padding — so the body
        // (caption, ring, detail lines) reads as evenly filled, not top-heavy with a
        // dead band at the bottom.
        int naturalBottom = Math.Max(availTop + capH + capGap + ringSize, subY + subH);
        int surplus = Math.Max(0, h - bottomPad - naturalBottom);
        int shift = surplus - surplus / 4; // bias the slack downward: only a quarter stays as bottom padding

        int ringX = pad;
        _ring.Location = new Point(ringX, availTop + capH + capGap + shift);
        _ring.BringToFront();

        // Centre the caption on the gauge, but never start it left of the card's padding,
        // so it lines up with the title when it is wider than the gauge.
        _caption.Location = new Point(Math.Max(pad, ringX + (ringSize - _caption.Width) / 2), availTop + shift);

        _subY = subY + shift;
        _subPad = pad;
        PositionSub();
    }

    /// <summary>Right-aligns the detail lines against the card edge. Must run AFTER every
    /// _sub.Text change: PreferredWidth is measured with the current font, and a stale
    /// position (e.g. measured while the text was still empty) lets the text spill past
    /// the card boundary and get clipped by its rounded-corner region.</summary>
    private void PositionSub()
    {
        _sub.Location = new Point(Math.Max(0, ClientSize.Width - _subPad - _sub.PreferredWidth), _subY);
    }

    /// <summary>Scans physical drives (once), orders them largest-volume first (the
    /// storage card convention) and selects the remembered drive, or the biggest.</summary>
    public void Populate()
    {
        var found = SmartHealth.Enumerate();
        found.Sort((a, b) => b.SizeBytes.CompareTo(a.SizeBytes));
        _drives = DeviceList.Promote(found, _preferred, KeyOf);
        _picker.SetItems(BuildItems(), _drives.Count > 0 ? 0 : -1);
        UpdateInfo();
    }

    private List<string> BuildItems()
    {
        var list = new List<string>();
        for (int i = 0; i < _drives.Count; i++)
        {
            var d = _drives[i];
            string model = string.IsNullOrWhiteSpace(d.Model) ? $"drive {d.Number}" : d.Model;
            string bus = BusName(d.Health.Bus);
            // Health % stays out of the dropdown rows (shown on the card itself) — less clutter.
            list.Add(string.IsNullOrEmpty(bus) ? model : $"{model}   ·   {bus}");
        }
        return list;
    }

    private static string BusName(DriveBusKind bus) => bus switch
    {
        DriveBusKind.Nvme => "NVMe",
        DriveBusKind.Sata => "SATA",
        DriveBusKind.Usb => "USB",
        DriveBusKind.Ata => "ATA",
        _ => ""
    };

    // Populates the card with sample data for the --render visual-QA path.
    internal void DemoPopulate()
    {
        _drives.Clear();
        _drives.Add(new PhysicalDrive { Number = 1, Model = "Samsung 990 PRO 4TB", SizeBytes = 4_000_000_000_000 });
        _drives.Add(new PhysicalDrive { Number = 0, Model = "Samsung 870 EVO 2TB", SizeBytes = 2_000_000_000_000 });
        _drives.Add(new PhysicalDrive { Number = 2, Model = "NVMe SK hynix 256GB", SizeBytes = 256_000_000_000 });
        _drives[0].Health.HealthPercent = 98;
        _drives[0].Health.PowerOnHours = 4213;
        _drives[0].Health.PowerCycles = 312;
        _drives[0].Health.HostWritesBytes = 21_400_000_000_000;
        _drives[0].Health.SmartSupported = true;
        _drives[0].Health.Bus = DriveBusKind.Nvme;
        _drives[1].Health.HealthPercent = 100;
        _drives[1].Health.PowerOnHours = 18002;
        _drives[1].Health.PowerCycles = 890;
        _drives[1].Health.SmartSupported = true;
        _drives[1].Health.Bus = DriveBusKind.Sata;
        _drives[2].Health.HealthPercent = 96;
        _drives[2].Health.PowerOnHours = 980;
        _drives[2].Health.PowerCycles = 205;
        _drives[2].Health.HostWritesBytes = 3_100_000_000_000;
        _drives[2].Health.SmartSupported = true;
        _drives[2].Health.Bus = DriveBusKind.Nvme;
        _picker.SetItems(BuildItems(), 0);
        UpdateInfo();
    }

    private void OnPicked(int index)
    {
        _drives = DeviceList.Promote(_drives, index);
        _picker.SetItems(BuildItems(), 0);
        UpdateInfo();
        DeviceChanged?.Invoke();
    }

    /// <summary>UI-thread entry point (kept for one-shot callers): composes the two-phase
    /// pipeline. SMART ioctls run in Fetch() on the poll thread; rendering runs in ApplyFetch().</summary>
    public void RefreshHealth() { Fetch(); ApplyFetch(); }

    /// <summary>Fetch phase — runs on the MainForm poll (background) thread. SMART data
    /// only; each drive's own cache (DriveReads.HealthEvery) keeps the actual ioctls rare. Never touches
    /// a control.</summary>
    public void Fetch()
    {
        if (_drives.Count == 0) return;
        foreach (var d in _drives) d.RefreshHealth();
    }

    /// <summary>Apply phase — UI thread. Re-renders the picker + readout from already
    /// fetched SMART state (no OS I/O happens here).</summary>
    public void ApplyFetch(int samples = 0)
    {
        if (_drives.Count == 0) return;
        _picker.SetItems(BuildItems(), _picker.SelectedIndex);
        UpdateInfo();
    }

    public void UpdateInfo()
    {
        if (_picker.SelectedIndex < 0 || _picker.SelectedIndex >= _drives.Count)
        {
            _sub.Text = "";
            PositionSub();
            _ring.SetReading(null);
            return;
        }

        var d = _drives[_picker.SelectedIndex];
        var h = d.Health;

        if (!h.SmartSupported)
        {
            _sub.Text = "no SMART data";
            PositionSub();
            _ring.SetReading(null);
            return;
        }

        var parts = new List<string>();
        if (h.PowerOnHours is long poh) parts.Add($"power on   {poh:N0} h");
        if (h.PowerCycles is long cyc) parts.Add($"cycles   {cyc:N0}");
        if (h.HostWritesBytes is long w) parts.Add($"writes   {w / 1e12:0.##} TB");
        _sub.Text = parts.Count > 0 ? string.Join("\n", parts) : "";
        PositionSub();
        _ring.SetReading(h.HealthPercent is int percent ? Percent.ToFraction(percent) : null);
    }
}