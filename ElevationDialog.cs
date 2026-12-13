using System.Drawing;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>
/// A small, on-brand dialog shown when Orion Monitor is started without
/// administrator rights. Offers a single "Run as Administrator" action.
/// </summary>
public sealed class ElevationDialog : Form
{
    private const int Bg   = 0x12;
    private const int Card = 0x1C;
    private const int Line = 0x2A;
    private const int Hi   = 0xE8;

    public ElevationDialog()
    {
        Text = "Orion Monitor";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowIcon = true;
        try { var ic = MainForm.LoadIcon(); if (ic != null) Icon = ic; } catch { }
        BackColor = Color.FromArgb(Bg, Bg, Bg);
        ForeColor = Color.FromArgb(Hi, Hi, Hi);
        var f = new Font("Segoe UI", 9.75f);
        Font = f;
        DoubleBuffered = true;

        int margin = 24;
        int innerW = 412;
        ClientSize = new Size(margin * 2 + innerW, 0);

        string labelTxt = "Orion Monitor needs administrator rights to read hardware sensors.\n\n" +
                          "Click \u201CRun as Administrator\u201D to relaunch with elevated rights,\nor Cancel to exit.";
        var label = new Label
        {
            AutoSize = true,
            Location = new Point(margin, margin),
            MaximumSize = new Size(innerW, 0),
            ForeColor = Color.FromArgb(Hi, Hi, Hi),
            BackColor = Color.Transparent,
            Text = labelTxt
        };
        Controls.Add(label);
        CreateControl(); // force layout so label.Bottom reflects the real (wrapped) height

        int btnH = 34;
        int gap = 10;
        int btnY = label.Bottom + 20;
        int yesW = TextRenderer.MeasureText("Run as Administrator", f).Width + 36;
        int noW = TextRenderer.MeasureText("Cancel", f).Width + 36;
        int yesX = margin + innerW - yesW;
        int noX = yesX - gap - noW;

        var yes = MakeButton("Run as Administrator", yesX, btnY, yesW, true);
        yes.Click += (s, e) => { DialogResult = DialogResult.Yes; Close(); };
        Controls.Add(yes);

        var no = MakeButton("Cancel", noX, btnY, noW, false);
        no.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
        Controls.Add(no);

        ClientSize = new Size(margin * 2 + innerW, btnY + btnH + margin);
        AcceptButton = yes;
        CancelButton = no;
    }

    private static Button MakeButton(string text, int x, int y, int w, bool primary)
    {
        var b = new Button
        {
            Text = text,
            Location = new Point(x, y),
            Size = new Size(w, 34),
            FlatStyle = FlatStyle.Flat,
            UseVisualStyleBackColor = false,
            ForeColor = Color.FromArgb(Hi, Hi, Hi),
            BackColor = Color.FromArgb(primary ? 0x30 : Card, primary ? 0x30 : Card, primary ? 0x30 : Card),
            Font = new Font("Segoe UI", 9.75f, FontStyle.Regular)
        };
        b.FlatAppearance.BorderColor = Color.FromArgb(Line, Line, Line);
        b.FlatAppearance.BorderSize = 1;
        b.FlatAppearance.MouseOverBackColor = Color.FromArgb(0x3A, 0x3A, 0x3A);
        return b;
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        try
        {
            int useDark = 1;
            DwmSetWindowAttribute(Handle, 20, ref useDark, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
        }
        catch { }
    }
}
