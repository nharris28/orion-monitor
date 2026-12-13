using System.Drawing;

namespace HwMonitor;

/// <summary>
/// Shared monochrome palette and fonts. Every form, card, and custom control
/// takes its colors from here so the theme has exactly one source of truth.
/// </summary>
internal static class Theme
{
    internal static readonly Color Bg   = Color.FromArgb(0x12, 0x12, 0x12);
    internal static readonly Color Card = Color.FromArgb(0x18, 0x18, 0x18);
    internal static readonly Color Line = Color.FromArgb(0x2A, 0x2A, 0x2A);
    internal static readonly Color Hi   = Color.FromArgb(0xE8, 0xE8, 0xE8);
    internal static readonly Color Md   = Color.FromArgb(0xA8, 0xA8, 0xA8);
    internal static readonly Color Lo   = Color.FromArgb(0x6E, 0x6E, 0x6E);
    internal static readonly Color Ok   = Color.FromArgb(0x4A, 0x4A, 0x4A);

    internal static readonly FontFamily LightFace = new("Segoe UI Light");
}
