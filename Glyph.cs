using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>Which line-drawing icon a <see cref="Glyph"/> should draw.</summary>
internal enum GlyphKind { Cpu, Gpu, Ram, Drive }

/// <summary>
/// Minimalist line-drawing icons for the cards. Drawn in a fixed 26x26 design
/// space and scaled to the control's actual (DPI-scaled) size, so glyphs never
/// clip on high-DPI or multi-monitor setups.
/// </summary>
internal sealed class Glyph : Control
{
    private const float Design = 26f; // line drawings are authored in this 26x26 design space

    public GlyphKind Kind { get; set; }

    /// <summary>Unsized (100% DPI) glyph box. The RAM DIMM, the SSD, and the GPU are wide,
    /// short icons, so each uses a wider box than the square shared by the CPU glyph; their
    /// drawn height is matched to the other glyphs so everything sits at the same size and
    /// centre, with width following each icon's own (wide) aspect ratio.</summary>
    public (int w, int h) UnscaledBox => Kind switch
    {
        GlyphKind.Ram   => (UiLayout.RamGlyphW, UiLayout.GlyphSize),
        GlyphKind.Drive => (UiLayout.DriveGlyphW, UiLayout.GlyphSize),
        GlyphKind.Gpu   => (UiLayout.GpuGlyphW, UiLayout.GlyphSize),
        _               => (UiLayout.GlyphSize, UiLayout.GlyphSize),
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
        using var pen = new Pen(Color.FromArgb(0x8A, 0x8A, 0x8A), 1.3f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        if (Kind == GlyphKind.Cpu)
            DrawCpu(g, pen);
    }

    private static void DrawCpu(Graphics g, Pen pen)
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

    private static void DrawGpu(Graphics g, int boxW, int boxH)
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
            using var pen = new Pen(Color.FromArgb(0x8A, 0x8A, 0x8A), 1.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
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
            using var pen = new Pen(Color.FromArgb(0x8A, 0x8A, 0x8A), 1.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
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
            using var pen = new Pen(Color.FromArgb(0x8A, 0x8A, 0x8A), 1.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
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
