namespace HwMonitor;

/// <summary>The user's choice for how often readings refresh. Saved as its number.</summary>
internal enum UpdateSpeed { Automatic, Full, Saving }

/// <summary>How often the sensors are read.</summary>
internal static class Pace
{
    internal const int FullSec = 1;
    internal const int SavingSec = 3;

    internal static bool OnBattery =>
        System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Offline;

    internal static int Seconds(UpdateSpeed speed, bool onBattery) =>
        speed == UpdateSpeed.Saving || (speed == UpdateSpeed.Automatic && onBattery) ? SavingSec : FullSec;
}

/// <summary>
/// Graphs hold one sample per second. This says how many samples a new reading stands for, so
/// a graph covers the time it says it does however often the sensors are read. (Network, disk
/// and power figures are averages or steady values, so repeating one is a fair picture of the
/// seconds since the last.) Re-showing an old reading counts for none.
/// </summary>
internal sealed class SampleClock
{
    internal const int MaxFillSec = 10; // after a longer pause (sleep), carry on rather than fill it in

    private double _start = double.NegativeInfinity;
    private int _given;

    /// <summary>Samples due at <paramref name="now"/> (seconds). Counts from a fixed start, so
    /// small timer delays never add up.</summary>
    internal int Due(double now)
    {
        int due = double.IsInfinity(_start) ? MaxFillSec + 1 : (int)Math.Round(now - _start) + 1 - _given;
        if (due > MaxFillSec)
        {
            _start = now;
            _given = 1;
            return 1;
        }
        due = Math.Max(0, due);
        _given += due;
        return due;
    }
}
