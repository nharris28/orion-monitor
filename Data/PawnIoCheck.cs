using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.Win32;

namespace HwMonitor;

/// <summary>
/// Runtime guard for the PawnIO sensor driver.
///
/// PawnIO is the kernel driver the sensor library uses for CPU / memory
/// temperature readings (MSR + Super I/O access). Without it, every reading
/// that requires touching hardware directly shows as unavailable -- even our
/// Nuvoton Super I/O fallback, which routes through the library's own
/// PawnIO-backed I/O helper.
///
/// The 1.4.1 installer already offers to install PawnIO, but a user may run an
/// older build, a portable copy, or skip the installer step. This check runs at
/// startup: if the driver is missing, the app offers to install it right away
/// (the app runs elevated, so no second UAC prompt is needed). Once PawnIO is
/// present the check is a cheap registry lookup and never interrupts.
///
/// Detection mirrors the installer's check in OrionMonitor.iss exactly:
///   1. service registration under HKLM\SYSTEM\CurrentControlSet\Services\PawnIO
///   2. fallback: {sys}\PawnIOLib.dll exists
/// </summary>
internal static class PawnIoCheck
{
    /// <summary>Logical name of the embedded official PawnIO installer (see HwMonitor.csproj).</summary>
    private const string EmbeddedInstallerName = "pawnio-setup.exe";

    /// <summary>True when the PawnIO driver appears to be installed.</summary>
    public static bool IsPresent()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO");
            if (key != null) return true;
        }
        catch { /* registry read blocked or key missing */ }

        try
        {
            string sys = Environment.GetFolderPath(Environment.SpecialFolder.System);
            if (File.Exists(Path.Combine(sys, "PawnIOLib.dll"))) return true;
        }
        catch { }

        return false;
    }

    /// <summary>
    /// Called once at startup (normal GUI path only). If PawnIO is missing, asks
    /// the user and -- on "Yes" -- extracts and runs the embedded official
    /// installer. Returns true when the app should continue launching normally
    /// (driver present, or user declined); when installation succeeds the app
    /// restarts itself so the sensor layer picks up the new driver, and this
    /// method does not return.
    /// </summary>
    public static void EnsureAtStartup()
    {
        if (IsPresent()) return;

#if ORION_TEST
        // Automated test builds never prompt (and may run non-elevated).
        return;
#else
        var answer = MessageBox.Show(
            "Orion Monitor uses a small, official sensor driver called PawnIO " +
            "to read CPU and memory temperatures.\n\n" +
            "It does not appear to be installed on this PC, so CPU and memory " +
            "temperatures will stay unavailable.\n\n" +
            "Install the sensor driver now?",
            "Sensor driver required",
            MessageBoxButtons.YesNo, MessageBoxIcon.Question);

        if (answer != DialogResult.Yes) return;

        if (TryInstallEmbedded())
        {
            MessageBox.Show(
                "The sensor driver was installed successfully.\n\n" +
                "Orion Monitor will now restart so it can start using it.",
                "Sensor driver installed", MessageBoxButtons.OK, MessageBoxIcon.Information);

            // Relaunch ourselves so the sensor layer initialises with the new driver.
            try
            {
                string? exe = Environment.ProcessPath;
                if (exe != null)
                    Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
            }
            catch { /* fall through to exit; the user can reopen the app */ }
            Environment.Exit(0);
        }

        MessageBox.Show(
            "The sensor driver could not be installed automatically.\n\n" +
            "You can install it any time from github.com/namazso/PawnIO.Setup,\n" +
            "then reopen Orion Monitor. CPU and memory temperatures will stay\n" +
            "unavailable until the driver is installed.",
            "Sensor driver not installed", MessageBoxButtons.OK, MessageBoxIcon.Warning);
#endif
    }

    /// <summary>
    /// Extracts the embedded official PawnIO installer to %TEMP% and runs it,
    /// waiting for it to finish. Returns true when PawnIO is detected afterwards.
    /// </summary>
    private static bool TryInstallEmbedded()
    {
        try
        {
            string setupPath = Path.Combine(Path.GetTempPath(), "PawnIO_setup-2.2.0.exe");
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(EmbeddedInstallerName))
            {
                if (stream == null) return false;
                using var file = File.Create(setupPath);
                stream.CopyTo(file);
            }

            using var proc = Process.Start(new ProcessStartInfo(setupPath) { UseShellExecute = true });
            proc?.WaitForExit();

            // Give the driver service a moment to register, then verify honestly.
            for (int i = 0; i < 5 && !IsPresent(); i++)
                System.Threading.Thread.Sleep(400);

            return IsPresent();
        }
        catch
        {
            return false;
        }
    }
}