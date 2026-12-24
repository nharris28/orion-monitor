using System.Windows.Forms;
using LibreHardwareMonitor.Hardware;

namespace HwMonitor;

// Alerts: evaluates the saved rules on every poll and raises Windows notifications.
public sealed partial class MainForm
{
    private const int NotifyMs = 10000;

    private readonly AlertEngine _alertEngine = new();
    private readonly NetworkSampler _alertNetwork = new(); // its own, so alerts work without a Network card

    /// <summary>Takes the readings that alerts and the session recorder need, once for both,
    /// and returns the alert lines to notify about. Poll thread only. Reads the sensors
    /// directly, so it doesn't matter which cards are on screen. A reading that fails is
    /// logged and skipped.</summary>
    private List<string> CheckMetrics(Computer computer, Snapshot snap)
    {
        var due = new List<string>();
        bool recording = _recorder.Recording;
        var wanted = new List<(AlertMetric metric, AlertRule rule)>();
        foreach (var metric in AlertMetric.All)
        {
            var rule = Settings.GetAlert(metric);
            if (!rule.on) _alertEngine.Forget(metric);
            if (rule.on || (recording && metric.InReport)) wanted.Add((metric, rule));
        }
        if (wanted.Count == 0) return due;

        if (wanted.Any(w => w.metric.NeedsNetwork)) _alertNetwork.Sample();
        var sources = new AlertSources(computer.Hardware, snap, _alertNetwork);
        double now = Environment.TickCount64 / 1000.0;
        var record = new List<(AlertMetric, AlertReading, double)>();
        foreach (var (metric, rule) in wanted)
        {
            try
            {
                foreach (var reading in metric.Read(sources))
                {
                    if (rule.on && _alertEngine.Observe(metric, rule, reading.Key, reading.Value, now))
                        due.Add(metric.Describe(reading, rule));
                    if (metric.InReport) record.Add((metric, reading, rule.limit));
                }
            }
            catch (Exception ex) { ErrLog("metric-" + metric.Id, ex); }
        }
        if (recording)
        {
            _recorder.Add(record, now, DateTime.Now, HardwareLine(computer.Hardware));
            foreach (string line in due) _recorder.AddAlert(line);
            try { AutosaveSession(now); } catch (Exception ex) { ErrLog("session-autosave", ex); }
        }
        return due;
    }

    private Action? _onNotifyClick; // what clicking the latest notification does

    /// <summary>Shows a Windows notification. It comes from the app's own tray icon, which is
    /// always present, so it works minimised and with the CPU/GPU tray icons removed.
    /// Clicking it opens Orion Monitor unless something else is given.</summary>
    private void Notify(string title, string text, ToolTipIcon icon = ToolTipIcon.Warning, Action? onClick = null)
    {
        _onNotifyClick = onClick ?? ShowFromTray;
        _trayIcon?.ShowBalloonTip(NotifyMs, title, text, icon);
    }

    internal void SendTestNotification() => Notify("Orion Monitor alert", "Test: notifications are working.");
}
