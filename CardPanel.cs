using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>
/// Double-buffered card container with true rounded-corner boundary.
/// The control's Region is clipped to the rounded path so the rectangular
/// corners are cut off and the curved corner IS the boundary.
/// </summary>
internal class CardPanel : Panel
{
    public CardPanel()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = Theme.Card;
    }

    private bool _moveMode;
    private bool _dropTarget;

    /// <summary>When true the border is drawn in the mid grey to signal the card can be
    /// dragged to another slot (move mode). Setting it repaints the border.</summary>
    public bool MoveMode
    {
        get => _moveMode;
        set { if (_moveMode != value) { _moveMode = value; Invalidate(); } }
    }

    /// <summary>When true this card is the current drop target of an in-flight drag:
    /// the border is drawn at full brightness to show where the dragged card will land.</summary>
    public bool DropTarget
    {
        get => _dropTarget;
        set { if (_dropTarget != value) { _dropTarget = value; Invalidate(); } }
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        UpdateRegion();
    }

    private void UpdateRegion()
    {
        if (Width <= 0 || Height <= 0) return;
        // Region is slightly larger than the painted shape so the anti-aliased
        // edge renders smoothly without being clipped by a hard pixel boundary.
        var rect = ClientRectangle;
        rect.Inflate(2, 2);
        using var path = RoundedRect(rect, UiLayout.CardRadius + 2f);
        Region = new Region(path);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = RoundedRect(ClientRectangle, UiLayout.CardRadius);
        using (var b = new SolidBrush(Theme.Card)) g.FillPath(b, path);
        // Draw the border 0.5px inside so it is fully within the fill and not clipped.
        // In move mode the border brightens to show the card is draggable; the current
        // drop target of an in-flight drag gets the brightest border.
        Color border = _dropTarget ? Theme.Hi : (_moveMode ? Theme.Md : Theme.Line);
        using (var p = new Pen(border, 1f))
        {
            var inner = ClientRectangle;
            inner.Inflate(-1, -1);
            using var bp = RoundedRect(inner, UiLayout.CardRadius);
            g.DrawPath(p, bp);
        }
    }

    internal static GraphicsPath RoundedRect(Rectangle bounds, float radius)
    {
        float d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(bounds.Left, bounds.Top, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Top, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
