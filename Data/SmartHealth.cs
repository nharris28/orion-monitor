using System.Text;
using DiskInfoToolkit;
using DiskInfoToolkit.Enums.Interop;

namespace HwMonitor;

/// <summary>How a physical drive is attached, mapped from the storage bus type.</summary>
internal enum DriveBusKind { Unknown, Nvme, Sata, Usb, Ata }

/// <summary>One SMART health snapshot for a physical drive. Any field may be
/// null when the drive/driver does not expose it — nothing is ever fabricated.</summary>
internal sealed class DriveHealthData
{
    public int? HealthPercent;      // 0..100 (drive "life"/percentage-used remaining)
    public long? PowerOnHours;
    public long? PowerCycles;
    public long? HostWritesBytes;   // lifetime host writes
    public bool SmartSupported;     // SMART data was available for this drive
    public DriveBusKind Bus = DriveBusKind.Unknown;
}

/// <summary>One physical drive entry (\\.\PhysicalDriveN). Wraps a live
/// DiskInfoToolkit storage object so refreshes re-query the drive itself.</summary>
internal sealed class PhysicalDrive
{
    public int Number;
    public string Model = "";
    public long SizeBytes;
    public DriveHealthData Health = new();

    private Storage? _source;   // toolkit object for this drive (null when enumeration found nothing)
    private DateTime _healthCachedUtc = DateTime.MinValue;

    public bool HealthFresh => (DateTime.UtcNow - _healthCachedUtc) < DriveReads.HealthEvery;

    internal void Attach(Storage source) => _source = source;

    /// <summary>Re-reads SMART data, at most every <see cref="DriveReads.HealthEvery"/>.
    /// Never touches the disk — every read is an ioctl against the drive.</summary>
    public void RefreshHealth()
    {
        if (HealthFresh) return;
        _healthCachedUtc = DateTime.UtcNow;
        Pull();
    }

    /// <summary>Copies the toolkit's current SMART snapshot into Health. If the
    /// drive vanished (e.g. a USB enclosure was unplugged) the last known values
    /// are kept rather than crashing the refresh loop.</summary>
    private void Pull()
    {
        var src = _source;
        if (src == null) return;
        try { src.Update(); }
        catch { return; }

        var smart = src.Smart;
        var d = Health;
        if (smart == null)
        {
            d.SmartSupported = false;
            return;
        }
        d.SmartSupported = true;
        d.HealthPercent = SmartHealth.LifePercent(smart);

        // Some controllers only fill the "detected" power-on figure (SATA behind
        // certain bridges report Measured = 0), so take whichever is populated.
        long poh = 0;
        if (smart.MeasuredPowerOnHours > 0) poh = (long)smart.MeasuredPowerOnHours;
        else if (smart.DetectedPowerOnHours > 0) poh = (long)smart.DetectedPowerOnHours;
        d.PowerOnHours = poh > 0 ? poh : null;

        d.PowerCycles = smart.PowerOnCount > 0 ? (long)smart.PowerOnCount : null;
        d.HostWritesBytes = smart.HostWrites is ulong w ? (long)(w * 1_000_000_000L) : null;
    }
}

/// <summary>
/// Physical-drive SMART access via DiskInfoToolkit (the same library LibreHardwareMonitor
/// uses for its NVMe temperature sensor). It handles both ATA pass-through and NVMe
/// admin commands internally, works for drives behind USB bridges, and supplies correct
/// model names for every bus type — replacing the hand-rolled ioctl/ATA parsing that
/// failed on newer Windows builds (IOCTL_STORAGE_QUERY_PROPERTY rejected at the OS level).
/// Enumeration happens once per card populate; per-drive refreshes are cached briefly
/// in memory (zero disk writes).
/// </summary>
internal static class SmartHealth
{
    /// <summary>Drive life remaining (0..100), or null when the drive doesn't report it.</summary>
    internal static int? LifePercent(SmartInfo? smart) =>
        smart?.Life is sbyte life && life >= 0 ? Math.Clamp((int)life, 0, 100) : null;

    /// <summary>Returns every physical drive the toolkit can see, with model,
    /// size and bus type filled in. SMART data is read lazily by RefreshHealth().</summary>
    public static List<PhysicalDrive> Enumerate()
    {
        var list = new List<PhysicalDrive>();
        try
        {
            StorageManager.ReloadStorages();
            foreach (var s in StorageManager.Storages)
            {
                var drive = new PhysicalDrive
                {
                    Number = s.DriveNumber,
                    Model = (s.Model ?? "").Trim(),
                    SizeBytes = (long)s.TotalSize,
                };
                drive.Health.Bus = MapBus(s.BusType);
                drive.Attach(s);
                list.Add(drive);
            }
        }
        catch { /* enumeration failure leaves an empty list; the card shows n/a */ }
        return list;
    }

    private static DriveBusKind MapBus(StorageBusType bus) => bus switch
    {
        StorageBusType.BusTypeNvme or StorageBusType.BusTypeNvmeof => DriveBusKind.Nvme,
        StorageBusType.BusTypeSata or StorageBusType.BusTypeAta => DriveBusKind.Sata,
        StorageBusType.BusTypeUsb => DriveBusKind.Usb,
        _ => DriveBusKind.Unknown,
    };

    /// <summary>Headless diagnostic dump (--smartprobe). Writes everything the
    /// toolkit sees for each drive to %LocalAppData%\Orion Monitor\smartprobe.txt.
    /// Requires elevation, like the app itself.</summary>
    public static void Probe()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Orion Monitor SMART probe — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        try
        {
            StorageManager.ReloadStorages();
            sb.AppendLine($"Storages: {StorageManager.Storages.Count}");
            foreach (var s in StorageManager.Storages)
            {
                sb.AppendLine("----");
                sb.AppendLine($"DriveNumber={s.DriveNumber} Model={s.Model} Bus={s.BusType} IsNVMe={s.IsNVMe} IsSSD={s.IsSSD}");
                sb.AppendLine($"Size={s.TotalSize} FW={s.Firmware} SN={s.SerialNumber}");
                var smart = s.Smart;
                if (smart == null) { sb.AppendLine("Smart: null"); continue; }
                sb.AppendLine($"DiskStatus={smart.DiskStatus} Temp={smart.Temperature} Life={smart.Life}");
                sb.AppendLine($"POH measured={smart.MeasuredPowerOnHours} detected={smart.DetectedPowerOnHours} PwrCycles={smart.PowerOnCount}");
                sb.AppendLine($"HostWritesGB={smart.HostWrites} HostReadsGB={smart.HostReads} Wear={smart.WearLevelingCount ?? (int?)null}");
                sb.AppendLine($"SmartAttrs={smart.SmartAttributes?.Count ?? 0}");
            }
        }
        catch (Exception ex)
        {
            sb.AppendLine("probe failed: " + ex.Message);
        }
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Orion Monitor");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "smartprobe.txt"), sb.ToString());
        }
        catch { }
    }
}