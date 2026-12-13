using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>Segmented toggle button (temperature-unit selector, record-log toggle).</summary>
internal sealed class SegButton : Panel
{
    private Label _label;
    private bool _selected;
    private bool _hover;

    public SegButton(string text, Action onClick)
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Bg;
        Cursor = Cursors.Hand;
        Size = new Size(UiLayout.BtnW, UiLayout.BtnH);

        _label = new Label
        {
            Text = text,
            AutoSize = true,
            Font = new Font("Segoe UI", 9.5f),
            ForeColor = Theme.Md,
            BackColor = Color.Transparent
        };
        Controls.Add(_label);

        Click += (s, e) => onClick();
        MouseEnter += (s, e) => { _hover = true; Invalidate(); };
        MouseLeave += (s, e) => { _hover = false; Invalidate(); };
        SizeChanged += (s, e) => CenterLabel();
        CenterLabel(); // centre immediately, so buttons not yet SetSelected still centre their label
    }

    public void SetSelected(bool sel)
    {
        _selected = sel;
        _label.Font = new Font("Segoe UI", 9.5f, sel ? FontStyle.Bold : FontStyle.Regular);
        _label.ForeColor = sel ? Theme.Hi : Theme.Md;
        CenterLabel();
        Invalidate();
    }

    private void CenterLabel()
    {
        _label.Location = new Point((Width - _label.PreferredWidth) / 2, (Height - _label.PreferredHeight) / 2);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Color fill = _selected ? Color.FromArgb(0x24, 0x24, 0x24) : (_hover ? Color.FromArgb(0x1E, 0x1E, 0x1E) : Theme.Bg);
        Color pen = _selected ? Theme.Lo : Theme.Line;
        using (var path = CardPanel.RoundedRect(new Rectangle(1, 1, Width - 2, Height - 2), 8f))
        {
            using (var b = new SolidBrush(fill)) g.FillPath(b, path);
            using (var p = new Pen(pen)) g.DrawPath(p, path);
        }
    }
}
