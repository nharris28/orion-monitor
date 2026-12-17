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
    internal const int RingTop    = 102; // usage ring Y — below the 30 pt temp text and sub-labels with clearance
    internal const int RingSize   = 58;  // usage ring width/height — proportional to the temperature number
    internal const int BarHeight  = 12;  // temperature bar height — tall enough that the pill end-caps render as clean, symmetric semicircles at every DPI
    // (kept as a fallback; live placement is done by PlaceRing below)

    internal const int BarBottom  = 20;  // distance from card bottom to the bar
    internal const float CardRadius = 12f; // card corner radius

    // Places the usage ring directly below the temperature label, horizontally centered
    // on the label's center line, sized to fit the gap between the label's real bottom
    // edge and the bar's top edge.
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

    /// <summary>
    /// Height of a card's title band. The title font is scaled in points (so it grows with
    /// the system DPI), while the old fixed 20px band did not — at 150%+ DPI the font was
    /// taller than the band and descenders ("g", "y") hard-clipped. This helper is always at
    /// least as tall as the font's real pixel height, so every card title (plain label or
    /// picker) fits at any DPI and all cards align to the same band.
    /// </summary>
    internal static int TitleBandH(float s, Font titleFont) =>
        Math.Max(CardScale.L(20, s), titleFont.Height + 2);

    internal static void PlaceRing(Control ring, Control tempLabel, Control bar, float scale = 1f)
    {
        int gap = CardScale.L(4, scale);
        int top = tempLabel.Bottom + gap;
        int room = bar.Top - top - gap;
        int maxSize = CardScale.L(RingSize, scale);
        int size = Math.Min(maxSize, Math.Max(20, room));
        ring.Size = new Size(size, size);
        // Center the ring under the temperature number's center line (the placement rule
        // from the user's red-ink annotations). The left clamp is a 2px margin rather than
        // the card padding: when the temp number is narrower than the ring, a padding clamp
        // would shove the ring to the card edge and break the center alignment; with this
        // margin the ring can only bleed a couple of px into the padding, never past the
        // card boundary, so the center line always matches the number's.
        int minX = CardScale.L(2, scale);
        int padX = CardScale.L(Padding, scale);
        // Centre on the digits only, not the trailing degree symbol: the AutoSize label
        // includes the ° glyph, which would visually shift the ring right of the number.
        string t = tempLabel.Text ?? "";
        int digits = 0;
        while (digits < t.Length && (char.IsDigit(t[digits]) || (digits == 0 && t[digits] == '-'))) digits++;
        int cx;
        if (digits > 0)
            cx = tempLabel.Left + TextRenderer.MeasureText(t.Substring(0, digits), tempLabel.Font).Width / 2;
        else
            cx = tempLabel.Left + tempLabel.Width / 2;
        int x = cx - size / 2;
        int maxX = (ring.Parent?.ClientSize.Width ?? int.MaxValue) - padX - size;
        x = Math.Max(minX, Math.Min(x, maxX));
        ring.Location = new Point(x, top);
        ring.BringToFront();
    }

    /// <summary>
    /// Places the big temperature label so the vertical stack title → temp → ring → bar
    /// always fits, even when a card is very wide and short (many cards in a small window).
    /// When the space between the title and the temperature bar is too tight for the full
    /// size font, the label is pulled up toward the title and its font is shrunk to fit,
    /// so the ring below it keeps a real size instead of collapsing.
    /// </summary>
    internal static void FitBigTemp(Label big, int titleBottom, int barTop, float s, int pad, bool reserveRing = true)
    {
        var f = ScaledFonts.Get(s);
        int gap = CardScale.L(4, s);
        int fontWant = f.Big.Height;
        int ringWant = reserveRing ? CardScale.L(RingSize, s) : 0;
        int fontFloor = CardScale.L(14, s);

        // Preferred Y; if the card is too short to fit font + ring below it, pull the
        // temperature up toward the title to reclaim the dead space.
        int top = CardScale.L(BigTempTop, s);
        int wantStack = fontWant + ringWant + gap;
        if (barTop - top < wantStack)
        {
            int tightTop = titleBottom + CardScale.L(2, s);
            top = Math.Max(tightTop, Math.Min(top, barTop - wantStack));
        }

        // Split the remaining budget: the ring gets priority, the font shrinks to fit.
        // The font takes ~45% of a tight budget so the ring keeps a readable size even on
        // wide-and-short cards (7+ cards in a small window).
        int budget = Math.Max(0, barTop - top - gap);
        if (budget < fontWant + ringWant)
        {
            int fontPx = Math.Min(fontWant, Math.Max(fontFloor, (int)(budget * 0.45f)));
            big.Font = ScaledFonts.BigFit(f.Big, fontPx);
        }
        else
        {
            big.Font = f.Big;
        }
        big.Location = new Point(pad, top);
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
        int gaps = Math.Max(1, lines - 1);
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
        int tightPitch = Math.Min(pMin, Math.Max(0, (availableH - bMin) / gaps));
        return (fMin, bMin, tightPitch);
    }

    /// <summary>Font-only convenience wrapper around <see cref="FitSubStack"/>.</summary>
    internal static Font FitSubFont(Font sub, int availableH) => FitSubStack(sub, availableH).font;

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
        int gw = CardScale.L(glyph.UnscaledBox.w, s);
        int gh = CardScale.L(glyph.UnscaledBox.h, s);
        // Fixed band, text vertically centred on the band's midline: every card title sits
        // at the same vertical position at any DPI, and the band is never shorter than the
        // font so descenders ("g", "y") can never clip. The band is opaque and WinForms
        // paints earlier-added controls IN FRONT of later ones, so its width must stop
        // before the glyph box — otherwise it covers the glyph completely (this is how
        // the CPU/RAM glyphs disappeared when the band became full-width).
        int titleW = Math.Max(80, cw - pad * 2 - gw - CardScale.L(20, s));
        title.Bounds = new Rectangle(pad, CardScale.L(TitleTop, s), titleW, UiLayout.TitleBandH(s, f.Title));

        glyph.Size = new Size(gw, gh);
        glyph.Location = new Point(cw - gw - pad, CardScale.L(GlyphTop, s));

        int bh = CardScale.L(BarHeight, s);
        int barTop = ch - CardScale.L(8, s) - bh;
        FitBigTemp(big, CardScale.L(TitleTop, s) + UiLayout.TitleBandH(s, f.Title), barTop, s, pad);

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

        bar.Bounds = new Rectangle(pad + 2, barTop, cw - (pad + 2) * 2, bh);

        PlaceRing(ring, big, bar, s);
    }

    // ---- main form ----
    internal const int Margin  = 16;    // panel outer margin
    internal const int Gap     = 14;    // gap between cards
    internal const int HeaderH = 52;    // header height
    internal const int CollapsedHeaderH = 24; // height of the header strip when collapsed (just the chevron button)
    internal const int FooterH = 34;    // footer height

    // ---- options panel buttons ----
    internal const int BtnW   = 150;   // button width
    internal const int BtnH   = 52;    // button height
    internal const int BtnGap = 14;    // gap between buttons

    // ---- options panel: grouped 2x2 card layout ----
    // The Options tab holds four grouped cards (OptionCard) arranged in a 2x2 grid:
    //   0 Temperature | 1 Storage Graph
    //   2 Diagnostics | 3 App
    // Each card fills its grid cell and lays out its own rows at a scale chosen to fit
    // that cell, so the tab always fills the window with no clipping at any size or DPI.
    // The panel has AutoScroll OFF on purpose (see MainForm): the content is measured
    // and scaled to fit on every resize, so scrollbars are never needed.
    internal const int OptContentTop = 40;  // first content row Y inside a group card (below the title)
    internal const int OptRowGap     = 12; // vertical gap between rows (design space)
    internal const int OptBtnH       = 44; // button row height (design space)
    internal const int OptInputW     = 64; // custom value input width (design space)

    /// <summary>
    /// Positions the group cards in a 2x2 grid filling the panel and lays out each card's
    /// interior. Card cells share the panel's Margin/Gap, mirroring the Monitor tab grid.
    /// </summary>
    internal static void ScaleOptionsCards(Panel panel, OptionCard[] cards)
    {
        if (panel is null || cards is null) return;
        int pw = panel.ClientSize.Width, ph = panel.ClientSize.Height;
        if (pw <= 0 || ph <= 0) return;
        int m = Margin, g = Gap;
        int cw = (pw - 2 * m - g) / 2;
        int ch = (ph - 2 * m - g) / 2;
        if (cw < 120 || ch < 90) return; // window smaller than the minimum; keep the last good layout
        for (int i = 0; i < cards.Length; i++)
        {
            cards[i].Bounds = new Rectangle(m + (i % 2) * (cw + g), m + (i / 2) * (ch + g), cw, ch);
            LayoutOptionCard(cards[i]);
        }
    }

    /// <summary>
    /// Lays out one group card's rows inside it at the scale that fits the cell.
    /// Hint-only rows stack single-line text; button rows share the row's width evenly
    /// (any <see cref="WindowInput"/> in the row gets its own fixed width).
    /// </summary>
    private static void LayoutOptionCard(OptionCard card)
    {
        int cw = card.ClientSize.Width, ch = card.ClientSize.Height;
        if (cw <= 0 || ch <= 0) return;
        var f1 = OptionsFonts.Get(1f);
        var rows = card.Rows;

        // Measure the natural content height in design space (s = 1), then fit it to the
        // cell. Fonts and spacing both scale linearly with s, so the fit is exact; the
        // clamp keeps text legible even at extreme sizes.
        int naturalH = OptContentTop;
        foreach (var row in rows)
            naturalH += (IsHintRow(row) ? f1.Hint.Height : OptBtnH) + OptRowGap;
        float s = Math.Clamp((ch - 24) / (float)Math.Max(1, naturalH), 0.55f, 2.3f);

        var f = OptionsFonts.Get(s);
        int L(float v) => CardScale.L(v, s);
        int pad = L(Padding);
        int contentW = Math.Max(60, cw - pad * 2);
        int hintH = f.Hint.Height;
        int rowGap = L(OptRowGap);
        int hGap = L(14);
        int inW = L(OptInputW);
        int y = L(OptContentTop);

        foreach (var row in rows)
        {
            if (IsHintRow(row))
            {
                foreach (var c in row)
                {
                    var lb = (Label)c;
                    // Fit the hint's font so the text always fits the card width —
                    // a single-line label would otherwise clip mid-word at narrow sizes.
                    lb.Font = OptionsFonts.FitFont(lb.Text, f.Hint.SizeInPoints, contentW - 2, bold: false);
                    lb.Bounds = new Rectangle(pad, y, contentW, hintH);
                }
                y += hintH + rowGap;
            }
            else
            {
                int bh = L(OptBtnH);
                int nInputs = 0, nButtons = 0;
                foreach (var c in row) { if (c is WindowInput) nInputs++; else nButtons++; }
                int bw = nButtons > 0 ? Math.Max(40, (contentW - inW * nInputs - hGap * (row.Length - 1)) / nButtons) : 0;
                int x = pad;
                foreach (var c in row)
                {
                    if (c is SegButton sb) sb.TextScale = s;
                    else if (c is WindowInput wi) wi.TextScale = s;
                    int w = c is WindowInput ? inW : bw;
                    c.Bounds = new Rectangle(x, y, w, bh);
                    x += w + hGap;
                }
                y += bh + rowGap;
            }
        }
        card.TextScale = s;
    }

    private static bool IsHintRow(Control[] row)
    {
        foreach (var c in row) if (c is not Label) return false;
        return true;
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
        public Font Hint { get; init; } = null!;
    }

    private static readonly Dictionary<float, Set> _cache = new();

    // Fonts keyed by exact point size (for width-fitted text). Bounded like the scale cache.
    private static readonly Dictionary<float, Font> _fontByPt = new();
    private static readonly Dictionary<float, Font> _boldByPt = new();

    private static Font GetFont(float pt, bool bold)
    {
        var cache = bold ? _boldByPt : _fontByPt;
        float key = (float)Math.Round(pt, 2);
        if (!cache.TryGetValue(key, out var f))
        {
            f = bold ? new Font("Segoe UI", key, FontStyle.Bold) : new Font("Segoe UI", key);
            cache[key] = f;
            if (cache.Count > 24)
            {
                // Evict WITHOUT disposing: live controls may still reference evicted fonts
                // until their next layout pass. The cache stays bounded, so handles are
                // reclaimed by the GC/finalizers without risking ObjectDisposedException.
                cache.Clear();
                cache[key] = f;
            }
        }
        return f;
    }

    /// <summary>
    /// Returns a cached Segoe UI font whose rendered width fits <paramref name="maxWidth"/> px.
    /// Starts at <paramref name="basePt"/> and steps down 0.25 pt at a time, never below
    /// 6 pt (legibility floor). This keeps option text (hints and buttons) fully visible
    /// at every window width instead of clipping mid-word.
    /// </summary>
    internal static Font FitFont(string text, float basePt, int maxWidth, bool bold)
    {
        if (maxWidth <= 0 || string.IsNullOrEmpty(text)) return GetFont(basePt, bold);
        float pt = basePt;
        while (pt > 6f && TextRenderer.MeasureText(text, GetFont(pt, bold)).Width > maxWidth)
            pt -= 0.25f;
        return GetFont(Math.Max(6f, pt), bold);
    }

    internal static Set Get(float s)
    {
        float key = (float)Math.Round(s, 2);
        if (!_cache.TryGetValue(key, out var set))
        {
            set = new Set
            {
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
