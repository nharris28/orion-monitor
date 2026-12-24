using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;

namespace HwMonitor;

/// <summary>
/// Writes a report as a PDF. Written directly rather than through a printer or a library: it
/// needs only text, lines, rectangles and a few small pictures, and the text stays selectable. Uses Helvetica, which
/// every PDF reader has; Arial has the same widths, so it does the measuring.
/// </summary>
internal sealed class ReportPdf : IReportCanvas, IDisposable
{
    private const float MarginY = 40;
    private static readonly SizeF Letter = new(612, 792), A4 = new(595, 842);
    private static readonly Encoding Latin = CodePagesEncodingProvider.Instance.GetEncoding(1252, new EncoderReplacementFallback("?"), DecoderFallback.ReplacementFallback)!;

    private readonly SizeF _page = RegionInfo.CurrentRegion.IsMetric ? A4 : Letter;
    private readonly StringBuilder _ink = new();
    private readonly List<(GlyphKind kind, SizeF size)> _glyphs = new(); // the pictures used, by number
    private readonly Bitmap _bitmap = new(1, 1);
    private readonly Graphics _ruler;
    private readonly Font _regular = new("Arial", 100, FontStyle.Regular, GraphicsUnit.Pixel), _bold = new("Arial", 100, FontStyle.Bold, GraphicsUnit.Pixel);
    private readonly Dictionary<(string, bool), float> _widths = new();

    private ReportPdf() => _ruler = Graphics.FromImage(_bitmap);

    internal static byte[] Write(SessionReport report)
    {
        using var pdf = new ReportPdf();
        var page = new ReportPage(report);
        var pages = new List<string>();
        float bottom = pdf._page.Height - MarginY - 14, y = MarginY; // 14 = the page number line
        for (int i = 0; i < page.Blocks.Count; i++)
        {
            var block = page.Blocks[i];
            float need = 0;
            for (int j = i; j < page.Blocks.Count; j++)
            {
                need += page.Blocks[j].Height;
                if (!page.Blocks[j].KeepWithNext) break;
            }
            if (y > MarginY && y + need > bottom) { pages.Add(pdf.TakePage()); y = MarginY; }
            block.Draw(pdf, y);
            y += block.Height;
        }
        pages.Add(pdf.TakePage());
        for (int i = 0; i < pages.Count; i++)
        {
            pdf.Text($"Orion Monitor  ·  page {i + 1} of {pages.Count}", 0, pdf._page.Height - MarginY, 8, ReportColors.Quiet);
            pages[i] += pdf.TakePage();
        }
        return pdf.Assemble(pages, ReportPage.TitleOf(report));
    }

    private string TakePage() { string s = _ink.ToString(); _ink.Clear(); return s; }

    // ---- drawing (PDF measures up from the bottom left) ----

    private float X(float x) => (_page.Width - ReportPage.Width) / 2 + x;
    private float Y(float y) => _page.Height - y;
    private static string N(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);
    private static string Rgb(Color c) => $"{N(c.R / 255f)} {N(c.G / 255f)} {N(c.B / 255f)}";

    public float Measure(string text, float size, bool bold = false)
    {
        if (!_widths.TryGetValue((text, bold), out float w))
        {
            using var format = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces };
            _widths[(text, bold)] = w = _ruler.MeasureString(text, bold ? _bold : _regular, PointF.Empty, format).Width / 100;
        }
        return w * size;
    }

    public void Text(string text, float x, float baseline, float size, Color color, bool bold = false)
    {
        if (text.Length == 0) return;
        _ink.Append($"BT {Rgb(color)} rg /{(bold ? "B" : "R")} {N(size)} Tf {N(X(x))} {N(Y(baseline))} Td <{Convert.ToHexString(Latin.GetBytes(text))}> Tj ET\n");
    }

    public void Fill(RectangleF a, Color color, float radius = 0)
    {
        _ink.Append($"{Rgb(color)} rg ");
        if (radius <= 0) { _ink.Append($"{N(X(a.X))} {N(Y(a.Bottom))} {N(a.Width)} {N(a.Height)} re f\n"); return; }
        float l = X(a.Left), r = X(a.Right), t = Y(a.Top), b = Y(a.Bottom), k = radius * 0.4477f; // where a curve's handles sit for a round corner
        _ink.Append($"{N(l + radius)} {N(t)} m {N(r - radius)} {N(t)} l {N(r - k)} {N(t)} {N(r)} {N(t - k)} {N(r)} {N(t - radius)} c ")
            .Append($"{N(r)} {N(b + radius)} l {N(r)} {N(b + k)} {N(r - k)} {N(b)} {N(r - radius)} {N(b)} c ")
            .Append($"{N(l + radius)} {N(b)} l {N(l + k)} {N(b)} {N(l)} {N(b + k)} {N(l)} {N(b + radius)} c ")
            .Append($"{N(l)} {N(t - radius)} l {N(l)} {N(t - k)} {N(l + k)} {N(t)} {N(l + radius)} {N(t)} c f\n");
    }

    public void Line(IReadOnlyList<PointF> points, Color color, float width)
    {
        _ink.Append($"{Rgb(color)} RG {N(width)} w 1 j 1 J ");
        for (int i = 0; i < points.Count; i++) _ink.Append($"{N(X(points[i].X))} {N(Y(points[i].Y))} {(i == 0 ? "m" : "l")} ");
        _ink.Append("S\n");
    }

    public void Glyph(GlyphKind kind, RectangleF a)
    {
        int n = _glyphs.FindIndex(g => g.kind == kind);
        if (n < 0) { n = _glyphs.Count; _glyphs.Add((kind, a.Size)); }
        _ink.Append($"q {N(a.Width)} 0 0 {N(a.Height)} {N(X(a.X))} {N(Y(a.Bottom))} cm /G{n} Do Q\n");
    }

    /// <summary>A glyph as a sharp picture: its colours, and its transparency as a separate mask.</summary>
    private static (int w, int h, byte[] rgb, byte[] alpha) Picture(GlyphKind kind, SizeF size)
    {
        const int fine = 4; // pixels per point: sharp on screen and when zoomed in
        int w = (int)Math.Round(size.Width * fine), h = (int)Math.Round(size.Height * fine);
        using var picture = HwMonitor.Glyph.Picture(kind, w, h);
        var data = picture.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var bgra = new byte[w * h * 4]; // 32-bit rows have no padding
        Marshal.Copy(data.Scan0, bgra, 0, bgra.Length);
        picture.UnlockBits(data);
        var rgb = new byte[w * h * 3];
        var alpha = new byte[w * h];
        for (int i = 0; i < alpha.Length; i++)
        {
            (rgb[i * 3], rgb[i * 3 + 1], rgb[i * 3 + 2]) = (bgra[i * 4 + 2], bgra[i * 4 + 1], bgra[i * 4]);
            alpha[i] = bgra[i * 4 + 3];
        }
        return (w, h, rgb, alpha);
    }

    // ---- file ----

    private static byte[] Stream(string entries, byte[] content)
    {
        using var packed = new MemoryStream();
        using (var z = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true)) z.Write(content);
        return Ascii($"<< {entries}/Length {packed.Length} /Filter /FlateDecode >>\nstream\n").Concat(packed.ToArray()).Concat(Ascii("\nendstream")).ToArray();
    }

    private byte[] Assemble(List<string> pages, string title)
    {
        const int firstGlyph = 6; // objects 1-5 are the catalog, page list, two fonts and the title
        int firstPage = firstGlyph + _glyphs.Count * 2;
        var objects = new List<byte[]>
        {
            Ascii("<< /Type /Catalog /Pages 2 0 R >>"),
            Ascii($"<< /Type /Pages /Count {pages.Count} /Kids [{string.Join(' ', pages.Select((_, i) => $"{firstPage + i * 2} 0 R"))}] >>"),
            Ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"),
            Ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>"),
            Ascii($"<< /Producer (Orion Monitor) /Title <FEFF{Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(title))}> >>"),
        };
        foreach (var (kind, size) in _glyphs)
        {
            var (w, h, rgb, alpha) = Picture(kind, size);
            string shape = $"/Type /XObject /Subtype /Image /Width {w} /Height {h} /BitsPerComponent 8 ";
            objects.Add(Stream($"{shape}/ColorSpace /DeviceRGB /SMask {objects.Count + 2} 0 R ", rgb));
            objects.Add(Stream($"{shape}/ColorSpace /DeviceGray ", alpha));
        }
        string glyphs = string.Join(' ', _glyphs.Select((_, i) => $"/G{i} {firstGlyph + i * 2} 0 R"));
        string background = $"{Rgb(ReportColors.Page)} rg 0 0 {N(_page.Width)} {N(_page.Height)} re f\n";
        for (int i = 0; i < pages.Count; i++)
        {
            objects.Add(Ascii($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {N(_page.Width)} {N(_page.Height)}] /Resources << /Font << /R 3 0 R /B 4 0 R >> /XObject << {glyphs} >> >> /Contents {firstPage + i * 2 + 1} 0 R >>"));
            objects.Add(Stream("", Ascii(background + pages[i])));
        }

        using var file = new MemoryStream();
        file.Write(Ascii("%PDF-1.4\n"));
        var offsets = new List<long>();
        for (int i = 0; i < objects.Count; i++)
        {
            offsets.Add(file.Position);
            file.Write(Ascii($"{i + 1} 0 obj\n"));
            file.Write(objects[i]);
            file.Write(Ascii("\nendobj\n"));
        }
        long index = file.Position;
        file.Write(Ascii($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n" + string.Concat(offsets.Select(o => $"{o:0000000000} 00000 n \n"))
            + $"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R /Info 5 0 R >>\nstartxref\n{index}\n%%EOF\n"));
        return file.ToArray();
    }

    private static byte[] Ascii(string s) => Encoding.ASCII.GetBytes(s);

    public void Dispose()
    {
        _ruler.Dispose();
        _bitmap.Dispose();
        _regular.Dispose();
        _bold.Dispose();
    }
}
