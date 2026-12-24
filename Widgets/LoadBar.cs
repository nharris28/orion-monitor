using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>
/// Temperature bar with a 0→100 °C heat-map gradient and rounded pill ends.
/// The full-width track starts and ends at the same spot on every card, and the
/// fill is a single LinearGradientBrush pass (no per-pixel work).
///
/// Rendering uses 4× supersampling: the capsule is drawn at high resolution into
/// a bitmap, then scaled down with high-quality bicubic interpolation. This
/// produces mathematically symmetric anti-aliased end caps regardless of the
/// bar's pixel height, eliminating the top/bottom asymmetry that GDI+ arc
/// rasterization introduces at small sizes.
/// </summary>
internal sealed class LoadBar : Control
{
    private double _target;   // destination (set by external code)
    private double _display;  // animated current value (eases toward _target)

    // Supersample factor — 4× gives clean, symmetric edges at every bar height.
    private const int SS = 4;

    // Shared 0→100 °C heat ramp (cool blue → hot red), jet-inspired but tuned for the dark theme.
    private static readonly Color[] _heat = BuildHeatPalette();

    // Pre-computed ColorBlend (16 stops) shared across all instances to avoid per-paint allocation.
    private static readonly ColorBlend _blend = BuildBlend();

    private static ColorBlend BuildBlend()
    {
        const int stops = 16;
        var blend = new ColorBlend
        {
            Colors = new Color[stops],
            Positions = new float[stops]
        };
        for (int i = 0; i < stops; i++)
        {
            float t = i / (float)(stops - 1);
            blend.Positions[i] = t;
            blend.Colors[i] = FloorBrightness(_heat[Math.Clamp((int)Math.Round(t * 255), 0, 255)]);
        }
        return blend;
    }

    /// <summary>Returns the heat-palette color at position t (0..1) for use by other controls.</summary>
    internal static Color HeatColor(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return _heat[Math.Clamp((int)(t * 255), 0, 255)];
    }

    private static Color[] BuildHeatPalette()
    {
        var stops = new (float pos, Color col)[]
        {
            (0.00f, Color.FromArgb(0x1C, 0x46, 0xC0)),
            (0.22f, Color.FromArgb(0x20, 0x9C, 0xD6)),
            (0.42f, Color.FromArgb(0x33, 0xC0, 0x6E)),
            (0.62f, Color.FromArgb(0xD6, 0xCF, 0x3C)),
            (0.82f, Color.FromArgb(0xE6, 0x86, 0x2C)),
            (1.00f, Color.FromArgb(0xE6, 0x3A, 0x3A)),
        };
        var pal = new Color[256];
        for (int i = 0; i < pal.Length; i++)
        {
            float t = i / 255f;
            int k = 0;
            while (k < stops.Length - 2 && t > stops[k + 1].pos) k++;
            float a = stops[k].pos, b = stops[k + 1].pos;
            float f = b > a ? (t - a) / (b - a) : 0f;
            pal[i] = LerpColor(stops[k].col, stops[k + 1].col, f);
        }
        return pal;
    }

    private static Color LerpColor(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return Color.FromArgb(
            (int)(a.R + (b.R - a.R) * t),
            (int)(a.G + (b.G - a.G) * t),
            (int)(a.B + (b.B - a.B) * t));
    }

    /// <summary>
    /// Draws a pill/capsule as ONE continuous vector GraphicsPath: two exact 180° arcs
    /// (true semicircles) joined by straight top and bottom edges.
    /// Works in any coordinate space (used in the supersampled bitmap space).
    /// </summary>
    private static void FillCapsule(Graphics g, Brush brush, float width, float h)
    {
        if (width < h) width = h;
        using var path = new GraphicsPath();
        path.AddArc(0f, 0f, h, h, 90f, 180f);          // left cap: bottom → left → top
        path.AddArc(width - h, 0f, h, h, 270f, 180f);  // right cap: top → right → bottom
        path.CloseFigure();
        g.FillPath(brush, path);
    }

    public LoadBar()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Card;
        Height = UiLayout.BarHeight;
    }

    public double Value
    {
        get => _target;
        set { _target = Math.Clamp(value, 0d, 1d); }
    }

    /// <summary>Nudges the animated display toward the target. Returns true if still animating.</summary>
    public bool Animate(float dt)
    {
        double diff = _target - _display;
        if (Math.Abs(diff) < 0.001) { _display = _target; Invalidate(); return false; }
        _display = Motion.Ease(_display, _target, dt);
        // Repaint only when the edge has moved by at least one supersampled pixel.
        if (Math.Abs(_display - _painted) * Width * SS >= 1) Invalidate();
        return true;
    }

    // Per-size render cache: the supersampled bitmap and both brushes are recreated
    // only when the bar's SIZE changes, not on every paint. The old code allocated a
    // fresh full-resolution bitmap plus two GDI brushes on every paint -- during the
    // ease animation that was several hundred KB of garbage per frame.
    private Bitmap? _bmp;
    private int _bmpW, _bmpH;
    private SolidBrush? _trackBrush;
    private LinearGradientBrush? _gradBrush;

    private double _painted; // the value last drawn

    protected override void OnPaint(PaintEventArgs e)
    {
        _painted = _display;
        int w = Width, h = Height;
        if (w <= 0 || h <= 0) return;
        var g = e.Graphics;

        // Render at SS× resolution for symmetric, anti-aliased edges.
        int sw = Math.Max(1, (int)Math.Ceiling((double)w * SS));
        int sh = Math.Max(1, (int)Math.Ceiling((double)h * SS));
        EnsureCache(sw, sh);

        using (var sg = Graphics.FromImage(_bmp!))
        {
            sg.SmoothingMode = SmoothingMode.AntiAlias;
            sg.Clear(Color.Transparent); // reset the cached buffer in place -- no allocation

            float swf = sw;
            float shf = sh;

            // Full-width track (solid, position-independent brush).
            FillCapsule(sg, _trackBrush!, swf, shf);

            if (_display > 0.001)
            {
                float fillWf = Math.Min(swf, Math.Max(shf, swf * (float)_display));

                // Gradient is defined over the FULL track width in supersampled space;
                // the fill capsule reveals its left portion up to the current temperature.
                FillCapsule(sg, _gradBrush!, fillWf, shf);
            }
        }

        // Scale down with high-quality bicubic interpolation for a smooth, symmetric result.
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(_bmp!, 0, 0, w, h);
    }

    /// <summary>(Re)creates the render cache when the bar's size changes. Brushes and
    /// bitmap are keyed to the supersampled dimensions, so a window resize rebuilds
    /// them once and steady-state paints allocate nothing.</summary>
    private void EnsureCache(int sw, int sh)
    {
        if (_bmp != null && _bmpW == sw && _bmpH == sh) return;
        _bmp?.Dispose();
        _bmp = new Bitmap(sw, sh, PixelFormat.Format32bppArgb);
        _bmpW = sw;
        _bmpH = sh;
        _trackBrush?.Dispose();
        // Track uses the shared line colour so the empty part of every temperature
        // bar matches the app's standard border grey instead of a one-off shade.
        _trackBrush = new SolidBrush(Theme.Line);
        _gradBrush?.Dispose();
        _gradBrush = new LinearGradientBrush(
            new RectangleF(0, 0, sw, sh),
            _heat[0], _heat[255], LinearGradientMode.Horizontal)
        { InterpolationColors = _blend };
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _bmp?.Dispose(); _bmp = null;
            _trackBrush?.Dispose(); _trackBrush = null;
            _gradBrush?.Dispose(); _gradBrush = null;
        }
        base.Dispose(disposing);
    }

    // Lifts a color's brightness to at least the given fraction (HLS lightness),
    // so palette colors never look near-black on the dark theme.
    private static Color FloorBrightness(Color c, float minL = 0.55f)
    {
        float r = c.R / 255f, gr = c.G / 255f, b = c.B / 255f;
        float max = Math.Max(r, Math.Max(gr, b)), min = Math.Min(r, Math.Min(gr, b));
        float l = (max + min) / 2f;
        if (l >= minL) return c;
        float s = max == min ? 0f : (max - min) / (2f - max - min);
        float nl = minL;
        float a = nl < 0.5f ? l * (nl / (l + nl)) : (nl + l) / 2f - nl * l;
        float ns = a == 0f ? 0f : Math.Min(1f, s * a / (l == 0f ? a : Math.Min(a, 1f - a)));
        (float h, float hh) = HueOf(r, gr, b, max, min);
        return FromHsl(h, ns, nl);
    }

    private static (float h, float sat) HueOf(float r, float g, float b, float max, float min)
    {
        float d = max - min;
        float h;
        if (max == r) h = ((g - b) / d) % 6f;
        else if (max == g) h = (b - r) / d + 2f;
        else h = (r - g) / d + 4f;
        h *= 60f;
        if (h < 0) h += 360f;
        float s = max == min ? 0f : d / (1f - Math.Abs(2f * r + 2f * g + 2f * b - 3f) / 3f);
        return (h, s);
    }

    private static Color FromHsl(float h, float s, float l)
    {
        float c = (1f - Math.Abs(2f * l - 1f)) * s;
        float hp = h / 60f;
        float x = c * (1f - Math.Abs(hp % 2f - 1f));
        (float r, float g, float b) = hp switch
        {
            < 1 => (c, x, 0f),
            < 2 => (x, c, 0f),
            < 3 => (0f, c, x),
            < 4 => (0f, x, c),
            < 5 => (x, 0f, c),
            _   => (c, 0f, x)
        };
        float m = l - c / 2f;
        return Color.FromArgb(
            (int)Math.Round((r + m) * 255),
            (int)Math.Round((g + m) * 255),
            (int)Math.Round((b + m) * 255));
    }
}
