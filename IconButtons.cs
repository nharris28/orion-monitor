using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>
/// Everything MainForm needs to know about one on-screen card. Cards are created
/// dynamically from the persisted card order, so the form keeps a dictionary of
/// these entries instead of one field per card. The data-path fields (Title, Big,
/// Sub1..3, Bar, Ring) are null for selector cards, which own their internals.
/// </summary>
internal sealed class CardEntry
{
    public string Id = ""; // card type id ("cpu", "gpu", "ram", "storage"); duplicates allowed
    public CardPanel Panel = null!;
    public CloseCircleButton? CloseBtn;
    public Label? Title;
    public Label? Big;
    public Label? Sub1;
    public Label? Sub2;
    public Label? Sub3;
    public LoadBar? Bar;
    public UsageRing? Ring;
}

/// <summary>
/// A small "+" icon button (footer, next to the padlock) that opens the add-card menu.
/// Modeled on <see cref="LockButton"/>: fully self-painted in a 16x16 design
/// space, so every point of the icon raises <see cref="Control.Click"/>.
/// Always visible; drawn dimmer with no hover feedback while move mode is locked.
/// </summary>
internal sealed class PlusButton : Panel
{
    private readonly Action _onClick;
    private bool _hover;
    private bool _active; // false = greyed out (move mode locked). Starts inactive: the app boots locked.

    public PlusButton(Action onClick)
    {
        _onClick = onClick;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint
               | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = Theme.Bg;
        Cursor = Cursors.Default;
        Size = new Size(28, 28);

        Click += (s, e) => _onClick(); // ShowAddCardMenu itself refuses clicks while locked
        MouseEnter += (s, e) => { if (_active) { _hover = true; Invalidate(); } };
        MouseLeave += (s, e) => { _hover = false; Invalidate(); };
    }

    /// <summary>Sets the enabled look: active shows a hand cursor and hover highlight;
    /// inactive is drawn dimmer with no hover feedback. The button is always visible.</summary>
    public void SetActive(bool active)
    {
        if (_active == active) return;
        _active = active;
        _hover = false;
        Cursor = active ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        using (var bg = new SolidBrush(Theme.Bg)) g.FillRectangle(bg, ClientRectangle);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        float s = Math.Min(Width, Height) / 16f;
        Color ink = !_active ? Theme.Lo : (_hover ? Theme.Hi : Theme.Md);

        if (_hover && _active)
        {
            using var hoverPath = CardPanel.RoundedRect(new Rectangle(1, 1, Width - 2, Height - 2), 6f);
            using (var hb = new SolidBrush(Color.FromArgb(0x1E, 0x1E, 0x1E))) g.FillPath(hb, hoverPath);
        }

        using var pen = new Pen(ink, 1.4f * s)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };

        // Plus sign: two crossing strokes centred in the design space.
        g.DrawLine(pen, 8f * s, 4f * s, 8f * s, 12f * s);
        g.DrawLine(pen, 4f * s, 8f * s, 12f * s, 8f * s);
    }
}

/// <summary>
/// A small circled-X button in the upper-right corner of each card, shown only
/// while move mode is on. Its background matches the card surface so it blends
/// in, and the parent card's rounded Region clips it cleanly at the corner.
/// </summary>
internal sealed class CloseCircleButton : Panel
{
    private readonly Action _onClick;
    private bool _hover;

    public CloseCircleButton(Action onClick)
    {
        _onClick = onClick;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint
               | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = Theme.Card;
        Cursor = Cursors.Hand;
        Size = new Size(26, 26);

        Click += (s, e) => _onClick();
        MouseEnter += (s, e) => { _hover = true; Invalidate(); };
        MouseLeave += (s, e) => { _hover = false; Invalidate(); };
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        using (var bg = new SolidBrush(Theme.Card)) g.FillRectangle(bg, ClientRectangle);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        float s = Math.Min(Width, Height) / 16f;
        Color ink = _hover ? Theme.Hi : Theme.Md;

        if (_hover)
        {
            using var hoverPath = CardPanel.RoundedRect(new Rectangle(1, 1, Width - 2, Height - 2), 6f);
            using (var hb = new SolidBrush(Color.FromArgb(0x26, 0x26, 0x26))) g.FillPath(hb, hoverPath);
        }

        using var pen = new Pen(ink, 1.2f * s)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };

        // Circle centred in the design space, with an X inscribed inside it.
        float r = 5.2f * s;
        g.DrawEllipse(pen, 8f * s - r, 8f * s - r, 2 * r, 2 * r);
        float a = 2.1f * s;
        g.DrawLine(pen, 8f * s - a, 8f * s - a, 8f * s + a, 8f * s + a);
        g.DrawLine(pen, 8f * s + a, 8f * s - a, 8f * s - a, 8f * s + a);
    }
}