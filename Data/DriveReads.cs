using System.Reflection;
using System.Runtime.CompilerServices;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Storage;

namespace HwMonitor;

/// <summary>
/// Refreshes a drive in two parts. Read/write speed is cheap and changes constantly, so it is
/// taken on every poll. Health, temperature and free space ask the drive itself, so they are
/// taken only every <see cref="HealthEvery"/>.
/// The sensor library can only do both at once, so its speed step is called directly. If a
/// future version renames it, everything falls back to the full refresh (and the self-test says so).
/// </summary>
internal static class DriveReads
{
    /// <summary>How long a drive's health and temperature stay fresh, app-wide.</summary>
    internal static readonly TimeSpan HealthEvery = TimeSpan.FromSeconds(10);

    private sealed class LastFull { public long AtMs = long.MinValue / 2; }
    private static readonly ConditionalWeakTable<IHardware, LastFull> _last = new(); // forgets drives that are unplugged

    private static readonly Action<StorageDevice>? _readSpeed = FindSpeedStep();
    internal static bool CanSplit => _readSpeed is not null;

    private static Action<StorageDevice>? FindSpeedStep()
    {
        try
        {
            return typeof(StorageDevice).GetMethod("UpdatePerformanceSensors", BindingFlags.Instance | BindingFlags.NonPublic, Type.EmptyTypes)
                ?.CreateDelegate<Action<StorageDevice>>();
        }
        catch (ArgumentException) { return null; } // same name, different shape
    }

    internal static void Update(IHardware drive)
    {
        var last = _last.GetOrCreateValue(drive);
        long now = Environment.TickCount64;
        if (_readSpeed is not null && drive is StorageDevice device && now - last.AtMs < HealthEvery.TotalMilliseconds)
        {
            _readSpeed(device);
            return;
        }
        last.AtMs = now;
        drive.Update();
    }
}
