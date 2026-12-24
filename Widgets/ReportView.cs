using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>Shows a report page on screen, scaled to the window's width, with the values under
/// the pointer on its graphs.</summary>
internal sealed class ReportView : Control
{
    private const float MarginPt = 24;

    private readonly ReportPage _page;
    private readonly ReportGraph[] _graphs;
    private ReportGraph? _hover;
    private int _slot;

    internal ReportView(SessionReport report)
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = ReportColors.Page;
        _page = new ReportPage(report);
        _graphs = _page.GraphsOnPage().ToArray();
        AccessibleName = "Session summary";
    }

    private static float ScaleFor(int width) => width / (ReportPage.Width + 2 * MarginPt);

    /// <summary>The height that shows the whole page at this width.</summary>
    internal int HeightFor(int width) => (int)Math.Ceiling((_page.Height + 2 * MarginPt) * ScaleFor(width));

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        float s = ScaleFor(Width);
        var p = new PointF(e.X / s - MarginPt, e.Y / s - MarginPt);
        var over = Array.Find(_graphs, g => g.Plot.Contains(p));
        int slot = over?.SlotAt(p.X) ?? 0;
        if (over == _hover && slot == _slot) return;
        (_hover, _slot) = (over, slot);
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover is null) return;
        _hover = null;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        float s = ScaleFor(Width);
        g.ScaleTransform(s, s);
        g.TranslateTransform(MarginPt, MarginPt);
        var canvas = new ScreenCanvas(g);
        var clip = g.ClipBounds;
        float y = 0;
        foreach (var block in _page.Blocks)
        {
            if (y < clip.Bottom && y + block.Height > clip.Top) block.Draw(canvas, y);
            y += block.Height;
        }
        if (_hover is not null) DrawHover(canvas, _hover, _slot);
    }

    private static void DrawHover(ScreenCanvas c, ReportGraph graph, int slot)
    {
        var plot = graph.Plot;
        float x = Math.Min(plot.Right, plot.Left + (float)((slot + 0.5) / Math.Max(1, graph.Slots) * plot.Width));
        c.Line(new[] { new PointF(x, plot.Top), new PointF(x, plot.Bottom) }, ReportColors.Quiet, 0.7f);

        var lines = new List<(string text, Color? mark)> { (ReportPage.At(slot * graph.Report.slotSeconds), null) };
        for (int i = 0; i < graph.Series.Length; i++)
        {
            var points = graph.Series[i].points;
            float v = slot < points.Count ? points[slot] : float.NaN;
            string value = float.IsNaN(v) ? "–" : graph.Metric.Unit.Format(v);
            lines.Add((graph.Series.Length > 1 ? $"{value}   {graph.Series[i].device}" : value, ReportColors.Lines[i]));
        }
        float w = lines.Max(l => c.Measure(l.text, 8)) + 26, h = lines.Count * 12 + 8;
        float left = x + 8 + w > ReportPage.Width ? x - 8 - w : x + 8;
        c.Fill(new RectangleF(left - 0.6f, plot.Top - 0.6f, w + 1.2f, h + 1.2f), Theme.Divider, 5);
        c.Fill(new RectangleF(left, plot.Top, w, h), Theme.Surface, 4.5f);
        for (int i = 0; i < lines.Count; i++)
        {
            float baseline = plot.Top + 13 + i * 12;
            if (lines[i].mark is Color mark) c.Fill(new RectangleF(left + 7, baseline - 4.5f, 8, 3), mark, 1.5f);
            c.Text(lines[i].text, left + (lines[i].mark is null ? 7 : 19), baseline, 8, lines[i].mark is null ? ReportColors.Quiet : ReportColors.Text);
        }
    }

    private sealed class ScreenCanvas : IReportCanvas
    {
        private static readonly StringFormat Format = new(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces };
        private static readonly Dictionary<(float, bool), Font> Fonts = new(); // a handful of fixed sizes

        private readonly Graphics _g;
        internal ScreenCanvas(Graphics g) => _g = g;

        private static Font FontOf(float size, bool bold)
        {
            if (!Fonts.TryGetValue((size, bold), out var f))
                Fonts[(size, bold)] = f = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.World);
            return f;
        }

        public float Measure(string text, float size, bool bold = false) => _g.MeasureString(text, FontOf(size, bold), PointF.Empty, Format).Width;

        public void Text(string text, float x, float baseline, float size, Color color, bool bold = false)
        {
            var f = FontOf(size, bold);
            float ascent = size * f.FontFamily.GetCellAscent(f.Style) / f.FontFamily.GetEmHeight(f.Style);
            _g.DrawString(text, f, Gfx.Brush(color), new PointF(x, baseline - ascent), Format);
        }

        public void Fill(RectangleF a, Color color, float radius = 0)
        {
            if (radius <= 0) { _g.FillRectangle(Gfx.Brush(color), a); return; }
            float d = Math.Min(radius * 2, Math.Min(a.Width, a.Height));
            using var path = new GraphicsPath();
            path.AddArc(a.Left, a.Top, d, d, 180, 90);
            path.AddArc(a.Right - d, a.Top, d, d, 270, 90);
            path.AddArc(a.Right - d, a.Bottom - d, d, d, 0, 90);
            path.AddArc(a.Left, a.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            _g.FillPath(Gfx.Brush(color), path);
        }

        public void Glyph(GlyphKind kind, RectangleF area)
        {
            // Drawn at the exact size and position in screen pixels, so it stays sharp.
            var corners = new[] { area.Location, new PointF(area.Right, area.Bottom) };
            _g.TransformPoints(CoordinateSpace.Device, CoordinateSpace.World, corners);
            int w = Math.Max(4, (int)Math.Round(corners[1].X - corners[0].X)), h = Math.Max(4, (int)Math.Round(corners[1].Y - corners[0].Y));
            var state = _g.Save();
            _g.ResetTransform();
            using (var picture = HwMonitor.Glyph.Picture(kind, w, h))
                _g.DrawImageUnscaled(picture, (int)Math.Round(corners[0].X), (int)Math.Round(corners[0].Y));
            _g.Restore(state);
        }

        public void Line(IReadOnlyList<PointF> points, Color color, float width) =>
            _g.DrawLines(Gfx.RoundPen(color, width), points as PointF[] ?? points.ToArray());
    }
}
