using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>
/// A small padlock icon button that toggles card move mode. Draws a CLOSED padlock
/// when the cards are locked and an OPEN padlock (shackle pried ajar on the right)
/// when unlocked, matching the app's minimalist line-art glyph style.
///
/// The whole control is painted directly (no child controls, no text), so like the
/// options SegButtons there is no child surface that can swallow clicks — every
/// point of the icon raises <see cref="Control.Click"/>.
/// </summary>
internal sealed class LockButton : Panel
{
    private readonly Action _onClick;
    private bool _locked = true;   // true = closed padlock (move mode off)
    private bool _hover;

    public LockButton(Action onClick)
    {
        _onClick = onClick;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint
               | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = Theme.Bg;
        Cursor = Cursors.Hand;
        Size = new Size(28, 28);

        Click += (s, e) => _onClick();
        MouseEnter += (s, e) => { _hover = true; Invalidate(); };
        MouseLeave += (s, e) => { _hover = false; Invalidate(); };
    }

    /// <summary>True draws the closed padlock (cards locked); false draws the open one.</summary>
    public bool Locked
    {
        get => _locked;
        set { if (_locked != value) { _locked = value; Invalidate(); } }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;

        // We own the background (UserPaint + AllPaintingInWmPaint): paint the form
        // colour first so the control blends into the footer seamlessly.
        using (var bg = new SolidBrush(Theme.Bg)) g.FillRectangle(bg, ClientRectangle);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        // All geometry lives in a 16x16 design space and scales with the control.
        float s = Math.Min(Width, Height) / 16f;
        Color ink = _hover ? Theme.Hi : (_locked ? Theme.Lo : Theme.Md);

        // Subtle hover backdrop, same idea as the options SegButtons.
        if (_hover)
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

        // Shackle: closed = full top half seated on the body (both ends touch it);
        // open = the arc stops short on the right, leaving a gap so it reads as pried open.
        float cx = 8f * s, cy = 7.4f * s, r = 3.4f * s;
        g.DrawArc(pen, cx - r, cy - r, 2 * r, 2 * r, 180f, _locked ? 180f : 128f);

        // Body: rounded rectangle hanging below the shackle.
        Rectangle body = Rectangle.Round(new RectangleF(3.5f * s, 7.5f * s, 9f * s, 6.5f * s));
        using (var bodyPath = CardPanel.RoundedRect(body, 1.8f * s))
            g.DrawPath(pen, bodyPath);

        // Keyhole dot, centred in the body.
        float kr = 0.9f * s;
        using (var keyhole = new SolidBrush(ink))
            g.FillEllipse(keyhole, cx - kr, 10.9f * s - kr, 2 * kr, 2 * kr);
    }
}