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

    /// <summary>Unsized (100% DPI) glyph box. The RAM DIMM is a wide, short icon, so it
    /// uses a wider box than the square shared by the other glyphs; its drawn height is
    /// matched to the GPU/Drive glyphs so everything sits at the same size and centre.</summary>
    public (int w, int h) UnscaledBox => Kind == GlyphKind.Ram
        ? (UiLayout.RamGlyphW, UiLayout.GlyphSize)
        : (UiLayout.GlyphSize, UiLayout.GlyphSize);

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

        // The RAM DIMM is a wide, short icon drawn in a non-square (wide) box, so it is
        // rendered in physical pixels rather than the uniform design-space scale used by
        // the square glyphs — otherwise the shared scale would distort or clip it.
        if (Kind == GlyphKind.Ram)
        {
            DrawRam(g, Width, Height);
            return;
        }

        float s = Width > 0 ? Width / Design : 1f;
        g.ScaleTransform(s, s);
        using var pen = new Pen(Color.FromArgb(0x8A, 0x8A, 0x8A), 1.3f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        switch (Kind)
        {
            case GlyphKind.Cpu: DrawCpu(g, pen); break;
            case GlyphKind.Gpu: DrawGpu(g, pen); break;
            case GlyphKind.Drive: DrawDrive(g, pen); break;
        }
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

    private static void DrawGpu(Graphics g, Pen pen)
    {
        g.DrawRectangle(pen, 1.5f, 6.5f, 20f, 13f);
        g.DrawEllipse(pen, 4f, 9f, 7f, 7f);
        g.DrawEllipse(pen, 13.5f, 10.5f, 5f, 5f);
        g.DrawLine(pen, 24.5f, 9f, 24.5f, 16f);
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

    private static void DrawDrive(Graphics g, Pen pen)
    {
        g.DrawRectangle(pen, 3f, 6.5f, 20f, 13f);
        g.DrawRectangle(pen, 0.5f, 10.5f, 3f, 5f);
        g.DrawLine(pen, 9f, 10.5f, 19.5f, 10.5f);
        g.DrawLine(pen, 9f, 15f, 15f, 15f);
    }
}
