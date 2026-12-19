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
    // ONE hover grey for every interactive chip in the app (icon buttons, padlock,
    // option SegButtons, popup menu items). Previously three shades drifted in;
    // they now share this single token so hovers always look identical.
    internal static readonly Color Hover = Color.FromArgb(0x2E, 0x2E, 0x2E);
    // The "raised surface" grey shared by every elevated element: selected segment
    // fills, core-strip tracks, dropdown faces, popup menu backgrounds. One token so
    // these can never drift apart.
    internal static readonly Color Surface = Color.FromArgb(0x24, 0x24, 0x24);
    // The recessed grey used for text-input backgrounds (rename box, custom windows).
    internal static readonly Color Input   = Color.FromArgb(0x1E, 0x1E, 0x1E);
    // The "inactive glyph" ink shared by EVERY glyph in the app (CPU pen, the embedded
    // RAM/GPU/SSD icon tints, and the network WiFi/Ethernet glyphs). One token so the
    // dormant glyphs can never drift to a different shade again.
    internal static readonly Color GlyphInk = Color.FromArgb(0x8A, 0x8A, 0x8A);

    // The brighter grey used for the P/E core divider lines on the clock card.
    // (Was a bare 0x5A literal in Cards/CoreStrip.cs — DRY rule #2.)
    internal static readonly Color Divider = Color.FromArgb(0x5A, 0x5A, 0x5A);

    // The headline "big temp" readout point size shared by every card. Was a bare
    // 30f literal in five places — DRY rule #2 (single source of truth).
    internal const float BigTempPt = 30f;

    internal static readonly FontFamily LightFace = new("Segoe UI Light");
}
