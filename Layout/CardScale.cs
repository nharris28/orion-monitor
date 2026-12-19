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
    private static readonly Dictionary<float, Font> _bigCache = new();
    private static readonly Dictionary<float, Font> _subCache = new();

    /// <summary>
    /// Shrinks a cached display font so its real pixel height fits in maxPx, without ever
    /// going below 10px. Used when a card is too short (wide-and-short cards) for the
    /// preferred 30pt temperature / 9pt sub fonts — the glyphs stay crisp because only
    /// discrete sizes are ever created and each is cached once.
    /// </summary>
    private static Font FitCached(Dictionary<float, Font> cache, Font reference, float maxPx)
    {
        if (maxPx >= reference.Height) return reference;
        if (maxPx < 10f) maxPx = 10f;
        float pt = reference.SizeInPoints * maxPx / reference.Height;
        return AtPt(cache, reference, pt);
    }

    /// <summary>
    /// Returns a cached font at the given point size (quantized to 0.5pt steps, same
    /// typeface as the reference). Sizes are cached, so continuous resizing never
    /// allocates a new font per pixel. The 4pt floor is an emergency legibility limit
    /// only used by UiLayout.FitSubStack when a card is too short for anything larger.
    /// </summary>
    private static Font AtPt(Dictionary<float, Font> cache, Font reference, float pt)
    {
        float key = (float)Math.Floor(pt * 2f) / 2f;
        if (key >= reference.SizeInPoints) return reference;
        if (key < 4f) key = 4f;
        float ck = key * 1000f + (reference.FontFamily == Theme.LightFace ? 0f : 1f);
        if (!cache.TryGetValue(ck, out var fnt))
        {
            fnt = new Font(reference.FontFamily, key);
            cache[ck] = fnt;
            if (cache.Count > 24)
            {
                // Same non-disposing eviction policy as the main set cache: live controls
                // may still reference evicted fonts until their next layout pass.
                cache.Clear();
                cache[ck] = fnt;
            }
        }
        return fnt;
    }

    internal static Font BigFit(Font reference, float maxPx) => FitCached(_bigCache, reference, maxPx);
    internal static Font SubFit(Font reference, float maxPx) => FitCached(_subCache, reference, maxPx);
    internal static Font SubAtPt(Font reference, float pt) => AtPt(_subCache, reference, pt);

    internal static Set Get(float s)
    {
        float key = (float)Math.Round(s, 1);
        if (!_cache.TryGetValue(key, out var set))
        {
            set = new Set
            {
                Title = new Font("Segoe UI", 8f * key),
                Big = new Font(Theme.LightFace, Theme.BigTempPt * key),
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
