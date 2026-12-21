using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using LibreHardwareMonitor.Hardware;

namespace HwMonitor;

public sealed partial class MainForm
{

    // Diagnostics log (OFF by default): when enabled, a compact line is appended per
    // tick to a small, size-rotated file. When off the app writes nothing to disk.
    private bool _recordLog;

    // Drag log (OFF by default, session-only): when enabled, card drag/move events are
    // appended to a small diagnostic file. Off = zero writes, no mouse tracking at all.
    private bool _dragLogEnabled;

    // Exception trace (always on, tiny): every swallowed exception on the data path
    // (gather/apply) is appended to %TEMP%\orion_err.txt. The polling loop deliberately
    // swallows exceptions so one bad sensor can never kill the app -- but total silence
    // made "no cards load" undiagnosable in the field. Capped at 256 KB (rotated once)
    // so a persistently failing path can never grow the file without bound.
    private static readonly object _errLogLock = new();
    private static void ErrLog(string context, Exception? ex)
    {
        try
        {
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "orion_err.txt");
            lock (_errLogLock)
            {
                try
                {
                    if (System.IO.File.Exists(path) && new System.IO.FileInfo(path).Length > 256 * 1024)
                        System.IO.File.Move(path, path + ".old", true);
                }
                catch { }
                // Log the full exception (type, message, stack) -- a message-only line made
                // "no cards load" undiagnosable in the field: the stack is what localizes the
                // throwing frame. The 256 KB rotation cap bounds the extra volume.
                System.IO.File.AppendAllText(path,
                    DateTime.Now.ToString("HH:mm:ss") + "  " + context
                    + (ex is null ? "" : "  " + ex.ToString()) + "\n");
            }
        }
        catch { } // logging must never affect the app
    }

    private readonly string _logPath = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Orion Monitor", "orion.log");

    /// "Export Sensor Report": one click writes a plain-text file listing every sensor the
    /// running (elevated) app currently sees, so a non-technical user can share it with us and
    /// we can pinpoint the exact sensor names on their machine. It reuses the app's own live
    /// Computer instance (already admin) rather than opening a fresh non-elevated one, so the
    /// reading is reliable. Reads the current cached values (the tick refreshes them every
    /// second) instead of forcing a blocking native/WMI update on the UI thread.
    /// </summary>
    internal void ExportSensorReport()
    {
        var computer = _computer;
        if (computer is null)
        {
            MessageBox.Show(this,
                "The sensor engine is not running yet. Please try again in a few seconds.",
                "Export Sensor Report", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var sb = new System.Text.StringBuilder();
        sb.AppendLine("Orion Monitor - sensor report");
        sb.AppendLine($"Generated: {DateTime.Now:o}");
        sb.AppendLine();

        try
        {
            foreach (var hw in computer.Hardware)
            {
                sb.AppendLine($"=== {hw.HardwareType} | {hw.Name}");
                foreach (var s in hw.Sensors.OrderBy(x => x.SensorType).ThenBy(x => x.Name))
                {
                    string val;
                    try { val = s.Value?.ToString() ?? "n/a"; }
                    catch (Exception ex) { val = $"<error: {ex.Message}>"; }
                    sb.AppendLine($"    {s.SensorType,-13} {s.Name,-45} {val}");
                }
                sb.AppendLine();
            }
        }
        catch (Exception ex)
        {
            sb.AppendLine("FATAL: " + ex);
        }

        // PawnIO driver status: without it, every hardware-level reading (CPU /
        // memory temps, including the Super I/O fallback below) is unavailable.
        sb.AppendLine("PawnIO sensor driver: " + (PawnIoCheck.IsPresent() ? "present" : "MISSING — install it to enable CPU/memory temperatures"));
        sb.AppendLine();

        // Super I/O CPU-temperature fallback diagnostic. On some AMD boards (e.g. X570)
        // the CPU package temperature is exposed only via the Super I/O chip, and the
        // library's one-shot detection can miss it. This step-by-step trace shows exactly
        // where that read succeeds or fails (and which monitoring tools are running), so
        // a blank CPU card can be diagnosed without guessing.
        try
        {
            sb.Append(SuperIoCpuTemp.DiagnosticReport());
            sb.AppendLine();
        }
        catch
        {
            sb.AppendLine("(Super I/O diagnostic unavailable)");
            sb.AppendLine();
        }

        // Network adapter snapshot: which adapter the app considers active, its link speed,
        // connectivity state, and per-adapter byte counters. OS-level, so it works on any
        // system without extra drivers — useful when diagnosing a missing/glowing glyph.
        try
        {
            sb.Append(NetworkCard.DescribeNetwork());
            sb.AppendLine();
        }
        catch
        {
            sb.AppendLine("(Network diagnostic unavailable)");
            sb.AppendLine();
        }

        // Prefer the Desktop (easiest for a non-technical user to find and share); fall back
        // to %TEMP% if the Desktop path is unavailable.
        string target = string.Empty;
        try
        {
            string desktop = System.Environment.GetFolderPath(System.Environment.SpecialFolder.DesktopDirectory);
            if (!string.IsNullOrEmpty(desktop))
                target = System.IO.Path.Combine(desktop, "Orion_Sensor_Report.txt");
        }
        catch { }
        if (string.IsNullOrEmpty(target))
            target = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Orion_Sensor_Report.txt");

        try
        {
            System.IO.File.WriteAllText(target, sb.ToString());
            MessageBox.Show(this,
                "Sensor report saved to:\n\n" + target + "\n\nYou can attach or email this file.",
                "Export Sensor Report", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this,
                "Could not save the sensor report.\n\n" + ex.Message,
                "Export Sensor Report", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void WriteSensorLine(Snapshot s)
    {
        try
        {
            var dir = System.IO.Path.GetDirectoryName(_logPath);
            if (!string.IsNullOrEmpty(dir) && !System.IO.Directory.Exists(dir))
                System.IO.Directory.CreateDirectory(dir);
            RotateIfBig(_logPath, 512 * 1024);
            string line = $"{DateTime.Now:HH:mm:ss} cpu={s.CpuTemp:0.0} ram={s.RamTempMax:0.0} " +
                          $"cpuW={s.CpuPower:0.0} cpuV={s.CpuVolt:0.00} " +
                          $"cpu%={(int)Math.Round(s.CpuLoad)} ram%={(int)Math.Round(s.RamLoad)}\n";
            System.IO.File.AppendAllText(_logPath, line);
        }
        catch { /* logging must never affect the app */ }
    }

    private void WriteMarker(string msg)
    {
        try
        {
            var dir = System.IO.Path.GetDirectoryName(_logPath);
            if (!string.IsNullOrEmpty(dir) && !System.IO.Directory.Exists(dir))
                System.IO.Directory.CreateDirectory(dir);
            RotateIfBig(_logPath, 512 * 1024);
            System.IO.File.AppendAllText(_logPath, $"{DateTime.Now:HH:mm:ss} {msg}\n");
        }
        catch { }
    }

    private static void RotateIfBig(string path, long cap)
    {
        try
        {
            var fi = new FileInfo(path);
            if (!fi.Exists || fi.Length <= cap) return;
            string bak = path + ".1";
            if (File.Exists(bak)) File.Delete(bak);
            File.Move(path, bak);
        }
        catch { }
    }

}
