using System;
using System.Drawing;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>
/// The per-core utilization strip on the "CPU Cores" card: one thin vertical
/// mini-bar per physical core / SMT thread, heat-coloured with the same palette
/// as the temperature bars (cool = idle, hot = busy). Bars are drawn bottom-up
/// and eased toward their targets by <see cref="Animate"/> so the strip flows
/// smoothly instead of snapping.
///
/// When the CPU is hybrid (Intel P/E cores), the caller passes a split index:
/// the bars before it are P-cores, the bars after it are E-cores, and a small
/// gap plus a pair of mirrored corner-bracket marks separates the two groups. Non-hybrid CPUs
/// simply pass split = 0 and get one uniform run of bars.
/// </summary>
internal sealed class CoreStrip : Control
{
    private float[] _display = Array.Empty<float>(); // 0..1 eased values actually painted
    private float[] _target = Array.Empty<float>();  // 0..1 values the display eases toward
    private int _split;                               // bars before the P/E divider (0 = none)
    private bool _animating;

    // Cached brushes — allocating SolidBrush per paint every frame churns the GC.
    private readonly SolidBrush _trackBrush = new(Theme.Surface);
    private readonly SolidBrush _dividerBrush = new(Color.FromArgb(0x5A, 0x5A, 0x5A));

    public CoreStrip()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
               | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = Theme.Card;
    }

    /// <summary>Replaces the bar set with a new load snapshot (0..100 each). The array
    /// length may change between calls (hardware changes); buffers grow, never shrink.</summary>
    public void SetLoads(ReadOnlySpan<float> loads, int split)
    {
        if (loads.Length != _target.Length)
        {
            Array.Resize(ref _display, loads.Length);
            Array.Resize(ref _target, loads.Length);
        }
        loads.CopyTo(_target);
        _split = split;
        _animating = true;
        Invalidate();
    }

    /// <summary>Clears every bar (used when the card loses its data source).</summary>
    public void Clear()
    {
        if (_target.Length == 0) return;
        Array.Clear(_target, 0, _target.Length);
        _animating = true;
        Invalidate();
    }

    /// <summary>Eases the displayed values toward the targets. Returns true while any
    /// bar is still moving, so the shared animation timer keeps ticking.</summary>
    public bool Animate()
    {
        if (!_animating) return false;
        bool settled = true;
        for (int i = 0; i < _display.Length; i++)
        {
            float d = _display[i] + (_target[i] - _display[i]) * 0.18f;
            if (Math.Abs(_target[i] - d) > 0.0015f) settled = false;
            _display[i] = d;
        }
        if (settled)
        {
            // Snap to the exact targets on the final frame so bars rest perfectly still.
            Array.Copy(_target, _display, _display.Length);
            _animating = false;
        }
        Invalidate();
        return _animating;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        int n = _display.Length;
        if (n == 0) return;

        int w = ClientSize.Width, h = ClientSize.Height;
        if (w <= 0 || h <= 1) return;

        // Layout: bars spread evenly across the full width; a slightly wider gap marks the
        // P/E boundary on hybrid CPUs so the two groups read as distinct clusters.
        int dividerGap = _split > 0 && _split < n ? Math.Max(8, h / 4) : 0;
        int gap = Math.Max(1, Math.Min(6, w / Math.Max(1, n) / 3));
        int pitch = (w - dividerGap) / n;
        int barW = Math.Max(2, pitch - gap);
        if (barW >= pitch) barW = Math.Max(2, pitch - 1);

        for (int i = 0; i < n; i++)
        {
            // Extra offset pushes every bar after the split right by the divider gap.
            int x = i * pitch + (dividerGap > 0 && i >= _split ? dividerGap : 0);
            int xCentered = x + (pitch - barW - gap) / 2;
            if (xCentered + barW > w) xCentered = w - barW; // never paint past the edge

            // Faint full-height track so idle cores still read as "present".
            g.FillRectangle(_trackBrush, xCentered, 0, barW, h);

            float t = Math.Clamp(_display[i], 0f, 1f);
            if (t <= 0.004f) continue;

            int barH = Math.Max(2, (int)Math.Round(t * (h - 1)) + 1);
            if (barH > h) barH = h;
            var fill = LoadBar.HeatColor(t);
            using (var fb = new SolidBrush(fill))
                g.FillRectangle(fb, xCentered, h - barH, barW, barH);
        }

        // An intentional P/E divider: a pair of mirrored corner brackets (two adjacent
        // upside-down L marks) forming one clear gateway glyph, centred in the gap and
        // fully contained between the two bar clusters — it never touches or overlaps a
        // gauge, keeps a 1px breathing clearance on each side, and spans the full height
        // of the strip so it reads instantly at a glance.
        if (dividerGap > 0 && _split > 0 && _split < n)
        {
            const int t = 3; // bracket line thickness
            int pad = (pitch - barW - gap) / 2;
            int pEdge = (_split - 1) * pitch + pad + barW; // first empty pixel after the last P bar
            int eEdge = _split * pitch + dividerGap + pad;  // first pixel of the first E bar
            int space = eEdge - pEdge;
            if (space >= 2)
            {
                // Clear the neighbouring bars when the gap allows it; on very tight
                // layouts the pair collapses to a single thick mark, still centred.
                int clr = space >= 2 * t + 3 ? Math.Max(1, space / 8) : 0;
                int legL = pEdge + clr;
                int legR = Math.Max(legL, eEdge - clr - t);
                g.FillRectangle(_dividerBrush, legL, 0, t, h);                   // left leg, full height
                g.FillRectangle(_dividerBrush, legR, 0, t, h);                  // right leg, full height
                g.FillRectangle(_dividerBrush, legL, 0, legR + t - legL, t);    // top arm joining them
            }
        }
    }
}