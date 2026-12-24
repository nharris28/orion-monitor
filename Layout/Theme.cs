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
    // Quiet text (titles, hints, captions). At least 4.5:1 contrast on every app surface, the
    // accessibility minimum for small text.
    internal static readonly Color Lo   = Color.FromArgb(0x8C, 0x8C, 0x8C);
    // Controls that can't be used right now. Deliberately fainter than any readable text.
    internal static readonly Color Disabled = Color.FromArgb(0x5E, 0x5E, 0x5E);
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

    // ---- Settings switches (Fluent-style on/off) ----
    // The single accent color for active states (switch-on track). One token so every
    // "this is ON/selected" surface in the app agrees.
    internal static readonly Color Accent = Color.FromArgb(0xE0, 0xA4, 0x58);
    // Accent tinted over Theme.Surface (~25%) — the selected-segment fill. Derived from
    // Accent so "selected" always reads as a quieter cousin of the switch-on accent.
    internal static readonly Color AccentTint = Color.FromArgb(0x4A, 0x3C, 0x2A);
    // Destructive-action token (Restore Defaults): red outline + red label, red-tinted
    // hover fill. DangerTint is derived from Danger with the same ~25%-over-surface mix
    // that produces AccentTint, so the tint relationship stays consistent.
    internal static readonly Color Danger     = Color.FromArgb(0xE0, 0x5C, 0x5C);
    internal static readonly Color DangerTint = Color.FromArgb(0x4E, 0x24, 0x24);
    // The resting (off) track of a ToggleSwitch. Darker than every other grey so the
    // off state reads as "recessed" against the card.
    internal static readonly Color TrackOff = Color.FromArgb(0x3A, 0x3A, 0x3A);
    // Hovered off-track brightens to
    // Theme.Ok — the recessed token darkening further would read as "pressed", not
    // "interactive", so hover feedback here lifts toward the Ok grey.

    internal static readonly FontFamily LightFace = new("Segoe UI Light");
}
