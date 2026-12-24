using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>
/// Speedometer-style 270° arc gauge (gap at 6 o'clock).
/// Fill starts at the bottom-left (~7:30) and sweeps clockwise to the bottom-right (~4:30).
/// The percentage number sits in the gap below the arc center.
/// </summary>
internal sealed class UsageRing : Control
{
    private float _target;   // destination (set by external code)
    private float _display;  // animated current value (eases toward _target)

    /// <summary>Optional custom fill-color mapping (fraction 0..1 → color). When null the
    /// ring uses the standard heat gradient; the Drive Health card sets this to invert it
    /// so 100% health reads blue and 0% reads red.</summary>
    public Func<float, Color>? ColorFn;

    // Arc geometry: 270° sweep, gap centered at 90° (6 o'clock / bottom)
    private const float GapCenter = 90f;   // 6 o'clock in GDI+ (0°=3oclock, 90°=6oclock)
    private const float GapWidth = 90f;    // 90° gap
    private const float ArcStart = GapCenter + GapWidth / 2f;  // 135° (bottom-left, ~7:30)
    private const float ArcSweep = 360f - GapWidth;             // 270°

    public UsageRing()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Card;
        Size = new Size(UiLayout.RingSize, UiLayout.RingSize);
    }

    /// <summary>Usage fraction 0..1 (0 = empty, 1 = full).</summary>
    public float Value
    {
        get => _target;
        set => SetReading(value);
    }

    /// <summary>Shows a reading, or "–" over an empty ring when there isn't one. A missing
    /// reading must never look like a real 0%.</summary>
    public void SetReading(float? fraction)
    {
        bool unknown = fraction is null;
        if (unknown != _unknown) { _unknown = unknown; Invalidate(); }
        _target = Math.Clamp(fraction ?? 0f, 0f, 1f);
    }
    private bool _unknown = true; // nothing has been read yet

    /// <summary>Nudges the animated display toward the target. Returns true if still animating.</summary>
    public bool Animate(float dt)
    {
        float diff = _target - _display;
        if (Math.Abs(diff) < 0.002f) { _display = _target; return false; }
        _display = (float)Motion.Ease(_display, _target, dt);
        Invalidate();
        return true;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        int w = Width, h = Height;
        if (w < 10 || h < 10) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        // Leave a small strip at the bottom for the text in the gap.
        float textStrip = h * 0.22f;
        float gaugeH = h - textStrip;
        float size = Math.Min(w, gaugeH);
        if (size < 12) return;
        // Small inset so the stroke's antialiased outer edge is never clipped flat at the control boundary.
        float inset = Math.Max(2f, size * 0.02f);
        float gaugeSize = size - inset * 2f;
        if (gaugeSize < 10) return;

        float thickness = gaugeSize * 0.13f;
        // r is the CENTERLINE radius of the stroke. The pen extends thickness/2 beyond it,
        // so the outer edge sits at r + thickness/2 = gaugeSize/2 — fully inside the box.
        // (Previously the rect added thickness/2 on top of the centerline, pushing the
        //  stroke ~13% past the control bounds and clipping the top flat.)
        float r = (gaugeSize - thickness) / 2f;
        float cx = w / 2f;
        float cy = inset + gaugeSize / 2f; // center of the gauge circle (slightly above control center)
        var rect = new RectangleF(cx - r, cy - r, r * 2f, r * 2f);

        // Background track (270° arc, subtle grey)
        g.DrawArc(Gfx.CapPen(Theme.Line, thickness), rect, ArcStart, ArcSweep);

        // Filled arc (heat-colored, rounded ends) — sweeps from left to right
        if (_display > 0.005f)
        {
            Color fill = ColorFn?.Invoke(_display) ?? LoadBar.HeatColor(_display);
            float sweep = _display * ArcSweep;
            g.DrawArc(Gfx.CapPen(fill, thickness), rect, ArcStart, sweep);
        }

        // Percentage text centered in the gap (6 o'clock position, below the arc)
        string text = _unknown ? "–" : $"{(int)Math.Round(_display * 100f)}%";
        float fontSize = Math.Max(9f, gaugeSize * 0.19f);
        var font = BoldTextFont(fontSize);
        var brush = Gfx.Brush(Theme.Hi);
        var sf = Gfx.CenterFormat;
        // Position text in the bottom strip (the gap area)
        var textRect = new RectangleF(0, gaugeH - textStrip, w, textStrip + 2);
        g.DrawString(text, font, brush, textRect, sf);
    }

    // ---- % text font cache ----------------------------------------------------
    // The ring repaints every animation tick; building a Font per paint churns GDI+
    // font handles. Cache one bold font per pixel size instead. Same non-disposing
    // eviction policy as CardScale's caches: live paints may still hold evicted fonts,
    // so we just drop the reference and let the GC/finalizer reclaim the handle.
    private static readonly Dictionary<int, Font> _textFontCache = new();

    private static Font BoldTextFont(float px)
    {
        int key = Math.Max(1, (int)Math.Round(px));
        if (!_textFontCache.TryGetValue(key, out var f))
        {
            f = new Font("Segoe UI", key, FontStyle.Bold, GraphicsUnit.Pixel);
            _textFontCache[key] = f;
            if (_textFontCache.Count > 8) _textFontCache.Clear();
        }
        return f;
    }
}
