using System.Drawing;
using System.Globalization;

namespace HwMonitor;

/// <summary>Where a report is drawn: the summary window or a PDF. Positions are in points on a
/// page <see cref="ReportPage.Width"/> wide; text is placed by its baseline.</summary>
internal interface IReportCanvas
{
    float Measure(string text, float size, bool bold = false);
    void Text(string text, float x, float baseline, float size, Color color, bool bold = false);
    void Fill(RectangleF area, Color color, float radius = 0);
    void Line(IReadOnlyList<PointF> points, Color color, float width);
    /// <summary>One of the app's glyphs, filling the area.</summary>
    void Glyph(GlyphKind kind, RectangleF area);
}

/// <summary>A report's colours, on screen and in the PDF: the app's own dark theme, plus graph
/// lines from a set checked for colour-blind readers on it, used in this fixed order.</summary>
internal static class ReportColors
{
    internal static readonly Color Page = Theme.Bg, Panel = Theme.Card, Text = Theme.Hi, Quiet = Theme.Md, Grid = Theme.Line;
    internal static readonly Color[] Lines = { Rgb(0x338CED), Rgb(0xE76624), Rgb(0x00A888), Rgb(0xD28E05) };
    private static Color Rgb(int v) => Color.FromArgb(v >> 16, (v >> 8) & 255, v & 255);
}

/// <summary>A graph on the page, so the window can show values under the pointer.</summary>
internal sealed record ReportGraph(RectangleF Plot, AlertMetric Metric, SessionSeries[] Series, SessionReport Report)
{
    /// <summary>Slot under a page x position.</summary>
    internal int SlotAt(float x) => Math.Clamp((int)((x - Plot.X) / Plot.Width * Slots), 0, Math.Max(0, (int)Math.Ceiling(Slots) - 1));
    internal double Slots => Report.seconds / Report.slotSeconds;
}

/// <summary>
/// The session summary. One definition, drawn by the window and the PDF alike, so they always
/// say the same. It is a list of blocks; a block is never split across PDF pages.
/// </summary>
internal sealed class ReportPage
{
    internal const float Width = 540;
    private const float Gap = 14, GraphH = 118, RowH = 15, LegendH = 10;
    private const int MaxAlerts = 40;

    /// <summary>A piece of the page. A heading keeps with the block after it.</summary>
    internal readonly record struct Block(float Height, Action<IReportCanvas, float> Draw, bool KeepWithNext);

    internal IReadOnlyList<Block> Blocks => _blocks;
    internal float Height => _blocks.Sum(b => b.Height);

    private readonly List<Block> _blocks = new();
    private readonly SessionReport _r;
    private readonly List<(int block, RectangleF plot, AlertMetric metric, SessionSeries[] series)> _graphs = new();

    internal ReportPage(SessionReport report)
    {
        _r = report;
        Header();
        Tiles();
        Readings();
        Alerts();
        Graphs();
    }

    /// <summary>Every graph with its position on an unbroken page.</summary>
    internal IEnumerable<ReportGraph> GraphsOnPage()
    {
        foreach (var (block, plot, metric, series) in _graphs)
        {
            var at = plot;
            at.Offset(0, _blocks.Take(block).Sum(b => b.Height));
            yield return new ReportGraph(at, metric, series, _r);
        }
    }

    // ---- words ----

    internal static string TitleOf(SessionReport r) => r.name.Length > 0 ? r.name : "Session report";

    /// <summary>"1 h 42 min", "5 min", "40 s".</summary>
    internal static string Length(double seconds)
    {
        if (seconds < 60) return $"{seconds:0} s";
        var t = TimeSpan.FromMinutes(Math.Round(seconds / 60));
        return t.TotalHours < 1 ? $"{t.Minutes} min" : $"{(int)t.TotalHours} h {t.Minutes} min";
    }

    /// <summary>A moment in the session: "47:10" or "1:02:05".</summary>
    internal static string At(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Round(seconds));
        return t.TotalHours < 1 ? $"{t.Minutes}:{t.Seconds:00}" : $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}";
    }

    internal static string When(SessionReport r) =>
        r.started.ToString("D", CultureInfo.CurrentCulture) + "  ·  " + r.started.ToString("t", CultureInfo.CurrentCulture) + " – " + r.ended.ToString("t", CultureInfo.CurrentCulture);

    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    // ---- blocks ----

    private void Add(float height, Action<IReportCanvas, float> draw, bool keepWithNext = false) => _blocks.Add(new(height, draw, keepWithNext));

    private void Heading(string text) => Add(30, (c, y) => c.Text(text, 0, y + 20, 12, ReportColors.Text, bold: true), keepWithNext: true);

    private void Header()
    {
        var lines = new List<string> { When(_r) };
        if (_r.hardware.Length > 0) lines.Add(_r.hardware);
        if (_r.recovered) lines.Add("Orion Monitor closed before this session was finished, so up to its last minute is missing.");
        Add(32 + lines.Count * 14 + Gap, (c, y) =>
        {
            c.Text(Fit(c, TitleOf(_r), Width, 20, true), 0, y + 22, 20, ReportColors.Text, bold: true);
            for (int i = 0; i < lines.Count; i++)
                c.Text(Fit(c, lines[i], Width, 9.5f), 0, y + 40 + i * 14, 9.5f, ReportColors.Quiet);
        });
    }

    private void Tiles()
    {
        string Hottest(string metric) => _r.series.Where(s => s.metric == metric).MaxBy(s => s.peak) is { } s ? s.Metric!.Unit.Format(s.peak) : "–";
        var tiles = new (GlyphKind glyph, string label, string value)[]
        {
            (GlyphKind.Clock, "Length", Length(_r.seconds)),
            (GlyphKind.Cpu, "Highest CPU temperature", Hottest("cpu.temp")),
            (GlyphKind.Gpu, "Highest GPU temperature", Hottest("gpu.temp")),
            (GlyphKind.Bolt, "Energy used (estimate)", _r.energyWh <= 0 ? "–" : _r.energyWh < 100 ? $"{_r.energyWh:0} Wh" : $"{_r.energyWh / 1000:0.00} kWh"),
        };
        const float h = 48, gap = 10, pad = 9, glyphH = 21;
        float w = (Width - gap * (tiles.Length - 1)) / tiles.Length;
        Add(h + 6, (c, y) =>
        {
            for (int i = 0; i < tiles.Length; i++)
            {
                float x = i * (w + gap);
                c.Fill(new RectangleF(x, y, w, h), ReportColors.Panel, 6);
                c.Text(tiles[i].label, x + pad, y + 16, 8, ReportColors.Quiet);
                c.Text(tiles[i].value, x + pad, y + 37, 16, ReportColors.Text, bold: true);
                var box = Glyph.BoxOf(tiles[i].glyph);
                float glyphW = glyphH * box.w / box.h;
                c.Glyph(tiles[i].glyph, new RectangleF(x + w - pad - glyphW, y + h - pad - glyphH + 1, glyphW, glyphH));
            }
        });
    }

    // Right edges of the table's number columns.
    private static readonly float[] Columns = { 262, 334, 400, Width };

    private static void Row(IReportCanvas c, float y, string label, string[] cells, float size, Color color)
    {
        c.Text(label, 0, y + 11, size, color);
        for (int i = 0; i < cells.Length; i++)
            c.Text(cells[i], Columns[i] - c.Measure(cells[i], size), y + 11, size, color);
    }

    private void Readings()
    {
        Heading("Readings");
        Add(RowH, (c, y) => Row(c, y, "", new[] { "Average", "Peak", "Peak at", "Time at your alert limit" }, 8, ReportColors.Quiet), keepWithNext: true);
        foreach (var device in _r.series.GroupBy(s => (s.Metric!.Card, s.key)))
        {
            string name = device.First().device;
            string title = name == device.Key.Card || device.Key.Card == "Power" ? device.Key.Card : $"{device.Key.Card}  ·  {name}";
            const float titleH = 21;
            Add(titleH + device.Count() * RowH, (c, y) =>
            {
                c.Line(new[] { new PointF(0, y + 4), new PointF(Width, y + 4) }, ReportColors.Grid, 0.6f);
                c.Text(Fit(c, title, Width, 9, true), 0, y + 17, 9, ReportColors.Text, bold: true);
                y += titleH;
                foreach (var s in device)
                {
                    var m = s.Metric!;
                    // Only temperatures: time at a usage or speed limit says little on its own.
                    string limit = m.Unit != AlertUnit.Temperature ? ""
                        : s.pastLimit > 0 ? $"{Length(s.pastLimit)} at {m.Unit.Format(s.limit)} or higher" : $"never reached {m.Unit.Format(s.limit)}";
                    Row(c, y, Capital(m.Name), new[] { m.Unit.Format(s.average), m.Unit.Format(s.peak), At(s.peakAt), limit }, 9, ReportColors.Text);
                    y += RowH;
                }
            });
        }
    }

    private void Alerts()
    {
        Heading("Alerts");
        if (_r.alerts.Count == 0) Line("", "None during this session.");
        foreach (var a in _r.alerts.Take(MaxAlerts)) Line(At(a.at), a.text);
        if (_r.alerts.Count > MaxAlerts) Line("", $"and {_r.alerts.Count - MaxAlerts} more");

        void Line(string at, string text) => Add(RowH, (c, y) =>
        {
            float x = at.Length > 0 ? 48 : 0;
            c.Text(at, 0, y + 11, 9, ReportColors.Quiet);
            c.Text(Fit(c, text, Width - x, 9), x, y + 11, 9, ReportColors.Text);
        });
    }

    private void Graphs()
    {
        // One graph per reading; more devices than there are distinct colours go on another one.
        var charts = _r.series.GroupBy(s => s.metric)
            .OrderBy(g => Array.FindIndex(AlertMetric.All, m => m.Id == g.Key))
            .SelectMany(g => g.Chunk(ReportColors.Lines.Length)).ToList();
        if (charts.Count == 0) return;
        Heading("Over time");
        const float gap = 16, w = (Width - gap) / 2;
        foreach (var pair in charts.Chunk(2))
        {
            int legend = pair.Max(s => s.Length) is > 1 and var n ? n : 0; // one line per device, so names fit
            float top = 22 + legend * LegendH;
            for (int i = 0; i < pair.Length; i++)
                _graphs.Add((_blocks.Count, new RectangleF(i * (w + gap) + 34, top, w - 34, GraphH - 48), pair[i][0].Metric!, pair[i]));
            Add(top + GraphH - 48 + 22, (c, y) =>
            {
                for (int i = 0; i < pair.Length; i++) Graph(c, i * (w + gap), y, w, top, pair[i]);
            });
        }
    }

    private void Graph(IReportCanvas c, float x, float y, float w, float top, SessionSeries[] series)
    {
        var m = series[0].Metric!;
        c.Text(m.FullName, x, y + 12, 9, ReportColors.Text, bold: true);
        if (series.Length > 1)
        {
            for (int i = 0; i < series.Length; i++)
            {
                float line = y + 23 + i * LegendH;
                c.Fill(new RectangleF(x, line - 4, 8, 3), ReportColors.Lines[i], 1.5f);
                c.Text(Fit(c, series[i].device, w - 11, 7.5f), x + 11, line, 7.5f, ReportColors.Quiet);
            }
        }
        var plot = new RectangleF(x + 34, y + top, w - 34, GraphH - 48);
        var (low, high) = Scale(m, series);
        foreach (double v in new[] { low, (low + high) / 2, high })
        {
            float gy = Y(v);
            c.Line(new[] { new PointF(plot.Left, gy), new PointF(plot.Right, gy) }, ReportColors.Grid, 0.6f);
            string label = m.Unit == AlertUnit.Rate ? RateFmt.Axis(v * 1e6) : m.Unit.Format(v);
            c.Text(label, plot.Left - 4 - c.Measure(label, 7), gy + 2.5f, 7, ReportColors.Quiet);
        }
        string end = At(_r.seconds);
        c.Text("0:00", plot.Left, plot.Bottom + 11, 7, ReportColors.Quiet);
        c.Text(end, plot.Right - c.Measure(end, 7), plot.Bottom + 11, 7, ReportColors.Quiet);

        double slots = Math.Max(1, _r.seconds / _r.slotSeconds);
        for (int i = 0; i < series.Length; i++)
        {
            var run = new List<PointF>();
            void Flush()
            {
                if (run.Count == 1) run.Add(new PointF(Math.Min(plot.Right, run[0].X + 1.5f), run[0].Y)); // a lone reading still shows
                if (run.Count > 1) c.Line(run, ReportColors.Lines[i], 1.3f);
                run = new();
            }
            for (int p = 0; p < series[i].points.Count; p++)
            {
                float v = series[i].points[p];
                if (float.IsNaN(v)) Flush(); // no reading: leave a gap, don't join across it
                else run.Add(new PointF(Math.Min(plot.Right, plot.Left + (float)((p + 0.5) / slots * plot.Width)), Y(v)));
            }
            Flush();
        }

        float Y(double v) => plot.Bottom - (float)((Math.Clamp(v, low, high) - low) / (high - low) * plot.Height);
    }

    /// <summary>The graph's value range: 0-100 for percentages; from 0 for power and speed; for
    /// temperatures only the part in use, since 0° means nothing there.</summary>
    internal static (double low, double high) Scale(AlertMetric m, SessionSeries[] series)
    {
        if (m.Unit == AlertUnit.Percent) return (0, 100);
        var values = series.SelectMany(s => s.points).Where(v => !float.IsNaN(v)).ToList();
        double max = values.Count > 0 ? values.Max() : 1, min = values.Count > 0 ? values.Min() : 0;
        if (m.Unit == AlertUnit.Temperature)
        {
            double low = Math.Floor((min - 1) / 10) * 10;
            return (low, Math.Max(low + 20, Math.Ceiling((max + 1) / 20) * 20 + (low % 20 == 0 ? 0 : 10)));
        }
        return (0, max > 0 ? IoGraph.NiceStepCeil(max / 4) * 4 : 1);
    }

    /// <summary>Shortens text with "…" to fit a width.</summary>
    private static string Fit(IReportCanvas c, string text, float width, float size, bool bold = false)
    {
        if (c.Measure(text, size, bold) <= width) return text;
        int n = text.Length;
        while (n > 1 && c.Measure(text[..n].TrimEnd() + "…", size, bold) > width) n--;
        return text[..n].TrimEnd() + "…";
    }
}
