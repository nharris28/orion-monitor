using System.Drawing;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>The summary shown when a session ends, or when an earlier one is opened from
/// Settings: the report page, with rename and PDF buttons under it.</summary>
internal sealed class SessionWindow : Form
{
    private const int BarH = 60, OpenW = 820, OpenH = 760; // at 100% scaling

    private readonly MainForm _owner;
    private readonly SessionReport _report;
    private readonly Panel _scroll = new() { BackColor = Theme.Bg, AutoScroll = true };
    private readonly SegButton _rename, _pdf, _folder;
    private readonly OptionLabel _status = new("") { BackColor = Theme.Bg };
    private ReportView _view = null!;

    internal SessionWindow(MainForm owner, SessionReport report)
    {
        _owner = owner;
        _report = report;
        BackColor = Theme.Bg;
        ForeColor = Theme.Hi;
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimumSize = new Size(560, 420);
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;
        try { Icon = owner.Icon; } catch { }

        _rename = new SegButton("Rename", Rename);
        _pdf = new SegButton("Save as PDF", SavePdf);
        _folder = new SegButton("Open Folder", () => _owner.OpenReportFolder());
        _scroll.HandleCreated += (s, e) => DarkTitleBar.DarkScrollBars(_scroll);
        Controls.AddRange(new Control[] { _scroll, _rename, _pdf, _folder, _status });
        ShowReport();
    }

    /// <summary>True when this window already shows the given session.</summary>
    internal bool Shows(SessionReport report) => report.started == _report.started;

    private void ShowReport()
    {
        Text = ReportPage.TitleOf(_report);
        var old = _view;
        _view = new ReportView(_report);
        _scroll.Controls.Add(_view);
        old?.Dispose();
        LayoutAll();
    }

    private void Rename()
    {
        if (_owner.RenamePrompt(_rename, _report.name, above: true, allowEmpty: true) is not string name) return;
        _report.name = name;
        ShowReport();
        _owner.SaveSession(_report);
    }

    private void SavePdf()
    {
        string? path = _owner.SaveSessionPdf(_report, out string problem);
        _status.Text = path is not null ? "Saved " + System.IO.Path.GetFileName(path) : problem;
    }

    private void LayoutAll()
    {
        if (_view is null) return;
        float s = UiLayout.SettingsScale(this), ts = OptionsFonts.TextScale(s);
        int L(float v) => CardScale.L(v, s);
        int w = ClientSize.Width, bar = L(BarH), h = ClientSize.Height - bar;
        if (w <= 0 || h <= 0) return;

        _scroll.Bounds = new Rectangle(0, 0, w, h);
        int full = w;
        if (_view.HeightFor(full) > h) full -= SystemInformation.GetVerticalScrollBarWidthForDpi(DeviceDpi);
        _view.Bounds = new Rectangle(0, _scroll.AutoScrollPosition.Y, full, _view.HeightFor(full));

        int pad = L(UiLayout.Margin), gap = L(UiLayout.OptInlineGap), bh = L(36), y = h + (bar - bh) / 2, x = w - pad;
        foreach (var button in new[] { _pdf, _folder, _rename })
        {
            button.TextScale = ts;
            int bw = button.NaturalWidth(ts);
            x -= bw;
            button.Bounds = new Rectangle(x, y, bw, bh);
            x -= gap;
        }
        _status.TextFont = OptionsFonts.Get(ts).Hint;
        _status.Bounds = new Rectangle(pad, y, Math.Max(1, x - pad), bh);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        DarkTitleBar.Apply(this);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        float scale = UiLayout.SettingsScale(this);
        ClientSize = new Size((int)(OpenW * scale), (int)(OpenH * scale));
        var area = Screen.FromHandle(Handle).WorkingArea;
        Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
        CenterToScreen();
        LayoutAll();
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); LayoutAll(); }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape) Close();
    }
}
