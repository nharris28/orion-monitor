using System.Drawing;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>
/// Text on a Settings card: hints, row labels and the words between controls. It draws its
/// own text with <see cref="TextFont"/> (chosen by the layout pass) because Windows also
/// rescales a normal label's font when a window moves between monitors, which would size
/// the text twice.
/// </summary>
internal sealed class OptionLabel : Label
{
    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.WordBreak;

    private Font? _textFont;

    /// <summary>For words between controls: every text the label could show. The layout
    /// reserves the widest, so rows line up in columns.</summary>
    internal string[]? InlineVariants { get; init; }
    internal bool Inline => InlineVariants is not null;

    internal OptionLabel(string text)
    {
        Text = text;
        AutoSize = false;
        ForeColor = Theme.Lo;
        BackColor = Theme.Card;
    }

    internal Font TextFont
    {
        get => _textFont ?? Font;
        set { if (!ReferenceEquals(_textFont, value)) { _textFont = value; Invalidate(); } }
    }

    internal static Size Measure(string text, Font font, int width = int.MaxValue) =>
        TextRenderer.MeasureText(text, font, new Size(width, int.MaxValue), Flags);

    protected override void OnPaint(PaintEventArgs e)
    {
        var area = ClientRectangle;
        int textH = Measure(Text, TextFont, area.Width).Height;
        area.Y += Math.Max(0, (area.Height - textH) / 2);
        TextRenderer.DrawText(e.Graphics, Text, TextFont, area, ForeColor, Flags);
    }
}
