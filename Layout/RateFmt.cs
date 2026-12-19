namespace HwMonitor;

/// <summary>
/// Single source of truth for scaling byte-rate values (bytes per second) up the
/// 1000-based unit ladder. This ladder was previously re-implemented three times
/// (NetworkCard.RateStr, NetworkCard.NetAxisLabel, DriveSelector.IoRate) —
/// DRY rule #2 (single source of truth). The two formatters below preserve the
/// exact display policies each site used before consolidation, so there is no
/// visible behavior change.
/// </summary>
internal static class RateFmt
{
    private static readonly string[] _units = { "B/s", "KB/s", "MB/s", "GB/s" };

    private static (double Value, int Unit) Scale(double bps)
    {
        double v = bps < 0 ? 0 : bps;
        int u = 0;
        while (v >= 1000 && u < _units.Length - 1) { v /= 1000; u++; }
        return (v, u);
    }

    /// <summary>Readout policy (was NetworkCard.RateStr): zero shows "0 B/s",
    /// sub-KB/s shows a whole number, larger units show one decimal.</summary>
    internal static string Rate(double bps)
    {
        if (bps <= 0) return "0 B/s";
        var (v, u) = Scale(bps);
        return u == 0 ? $"{v:0} {_units[u]}" : $"{v:0.#} {_units[u]}";
    }

    /// <summary>Axis/tick policy (was NetworkCard.NetAxisLabel): zero shows a bare
    /// "0" (the bottom tick must not vanish), otherwise up to two decimals with units.</summary>
    internal static string Axis(double bps)
    {
        if (bps <= 0) return "0";
        var (v, u) = Scale(bps);
        return $"{v:0.##} {_units[u]}";
    }
}
