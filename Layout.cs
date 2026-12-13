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
    internal const int BigTempTop = 46;  // large temperature label Y
    // Sub-labels use a 28px vertical pitch with a 24px box so each line has clear
    // breathing room above/below the 9pt text — no clipping or cramped baseline overlap,
    // even at 150%+ DPI where the scaled font is taller.
    internal const int Sub1Top    = 50;  // first sub-label Y
    internal const int Sub2Top    = 78;  // second sub-label Y (50 + 28 pitch)
    internal const int Sub3Top    = 106; // third sub-label Y (78 + 28 pitch) — GPU amps / CPU metrics
    internal const int SubHeight  = 24;  // sub-label box height (taller than the 9pt text)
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
        sub1.Bounds = new Rectangle(pad, CardScale.L(Sub1Top, s), cw - pad * 2, CardScale.L(SubHeight, s));
        sub2.Bounds = new Rectangle(pad, CardScale.L(Sub2Top, s), cw - pad * 2, CardScale.L(SubHeight, s));
        sub3.Bounds = new Rectangle(pad, CardScale.L(Sub3Top, s), cw - pad * 2, CardScale.L(SubHeight, s));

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
}
