using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>Which glyph a <see cref="LegendDot"/> paints: a circle (storage card)
/// or an up/down chevron (network card). Chevrons carry direction semantics:
/// download points down, upload points up.</summary>
internal enum LegendShape { Dot, ChevronUp, ChevronDown }

/// <summary>
/// The small coloured legend glyph that marks a graph series (storage read/write,
/// network download/upload). It paints a true antialiased shape sized to its
/// CURRENT client area, so it stays perfectly crisp at any DPI, any card scale
/// and any window size. The old implementation clipped a fixed 7x7 elliptical
/// Region on a resizable Panel; any resize or DPI change deformed that into a
/// blob. Painting at true device pixels is the only scale-proof approach.
/// </summary>
internal sealed class LegendDot : Control
{
    private readonly Color _color;
    private readonly LegendShape _shape;

    /// <param name="color">Series colour for the glyph.</param>
    /// <param name="shape">Circle (default) or an up/down chevron.</param>
    /// <param name="size">Footprint of the control; chevrons read best slightly
    /// wider than tall.</param>
    public LegendDot(Color color, LegendShape shape = LegendShape.Dot, Size? size = null)
    {
        _color = color;
        _shape = shape;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
               | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        // Both card surfaces (storage + network) sit on Theme.Card, so the glyph's
        // backdrop matches the card exactly and it reads as floating on it.
        BackColor = Theme.Card;
        Size = size ?? new Size(7, 7);
        TabStop = false;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Card);
        var r = ClientRectangle;
        // Always a TRUE circle: use the smaller dimension and centre it, so even a
        // non-square stretch (DPI rounding between monitors) can't produce a blob.
        int d = Math.Min(r.Width, r.Height);
        if (d <= 1) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int x = r.X + (r.Width - d) / 2;
        int y = r.Y + (r.Height - d) / 2;
        if (_shape == LegendShape.Dot)
        {
            var brush = Gfx.Brush(_color);
            g.FillEllipse(brush, x + 0.5f, y + 0.5f, d - 1f, d - 1f);
            return;
        }

        // Chevron: a two-segment polyline (\_/ or /\) stroked with round caps and a
        // round join, centred in the control. Stroke width scales with the glyph so it
        // reads at every DPI; inset keeps the round caps inside the client area. The
        // stroke points span y+inset..y+d-inset symmetrically, so the glyph's optical
        // midline sits exactly on the control's midline (an asymmetric tip offset made
        // the glyph appear to align its base to the adjacent text instead).
        float penW = Math.Max(1.5f, d / 4f);
        float inset = penW / 2f;
        var pts = _shape == LegendShape.ChevronDown
            ? new[]
            {
                new PointF(x + inset, y + inset),
                new PointF(x + d / 2f, y + d - inset),
                new PointF(x + d - inset, y + inset),
            }
            : new[]
            {
                new PointF(x + inset, y + d - inset),
                new PointF(x + d / 2f, y + inset),
                new PointF(x + d - inset, y + d - inset),
            };
        var pen = Gfx.RoundPen(_color, penW);
        g.DrawLines(pen, pts);
    }
}