using System.Drawing;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>
/// One cached font set per scale step for the Options tab, so continuous resizing does not
/// allocate (and leak) a new font per pixel. Scale steps are rounded to 0.02 and the oldest
/// sets are evicted once the cache grows past 10.
/// </summary>
internal static class OptionsFonts
{
    internal sealed class Set
    {
        public Font Hint { get; init; } = null!;
    }

    private static readonly Dictionary<float, Set> _cache = new();

    // Fonts keyed by exact point size (for width-fitted text). Bounded like the scale cache.
    private static readonly Dictionary<float, Font> _fontByPt = new();
    private static readonly Dictionary<float, Font> _boldByPt = new();

    // Windows sizes point-based text by the main display's scaling, while a window is laid out
    // for the monitor it is on. With mixed scaling the two differ, so text is corrected here.
    private static readonly float SystemScale = ReadSystemScale();
    private static float ReadSystemScale()
    {
        using var g = Graphics.FromHwnd(IntPtr.Zero);
        return g.DpiY / 96f;
    }

    /// <summary>The factor for point sizes that makes text match a layout drawn at <paramref name="uiScale"/>.</summary>
    internal static float TextScale(float uiScale) => uiScale / SystemScale;

    internal static Font GetFont(float pt, bool bold)
    {
        var cache = bold ? _boldByPt : _fontByPt;
        float key = (float)Math.Round(pt, 2);
        if (!cache.TryGetValue(key, out var f))
        {
            f = bold ? new Font("Segoe UI", key, FontStyle.Bold) : new Font("Segoe UI", key);
            cache[key] = f;
            if (cache.Count > 24)
            {
                // Evict WITHOUT disposing: live controls may still reference evicted fonts
                // until their next layout pass. The cache stays bounded, so handles are
                // reclaimed by the GC/finalizers without risking ObjectDisposedException.
                cache.Clear();
                cache[key] = f;
            }
        }
        return f;
    }

    /// <summary>
    /// Returns a cached Segoe UI font whose rendered width fits <paramref name="maxWidth"/> px.
    /// Starts at <paramref name="basePt"/> and steps down 0.25 pt at a time, never below
    /// 6 pt (legibility floor). This keeps option text (hints and buttons) fully visible
    /// at every window width instead of clipping mid-word.
    /// </summary>
    internal static Font FitFont(string text, float basePt, int maxWidth, bool bold)
    {
        if (maxWidth <= 0 || string.IsNullOrEmpty(text)) return GetFont(basePt, bold);
        float pt = basePt;
        while (pt > 6f && TextRenderer.MeasureText(text, GetFont(pt, bold)).Width > maxWidth)
            pt -= 0.25f;
        return GetFont(Math.Max(6f, pt), bold);
    }

    internal static Set Get(float s)
    {
        float key = (float)Math.Round(s, 2);
        if (!_cache.TryGetValue(key, out var set))
        {
            set = new Set
            {
                Hint = new Font("Segoe UI", 8.5f * key)
            };
            _cache[key] = set;
            if (_cache.Count > 10)
            {
                // Evict WITHOUT disposing: live controls may still hold references to
                // evicted fonts until their next layout pass, and disposing them mid-
                // resize could throw ObjectDisposedException during paint. The cache
                // stays bounded (<= 10 sets), so memory remains negligible and the
                // GC/finalizers reclaim the evicted font handles.
                _cache.Clear();
                _cache[key] = set;
            }
        }
        return set;
    }
}
