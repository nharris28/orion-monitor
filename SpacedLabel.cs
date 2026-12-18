using System.Drawing;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>
/// Label variant that renders multi-line text with extra pixels between lines.
/// WinForms Label has no line-spacing knob in .NET 8, so this draws each line
/// itself with TextRenderer; the AutoSize metrics are extended to match so nothing
/// clips and the base right-alignment measurement (PreferredWidth) still works.
/// Shared by the health card and the CPU core &amp; clock card.
/// </summary>
internal sealed class SpacedLabel : Label
{
    /// <summary>Extra pixels inserted between rendered lines.</summary>
    public int ExtraLineSpacing { get; set; }

    protected override void OnPaint(PaintEventArgs pe)
    {
        var g = pe.Graphics;
        g.Clear(BackColor);
        if (string.IsNullOrEmpty(Text)) return;
        var lines = Text.Replace("\r\n", "\n").Split('\n');
        int lineH = TextRenderer.MeasureText("Ag", Font, Size.Empty, TextFormatFlags.NoPadding).Height;
        int y = 0;
        foreach (var line in lines)
        {
            if (line.Length > 0)
                TextRenderer.DrawText(g, line, Font, new Point(0, y), ForeColor, BackColor, TextFormatFlags.NoPadding);
            y += lineH + ExtraLineSpacing;
        }
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        var s = base.GetPreferredSize(proposedSize);
        int extraLines = string.IsNullOrEmpty(Text) ? 0 : Text.Split('\n').Length - 1;
        return new Size(s.Width, s.Height + extraLines * Math.Max(0, ExtraLineSpacing));
    }
}