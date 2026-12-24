using System.Diagnostics;
using System.IO;
using System.Windows.Forms;
using LibreHardwareMonitor.Hardware;

namespace HwMonitor;

// Session reports: the record button, saving, and opening summaries. The recorder is fed by
// CheckMetrics on the poll thread; everything here runs on the UI thread unless noted.
public sealed partial class MainForm
{
    private const double MinAutomaticSec = 60; // automatic sessions shorter than this aren't worth a report

    private const string RecordTipOff = "Record a session: get a report of temperatures, usage and power when you stop.";

    private readonly SessionRecorder _recorder = new();
    private RecordButton _recordBtn = null!;
    private ToolStripMenuItem? _recordItem;
    private bool _sessionAutomatic; // how the current session was started
    private double _lastAutosave;
    private readonly object _autosaveGate = new();

    /// <summary>The header and tray button: starts a session, or ends it and shows the report.</summary>
    private void ToggleSession()
    {
        if (_recorder.Recording) EndSession(show: true);
        else StartSession(automatic: false);
    }

    private void StartSession(bool automatic)
    {
        if (_recorder.Recording) return;
        _sessionAutomatic = automatic;
        _recorder.Start(DateTime.Now);
        ShowRecordingState();
    }

    /// <summary>Called once the sensors are running: rescues a session the last run didn't
    /// finish, then starts one if the user wants every run recorded.</summary>
    private void SessionsAtStartup()
    {
        try { SessionStore.Recover(); } catch (Exception ex) { ErrLog("session-recover", ex); }
        if (Settings.GetSessionAuto()) StartSession(automatic: true);
    }

    /// <summary>Ends the session, saves it, and shows it. With nothing to show (the app is
    /// closing) it only saves.</summary>
    private void EndSession(bool show)
    {
        if (!_recorder.Recording) return;
        SessionReport? report;
        lock (_autosaveGate) report = _recorder.Stop(); // lets an autosave finish; none can follow
        ShowRecordingState();
        if (report is null || (!show && _sessionAutomatic && report.seconds < MinAutomaticSec))
        {
            try { SessionStore.DropUnfinished(); } catch (IOException) { }
            if (show) Notify("Nothing to report", "The session ended before any readings were taken.", ToolTipIcon.Info);
            return;
        }
        SaveSession(report);
        if (Settings.GetSessionPdf() && SaveSessionPdf(report, out string problem) is null && show)
            Notify("The PDF wasn't saved", problem);
        if (!show) return;
        if (Visible) OpenSession(report);
        else Notify("Session report ready", $"{ReportPage.Length(report.seconds)} recorded. Click to open it.", ToolTipIcon.Info, () => OpenSession(report));
    }

    private void ShowRecordingState()
    {
        bool on = _recorder.Recording;
        _recordBtn.SetRecording(on);
        HelpTips.SetTip(_recordBtn, on ? $"Recording since {_recorder.Started:t}. Click to stop and see the report." : RecordTipOff);
        if (_recordItem is not null) _recordItem.Text = on ? "Stop Recording" : "Record Session";
    }

    internal void OpenSession(SessionReport report)
    {
        foreach (var open in Application.OpenForms.OfType<SessionWindow>())
            if (open.Shows(report)) { open.Activate(); return; }
        new SessionWindow(this, report).Show();
    }

    internal void SaveSession(SessionReport report)
    {
        try { SessionStore.Save(report); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ErrLog("session-save", ex); }
        _settingsWindow?.ReloadSessions();
    }

    /// <summary>Saves the PDF to the chosen folder. Returns its path, or null and what went wrong.</summary>
    internal string? SaveSessionPdf(SessionReport report, out string problem)
    {
        problem = "";
        string folder = Settings.GetReportFolder();
        try
        {
            Directory.CreateDirectory(folder);
            string name = ReportPage.TitleOf(report);
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, ' ');
            string path = Path.Combine(folder, $"{name.Trim()} {report.started:yyyy-MM-dd HH.mm.ss}.pdf");
            File.WriteAllBytes(path, ReportPdf.Write(report));
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            ErrLog("session-pdf", ex);
            problem = $"Couldn't save to {folder}. Check that the folder exists and the PDF isn't open.";
            return null;
        }
    }

    /// <summary>Keeps the session in progress on disk. Poll thread.</summary>
    private void AutosaveSession(double now)
    {
        if (now - _lastAutosave < SessionStore.AutosaveSec) return;
        _lastAutosave = now;
        lock (_autosaveGate)
            if (_recorder.Save() is { } text) SessionStore.Autosave(text);
    }

    /// <summary>"Intel Core i7-14700K  ·  NVIDIA GeForce RTX 4080 SUPER", for the report's heading.</summary>
    private static string HardwareLine(IEnumerable<IHardware> hardware) =>
        string.Join("  ·  ", hardware.Where(h => h.HardwareType == HardwareType.Cpu || GpuSelector.IsGpu(h)).Select(h => CleanChipName(h.Name)).Distinct());

    // ---- settings ----

    internal void SetSessionAuto(bool automatic)
    {
        Settings.SetSessionAuto(automatic);
        if (automatic && _computer is not null) StartSession(automatic: true);
        _settingsWindow?.SyncSessions();
    }

    internal void ToggleSessionPdf()
    {
        Settings.SetSessionPdf(!Settings.GetSessionPdf());
        _settingsWindow?.SyncSessions();
    }

    internal void ChooseReportFolder()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Where should session reports be saved?",
            UseDescriptionForTitle = true,
            InitialDirectory = Settings.GetReportFolder(),
        };
        if (dialog.ShowDialog(_settingsWindow) != DialogResult.OK) return;
        Settings.SetReportFolder(dialog.SelectedPath);
        _settingsWindow?.SyncSessions();
    }

    internal void OpenReportFolder()
    {
        string folder = Settings.GetReportFolder();
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) { ErrLog("report-folder", ex); }
    }
}
