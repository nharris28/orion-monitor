using System.Drawing;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>
/// Named layout constants shared by the cards and the main form,
/// replacing the previously repeated magic numbers.
/// </summary>
internal static partial class UiLayout // named UiLayout to avoid colliding with the Control.Layout event
{
    // ---- card interior ----
    internal const int Padding    = 14;  // card inner padding (left/right)
    internal const int TitleTop   = 11;  // title / dropdown label Y
    internal const int GlyphTop   = 12;  // glyph icon Y
    internal const int GlyphSize  = 26;  // glyph icon box (26x26)
    internal const int RamGlyphW  = 40;  // RAM DIMM is a wide, short icon → wider box so it reads proportionate to the other glyphs
    internal const int DriveGlyphW = 54;  // SSD is a wide, short M.2 icon → wider box so it reads proportionate to the other glyphs
    internal const int GpuGlyphW  = 48;  // GPU (PCB + fan) is a wide, short icon → wider box so it reads proportionate and never clips
    internal const int NetGlyphW  = 60;  // network card: WiFi + Ethernet glyph pair is two symbols side by side → widest glyph box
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
    internal const int RingTop    = 102; // usage ring's initial Y; PlaceRing sets the live position
    internal const int RingSize   = 61;  // usage ring width/height (CPU/RAM/GPU/storage temp cards) — +5% per user request
    internal const int RingSizeStorage = 58; // Drive Health card hero gauge base size only (temp cards now all use RingSize)
    internal const int HeroMin = 14;         // smallest headline height
    internal const float SubMinPt = 4f;      // smallest sub-label size, for extremely short cards only
    internal const float HeroShare = 0.45f; // share of a short card's body the temperature takes; its ring gets the rest
    internal const int BarHeight  = 12;  // temperature bar height — tall enough that the pill end-caps render as clean, symmetric semicircles at every DPI

    internal const int BarBottom  = 20;  // distance from card bottom to the bar
    internal const float CardRadius = 12f; // card corner radius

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

    /// <summary>
    /// Height of a card's title band. The title font is scaled in points (so it grows with
    /// the system DPI), while the old fixed 20px band did not — at 150%+ DPI the font was
    /// taller than the band and descenders ("g", "y") hard-clipped. This helper is always at
    /// least as tall as the font's real pixel height, so every card title (plain label or
    /// picker) fits at any DPI and all cards align to the same band.
    /// </summary>
    internal static int TitleBandH(float s, Font titleFont) =>
        Math.Max(CardScale.L(20, s), titleFont.Height + 2);

    /// <summary>
    /// Places a temperature with its usage ring directly below it. The stack
    /// title → temp → ring → bar always fits: on a short card the number moves up toward the
    /// title and shrinks, so the ring keeps its place.
    /// </summary>
    internal static void PlaceGauge(Label big, UsageRing ring, int titleBottom, LoadBar bar, float s, int pad)
    {
        var full = ScaledFonts.Get(s).Big;
        int gap = CardScale.L(4, s);
        int ringWant = CardScale.L(RingSize, s);
        int top = CardScale.L(BigTempTop, s);
        int wantStack = full.Height + ringWant + gap;
        if (bar.Top - top < wantStack)
            top = Math.Max(titleBottom + CardScale.L(2, s), Math.Min(top, bar.Top - wantStack));

        int budget = Math.Max(0, bar.Top - top - gap);
        big.Font = budget < full.Height + ringWant ? FitHero((int)(budget * HeroShare), s, exact: false) : full;
        big.Location = new Point(pad, top);
        PlaceRing(ring, big, bar, s);
    }

    /// <summary>
    /// Places the usage ring below the temperature, sized to the gap above the bar. Its left
    /// edge is fixed at the card's padding, so it never slides as the digits change and every
    /// card's ring lines up. Also run on each reading, since the label can resize itself.
    /// </summary>
    internal static void PlaceRing(UsageRing ring, Label big, LoadBar bar, float s)
    {
        int gap = CardScale.L(4, s);
        int top = big.Bottom + gap;
        int size = Math.Min(CardScale.L(RingSize, s), Math.Max(20, bar.Top - top - gap));
        ring.Bounds = new Rectangle(CardScale.L(Padding, s), top, size, size);
        ring.BringToFront();
    }

    /// <summary>
    /// Places a headline number that has no ring (clock speed, watts) between the title and
    /// <paramref name="bottom"/>. It keeps its full size whenever that fits and never eats
    /// the <paramref name="reserveBelow"/> px its card needs beneath it. When something shares
    /// its row, <paramref name="maxWidth"/> caps the width.
    /// </summary>
    internal static void PlaceHero(Label big, int titleBottom, int bottom, float s, int pad, int reserveBelow = 0, int maxWidth = int.MaxValue)
    {
        int limit = bottom - CardScale.L(4, s) - reserveBelow;
        int bandTop = titleBottom + CardScale.L(2, s);
        var font = FitHero(limit - bandTop, s);
        int fullH = font.Height;
        string widest = WidestDigits(big.Text);
        for (int px = font.Height - 1; px >= CardScale.L(HeroMin, s) && TextRenderer.MeasureText(widest, font).Width > maxWidth; px--)
            font = FitHero(px, s);
        // Narrowing keeps the number centred where the full-size one would be.
        int top = Math.Max(bandTop, Math.Min(CardScale.L(BigTempTop, s), limit - fullH));
        big.Font = font;
        big.Location = new Point(pad, top + (fullH - font.Height) / 2);
    }

    /// <summary>The text with every digit as wide as a digit can be. Layouts measure this, so
    /// nothing resizes or moves as a live number changes.</summary>
    internal static string WidestDigits(string text) => string.Concat(text.Select(c => char.IsDigit(c) ? '8' : c));

    /// <summary>The largest size, up to the given sub-label font, at which one line fits the width.</summary>
    internal static Font FitSubWidth(Font sub, string text, int maxWidth)
    {
        var font = sub;
        for (float pt = sub.SizeInPoints - 0.5f; pt >= SubMinPt && TextRenderer.MeasureText(text, font).Width > maxWidth; pt -= 0.5f)
            font = ScaledFonts.SubAtPt(sub, pt);
        return font;
    }

    /// <summary>The headline font at this card scale, shrunk only if the height demands it.</summary>
    private static Font FitHero(int heightBudget, float s, bool exact = true)
    {
        var full = ScaledFonts.Get(s).Big;
        int floor = CardScale.L(HeroMin, s);
        return exact ? FitHeroWithin(heightBudget, full.Height, floor, full)
                     : ScaledFonts.BigFit(full, Math.Min(full.Height, Math.Max(floor, heightBudget)));
    }

    /// <summary>
    /// Shrinks a hero font until its real rendered height fits <paramref name="heightBudget"/>,
    /// never below <paramref name="floor"/>. BigFit's 0.5pt quantization can overshoot the
    /// requested height by a pixel or two, so we step down in whole-px requests until the
    /// actual font height stops shrinking (the floor) or fits.
    /// </summary>
    private static Font FitHeroWithin(int heightBudget, int fontWant, int fontFloor, Font reference)
    {
        int target = Math.Max(Math.Min(heightBudget, fontWant), fontFloor);
        if (target >= fontWant) return reference;
        var cand = ScaledFonts.BigFit(reference, target);
        int lastH = cand.Height;
        while (cand.Height > target)
        {
            var next = ScaledFonts.BigFit(reference, target - 1);
            if (next.Height >= lastH) break; // floor reached — nothing smaller exists
            cand = next;
            lastH = cand.Height;
        }
        return cand;
    }

    /// <summary>
    /// Picks the largest sub-label font (0.5pt quantized steps) whose <paramref name="lines"/>-line
    /// stack fits within availableH pixels, and returns the font together with the box height
    /// and line pitch used for the fit, so callers place the lines with the exact metrics
    /// that were solved. This is the single source of truth for the sub-label stack: the
    /// font and the placement can never disagree, which is what keeps the metric lines
    /// inside the card on wide-and-short cards.
    /// </summary>
    internal static (Font font, int boxH, int pitch) FitSubStack(Font sub, int availableH, int lines = 3)
    {
        int gaps = lines - 1;
        if (availableH <= 0) return (sub, 0, 0);
        var (boxH0, pitch0) = SubMetrics(null!, sub);
        if (gaps * pitch0 + boxH0 <= availableH) return (sub, boxH0, pitch0);

        // Step the font down in 0.5pt increments until the stack truly fits.
        float startPt = (float)Math.Floor(sub.SizeInPoints * 2f) / 2f;
        for (float pt = startPt - 0.5f; pt >= 4f; pt -= 0.5f)
        {
            var f = ScaledFonts.SubAtPt(sub, pt);
            var (b, p) = SubMetrics(null!, f);
            if (gaps * p + b <= availableH) return (f, b, p);
        }

        // Emergency compression: even the 4pt stack does not fit (extremely short card).
        // Compress the inter-line pitch so every line stays inside the card instead of
        // spilling past its edge. Lines nearly touch, but nothing is ever clipped.
        var fMin = ScaledFonts.SubAtPt(sub, 4f);
        var (bMin, pMin) = SubMetrics(null!, fMin);
        int tightPitch = Math.Min(pMin, Math.Max(0, (availableH - bMin) / Math.Max(1, gaps)));
        return (fMin, bMin, tightPitch);
    }

    /// <summary>Font-only convenience wrapper around <see cref="FitSubStack"/>.</summary>
    internal static Font FitSubFont(Font sub, int availableH) => FitSubStack(sub, availableH).font;

    /// <summary>
    /// Lays out a standard card's interior at the scale implied by the card's current size:
    /// title, glyph, temperature, sub-labels, bar and ring all grow/shrink together,
    /// so a resized card stays filled and proportioned instead of gaining dead space.
    /// </summary>
    internal static void ScaleCard(Panel card, Label title, Glyph glyph, Label big, Label sub1, Label sub2, Label sub3, LoadBar bar, UsageRing ring, Label? hdr = null, RamSlots? slots = null)
    {
        int cw = card.ClientSize.Width, ch = card.ClientSize.Height;
        float s = CardScale.Factor(cw, ch);
        int pad = CardScale.L(Padding, s);
        var f = ScaledFonts.Get(s);

        title.Font = f.Title;
        int gw = CardScale.L(glyph.UnscaledBox.w, s);
        int gh = CardScale.L(glyph.UnscaledBox.h, s);
        // Fixed band, text vertically centred on the band's midline: every card title sits
        // at the same vertical position at any DPI, and the band is never shorter than the
        // font so descenders ("g", "y") can never clip. The band is opaque and WinForms
        // paints earlier-added controls IN FRONT of later ones, so its width must stop
        // before the glyph box — otherwise it covers the glyph completely (this is how
        // the CPU/RAM glyphs disappeared when the band became full-width).
        // Header companion line (RAM's used/total GB): right-aligned just before the glyph
        // box, centred on the title band's midline. When it has text, the title yields
        // width so the two never collide; when empty (other cards) it stays invisible.
        int hdrW = 0;
        if (hdr != null)
        {
            hdr.Font = f.Title;
            if (!string.IsNullOrEmpty(hdr.Text))
            {
                var m = TextRenderer.MeasureText(hdr.Text, hdr.Font, Size.Empty, TextFormatFlags.NoPadding);
                // The Label lays its text out with word-wrap enabled internally, so it wraps
                // (the wrapped tail then clips against the fixed band height) whenever the
                // string is a couple of px wider than the label. The NoPadding measurement
                // underestimates that requirement by 2-3px at every DPI, so size the label
                // from the wider of the two measurements to guarantee one line always fits.
                hdrW = Math.Max(m.Width, TextRenderer.MeasureText(hdr.Text, hdr.Font).Width);
                int bandH = UiLayout.TitleBandH(s, f.Title);
                // Bottom-anchor the companion line to the glyph's VISIBLE art bottom, not the
                // title band's midline. Glyph.DrawRam renders the DIMM art at 50% of the
                // glyph box height, vertically centred, so the visible art bottom is
                // GlyphTop + 0.75*gh (the control's own bottom sits further down). The label
                // centres its text CELL in its box (TextAlign=MiddleRight), but the cell is
                // taller than the ink (leading + descender space below the baseline), so the
                // cell box alone leaves the digits floating a few px above the art. TextInk
                // measures the string's real ink gap so the pixel bottom of the numbers
                // lands exactly on the pixel bottom of the DIMM art, at any DPI.
                int artBottom = CardScale.L(GlyphTop, s) + (int)Math.Round(gh * 0.75f);
                int gapCell = TextInk.GapBelowInk(hdr.Text, hdr.Font);
                // The label centres the text CELL in its box, and the ink sits gapCell px
                // ABOVE the cell bottom, so the box top must be LOWERED by gapCell (not
                // raised) for the ink bottom to land exactly on the art bottom.
                int hdrY = artBottom + gapCell - (m.Height + bandH) / 2;
                hdr.Bounds = new Rectangle(cw - gw - pad - hdrW - CardScale.L(8, s),
                                          hdrY, hdrW + CardScale.L(8, s), bandH);
            }
            else hdr.Bounds = Rectangle.Empty;
        }
        int titleW = Math.Max(80, cw - pad * 2 - gw - CardScale.L(20, s) - (hdrW > 0 ? hdrW + CardScale.L(10, s) : 0));
        title.Bounds = new Rectangle(pad, CardScale.L(TitleTop, s), titleW, UiLayout.TitleBandH(s, f.Title));

        glyph.Size = new Size(gw, gh);
        glyph.Location = new Point(cw - gw - pad, CardScale.L(GlyphTop, s));

        int bh = CardScale.L(BarHeight, s);
        int barTop = ch - CardScale.L(8, s) - bh;
        bar.Bounds = new Rectangle(pad + 2, barTop, cw - (pad + 2) * 2, bh);
        PlaceGauge(big, ring, title.Bottom, bar, s, pad);

        int subY = CardScale.L(Sub1Top, s);
        // Solve the font AND the placement metrics together so the three lines can never
        // disagree with the available space (no Math.Max floor: a truly short card must
        // be allowed to compress rather than overflow past the bar).
        var (subFont, subBoxH, subPitch) = FitSubStack(f.Sub, barTop - CardScale.L(4, s) - subY);
        sub1.Font = subFont;
        sub2.Font = subFont;
        sub3.Font = subFont;
        sub1.Bounds = new Rectangle(pad, subY, cw - pad * 2, subBoxH);
        sub2.Bounds = new Rectangle(pad, subY + subPitch, cw - pad * 2, subBoxH);
        sub3.Bounds = new Rectangle(pad, subY + 2 * subPitch, cw - pad * 2, subBoxH);

        // RAM slot population map (RAM card only): fills the dead zone to the RIGHT
        // of the temperature and its ring (clear of the full ring width, so the map doesn't
        // shift as the ring's size changes), spanning the sub-label band down to the bar.
        // Hidden on pathologically small cards.
        if (slots != null)
        {
            slots.Font = f.Sub;
            int left = Math.Max(big.Right, pad + CardScale.L(RingSize, s)) + CardScale.L(12, s);
            int bottom = barTop - CardScale.L(4, s);
            int w = cw - pad - left, h = bottom - subY;
            slots.Visible = w > 40 && h > 8;
            slots.Bounds = new Rectangle(left, subY, Math.Max(0, w), Math.Max(0, h));
        }

    }

    // ---- main form ----
    internal const int Margin  = 16;    // panel outer margin
    internal const int Gap     = 14;    // gap between cards
    internal const int IconBtn = 28;    // header/footer icon button (100% DPI reference)
    internal const int HeaderH = 52;    // header height (100% DPI reference)
    internal const int CollapsedHeaderH = 24; // height of the header strip when collapsed (just the chevron button)
    internal const int FooterH = 34;    // footer height (100% DPI reference)

    // ---- DPI-scaled form chrome ----
    // The header/footer strips and their icon buttons (+, padlock, "?", gear) are laid
    // out in PHYSICAL pixels, so on a high-DPI display they render visibly smaller than
    // the card content beside them unless every chrome dimension derives from one scale
    // factor. These helpers are the single source of truth for that factor — both
    // MainForm.LayoutUi and LayoutMonitorPanel use them, so the values can never drift.

    /// <summary>Chrome scale factor: 1.0 at 96 DPI, proportional above, capped at 2.0.</summary>
    internal static float ChromeScale(int dpi) => dpi <= 0 ? 1f : Math.Clamp(dpi / 96f, 1f, 2f);
    /// <summary>Physical size of the header/footer icon buttons (28 px at 100%).</summary>
    internal static int IconBtnPx(float scale) => (int)Math.Round(IconBtn * scale);
    /// <summary>Header strip height at the given chrome scale (52 px at 100%).</summary>
    internal static int HeaderHFor(float scale) => (int)Math.Round(HeaderH * scale);
    /// <summary>Footer strip height at the given chrome scale (34 px at 100%).</summary>
    internal static int FooterHFor(float scale) => (int)Math.Round(FooterH * scale);

}
