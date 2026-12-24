using LibreHardwareMonitor.Hardware;

namespace HwMonitor;

/// <summary>One live sensor value. The readings below are worked out from plain lists of
/// these, so every CPU and GPU family can be checked in the self-test without the hardware.
/// Sensors that report nothing are left out, never passed on as 0.</summary>
internal readonly record struct SensorValue(SensorType Type, string Name, float Value)
{
    internal static IEnumerable<SensorValue> Of(IHardware hardware)
    {
        foreach (var s in hardware.Sensors)
            if (s.Value is float v && float.IsFinite(v)) yield return new(s.SensorType, s.Name ?? "", v);
    }

    internal bool Has(string text) => Name.Contains(text, StringComparison.OrdinalIgnoreCase);
    internal bool HasAny(params string[] texts) => texts.Any(Has);
}

/// <summary>A CPU's headline readings; 0 where the sensor isn't available. Sensor names differ
/// by maker and generation, and the differences live here only:
/// Intel names "CPU Package", "Core Max", "Core Average" and "CPU Core" (voltage).
/// AMD Ryzen names "Core (Tctl/Tdie)", or on early chips "Core (Tdie)" plus "Core (Tctl)",
/// which reads 10-27° high by design; and "CCDn (Tdie)" for each chiplet instead of each core.
/// Older AMD names only "CPU Cores" or "Core #n".</summary>
internal readonly record struct CpuReading(double Temp, double Hottest, double Average, bool PerChiplet, double Volts, double Watts, double Load)
{
    internal static CpuReading From(IEnumerable<SensorValue> sensors)
    {
        double package = 0, coreMax = 0, coreAvg = 0, ccdMax = 0, ccdAvg = 0;
        double volts = 0, coreVolts = 0, packageWatts = 0, coreWatts = 0, load = 0;
        foreach (var s in sensors)
        {
            double v = s.Value;
            bool average = s.HasAny("Average", "Avg");
            switch (s.Type)
            {
                case SensorType.Temperature when s.Has("Distance") || s.Has("(Tctl)"):
                    break;
                case SensorType.Temperature when s.Has("CCD"):
                    if (average) ccdAvg = v; else ccdMax = Math.Max(ccdMax, v);
                    break;
                case SensorType.Temperature when s.HasAny("Package", "Tdie"):
                    package = Math.Max(package, v);
                    break;
                case SensorType.Temperature when s.Has("Core"):
                    if (average) coreAvg = v; else coreMax = Math.Max(coreMax, v);
                    break;

                // The cores' own supply. Not the memory controller, graphics or SoC rails,
                // which can read higher; per-core requests ("VID") only if there's nothing better.
                case SensorType.Voltage when s.Name is "CPU Core" or "CPU Cores" or "Core (SVI2 TFN)" or "VDDCR":
                    volts = Math.Max(volts, v);
                    break;
                case SensorType.Voltage when MainForm.CoreKey(s.Name) >= 0 || s.Name == "Core VIDs":
                    coreVolts = Math.Max(coreVolts, v);
                    break;

                // "CPU Platform" is the whole system on many laptops, so it never counts as the CPU.
                case SensorType.Power when s.Has("Package"):
                    packageWatts = Math.Max(packageWatts, v);
                    break;
                case SensorType.Power when s.Name == "CPU Cores":
                    coreWatts = v;
                    break;

                case SensorType.Load when s.Name is "CPU Total" or "CPU Core": // "CPU Core" alone = a single-core CPU
                    load = v;
                    break;
            }
        }

        bool chiplets = coreMax <= 0 && ccdMax > 0;
        double hottest = chiplets ? ccdMax : coreMax;
        return new(
            package > 0 ? package : hottest, // some CPUs have no package sensor
            hottest,
            chiplets ? ccdAvg : coreAvg,
            chiplets,
            volts > 0 ? volts : coreVolts,
            packageWatts > 0 ? packageWatts : coreWatts,
            load);
    }
}

/// <summary>A GPU's readings; 0 where the sensor isn't available, except load, where 0 is a
/// real value and null means unknown. The only place GPU sensors are told apart: the card, its
/// list, the tray icon and alerts all use it.</summary>
internal readonly record struct GpuReading(double Temp, double HotSpot, double MemoryTemp, double Volts, double? Load)
{
    internal static GpuReading Of(IHardware gpu) => From(SensorValue.Of(gpu));

    internal static GpuReading From(IEnumerable<SensorValue> sensors)
    {
        double core = 0, other = 0, hot = 0, memory = 0, volts = 0;
        double? load = null, load3D = null;
        foreach (var s in sensors)
        {
            double v = s.Value;
            switch (s.Type)
            {
                case SensorType.Temperature when s.HasAny("Hot Spot", "Hotspot"):
                    hot = v;
                    break;
                case SensorType.Temperature when s.Has("Memory"): // includes "GPU Memory Junction"
                    memory = Math.Max(memory, v);
                    break;
                case SensorType.Temperature when s.Name == "GPU Core":
                    core = v;
                    break;
                case SensorType.Temperature when s.Name == "GPU": // an unnamed sensor: better than nothing
                    other = v;
                    break;
                case SensorType.Voltage when s.Name.StartsWith("GPU Core", StringComparison.OrdinalIgnoreCase): // not memory, SoC or the 12 V connector
                    volts = v;
                    break;
                case SensorType.Load when s.Name == "GPU Core":
                    load = v;
                    break;
                case SensorType.Load when s.Name == "D3D 3D": // all that Intel integrated graphics report
                    load3D = Math.Max(load3D ?? 0, v);
                    break;
            }
        }
        return new(core > 0 ? core : other, hot, memory, volts, load ?? load3D);
    }
}

/// <summary>Temperatures from the motherboard's own sensor chips, for PCs whose CPU or memory
/// doesn't report one itself; 0 where there's none. An unconnected input reads an impossible
/// value, so only plausible ones count.</summary>
internal readonly record struct BoardReading(double CpuTemp, double RamTemp)
{
    private const float MinPlausible = 1, MaxPlausible = 115;

    /// <summary>Reads the board's sensor chips now. The board itself never holds sensors: they
    /// belong to the chips under it, which must be refreshed separately.</summary>
    internal static BoardReading Of(IEnumerable<IHardware> hardware)
    {
        var chips = hardware.Where(h => h.HardwareType == HardwareType.Motherboard).SelectMany(b => b.SubHardware).ToList();
        foreach (var chip in chips) chip.Update();
        return From(chips.SelectMany(SensorValue.Of));
    }

    internal static BoardReading From(IEnumerable<SensorValue> sensors)
    {
        double cpu = 0, ram = 0;
        foreach (var s in sensors)
        {
            if (s.Type != SensorType.Temperature || s.Value is < MinPlausible or > MaxPlausible) continue;
            if (s.HasAny("VRM", "MOS", "PWM", "PCH")) continue; // the parts around the CPU, not the CPU
            if (cpu <= 0 && s.Name.StartsWith("CPU", StringComparison.OrdinalIgnoreCase)) cpu = s.Value;
            if (s.HasAny("DIMM", "DRAM", "Memory")) ram = Math.Max(ram, s.Value);
        }
        return new(cpu, ram);
    }
}
