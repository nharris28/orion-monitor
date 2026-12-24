using System.Drawing;
using System.Windows.Forms;

namespace HwMonitor;

// Settings-window layout helpers (grouped-card stacking, option buttons, hint rows).
// Formerly part of Layout.cs, split out so Settings-window geometry lives apart from
// card-interior geometry. Partial class — the compiler stitches it back onto UiLayout.
internal static partial class UiLayout
{
    // ---- options panel buttons ----
    internal const int BtnW   = 150;   // button width
    internal const int BtnH   = 52;    // button height
    internal const int BtnGap = 14;    // gap between buttons

    // ---- options panel: grouped 2x2 card layout ----
    // The Settings window stacks grouped cards (OptionCard) vertically, one category at
    // a time. Every category renders at ONE standard scale -- 1.0 at 96 DPI, growing
    // proportionally with the window's DPI -- so buttons, hints and spacing are identical
    // across sections (a standardized, professional look). A section taller than the
    // window scrolls (the host panel's AutoScroll) instead of shrinking its controls.
    internal const int OptContentTop = 40;  // first content row Y inside a group card (below the title)
    internal const int OptRowGap     = 16; // vertical gap between rows (design space; 8px grid)
    internal const int OptBtnH       = 44; // button row height (design space)
    internal const int OptInputW     = 64; // custom value input width (design space)
    internal const int OptSwitchW    = 44; // ToggleSwitch track width (design space)
    internal const int OptInlineGap  = 8;  // gap between a control and the words beside it (design space)
    internal const int OptSwitchH    = 20; // ToggleSwitch track height (design space)

    /// <summary>Natural (design-space) content height of a group card: title band + every row.
    /// Hairline divider rows contribute no height — they mark a boundary between rows.</summary>
    private static int NaturalHeight(OptionCard card)
    {
        var f1 = OptionsFonts.Get(OptionsFonts.TextScale(1f));
        int h = OptContentTop;
        foreach (var row in card.Rows)
        {
            if (row.Length == 0) continue; // hairline divider
            h += (IsHintRow(row) ? f1.Hint.Height : OptBtnH) + OptRowGap;
        }
        return h;
    }

    /// <summary>
    /// The standard scale for the Settings window: 1.0 at 96 DPI, growing proportionally
    /// with the DPI of the monitor it is on. Used for the nav rail and EVERY category so all sections share identical
    /// button, font and spacing sizes.
    /// </summary>
    internal static float SettingsScale(Control host)
    {
        int dpi = host.DeviceDpi > 0 ? host.DeviceDpi : 96;
        return Math.Clamp(dpi / 96f, 0.9f, 2.0f);
    }

    /// <summary>
    /// Stacks the Settings window's group cards in a single vertical column at the one
    /// standard scale. Bubble heights are their natural content height x the scale; a
    /// category taller than the window scrolls (the host's AutoScroll) rather than
    /// shrinking its controls, keeping button sizes uniform across every section.
    /// </summary>
    internal static void LayoutSettingsStack(Panel host, OptionCard[] cards)
    {
        if (host is null || cards is null || cards.Length == 0) return;
        // Leave room for the scroll bar up front when the page needs one, so nothing has to
        // be resized once it appears.
        bool scrolls = DesiredStackHeight(host, cards) > host.Height;
        int hw = host.Width - (scrolls ? SystemInformation.GetVerticalScrollBarWidthForDpi(host.DeviceDpi) : 0);
        if (hw <= 0) return;
        int m = Margin, g = Gap;
        float s = SettingsScale(host);

        int cardW = Math.Max(60, hw - 2 * m);
        host.AutoScrollMargin = new Size(0, m);
        int y = m + host.AutoScrollPosition.Y; // positions are relative to the scrolled view
        for (int i = 0; i < cards.Length; i++)
        {
            int h = Math.Max(24, (int)Math.Round(NaturalHeight(cards[i]) * s));
            cards[i].Bounds = new Rectangle(m, y, cardW, h);
            LayoutOptionCard(cards[i], s);
            y += h + g;
        }
    }

    /// <summary>
    /// The client height needed to show an entire category stack with no scrolling,
    /// at the host's standard scale (top and bottom margins included).
    /// </summary>
    internal static int DesiredStackHeight(Control host, OptionCard[] cards)
    {
        if (host is null || cards is null || cards.Length == 0) return 0;
        float s = SettingsScale(host);
        int total = 2 * Margin - Gap; // a margin at each end, a gap only between cards
        foreach (var card in cards)
            total += Math.Max(24, (int)Math.Round(NaturalHeight(card) * s)) + Gap;
        return total;
    }

    /// <summary>
    /// Lays out one group card's rows inside it at the caller's standard scale.
    /// Row kinds, in check order:
    ///   • divider row (empty)  — records a hairline Y, contributes no height
    ///   • hint row (all Labels) — single-line text spanning the card
    ///   • preference row (Label + controls) — label left, control cluster pinned right;
    ///     inline labels in the cluster make it read as a sentence
    ///     (Windows 11 preference style; segment buttons in a row share one uniform width)
    ///   • control-only row — buttons share the row's width evenly
    /// </summary>
    private static void LayoutOptionCard(OptionCard card, float s)
    {
        int cw = card.ClientSize.Width;
        if (cw <= 0) return;
        var rows = card.Rows;

        float ts = OptionsFonts.TextScale(s);
        var f = OptionsFonts.Get(ts);
        int L(float v) => CardScale.L(v, s);
        int pad = L(Padding);
        int contentW = Math.Max(60, cw - pad * 2);
        int hintH = f.Hint.Height;
        int rowGap = L(OptRowGap);
        int hGap = L(16); // 8px grid
        int inW = L(OptInputW);
        int y = L(OptContentTop);
        var dividerYs = new List<int>();

        foreach (var row in rows)
        {
            if (row.Length == 0)
            {
                // Hairline divider: sits centred in the gap above the next row.
                dividerYs.Add(y - Math.Max(1, rowGap / 2));
                continue;
            }
            if (IsHintRow(row))
            {
                foreach (var c in row)
                {
                    var lb = (OptionLabel)c;
                    // Fit the hint's font so the text always fits the card width —
                    // a single-line label would otherwise clip mid-word at narrow sizes.
                    lb.TextFont = OptionsFonts.FitFont(lb.Text, f.Hint.SizeInPoints, contentW - 2, bold: false);
                    lb.Bounds = new Rectangle(pad, y, contentW, hintH);
                }
                y += hintH + rowGap;
            }
            else if (IsPreferenceRow(row))
            {
                // Windows 11 preference row: the label soaks up the left side while the
                // control cluster (switch / segments / input) is pinned flush right.
                int bh = L(OptBtnH);
                int swW = L(OptSwitchW), swH = L(OptSwitchH);

                // Segments share the widest natural width so a cluster is uniform (Win11 convention).
                int segW = 0;
                foreach (var c in row) if (c is SegButton sb) segW = Math.Max(segW, sb.NaturalWidth(ts));

                int WidthOf(Control c) => c switch
                {
                    OptionLabel words => words.InlineVariants!.Max(t => OptionLabel.Measure(t, f.Hint).Width),
                    SegButton => segW,
                    WindowInput => inW,
                    _ => swW
                };
                // Words sit close to the control they follow; everything else keeps the full gap.
                var cluster = row.Skip(1).ToArray();
                int GapAfter(int i) => i == cluster.Length - 1 ? 0
                    : cluster[i] is OptionLabel == cluster[i + 1] is OptionLabel || cluster[i + 1] is ToggleSwitch ? hGap : L(OptInlineGap);
                var widths = Array.ConvertAll(cluster, WidthOf);
                int clusterW = widths.Sum() + Enumerable.Range(0, cluster.Length).Sum(GapAfter);

                // The label keeps the normal size and wraps beside the controls; it shrinks only
                // if the wrapped text would still be taller than the row.
                var lead = (OptionLabel)row[0];
                int labelW = Math.Max(40, contentW - clusterW - hGap);
                lead.TextFont = OptionLabel.Measure(lead.Text, f.Hint, labelW).Height <= bh ? f.Hint
                    : OptionsFonts.FitFont(lead.Text, f.Hint.SizeInPoints, labelW * 2, bold: false);
                lead.Bounds = new Rectangle(pad, y, labelW, bh);

                int x = pad + contentW - clusterW;
                for (int i = 0; i < cluster.Length; i++)
                {
                    var c = cluster[i];
                    SetTextScale(c, ts);
                    if (c is OptionLabel words) words.TextFont = f.Hint;
                    int w = widths[i], h = c is ToggleSwitch ? swH : bh;
                    c.Bounds = new Rectangle(x, y + (bh - h) / 2, w, h);
                    x += w + GapAfter(i);
                }
                y += bh + rowGap;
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
                    SetTextScale(c, ts);
                    int w = c is WindowInput ? inW : bw;
                    c.Bounds = new Rectangle(x, y, w, bh);
                    x += w + hGap;
                }
                y += bh + rowGap;
            }
        }
        card.DividerYs = dividerYs.Count > 0 ? dividerYs.ToArray() : Array.Empty<int>();
        card.SetScale(s, ts);
    }

    private static void SetTextScale(Control c, float ts)
    {
        if (c is SegButton button) button.TextScale = ts;
        else if (c is WindowInput input) input.TextScale = ts;
    }

    private static bool IsHintRow(Control[] row)
    {
        foreach (var c in row) if (c is not Label) return false;
        return true;
    }

    /// <summary>A preference row pairs a hint label with at least one control (switch, segment, input).</summary>
    private static bool IsPreferenceRow(Control[] row)
    {
        bool hasLabel = false, hasControl = false;
        foreach (var c in row)
        {
            if (c is Label) hasLabel = true;
            else hasControl = true;
        }
        return hasLabel && hasControl;
    }
}
