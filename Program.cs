using System.Security.Principal;

namespace HwMonitor;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();

        // Single pass over the arguments; each flag may carry one optional value.
        bool dump = false, dumpMem = false, render = false, renderPopup = false, renderDialog = false, renderShot = false;
        string? dumpMemPath = null, renderPath = null, renderPopupPath = null, renderDialogPath = null, renderShotPath = null;
        int renderShotW = 0, renderShotH = 0;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].Equals("--dump", StringComparison.OrdinalIgnoreCase))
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
        }

        // Headless mode: print every discovered sensor once, then exit.
        if (dump)
        {
            Dump.Run();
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

        if (renderDialog && !string.IsNullOrEmpty(renderDialogPath))
        {
            RenderDialog(renderDialogPath);
            return;
        }

        if (renderShot && !string.IsNullOrEmpty(renderShotPath))
        {
            RenderShot(renderShotW, renderShotH, renderShotPath);
            return;
        }

        if (!IsAdmin())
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

        Application.Run(new MainForm());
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
        // frames: (width, height, showOptions)
        var frames = new[] { (820, 540, false), (1120, 720, false), (820, 540, true), (1120, 720, true) };
        int step = 0;
        var timer = new System.Windows.Forms.Timer { Interval = 650 };
        timer.Tick += (s, e) =>
        {
            if (step >= frames.Length) { timer.Stop(); Application.Exit(); return; }
            int fw = frames[step].Item1, fh = frames[step].Item2;
            bool opts = frames[step].Item3;
            form.ClientSize = new System.Drawing.Size(fw, fh);
            form.PreviewDemo();
            if (opts) form.ShowOptionsTab();
            using var bmp = new System.Drawing.Bitmap(fw, fh);
            form.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, fw, fh));
            string tag = opts ? "options" : "monitor";
            string outPath = System.IO.Path.Combine(string.IsNullOrEmpty(dir) ? "." : dir, $"{baseName}_{fw}x{fh}_{tag}.png");
            bmp.Save(outPath, System.Drawing.Imaging.ImageFormat.Png);
            System.Console.WriteLine("rendered " + outPath);
            step++;
        };
        timer.Start();
        Application.Run(form);
    }

    private static void RenderShot(int w, int h, string path)
    {
        var form = new MainForm { ShowInTaskbar = false, StartPosition = FormStartPosition.CenterScreen };
        form.ClientSize = new System.Drawing.Size(w, h);
        form.PreviewDemo();
        form.Show();
        var timer = new System.Windows.Forms.Timer { Interval = 950 };
        timer.Tick += (s, e) =>
        {
            timer.Stop();
            Application.DoEvents();
            System.Threading.Thread.Sleep(250);
            Application.DoEvents();
            var r = new System.Drawing.Rectangle(form.Left, form.Top, form.Width, form.Height);
            using var bmp = new System.Drawing.Bitmap(r.Width, r.Height);
            using var g = System.Drawing.Graphics.FromImage(bmp);
            g.CopyFromScreen(r.Location, System.Drawing.Point.Empty, r.Size);
            bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            System.Console.WriteLine($"shot {path} winRect={{L={r.Left},T={r.Top},W={r.Width},H={r.Height}}} clientSize={form.ClientSize} dpi={form.DeviceDpi}");
            Application.Exit();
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
            Application.Exit();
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
