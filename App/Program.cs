using System.Security.Principal;

namespace HwMonitor;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();

        // Single pass over the arguments; each flag may carry one optional value.
        bool dump = false, dumpMem = false, render = false, renderPopup = false, renderDialog = false, renderShot = false, renderShotOpts = false, shotLoc = false, shotOptsLoc = false, listMonitors = false, smartProbe = false, renderAddMenu = false, qaMove = false, selfTest = false;
        string? dumpMemPath = null, renderPath = null, renderPopupPath = null, renderDialogPath = null, renderShotPath = null, renderShotOptsPath = null, shotLocPath = null, shotOptsLocPath = null, renderAddMenuPath = null;
        int renderShotW = 0, renderShotH = 0, shotLocX = 0, shotLocY = 0, shotOptsLocX = 0, shotOptsLocY = 0;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].Equals("--list-monitors", StringComparison.OrdinalIgnoreCase))
                listMonitors = true;
            else if (args[i].Equals("--selftest", StringComparison.OrdinalIgnoreCase))
                selfTest = true;
            else if (args[i].Equals("--smartprobe", StringComparison.OrdinalIgnoreCase))
                smartProbe = true;
            else if (args[i].Equals("--dump", StringComparison.OrdinalIgnoreCase))
                dump = true;
            else if (args[i].Equals("--dumpmem", StringComparison.OrdinalIgnoreCase))
            {
                dumpMem = true;
                if (i + 1 < args.Length) dumpMemPath = args[i + 1];
            }
            else if (args[i].Equals("--render", StringComparison.OrdinalIgnoreCase))
            {
                render = true;
                if (i + 1 < args.Length) renderPath = args[i + 1];
            }
            else if (args[i].Equals("--render-shot", StringComparison.OrdinalIgnoreCase))
            {
                renderShot = true;
                if (i + 1 < args.Length) int.TryParse(args[i + 1], out renderShotW);
                if (i + 2 < args.Length) int.TryParse(args[i + 2], out renderShotH);
                if (i + 3 < args.Length) renderShotPath = args[i + 3];
                i += 3;
            }
            else if (args[i].Equals("--render-shot-opts", StringComparison.OrdinalIgnoreCase))
            {
                renderShotOpts = true;
                if (i + 1 < args.Length) int.TryParse(args[i + 1], out renderShotW);
                if (i + 2 < args.Length) int.TryParse(args[i + 2], out renderShotH);
                if (i + 3 < args.Length) renderShotOptsPath = args[i + 3];
                i += 3;
            }
            else if (args[i].Equals("--shot-loc", StringComparison.OrdinalIgnoreCase))
            {
                shotLoc = true;
                if (i + 1 < args.Length) int.TryParse(args[i + 1], out renderShotW);
                if (i + 2 < args.Length) int.TryParse(args[i + 2], out renderShotH);
                if (i + 3 < args.Length) int.TryParse(args[i + 3], out shotLocX);
                if (i + 4 < args.Length) int.TryParse(args[i + 4], out shotLocY);
                if (i + 5 < args.Length) shotLocPath = args[i + 5];
                i += 5;
            }
            else if (args[i].Equals("--shot-opts-loc", StringComparison.OrdinalIgnoreCase))
            {
                shotOptsLoc = true;
                if (i + 1 < args.Length) int.TryParse(args[i + 1], out renderShotW);
                if (i + 2 < args.Length) int.TryParse(args[i + 2], out renderShotH);
                if (i + 3 < args.Length) int.TryParse(args[i + 3], out shotOptsLocX);
                if (i + 4 < args.Length) int.TryParse(args[i + 4], out shotOptsLocY);
                if (i + 5 < args.Length) shotOptsLocPath = args[i + 5];
                i += 5;
            }
            else if (args[i].Equals("--render-popup", StringComparison.OrdinalIgnoreCase))
            {
                renderPopup = true;
                if (i + 1 < args.Length) renderPopupPath = args[i + 1];
            }
            else if (args[i].Equals("--render-dialog", StringComparison.OrdinalIgnoreCase))
            {
                renderDialog = true;
                if (i + 1 < args.Length) renderDialogPath = args[i + 1];
            }
            else if (args[i].Equals("--render-addmenu", StringComparison.OrdinalIgnoreCase))
            {
                renderAddMenu = true;
                if (i + 1 < args.Length) renderAddMenuPath = args[i + 1];
            }
            else if (args[i].Equals("--qa-move", StringComparison.OrdinalIgnoreCase))
            {
                qaMove = true; // enables move mode in the next render-shot variant, for QA of the per-card X buttons
            }
        }

        // QA harness outputs: ensure each requested output directory exists so a
        // save can never crash with DirectoryNotFoundException (e.g. after a cleanup pass).
        foreach (var qaPath in new[] { renderPath, renderShotPath, renderShotOptsPath, shotLocPath, shotOptsLocPath, renderPopupPath, renderDialogPath, renderAddMenuPath, dumpMemPath })
            if (!string.IsNullOrEmpty(qaPath)) EnsureDir(qaPath);

        // Headless mode: print every discovered sensor once, then exit.
        if (dump)
        {
            Dump.Run();
            return;
        }

        // SMART probe: dump physical drives + raw SMART evidence for verifying the
        // HealthCard parser on real hardware. Requires elevation (the app self-elevates).
        if (smartProbe)
        {
            SmartHealth.Probe();
            return;
        }

        // Elevated memory probe: sample the Memory temperature/load sensors three times
        // over a few seconds and write to a file. Used to confirm RAM temps are live.
        if (dumpMem && !string.IsNullOrEmpty(dumpMemPath))
        {
            Dump.RunMemory(dumpMemPath);
            return;
        }

        // Render the UI to PNG files for visual QA (no admin, no live sensors).
        if (render && !string.IsNullOrEmpty(renderPath))
        {
            RenderFrames(renderPath);
            return;
        }

        // Open the GPU device menu for real and capture it from the screen (visual QA of the popup).
        if (renderPopup && !string.IsNullOrEmpty(renderPopupPath))
        {
            RenderPopup(renderPopupPath);
            return;
        }

        // Open the add-card menu (needs ORION_TEST_UNLOCK=1) and capture it from the screen.
        if (renderAddMenu && !string.IsNullOrEmpty(renderAddMenuPath))
        {
            RenderAddMenu(renderAddMenuPath);
            return;
        }

        if (renderDialog && !string.IsNullOrEmpty(renderDialogPath))
        {
            RenderDialog(renderDialogPath);
            return;
        }

        if (renderShot && !string.IsNullOrEmpty(renderShotPath))
        {
            RenderShot(renderShotW, renderShotH, renderShotPath, options: false, x: 0, y: 0, moveMode: qaMove);
            return;
        }

        if (renderShotOpts && !string.IsNullOrEmpty(renderShotOptsPath))
        {
            RenderShot(renderShotW, renderShotH, renderShotOptsPath, options: true, x: 0, y: 0, moveMode: qaMove);
            return;
        }

        if (shotLoc && !string.IsNullOrEmpty(shotLocPath))
        {
            RenderShot(renderShotW, renderShotH, shotLocPath, options: false, x: shotLocX, y: shotLocY, moveMode: qaMove);
            return;
        }

        if (shotOptsLoc && !string.IsNullOrEmpty(shotOptsLocPath))
        {
            RenderShot(renderShotW, renderShotH, shotOptsLocPath, options: true, x: shotOptsLocX, y: shotOptsLocY, moveMode: qaMove);
            return;
        }

        if (listMonitors)
        {
            ListMonitors();
            return;
        }

        // Pure-logic regression harness (no hardware, no window, no elevation).
        // CI runs this on every push -- see .github/workflows/build.yml.
        if (selfTest)
        {
            Environment.Exit(SelfTest.Run());
            return;
        }

        if (!IsAdmin() && !TestElevationBypass())
        {
            using var dlg = new ElevationDialog();
            var result = dlg.ShowDialog();

            if (result == DialogResult.Yes)
            {
                string? exe = Environment.ProcessPath;
                if (exe != null)
                {
                    try
                    {
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                        {
                            FileName = exe,
                            UseShellExecute = true,
                            Verb = "runas"
                        });
                    }
                    catch (System.ComponentModel.Win32Exception)
                    {
                        // UAC was declined; nothing further to do.
                    }
                }
            }
            return;
        }

        // Single-instance guard: two instances reading the same Super-I/O ports /
        // PawnIO driver concurrently can corrupt sensor reads and duplicate tray
        // icons. A duplicate launch exits quietly after informing the user why.
        using var instanceMutex = new System.Threading.Mutex(true, "OrionMonitor.SingleInstance", out bool firstInstance);
        if (!firstInstance)
        {
            MessageBox.Show("Orion Monitor is already running.", "Orion Monitor", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        // Offer to install the PawnIO sensor driver if it is missing (self-heal;
        // restarts the app after a successful install). No-op once present.
        PawnIoCheck.EnsureAtStartup();

        Application.Run(new MainForm());
    }

    // Automated UI tests launch the app without elevation via ORION_ALLOW_NON_ADMIN=1.
    // The ORION_TEST constant is defined ONLY by the test-build command line, so the
    // shipped build can never bypass elevation -- the env var is inert there.
    private static bool TestElevationBypass()
    {
#if ORION_TEST
        return Environment.GetEnvironmentVariable("ORION_ALLOW_NON_ADMIN") == "1";
#else
        return false;
#endif
    }

    private static bool IsAdmin()
    {
        var identity = WindowsIdentity.GetCurrent();
        if (identity?.Token is null)
            return false;
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    // ---- visual-QA render paths (each flag's body extracted for readability) ----

    private static void RenderFrames(string path)
    {
        string? dir = System.IO.Path.GetDirectoryName(path);
        string baseName = System.IO.Path.GetFileNameWithoutExtension(path);
        var form = new MainForm { ShowInTaskbar = false };
        // Render borderless so the captured client area EXACTLY equals the target height --
        // no title bar eating into the space, no non-client chrome in the bitmap. This is a
        // faithful worst-case test of the scale-to-fit layout (the real app's tightest client
        // is ~560px at the minimum window, so we test a few heights around and below that).
        form.FormBorderStyle = System.Windows.Forms.FormBorderStyle.None;
        form.MinimumSize = new System.Drawing.Size(0, 0);
        // frames: (width, height, showOptions). The options tab is the clipping-prone one.
        var frames = new[] { (680, 560, true), (680, 600, true), (820, 640, true), (1120, 720, true), (680, 600, false), (1120, 720, false) };
        int step = 0;
        var timer = new System.Windows.Forms.Timer { Interval = 650 };
        timer.Tick += (s, e) =>
        {
            // form.Close(), NOT Application.Exit(): Exit() enumerates WinForms' internal
            // form collection while our close handlers (e.g. MainForm.OnFormClosing closing
            // the settings window) mutate it mid-enumeration -> InvalidOperationException.
            // Closing the form lets Application.Run(form) below return naturally instead.
            if (step >= frames.Length) { timer.Stop(); form.Close(); return; }
            int fw = frames[step].Item1, fh = frames[step].Item2;
            bool opts = frames[step].Item3;
            form.ClientSize = new System.Drawing.Size(fw, fh);
            form.PreviewDemo();
            if (opts) form.ShowOptionsTab();
            // Flush any deferred layout/paint so DrawToBitmap captures the final state, not a
            // stale pre-layout frame.
            System.Windows.Forms.Application.DoEvents();
            form.PerformLayout();
            form.Invalidate(true);
            form.Update();
            System.Windows.Forms.Application.DoEvents();
            // Capture the form's ACTUAL client size (DPI-scaled) so the whole window is
            // rendered, not just a fixed-pixel slice. This keeps visual QA correct on any DPI.
            int bw = form.ClientSize.Width;
            int bh = form.ClientSize.Height;
            using var bmp = new System.Drawing.Bitmap(bw, bh);
            form.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, bw, bh));
            string tag = opts ? "options" : "monitor";
            string outPath = System.IO.Path.Combine(string.IsNullOrEmpty(dir) ? "." : dir, $"{baseName}_{fw}x{fh}_{tag}.png");
            bmp.Save(outPath, System.Drawing.Imaging.ImageFormat.Png);
            System.Console.WriteLine("rendered " + outPath);
            step++;
        };
        timer.Start();
        Application.Run(form);
    }

    private static void ListMonitors()
    {
        var proc = new MonEnumProc(MonCb);
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, proc, IntPtr.Zero);
    }

    private static bool MonCb(IntPtr h, IntPtr clip, ref MonRect r, IntPtr d)
    {
        int dpiX, dpiY;
        GetDpiForMonitor(h, 0, out dpiX, out dpiY);
        MonInfo mi = new MonInfo(); mi.cbSize = 40;
        GetMonitorInfo(h, ref mi);
        bool primary = (mi.dwFlags & 1) != 0;
        System.Console.WriteLine($"monitor L={mi.rcMonitor.L} T={mi.rcMonitor.T} R={mi.rcMonitor.R} B={mi.rcMonitor.B}  W={mi.rcMonitor.R-mi.rcMonitor.L} H={mi.rcMonitor.B-mi.rcMonitor.T}  dpi={dpiX}x{dpiY}  {(primary ? "[PRIMARY]" : "")}");
        return true;
    }

    private delegate bool MonEnumProc(IntPtr h, IntPtr clip, ref MonRect r, IntPtr d);
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct MonRect { public int L, T, R, B; }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct MonInfo { public int cbSize; public MonRect rcMonitor; public MonRect rcWork; public int dwFlags; }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr h, IntPtr clip, MonEnumProc f, IntPtr d);
    [System.Runtime.InteropServices.DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr h, int type, out int x, out int y);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr h, ref MonInfo mi);

    private static void RenderShot(int w, int h, string path, bool options, int x, int y, bool moveMode = false)
    {
        var form = new MainForm { ShowInTaskbar = false, StartPosition = FormStartPosition.CenterScreen };
        form.SuspendPolling();
        form.ClientSize = new System.Drawing.Size(w, h);
        form.PreviewDemo();
        if (options) form.ShowOptionsTab();
        if (moveMode) form.QaToggleMoveMode();
        form.Show();
        bool moveTo = (x != 0 || y != 0);
        bool moved = false;
        var timer = new System.Windows.Forms.Timer { Interval = 450 };
        timer.Tick += (s, e) =>
        {
            if (moveTo && !moved)
            {
                moved = true;
                form.Location = new System.Drawing.Point(x, y);
                Application.DoEvents();
                System.Threading.Thread.Sleep(500);
                Application.DoEvents();
                return;
            }
            timer.Stop();
            // Re-assert the demo snapshot so the CPU card's metric lines are populated
            // even though the background sensor poll (empty in a non-admin render) would
            // otherwise overwrite them with dashes. This is render-harness only.
            form.PreviewDemo();
            if (options) form.ShowOptionsTab();
            // Render-harness only: guarantee the window is on top and settled so the
            // screen capture can't grab a stale/occluded region.
            form.TopMost = true;
            form.Activate();
            Application.DoEvents();
            System.Threading.Thread.Sleep(600);
            Application.DoEvents();
            // When capturing the settings window (options: true), bring THAT window to
            // the front and capture its own rect — the main form's TopMost would otherwise
            // hide the settings window behind it, producing a duplicate of the main shot.
            Form capture = form;
            if (options)
            {
                foreach (Form f in Application.OpenForms)
                    if (f is SettingsWindow sw) { capture = sw; break; }
            }
            capture.TopMost = true;
            capture.Activate();
            Application.DoEvents();
            System.Threading.Thread.Sleep(400);
            Application.DoEvents();
            // Drop focus from any text input so screenshots don't show the blue
            // selection highlight in custom-duration fields, and hide the main form so
            // it can't bleed into the capture rect's edges.
            try { capture.ActiveControl = null; ClearTextSelection(capture); } catch { }
            if (options) { form.Hide(); Application.DoEvents(); System.Threading.Thread.Sleep(200); Application.DoEvents(); }
            var r = new System.Drawing.Rectangle(capture.Left, capture.Top, capture.Width, capture.Height);
            using var bmp = new System.Drawing.Bitmap(r.Width, r.Height);
            using var g = System.Drawing.Graphics.FromImage(bmp);
            g.CopyFromScreen(r.Location, System.Drawing.Point.Empty, r.Size);
            bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            System.Console.WriteLine($"shot {path} winRect={{L={r.Left},T={r.Top},W={r.Width},H={r.Height}}} clientSize={form.ClientSize} dpi={form.DeviceDpi}");
            form.Close(); // see RenderFrames: avoids Application.Exit() enumeration crash
        };
        timer.Start();
        Application.Run(form);
    }

    /// <summary>QA harness only: clears the blue selection highlight inside every
    /// TextBox in a window's control tree so screenshots look clean.</summary>
    private static void ClearTextSelection(Control parent)
    {
        foreach (Control c in parent.Controls)
        {
            if (c is System.Windows.Forms.TextBox tb)
            {
                tb.SelectionLength = 0;
                tb.SelectionStart = 0;
            }
            if (c.HasChildren) ClearTextSelection(c);
        }
    }

    /// <summary>Creates the parent directory of a QA output path if missing,
    /// so screenshot saves never throw DirectoryNotFoundException.</summary>
    private static void EnsureDir(string file)
    {
        var dir = System.IO.Path.GetDirectoryName(file);
        if (!string.IsNullOrEmpty(dir) && !System.IO.Directory.Exists(dir))
            System.IO.Directory.CreateDirectory(dir);
    }

    /// <summary>Boots the test app unlocked, lets the add-card menu auto-open
    /// (ORION_TEST_MENU=1), then screen-captures just the menu popup for visual QA.</summary>
    private static void RenderAddMenu(string path)
    {
        var form = new MainForm { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new System.Drawing.Point(300, 200) };
        form.ClientSize = new System.Drawing.Size(560, 460);
        form.PreviewDemo();
        form.Show();
        var timer = new System.Windows.Forms.Timer { Interval = 1200 };
        timer.Tick += (s, e) =>
        {
            timer.Stop();
            form.OpenAddCardMenuForTest();
            Application.DoEvents();
            System.Threading.Thread.Sleep(350);
            Application.DoEvents();
            var menu = form.AddMenuFormForTest;
            if (menu != null && !menu.IsDisposed)
            {
                var r = new System.Drawing.Rectangle(menu.Left - 10, menu.Top - 10, menu.Width + 20, menu.Height + 20);
                using var bmp = new System.Drawing.Bitmap(r.Width, r.Height);
                using var g = System.Drawing.Graphics.FromImage(bmp);
                g.CopyFromScreen(r.Location, System.Drawing.Point.Empty, r.Size);
                bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
                System.Console.WriteLine("rendered addmenu " + path);
            }
            else System.Console.WriteLine("add menu did not open");
            form.Close(); // see RenderFrames: avoids Application.Exit() enumeration crash
        };
        timer.Start();
        Application.Run(form);
    }

    private static void RenderPopup(string path)
    {
        var form = new MainForm { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new System.Drawing.Point(240, 160) };
        form.ClientSize = new System.Drawing.Size(560, 460);
        form.PreviewDemo();
        form.Show();
        var timer = new System.Windows.Forms.Timer { Interval = 1000 };
        timer.Tick += (s, e) =>
        {
            timer.Stop();
            var popup = form.OpenGpuPickerForTest();
            Application.DoEvents();
            System.Threading.Thread.Sleep(350);
            Application.DoEvents();
            if (popup != null)
            {
                var r = new System.Drawing.Rectangle(popup.Left - 6, popup.Top - 6, popup.Width + 12, popup.Height + 12);
                using var bmp = new System.Drawing.Bitmap(r.Width, r.Height);
                using var g = System.Drawing.Graphics.FromImage(bmp);
                g.CopyFromScreen(r.Location, System.Drawing.Point.Empty, r.Size);
                bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
                System.Console.WriteLine("rendered popup " + path);
            }
            else System.Console.WriteLine("popup did not open");
            form.Close(); // see RenderFrames: avoids Application.Exit() enumeration crash
        };
        timer.Start();
        Application.Run(form);
    }

    private static void RenderDialog(string path)
    {
        var dlg = new ElevationDialog();
        dlg.Show();
        Application.DoEvents();
        System.Threading.Thread.Sleep(400);
        var full = dlg.Size;
        using var bmp = new System.Drawing.Bitmap(full.Width, full.Height);
        dlg.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, full.Width, full.Height));
        bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        System.Console.WriteLine("rendered " + path);
        dlg.Close();
    }
}
