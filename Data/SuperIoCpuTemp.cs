using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;

namespace HwMonitor;

/// <summary>
/// Best-effort CPU package-temperature fallback for Nuvoton NCT6796D-family
/// Super I/O chips (e.g. NCT6796D/DR on AMD X570 boards such as the ASRock
/// X570 Steel Legend).
///
/// On some boards the CPU package temperature is exposed ONLY through the
/// Super I/O chip, and the hardware library's own one-shot detection can fail
/// to latch it -- leaving a blank CPU reading even though HWMonitor / HWiNFO
/// show a value on the very same machine. This class reads that sensor
/// directly, but ONLY as a pure fallback:
///
///   * it is consulted only when no other CPU temperature is available
///     (a vendor or motherboard reading always wins);
///   * it reuses the library's own low-level I/O helper (via reflection) so we
///     never reimplement raw port access;
///   * it validates the chip, the Nuvoton vendor ID, and a sane temperature
///     range before trusting anything (it never fabricates a number); and
///   * it never throws into the UI.
///
/// The protocol mirrors the library's driver exactly: config-mode chip probe,
/// SMBus base discovery on the hardware-monitor LDN, Nuvoton vendor check,
/// then the CPUTIN decode (primary and alternate registers).
///
/// DiagnosticReport() runs the same probe once more and returns a plain-English
/// step-by-step trace of exactly where it succeeds or fails (plus which
/// monitoring tools are running -- a very common cause of blank readings), so
/// a non-technical user can share that text and we can pinpoint the failure.
/// </summary>
internal static class SuperIoCpuTemp
{
    // ---- NCT6796D-family CPUTIN register map (from the library's driver) ----
    private const ushort CpuReg = 117;          // CPUTIN integer register
    private const ushort CpuHalfReg = 118;      // CPUTIN half-degree register
    private const int CpuHalfBit = 7;           // bit used for the 0.5 fraction
    private const ushort CpuAltReg = 1169;      // CPUTIN alternate (signed byte)
    private const ushort VendorHigh = 32847;    // 0x8037
    private const ushort VendorLow = 79;        // 0x004F
    private const int NuvotonVendorId = 0x5CA3; // 23715
    private const byte LdnHardwareMonitor = 11; // LDN 0x0B
    private const int ChipNct6796Family = 0xD4; // chip ID 212
    // NCT6686D (rev 64/65) sits in the 0xD4 range but uses a different SMBus
    // (busy-wait) protocol, so we deliberately skip it.
    private static readonly int[] RejectRevisions = { 64, 65 };

    // ---- I/O register ports to probe, in order (0x2E then 0x4E) ----
    private static readonly ushort[] RegisterPorts = { 0x2E, 0x4E };

    // ---- Throttling: probe at most once every ~2 seconds ----
    private const double CacheSeconds = 2.0;
    private static readonly object Gate = new object();
    private static double? Cached;
    private static DateTime LastProbeUtc = DateTime.MinValue;

    /// <summary>
    /// Returns the CPU temperature in Celsius if a Nuvoton Super I/O chip reports a
    /// sane value, otherwise null. Cheap to call (probes at most once per ~2 s) and
    /// guaranteed not to throw.
    /// </summary>
    public static double? TryReadCelsius()
    {
        if ((DateTime.UtcNow - LastProbeUtc).TotalSeconds < CacheSeconds)
            return Cached;

        lock (Gate)
        {
            if ((DateTime.UtcNow - LastProbeUtc).TotalSeconds < CacheSeconds)
                return Cached;

            double? result;
            try
            {
                result = Probe(out _);
            }
            catch
            {
                result = null; // never let an I/O problem reach the UI
            }

            Cached = result;
            LastProbeUtc = DateTime.UtcNow;
            return result;
        }
    }

    /// <summary>
    /// One-shot, human-readable diagnostic used by the "Export Sensor Report" button.
    /// Forces a fresh probe (ignoring the live throttle) and reports, step by step,
    /// exactly where the read succeeds or fails, plus which monitoring tools are
    /// running (a very common cause of blank Super I/O readings).
    /// </summary>
    public static string DiagnosticReport()
    {
        lock (Gate)
        {
            double? result;
            string trace;
            try
            {
                result = Probe(out trace);
            }
            catch (Exception ex)
            {
                result = null;
                trace = "  unexpected error: " + ex.Message + "\n";
            }

            var sb = new StringBuilder();
            sb.AppendLine("Super I/O CPU-temperature fallback (Nuvoton NCT6796 family)");
            sb.AppendLine("==========================================================");
            sb.AppendLine("Monitoring tools running now:  " + RunningMonitoringTools());
            sb.AppendLine();
            sb.Append(trace);
            sb.AppendLine("Result: " + (result.HasValue
                ? result.Value.ToString("0.0", CultureInfo.InvariantCulture) + " C   <- reading obtained"
                : "no usable value   <- this is why the CPU card is blank"));
            sb.AppendLine();
            return sb.ToString();
        }
    }

    private static double? Probe(out string trace)
    {
        var h = Handles.Instance;
        var sb = new StringBuilder();

        if (!h.Ok)
        {
            trace = "  [blocked] the low-level I/O helper could not be found inside the hardware library.\n"
                  + "            Missing: " + Handles.MissingList() + "\n"
                  + "            This is an app/library issue, not a sensor problem.\n";
            return null;
        }

        foreach (ushort regPort in RegisterPorts)
        {
            object? port = null;
            double? val = null;
            bool ok = false;

            try
            {
                port = h.Constructor!.Invoke(null, new object[] { regPort, (ushort)(regPort + 1) });
                sb.Append($"  config port 0x{regPort:X2}:\n");

                // 1. Enter Winbond / Nuvoton / Fintek configuration mode.
                h.Enter!.Invoke(port, null);

                // 2. Read the chip ID / revision (config-mode registers 0x20 / 0x21).
                int chipId = Convert.ToInt32(h.ReadByte!.Invoke(port, new object[] { (byte)0x20 }));
                int rev = Convert.ToInt32(h.ReadByte!.Invoke(port, new object[] { (byte)0x21 }));
                sb.Append($"    chip ID 0x{chipId:X2} (want 0xD4), revision 0x{rev:X2}\n");

                if (chipId != ChipNct6796Family)
                {
                    sb.Append("      -> not an NCT6796-family chip on this port\n");
                    h.Exit!.Invoke(port, null);
                    continue;
                }
                if (Array.IndexOf(RejectRevisions, rev) >= 0)
                {
                    sb.Append("      -> NCT6686D uses a different bus protocol; skipping\n");
                    h.Exit!.Invoke(port, null);
                    continue;
                }

                // 3. Discover the SMBus base address on the hardware-monitor LDN.
                h.FindBars!.Invoke(port, null);
                h.Select!.Invoke(port, new object[] { LdnHardwareMonitor });

                ushort baseA = Convert.ToUInt16(h.ReadWord!.Invoke(port, new object[] { (byte)0x60 }));
                Thread.Sleep(1);
                ushort baseB = Convert.ToUInt16(h.ReadWord!.Invoke(port, new object[] { (byte)0x60 }));
                sb.Append($"    SMBus base read 0x{baseA:X4}, re-read 0x{baseB:X4} "
                      + (baseA == baseB ? "(stable)" : "(UNSTABLE)") + "\n");

                // 4. Release the Nuvoton I/O-space lock, then leave configuration mode.
                h.DisableLock!.Invoke(port, null);
                h.Exit!.Invoke(port, null);

                // 5-7. Try candidate base addresses (normalized first, then the raw
                //      value in case the low-bit convention differs) and accept the
                //      first one that yields a sane CPUTIN reading.
                var candidates = new List<ushort>();
                foreach (ushort cand in new[] { NormalizeBase(baseA), NormalizeBase(baseB), baseA, baseB })
                    if (IsValidBase(cand) && !candidates.Contains(cand))
                        candidates.Add(cand);

                foreach (ushort cand in candidates)
                {
                    if (TrySmbus(port, cand, h, sb, out var v) && v.HasValue)
                    {
                        val = v;
                        ok = true;
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                sb.Append("    -> error while probing: " + ex.Message + "\n");
                try { h.Exit?.Invoke(port, null); } catch { /* best effort */ }
            }
            finally
            {
                if (port != null)
                {
                    try { h.Close!.Invoke(port, null); } catch { /* best effort */ }
                }
            }

            if (ok)
            {
                trace = sb.ToString();
                return val;
            }
        }

        if (sb.Length == 0)
            sb.Append("  (no Super I/O configuration port was probed)\n");
        trace = sb.ToString();
        return null;
    }

    // The library masks the low 3 bits when they read 5; keep both the masked and
    // raw values as candidates so an unusual base convention cannot cost us a reading.
    private static ushort NormalizeBase(ushort raw)
    {
        ushort b = raw;
        if ((b & 7) == 5)
            b = (ushort)(b & 0xFFF8);
        return b;
    }

    private static bool IsValidBase(ushort b) => b >= 256 && (b & 0xF007) == 0;

    // Attempts one SMBus read against a candidate base address, logging each step.
    // Tries both vendor byte orders. Returns true (and sets value) when a sane
    // CPUTIN value was obtained.
    private static bool TrySmbus(object? port, ushort baseAddr, Handles h, StringBuilder log, out double? value)
    {
        value = null;

        if (!IsValidBase(baseAddr))
        {
            log.Append($"    base 0x{baseAddr:X4} -> fails the SMBus address mask; not usable\n");
            return false;
        }

        // Confirm this is really a Nuvoton chip before trusting any value.
        int vendorA = (SmbusRead(port, baseAddr, VendorHigh, h) << 8) | SmbusRead(port, baseAddr, VendorLow, h);
        int vendorB = (SmbusRead(port, baseAddr, VendorLow, h) << 8) | SmbusRead(port, baseAddr, VendorHigh, h);
        bool vendorOk = vendorA == NuvotonVendorId || vendorB == NuvotonVendorId;
        log.Append($"    base 0x{baseAddr:X4} -> Nuvoton vendor 0x{vendorA:X4} / 0x{vendorB:X4} "
              + (vendorOk ? "(match)" : "(want 0x5CA3 - no match)") + "\n");

        if (!vendorOk)
            return false;

        // Primary CPUTIN reading: 0.5 * (reg117 << 1 | bit7(reg118)).
        int r117 = SmbusRead(port, baseAddr, CpuReg, h);
        int r118 = SmbusRead(port, baseAddr, CpuHalfReg, h);
        int raw = ((sbyte)r117) << 1;
        raw |= (r118 >> CpuHalfBit) & 1;
        double primary = 0.5 * raw;

        // Alternate CPUTIN reading: signed byte at register 1169.
        int r1169 = SmbusRead(port, baseAddr, CpuAltReg, h);
        double alternate = (sbyte)r1169;

        log.Append($"    CPUTIN primary   reg117=0x{r117:X2} reg118=0x{r118:X2} -> {primary:0.0} C\n");
        log.Append($"    CPUTIN alternate reg1169=0x{r1169:X2} -> {alternate:0.0} C\n");

        if (InSaneRange(primary))
        {
            value = primary;
            log.Append($"      -> using {primary:0.0} C\n");
            return true;
        }
        if (alternate > 0 && alternate <= 125)
        {
            value = alternate;
            log.Append($"      -> using {alternate:0.0} C\n");
            return true;
        }
        log.Append("      -> readings outside the sane range; rejecting this base\n");
        return false;
    }

    // SMBus byte read, exactly as the library does for this chip family:
    //   write (base+5)=0x4E, write (base+6)=hi, write (base+5)=lo, read (base+6)
    private static int SmbusRead(object? port, ushort baseAddr, ushort reg, Handles h)
    {
        byte hi = (byte)(reg >> 8);
        byte lo = (byte)(reg & 0xFF);
        h.WriteIoPort!.Invoke(port, new object[] { (ushort)(baseAddr + 5), (byte)0x4E });
        h.WriteIoPort!.Invoke(port, new object[] { (ushort)(baseAddr + 6), hi });
        h.WriteIoPort!.Invoke(port, new object[] { (ushort)(baseAddr + 5), lo });
        return Convert.ToInt32(h.ReadIoPort!.Invoke(port, new object[] { (ushort)(baseAddr + 6) }));
    }

    private static bool InSaneRange(double celsius) => celsius > -55 && celsius <= 125;

    // Lists monitoring utilities that also drive the same Super I/O chip -- a very
    // common reason the fallback sees no data (I/O contention). Diagnostics only.
    private static string RunningMonitoringTools()
    {
        string[] names =
        {
            "HWMonitor", "HWiNFO", "HWiNFO64", "LibreHardwareMonitor", "AIDA64",
            "AIDA64 Extreme", "AIDA64 Engineer", "CoreTemp", "OpenHardwareMonitor",
            "OpenHardwareMonitor64", "SpeedFan", "MSIAfterburner"
        };

        var found = new List<string>();
        try
        {
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    string n = p.ProcessName;
                    foreach (var name in names)
                    {
                        if (n.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            found.Add(n + ".exe");
                            break;
                        }
                    }
                }
                finally { p.Dispose(); }
            }
        }
        catch { /* best effort -- a failure here is not critical */ }

        return found.Any() ? string.Join(", ", found.Distinct().OrderBy(x => x)) : "(none detected)";
    }

    // Caches the reflection handles for the library's internal LpcPort so we
    // reflect only once. We deliberately do NOT write raw I/O ourselves -- we
    // drive the library's own (PawnIo-backed) helper, which keeps the native
    // port access consistent with the rest of the app.
    private sealed class Handles
    {
        public bool Ok;
        public ConstructorInfo? Constructor;
        public MethodInfo? Enter, Exit, ReadByte, ReadWord, FindBars, Select, DisableLock, Close, ReadIoPort, WriteIoPort;

        internal static readonly Handles Instance = Load();

        private static Handles Load()
        {
            var h = new Handles();
            try
            {
                var asm = typeof(LibreHardwareMonitor.Hardware.Computer).Assembly;
                var t = asm.GetType("LibreHardwareMonitor.Hardware.Motherboard.Lpc.LpcPort");
                if (t == null)
                    return h;

                h.Constructor = t.GetConstructor(new[] { typeof(ushort), typeof(ushort) });
                h.Enter = t.GetMethod("WinbondNuvotonFintekEnter");
                h.Exit = t.GetMethod("WinbondNuvotonFintekExit");
                h.ReadByte = t.GetMethod("ReadByte", new[] { typeof(byte) });
                h.ReadWord = t.GetMethod("ReadWord", new[] { typeof(byte) });
                h.FindBars = t.GetMethod("FindBars");
                h.Select = t.GetMethod("Select", new[] { typeof(byte) });
                h.DisableLock = t.GetMethod("NuvotonDisableIOSpaceLock");
                h.Close = t.GetMethod("Close");
                h.ReadIoPort = t.GetMethod("ReadIoPort", new[] { typeof(ushort) });
                h.WriteIoPort = t.GetMethod("WriteIoPort", new[] { typeof(ushort), typeof(byte) });

                h.Ok = h.Constructor != null && h.Enter != null && h.Exit != null &&
                       h.ReadByte != null && h.ReadWord != null && h.FindBars != null &&
                       h.Select != null && h.DisableLock != null && h.Close != null &&
                       h.ReadIoPort != null && h.WriteIoPort != null;
            }
            catch
            {
                h.Ok = false;
            }

            return h;
        }

        internal static string MissingList()
        {
            var h = Instance;
            var missing = new List<string>();
            if (h.Constructor == null) missing.Add("Constructor");
            if (h.Enter == null) missing.Add("Enter");
            if (h.Exit == null) missing.Add("Exit");
            if (h.ReadByte == null) missing.Add("ReadByte");
            if (h.ReadWord == null) missing.Add("ReadWord");
            if (h.FindBars == null) missing.Add("FindBars");
            if (h.Select == null) missing.Add("Select");
            if (h.DisableLock == null) missing.Add("DisableLock");
            if (h.Close == null) missing.Add("Close");
            if (h.ReadIoPort == null) missing.Add("ReadIoPort");
            if (h.WriteIoPort == null) missing.Add("WriteIoPort");
            return missing.Count == 0 ? "(all present)" : string.Join(", ", missing);
        }
    }
}