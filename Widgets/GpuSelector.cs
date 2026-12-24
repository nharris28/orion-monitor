using System.Drawing;
using System.Windows.Forms;
using LibreHardwareMonitor.Hardware;

namespace HwMonitor;

/// <summary>
/// GPU card: a title dropdown that lists every GPU, with the selected GPU pinned
/// to the top. Shows live temperature, hot spot, and V/W/% metrics.
/// </summary>
internal sealed class GpuSelector : CardPanel, IDeviceCard
{
    private TitleDropdown _picker = null!;
    private SegButton _extBtn = null!;
    private bool _demo; // demo/render path has no real GPU list, but the eGPU toggle must still render for visual QA
    private Glyph _glyph = null!;
    private Label _bigTemp = null!;
    private Label _hot = null!;
    private Label _metrics = null!;
    private LoadBar _bar = null!;
    private UsageRing _ring = null!;
    private List<IHardware> _gpus = new(); // replaced, never edited: the poll thread may be reading it
    private string? _preferred;

    public TitleDropdown Picker => _picker;
    public LoadBar GetBar() => _bar;
    public UsageRing GetRing() => _ring;
    private IHardware? Selected =>
        _picker.SelectedIndex >= 0 && _picker.SelectedIndex < _gpus.Count ? _gpus[_picker.SelectedIndex] : null;
    public string? SelectedRealName => Selected?.Name;
    public string SelectedDisplayName() => Selected is { } d ? LabelOf(d) : "";
    private static string LabelOf(IHardware d) => DeviceList.Label("gpu", d.Name, MainForm.CleanChipName);

    public event Action? DeviceChanged;
    public void PreferDevice(string? key) => _preferred = key;
    public string DeviceKey => Selected is { } d ? KeyOf(d) : _preferred ?? "";
    private static string KeyOf(IHardware d) => DeviceList.Key(d.Name, d.Identifier);
    public event Action? RenameRequested
    {
        add { _picker.RenameRequested += value; }
        remove { _picker.RenameRequested -= value; }
    }

    public GpuSelector()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        // BackColor stays Theme.Bg (set by the CardPanel base) so the background-erase pass
        // can't leave a band of it outside the border at the rounded corners.
        Size = new Size(360, 210);

        _picker = new TitleDropdown { Location = new Point(UiLayout.Padding, UiLayout.TitleTop), Width = 200, Height = 20 };
        _picker.Picked += OnPicked;
        Controls.Add(_picker);

        _glyph = new Glyph { Kind = GlyphKind.Gpu, Size = new Size(UiLayout.GpuGlyphW, UiLayout.GlyphSize), BackColor = Theme.Card, Location = new Point(100, UiLayout.GlyphTop) };
        Controls.Add(_glyph);

        // eGPU marking: toggles the SELECTED GPU between "powered from this machine's
        // PSU" and "external PSU (eGPU dock)". Externally-marked GPUs get their own
        // band on the Power card, floating above the gap — a separate power domain.
        // The setting is keyed by the GPU's real name and persists across restarts.
        _extBtn = new SegButton("eGPU", ToggleExternal) { Surface = Theme.Card, Visible = false };
        Controls.Add(_extBtn);
        HelpTips.Register(_extBtn, "Excludes this GPU's wattage from the power card's system total");

        _bar = new LoadBar { Height = UiLayout.BarHeight, Width = Width - 32, Location = new Point(UiLayout.Padding + 2, Height - UiLayout.BarBottom) };
        Controls.Add(_bar);
        _bar.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;

        _ring = new UsageRing { Size = new Size(UiLayout.RingSize, UiLayout.RingSize), Location = new Point(UiLayout.Padding, UiLayout.RingTop) };
        Controls.Add(_ring);
        _ring.Anchor = AnchorStyles.Top;

        _bigTemp = new Label { Text = "–", AutoSize = true, Font = new Font(Theme.LightFace, Theme.BigTempPt), ForeColor = Theme.Hi, BackColor = Theme.Card, Location = new Point(UiLayout.Padding, UiLayout.BigTempTop) };
        Controls.Add(_bigTemp);

        _hot = new Label { Text = "", AutoSize = false, TextAlign = ContentAlignment.MiddleRight, Font = new Font("Segoe UI", 9f), ForeColor = Theme.Md, BackColor = Theme.Card, Bounds = new Rectangle(UiLayout.Padding, UiLayout.Sub1Top, 332, UiLayout.SubHeight) };
        _hot.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        Controls.Add(_hot);

        _metrics = new Label { Text = "", AutoSize = false, TextAlign = ContentAlignment.MiddleRight, Font = new Font("Segoe UI", 9f), ForeColor = Theme.Md, BackColor = Theme.Card, Bounds = new Rectangle(UiLayout.Padding, UiLayout.Sub2Top, 332, UiLayout.SubHeight) };
        _metrics.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        Controls.Add(_metrics);

        // Help-mode tooltips (hidden until the header's "?" turns help mode on).
        HelpTips.Register(_glyph, "Graphics processing unit");
        HelpTips.Register(_ring, "GPU utilisation");
        HelpTips.Register(_bar, "GPU core temperature (0–100 °C scale)");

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
        LayoutTitleRow();

        // The GPU icon is wide (PCB + fan), so give it the same wide box the SSD uses rather
        // than a square — otherwise the wide art is width-clamped and its corner clips.
        int ggw = CardScale.L(UiLayout.GpuGlyphW, s);
        int ggh = CardScale.L(UiLayout.GlyphSize, s);
        _glyph.Size = new Size(ggw, ggh);
        _glyph.Location = new Point(w - ggw - pad, CardScale.L(UiLayout.GlyphTop, s));

        int bh = CardScale.L(UiLayout.BarHeight, s);
        int barTop = h - CardScale.L(8, s) - bh;
        _bar.Bounds = new Rectangle(pad + 2, barTop, w - (pad + 2) * 2, bh);
        UiLayout.PlaceGauge(_bigTemp, _ring, _picker.Bottom, _bar, s, pad);

        int subY = CardScale.L(UiLayout.Sub1Top, s);
        // Sub font shrinks only when the card is too short for the stacked lines,
        // so they always fit above the bar instead of spilling past the card edge.
        // FitSubStack solves the font AND the placement metrics together (no floor),
        // so the lines can never overflow past the bar on short cards.
        var (subFont, subBoxH, subPitch) = UiLayout.FitSubStack(f.Sub, barTop - CardScale.L(4, s) - subY); // same three-line pitch as the CPU card, so rows align
        _hot.Font = subFont;
        _metrics.Font = subFont;
        // Each metric is its own single-line, right-aligned label so no line can ever
        // clip behind the temperature or at the label edge: hot spot, then volts/watts. Box height and pitch are DPI-aware (derived
        // from the font's real pixel height) so descenders never clip at any scale.
        _hot.Bounds = new Rectangle(pad, subY, w - pad * 2, subBoxH);
        _metrics.Bounds = new Rectangle(pad, subY + subPitch, w - pad * 2, subBoxH);
    }

    /// <summary>Positions the title row: the picker plus, when a GPU is selected, the eGPU
    /// toggle sharing the row (the picker shrinks to make room, never overlapping). Single
    /// source of truth for the row's geometry — called from Relayout AND from UpdateInfo,
    /// so the toggle can never appear at an unpositioned (0,0) default when a GPU first
    /// shows up without a window resize having occurred.</summary>
    private void LayoutTitleRow()
    {
        int w = ClientSize.Width;
        float s = CardScale.Factor(w, ClientSize.Height);
        int pad = CardScale.L(UiLayout.Padding, s);
        bool showExt = _demo || (Settings.GetShowEgpuButton() && _gpus.Count > 0 && _picker.SelectedIndex >= 0 && _picker.SelectedIndex < _gpus.Count);
        _extBtn.Visible = showExt;
        if (!showExt) return;
        int btnW = CardScale.L(64, s);
        _extBtn.TextScale = 8f * s / 9.5f; // match the title font's point size exactly
        int titleY = CardScale.L(UiLayout.TitleTop, s);
        int titleH = UiLayout.TitleBandH(s, ScaledFonts.Get(s).Title);
        _picker.Bounds = new Rectangle(pad, titleY, Math.Max(120, w - CardScale.L(UiLayout.GpuGlyphW, s) - btnW - CardScale.L(40, s)), titleH);
        int extGlyphW = CardScale.L(UiLayout.GpuGlyphW, s);
        int btnH = Math.Max(16, CardScale.L(20, s));
        _extBtn.Bounds = new Rectangle(w - extGlyphW - pad - btnW - CardScale.L(8, s), titleY + (titleH - btnH) / 2, btnW, btnH);
    }

    /// <summary>Re-lays the title row after the "eGPU Button" setting is toggled
    /// (Settings.ShowEgpuButton) so the toggle appears/disappears without a resize.</summary>
    internal void RefreshTitleRow() => LayoutTitleRow();

    public void Populate(IEnumerable<IHardware> hardware)
    {
        var found = hardware.Where(h => h.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel).ToList();
        _gpus = DeviceList.Promote(found, _preferred, KeyOf);
        _picker.SetItems(BuildItems(), _gpus.Count > 0 ? 0 : -1);
        UpdateInfo();
    }

    private List<string> BuildItems()
    {
        var list = new List<string>();
        for (int i = 0; i < _gpus.Count; i++)
        {
            double temp = GpuMainTemp(_gpus[i]);
            string real = _gpus[i].Name;
            string label = LabelOf(_gpus[i]);
            // The selected GPU's temperature is already the card's headline number; the list
            // adds it only for the others, where it helps you choose.
            bool selected = i == 0; // the selection is always first (see DeviceList)
            string item = temp > 0 && !selected ? $"{label}   ·   {MainForm.TempStr(temp)}" : label;
            // Mark externally-powered GPUs right in the picker list, so the marking is
            // visible even when a DIFFERENT GPU is selected.
            if (Settings.IsExternalGpu(real)) item += "   ·   eGPU";
            list.Add(item);
        }
        return list;
    }

    internal void DemoPopulate()
    {
        _demo = true;
        _extBtn.SetSelected(false);
        _gpus = new List<IHardware>();
        _picker.SetItems(new List<string> { "NVIDIA GeForce RTX 4080 SUPER" }, 0);
        _bigTemp.Text = MainForm.TempStr(32);
        _hot.Text = "hot spot   " + MainForm.TempStr(35);
        _metrics.Text = MainForm.Metrics(0.92, 28);
        _ring.Value = 0.41f;
        _bar.Value = MainForm.TempBarValue(32, 100);
        Relayout();
    }

    /// <summary>Toggles the selected GPU's external-PSU marking. The Power card picks
    /// the change up on its next tick (band signature change → reconfigure); the picker
    /// list and the button state refresh immediately.</summary>
    private void ToggleExternal()
    {
        string? real = SelectedRealName;
        if (real == null) return;
        Settings.SetExternalGpu(real, !Settings.IsExternalGpu(real));
        _extBtn.SetSelected(Settings.IsExternalGpu(real));
        _picker.SetItems(BuildItems(), _picker.SelectedIndex);
    }

    /// <summary>Board power draw (W) for one GPU: the max of any Total/Board/GPU-named
    /// power sensor. Single source of truth — this GPU card's V/W line and the Power
    /// card's bands both read through here, so they can never disagree.</summary>
    internal static double GpuPowerWatts(IHardware g)
    {
        double watts = 0;
        foreach (var sensor in g.Sensors)
            if (sensor.SensorType == SensorType.Power)
            {
                string n = sensor.Name ?? "";
                if (n.Contains("Total") || n.Contains("Board") || n.Contains("GPU"))
                    watts = Math.Max(watts, sensor.Value ?? 0f);
            }
        return watts;
    }

    private void OnPicked(int index)
    {
        _gpus = DeviceList.Promote(_gpus, index);
        _picker.SetItems(BuildItems(), 0);
        UpdateInfo();
        DeviceChanged?.Invoke();
    }

    public void RefreshTemps()
    {
        int sel = _picker.SelectedIndex;
        _picker.SetItems(BuildItems(), sel);
        UpdateInfo();
    }

    /// <summary>Live main (core) temperature of the selected GPU in Celsius, or 0 when
    /// no reading is available. Exposed so the system-tray temp icon can mirror it.</summary>
    internal double LastMainTemp;

    public void UpdateInfo()
    {
        if (_picker.SelectedIndex < 0 || _picker.SelectedIndex >= _gpus.Count)
        {
            _extBtn.Visible = false;
            LastMainTemp = 0;
            _bigTemp.Text = "–";
            _hot.Text = "select a gpu";
            _metrics.Text = "";
            _bar.Value = 0;
            _ring.SetReading(null);
            LayoutTitleRow();
            return;
        }

        var g = _gpus[_picker.SelectedIndex];
        _extBtn.Visible = true;
        _extBtn.SetSelected(Settings.IsExternalGpu(g.Name));
        double temp = 0, hot = 0, volt = 0, load = 0;
        double watts = GpuPowerWatts(g);
        foreach (var sensor in g.Sensors)
        {
            float v = sensor.Value ?? 0f;
            string n = sensor.Name ?? "";
            switch (sensor.SensorType)
            {
                case SensorType.Temperature:
                    if (n.Contains("Hot Spot") || n.Contains("Hotspot") || n.Contains("Junction")) hot = v;
                    else if (v > 0) temp = Math.Max(temp, v);
                    break;
                case SensorType.Load:
                    if (n.Contains("Core") || n.Contains("Graphics")) load = Math.Max(load, v);
                    break;
                case SensorType.Voltage:
                    volt = Math.Max(volt, v);
                    break;
            }
        }

        _bigTemp.Text = temp > 0 ? MainForm.TempStr(temp) : "n/a";
        _hot.Text = hot > 0 ? $"hot spot   {MainForm.TempStr(hot)}" : "hot spot   n/a";
        _metrics.Text = MainForm.Metrics(volt, watts);
        _bar.Value = MainForm.TempBarValue(temp, 100);
        _ring.Value = Percent.ToFraction(load);
        LastMainTemp = temp;
        UiLayout.PlaceRing(_ring, _bigTemp, _bar, CardScale.Factor(ClientSize.Width, ClientSize.Height));
        LayoutTitleRow();
    }

    // Test-only: open the device menu programmatically and hand back the popup form.
    internal Form? OpenPickerForTest() => _picker.OpenForTest();

    private static double GpuMainTemp(IHardware g)
    {
        double temp = 0;
        foreach (var sensor in g.Sensors)
            if (sensor.SensorType == SensorType.Temperature && (sensor.Value ?? 0f) > 0 &&
                !(sensor.Name ?? "").Contains("Hot Spot") &&
                !(sensor.Name ?? "").Contains("Hotspot") &&
                !(sensor.Name ?? "").Contains("Junction"))
                temp = Math.Max(temp, sensor.Value ?? 0f);
        return temp;
    }
}
