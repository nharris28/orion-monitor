using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>Whether to draw keyboard focus outlines: on once the user navigates by key, off
/// again on a click, so nothing looks "selected" to someone using the mouse.</summary>
internal static class FocusCues
{
    internal static bool Visible { get; private set; }
    internal static void NoteKey(Keys key)
    {
        if ((key & Keys.KeyCode) is Keys.Tab or Keys.Up or Keys.Down) Visible = true;
    }
    internal static void NoteMouse() => Visible = false;
}

/// <summary>
/// Base for every self-painted control the user can press (icon buttons, option buttons,
/// switches, menu rows). It owns the behaviour they share: hover state, click, Tab focus,
/// Enter/Space, a focus outline for keyboard users, and a name for screen readers.
/// Subclasses only draw their own artwork.
/// </summary>
internal abstract class PressableControl : Control
{
    /// <summary>Corner radius of the hover and focus shapes on icon-sized buttons.</summary>
    protected const float ChipRadius = 6f;

    private readonly Action _onPress;

    /// <summary>True while the pointer is over the control and it can be pressed.</summary>
    protected bool Hovered { get; private set; }

    /// <summary>False makes the control inert: no hover, no press, skipped by Tab.</summary>
    protected bool Pressable { get; private set; } = true;

    /// <summary>Up/Down move focus to the neighbouring control (menus and lists).</summary>
    protected bool ArrowKeysMoveFocus { get; init; }

    /// <summary>True when this control has focus and the user is navigating by keyboard.</summary>
    protected bool KeyboardFocused => Focused && FocusCues.Visible;

    protected PressableControl(string name, Size size, Action onPress)
    {
        _onPress = onPress;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint
               | ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.Selectable, true);
        AccessibleName = name;
        AccessibleRole = AccessibleRole.PushButton;
        BackColor = Theme.Bg;
        Cursor = Cursors.Hand;
        TabStop = true;
        Size = size;
    }

    protected void SetPressable(bool pressable)
    {
        Pressable = pressable;
        TabStop = pressable;
        Cursor = pressable ? Cursors.Hand : Cursors.Default;
        if (!pressable) Hovered = false;
        Invalidate();
    }

    /// <summary>Paints the surface behind the control, then its hover chip and focus outline.</summary>
    protected void PaintChip(Graphics g, Color surface, float radius = ChipRadius)
    {
        g.FillRectangle(Gfx.Brush(surface), ClientRectangle);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (!Hovered && !KeyboardFocused) return;
        using var path = ChipPath(radius);
        if (Hovered) g.FillPath(Gfx.Brush(Theme.Hover), path);
        if (KeyboardFocused) g.DrawPath(Gfx.Pen(Theme.Accent, 1.5f), path);
    }

    protected GraphicsPath ChipPath(float radius) =>
        CardPanel.RoundedRect(new Rectangle(1, 1, Math.Max(1, Width - 2), Math.Max(1, Height - 2)), radius);

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        if (Pressable) _onPress();
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Hovered = Pressable; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Hovered = false; Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        FocusCues.NoteMouse();
        if (Pressable) Focus(); // so a key pressed next acts on the button just clicked
        base.OnMouseDown(e);
    }

    protected override bool IsInputKey(Keys keyData)
    {
        FocusCues.NoteKey(keyData);
        return keyData == Keys.Enter || (ArrowKeysMoveFocus && keyData is (Keys.Up or Keys.Down)) || base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled) return;
        if (e.KeyCode is Keys.Enter or Keys.Space) OnClick(EventArgs.Empty);
        else if (ArrowKeysMoveFocus && e.KeyCode is (Keys.Up or Keys.Down))
            Parent?.SelectNextControl(this, e.KeyCode == Keys.Down, true, false, true);
        else return;
        e.Handled = e.SuppressKeyPress = true;
    }
}
