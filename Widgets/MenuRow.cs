using System.Drawing;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>One row of the add-card menu: indented text with the app's hover and focus chip.
/// Up/Down move between rows, Enter picks. A disabled row is dimmed and inert.</summary>
internal sealed class MenuRow : PressableControl
{
    private static readonly Font RowFont = new("Segoe UI", 9f);
    private readonly int _indent;

    public MenuRow(string text, bool enabled, int indent, Action onPick) : base(text, Size.Empty, onPick)
    {
        Text = text;
        _indent = indent;
        BackColor = Theme.Surface;
        AccessibleRole = AccessibleRole.MenuItem;
        ArrowKeysMoveFocus = true;
        SetPressable(enabled);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        PaintChip(e.Graphics, Theme.Surface);
        TextRenderer.DrawText(e.Graphics, Text, RowFont, new Rectangle(_indent, 0, Width - _indent, Height),
            Pressable ? Theme.Hi : Theme.Disabled,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
    }
}
