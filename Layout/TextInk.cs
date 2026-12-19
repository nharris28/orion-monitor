using System.Drawing;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>
/// Measures where a string's INK (the pixels a person actually sees) sits inside
/// the font's text cell, so layout can anchor to the visual bottom of text rather
/// than to the font's cell box. A WinForms text cell includes leading and
/// descender space below the baseline; treating the cell bottom as the text bottom
/// leaves a few dead pixels between the numbers and anything they are aligned to
/// (this is what made the RAM used/total line float above the DIMM glyph).
/// Results are cached per (font, character pattern) — measuring once, reusing forever.
/// </summary>
internal static class TextInk
{
    private static readonly Dictionary<string, int> _gapBelow = new();

    /// <summary>Number of empty pixel rows between the string's ink bottom and the
    /// bottom of its text cell (the cell's leading + descender space). Measured by
    /// actually rendering the string and scanning the pixels — never estimated.</summary>
    internal static int GapBelowInk(string text, Font font)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        string key = PatternKey(text) + "|" + FontKey(font);
        if (_gapBelow.TryGetValue(key, out int gap)) return gap;

        gap = MeasureGap(text, font);
        // Guard against unbounded growth in very long sessions: the variety of
        // character patterns is small, but a runaway table is never worth it.
        if (_gapBelow.Count >= 512) _gapBelow.Clear();
        _gapBelow[key] = gap;
        return gap;
    }

    /// <summary>Collapses a string to its character-class pattern (digits, letters,
    /// symbols) so every numeric readout like "31.2 / 63.8 GB" shares one cache
    /// entry instead of one per value.</summary>
    private static string PatternKey(string text)
    {
        var chars = new char[text.Length];
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            chars[i] = char.IsDigit(c) ? '0'
                     : char.IsUpper(c) ? 'A'
                     : char.IsLower(c) ? 'a'
                     : c;
        }
        return new string(chars);
    }

    private static string FontKey(Font f) =>
        string.Join("|", f.FontFamily.Name, f.SizeInPoints.ToString("0.##"),
                      (int)f.Style, (int)f.Unit);

    private static int MeasureGap(string text, Font font)
    {
        var size = TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.NoPadding);
        int h = Math.Max(1, size.Height);
        using var bmp = new Bitmap(Math.Max(1, size.Width), h);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Black);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            g.TextContrast = 0;
            // DrawText with NoPadding fills the cell; the scan below finds the ink.
            TextRenderer.DrawText(g, text, font, new Rectangle(0, 0, bmp.Width, h),
                                  Color.White, Color.Black, TextFormatFlags.NoPadding);
        }
        // Scan from the bottom up for the first row with visible ink.
        for (int y = h - 1; y >= 0; y--)
        {
            for (int x = 0; x < bmp.Width; x++)
            {
                if (bmp.GetPixel(x, y).R > 40) return h - 1 - y; // empty rows below the ink
            }
        }
        return 0; // no ink found at all — nothing to anchor
    }
}