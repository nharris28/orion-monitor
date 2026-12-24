using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace HwMonitor;

public sealed partial class MainForm
{

    private SettingsWindow? _settingsWindow;
    private GearButton _gearBtn = null!;
    private HelpButton _helpBtn = null!;

    private bool _checkingUpdates;

    // ---- Global help mode (the header's "?" button) ----
    // Clicking "?" toggles a persistent mode in which every registered card element
    // shows a hover tooltip describing what it measures (glyph, ring, temp bar, graph,
    // core strip). Off by default and not persisted across launches — help mode is a
    // discovery aid, not a layout state. The "?" button's OWN tooltip is always-on
    // (SetTip) so the feature is discoverable before it is ever used; the text swaps
    // between these two variants as the mode flips.
    private const string HelpTipOff = "Click to turn on help mode: hover any element to see what it measures.";
    private const string HelpTipOn = "Help mode is ON — hover any element to see what it measures. Click to turn off.";

    private void ToggleHelpMode()
    {
        HelpTips.Toggle();
        _helpBtn.SetActive(HelpTips.Enabled); // keep the "?" lit while the mode is on
        HelpTips.SetTip(_helpBtn, HelpTips.Enabled ? HelpTipOn : HelpTipOff);
    }

    // ---- Settings-window bridges ----
    // The options moved to the Settings window; the toggles below stay here (they own the
    // real state) and mirror the result back into the window's buttons when it is open.

    internal void ToggleRunAtStartup()
    {
        // Apply returns the real registry state after the write, so the button can never
        // drift out of sync with what Windows actually has configured.
        bool enabled = StartupEntry.Apply(!StartupEntry.IsEnabled());
        _settingsWindow?.SyncStartup(enabled);
    }

    internal void ToggleStartMinimized()
    {
        bool next = !Settings.GetStartMinimized();
        Settings.SetStartMinimized(next);
        _settingsWindow?.SyncTray(next);
    }

    internal void ToggleAlwaysOnTop()
    {
        bool next = !Settings.GetAlwaysOnTop();
        Settings.SetAlwaysOnTop(next);
        TopMost = next;
        if (next) Activate(); // bring the window forward immediately so the effect is visible
        _settingsWindow?.SyncAlwaysOnTop(next);
    }

    internal void SetUpdateSpeed(UpdateSpeed speed)
    {
        Settings.SetUpdateSpeed(speed);
        ApplyPace();
        _settingsWindow?.SyncUpdateSpeed(speed);
    }

    internal void ToggleEgpuButton()
    {
        bool next = !Settings.GetShowEgpuButton();
        Settings.SetShowEgpuButton(next);
        // Re-render every GPU card's title row so the eGPU toggle appears/disappears live.
        foreach (var g in FindCardPanels<GpuSelector>("gpu")) g.RefreshTitleRow();
        _settingsWindow?.SyncEgpuButton(next);
    }

    /// <summary>
    /// "Copy system info" (support button): builds a plain-text block for bug reports —
    /// app version, OS, CPU/board/GPU, RAM usage + populated slots, PawnIO driver presence,
    /// and the tail of the error log. The gather is deliberately one-shot on the UI thread:
    /// it runs only on an explicit click, reads mostly cached values (LHM Name strings, one
    /// registry key, a small file tail), and staying inline avoids marshalling a second copy
    /// of live state across threads. Revisit only if a hardware query here ever feels slow.
    /// </summary>
    internal void CopySystemInfo()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"Orion Monitor v{UpdateChecker.CurrentVersion()} \u2014 system info");
        sb.AppendLine($"Generated: {DateTime.Now:yyyy-MM-dd HH:mm}");
        sb.AppendLine($"OS: {System.Runtime.InteropServices.RuntimeInformation.OSDescription} ({System.Runtime.InteropServices.RuntimeInformation.OSArchitecture})");

        string cpu = "?", board = "?";
        var gpus = new System.Collections.Generic.List<string>();
        try
        {
            var computer = _computer;
            if (computer != null)
                foreach (var hw in computer.Hardware)
                {
                    var n = hw.Name?.Trim();
                    if (string.IsNullOrEmpty(n)) continue;
                    if (hw.HardwareType == LibreHardwareMonitor.Hardware.HardwareType.Cpu) cpu = n;
                    else if (hw.HardwareType == LibreHardwareMonitor.Hardware.HardwareType.Motherboard) board = n;
                    else if (hw.HardwareType is LibreHardwareMonitor.Hardware.HardwareType.GpuNvidia
                                        or LibreHardwareMonitor.Hardware.HardwareType.GpuAmd
                                        or LibreHardwareMonitor.Hardware.HardwareType.GpuIntel) gpus.Add(n);
                }
        }
        catch { /* best-effort: the support copy must never fail the clipboard action */ }

        // CPU fallback for the first moments after launch, before LHM has a handle:
        // the registry string is populated on every Windows install.
        if (cpu == "?")
        {
            try
            {
                using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
                var name = k?.GetValue("ProcessorNameString") as string;
                if (!string.IsNullOrWhiteSpace(name)) cpu = name.Trim();
            }
            catch { }
        }
        sb.AppendLine($"CPU: {cpu}");
        sb.AppendLine($"Board: {board}");
        sb.AppendLine($"GPU: {(gpus.Count > 0 ? string.Join(" | ", System.Linq.Enumerable.Distinct(gpus)) : "?")}");

        if (_hasSnap)
        {
            sb.AppendLine($"RAM: {_lastSnap.RamUsedGb:F1} / {_lastSnap.RamTotalGb:F1} GB in use");
            var dimms = _lastSnap.RamDimms;
            if (dimms is { Length: > 0 })
                sb.AppendLine($"Slots: {string.Join(", ", System.Linq.Enumerable.Select(dimms,
                    d => d.SizeMB == 0 ? $"{d.Name}: vacant" : $"{d.Name}: {d.SizeMB / 1024.0:0.#} GB"))}");
        }
        sb.AppendLine($"PawnIO driver: {(PawnIoCheck.IsPresent() ? "present" : "not installed")}");

        // Tail of the error log only — last 10 lines; the file is capped at 256 KB.
        try
        {
            string log = Path.Combine(Path.GetTempPath(), "orion_err.txt");
            if (File.Exists(log))
            {
                var lines = new System.Collections.Generic.List<string>();
                foreach (var line in File.ReadLines(log))
                {
                    lines.Add(line);
                    if (lines.Count > 10) lines.RemoveAt(0);
                }
                if (lines.Count > 0) sb.AppendLine("Recent errors:\n" + string.Join("\n", lines));
            }
        }
        catch { }

        // The clipboard can be held by another app for a moment; retry briefly before giving up.
        for (int i = 0; i < 5; i++)
        {
            try
            {
                Clipboard.SetText(sb.ToString());
                _settingsWindow?.SetSupportHint("System info copied \u2014 paste it into your bug report.");
                return;
            }
            catch when (i < 4) { System.Threading.Thread.Sleep(60); }
            catch { }
        }
        _settingsWindow?.SetSupportHint("Couldn't reach the clipboard \u2014 try again in a moment.");
    }

    /// <summary>Opens (or re-raises) the Settings window and syncs its controls to current state.</summary>
    private void OpenSettings()
    {
        if (_settingsWindow is null || _settingsWindow.IsDisposed)
        {
            _settingsWindow = new SettingsWindow(this) { Owner = this };
            _settingsWindow.FormClosed += (s, e) => _settingsWindow = null;
        }
        SyncSettingsWindow();
        _settingsWindow.Show();
        _settingsWindow.BringToFront();
        _settingsWindow.Activate();
    }

    /// <summary>Pushes every persisted/in-memory setting value into the open Settings window.</summary>
    private void SyncSettingsWindow()
    {
        var w = _settingsWindow;
        if (w is null || w.IsDisposed) return;
        w.SyncUnitSelection(_tempUnit);
        w.SyncIoWindow(Settings.GetIoWindow());
        w.SyncNetWindow(Settings.GetNetWindow());
        w.SyncUpdateSpeed(Settings.GetUpdateSpeed());
        w.SyncRecordLog(_recordLog);
        w.SyncDragLog(_dragLogEnabled);
        w.SyncStartup(StartupEntry.IsEnabled());
        w.SyncTray(Settings.GetStartMinimized());
        w.SyncAlwaysOnTop(Settings.GetAlwaysOnTop());
        w.SyncEgpuButton(Settings.GetShowEgpuButton());
        w.SyncAlerts();
        w.SyncSessions();
    }

    /// <summary>
    /// "Check for updates": asks GitHub whether the latest release tag is newer than the
    /// running app. When an update is available and the release carries a downloadable
    /// installer, offers to download and run it locally (same MessageBox style as the
    /// PawnIO driver offer). The await resumes on the UI thread (WinForms sync context),
    /// so no Invoke is needed; a guard flag ignores repeated clicks while busy.
    /// </summary>
    internal async void CheckForUpdates()
    {
        if (_checkingUpdates) return;
        _checkingUpdates = true;
        _settingsWindow?.SetUpdateBusy(true);
        try
        {
            _settingsWindow?.SetUpdateHint($"Checking GitHub for updates (running v{UpdateChecker.CurrentVersion()})\u2026");
            var result = await UpdateChecker.CheckAsync();
            _settingsWindow?.SetUpdateHint(result.Message);

            if (result.Available && result.ZipUrl != null)
            {
                var answer = MessageBox.Show(
                    result.Message +
                    (string.IsNullOrWhiteSpace(result.Notes) ? "" : "\n\nWhat's new:\n" + result.Notes) +
                    "\n\nDownload and install it now?\n" +
                    "Orion Monitor will close itself while the installer runs, " +
                    "then reopen from the updated copy.",
                    "Update available",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question);

                if (answer == DialogResult.Yes)
                    await InstallUpdateAsync(result.ZipUrl, result.Sha256Url);
            }
        }
        finally
        {
            _checkingUpdates = false;
            _settingsWindow?.SetUpdateBusy(false);
        }
    }

    // Aborts an in-flight update download (e.g. on app shutdown or a new download attempt).
    private System.Threading.CancellationTokenSource? _updateCts;

    /// <summary>
    /// Downloads the release .zip, verifies it against the release's SHA256 asset when one
    /// is published, then extracts the setup exe and launches it. Progress is shown on the
    /// hint line. Settings are written to disk immediately on every change, so the installer
    /// force-closing this process mid-flow loses nothing.
    /// </summary>
    private async Task InstallUpdateAsync(string zipUrl, string? sha256Url)
    {
        _settingsWindow?.SetUpdateBusy(false); // re-enable in case the window closes mid-flow
        try
        {
            _settingsWindow?.SetUpdateHint("Downloading update\u2026");
            _updateCts?.Cancel();
            _updateCts = new System.Threading.CancellationTokenSource();
            string zip = await UpdateChecker.DownloadZipAsync(
                zipUrl,
                new Progress<int>(p => _settingsWindow?.SetUpdateHint($"Downloading update\u2026 {p}%")),
                _updateCts.Token);

            // Integrity gate: when the release publishes a <zip>.sha256 asset, the download
            // must match it byte-for-byte before anything is extracted or executed. A
            // missing/unreadable digest is treated as failure, never as a pass.
            if (!string.IsNullOrEmpty(sha256Url))
            {
                _settingsWindow?.SetUpdateHint("Verifying download\u2026");
                bool verified;
                try { verified = await UpdateChecker.VerifyDownloadAsync(sha256Url, zip, _updateCts.Token); }
                catch (Exception ex) { ErrLog("update", ex); verified = false; }
                if (!verified)
                {
                    _settingsWindow?.SetUpdateHint("Update blocked: the download did not pass its SHA256 integrity check, so nothing was installed. You can retry, or download manually from the GitHub Releases page.");
                    return; // finally disposes the CTS; nothing extracted, nothing launched
                }
            }

            _settingsWindow?.SetUpdateHint("Extracting installer\u2026");
            await Task.Yield(); // let the hint repaint before the synchronous extract
            string setup = UpdateChecker.ExtractInstaller(zip);
            File.Delete(zip);

            _settingsWindow?.SetUpdateHint("Starting installer \u2014 Orion Monitor will close now.");
            await Task.Delay(400); // brief pause so the message is actually seen
            UpdateChecker.LaunchInstaller(setup);
            _updateCts?.Dispose();
            _updateCts = null;

            // The installer takes it from here (it closes running instances itself).
            Environment.Exit(0);
        }
        catch (OperationCanceledException)
        {
            _settingsWindow?.SetUpdateHint("Update cancelled.");
            _settingsWindow?.SetUpdateBusy(false);
        }
        catch (Exception ex)
        {
            _settingsWindow?.SetUpdateHint($"Update failed: {ex.Message} \u2014 you can still install manually from the GitHub Releases page.");
            _settingsWindow?.SetUpdateBusy(false);
        }
        finally
        {
            _updateCts?.Dispose();
            _updateCts = null;
        }
    }

    internal void ToggleRecordLog()
    {
        _recordLog = !_recordLog;
        _settingsWindow?.SyncRecordLog(_recordLog);
        // A single marker line when enabling so the log has a clear start; disabling
        // writes nothing -- the moment it is off, the app writes no disk at all.
        if (_recordLog) WriteMarker("Record Log enabled");
    }

    internal void ToggleDragLog()
    {
        _dragLogEnabled = !_dragLogEnabled;
        _settingsWindow?.SyncDragLog(_dragLogEnabled);
        // A single marker line when enabling so the log has a clear start; disabling
        // writes nothing -- the moment it is off, the app writes no disk at all.
        if (_dragLogEnabled) DragLog("Drag Log enabled");
    }

    /// <summary>

    // Keeps the Settings window's unit buttons in step with the live unit (no-op when closed).
    private void UpdateUnitSelection()
    {
        _settingsWindow?.SyncUnitSelection(_tempUnit);
        _settingsWindow?.SyncAlerts(); // temperature limits are shown in the chosen unit
    }

    /// <summary>
    /// "Restore Defaults" action: after a confirmation, resets every user customization
    /// (custom card names, temperature unit, activity graph window, record log) back to the
    /// built-in defaults and refreshes the whole UI to match.
    /// </summary>
    internal void RestoreDefaults()
    {
        var res = MessageBox.Show(this,
            "Restore default settings?\n\nThis resets your custom card names, card arrangement (including any cards you removed), temperature unit, both graph lengths, update speed, alerts, session recording, and window and launch options to their defaults. This can't be undone.",
            "Restore Defaults", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
        if (res != DialogResult.Yes) return;

        Settings.ResetToDefaults();
        _cardOrder = Settings.GetCardOrder();
        _tempUnit = TempUnit.C; // before the cards are rebuilt, so they measure in the right unit
        SyncCardsToOrder();    // recreate any cards the user removed
        ResizeForCardCount();  // window height follows the restored row count
        LayoutMonitorPanel(); // snap the cards back into their default slots
        ApplyMoveModeVisuals(); // lock visuals back to the default state

        // Bring the running app in line with the defaults. Rebuilt cards read their own
        // settings, so only state that lives outside the cards is applied here.
        SetHeaderCollapsed(Settings.GetHeaderCollapsed());
        TopMost = Settings.GetAlwaysOnTop();
        ApplyPace();
        _cpuTray?.ReloadMode();
        _gpuTray?.ReloadMode();
        if (_recordLog)
        {
            _recordLog = false;
            WriteMarker("Record Log disabled");
        }
        _dragLogEnabled = false;
        SyncSettingsWindow();

        // Snap card titles back to their hardware names and refresh the GPU/storage dropdowns.
        if (_computer != null) SetFooter();
        foreach (var g in FindCardPanels<GpuSelector>("gpu")) g.RefreshTemps();
        foreach (var g in FindCardPanels<GpuSelector>("gpu")) g.RefreshTitleRow();
        foreach (var d in FindCardPanels<DriveSelector>("storage")) d.RefreshTemps();

        // Re-render the latest snapshot so bars, rings, and temps stay in sync with the unit reset.
        if (_hasSnap) Apply(_lastSnap);
    }

    internal void SetTempUnit(TempUnit u)
    {
        if (_tempUnit == u) { UpdateUnitSelection(); return; }
        _tempUnit = u;
        Settings.SetTempUnit(u.ToString()); // persist the user's choice across launches
        UpdateUnitSelection();
        foreach (CardEntry e in _cards) e.Relayout?.Invoke(); // the reserved reading width depends on the unit
        if (_hasSnap) Apply(_lastSnap);
        foreach (var d in FindCardPanels<DriveSelector>("storage")) d.RefreshTemps();
    }

    // Storage activity-graph window length (seconds). Applied live to the storage chart
    // and persisted; the Settings window mirrors it while open. Network graphs have their
    // own independent window (SetNetWindow).
    internal void SetIoWindow(int seconds)
    {
        foreach (var d in FindCardPanels<DriveSelector>("storage")) d.SetGraphWindow(seconds);
        Settings.SetIoWindow(seconds);
        _settingsWindow?.SyncIoWindow(seconds);
    }

    // Network traffic-graph window length (seconds). Independent of the storage window;
    // Settings.SetNetWindow clamps it to 5-300 s and persists it.
    internal void SetNetWindow(int seconds)
    {
        foreach (var n in FindCardPanels<NetworkCard>("net")) n.SetGraphWindow(seconds);
        Settings.SetNetWindow(seconds);
        _settingsWindow?.SyncNetWindow(seconds);
    }

}
