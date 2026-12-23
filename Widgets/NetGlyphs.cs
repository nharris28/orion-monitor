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
/// shipped as alpha masks: white RGB with the shape encoded purely in the alpha channel.
/// The runtime tints them at paint time; the glow halo is a real box-blurred copy of the
/// mask (see GetGlow), cached per glyph and on-screen pixel size.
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

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        int w = ClientSize.Width, h = ClientSize.Height;
        if (w < 8 || h < 8) return;

        // Both glyphs live in a shared 26x26 design space, scaled by the control height so
        // they stay proportionate to every other glyph in the app.
        float s = h / 26f;
        float gap = w >= 52f * s ? (w - 52f * s) : 4f * s;
        float total = 52f * s + gap;
        float x0 = MathF.Max(0f, (w - total) / 2f);

        DrawMaskedGlyph(g, x0, s, "wifi_icon.png", _wifiGlow, 22f);
        DrawMaskedGlyph(g, x0 + 26f * s + gap, s, "ethernet_icon.png", _ethGlow, 22f);
    }

    // ---- embedded-glyph artwork pipeline (WiFi + Ethernet) --------------------------------

    private static readonly Dictionary<string, Bitmap> _masks = new();
    // Alpha bounding box per mask, computed once on first load. The two source PNGs carry
    // DIFFERENT amounts of transparent padding, so drawing by canvas dimensions renders the
    // pair at inconsistent apparent sizes (one glyph reads smaller/misshapen). Scaling the
    // drawing by the CONTENT box instead of the canvas normalises both glyphs to the same
    // design footprint regardless of how much padding the art file happens to include.
    private static readonly Dictionary<string, Rectangle> _maskBBox = new();
    // Cache key: (mask, tint colour, opacity percent). The glow passes need the same tint at
    // reduced alpha; baking that into cached bitmaps keeps the paint path to plain
    // DrawImage calls. (.NET's System.Drawing.Common has no DrawImage overload taking
    // an ImageAttributes, so colour-matrix alpha scaling at paint time isn't an option.)
    // Cap-and-clear guards on both caches, same policy as Gfx.cs: the glow key includes the
    // glyph's exact on-screen pixel size, so every window-resize step that changes the glyph
    // size would otherwise cache one more blurred halo bitmap forever (slow memory + GDI
    // growth over a long session). Overflow simply drops the cache; the GC reclaims handles.
    private const int CacheLimit = 64;

    private static readonly Dictionary<(Bitmap, Color, int), Bitmap> _tinted = new();
    // Cache key: (resource name, pixel width, pixel height, halo tint). The glow halo is a
    // REAL blur of the shape mask (see GetGlow) — hard-edged scaled copies of the crisp line
    // art would read as ghost doubled outlines, not bloom. The tint is part of the key so the
    // blue and amber states each get their own coloured halo.
    private static readonly Dictionary<(string, int, int, Color), Bitmap> _glows = new();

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

    /// <summary>Returns a tinted copy of <paramref name="mask"/> (RGB replaced with
    /// <paramref name="c"/>, alpha scaled by <paramref name="alphaPercent"/>). Cached per
    /// (mask, colour, opacity).</summary>
    internal static Bitmap GetTinted(Bitmap mask, Color c, int alphaPercent = 100)
    {
        var key = (mask, c, alphaPercent);
        lock (_tinted)
        {
            if (_tinted.TryGetValue(key, out var cached)) return cached;
        }
        var outBmp = new Bitmap(mask.Width, mask.Height, PixelFormat.Format32bppArgb);
        var rect = new Rectangle(0, 0, mask.Width, mask.Height);
        BitmapData srcBd = mask.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        BitmapData dstBd = outBmp.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            int len = Math.Abs(srcBd.Stride) * mask.Height;
            var buf = new byte[len];
            Marshal.Copy(srcBd.Scan0, buf, 0, len);
            for (int i = 0; i + 3 < len; i += 4) // BGRA order: B, G, R, A
            {
                buf[i] = c.B;
                buf[i + 1] = c.G;
                buf[i + 2] = c.R;
                buf[i + 3] = (byte)(buf[i + 3] * alphaPercent / 100); // scale the shape-mask alpha
            }
            Marshal.Copy(buf, 0, dstBd.Scan0, len);
        }
        finally
        {
            mask.UnlockBits(srcBd);
            outBmp.UnlockBits(dstBd);
        }
        lock (_tinted)
        {
            if (_tinted.Count >= CacheLimit) _tinted.Clear();
            _tinted[key] = outBmp;
        }
        return outBmp;
    }

    /// <summary>Returns a tint-RGB bitmap of the glyph's shape at on-screen pixel size,
    /// with a real box-blurred, falloff-shaped alpha channel — the glow halo. Blurring the
    /// ALPHA (not the RGB) keeps the colouring pipeline simple.</summary>
    private static Bitmap GetGlow(string resourceName, int pw, int ph, Color tint)
    {
        var key = (resourceName, pw, ph, tint);
        lock (_glows)
        {
            if (_glows.TryGetValue(key, out var cached)) return cached;
        }
        var mask = GetMask(resourceName);
        var bbox = GetMaskBBox(resourceName);
        // The halo canvas is padded by P on every side so the box blur has transparent
        // margin to fade into. Without padding, glyphs whose strokes touch the mask edge
        // (the Ethernet jack's square outline) get hard-clipped by the bitmap boundary,
        // which reads as a sharp coloured square around the glyph.
        int radius = Math.Max(1, Math.Min(pw, ph) / 8);
        int pad = 2 * radius + 2;
        int cw = pw + 2 * pad, ch = ph + 2 * pad;
        var small = new Bitmap(cw, ch, PixelFormat.Format32bppArgb);
        using (var gg = Graphics.FromImage(small))
        {
            gg.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            gg.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            gg.CompositingQuality = System.Drawing.Drawing2D.CompositingQuality.HighQuality;
            // Draw only the CONTENT box of the mask, scaled to pw×ph — not the full canvas,
            // whose transparent padding would shrink the halo relative to the crisp glyph.
            gg.DrawImage(mask, new Rectangle(pad, pad, pw, ph), bbox, GraphicsUnit.Pixel);
        }
        var rect = new Rectangle(0, 0, cw, ch);
        BitmapData bd = small.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        try
        {
            // NOTE: the buffer must span the FULL padded canvas height (ch), not ph.
            // Sizing it by ph left the bottom 2*pad rows as the raw white mask (untinted),
            // which showed through as white lines in the bottom half of every glowing glyph.
            int len = Math.Abs(bd.Stride) * ch;
            var buf = new byte[len];
            Marshal.Copy(bd.Scan0, buf, 0, len);
            // Pull the alpha out, blur it separably (two box passes ~ gaussian-ish), then
            // apply a squared falloff curve v = a²/255. The curve keeps the halo bright right
            // at the strokes but pushes the blur bleed INSIDE dense glyphs' interiors down to
            // a faint wash. RGB is written as the caller's glow tint so the halo is actually
            // coloured (blue/amber), never white. NOTE: both pixel loops below must iterate
            // from byte 0 — an `i = 3` start shifts every write by one byte (tint B lands in
            // the alpha channel), which is what produced the opaque filled square bug.
            var alpha = new float[cw * ch];
            for (int p = 0, i = 0; i + 3 < len; i += 4, p++) alpha[p] = buf[i + 3];
            BoxBlur(alpha, cw, ch, radius, 2);
            for (int p = 0, i = 0; i + 3 < len; i += 4, p++)
            {
                int a = (int)alpha[p];
                int v = a * a / 255; // squared falloff: bright at the strokes, cleared between them
                buf[i] = tint.B; buf[i + 1] = tint.G; buf[i + 2] = tint.R; buf[i + 3] = (byte)v;
            }
            Marshal.Copy(buf, 0, bd.Scan0, len);
        }
        finally
        {
            small.UnlockBits(bd);
        }
        lock (_glows)
        {
            if (_glows.Count >= CacheLimit) _glows.Clear();
            _glows[key] = small;
        }
        return small;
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

    /// <summary>Draws an embedded glyph centred in its 26-unit design cell: a single
    /// full-opacity tinted image when off (dim grey), or a soft bloom (wide faint pass, mid
    /// pass, bright core) when glowing — the same layered look the other glyphs use.
    /// Opacity of the bloom passes is baked into the cached bitmaps, so these are plain
    /// DrawImage calls.</summary>
    private static void DrawMaskedGlyph(Graphics g, float x, float s, string maskResource, Color? glow, float widthUnits)
    {
        var mask = GetMask(maskResource);
        var bbox = GetMaskBBox(maskResource);
        var img = GetTinted(mask, glow ?? Theme.GlyphInk);
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
        g.CompositingQuality = System.Drawing.Drawing2D.CompositingQuality.HighQuality;

        // The drawing aspect comes from the CONTENT box, not the canvas: the two source
        // PNGs carry different transparent padding, and scaling by canvas dimensions is
        // what made one glyph read smaller/misshapen against the other.
        float aspect = bbox.Width / (float)bbox.Height;
        // Width is the requested design-space width; height follows the artwork's own
        // aspect ratio; centred in the 26-unit cell on both axes.
        float dw = widthUnits * s;
        float dh = dw / aspect;
        float dx = x + (26f - widthUnits) / 2f * s;
        // dh is in PIXELS but 26 is in design units — the vertical centring must convert
        // between the two. (A previous `(26f - dh) / 2f` mixed the two units, which pushed
        // the glyph above the control's top edge and clipped it whenever the scale > 1.)
        float dy = (26f * s - dh) / 2f;

        if (glow is null)
        {
            g.DrawImage(img, new RectangleF(dx, dy, dw, dh), bbox, GraphicsUnit.Pixel);
            return;
        }

        // Glow: ONE blurred halo pass beneath the crisp core. The halo uses a real
        // box-blurred, squared-falloff copy of the mask (see GetGlow), so it reads as a
        // soft bloom around the strokes without filling the glyph's interior. A second
        // stacked pass was removed: it only compounded the interior fill.
        int pw = Math.Max(4, (int)MathF.Round(dw));
        int ph = Math.Max(4, (int)MathF.Round(dh));
        Bitmap halo = GetGlow(maskResource, pw, ph, glow.Value);
        // The halo canvas carries `pad` pixels of transparent margin around the mask
        // (same formula as GetGlow), so drawing it 1:1 at that offset keeps the halo
        // registered exactly behind the crisp glyph, with the blur free to fade out
        // instead of being hard-clipped at a bitmap edge.
        int radius = Math.Max(1, Math.Min(pw, ph) / 8);
        int pad = 2 * radius + 2;
        g.DrawImage(halo, dx - pad, dy - pad, halo.Width, halo.Height);
        g.DrawImage(img, new RectangleF(dx, dy, dw, dh), bbox, GraphicsUnit.Pixel);
    }
}