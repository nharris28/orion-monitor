using System.Net.NetworkInformation;

namespace HwMonitor;

/// <summary>
/// Picks the network adapter in use and measures its download and upload rates. Used by the
/// Network card and by alerts, so both always mean the same adapter and the same numbers.
/// Runs on the poll thread; adapters are re-listed at most every <see cref="ScanMs"/>
/// because listing them is comparatively expensive.
/// </summary>
internal sealed class NetworkSampler
{
    private const int ScanMs = 2000;

    private readonly Dictionary<string, (long rx, long tx, long tick)> _seen = new(StringComparer.OrdinalIgnoreCase);
    private long _lastScan;

    internal NetworkInterface? Selected { get; private set; }
    internal double Download { get; private set; } // bytes per second
    internal double Upload { get; private set; }
    /// <summary>False until two samples exist, so a rate is never made up.</summary>
    internal bool HasRates { get; private set; }

    /// <summary>Takes one sample. True when the adapter list was re-read this time.</summary>
    internal bool Sample()
    {
        long now = Environment.TickCount64;
        bool scan = now - _lastScan >= ScanMs;
        if (scan)
        {
            _lastScan = now;
            Scan();
        }
        Measure(now);
        return scan;
    }

    private void Scan()
    {
        NetworkInterface? best = null;
        bool bestHasGateway = false;
        long bestBytes = -1;
        var liveIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                liveIds.Add(ni.Id);
                bool hasGw = false;
                long bytes = 0;
                try
                {
                    hasGw = ni.GetIPProperties().GatewayAddresses.Count > 0;
                    var st = ni.GetIPv4Statistics();
                    bytes = st.BytesReceived + st.BytesSent;
                }
                catch { /* an adapter that throws on query simply loses the selection vote */ }
                if (best == null || (hasGw && !bestHasGateway) || (hasGw == bestHasGateway && bytes > bestBytes))
                {
                    best = ni; bestHasGateway = hasGw; bestBytes = bytes;
                }
            }
        }
        catch { return; } // listing itself failed: keep the current adapter and its history

        // Compare adapters by Id, NOT by object reference: .NET builds brand-new
        // NetworkInterface objects on every call, so a reference check always says "changed".
        if (!string.Equals(best?.Id ?? "", Selected?.Id ?? "", StringComparison.OrdinalIgnoreCase))
        {
            Selected = best;
            HasRates = false;
            Download = Upload = 0;
        }
        // Drop byte-counter history for adapters that disappeared (VPN connect/disconnect churn).
        foreach (var key in _seen.Keys.ToList())
            if (!liveIds.Contains(key)) _seen.Remove(key);
    }

    private void Measure(long now)
    {
        if (Selected is not { } sel) return;
        long rx, tx;
        try
        {
            var st = sel.GetIPv4Statistics();
            rx = st.BytesReceived;
            tx = st.BytesSent;
        }
        catch { return; } // counter unavailable this tick: keep the previous reading
        if (rx < 0 || tx < 0) return;

        if (_seen.TryGetValue(sel.Id, out var prev))
        {
            double dt = Math.Max(0.25, (now - prev.tick) / 1000.0);
            Download = Math.Max(0, rx - prev.rx) / dt;
            Upload = Math.Max(0, tx - prev.tx) / dt;
            HasRates = true;
        }
        else
        {
            Download = Upload = 0;
            HasRates = false;
        }
        _seen[sel.Id] = (rx, tx, now);
    }
}
