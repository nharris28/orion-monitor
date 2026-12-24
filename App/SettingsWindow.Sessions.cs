using System.Globalization;
using System.Windows.Forms;

namespace HwMonitor;

// The Sessions page: how sessions are recorded, where PDFs go, and the latest reports.
internal sealed partial class SettingsWindow
{
    private const int RecentSessions = 6;

    private SegButton _recordManual = null!, _recordAuto = null!;
    private ToggleSwitch _sessionPdf = null!;
    private OptionLabel _reportFolder = null!;
    private OptionCard _recent = null!;

    private OptionCard[] BuildSessions()
    {
        var recording = new OptionCard { Title = "Recording" };
        recording.AddRow(MakeHint("The record button in the top bar is red while a session is being recorded."));
        _recordManual = new SegButton("When I press record", () => _owner.SetSessionAuto(false)) { Surface = Theme.Card };
        _recordAuto = new SegButton("Whenever Orion is running", () => _owner.SetSessionAuto(true)) { Surface = Theme.Card };
        recording.AddRow(_recordManual, _recordAuto);

        var reports = new OptionCard { Title = "PDF Reports" };
        _sessionPdf = new ToggleSwitch("Save a PDF of every session", _owner.ToggleSessionPdf) { Surface = Theme.Card };
        reports.AddRow(MakeHint("Save a PDF automatically when a session ends."), _sessionPdf);
        reports.AddDividerRow();
        _reportFolder = MakeHint("");
        reports.AddRow(_reportFolder,
            new SegButton("Change", _owner.ChooseReportFolder) { Surface = Theme.Card },
            new SegButton("Open", _owner.OpenReportFolder) { Surface = Theme.Card });

        _recent = new OptionCard { Title = "Recent Sessions" };
        FillRecent();
        return new[] { recording, reports, _recent };
    }

    private void FillRecent()
    {
        var sessions = SessionStore.Recent(RecentSessions);
        _recent.ClearRows();
        if (sessions.Count == 0) _recent.AddRow(MakeHint("None yet. Press the record button to make one."));
        foreach (var report in sessions)
        {
            string when = $"{report.started.ToString("g", CultureInfo.CurrentCulture)}  ·  {ReportPage.Length(report.seconds)}";
            _recent.AddRow(MakeHint(report.name.Length > 0 ? $"{report.name}\n{when}" : when),
                new SegButton("View", () => _owner.OpenSession(report)) { Surface = Theme.Card });
        }
    }

    internal void ReloadSessions()
    {
        if (IsDisposed) return;
        FillRecent();
        UiLayout.LayoutSettingsStack(_contentHost, _content[_selected]);
    }

    internal void SyncSessions()
    {
        if (IsDisposed) return;
        bool auto = Settings.GetSessionAuto();
        _recordManual.SetSelected(!auto);
        _recordAuto.SetSelected(auto);
        _sessionPdf.SetOn(Settings.GetSessionPdf());
        _reportFolder.Text = "Save PDFs in\n" + Settings.GetReportFolder();
        UiLayout.LayoutSettingsStack(_contentHost, _content[_selected]);
    }
}
