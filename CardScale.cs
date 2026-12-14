using System.Collections.Generic;
using System.Drawing;

namespace HwMonitor;

/// <summary>
/// Proportional card scaling: card interiors (text, glyph, ring, bar) are authored
/// for a 360x210 design size and scale with the card's actual size, so resizing the
/// window fills the cards instead of leaving dead space.
/// </summary>
internal static class CardScale
{
    internal const float DesignW = 360f;
    internal const float DesignH = 210f;
    internal const float MinS = 0.6f;
    internal const float MaxS = 5f;   // effectively unclamped for real window sizes: content always fills the card

    /// <summary>Scale factor for a card of the given size (average of the width/height ratios).</summary>
    internal static float Factor(int w, int h)
    {
        if (w <= 0 || h <= 0) return 1f;
        float s = (w / DesignW + h / DesignH) / 2f;
        return Math.Clamp(s, MinS, MaxS);
    }

    /// <summary>Length helper: scales a design-space length by the card factor.</summary>
    internal static int L(float v, float s) => Math.Max(1, (int)Math.Round(v * s));
}

/// <summary>
/// One cached font set per scale step, so continuous resizing does not allocate
/// (and leak) a new set of fonts per pixel. Scale steps are rounded to 0.1.
/// </summary>
internal static class ScaledFonts
{
    internal sealed class Set
    {
        public Font Title { get; init; } = null!;
        public Font Big { get; init; } = null!;
        public Font Sub { get; init; } = null!;
    }

    private static readonly Dictionary<float, Set> _cache = new();

    internal static Set Get(float s)
    {
        float key = (float)Math.Round(s, 1);
        if (!_cache.TryGetValue(key, out var set))
        {
            set = new Set
            {
                Title = new Font("Segoe UI", 8f * key),
                Big = new Font(Theme.LightFace, 30f * key),
                Sub = new Font("Segoe UI", 9f * key)
            };
            _cache[key] = set;
            if (_cache.Count > 12)
            {
                // Evict WITHOUT disposing: live controls may still hold references to
                // evicted fonts until their next layout pass, and disposing them mid-
                // resize could throw ObjectDisposedException during paint. The cache
                // stays bounded (<= 12 sets), so memory remains negligible and the
                // GC/finalizers reclaim the evicted font handles.
                _cache.Clear();
                _cache[key] = set;
            }
        }
        return set;
    }
}
