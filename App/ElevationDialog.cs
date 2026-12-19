using System.Drawing;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>
/// A small, on-brand dialog shown when Orion Monitor is started without
/// administrator rights. Offers a single "Run as Administrator" action.
/// </summary>
public sealed class ElevationDialog : Form
{
    // Palette aliases to the shared Theme (DRY rule #2 — single source of truth).
    // Note: the card shade was previously a local 0x1C; it now matches Theme.Card (0x18)
    // so the elevation dialog is consistent with the rest of the app.
    private static readonly Color Bg   = Theme.Bg;
    private static readonly Color Card = Theme.Card;
    private static readonly Color Line = Theme.Line;
    private static readonly Color Hi   = Theme.Hi;

    public ElevationDialog()
    {
        Text = "Orion Monitor";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowIcon = true;
        try { var ic = MainForm.LoadIcon(); if (ic != null) Icon = ic; } catch { }
        BackColor = Bg;
        ForeColor = Hi;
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
            ForeColor = Hi,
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
            ForeColor = Hi,
            BackColor = primary ? Theme.Hover : Card,
            Font = new Font("Segoe UI", 9.75f, FontStyle.Regular)
        };
        b.FlatAppearance.BorderColor = Line;
        b.FlatAppearance.BorderSize = 1;
        b.FlatAppearance.MouseOverBackColor = Theme.Hover;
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
