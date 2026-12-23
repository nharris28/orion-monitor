using System.Drawing;
using System.Windows.Forms;
using LibreHardwareMonitor.Hardware;

namespace HwMonitor;

/// <summary>
/// GPU card: a title dropdown that lists every GPU, with the selected GPU pinned
/// to the top. Shows live temperature, hot spot, and V/W/A/% metrics.
/// </summary>
internal sealed class GpuSelector : CardPanel
{
    private TitleDropdown _picker = null!;
    private SegButton _extBtn = null!;
    private bool _demo; // demo/render path has no real GPU list, but the eGPU toggle must still render for visual QA
    private Glyph _glyph = null!;
    private Label _bigTemp = null!;
    private Label _hot = null!;
    private Label _metrics = null!;
    private Label _amps = null!;
    private LoadBar _bar = null!;
    private UsageRing _ring = null!;
    private readonly List<IHardware> _gpus = new();

    public TitleDropdown Picker => _picker;
    public LoadBar GetBar() => _bar;
    public UsageRing GetRing() => _ring;
    public string? SelectedRealName =>
        (_picker.SelectedIndex >= 0 && _picker.SelectedIndex < _gpus.Count) ? _gpus[_picker.SelectedIndex].Name : null;
    public string SelectedDisplayName()
    {
        if (_picker.SelectedIndex < 0 || _picker.SelectedIndex >= _gpus.Count) return "";
        string real = _gpus[_picker.SelectedIndex].Name;
        string? renamed = Settings.Get("gpu::" + real);
        return string.IsNullOrWhiteSpace(renamed) ? MainForm.CleanChipName(real) : renamed;
    }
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

        // Amps get their own single-line label so the second line can never clip
        // (a single 9 pt line always fits the 22 px sub-label box at any DPI scale).
        _amps = new Label { Text = "", AutoSize = false, TextAlign = ContentAlignment.MiddleRight, Font = new Font("Segoe UI", 9f), ForeColor = Theme.Md, BackColor = Theme.Card, Bounds = new Rectangle(UiLayout.Padding, UiLayout.Sub3Top, 332, UiLayout.SubHeight) };
        _amps.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        Controls.Add(_amps);

        // Help-mode tooltips (hidden until the header's "?" turns help mode on).
        HelpTips.Register(_glyph, "Graphics processing unit");
        HelpTips.Register(_ring, "GPU utilisation");
        HelpTips.Register(_bar, "GPU core temperature (0–100 °C scale)");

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
        LayoutTitleRow();

        // The GPU icon is wide (PCB + fan), so give it the same wide box the SSD uses rather
        // than a square — otherwise the wide art is width-clamped and its corner clips.
        int ggw = CardScale.L(UiLayout.GpuGlyphW, s);
        int ggh = CardScale.L(UiLayout.GlyphSize, s);
        _glyph.Size = new Size(ggw, ggh);
        _glyph.Location = new Point(w - ggw - pad, CardScale.L(UiLayout.GlyphTop, s));

        int bh = CardScale.L(UiLayout.BarHeight, s);
        int barTop = h - CardScale.L(8, s) - bh;
        UiLayout.FitBigTemp(_bigTemp, _picker.Bottom, barTop, s, pad);

        int subY = CardScale.L(UiLayout.Sub1Top, s);
        // Sub font shrinks only when the card is too short for three stacked lines,
        // so they always fit above the bar instead of spilling past the card edge.
        // FitSubStack solves the font AND the placement metrics together (no floor),
        // so the third line (amps) can never overflow past the bar on short cards.
        var (subFont, subBoxH, subPitch) = UiLayout.FitSubStack(f.Sub, barTop - CardScale.L(4, s) - subY);
        _hot.Font = subFont;
        _metrics.Font = subFont;
        _amps.Font = subFont;
        // Each metric is its own single-line, right-aligned label so no line can ever
        // clip behind the temperature or at the label edge: hot spot, then volts/watts,
        // then amps — one clean line each. Box height and pitch are DPI-aware (derived
        // from the font's real pixel height) so descenders never clip at any scale.
        _hot.Bounds = new Rectangle(pad, subY, w - pad * 2, subBoxH);
        _metrics.Bounds = new Rectangle(pad, subY + subPitch, w - pad * 2, subBoxH);
        _amps.Bounds = new Rectangle(pad, subY + 2 * subPitch, w - pad * 2, subBoxH);

        _bar.Bounds = new Rectangle(pad + 2, barTop, w - (pad + 2) * 2, bh);

        // Ring sits directly below the temperature number at a FIXED position (card padding);
        // Y is derived from the label's real height so it never overlaps at any DPI.
        UiLayout.PlaceRing(_ring, _bigTemp, _bar, s);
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
        bool showExt = _demo || (_gpus.Count > 0 && _picker.SelectedIndex >= 0 && _picker.SelectedIndex < _gpus.Count);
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

    public void Populate(IEnumerable<IHardware> hardware)
    {
        _gpus.Clear();
        foreach (var g in hardware.Where(h => h.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel))
            _gpus.Add(g);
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
            string? renamed = Settings.Get("gpu::" + real);
            string label = string.IsNullOrWhiteSpace(renamed) ? MainForm.CleanChipName(real) : renamed;
            string item = temp > 0 ? $"{label}   ·   {MainForm.TempStr(temp)}" : label;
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
        _gpus.Clear();
        _picker.SetItems(new List<string> { "NVIDIA GeForce RTX 4080 SUPER   ·   " + MainForm.TempStr(32) }, 0);
        _bigTemp.Text = MainForm.TempStr(32);
        _hot.Text = "hot spot   " + MainForm.TempStr(35);
        var (line1, line2) = GpuMetrics(0.92, 28, 30.4);
        _metrics.Text = line1;
        _amps.Text = line2;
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
        if (index > 0 && index < _gpus.Count)
        {
            var g = _gpus[index];
            _gpus.RemoveAt(index);
            _gpus.Insert(0, g);
        }
        _picker.SetItems(BuildItems(), 0);
        UpdateInfo();
    }

    public void RefreshTemps()
    {
        int sel = _picker.SelectedIndex;
        _picker.SetItems(BuildItems(), sel);
        UpdateInfo();
    }

    /// <summary>Re-anchors the usage ring under the big temperature label (fixed X at the
    /// card padding, so it never shifts as the reading changes).</summary>
    private void RepositionRing() => UiLayout.PlaceRing(_ring, _bigTemp, _bar, CardScale.Factor(ClientSize.Width, ClientSize.Height));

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
            _amps.Text = "";
            _bar.Value = 0;
            _ring.Value = 0;
            RepositionRing();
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

        // Amps aren't a direct GPU sensor: the library exposes core voltage (~0.8-1.1 V)
        // and board power (W) but not rail current. Estimating total delivered current
        // from the 12 V PCIe rail (watts / 12) is sound; dividing by the low core
        // voltage instead produced absurd figures (e.g. 300 W / 0.9 V = ~333 A).
        double amps = watts > 0 ? watts / 12.0 : 0;
        _bigTemp.Text = temp > 0 ? MainForm.TempStr(temp) : "n/a";
        _hot.Text = hot > 0 ? $"hot spot   {MainForm.TempStr(hot)}" : "hot spot   n/a";
        var (line1, line2) = GpuMetrics(volt, watts, amps);
        _metrics.Text = line1;
        _amps.Text = line2;
        _bar.Value = MainForm.TempBarValue(temp, 100);
        _ring.Value = (float)Math.Clamp(load / 100.0, 0, 1);
        LastMainTemp = temp;
        RepositionRing();
        LayoutTitleRow();
    }

    // Metric readout split across two single-line labels: volts + watts on the first,
    // amps alone on the second. Keeping amps on its own line means a long volts/watts
    // line can never clip behind the main temperature number, and each line can never
    // clip at the label edge because it is always a single line in a full-height box.
    private static (string line1, string line2) GpuMetrics(double volt, double watts, double amps)
    {
        var top = new List<string>();
        if (volt > 0) top.Add($"{volt:0.00} V");
        if (watts > 0) top.Add($"{watts:0} W");
        string line1 = string.Join("   \u00b7   ", top);
        string line2 = amps > 0 ? $"\u2248{amps:0.0} A" : "";
        return (line1, line2);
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
