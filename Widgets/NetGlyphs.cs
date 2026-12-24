using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>
/// The network card's glyph pair: a WiFi symbol and an Ethernet (RJ45) symbol drawn
/// side by side in the same minimalist line-art style as the CPU/GPU glyphs. The glyph
/// of the adapter actually in use glows (blue when the internet is reachable, amber when
/// the link is up but there is no internet); the unused one stays in the dim "disconnected"
/// grey — the same on/off pattern the padlock button uses.
///
/// Both symbols are the user-provided artwork (wifi_icon.png and ethernet_icon.png),
/// shipped as alpha masks: the shape lives purely in the alpha channel. The artwork is
/// scaled to its exact on-screen size once (see GetShape), then tinted or blurred.
/// </summary>
internal sealed class NetGlyphs : Control
{
    // Glow palette for the active-adapter glyph.
    internal static readonly Color BlueGlow = Color.FromArgb(0x8A, 0xC8, 0xFF); // connected + internet reachable
    internal static readonly Color AmberGlow = Color.FromArgb(0xE8, 0x9F, 0x3D); // link up, no internet

    private Color? _wifiGlow;
    private Color? _ethGlow;

    public Color? WifiGlow
    {
        get => _wifiGlow;
        set { if (_wifiGlow != value) { _wifiGlow = value; Invalidate(); } }
    }
    public Color? EthernetGlow
    {
        get => _ethGlow;
        set { if (_ethGlow != value) { _ethGlow = value; Invalidate(); } }
    }

    public NetGlyphs()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Card;
    }

    // The two symbols sit inside _box. The control itself is larger, so the glow around them
    // has room to fade out instead of being cut off at the control's edge.
    private Rectangle _box;

    /// <summary>Places the symbols in <paramref name="box"/> (card coordinates), extending the
    /// control around it for the glow but never below <paramref name="maxBottom"/>.</summary>
    internal void Place(Rectangle box, int maxBottom)
    {
        int symbol = (int)Math.Ceiling(SymbolUnits / CellUnits * box.Height);
        int room = HaloPad(symbol, symbol);
        var bounds = Rectangle.FromLTRB(box.Left - room, Math.Max(0, box.Top - room), box.Right + room,
            Math.Max(box.Bottom, Math.Min(box.Bottom + room, maxBottom)));
        _box = new Rectangle(box.X - bounds.X, box.Y - bounds.Y, box.Width, box.Height);
        Bounds = bounds;
        Invalidate();
    }

    private const float CellUnits = 26f;   // design cell of one symbol, as for every other glyph
    private const float SymbolUnits = 22f; // drawn width inside that cell

    protected override void OnPaint(PaintEventArgs e)
    {
        if (_box.Width < 8 || _box.Height < 8) return;
        float s = _box.Height / CellUnits;
        float cell = CellUnits * s;
        DrawSymbol(e.Graphics, new RectangleF(_box.X, _box.Y, cell, cell), "wifi_icon.png", _wifiGlow);
        DrawSymbol(e.Graphics, new RectangleF(Math.Max(_box.X + cell, _box.Right - cell), _box.Y, cell, cell), "ethernet_icon.png", _ethGlow);
    }

    // ---- embedded-glyph artwork pipeline (WiFi + Ethernet) --------------------------------

    private static readonly Dictionary<string, Bitmap> _masks = new();
    // Alpha bounding box per mask, computed once on first load. The two source PNGs carry
    // DIFFERENT amounts of transparent padding, so drawing by canvas dimensions renders the
    // pair at inconsistent apparent sizes (one glyph reads smaller/misshapen). Scaling the
    // drawing by the CONTENT box instead of the canvas normalises both glyphs to the same
    // design footprint regardless of how much padding the art file happens to include.
    private static readonly Dictionary<string, Rectangle> _maskBBox = new();
    // Finished bitmaps, keyed by artwork, on-screen pixel size, colour and whether it is the
    // glow. Capped like Gfx.cs, because every window-resize step adds a new size.
    private const int CacheLimit = 64;
    private static readonly Dictionary<(string, int, int, Color, bool), Bitmap> _art = new();

    /// <summary>Loads an embedded glyph PNG once. The PNGs ship pre-cropped and
    /// alpha-normalised (white RGB, shape encoded purely in the alpha channel), so the
    /// runtime only ever tints them — no resampling or alpha math on the paint path.</summary>
    internal static Bitmap GetMask(string resourceName)
    {
        lock (_masks)
        {
            if (_masks.TryGetValue(resourceName, out var cached)) return cached;
        }
        var asm = System.Reflection.Assembly.GetExecutingAssembly();
        string? name = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith(resourceName, StringComparison.OrdinalIgnoreCase))
            ?? throw new System.InvalidOperationException(resourceName + " not found in assembly");
        using var stream = asm.GetManifestResourceStream(name) ?? throw new System.InvalidOperationException(resourceName + " stream is null");
        // NOTE: the bitmap must NOT be disposed here — it is cached and lives for the
        // lifetime of the process. (A previous `using var` here disposed it on method
        // exit, which made every later paint throw "Parameter is not valid".)
        var raw = new Bitmap(stream);
        lock (_masks) _masks[resourceName] = raw;
        return raw;
    }

    /// <summary>The bounding box of non-zero-alpha pixels in a mask, computed once and
    /// cached. Falls back to the full canvas if the mask is somehow fully transparent.</summary>
    internal static Rectangle GetMaskBBox(string resourceName)
    {
        lock (_maskBBox)
        {
            if (_maskBBox.TryGetValue(resourceName, out var cached)) return cached;
        }
        var mask = GetMask(resourceName);
        var rect = new Rectangle(0, 0, mask.Width, mask.Height);
        BitmapData bd = mask.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        int minX = mask.Width, minY = mask.Height, maxX = -1, maxY = -1;
        try
        {
            int len = Math.Abs(bd.Stride) * mask.Height;
            var buf = new byte[len];
            Marshal.Copy(bd.Scan0, buf, 0, len);
            int stride = Math.Abs(bd.Stride);
            for (int y = 0; y < mask.Height; y++)
            {
                int row = y * stride;
                for (int x = 0; x < mask.Width; x++)
                {
                    if (buf[row + x * 4 + 3] != 0)
                    {
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
                }
            }
        }
        finally { mask.UnlockBits(bd); }
        var bbox = maxX >= 0 ? Rectangle.FromLTRB(minX, minY, maxX + 1, maxY + 1) : rect;
        lock (_maskBBox) _maskBBox[resourceName] = bbox;
        return bbox;
    }

    /// <summary>The artwork's shape at an exact pixel size, as opacity 0..255, surrounded by
    /// <paramref name="pad"/> empty pixels. Each output pixel averages all the artwork beneath
    /// it. GDI+ scaling instead reads past the artwork's edge and fades its outermost lines,
    /// which is what made the top and left of the WiFi arcs disappear.</summary>
    private static float[] GetShape(string resourceName, int pw, int ph, int pad)
    {
        var mask = GetMask(resourceName);
        var box = GetMaskBBox(resourceName);
        var bd = mask.LockBits(new Rectangle(0, 0, mask.Width, mask.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        int stride = Math.Abs(bd.Stride);
        var src = new byte[stride * mask.Height];
        try { Marshal.Copy(bd.Scan0, src, 0, src.Length); }
        finally { mask.UnlockBits(bd); }

        int cw = pw + 2 * pad;
        var shape = new float[cw * (ph + 2 * pad)];
        double sx = box.Width / (double)pw, sy = box.Height / (double)ph;
        for (int y = 0; y < ph; y++)
            for (int x = 0; x < pw; x++)
            {
                double x0 = box.X + x * sx, x1 = x0 + sx, y0 = box.Y + y * sy, y1 = y0 + sy;
                double sum = 0;
                for (int v = (int)y0; v < Math.Min(box.Bottom, Math.Ceiling(y1)); v++)
                    for (int u = (int)x0; u < Math.Min(box.Right, Math.Ceiling(x1)); u++)
                        sum += src[v * stride + u * 4 + 3]
                             * (Math.Min(x1, u + 1) - Math.Max(x0, u)) * (Math.Min(y1, v + 1) - Math.Max(y0, v));
                // Lines thinner than a pixel average out faint; lift them so they stay visible.
                shape[(y + pad) * cw + x + pad] = 255f * (float)Math.Pow(sum / (sx * sy * 255.0), ThinLineLift);
            }
        return shape;
    }

    private const double ThinLineLift = 0.5; // below 1 brightens partly covered pixels

    /// <summary>Space the glow needs on each side of a symbol of this size.</summary>
    private static int HaloPad(int pw, int ph) => 2 * HaloRadius(pw, ph) + 2;
    private static int HaloRadius(int pw, int ph) => Math.Max(1, Math.Min(pw, ph) / 8);

    /// <summary>The artwork in one colour at an exact pixel size: crisp, or as the soft glow
    /// drawn behind it (which is HaloPad larger on every side). Cached.</summary>
    private static Bitmap GetArt(string resourceName, int pw, int ph, Color c, bool glow = false)
    {
        var key = (resourceName, pw, ph, c, glow);
        if (_art.TryGetValue(key, out var cached)) return cached;

        int pad = glow ? HaloPad(pw, ph) : 0;
        int w = pw + 2 * pad, h = ph + 2 * pad;
        var shape = GetShape(resourceName, pw, ph, pad);
        if (glow)
        {
            BoxBlur(shape, w, h, HaloRadius(pw, ph), 2);
            // Squared falloff: bright at the strokes, cleared between them.
            for (int i = 0; i < shape.Length; i++) shape[i] = shape[i] * shape[i] / 255f;
        }

        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        var bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            var buf = new int[w * h]; // 32bpp rows are never padded
            for (int i = 0; i < buf.Length; i++) buf[i] = Color.FromArgb((int)Math.Clamp(shape[i], 0f, 255f), c).ToArgb();
            Marshal.Copy(buf, 0, bd.Scan0, buf.Length);
        }
        finally { bmp.UnlockBits(bd); }

        if (_art.Count >= CacheLimit) _art.Clear();
        return _art[key] = bmp;
    }

    /// <summary>Separable box blur over a w×h float alpha plane, applied <paramref name="passes"/>
    /// times with a sliding window of half-width <paramref name="r"/>. Edge windows are
    /// normalised by their actual sample count so the border never darkens.</summary>
    private static void BoxBlur(float[] a, int w, int h, int r, int passes)
    {
        var tmp = new float[a.Length];
        for (int pass = 0; pass < passes; pass++)
        {
            // Horizontal
            for (int y = 0; y < h; y++)
            {
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    int x0 = Math.Max(0, x - r), x1 = Math.Min(w - 1, x + r);
                    float sum = 0;
                    for (int xx = x0; xx <= x1; xx++) sum += a[row + xx];
                    tmp[row + x] = sum / (x1 - x0 + 1);
                }
            }
            // Vertical
            for (int x = 0; x < w; x++)
            {
                for (int y = 0; y < h; y++)
                {
                    int y0 = Math.Max(0, y - r), y1 = Math.Min(h - 1, y + r);
                    float sum = 0;
                    for (int yy = y0; yy <= y1; yy++) sum += tmp[yy * w + x];
                    a[y * w + x] = sum / (y1 - y0 + 1);
                }
            }
        }
    }

    /// <summary>Draws embedded artwork centred in a cell at the given width, keeping its own
    /// proportions. Positions are whole pixels, so the prepared artwork is copied 1:1.</summary>
    internal static void DrawArt(Graphics g, RectangleF cell, string resourceName, Color ink, float width, Color? glow = null)
    {
        var box = GetMaskBBox(resourceName);
        int pw = Math.Max(4, (int)MathF.Round(width));
        int ph = Math.Max(4, (int)MathF.Round(width * box.Height / box.Width));
        int x = (int)MathF.Round(cell.X + (cell.Width - pw) / 2f);
        int y = (int)MathF.Round(cell.Y + (cell.Height - ph) / 2f);
        if (glow is { } tint)
        {
            int pad = HaloPad(pw, ph);
            g.DrawImage(GetArt(resourceName, pw, ph, tint, glow: true), new Rectangle(x - pad, y - pad, pw + 2 * pad, ph + 2 * pad));
        }
        g.DrawImage(GetArt(resourceName, pw, ph, ink), new Rectangle(x, y, pw, ph));
    }

    private static void DrawSymbol(Graphics g, RectangleF cell, string resourceName, Color? glow) =>
        DrawArt(g, cell, resourceName, glow ?? Theme.GlyphInk, SymbolUnits / CellUnits * cell.Width, glow);
}
