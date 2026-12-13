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
/// </summary>
internal sealed class IoGraph : Control
{
    // On-theme series colours — positions on the shared heat ramp. Exposed so the
    // read/write legend dots in DriveSelector match these lines exactly.
    internal static readonly Color ReadColor  = LoadBar.HeatColor(0.22f); // cool cyan
    internal static readonly Color WriteColor = LoadBar.HeatColor(0.82f); // warm amber

    private float[] _read;
    private float[] _write;
    private int _head;      // next slot to write (ring index)
    private int _count;     // number of valid samples (<= capacity)
    private int _capacity;  // window length in samples — one sample per second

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
            Invalidate();
        }
    }

    /// <summary>Add one (read, write) sample. Call on the UI thread, once per sensor tick.</summary>
    public void Push(float read, float write)
    {
        if (read < 0f) read = 0f;
        if (write < 0f) write = 0f;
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
                using var p = new Pen(Theme.Line, 1f);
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
        // Floor: ~10 in activity-% mode, ~1 MB/s in throughput mode (bytes/s).
        double floor = maxV < 1000 ? 10.0 : 1_000_000.0;
        double scale = Math.Max(maxV * 1.18, floor);

        var readPts  = BuildPoints(_read, scale, left, top, pw, ph);
        var writePts = BuildPoints(_write, scale, left, top, pw, ph);

        // Faint baseline the areas rest on.
        using (var basePen = new Pen(Theme.Line, 1f))
            g.DrawLine(basePen, left, bottom, right, bottom);

        // Write behind, read on top.
        DrawSeries(g, writePts, bottom, WriteColor);
        DrawSeries(g, readPts, bottom, ReadColor);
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

    private static void DrawSeries(Graphics g, PointF[] pts, float bottom, Color color)
    {
        if (pts.Length < 2) return;

        // Low-opacity area under the line, down to the baseline.
        var poly = new PointF[pts.Length + 2];
        poly[0] = new PointF(pts[0].X, bottom);
        Array.Copy(pts, 0, poly, 1, pts.Length);
        poly[poly.Length - 1] = new PointF(pts[pts.Length - 1].X, bottom);
        using (var area = new SolidBrush(Color.FromArgb(34, color)))
            g.FillPolygon(area, poly);

        // Thin, rounded line on top.
        using (var pen = new Pen(color, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            g.DrawLines(pen, pts);
    }
}
