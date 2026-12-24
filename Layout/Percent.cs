namespace HwMonitor;

/// <summary>
/// The one place a 0..100 sensor percentage becomes the 0..1 fraction every gauge in the
/// app draws (rings, bars, core strip, heat colours). Gauges take fractions; sensors
/// report percentages. Converting here keeps that boundary in a single definition.
/// </summary>
internal static class Percent
{
    internal static float ToFraction(double percent) => (float)Math.Clamp(percent / 100.0, 0.0, 1.0);
}
