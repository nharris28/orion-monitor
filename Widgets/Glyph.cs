using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>Which line-drawing icon a <see cref="Glyph"/> should draw.</summary>
internal enum GlyphKind { Cpu, Gpu, Ram, Drive, Bolt }

/// <summary>
/// Minimalist line-drawing icons for the cards. Drawn in a fixed 26x26 design
/// space and scaled to the control's actual (DPI-scaled) size, so glyphs never
/// clip on high-DPI or multi-monitor setups.
/// </summary>
internal sealed class Glyph : Control
{
    private const float Design = 26f; // line drawings are authored in this 26x26 design space

    public GlyphKind Kind { get; set; }

    private bool _hover;
    private bool _interactiveWired;

    /// <summary>When true the glyph acts as a button: hand cursor, hover highlight (the
    /// same Theme.Hover language the chevron and gear buttons use), and Click fires. Only
    /// the Power card's bolt uses this today — clicking it toggles the legend strip.</summary>
    public bool Interactive
    {
        set
        {
            Cursor = value ? Cursors.Hand : Cursors.Default;
            if (value && !_interactiveWired)
            {
                _interactiveWired = true;
                MouseEnter += (s, e) => { _hover = true; Invalidate(); };
                MouseLeave += (s, e) => { _hover = false; Invalidate(); };
            }
        }
    }

    /// <summary>Unsized (100% DPI) glyph box. The RAM DIMM, the SSD, and the GPU are wide,
    /// short icons, so each uses a wider box than the square shared by the CPU glyph; their
    /// drawn height is matched to the other glyphs so everything sits at the same size and
    /// centre, with width following each icon's own (wide) aspect ratio.</summary>
    public (int w, int h) UnscaledBox => Kind switch
    {
        GlyphKind.Ram   => (UiLayout.RamGlyphW, UiLayout.GlyphSize),
        GlyphKind.Drive => (UiLayout.DriveGlyphW, UiLayout.GlyphSize),
        GlyphKind.Gpu   => (UiLayout.GpuGlyphW, UiLayout.GlyphSize),
        _               => (UiLayout.GlyphSize, UiLayout.GlyphSize), // Cpu and Bolt share the square box
    };

    public Glyph()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        SizeChanged += (s, e) => Invalidate(); // a DPI rescale changes the box; repaint in the new size
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Card);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (_hover)
        {
            using var hoverPath = CardPanel.RoundedRect(new Rectangle(1, 1, Width - 2, Height - 2), Math.Min(Width, Height) / 2f);
            g.FillPath(Gfx.Brush(Theme.Hover), hoverPath);
        }

        // The RAM DIMM, the SSD, and the GPU are all rendered from their embedded image in
        // physical pixels (rather than the uniform design-space scale the CPU uses). This lets
        // their heights match the other glyphs and keeps them clean at any DPI — the RAM/SSD
        // are wide, so a shared design scale would distort or clip them.
        if (Kind == GlyphKind.Ram)
        {
            DrawRam(g, Width, Height);
            return;
        }
        if (Kind == GlyphKind.Drive)
        {
            DrawDrive(g, Width, Height);
            return;
        }
        if (Kind == GlyphKind.Gpu)
        {
            DrawGpu(g, Width, Height);
            return;
        }

        float s = Width > 0 ? Width / Design : 1f;
        g.ScaleTransform(s, s);
        var pen = Gfx.CapPen(_hover ? Theme.Hi : Theme.GlyphInk, 1.3f);
        if (Kind == GlyphKind.Cpu)
            DrawCpu(g, pen);
        else if (Kind == GlyphKind.Bolt)
            DrawBolt(g, pen);
    }

    /// <summary>Lightning-bolt line art for the Power card, in the shared 26×26 design
    /// space (same stroke style as the CPU glyph). Six-point outline polygon.</summary>
    internal static void DrawBolt(Graphics g, Pen pen)
    {
        PointF[] pts =
        {
            new(15.0f,  1.5f),  // top point
            new( 5.5f, 15.0f),  // down-left to the waist
            new(11.0f, 15.0f),  // waist notch in
            new( 9.5f, 24.5f),  // bottom point
            new(20.0f, 10.5f),  // up-right to the upper waist
            new(14.0f, 10.5f),  // upper waist notch in
        };
        g.DrawPolygon(pen, pts);
    }

    internal static void DrawCpu(Graphics g, Pen pen)
    {
        g.DrawRectangle(pen, 4.5f, 4.5f, 17f, 17f);
        g.DrawRectangle(pen, 10f, 10f, 6f, 6f);
        foreach (float p in new[] { 9f, 13f, 17f })
        {
            g.DrawLine(pen, p, 1.5f, p, 4.5f);
            g.DrawLine(pen, p, 21.5f, p, 24.5f);
            g.DrawLine(pen, 1.5f, p, 4.5f, p);
            g.DrawLine(pen, 21.5f, p, 24.5f, p);
        }
    }

    private static Bitmap? _gpuImage;

    internal static void DrawGpu(Graphics g, int boxW, int boxH)
    {
        if (boxW <= 0 || boxH <= 0) return;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;
        Bitmap img;
        try { img = GetGpuImage(); }
        catch
        {
            // Defensive fallback: a simple card + fan centred in the box, so the
            // card never renders blank if the embedded image is ever unavailable.
            var pen = Gfx.CapPen(Theme.GlyphInk, 1.4f);
            float fh = boxH * 0.5f;
            float fw = Math.Min(boxW - Math.Max(6f, boxW * 0.16f), fh * 1.7f);
            g.DrawRectangle(pen, (boxW - fw) / 2f, (boxH - fh) / 2f, fw, fh);
            return;
        }
        float aspect = img.Width / (float)img.Height;
        // The GPU art (PCB + fan) is a wide icon. Draw it a touch larger than the RAM
        // glyph's length so it reads with real presence, and keep it well inside its wide
        // box (with side clearance) so the full boundary — including the right and bottom
        // edges — never clips at any DPI. Width follows the icon's own aspect ratio.
        float h = boxH * 0.90f;
        float w = h * aspect;
        float availW = boxW - Math.Max(3f, boxW * 0.06f) * 2f;
        if (w > availW) { w = availW; h = w / aspect; }
        g.DrawImage(img, (boxW - w) / 2f, (boxH - h) / 2f, w, h);
    }

    private static Bitmap? _tintedGpu;      // 1-entry cache: the tray only ever tints one colour at a time
    private static Color _tintedGpuFor;
    private static bool _tintedGpuValid;

    /// <summary>Draws the GPU artwork flat-tinted to a single colour, STRETCHED to fill the
    /// given box. Used by the tray icons only: the tray slot is a fixed 16px square while the
    /// artwork is a wide card shape, so preserving its aspect ratio would squash it into an
    /// illegible smear — filling the slot (like the CPU glyph does) keeps the silhouette
    /// readable. The embedded artwork is never modified — a tinted copy is built once per
    /// colour and cached until the colour changes.</summary>
    internal static void DrawGpuTinted(Graphics g, int boxW, int boxH, Color tint)
    {
        if (boxW <= 0 || boxH <= 0) return;
        Bitmap img;
        try { img = GetGpuImage(); }
        catch
        {
            // Defensive fallback matching DrawGpu: a simple card outline in the tint colour.
            var pen = Gfx.CapPen(tint, 1.6f);
            float fh = boxH * 0.5f;
            float fw = Math.Min(boxW - Math.Max(6f, boxW * 0.16f), fh * 1.7f);
            g.DrawRectangle(pen, (boxW - fw) / 2f, (boxH - fh) / 2f, fw, fh);
            return;
        }

        Bitmap tinted = GetGpuTinted(tint);

        // Fill the square tray slot (1px margin each side). The tray copy is stretched to the
        // slot's aspect on purpose — see the method summary. The in-app card still draws the
        // artwork at its true aspect ratio via DrawGpu.
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;
        g.DrawImage(tinted, new Rectangle(1, 1, boxW - 2, boxH - 2));
    }

    /// <summary>Returns a flat-tinted copy of the GPU artwork (RGB replaced by the tint,
    /// original alpha kept as the shape mask), cached until the requested colour changes.</summary>
    private static Bitmap GetGpuTinted(Color tint)
    {
        if (_tintedGpuValid && _tintedGpuFor == tint) return _tintedGpu!;
        Bitmap src = GetGpuImage();
        var tinted = new Bitmap(src.Width, src.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(tinted))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(src, 0, 0, src.Width, src.Height);
        }
        // Recolour in place: every non-transparent pixel becomes the flat tint colour.
        // (Copied through a managed buffer — no /unsafe needed for a small glyph bitmap.)
        var rect = new Rectangle(0, 0, tinted.Width, tinted.Height);
        var data = tinted.LockBits(rect, System.Drawing.Imaging.ImageLockMode.ReadWrite,
                                   System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            int bytes = data.Stride * tinted.Height;
            var buf = new byte[bytes];
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0, buf, 0, bytes);
            for (int off = 0; off + 3 < bytes; off += 4) // BGRA order
            {
                if (buf[off + 3] != 0) { buf[off] = tint.B; buf[off + 1] = tint.G; buf[off + 2] = tint.R; }
            }
            System.Runtime.InteropServices.Marshal.Copy(buf, 0, data.Scan0, bytes);
        }
        finally { tinted.UnlockBits(data); }

        _tintedGpu?.Dispose();
        _tintedGpu = tinted;
        _tintedGpuFor = tint;
        _tintedGpuValid = true;
        return _tintedGpu;
    }

    private static Bitmap GetGpuImage()
    {
        if (_gpuImage != null) return _gpuImage;
        var asm = System.Reflection.Assembly.GetExecutingAssembly();
        string? name = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("gpu_icon.png", StringComparison.OrdinalIgnoreCase));
        if (name == null) throw new System.InvalidOperationException("gpu_icon.png not found in assembly");
        using var stream = asm.GetManifestResourceStream(name) ?? throw new System.InvalidOperationException("gpu_icon.png stream is null");
        using (var raw = new Bitmap(stream))
            _gpuImage = CropToContent(raw);
        return _gpuImage;
    }

    private static Bitmap? _ramImage;

    private static void DrawRam(Graphics g, int boxW, int boxH)
    {
        if (boxW <= 0 || boxH <= 0) return;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;
        Bitmap img;
        try { img = GetRamImage(); }
        catch
        {
            // Defensive fallback: a simple wide RAM bar centred in the box, so the
            // card never renders blank if the embedded image is ever unavailable.
            var pen = Gfx.CapPen(Theme.GlyphInk, 1.4f);
            float fh = boxH * 0.5f;
            float fw = Math.Min(boxW - Math.Max(6f, boxW * 0.16f), fh * 2.4f);
            g.DrawRectangle(pen, (boxW - fw) / 2f, (boxH - fh) / 2f, fw, fh);
            return;
        }
        float aspect = img.Width / (float)img.Height;
        // Match the height of the GPU/Drive glyphs: their body is 13/26 = 50% of the
        // shared box, so drawing the RAM icon at 50% of its box height keeps it the
        // same size and vertically centred as the others, with width following the
        // icon's own (wide) aspect ratio.
        float h = boxH * 0.5f;
        float w = h * aspect;
        float availW = boxW - Math.Max(2f, boxW * 0.04f) * 2f;
        if (w > availW) { w = availW; h = w / aspect; }
        g.DrawImage(img, (boxW - w) / 2f, (boxH - h) / 2f, w, h);
    }

    private static Bitmap GetRamImage()
    {
        if (_ramImage != null) return _ramImage;
        var asm = System.Reflection.Assembly.GetExecutingAssembly();
        string? name = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("ram_icon.png", StringComparison.OrdinalIgnoreCase));
        if (name == null) throw new System.InvalidOperationException("ram_icon.png not found in assembly");
        using var stream = asm.GetManifestResourceStream(name) ?? throw new System.InvalidOperationException("ram_icon.png stream is null");
        using (var raw = new Bitmap(stream))
            _ramImage = CropToContent(raw);
        return _ramImage;
    }

    /// <summary>Crops a bitmap to its non-transparent content bounds (the source icon has
    /// transparent padding above/below/around the DIMM) so the drawn size matches the
    /// visible art exactly and it stays centred in its box. Runs once at startup; the
    /// result is cached in <see cref="_ramImage"/>.</summary>
    private static Bitmap CropToContent(Bitmap src)
    {
        int w = src.Width, h = src.Height;
        int minx = w, miny = h, maxx = -1, maxy = -1;
        var rect = new Rectangle(0, 0, w, h);
        var bd = src.LockBits(rect, System.Drawing.Imaging.ImageLockMode.ReadOnly,
            System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            int stride = bd.Stride;
            var buf = new byte[stride * h];
            System.Runtime.InteropServices.Marshal.Copy(bd.Scan0, buf, 0, buf.Length);
            for (int y = 0; y < h; y++)
            {
                int row = y * stride;
                for (int x = 0; x < w; x++)
                {
                    if (buf[row + x * 4 + 3] > 20) // BGRA → alpha is the 4th byte
                    {
                        if (x < minx) minx = x;
                        if (x > maxx) maxx = x;
                        if (y < miny) miny = y;
                        if (y > maxy) maxy = y;
                    }
                }
            }
        }
        finally { src.UnlockBits(bd); }
        if (maxx < minx || maxy < miny) return src; // nothing opaque → use as-is
        return src.Clone(new Rectangle(minx, miny, maxx - minx + 1, maxy - miny + 1), src.PixelFormat);
    }

    private static Bitmap? _ssdImage;

    private static void DrawDrive(Graphics g, int boxW, int boxH)
    {
        if (boxW <= 0 || boxH <= 0) return;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;
        Bitmap img;
        try { img = GetSsdImage(); }
        catch
        {
            // Defensive fallback: a simple wide drive bar centred in the box, so the
            // card never renders blank if the embedded image is ever unavailable.
            var pen = Gfx.CapPen(Theme.GlyphInk, 1.4f);
            float fh = boxH * 0.5f;
            float fw = Math.Min(boxW - Math.Max(6f, boxW * 0.14f), fh * 3.0f);
            g.DrawRectangle(pen, (boxW - fw) / 2f, (boxH - fh) / 2f, fw, fh);
            return;
        }
        float aspect = img.Width / (float)img.Height;
        // Match the height of the CPU/GPU glyphs: their body is ~50% of the shared box, so
        // drawing the SSD at 50% of its box height keeps it the same size and vertically
        // centred as the others, with width following the icon's own (wide) aspect ratio.
        float h = boxH * 0.5f;
        float w = h * aspect;
        float availW = boxW - Math.Max(2f, boxW * 0.04f) * 2f;
        if (w > availW) { w = availW; h = w / aspect; }
        g.DrawImage(img, (boxW - w) / 2f, (boxH - h) / 2f, w, h);
    }

    private static Bitmap GetSsdImage()
    {
        if (_ssdImage != null) return _ssdImage;
        var asm = System.Reflection.Assembly.GetExecutingAssembly();
        string? name = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("ssd_icon.png", StringComparison.OrdinalIgnoreCase));
        if (name == null) throw new System.InvalidOperationException("ssd_icon.png not found in assembly");
        using var stream = asm.GetManifestResourceStream(name) ?? throw new System.InvalidOperationException("ssd_icon.png stream is null");
        using (var raw = new Bitmap(stream))
            _ssdImage = CropToContent(raw);
        return _ssdImage;
    }
}
