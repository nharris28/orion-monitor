using LibreHardwareMonitor.Hardware;

namespace HwMonitor;

/// <summary>
/// Headless sensor dump, used to verify that the sensor engine sees the
/// same hardware as the GUI. Prints one line per sensor and exits.
/// </summary>
internal static class Dump
{
    /// <summary>
    /// Samples the Memory hardware a few times and writes name/type/value lines to <paramref name="file"/>.
    /// Lets us confirm whether RAM temperature sensors are live (values change) or static.
    /// </summary>
    public static void RunMemory(string file)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"started {DateTime.Now:o}");
        try
        {
            var computer = new Computer { IsMemoryEnabled = true };
            try { computer.Open(); sb.AppendLine("computer opened"); }
            catch (Exception oex) { sb.AppendLine("OPEN FAILED: " + oex.Message); }
            try
            {
                sb.AppendLine($"memory devices: {computer.Hardware.Count(h => h.HardwareType == HardwareType.Memory)}");
                int sample = 0;
                const int N = 3;
                foreach (var mem in computer.Hardware.Where(h => h.HardwareType == HardwareType.Memory))
                {
                    for (int i = 0; i < N; i++)
                    {
                        sample++;
                        try { mem.Update(); } catch (Exception ex) { sb.AppendLine("  (update err: " + ex.Message + ")"); }
                        sb.AppendLine($"--- sample {sample} | {mem.Name}");
                        foreach (var s in mem.Sensors.OrderBy(x => x.SensorType).ThenBy(x => x.Name))
                        {
                            string val;
                            try { val = s.Value?.ToString() ?? "n/a"; }
                            catch (Exception ex) { val = $"<error: {ex.Message}>"; }
                            sb.AppendLine($"    {s.SensorType,-13} {s.Name,-40} {val}");
                        }
                        if (i < N - 1) System.Threading.Thread.Sleep(2000);
                    }
                }
                sb.AppendLine("done");
            }
            finally { computer.Close(); }
        }
        catch (Exception ex)
        {
            sb.AppendLine("FATAL: " + ex);
        }
        finally
        {
            try { System.IO.File.WriteAllText(file, sb.ToString()); } catch { }
        }
    }

    public static void Run()
    {
        var computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMemoryEnabled = true,
            IsStorageEnabled = true,
            IsMotherboardEnabled = true,
            IsPsuEnabled = true,
            IsBatteryEnabled = true
        };

        var sb = new System.Text.StringBuilder();
        void Log(string line) { Console.WriteLine(line); sb.AppendLine(line); }
        computer.Open();
        try
        {
            foreach (var hw in computer.Hardware)
            {
                // Isolate each device: one bad sensor must not abort the whole dump.
                try
                {
                    hw.Update();
                }
                catch (Exception ex)
                {
                    Log($"=== {hw.HardwareType} | {hw.Name}  (update failed: {ex.Message})");
                    continue;
                }
                Log($"=== {hw.HardwareType} | {hw.Name}");
                foreach (var c in hw.SubHardware)
                {
                    foreach (var cc in c.SubHardware)
                        Log($"    SUB: {c.HardwareType} | '{c.Name}'  ->  {cc.HardwareType} | '{cc.Name}'");
                    Log($"    SUB: {c.HardwareType} | '{c.Name}'");
                }
                foreach (var s in hw.Sensors.OrderBy(s => s.SensorType).ThenBy(s => s.Name))
                {
                    string val;
                    try { val = s.Value?.ToString() ?? "n/a"; }
                    catch (Exception ex) { val = $"<error: {ex.Message}>"; }
                    Log($"    {s.SensorType,-13} {s.Name,-45} {val}");
                }
            }

            // SMBIOS Type 17 (memory devices): one line per socket the firmware
            // enumerates — the exact strings the RAM card slot map renders. Size
            // 0 = vacant socket per the SMBIOS spec. Isolated: a board that fails
            // SMBIOS access must not abort the rest of the dump.
            try
            {
                var devs = computer.SMBios?.MemoryDevices;
                if (devs is null) Log("=== SMBios MemoryDevices: table unavailable");
                else
                {
                    Log($"=== SMBios MemoryDevices: {devs.Length} socket(s)");
                    for (int i = 0; i < devs.Length; i++)
                    {
                        var d = devs[i];
                        Log($"    [{i}] locator='{d.DeviceLocator}' bank='{d.BankLocator}' sizeMB={d.Size} " +
                            $"speed={d.Speed} cfgSpeed={d.ConfiguredSpeed} mfr='{d.ManufacturerName}' pn='{d.PartNumber}'");
                    }
                }
            }
            catch (Exception ex) { Log($"=== SMBios MemoryDevices: ERROR {ex.Message}"); }
        }
        finally
        {
            computer.Close();
        }
        try { System.IO.File.WriteAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "orion_subdump.txt"), sb.ToString()); }
        catch { }
    }
}
