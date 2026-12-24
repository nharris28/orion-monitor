using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>
/// A pair of system-tray icons for one component (CPU or GPU): a glyph icon and a
/// temperature-text icon. Both are tinted with the app's live temperature heat colour
/// (the same <see cref="LoadBar.HeatColor"/> ramp the temperature bars and rings use).
///
/// Windows limits each tray icon to 16x16 device pixels at 100% display scaling — this
/// is fixed by the OS and cannot be enlarged from an application. Rather than cramming
/// glyph and digits into one slot, "both" mode spawns a second tray icon, giving the
/// temperature its own full slot (and the glyph its own).
///
/// The right-click menu's "Glyph" / "Temp" checks control which of the two icons are
/// shown (at least one must stay). "Remove from System Tray" hides both; the main
/// window's "+" menu can put them back.
///
/// Icons are re-rendered only when the displayed temperature actually changes, and the
/// previous icon's GDI handle is destroyed on every swap, so no handles leak over a
/// long session.
/// </summary>
internal sealed class TempTrayIcon : IDisposable
{
    private const int Canvas = 32; // rendered at 2x the tray slot; the OS downscales it crisply

    private readonly NotifyIcon _niGlyph;
    private readonly NotifyIcon _niTemp;
    private readonly GlyphKind _kind;
    private readonly string _label;
    private readonly int _modeIndex; // Settings tray-mode slot: 0 = CPU, 1 = GPU
    private string _lastText = "\0";
    private double _lastCelsius;
    private IntPtr _glyphHandle = IntPtr.Zero;
    private IntPtr _tempHandle = IntPtr.Zero;
    private bool _showGlyph;
    private bool _showTemp;
    private bool _removed;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public TempTrayIcon(GlyphKind kind, string label, Action onOpen)
    {
        _kind = kind;
        _label = label;
        _modeIndex = kind == GlyphKind.Cpu ? 0 : 1;
        ReadMode();

        // One shared menu drives both icons: toggling a check updates both at once.
        var menu = new ContextMenuStrip { BackColor = Theme.Card, ForeColor = Theme.Hi };
        menu.Items.Add("Open Orion Monitor", null, (s, e) => onOpen());
        menu.Items.Add(new ToolStripSeparator());
        var glyphItem = new ToolStripMenuItem("Glyph") { Checked = _showGlyph };
        var tempItem = new ToolStripMenuItem("Temp") { Checked = _showTemp };
        glyphItem.Click += (s, e) => ToggleGlyph();
        tempItem.Click += (s, e) => ToggleTemp();
        menu.Opening += (s, e) => { glyphItem.Checked = _showGlyph; tempItem.Checked = _showTemp; };
        menu.Items.Add(glyphItem);
        menu.Items.Add(tempItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Remove from System Tray", null, (s, e) => Remove());

        _niGlyph = MakeIcon(menu, onOpen);
        _niTemp = MakeIcon(menu, onOpen);
        ApplyVisibility();
        Update(0); // seed with the "no reading" icon so the tray never shows an empty slot
    }

    private NotifyIcon MakeIcon(ContextMenuStrip menu, Action onOpen)
    {
        var ni = new NotifyIcon { Text = _label, Visible = false };
        ni.ContextMenuStrip = menu;
        ni.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) onOpen(); };
        ni.DoubleClick += (s, e) => onOpen();
        return ni;
    }

    // The tray slot is a single 16x16 image, so at least one display element must remain:
    // unchecking the last of Glyph/Temp is a no-op (the check stays on).
    private void ToggleGlyph()
    {
        if (_showGlyph && !_showTemp) return;
        _showGlyph = !_showGlyph;
        ApplyMode();
    }

    private void ToggleTemp()
    {
        if (_showTemp && !_showGlyph) return;
        _showTemp = !_showTemp;
        ApplyMode();
    }

    private void ApplyMode()
    {
        Settings.SetTrayMode(_modeIndex, _showGlyph && _showTemp ? 2 : _showTemp ? 1 : 0);
        ReloadMode();
    }

    private void ReadMode()
    {
        int mode = Settings.GetTrayMode(_modeIndex);
        _showGlyph = mode != 1;
        _showTemp = mode >= 1;
    }

    /// <summary>Applies the saved display mode (after the menu or Restore Defaults changes it).</summary>
    internal void ReloadMode()
    {
        ReadMode();
        ApplyVisibility();
        _lastText = "\0"; // force Update() to re-render the now-visible icon(s)
        Update(_lastCelsius);
    }

    private void ApplyVisibility()
    {
        try { _niGlyph.Visible = _showGlyph && !_removed; } catch { }
        try { _niTemp.Visible = _showTemp && !_removed; } catch { }
    }

    /// <summary>True while the user has removed this component's icon(s) from the tray (session-only).</summary>
    internal bool Removed { get { return _removed; } }

    private void Remove()
    {
        if (_removed) return;
        _removed = true;
        ApplyVisibility();
    }

    /// <summary>Puts a removed tray icon back and forces the next update to re-render it.</summary>
    internal void Restore()
    {
        if (!_removed) return;
        _removed = false;
        ApplyVisibility();
        _lastText = "\0"; // force Update() to re-render on the next tick
        Update(_lastCelsius);
    }

    /// <summary>Refresh the icon(s) + tooltip(s). Re-renders only when the displayed
    /// reading changes (integer-graded, so this fires a few times a minute at most).</summary>
    public void Update(double celsius)
    {
        if (_removed) return; // removed icons render nothing and cost no CPU
        _lastCelsius = celsius;
        string text = celsius > 0 ? MainForm.TempStr(celsius) : "–";
        if (text == _lastText) return;
        _lastText = text;

        // The OS tooltip covers the whole icon, so hovering it names the component.
        try { if (_showGlyph) _niGlyph.Text = $"{_label} {text}"; } catch { } // NotifyIcon.Text caps at 63 chars
        try { if (_showTemp) _niTemp.Text = $"{_label} {text}"; } catch { }

        // Same heat ramp as the temperature bars/rings: cool when idle → red as it
        // approaches the component's limit. Muted grey when there is no reading.
        Color ink = celsius > 0 ? LoadBar.HeatColor(Percent.ToFraction(celsius)) : Theme.Lo;

        if (_showGlyph && !_removed) SetIcon(ref _glyphHandle, _niGlyph, RenderGlyph(ink));
        if (_showTemp && !_removed) SetIcon(ref _tempHandle, _niTemp, RenderTemp(ink, text));
    }

    private void SetIcon(ref IntPtr lastHandle, NotifyIcon ni, Bitmap bmp)
    {
        IntPtr handle = bmp.GetHicon();
        bmp.Dispose();
        // Verified empirically on .NET 8: Icon.FromHandle's wrapper does NOT own the
        // underlying HICON (disposing the wrapper leaves the handle alive), so the manual
        // DestroyIcon below is the required ownership pattern, not a belt-and-braces one.
        if (handle == IntPtr.Zero) return; // keep the previous icon if GDI failed
        IntPtr old = lastHandle;
        lastHandle = handle;
        ni.Icon = Icon.FromHandle(handle);
        if (old != IntPtr.Zero) DestroyIcon(old); // the swap is done; release the old HICON
    }

    public void Dispose()
    {
        _removed = true;
        try { _niGlyph.Visible = false; } catch { }
        try { _niTemp.Visible = false; } catch { }
        try { _niGlyph.Dispose(); } catch { }
        try { _niTemp.Dispose(); } catch { }
        if (_glyphHandle != IntPtr.Zero) { DestroyIcon(_glyphHandle); _glyphHandle = IntPtr.Zero; }
        if (_tempHandle != IntPtr.Zero) { DestroyIcon(_tempHandle); _tempHandle = IntPtr.Zero; }
    }

    /// <summary>The glyph-only tray bitmap: the glyph fills the whole 32px canvas so it
    /// still reads after the OS halves it to the 16px tray slot.</summary>
    private Bitmap RenderGlyph(Color ink)
    {
        var bmp = new Bitmap(Canvas, Canvas, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            DrawGlyph(g, ink, new Rectangle(1, 1, Canvas - 2, Canvas - 2));
            // Dilate the GPU glyph's thin strokes so they survive the OS downscale.
            if (_kind == GlyphKind.Gpu) ThickenAlpha(bmp, ink, Canvas);
        }
        return bmp;
    }

    // Long-lived render scratch: this runs ~2x/sec per tray icon, so the high-res
    // canvas, the font and the scan buffer are created once and reused.
    private static Font? _tempFont;
    private static Bitmap? _hiCanvas;
    private static byte[]? _scanBuf;

    /// <summary>The temperature-only tray bitmap: the digits fill the whole 32px canvas,
    /// tinted with the heat colour like everything else.</summary>
    private static Bitmap RenderTemp(Color ink, string text)
    {
        // Render at high resolution, crop to the text's actual ink bounds, then scale the
        // cropped region edge-to-edge into the tray canvas. That squeezes every pixel out of
        // the OS's fixed-size tray slot; measuring the font's padded metrics instead leaves
        // unused margin around the digits.
        const int Big = 512;
        var hi = _hiCanvas ??= new Bitmap(Big, Big, PixelFormat.Format32bppArgb);
        _tempFont ??= new Font("Segoe UI", 200f, FontStyle.Bold, GraphicsUnit.Pixel);
        using (var g = Graphics.FromImage(hi))
        {
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            g.Clear(Color.Transparent);
            TextRenderer.DrawText(g, text, _tempFont, new Rectangle(0, 0, Big, Big), ink,
                TextFormatFlags.NoPadding | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        // Tight ink bounds: scan for the outermost marked pixels.
        int minX = Big, minY = Big, maxX = -1, maxY = -1;
        var rect = new Rectangle(0, 0, Big, Big);
        var data = hi.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            int stride = data.Stride;
            var buf = _scanBuf ??= new byte[stride * Big];
            Array.Clear(buf, 0, buf.Length);
            Marshal.Copy(data.Scan0, buf, 0, buf.Length);
            for (int y = 0; y < Big; y++)
                for (int x = 0; x < Big; x++)
                    if (buf[y * stride + x * 4 + 3] > 40)
                    {
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
        }
        finally { hi.UnlockBits(data); }
        if (maxX < minX) { minX = 0; minY = 0; maxX = Big - 1; maxY = Big - 1; } // empty-text guard
        int inkW = maxX - minX + 1, inkH = maxY - minY + 1;

        // Scale the cropped text to fill the canvas (contain), centred.
        var bmp = new Bitmap(Canvas, Canvas, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            float s = Math.Min(Canvas / (float)inkW, Canvas / (float)inkH);
            float dw = inkW * s, dh = inkH * s;
            g.DrawImage(hi, new RectangleF((Canvas - dw) / 2f, (Canvas - dh) / 2f, dw, dh),
                new Rectangle(minX, minY, inkW, inkH), GraphicsUnit.Pixel);
        }
        return bmp;
    }

    /// <summary>Grows every marked pixel by one pixel (3x3 alpha dilation), in place,
    /// limited to columns &lt; <paramref name="maxX"/>. Only ever applied to the tray copy of
    /// the GPU glyph.</summary>
    private static void ThickenAlpha(Bitmap bmp, Color ink, int maxX)
    {
        var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
        var data = bmp.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        try
        {
            int stride = data.Stride, h = bmp.Height, w = bmp.Width;
            var src = new byte[stride * h];
            Marshal.Copy(data.Scan0, src, 0, src.Length);
            var dst = (byte[])src.Clone();
            for (int y = 0; y < h; y++)
                for (int x = 0; x < Math.Min(w, maxX); x++)
                {
                    int off = y * stride + x * 4;
                    if (src[off + 3] < 40) continue;
                    // 3x3 neighbourhood: if any neighbour is marked, mark this one solid.
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int yy = y + dy;
                        if (yy < 0 || yy >= h) continue;
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int xx = x + dx;
                            if (xx < 0 || xx >= w || xx >= maxX) continue;
                            int no = yy * stride + xx * 4;
                            if (src[no + 3] >= 40) { dst[off] = ink.B; dst[off + 1] = ink.G; dst[off + 2] = ink.R; dst[off + 3] = 255; break; }
                        }
                    }
                }
            Marshal.Copy(dst, 0, data.Scan0, dst.Length);
        }
        finally { bmp.UnlockBits(data); }
    }

    // The glyph is drawn to fill <paramref name="box"/>, so after the OS halves the 32px
    // canvas to the 16px tray slot the shape still reads at a glance.
    private void DrawGlyph(Graphics g, Color ink, Rectangle box)
    {
        if (_kind == GlyphKind.Cpu)
        {
            // The CPU glyph is vector line art authored in a 26-unit design space. Fill the
            // box with it, scaling the pen so its on-screen weight never drops below ~2.5px
            // (a hairline pen would vanish when the OS downscales to tray size).
            float s = Math.Min(box.Width / 26f, box.Height / 26f);
            var pen = Gfx.CapPen(ink, Math.Max(2.4f, 2.5f / s));
            var state = g.Save();
            g.TranslateTransform(box.X + (box.Width - 26f * s) / 2f, box.Y + (box.Height - 26f * s) / 2f);
            g.ScaleTransform(s, s);
            Glyph.DrawCpu(g, pen);
            g.Restore(state);
        }
        else if (_kind == GlyphKind.Gpu)
        {
            // The GPU glyph is the embedded artwork (user-supplied, unmodified); the tray
            // copy is flat-tinted to the heat colour so the glyph itself signals temperature.
            // DrawGpuTinted stretches its copy to fill the given size (disclosed to user).
            Glyph.DrawGpuTinted(g, box.Width, box.Height, ink);
        }
    }
}