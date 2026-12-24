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
/// the bars before it are P-cores, the bars after it are E-cores, and the break
/// line bridges the two groups as one connected glyph — it runs in along the P
/// cores, snakes up over the gap and back down, then continues along the E cores
/// (closed at the top, open at the bottom). Non-hybrid CPUs simply pass
/// split = 0 and get one uniform run of bars with a plain straight break line.
/// </summary>
internal sealed class CoreStrip : Control
{
    private float[] _display = Array.Empty<float>(); // 0..1 eased values actually painted
    private float[] _target = Array.Empty<float>();  // 0..1 values the display eases toward
    private float[] _velocity = Array.Empty<float>(); // per-bar speed, carried between readings
    private int _split;                               // bars before the P/E divider (0 = none)
    private bool _animating;
    private bool _bottomSeparator;

    // Cached brushes — allocating SolidBrush per paint every frame churns the GC.
    private readonly SolidBrush _trackBrush = new(Theme.Surface);
    private readonly SolidBrush _dividerBrush = new(Theme.Divider);
    private readonly SolidBrush _fillBrush = new(Theme.Divider);

    public CoreStrip()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
               | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = Theme.Card;
    }

    /// <summary>When true, a full-width break line is painted along the strip's bottom
    /// edge, visually separating the per-core bars from the average-utilisation bar
    /// directly beneath them on the CPU Cores card.</summary>
    public bool BottomSeparator
    {
        get => _bottomSeparator;
        set { if (_bottomSeparator != value) { _bottomSeparator = value; Invalidate(); } }
    }

    /// <summary>Replaces the bar set with a new load snapshot (percentages, 0..100
    /// each; converted here to the 0..1 fractions the strip paints). The array
    /// length may change between calls (hardware changes); buffers grow, never shrink.</summary>
    public void SetLoads(ReadOnlySpan<float> loads, int split)
    {
        if (loads.Length != _target.Length)
        {
            Array.Resize(ref _display, loads.Length);
            Array.Resize(ref _target, loads.Length);
            Array.Resize(ref _velocity, loads.Length);
        }
        for (int i = 0; i < loads.Length; i++) _target[i] = Percent.ToFraction(loads[i]);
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
    public bool Animate(float dt)
    {
        if (!_animating) return false;
        bool settled = true;
        for (int i = 0; i < _display.Length; i++)
        {
            _display[i] = Motion.Glide(_display[i], _target[i], ref _velocity[i], dt);
            if (Math.Abs(_target[i] - _display[i]) > 0.0015f || Math.Abs(_velocity[i]) > 0.01f) settled = false;
        }
        if (settled)
        {
            // Snap to the exact targets on the final frame so bars rest perfectly still.
            Array.Copy(_target, _display, _display.Length);
            Array.Clear(_velocity);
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

        int w = ClientSize.Width, h = ClientSize.Height;
        if (w <= 0 || h <= 1) return;

        // Optional break line along the bottom edge. Its length matches the bars it
        // underlines exactly — see the span calculation below. The bars/tracks are laid
        // out inside the remaining area above it so nothing overlaps.
        const int sepH = 3;
        int areaH = _bottomSeparator ? Math.Max(1, h - sepH) : h;
        // A small breathing gap between the bars and the break line, mirroring the
        // clearance the P/E brackets keep around the core indicators.
        int barArea = _bottomSeparator ? Math.Max(1, areaH - sepH) : areaH;
        if (n == 0) return;

        // Layout: bars spread evenly across the full width; a slightly wider gap marks the
        // P/E boundary on hybrid CPUs so the two groups read as distinct clusters.
        int dividerGap = _split > 0 && _split < n ? Math.Max(8, h / 4) : 0;
        int gap = Math.Max(1, Math.Min(6, w / Math.Max(1, n) / 3));
        int pitch = (w - dividerGap) / n;
        int barW = Math.Max(2, pitch - gap);
        if (barW >= pitch) barW = Math.Max(2, pitch - 1);

        // Even distribution: the leftover pixels from the integer division are handed
        // out one-per-gap to the first gaps, so the grid spans EXACTLY 0..w — flush
        // with the temperature bar below on both ends, instead of trailing short on
        // the right by the remainder.
        int totalGapPx = Math.Max(0, w - dividerGap - n * barW);
        int gapBase = n > 1 ? totalGapPx / (n - 1) : 0;
        int gapRem = n > 1 ? totalGapPx % (n - 1) : 0;
        int BarLeft(int i) => i * (barW + gapBase) + Math.Min(i, gapRem)
            + (dividerGap > 0 && i >= _split ? dividerGap : 0);

        // Break line span: exactly the first bar's left edge through the last bar's
        // right edge.
        int lineL = BarLeft(0);
        int lineR = BarLeft(n - 1) + barW;

        // The break line and the P/E divider are ONE connected glyph: the line runs in
        // from the first bar's left edge, snakes up over the P/E gap (closed at the
        // top, open at the bottom) and back down, then continues out to the last bar's
        // right edge — a bridge joining the two core clusters. Non-hybrid CPUs (no gap,
        // or too tight for the arch) get a plain straight line instead.
        int legL = -1, legR = -1;
        const int lineT = 3; // line thickness — separator and divider share one weight
        if (dividerGap > 0 && _split > 0 && _split < n)
        {
            int pEdge = BarLeft(_split - 1) + barW; // first empty pixel after the last P bar
            int eEdge = BarLeft(_split);            // first pixel of the first E bar
            int space = eEdge - pEdge;
            if (space >= 2)
            {
                // Clear the neighbouring bars when the gap allows it; on very tight
                // layouts the pair collapses to a single thick mark, still centred.
                int clr = space >= 2 * lineT + 3 ? Math.Max(1, space / 8) : 0;
                legL = pEdge + clr;
                legR = Math.Max(legL, eEdge - clr - lineT);
            }
        }
        if (_bottomSeparator)
        {
            if (legL >= 0)
            {
                // One connected line: P-side run -> up the left leg -> across the top
                // arm -> down the right leg -> E-side run. The bottom stays open — the
                // legs simply join the line passing beneath them.
                g.FillRectangle(_dividerBrush, lineL, h - sepH, legL + lineT - lineL, sepH); // P-side run
                g.FillRectangle(_dividerBrush, legR, h - sepH, lineR - legR, sepH);          // E-side run
                g.FillRectangle(_dividerBrush, legL, 0, lineT, h);                          // left leg, full height
                g.FillRectangle(_dividerBrush, legR, 0, lineT, h);                          // right leg, full height
                g.FillRectangle(_dividerBrush, legL, 0, legR + lineT - legL, lineT);         // top arm joining them
            }
            else
            {
                g.FillRectangle(_dividerBrush, lineL, h - sepH, lineR - lineL, sepH);
            }
        }

        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half; // whole-pixel edges stay crisp
        for (int i = 0; i < n; i++)
        {
            int xCentered = BarLeft(i);

            // Faint full-height track so idle cores still read as "present".
            g.FillRectangle(_trackBrush, xCentered, 0, barW, barArea);

            float t = Math.Clamp(_display[i], 0f, 1f);
            if (t <= 0.004f) continue;

            // Fractional height: the top edge is blended between pixels, so the bar glides
            // instead of jumping a whole pixel at a time.
            float barH = Math.Min(barArea, Math.Max(2f, t * (barArea - 1) + 1f));
            _fillBrush.Color = LoadBar.HeatColor(t);
            g.FillRectangle(_fillBrush, xCentered, barArea - barH, barW, barH);
        }

    }
}