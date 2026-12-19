using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>
/// Central registry for help-mode tooltips — the feature behind the header's "?" button.
///
/// While help mode is OFF (the default), every control registered here carries no tooltip,
/// so the interface stays as clean as the user left it. When help mode is ON, each
/// registered control shows a short description on hover: what the glyph is, what the
/// ring gauge measures, what the temperature bar's scale means, etc.
///
/// Ownership rule (compartmentalization): each card registers its own elements from its
/// own constructor, so description text lives next to the code that draws the element.
/// Controls removed at runtime (the card X button) clean themselves out of the registry
/// via their Disposed event, so it can never grow without bound.
///
/// Two flavours of tooltip live here:
///   Register(...) — mode-gated: only visible while help mode is on.
///   SetTip(...)   — always-on, independent of the mode. Used for the "?" button
///                   itself, whose purpose must be discoverable before help mode
///                   is ever turned on.
/// </summary>
internal static class HelpTips
{
    private static readonly Dictionary<Control, string> _texts = new();
    private static readonly ToolTip _tip = new() { AutomaticDelay = 400 };
    private static bool _enabled;

    /// <summary>True while help mode is on.</summary>
    internal static bool Enabled => _enabled;

    /// <summary>Registers a description that only appears while help mode is on.</summary>
    internal static void Register(Control c, string text)
    {
        if (c is null || string.IsNullOrWhiteSpace(text)) return;
        _texts[c] = text;
        Apply(c, _enabled);
        // Cards are removed at runtime; forget the entry when the control goes away
        // so the registry can't accumulate stale references.
        c.Disposed += (s, e) => _texts.Remove(c);
    }

    /// <summary>Registers an always-on tooltip (independent of help mode).</summary>
    internal static void SetTip(Control c, string text)
    {
        if (c is null || string.IsNullOrWhiteSpace(text)) return;
        try { _tip.SetToolTip(c, text); } catch { /* disposed control mid-teardown */ }
    }

    internal static void Toggle() => SetEnabled(!_enabled);

    internal static void SetEnabled(bool on)
    {
        if (_enabled == on) return;
        _enabled = on;
        // Snapshot: a Disposed handler could otherwise mutate the dictionary mid-enumeration.
        foreach (var c in _texts.Keys.ToArray()) Apply(c, on);
    }

    private static void Apply(Control c, bool on)
    {
        try
        {
            if (on && _texts.TryGetValue(c, out var text)) _tip.SetToolTip(c, text);
            else if (!on) _tip.SetToolTip(c, null);
        }
        catch { /* disposed control mid-teardown */ }
    }
}