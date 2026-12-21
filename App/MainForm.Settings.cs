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
        w.SyncRecordLog(_recordLog);
        w.SyncDragLog(_dragLogEnabled);
        w.SyncStartup(StartupEntry.IsEnabled());
        w.SyncTray(Settings.GetStartMinimized());
        w.SyncAlwaysOnTop(Settings.GetAlwaysOnTop());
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
                    result.Message + "\n\n" +
                    "Download and install it now?\n" +
                    "Orion Monitor will close itself while the installer runs, " +
                    "then reopen from the updated copy.",
                    "Update available",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question);

                if (answer == DialogResult.Yes)
                    await InstallUpdateAsync(result.ZipUrl);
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
    /// Downloads the release .zip, extracts the setup exe, and launches it. Progress is
    /// shown on the hint line. Settings are written to disk immediately on every change,
    /// so the installer force-closing this process mid-flow loses nothing.
    /// </summary>
    private async Task InstallUpdateAsync(string zipUrl)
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
    private void UpdateUnitSelection() => _settingsWindow?.SyncUnitSelection(_tempUnit);

    /// <summary>
    /// "Restore Defaults" action: after a confirmation, resets every user customization
    /// (custom card names, temperature unit, activity graph window, record log) back to the
    /// built-in defaults and refreshes the whole UI to match.
    /// </summary>
    internal void RestoreDefaults()
    {
        var res = MessageBox.Show(this,
            "Restore default settings?\n\nThis resets your custom card names, card arrangement (including any cards you removed), temperature unit, both graph windows, and launch options to their defaults. This can't be undone.",
            "Restore Defaults", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
        if (res != DialogResult.Yes) return;

        Settings.ResetToDefaults();
        _cardOrder = Settings.GetCardOrder();
        SyncCardsToOrder();    // recreate any cards the user removed
        ResizeForCardCount();  // window height follows the restored row count
        LayoutMonitorPanel(); // snap the cards back into their default slots
        ApplyMoveModeVisuals(); // lock visuals back to the default state

        // Reflect the defaults in the in-memory UI state so the app matches immediately.
        _tempUnit = TempUnit.C;
        UpdateUnitSelection();
        SetIoWindow(300);
        SetNetWindow(300);
        if (_recordLog)
        {
            _recordLog = false;
            WriteMarker("Record Log disabled");
        }
        if (_dragLogEnabled)
        {
            _dragLogEnabled = false;
        }
        // Launch options: ResetToDefaults removes the registry Run entry and clears the
        // start-minimized flag, so the window's toggles simply reflect "off".
        _settingsWindow?.SyncRecordLog(false);
        _settingsWindow?.SyncDragLog(false);
        _settingsWindow?.SyncStartup(false);
        _settingsWindow?.SyncTray(false);

        // Snap card titles back to their hardware names and refresh the GPU/storage dropdowns.
        SetFooter();
        foreach (var g in FindCardPanels<GpuSelector>("gpu")) g.RefreshTemps();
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
