using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>
/// A rolling read/write activity chart for the storage card: one thin line over a
/// low-opacity area fill per direction. Read is cool cyan, write is warm amber — both
/// pulled from the shared 0→100 °C heat ramp (via LoadBar.HeatColor) so the chart
/// reads as native to the bars and rings rather than a foreign accent.
///
/// The vertical axis auto-scales to the rolling peak (with headroom + a floor) so the
/// trace always uses the full height and an idle blip never dominates. The newest sample
/// sits on the right and the trace scrolls left. It repaints once per sensor tick from a
/// tiny fixed ring buffer: no per-pixel work, no timers, nothing written to disk.
///
/// Smoothing for a fluid look: incoming samples pass through an exponential moving
/// average before they enter the buffer (single spikes soften instead of jagging), the
/// trace is drawn as a Catmull-Rom spline (curved segments, not straight chords), and the
/// vertical scale eases toward its new value instead of snapping. Overshoot is clamped to
/// the plot rectangle so a curve can never poke outside the card.
/// </summary>
internal sealed class IoGraph : Control
{
    // On-theme series colours — positions on the shared heat ramp. Exposed so the
    // read/write legend dots in DriveSelector match these lines exactly.
    internal static readonly Color ReadColor  = LoadBar.HeatColor(0.22f); // cool cyan
    internal static readonly Color WriteColor = LoadBar.HeatColor(0.82f); // warm amber

    // Per-instance series colours: the storage card keeps the on-theme cyan/amber pair,
    // while the network card overrides these with visually distinct hues (green/violet)
    // so the two charts can never be confused. Defaults mirror the statics, so existing
    // users see no change.
    public Color PrimarySeriesColor   = ReadColor;
    public Color SecondarySeriesColor = WriteColor;

    // Optional Y-axis with value labels + faint horizontal gridlines (the network card
    // enables this; the storage card keeps the clean borderless look). When enabled, the
    // plot auto-scales to a "nice" round maximum so gridlines land on round tick values
    // and the labels (via AxisLabel) read as real units.
    public bool ShowYAxis { get; set; }
    public Func<double, string>? AxisLabel { get; set; }
    public Font AxisFont { get; set; } = null!;

    private float[] _read;
    private float[] _write;
    private int _head;      // next slot to write (ring index)
    private int _count;     // number of valid samples (<= capacity)
    private int _capacity;  // window length in samples — one sample per second

    // Display smoothing state. _readEma/_writeEma are the exponential moving averages the
    // raw samples are filtered through; _scaleEased is the vertically-eased axis maximum.
    // -1 marks "no sample yet" so the first raw value passes through unfiltered.
    private double _readEma = -1, _writeEma = -1;
    private double _scaleEased = 0;
    private const double EmaAlpha = 0.40;   // higher = snappier, lower = smoother
    private const double ScaleEase = 0.22; // per-tick approach toward the new axis maximum

    public IoGraph()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Card;
        _capacity = Settings.GetIoWindow();
        _read = new float[_capacity];
        _write = new float[_capacity];
    }

    /// <summary>Window length in seconds (== sample count; one sample is pushed per sensor tick).</summary>
    public int WindowSeconds
    {
        get => _capacity;
        set
        {
            int newCap = Math.Clamp(value, 5, 300);
            if (newCap == _capacity) return;

            // Re-anchor the most-recent min(count, newCap) samples into a fresh buffer so
            // changing the window keeps whatever history fits and drops the oldest of it.
            var nr = new float[newCap];
            var nw = new float[newCap];
            int keep = Math.Min(_count, newCap);
            for (int i = 0; i < keep; i++)
            {
                int src = (_head - 1 - i + 2 * _capacity) % _capacity; // most recent first
                nr[newCap - 1 - i] = _read[src];
                nw[newCap - 1 - i] = _write[src];
            }
            _read = nr;
            _write = nw;
            _capacity = newCap;
            _count = keep;
            _head = keep % newCap;
            _scaleEased = 0; // re-derive the eased axis for the new buffer
            Invalidate();
        }
    }

    /// <summary>Add one (read, write) sample. Call on the UI thread, once per sensor tick.
    /// Values are exponential-moving-average filtered before they enter the buffer so a
    /// single-tick spike reads as a soft bump rather than a geometric jag.</summary>
    public void Push(float read, float write)
    {
        if (read < 0f) read = 0f;
        if (write < 0f) write = 0f;
        _readEma = _readEma < 0 ? read : EmaAlpha * read + (1 - EmaAlpha) * _readEma;
        _writeEma = _writeEma < 0 ? write : EmaAlpha * write + (1 - EmaAlpha) * _writeEma;
        read = (float)_readEma;
        write = (float)_writeEma;
        _read[_head] = read;
        _write[_head] = write;
        _head = (_head + 1) % _capacity;
        if (_count < _capacity) _count++;
        Invalidate();
    }

    /// <summary>Discard all history (e.g. when the selected drive changes).</summary>
    public void Clear()
    {
        Array.Clear(_read, 0, _read.Length);
        Array.Clear(_write, 0, _write.Length);
        _count = 0;
        _head = 0;
        _readEma = -1;
        _writeEma = -1;
        _scaleEased = 0;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        int w = ClientSize.Width, h = ClientSize.Height;
        if (w < 24 || h < 14 || _count < 2)
        {
            // Not enough room or data yet: just a faint baseline so the area reads as "empty".
            if (w > 10 && h > 10)
            {
                var p = Gfx.Pen(Theme.Line, 1f);
                g.DrawLine(p, 4f, h - 4f, w - 4f, h - 4f);
            }
            return;
        }

        float left = 3f, right = w - 3f, top = 3f, bottom = h - 3f;
        float pw = right - left, ph = bottom - top;

        // Auto-scale the vertical axis to the rolling peak (with headroom) so the trace
        // always uses the full height. Floor so an idle drive never shows a flat dot.
        double maxV = 0;
        int baseIdx = (_head - _count) % _capacity;
        if (baseIdx < 0) baseIdx += _capacity;
        for (int i = 0; i < _count; i++)
        {
            int idx = baseIdx + i;
            if (idx >= _capacity) idx -= _capacity;
            if (_read[idx] > maxV) maxV = _read[idx];
            if (_write[idx] > maxV) maxV = _write[idx];
        }
        // Floor: ~10 in activity-% mode, ~100 KB/s in throughput mode (bytes/s). The
        // throughput floor used to be 1 MB/s, which flattened low traffic (idle background
        // noise, small transfers of a few tens of KB/s) into an unreadable line at the
        // bottom. At 100 KB/s, idle/background traffic gets visible topography while real
        // bursts still dominate the scale whenever they exceed it.
        double floor = maxV < 1000 ? 10.0 : 100_000.0;
        double targetScale = Math.Max(maxV * 1.18, floor);
        // Ease the axis maximum toward its target instead of snapping: a new peak grows
        // the trace over a few ticks rather than rescaling the whole chart in one jump.
        _scaleEased = _scaleEased <= 0 ? targetScale : _scaleEased + (targetScale - _scaleEased) * ScaleEase;
        double scale = _scaleEased;

        // Axis mode: snap the vertical scale up to a round tick step so gridlines and
        // labels read as real units (like a speed chart), reserving a label gutter on
        // the left edge of the plot.
        float gutter = 0f;
        double axisStep = 0;
        // Plot maximum used for mapping the traces. With the axis on it becomes exactly
        // 4 × axisStep, so the chart always shows 4 even intervals (gridlines at the
        // 25/50/75/100% positions) instead of a tick count that varied 3–6 with traffic.
        double plotScale = scale;
        if (ShowYAxis)
        {
            // Round the raw quarter-step UP to a nice 1/2/5 × 10^k value, then build the
            // plot maximum from it (4 × step). Rounding up guarantees the trace always fits.
            axisStep = NiceStepCeil(Math.Max(scale, 1) / 4);
            double snapped = axisStep * 4;
            gutter = MeasureGutter(g, snapped, axisStep);
            left += gutter;
            pw = right - left;
            plotScale = snapped;
        }

        var readPts  = BuildPoints(_read, plotScale, left, top, pw, ph);
        var writePts = BuildPoints(_write, plotScale, left, top, pw, ph);

        // Faint baseline the areas rest on.
        var basePen = Gfx.Pen(Theme.Line, 1f);
            g.DrawLine(basePen, left, bottom, right, bottom);

        // Write behind, read on top.
        DrawSeries(g, writePts, top, bottom, SecondarySeriesColor);
        DrawSeries(g, readPts, top, bottom, PrimarySeriesColor);

        // Horizontal gridlines + value labels for axis mode (drawn above the traces so
        // they stay legible over the area fills).
        if (ShowYAxis && axisStep > 0)
        {
            var font = AxisFont ?? FallbackAxisFont();
            int ticks = 4; // fixed: exactly 4 intervals, gridlines at 25/50/75/100%
            var gridPen = Gfx.Pen(Theme.Line, 1f);
            var labelBrush = Gfx.Brush(Theme.Lo);
            // Walk TOP-DOWN so the highest-value labels win the space; any label that
            // would overlap the previously drawn one is skipped (gridline still drawn).
            // On a short plot this degrades gracefully to fewer, legible labels instead
            // of piling them into an illegible clump. Positions use plotScale — the same
            // scale the traces are drawn with — so labels always sit on their gridlines.
            float keptTop = float.MinValue;
            for (int k = ticks; k >= 1; k--)
            {
                double v = axisStep * k;
                float y = bottom - (float)(v / plotScale) * ph;
                if (y < top - 1f) break;
                g.DrawLine(gridPen, left, y, right, y);
                string text = AxisLabel != null ? AxisLabel(v) : v.ToString("0.#");
                var sz = g.MeasureString(text, font);
                float ly = Math.Max(0f, y - sz.Height / 2f);
                if (ly - keptTop >= sz.Height + 2f)
                {
                    g.DrawString(text, font, labelBrush, 0f, ly);
                    keptTop = ly;
                }
            }
        }
    }

    // Fallback axis font when the owner hasn't supplied one: allocated ONCE and reused,
    // instead of a new Font per paint (same churn-saving pattern as UsageRing's cache).
    private static Font? _fallbackAxisFont;
    private static Font FallbackAxisFont() => _fallbackAxisFont ??= new Font("Segoe UI", 7.5f);

    /// <summary>Round the raw step UP to the next 1/2/5 × 10^k "nice" value (>= raw).
    /// Used for the axis so the tick count is deterministic and the trace always fits.</summary>
    private static double NiceStepCeil(double raw)
    {
        if (raw <= 0) return 1;
        double mag = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        double norm = raw / mag;
        double nice = norm <= 1 ? 1 : norm <= 2 ? 2 : norm <= 5 ? 5 : 10;
        return nice * mag;
    }

    /// <summary>Round the raw step up to a 1/2/5 × 10^k "nice" value.</summary>
    private static double NiceStep(double raw)
    {
        if (raw <= 0) return 1;
        double mag = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        double norm = raw / mag;
        double nice = norm < 1.5 ? 1 : norm < 3.5 ? 2 : norm < 7.5 ? 5 : 10;
        return nice * mag;
    }

    /// <summary>Pixel width needed for the axis labels (widest tick text + breathing room).</summary>
    private float MeasureGutter(Graphics g, double scale, double step)
    {
        if (AxisLabel == null) return 34f;
        var font = AxisFont ?? FallbackAxisFont();
        int ticks = (int)Math.Round(scale / step);
        float widest = 0f;
        for (int k = 0; k <= ticks; k++)
        {
            var sz = g.MeasureString(AxisLabel(step * k), font);
            if (sz.Width > widest) widest = sz.Width;
        }
        return widest + 10f;
    }

    /// <summary>Maps a ring buffer (oldest→newest) onto the plot rectangle left→right.</summary>
    private PointF[] BuildPoints(float[] buf, double scale, float left, float top, float pw, float ph)
    {
        var pts = new PointF[_count];
        int baseIdx = (_head - _count) % _capacity;
        if (baseIdx < 0) baseIdx += _capacity;
        float step = pw / (_count - 1);
        for (int i = 0; i < _count; i++)
        {
            int idx = baseIdx + i;
            if (idx >= _capacity) idx -= _capacity;
            float v = (float)Math.Clamp(buf[idx] / scale, 0.0, 1.0);
            pts[i] = new PointF(left + step * i, top + ph * (1f - v));
        }
        return pts;
    }

    private static void DrawSeries(Graphics g, PointF[] pts, float top, float bottom, Color color)
    {
        if (pts.Length < 2) return;

        // Area fill first: baseline → up the first sample → along the smooth curve →
        // back down to the baseline. Uses the exact same curve math as the trace line,
        // so the fill's top edge is the line itself — no seam, no mismatch.
        using var areaPath = new GraphicsPath();
        areaPath.AddLine(pts[0].X, bottom, pts[0].X, pts[0].Y);
        AddSmoothSegments(areaPath, pts, top, bottom);
        areaPath.AddLine(pts[pts.Length - 1].X, pts[pts.Length - 1].Y, pts[pts.Length - 1].X, bottom);
        areaPath.CloseFigure();
        var area = Gfx.Brush(Color.FromArgb(34, color));
            g.FillPath(area, areaPath);

        // Thin, rounded trace line on top.
        using var curve = new GraphicsPath();
        AddSmoothSegments(curve, pts, top, bottom);
        var pen = Gfx.RoundPen(color, 1.6f);
            g.DrawPath(pen, curve);
    }

    /// <summary>Appends a smooth Catmull-Rom spline through the sample points (converted to
    /// cubic Bézier segments) to an open path. Control points are clamped vertically so a
    /// spike's curve can never overshoot outside the plot band (above the top or below the
    /// baseline). Cheap: one Bézier per sample, and there are at most 300 samples.</summary>
    internal static void AddSmoothSegments(GraphicsPath path, PointF[] pts, float top, float bottom)
    {
        int n = pts.Length;
        if (n == 2)
        {
            path.AddLine(pts[0], pts[1]);
            return;
        }
        for (int i = 0; i < n - 1; i++)
        {
            PointF p0 = pts[Math.Max(0, i - 1)];
            PointF p1 = pts[i];
            PointF p2 = pts[i + 1];
            PointF p3 = pts[Math.Min(n - 1, i + 2)];
            float c1x = p1.X + (p2.X - p0.X) / 6f;
            float c1y = Math.Clamp(p1.Y + (p2.Y - p0.Y) / 6f, top, bottom);
            float c2x = p2.X - (p3.X - p1.X) / 6f;
            float c2y = Math.Clamp(p2.Y - (p3.Y - p1.Y) / 6f, top, bottom);
            path.AddBezier(p1.X, p1.Y, c1x, c1y, c2x, c2y, p2.X, p2.Y);
        }
    }
}
