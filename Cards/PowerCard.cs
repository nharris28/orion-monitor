using System.Drawing;
using System.Windows.Forms;
using LibreHardwareMonitor.Hardware;

namespace HwMonitor;

/// <summary>
/// Power card: how much power each measured source is drawing, right now. The body is a
/// stacked-area chart (PowerStack) — CPU package power, each INTERNAL GPU's board power,
/// and a fixed "rest of system" allowance, stacked bottom-up — plus a big estimated-total
/// number ("≈ N W") and a breakdown strip along the bottom. Each strip item is prefixed
/// by a colour-matched LegendDot (the same legend language the storage and network cards
/// use), so every band in the chart has a named, colour-identified marker. The legend
/// strip can be collapsed to just the chart by clicking the card's bolt glyph — the glyph
/// itself is the button — and the choice persists across launches.
///
/// Honesty rules baked into the design:
///  - True wall draw is NOT measurable in software; the big number is an ESTIMATE
///    (measured CPU + measured internal GPUs + a fixed rest allowance) and says so with
///    the "≈" prefix. External-PSU GPUs (eGPU docks) are a separate power domain: they
///    stack above the main stack with a visible gap and are excluded from the total.
///  - No TDP denominator anywhere (user decision): the chart shows draw, not headroom.
///  - Band colours follow the app's existing language: CPU = the storage graph's cool
///    cyan, internal GPUs = its warm amber, the rest allowance = neutral grey, external
///    GPUs = the network graph's violet.
/// </summary>
internal sealed class PowerCard : CardPanel
{
    /// <summary>Fixed allowance (watts) for everything software cannot measure:
    /// motherboard, RAM, drives, fans, PSU losses. Deliberately a constant, not a
    /// measurement — labelled "misc ≈60 W" on the strip so the estimate is visible.</summary>
    internal const int RestAllowance = 60;

    private const float LegendShare = 0.40f; // most of the card's height the legend may use, line spacing included
    private const float ChartShare = 0.34f;  // share of the body kept for the chart under the total

    /// <summary>Separator between strip items — the app's " · " rhythm. Defined once so
    /// the text builder and the dot measurer can never drift apart.</summary>
    private const string StripSep = "   ·   ";

    /// <summary>The four strip colours in item order — cpu, gpu, rest, ext gpu. Single
    /// source of truth for BOTH the stack bands and the legend dots, so a band can never
    /// disagree with its dot.</summary>
    private static readonly Color[] StripColours = { IoGraph.ReadColor, IoGraph.WriteColor, Theme.Md, NetworkCard.UploadColor };

    private Label _title = null!;
    private Glyph _glyph = null!;
    private Label _big = null!;
    private PowerStack _stack = null!;
    private Label _strip = null!;
    // Legend dots for the strip below — one per strip item, colour-matched to the stack
    // band each item names (StripColours order). Hidden until there is content;
    // AlignStripDots reveals and positions them left of their words on every tick and
    // resize, exactly like the storage card's read/write dots and the network card's
    // chevrons.
    private readonly List<LegendDot> _stripDots = new();
    // The strip's current line structure: row 0 = [cpu, (gpu), rest], row 1 = [(ext
    // gpu)]. Each item carries its own dot, so placement never re-derives the text→
    // colour map — the rows ARE the single source of truth.
    private readonly List<(string Text, LegendDot Dot)> _stripRow0 = new();
    private readonly List<(string Text, LegendDot Dot)> _stripRow1 = new();
    // Dot footprint and dot→word gap, derived from the strip font on every Relayout.
    private int _dotG = 1;
    private int _dotGap = 5;
    private readonly List<IHardware> _gpus = new();
    private string _sig = "\u0000"; // band-structure signature; a change reconfigures the stack
    private int _stripLines = 1; // the strip's current line count — a change (eGPU toggle) re-anchors the footer
    private bool _demo;
    // Legend-strip toggle: the card's bolt glyph doubles as the button (click it).
    // _legendHidden is its state, persisted in Settings exactly like the header collapse.
    private bool _legendHidden;

    /// <summary>The title label — MainForm renames it in place (right-click rename,
    /// saved-title restore) exactly like the other cards' titles.</summary>
    public Label TitleLabel => _title;

    public PowerCard()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Size = new Size(360, 210);

        _title = new Label { Text = "Power", AutoSize = false, Font = new Font(Theme.LightFace, 15f), ForeColor = Theme.Lo, BackColor = Theme.Card };
        Controls.Add(_title);

        _glyph = new Glyph { Kind = GlyphKind.Bolt, Size = new Size(UiLayout.GlyphSize, UiLayout.GlyphSize), BackColor = Theme.Card };
        Controls.Add(_glyph);
        _glyph.MakeButton("Show or hide the power legend", ToggleLegend);
        HelpTips.Register(_glyph, "Power draw — CPU package, each internal GPU's board power, and an estimated allowance for board/RAM/drives/fans. Click the bolt to hide or show the legend strip");

        _big = new Label { Text = "–", AutoSize = true, Font = new Font(Theme.LightFace, Theme.BigTempPt), ForeColor = Theme.Hi, BackColor = Theme.Card };
        Controls.Add(_big);

        _stack = new PowerStack { BackColor = Theme.Card };
        Controls.Add(_stack);

        _strip = new Label { Text = "", AutoSize = true, Font = new Font("Segoe UI", 9f), ForeColor = Theme.Md, BackColor = Theme.Card };
        Controls.Add(_strip);
        HelpTips.Register(_strip, "cpu = package power · gpu = internal board power · misc = fixed allowance for board/RAM/drives/fans (estimate) · eGPU = external-PSU GPU, excluded from the total");

        // Legend dots: one per strip item, colour-matched to the stack band each item
        // names — the same colour language as the storage card's read/write dots and the
        // network card's chevrons. Added last + brought to front so they sit on top of
        // the opaque strip label; AlignStripDots reveals and positions them.
        foreach (var colour in StripColours)
        {
            var dot = new LegendDot(colour) { Visible = false };
            Controls.Add(dot);
            dot.BringToFront();
            _stripDots.Add(dot);
        }

        // Legend toggle state: read from Settings so the app reopens however the user
        // left it — exactly like the header collapse. The bolt glyph is the button
        // (wired above); no separate chevron control needed.
        _legendHidden = Settings.GetPowerLegendHidden();
        _strip.Visible = !_legendHidden;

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

        _title.Font = f.Title;
        int ggw = CardScale.L(UiLayout.GlyphSize, s);
        int ggh = CardScale.L(UiLayout.GlyphSize, s);
        _glyph.Size = new Size(ggw, ggh);
        _glyph.Location = new Point(w - ggw - pad, CardScale.L(UiLayout.GlyphTop, s));
        _title.Bounds = new Rectangle(pad, CardScale.L(UiLayout.TitleTop, s),
            Math.Max(80, w - pad * 2 - ggw - CardScale.L(12, s)), UiLayout.TitleBandH(s, f.Title));

        // The legend takes a bounded share of the card, so it can never squeeze the total or
        // the chart on short cards and high-DPI displays.
        _strip.Font = UiLayout.FitSubStack(f.Sub, (int)(h * LegendShare), lines: 2).font;
        // Legend dot metrics: size = 50% of one text line (the network card's user-tuned
        // rule), gap = the storage card's dot rhythm. Derived from the font, never magic,
        // so everything scales together.
        int lineH = Math.Max(1, TextRenderer.MeasureText("0", _strip.Font, Size.Empty, TextFormatFlags.NoPadding).Height);
        _dotG = Math.Max(1, lineH / 2);
        _dotGap = CardScale.L(5, s);
        AnchorFooter();
    }

    /// <summary>Anchors the card's bottom section — hero-number fit, chart bounds, and
    /// the legend strip — against the card's bottom edge. Single source of truth for that
    /// geometry: called from Relayout on resize, from Update whenever the strip's line
    /// count changes (the eGPU toggle adds/removes the "ext gpu" strip line), and from
    /// ToggleLegend (hiding the legend hands every freed pixel to the chart). An AutoSize
    /// label grows DOWNWARD from its top-left corner, so without this re-anchor a line-count
    /// change would leave a dead band at the card's bottom edge until the next resize.</summary>
    private void AnchorFooter()
    {
        int w = ClientSize.Width;
        int h = ClientSize.Height;
        float s = CardScale.Factor(w, h);
        int pad = CardScale.L(UiLayout.Padding, s);
        // The strip is the footer's only vertical budget. When the legend is hidden the
        // budget is zero — every freed pixel goes to the chart, which then runs all the
        // way down to the card's bottom padding (no dead band: there is no chevron to
        // make room for any more).
        int stripTop = h - pad - (_legendHidden ? 0 : Math.Max(1, _strip.PreferredHeight));

        // The chart's minimum band is derived from the stack widget's own paint floor
        // (PowerStack.MinPaintH) plus the bottom gap the stack's bounds subtract — one
        // source of truth, so the card never hides a chart the widget could paint, and never
        // grants one it can't render.
        int gap = Math.Max(2, CardScale.L(2, s));
        int minBand = CardScale.L(PowerStack.MinPaintH, s) + gap;
        int chartBand = Math.Max(minBand, (int)((stripTop - _title.Bottom) * ChartShare));

        // Big estimate number sits between the title band and the chart, shrinking to
        // fit short cards exactly like every other card's hero number (no ring here).
        // reserveBelow keeps the chart's band clear, so the total and the chart both stay
        // readable at every card size.
        UiLayout.PlaceHero(_big, _title.Bottom, stripTop, s, pad, reserveBelow: chartBand);

        // The stacked-area chart fills everything between the big number and the strip,
        // edge to edge — the same "chart IS the body" treatment the network card uses.
        int chartTop = Math.Max(_big.Bottom, _title.Bottom + CardScale.L(2, s)) + CardScale.L(2, s);
        // Both cutoffs are scale-aware (CardScale.L) and sourced from the stack's own paint
        // floor — a fixed unscaled cutoff hid the chart at every size on 150%-DPI systems,
        // and a fixed scaled one discarded bands the widget could still paint (the old 22 px
        // constant hid drawable 14–20 px bands on short cards). The chart is now visible at
        // every card size the grid can produce except cards shorter than floor + gap.
        bool chartOn = w - pad * 2 >= CardScale.L(44, s) && stripTop - chartTop >= minBand;
        _stack.Bounds = chartOn ? new Rectangle(pad, chartTop, w - pad * 2, stripTop - chartTop - gap) : Rectangle.Empty;
        _stack.Visible = chartOn;
#if ORION_TEST
        if (Environment.GetEnvironmentVariable("ORION_DEBUG_POWER") == "1")
            Console.Error.WriteLine($"power w={w} h={h} s={s:F2} stripTop={stripTop} chartTop={chartTop} band={stripTop - chartTop} minBand={minBand} chartOn={chartOn}");
#endif

        // The strip is indented by exactly one dot + gap, so its legend dots sit flush
        // with the card's left padding — the same treatment the network card gives its
        // rate label (pad + glyph + gap). The dot column then aligns with the title and
        // chart edges instead of floating loose in the padding.
        _strip.Location = new Point(pad + _dotG + _dotGap, stripTop);
        AlignStripDots();
    }

    /// <summary>Places each strip item's legend dot just left of its words, vertically
    /// centred on its text line — the same treatment the storage card gives its read/write
    /// dots and the network card its chevrons. Dots for items the width-ellipsis truncated
    /// away stay hidden, so the legend can never outlive its text. Runs on every resize
    /// and every sample; measuring ≤4 short strings per tick is a cheap cached GDI call.</summary>
    private void AlignStripDots()
    {
        foreach (var dot in _stripDots) dot.Visible = false;
        if (_stripRow0.Count == 0 || _legendHidden) return; // nothing charted yet, or the legend is hidden

        int lineCount = _stripRow1.Count > 0 ? 2 : 1;
        int lineH = Math.Max(1, _strip.Height / lineCount); // the label's actual per-line height
        int g = _dotG, gap = _dotGap;
        if (g <= 0) return;
        // Only touch Size when it actually changes, so the per-tick call stays cheap.
        foreach (var dot in _stripDots) if (dot.Height != g) dot.Size = new Size(g, g);

        int sepW = TextRenderer.MeasureText(StripSep, _strip.Font, Size.Empty, TextFormatFlags.NoPadding).Width;
        PlaceRowDots(_stripRow0, _strip.Top, lineH, sepW, g, gap);
        if (_stripRow1.Count > 0) PlaceRowDots(_stripRow1, _strip.Top + lineH, lineH, sepW, g, gap);
    }

    /// <summary>Places one strip row's dots: each dot sits <paramref name="gap"/>px left
    /// of its item's first character, centred on the row's midline. The x offset of each
    /// item is derived by measuring the items before it, so the dots track the live values
    /// exactly; an item whose first character is past the (possibly ellipsised) label edge
    /// keeps its dot hidden.</summary>
    private void PlaceRowDots(List<(string Text, LegendDot Dot)> row, int rowTop, int lineH, int sepW, int g, int gap)
    {
        int prefix = 0; // px offset of the current item's first character within the row
        foreach (var (text, dot) in row)
        {
            int w = TextRenderer.MeasureText(text, _strip.Font, Size.Empty, TextFormatFlags.NoPadding).Width;
            if (prefix < _strip.Width) // the item's first character is on screen → its dot is too
            {
                dot.Visible = true;
                dot.Location = new Point(_strip.Left + prefix - gap - g, rowTop + lineH / 2 - g / 2);
            }
            prefix += w + sepW;
        }
    }

    /// <summary>Adopts the machine's GPU list (called on start / card creation). The band
    /// structure is rebuilt on the next Update tick from the signature check — no separate
    /// wiring needed for GPUs appearing, disappearing, or being re-marked as external.</summary>
    public void Populate(IEnumerable<IHardware> hardware)
    {
        _gpus.Clear();
        foreach (var g in hardware.Where(GpuSelector.IsGpu))
            _gpus.Add(g);
        _sig = "\u0000"; // force a Configure on the next tick
        _big.Text = "–";
    }

    /// <summary>The PC's estimated draw in watts, or 0 when nothing is being measured.</summary>
    internal static double EstimatedTotal(double cpuWatts, double internalGpuWatts)
    {
        double measured = cpuWatts + internalGpuWatts;
        return measured > 0 ? measured + RestAllowance : 0;
    }

    /// <summary>One sensor tick. CPU power comes from the shared Snapshot (already
    /// filtered to Total/Package/CPU power sensors); each GPU's board power is read
    /// through GpuSelector.GpuPowerWatts — the same single source of truth the GPU
    /// card's V/W line uses.</summary>
    public void Update(MainForm.Snapshot s, int samples = 0)
    {
        if (_demo) return;

        // Band signature: GPU identity + external marking. Any change (a GPU appears,
        // disappears, or is re-marked) reconfigures the stack; a steady state does
        // essentially zero work.
        var sigParts = new List<string>(_gpus.Count);
        foreach (var g in _gpus) sigParts.Add(g.Name + "\u0002" + (Settings.IsExternalGpu(g.Name) ? "1" : "0"));
        string sig = string.Join("\u0001", sigParts);
        if (sig != _sig)
        {
            _sig = sig;
            ConfigureBands();
        }
        if (_stack.BandColors.Length == 0) ConfigureBands(); // belt-and-braces: never push into an unconfigured stack

        var values = new float[_stack.BandColors.Length];
        if (values.Length == 0) return;

        // Layout: [cpu, internal gpus..., rest, external gpus...] — matches ConfigureBands.
        int vi = 0;
        values[vi++] = (float)Math.Max(0, s.CpuPower);
        double internalW = 0, externalW = 0;
        foreach (var g in _gpus)
        {
            if (Settings.IsExternalGpu(g.Name)) continue; // external GPUs are filled in below
            double w = GpuSelector.GpuPowerWatts(g);
            internalW += w;
            if (vi < values.Length) values[vi++] = (float)w;
        }
        values[vi++] = RestAllowance; // the fixed rest-of-system allowance band
        foreach (var g in _gpus)
        {
            if (!Settings.IsExternalGpu(g.Name)) continue;
            double w = GpuSelector.GpuPowerWatts(g);
            externalW += w;
            if (vi < values.Length) values[vi++] = (float)w;
        }
        _stack.Push(values, samples);

        // Big number: the estimated INTERNAL total, prefixed "≈" so nobody mistakes an
        // estimate for a measurement. Shown only when something real is being measured.
        double cpu = Math.Max(0, s.CpuPower);
        double total = EstimatedTotal(cpu, internalW);
        _big.Text = total > 0 ? $"≈ {(int)Math.Round(total)} W" : "–";

        // Strip: the honest breakdown — one line per power domain, each item prefixed by
        // its colour-matched legend dot (placed by AlignStripDots). Ellipsised to the
        // card width so long GPU names can never clip; dots for truncated items hide with
        // their text.
        _stripRow0.Clear();
        _stripRow0.Add((cpu > 0 ? $"cpu {(int)Math.Round(cpu)} W" : "cpu –", _stripDots[0]));
        if (internalW > 0) _stripRow0.Add(($"gpu {(int)Math.Round(internalW)} W", _stripDots[1]));
        _stripRow0.Add(($"misc ≈{RestAllowance} W", _stripDots[2]));
        _stripRow1.Clear();
        if (externalW > 0) _stripRow1.Add(($"eGPU {(int)Math.Round(externalW)} W — excl.", _stripDots[3]));

        string line1 = string.Join(StripSep, _stripRow0.Select(i => i.Text));
        string line2 = _stripRow1.Count > 0 ? _stripRow1[0].Text : "";
        _strip.Text = line2.Length > 0 ? line1 + "\n" + line2 : line1;
        float sc = CardScale.Factor(ClientSize.Width, ClientSize.Height);
        int avail = ClientSize.Width - _strip.Left - CardScale.L(UiLayout.Padding, sc);
        if (_strip.Text.Contains('\n'))
        {
            // Two-line strip: ellipsise each line independently against the card width.
            var lines = _strip.Text.Split('\n');
            _strip.Text = string.Join("\n", lines.Select(l => NetworkCard.EllipsizeToWidth(l, _strip.Font, avail)));
        }
        else
        {
            _strip.Text = NetworkCard.EllipsizeToWidth(_strip.Text, _strip.Font, avail);
        }
        // The eGPU toggle adds/removes the strip's second line. An AutoSize label grows
        // DOWNWARD from its top-left corner, so a line-count change must re-anchor the
        // footer immediately — otherwise a dead band lingers at the card's bottom edge
        // until the next window resize. This is the "bounce back" the toggle needs.
        int lineCount = _stripRow1.Count > 0 ? 2 : 1;
        if (lineCount != _stripLines)
        {
            _stripLines = lineCount;
            AnchorFooter();
        }
        AlignStripDots();
    }

    /// <summary>Hides or reveals the legend strip (the bolt glyph is the button). The
    /// strip's height is the footer's only vertical budget, so collapsing it hands every
    /// freed pixel to the chart: AnchorFooter re-derives the chart bounds from the (zero or
    /// real) footer height, and AlignStripDots hides the dots with the text. The choice is
    /// persisted, so the app reopens however the user left it — exactly like the header
    /// collapse.</summary>
    private void ToggleLegend()
    {
        _legendHidden = !_legendHidden;
        Settings.SetPowerLegendHidden(_legendHidden);
        _strip.Visible = !_legendHidden;
        AnchorFooter(); // chart bounds and dot visibility follow the footer height
    }

    /// <summary>Rebuilds the stack's band structure from the current GPU list:
    /// main stack bottom-up = [cpu, internal GPUs..., rest]; external GPUs get their
    /// own bands that float above the main stack with a visible gap.</summary>
    private void ConfigureBands()
    {
        int internalCount = _gpus.Count(g => !Settings.IsExternalGpu(g.Name));
        int externalCount = _gpus.Count(g => Settings.IsExternalGpu(g.Name));
        int bandCount = 1 + internalCount + 1 + externalCount; // cpu + internals + rest + externals

        var mask = new bool[bandCount];
        var colors = new Color[bandCount];
        int i = 0;
        colors[i++] = StripColours[0]; // cpu — cool cyan (same hue language as the storage graph)
        for (int k = 0; k < internalCount; k++) colors[i++] = StripColours[1]; // internal GPUs — warm amber
        colors[i++] = StripColours[2]; // rest allowance — neutral grey (it IS an estimate, not a measurement)
        for (int k = 0; k < externalCount; k++) { mask[i] = true; colors[i++] = StripColours[3]; } // external GPUs — violet, flagged external so PowerStack floats them above the gap
        _stack.Configure(bandCount, mask, colors);
    }

    /// <summary>Fake-but-plausible content for the demo/diagnostics render pass:
    /// a breathing CPU band, a busier GPU band, the flat rest allowance, and one
    /// external-PSU band floating above the gap so the eGPU treatment is QA-able.</summary>
    internal void DemoPopulate()
    {
        _demo = true;
        _sig = "demo";
        ConfigureDemoBands();
        _stack.Clear();
        float[] last = null!;
        for (int i = 0; i < 40; i++)
        {
            float t = i / 39f;
            // Amplitudes mirror real load swings (idle->load), so the QA render shows
            // what the stacked bands actually do under real use, not a flat ribbon.
            float cpu = 70f + 60f * (float)Math.Sin(t * Math.PI * 2.0);
            float gpu = 150f + 110f * (float)Math.Sin(t * Math.PI * 3.0 + 1.1);
            float ext = 70f + 50f * (float)Math.Sin(t * Math.PI * 1.5 + 0.4);
            last = new[] { cpu, gpu, RestAllowance, ext };
            _stack.Push(last);
        }
        // Big number and strip derive from the last sample so the demo never contradicts
        // itself. The strip mirrors the LIVE structure (ext gpu on its own second line),
        // so the QA render exercises the two-line dot alignment too.
        double cpuW = last[0], gpuW = last[1], extW = last[3];
        _big.Text = $"≈ {(int)Math.Round(cpuW + gpuW + RestAllowance)} W";
        _stripRow0.Clear();
        _stripRow0.Add(($"cpu {(int)Math.Round(cpuW)} W", _stripDots[0]));
        _stripRow0.Add(($"gpu {(int)Math.Round(gpuW)} W", _stripDots[1]));
        _stripRow0.Add(($"misc ≈{RestAllowance} W", _stripDots[2]));
        _stripRow1.Clear();
        _stripRow1.Add(($"eGPU {(int)Math.Round(extW)} W — excl.", _stripDots[3]));
        _strip.Text = string.Join(StripSep, _stripRow0.Select(i => i.Text)) + "\n" + _stripRow1[0].Text;
        Relayout(); // → AlignStripDots places the dots
    }

    private void ConfigureDemoBands()
    {
        // Demo band layout mirrors a real two-GPU machine: [cpu, internal gpu, rest, external gpu].
        _stack.Configure(4, new[] { false, false, false, true }, StripColours);
    }
}