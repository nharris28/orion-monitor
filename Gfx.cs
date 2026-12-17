using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace HwMonitor;

/// <summary>
/// Tiny cache of shared GDI objects. Paint handlers used to allocate a fresh
/// Pen/Brush/StringFormat on every frame (the app animates at ~30 fps), churning
/// GDI handles and adding GC pressure for objects that were always identical.
/// Cached objects live for the process lifetime and must NEVER be disposed by
/// callers — drop any <c>using</c> around the returned objects.
///
/// Cache keys are a small fixed set (theme colours + a few scaled widths), so the
/// dictionaries stay tiny. A cap-and-clear guard bounds them anyway in case a
/// caller ever feeds in a wide colour range (e.g. a heat-map gradient): once a
/// cache overflows we simply drop it and let the GC/finalizer reclaim the old
/// handles — the same non-disposing eviction policy used by the font caches.
/// </summary>
internal static class Gfx
{
    private const int CacheLimit = 64;

    private static readonly Dictionary<Color, SolidBrush> _brushes = new();
    private static readonly Dictionary<(Color, float), Pen> _pens = new();
    private static readonly Dictionary<(Color, float), Pen> _capPens = new();
    private static readonly Dictionary<(Color, float), Pen> _roundPens = new();

    /// <summary>Solid brush for a colour. Never dispose the result.</summary>
    internal static SolidBrush Brush(Color c)
    {
        if (_brushes.Count >= CacheLimit) _brushes.Clear();
        if (!_brushes.TryGetValue(c, out var b))
        {
            b = new SolidBrush(c);
            _brushes[c] = b;
        }
        return b;
    }

    /// <summary>Plain pen (flat caps/joins, the GDI+ default). Never dispose.</summary>
    internal static Pen Pen(Color c, float width)
    {
        if (_pens.Count >= CacheLimit) _pens.Clear();
        var key = (c, width);
        if (!_pens.TryGetValue(key, out var p))
        {
            p = new Pen(c, width);
            _pens[key] = p;
        }
        return p;
    }

    /// <summary>Pen with round caps only (ring gauges, glyph fallbacks). Never dispose.</summary>
    internal static Pen CapPen(Color c, float width)
    {
        if (_capPens.Count >= CacheLimit) _capPens.Clear();
        var key = (c, width);
        if (!_capPens.TryGetValue(key, out var p))
        {
            p = new Pen(c, width) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            _capPens[key] = p;
        }
        return p;
    }

    /// <summary>Pen with round caps and a round join (icon strokes, chevrons). Never dispose.</summary>
    internal static Pen RoundPen(Color c, float width)
    {
        if (_roundPens.Count >= CacheLimit) _roundPens.Clear();
        var key = (c, width);
        if (!_roundPens.TryGetValue(key, out var p))
        {
            p = new Pen(c, width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            _roundPens[key] = p;
        }
        return p;
    }

    /// <summary>Shared centred string format (ring % labels). Never dispose.</summary>
    internal static readonly StringFormat CenterFormat = new()
    { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
}