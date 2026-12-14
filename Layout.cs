using System.Drawing;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>
/// Named layout constants shared by the cards and the main form,
/// replacing the previously repeated magic numbers.
/// </summary>
internal static class UiLayout // named UiLayout to avoid colliding with the Control.Layout event
{
    // ---- card interior ----
    internal const int Padding    = 14;  // card inner padding (left/right)
    internal const int TitleTop   = 11;  // title / dropdown label Y
    internal const int GlyphTop   = 12;  // glyph icon Y
    internal const int GlyphSize  = 26;  // glyph icon box (26x26)
    internal const int RamGlyphW  = 40;  // RAM DIMM is a wide, short icon → wider box so it reads proportionate to the other glyphs
    internal const int DriveGlyphW = 54;  // SSD is a wide, short M.2 icon → wider box so it reads proportionate to the other glyphs
    internal const int GpuGlyphW  = 48;  // GPU (PCB + fan) is a wide, short icon → wider box so it reads proportionate and never clips
    internal const int BigTempTop = 46;  // large temperature label Y
    // Sub-labels: Sub1Top is the anchor Y for the first line. The box height and the
    // vertical pitch between lines are NOT fixed constants — they are derived at layout
    // time from the font's real pixel height (see SubMetrics), which already reflects both
    // the card scale and the system DPI. That is what keeps descenders (the "g" in
    // "core avg") from clipping at 125/150/175/200% scales.
    internal const int Sub1Top    = 50;  // first sub-label Y (anchor for the three metric lines)
    // The next two are only used as sensible initial-construction defaults (the live
    // DPI-aware layout recomputes them on the first ScaleCard / Relayout pass).
    internal const int Sub2Top    = 78;  // initial default Y for the second sub-label
    internal const int Sub3Top    = 106; // initial default Y for the third sub-label
    internal const int SubHeight  = 26;  // initial default sub-label box height
    internal const int IoBlockHeight = 42; // storage read/write block: two right-aligned lines (read above, write below)
    internal const int RingTop    = 102; // usage ring Y — below the 30 pt temp text and sub-labels with clearance
    internal const int RingSize   = 58;  // usage ring width/height — proportional to the temperature number
    internal const int BarHeight  = 12;  // temperature bar height — tall enough that the pill end-caps render as clean, symmetric semicircles at every DPI
    // (kept as a fallback; live placement is done by PlaceRing below)

    internal const int BarBottom  = 20;  // distance from card bottom to the bar
    internal const float CardRadius = 12f; // card corner radius

    // Places the usage ring directly below the temperature label, left-aligned with it,
    // sized to fit in the gap between the label's real bottom edge and the bar's top edge.
    // Deriving the position from the actual control heights (not fixed constants) keeps the
    // ring unclipped and non-overlapping at every DPI scale and every card size.
    /// <summary>
    /// DPI-aware box height and line pitch for a sub-label of the given font.
    /// The font's real pixel height already reflects both the card scale (the font is
    /// 9pt × scale) and the system DPI, so sizing the box from it — instead of a fixed
    /// pixel constant — guarantees ascenders and descenders always fit at any scale.
    /// </summary>
    internal static (int boxH, int pitch) SubMetrics(Control card, Font font)
    {
        // Base the box on the font's REAL pixel line height (ascent + descent), not just
        // the bare EM square. font.Height already reflects both the card scale (9pt × scale)
        // and the system DPI, so sizing from it stays correct at every scale (100/125/150/
        // 200%) and on every monitor. This is what keeps descenders (the "g" in "core avg")
        // from being clipped at 100%, where a bare-EM box (em × 1.40) runs tight against
        // the actual glyph height and the metric lines look cramped.
        int textH = Math.Max(8, font.Height);
        int boxH  = (int)Math.Ceiling(textH * 1.22f);  // box that comfortably contains full glyphs
        int gap   = (int)Math.Ceiling(textH * 0.32f);  // even, visible gap between the metric lines
        return (boxH, boxH + gap);
    }

    internal static void PlaceRing(Control ring, Control tempLabel, Control bar, float scale = 1f)
    {
        int gap = CardScale.L(4, scale);
        int top = tempLabel.Bottom + gap;
        int room = bar.Top - top - gap;
        int maxSize = CardScale.L(RingSize, scale);
        int size = Math.Min(maxSize, Math.Max(20, room));
        ring.Size = new Size(size, size);
        ring.Location = new Point(CardScale.L(Padding, scale), top);
        ring.BringToFront();
    }

    /// <summary>
    /// Lays out a standard card's interior at the scale implied by the card's current size:
    /// title, glyph, temperature, sub-labels, bar and ring all grow/shrink together,
    /// so a resized card stays filled and proportioned instead of gaining dead space.
    /// </summary>
    internal static void ScaleCard(Panel card, Label title, Glyph glyph, Label big, Label sub1, Label sub2, Label sub3, LoadBar bar, UsageRing ring)
    {
        int cw = card.ClientSize.Width, ch = card.ClientSize.Height;
        float s = CardScale.Factor(cw, ch);
        int pad = CardScale.L(Padding, s);
        var f = ScaledFonts.Get(s);

        title.Font = f.Title;
        title.Location = new Point(pad, CardScale.L(TitleTop, s));

        int gw = CardScale.L(glyph.UnscaledBox.w, s);
        int gh = CardScale.L(glyph.UnscaledBox.h, s);
        glyph.Size = new Size(gw, gh);
        glyph.Location = new Point(cw - gw - pad, CardScale.L(GlyphTop, s));

        big.Font = f.Big;
        big.Location = new Point(pad, CardScale.L(BigTempTop, s));

        sub1.Font = f.Sub;
        sub2.Font = f.Sub;
        sub3.Font = f.Sub;
        var (subBoxH, subPitch) = SubMetrics(card, f.Sub);
        int subY = CardScale.L(Sub1Top, s);
        sub1.Bounds = new Rectangle(pad, subY, cw - pad * 2, subBoxH);
        sub2.Bounds = new Rectangle(pad, subY + subPitch, cw - pad * 2, subBoxH);
        sub3.Bounds = new Rectangle(pad, subY + 2 * subPitch, cw - pad * 2, subBoxH);

        int bh = CardScale.L(BarHeight, s);
        bar.Bounds = new Rectangle(pad + 2, ch - CardScale.L(8, s) - bh, cw - (pad + 2) * 2, bh);

        PlaceRing(ring, big, bar, s);
    }

    // ---- main form ----
    internal const int Margin  = 16;    // panel outer margin
    internal const int Gap     = 14;    // gap between cards
    internal const int HeaderH = 52;    // header height
    internal const int FooterH = 34;    // footer height

    // ---- options panel buttons ----
    internal const int BtnW   = 150;   // button width
    internal const int BtnH   = 52;    // button height
    internal const int BtnGap = 14;    // gap between buttons

    // ---- options panel: dynamic scaling ----
    // The Options panel spans the window below the header. Its contents are measured at
    // the reference scale on the current display, then the whole tab is shrunk to fit the
    // available height, so resizing fills the panel with no clipping at any window size or
    // display DPI (fonts and spacing both scale linearly with s, so the fit is exact).
    internal static void ScaleOptions(Panel panel, OptionsRefs o)
    {
        int ph = panel.ClientSize.Height;
        if (panel.ClientSize.Width <= 0 || ph <= 0) return;

        // Measure the natural content height at s = 1, then fit it to the panel height.
        // The panel has AutoScroll OFF (this content is designed to scale-to-fit, so it never
        // needs to scroll). That is important: if AutoScroll were on, the s=1 measurement pass
        // would briefly overflow, auto-show scrollbars, and shrink the client area we are
        // fitting into -- a feedback loop that pushes the content down and clips the last row.
        // A 20px slack leaves a comfortable breathing margin below the last control; the clamp
        // keeps the text legible even on very high-DPI displays. The floor must stay low enough
        // that the content still fits inside the MINIMUM window size (680x600 -> ~548px panel)
        // at 150% DPI, otherwise the last section clips at the default window size.
        int naturalH = Math.Max(1, LayoutOptions(panel, o, 1.0f));
        float s = Math.Clamp((ph - 20) / (float)naturalH, 0.55f, 2.3f);
        LayoutOptions(panel, o, s);
    }

    /// <summary>
    /// Positions every Options control at scale <paramref name="s"/> and returns the
    /// content's bottom edge (used by <see cref="ScaleOptions"/> to compute a scale that fits).
    /// Button widths are derived from the panel width, so the content never overflows
    /// horizontally; the tab scales as a unit so text stays proportionate with no dead spots.
    /// </summary>
    private static int LayoutOptions(Panel panel, OptionsRefs o, float s)
    {
        int pw = panel.ClientSize.Width;
        int L(float v) => CardScale.L(v, s);   // scale a design-space length

        int ml = L(36);
        int gap = L(14);
        int contentW = Math.Max(120, pw - ml * 2);
        var f = OptionsFonts.Get(s);

        // Scale each custom control's internal text/box so it stays proportionate.
        o.UnitC.TextScale = o.UnitF.TextScale = o.UnitK.TextScale = s;
        o.Win10.TextScale = o.Win30.TextScale = o.Win60.TextScale = s;
        o.Record.TextScale = o.Export.TextScale = o.Restore.TextScale = o.Update.TextScale = s;
        o.WinCustom.TextScale = s;

        int bh = L(52);
        int bw3 = (contentW - 2 * gap) / 3;           // three-across (unit) buttons
        int inW = L(64);                              // custom window input width
        int bw4 = (contentW - 3 * gap - inW) / 3;     // window buttons + the input

        int y = L(16);
        o.Heading.Font = f.Heading;
        o.Heading.Location = new Point(ml, y);
        y += f.Heading.Height + L(8);

        // ---- temperature unit ----
        y = OptSub(o.UnitSub, ml, y, f.Sub, L(6));
        int rowY = y + L(8);
        OptThree(o.UnitC, o.UnitF, o.UnitK, ml, rowY, bw3, bh, gap);
        y = rowY + bh + L(16);

        // ---- storage graph window (3 buttons + custom input; hint on its own line) ----
        y = OptSub(o.WinSub, ml, y, f.Sub, L(6));
        rowY = y + L(8);
        int x = ml;
        o.Win10.Bounds = new Rectangle(x, rowY, bw4, bh); x += bw4 + gap;
        o.Win30.Bounds = new Rectangle(x, rowY, bw4, bh); x += bw4 + gap;
        o.Win60.Bounds = new Rectangle(x, rowY, bw4, bh); x += bw4 + gap;
        o.WinCustom.Bounds = new Rectangle(x, rowY, inW, bh);
        y = rowY + bh + L(8);
        o.WinHint.Font = f.Hint;
        o.WinHint.Location = new Point(ml, y);
        y += f.Hint.Height + L(12);

        // ---- diagnostics ----
        y = OptSub(o.LogSub, ml, y, f.Sub, L(6));
        y = OptHint(o.LogHint, ml, y, f.Hint, L(2));
        y += L(6);
        o.Record.Bounds = new Rectangle(ml, y, bw3, bh);
        y += bh + L(12);
        y = OptHint(o.ExportHint, ml, y, f.Hint, L(2));
        y += L(6);
        o.Export.Bounds = new Rectangle(ml, y, bw3, bh);
        y += bh + L(16);

        // ---- defaults ----
        y = OptSub(o.DefaultsSub, ml, y, f.Sub, L(6));
        y = OptHint(o.DefaultsHint, ml, y, f.Hint, L(2));
        y += L(6);
        o.Restore.Bounds = new Rectangle(ml, y, bw3, bh);
        y += bh + L(16);

        // ---- updates ----
        y = OptSub(o.UpdateSub, ml, y, f.Sub, L(6));
        y = OptHint(o.UpdateHint, ml, y, f.Hint, L(2));
        y += L(6);
        o.Update.Bounds = new Rectangle(ml, y, bw3, bh);
        return y + bh;
    }

    private static int OptSub(Label sub, int x, int y, Font font, int adv)
    {
        sub.Font = font;
        sub.Location = new Point(x, y);
        return y + font.Height + adv;
    }

    private static int OptHint(Label hint, int x, int y, Font font, int adv)
    {
        hint.Font = font;
        hint.Location = new Point(x, y);
        return y + font.Height + adv;
    }

    private static void OptThree(SegButton a, SegButton b, SegButton c, int x, int y, int bw, int bh, int gap)
    {
        a.Bounds = new Rectangle(x, y, bw, bh);
        b.Bounds = new Rectangle(x + bw + gap, y, bw, bh);
        c.Bounds = new Rectangle(x + 2 * (bw + gap), y, bw, bh);
    }
}

/// <summary>
/// Bundles every control on the Options tab so <see cref="UiLayout.ScaleOptions"/> can
/// position them in one place without a 17-argument call.
/// </summary>
internal readonly struct OptionsRefs
{
    public readonly Label Heading, UnitSub, WinSub, WinHint, LogSub, LogHint, ExportHint, DefaultsSub, DefaultsHint, UpdateSub, UpdateHint;
    public readonly SegButton UnitC, UnitF, UnitK, Win10, Win30, Win60, Record, Export, Restore, Update;
    public readonly WindowInput WinCustom;

    public OptionsRefs(Label heading, Label unitSub, SegButton unitC, SegButton unitF, SegButton unitK,
        Label winSub, SegButton win10, SegButton win30, SegButton win60, WindowInput winCustom, Label winHint,
        Label logSub, Label logHint, SegButton record, Label exportHint, SegButton exportBtn,
        Label defSub, Label defHint, SegButton restore,
        Label updateSub, Label updateHint, SegButton update)
    {
        Heading = heading; UnitSub = unitSub; UnitC = unitC; UnitF = unitF; UnitK = unitK;
        WinSub = winSub; Win10 = win10; Win30 = win30; Win60 = win60; WinCustom = winCustom; WinHint = winHint;
        LogSub = logSub; LogHint = logHint; Record = record; ExportHint = exportHint; Export = exportBtn;
        DefaultsSub = defSub; DefaultsHint = defHint; Restore = restore;
        UpdateSub = updateSub; UpdateHint = updateHint; Update = update;
    }
}

/// <summary>
/// One cached font set per scale step for the Options tab, so continuous resizing does not
/// allocate (and leak) a new font per pixel. Scale steps are rounded to 0.02 and the oldest
/// sets are evicted once the cache grows past 10.
/// </summary>
internal static class OptionsFonts
{
    internal sealed class Set
    {
        public Font Heading { get; init; } = null!;
        public Font Sub { get; init; } = null!;
        public Font Hint { get; init; } = null!;
    }

    private static readonly Dictionary<float, Set> _cache = new();

    internal static Set Get(float s)
    {
        float key = (float)Math.Round(s, 2);
        if (!_cache.TryGetValue(key, out var set))
        {
            set = new Set
            {
                Heading = new Font("Segoe UI", 18f * key, FontStyle.Bold),
                Sub = new Font("Segoe UI", 9.5f * key),
                Hint = new Font("Segoe UI", 8.5f * key)
            };
            _cache[key] = set;
            if (_cache.Count > 10)
            {
                // Evict WITHOUT disposing: live controls may still hold references to
                // evicted fonts until their next layout pass, and disposing them mid-
                // resize could throw ObjectDisposedException during paint. The cache
                // stays bounded (<= 10 sets), so memory remains negligible and the
                // GC/finalizers reclaim the evicted font handles.
                _cache.Clear();
                _cache[key] = set;
            }
        }
        return set;
    }
}
