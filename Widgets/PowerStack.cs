using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>
/// Stacked-area chart for the Power card: one band per power source — CPU package,
/// each internal GPU's board power, and the fixed "rest of system" allowance — stacked
/// bottom-up, plus optional external-PSU GPU bands that float above the main stack with
/// a visible gap (an eGPU has its own PSU, so its draw is a separate domain, not part of
/// this machine's internal wall draw).
///
/// Deliberately NOT an IoGraph subclass: IoGraph draws two independent line series with
/// a shared baseline; this control draws N cumulative bands, which is a different shape
/// of math (per-sample cumulative sums, boundary-to-boundary area fills). The only shared
/// piece — the Catmull-Rom spline — is reused from IoGraph.AddSmoothSegments so the curve
/// feel is identical across every chart in the app.
///
/// Smoothing, scaling, and window behaviour mirror the other charts: per-band EMA before
/// the buffer, an eased vertical scale with a floor, and a fixed 300-sample window
/// (~5 minutes at the 1 s tick).
/// </summary>
internal sealed class PowerStack : Control
{
    // Fixed sample window (~5 min at the 1 s sensor tick). Deliberately not a Settings
    // surface until the user asks for one.
    private const int Capacity = 300;

    /// <summary>Minimum paint height (unscaled px) this control will render. Single source
    /// of truth for the chart's visibility cutoff: PowerCard.AnchorFooter derives its
    /// minimum band from this constant (plus the stack's bottom gap), so a chart the card
    /// deems visible is never skipped here, and no chart is ever granted less than it can
    /// paint. Scaled with CardScale like every other metric.</summary>
    internal const int MinPaintH = 12;

    private float[][] _buf = System.Array.Empty<float[]>();
    private double[] _ema = System.Array.Empty<double>();
    private bool[] _external = System.Array.Empty<bool>();
    private Color[] _colors = System.Array.Empty<Color>();
    private int[] _mainBands = System.Array.Empty<int>(); // indices into _buf, bottom -> top
    private int[] _extBands = System.Array.Empty<int>();  // indices into _buf, bottom -> top
    private int _count, _head;
    private double _scale; // eased vertical scale: watts at the top of the plot (0 = not yet seeded)

    /// <summary>Band colours as last configured — exposed for any future legend use.</summary>
    internal Color[] BandColors => _colors;

    public PowerStack()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = Theme.Card;
    }

    /// <summary>Rebuilds the buffers when the band structure changes (a GPU appears or
    /// disappears, or the external-PSU marking is toggled). Colour-only changes update in
    /// place; a structural change resets the history (new buffers — the old samples belonged
    /// to a different band layout anyway).</summary>
    internal void Configure(int bandCount, bool[] external, Color[] colors)
    {
        _colors = colors;
        if (bandCount == _buf.Length && SameMask(external, _external)) { _external = external; Invalidate(); return; }

        _external = external;
        _buf = new float[bandCount][];
        for (int i = 0; i < bandCount; i++) _buf[i] = new float[Capacity];
        _ema = new double[bandCount];
        for (int i = 0; i < bandCount; i++) _ema[i] = -1; // -1 = "no sample yet" sentinel
        _mainBands = Enumerable.Range(0, bandCount).Where(i => !external[i]).ToArray();
        _extBands = Enumerable.Range(0, bandCount).Where(i => external[i]).ToArray();
        _count = 0; _head = 0; _scale = 0;
        Invalidate();
    }

    private static bool SameMask(bool[] a, bool[] b)
    {
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
        return true;
    }

    /// <summary>One reading, standing for <paramref name="samples"/> seconds (see SampleClock). Length must equal the configured band count; negatives
    /// are clamped to zero (a sensor reporting junk must not carve a hole in the stack).</summary>
    internal void Push(float[] values, int samples = 1)
    {
        if (samples <= 0 || _buf.Length == 0 || values.Length != _buf.Length) return;
        for (; samples > 0; samples--) Add(values);
        Invalidate();
    }

    private void Add(float[] values)
    {
        for (int b = 0; b < values.Length; b++)
        {
            float v = values[b] < 0 ? 0f : values[b];
            // EMA smoothing (same 0.40 factor the other charts use): single spikes soften
            // instead of jagging before they ever enter the buffer.
            _ema[b] = _ema[b] < 0 ? v : _ema[b] + 0.40 * (v - _ema[b]);
            _buf[b][_head] = (float)_ema[b];
        }
        _head = (_head + 1) % Capacity;
        if (_count < Capacity) _count++;
    }

    /// <summary>Wipes the history and re-seeds the scale (used by demo/reset paths).</summary>
    internal void Clear()
    {
        foreach (var b in _buf) System.Array.Clear(b, 0, b.Length);
        for (int i = 0; i < _ema.Length; i++) _ema[i] = -1;
        _count = 0; _head = 0; _scale = 0;
        Invalidate();
    }

    /// <summary>Ring-buffer index of sample i (0 = oldest of the current window).</summary>
    private int RingIdx(int i)
    {
        int idx = (_head - _count + i) % Capacity;
        return idx < 0 ? idx + Capacity : idx;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int w = ClientSize.Width, h = ClientSize.Height;
        if (w < 20 || h < CardScale.L(MinPaintH, CardScale.Factor(w, h))) return;

        float left = 3f, right = w - 3f, top = 3f, bottom = h - 3f;
        float pw = right - left, ph = bottom - top;

        // Faint baseline along the bottom — the same visual anchor the other charts use.
        using (var baseline = new GraphicsPath())
        {
            baseline.AddLine(left, bottom, right, bottom);
            g.DrawPath(Gfx.Pen(Theme.Line, 1f), baseline);
        }

        int n = _count;
        if (n < 2 || _buf.Length == 0) return;

        int mc = _mainBands.Length, ec = _extBands.Length;

        // ---- cumulative boundaries (watts), oldest -> newest ----
        // mb[k][i] = sum of main bands 0..k-1 at sample i; mb[0] is the zero baseline.
        float[][] mb = new float[mc + 1][];
        for (int k = 0; k <= mc; k++) mb[k] = new float[n];
        for (int k = 0; k < mc; k++)
        {
            float[] src = _buf[_mainBands[k]];
            for (int i = 0; i < n; i++) mb[k + 1][i] = mb[k][i] + src[RingIdx(i)];
        }
        // eb[j][i] = sum of external bands 0..j-1 at sample i (stacked among themselves).
        float[][] eb = new float[ec + 1][];
        for (int k = 0; k <= ec; k++) eb[k] = new float[n];
        for (int k = 0; k < ec; k++)
        {
            float[] src = _buf[_extBands[k]];
            for (int i = 0; i < n; i++) eb[k + 1][i] = eb[k][i] + src[RingIdx(i)];
        }

        // ---- vertical scale: max total with headroom, floored, eased ----
        float maxV = 0;
        for (int i = 0; i < n; i++) maxV = Math.Max(maxV, mb[mc][i] + eb[ec][i]);
        double target = Math.Max(maxV * 1.18, 100.0); // 100 W floor: idle-state stacks keep a stable scale
        _scale = _scale <= 0 ? target : _scale + 0.22 * (target - _scale);
        double scale = Math.Max(1.0, _scale);

        float step = n > 1 ? pw / (n - 1) : 0f;

        // Maps a per-sample watts array to screen points across the plot width.
        PointF[] Map(float[] watts)
        {
            var pts = new PointF[n];
            for (int i = 0; i < n; i++)
                pts[i] = new PointF(left + step * i, bottom - (float)(watts[i] / scale) * ph);
            return pts;
        }

        // ---- main stack: bands bottom-up, area between consecutive boundaries ----
        for (int k = 0; k < mc; k++)
        {
            PointF[] lo = Map(mb[k]);
            PointF[] hi = Map(mb[k + 1]);
            FillBand(g, lo, hi, top, bottom, _colors[_mainBands[k]], 34);
            Trace(g, hi, top, bottom, _colors[_mainBands[k]], 1.6f);
        }

        // ---- external bands: float above the main stack with a visible gap ----
        // The gap is what communicates "separate power domain" without a legend.
        if (ec > 0)
        {
            float gap = h >= 48 ? 6f : 3f;
            float[] mainTopWatts = mb[mc];
            for (int j = 0; j < ec; j++)
            {
                var loPts = new PointF[n];
                var hiPts = new PointF[n];
                for (int i = 0; i < n; i++)
                {
                    float x = left + step * i;
                    float baseY = bottom - (float)(mainTopWatts[i] / scale) * ph - gap;
                    loPts[i] = new PointF(x, baseY - (float)(eb[j][i] / scale) * ph);
                    hiPts[i] = new PointF(x, baseY - (float)(eb[j + 1][i] / scale) * ph);
                }
                FillBand(g, loPts, hiPts, top, bottom, _colors[_extBands[j]], 20);
                Trace(g, hiPts, top, bottom, _colors[_extBands[j]], 1.2f);
            }
        }
    }

    /// <summary>Fills the area between a lower and an upper boundary (both oldest ->
    /// newest). The figure is seeded with a degenerate line at the lower-left corner —
    /// the same figure-seeding trick IoGraph.DrawSeries uses — so the smooth segments
    /// connect continuously: lower boundary left->right, right seal, upper boundary
    /// right->left, CloseFigure seals the left edge.</summary>
    private static void FillBand(Graphics g, PointF[] lo, PointF[] hi, float top, float bottom, Color color, int alpha)
    {
        int n = lo.Length;
        if (n < 2) return;
        using var path = new GraphicsPath();
        path.AddLine(lo[0].X, lo[0].Y, lo[0].X, lo[0].Y); // seed the figure
        IoGraph.AddSmoothSegments(path, lo, top, bottom);
        path.AddLine(lo[n - 1].X, lo[n - 1].Y, hi[n - 1].X, hi[n - 1].Y); // right seal
        var hiRev = new PointF[n];
        for (int i = 0; i < n; i++) hiRev[i] = hi[n - 1 - i];
        IoGraph.AddSmoothSegments(path, hiRev, top, bottom);
        path.CloseFigure(); // left seal: hi[0] -> lo[0]
        g.FillPath(Gfx.Brush(Color.FromArgb(alpha, color)), path);
    }

    /// <summary>Thin rounded trace line along a boundary — the same spline the fill uses,
    /// so the trace always sits exactly on the band's edge.</summary>
    private static void Trace(Graphics g, PointF[] pts, float top, float bottom, Color color, float width)
    {
        if (pts.Length < 2) return;
        using var curve = new GraphicsPath();
        IoGraph.AddSmoothSegments(curve, pts, top, bottom);
        g.DrawPath(Gfx.RoundPen(color, width), curve);
    }
}