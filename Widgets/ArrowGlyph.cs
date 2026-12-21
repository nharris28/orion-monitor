using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>
/// Tiny line-art direction arrow used as the network card's download/upload marker:
/// a vertical stem with a chevron head, drawn with the app's signature rounded-cap
/// stroke style so it sits beside the readout text like every other glyph. Down
/// arrow = download, up arrow = upload.
/// </summary>
internal sealed class ArrowGlyph : Control
{
    private readonly bool _down;

    public ArrowGlyph(bool down)
    {
        _down = down;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    /// <summary>Arrow ink color — set by the owner (download green / upload violet).</summary>
    internal Color Ink { get; set; } = Theme.GlyphInk;

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int w = Width, h = Height;
        // Shared caches, not per-paint allocations: this control repaints alongside the
        // network feed, and Gfx.Brush/RoundPen already own the pen/brush styling policy.
        g.FillRectangle(Gfx.Brush(BackColor), ClientRectangle);
        if (w < 3 || h < 4) return;

        float cx = w / 2f;
        // Stroke weight follows the same visual family as the app's icon pens
        // (IconButtons uses ~1.4f): thin enough to feel line-art, clamped so it
        // never gets chunky on small arrows.
        float stroke = Math.Clamp(Math.Min(w, h) / 4.5f, 1.4f, 2.6f);
        // Chevron head: occupies the outer ~40% of the arrow, capped by the width
        // so the head never flares wider than the glyph itself.
        float head = Math.Min(h * 0.40f, w * 1.1f);
        float headHalf = Math.Min(w * 0.40f, head * 0.62f);
        float inset = stroke / 2f + 0.5f;

        var pen = Gfx.RoundPen(Ink, stroke);

        if (_down)
        {
            // Stem runs the full height; chevron arms rise from the tip.
            g.DrawLine(pen, cx, inset, cx, h - inset);
            g.DrawLines(pen, new[]
            {
                new PointF(cx - headHalf, h - inset - head),
                new PointF(cx, h - inset),
                new PointF(cx + headHalf, h - inset - head),
            });
        }
        else
        {
            g.DrawLine(pen, cx, h - inset, cx, inset);
            g.DrawLines(pen, new[]
            {
                new PointF(cx - headHalf, inset + head),
                new PointF(cx, inset),
                new PointF(cx + headHalf, inset + head),
            });
        }
    }
}