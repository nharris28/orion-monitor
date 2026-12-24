using System;
using System.Collections.Generic;
using LibreHardwareMonitor.Hardware;

namespace HwMonitor;

/// <summary>
/// Automated regression harness, run with: OrionMonitor.exe --selftest
///
/// Runs pure-logic checks that need no hardware, no window and no elevation, and
/// prints one PASS/FAIL line per check. Exit code 0 = all green, 1 = failures.
/// The CI workflow (.github/workflows/build.yml) runs this after every push, so
/// a logic regression fails the build before anyone downloads an installer.
///
/// Scope rule: only test PURE functions here — inputs in, result out, no WinForms,
/// no sensors, no registry. Anything that touches hardware belongs in the manual
/// --dump gate instead. Every fixture below pins a real-world shape observed on
/// a real machine; when a friend reports a parsing bug, add their string as a
/// fixture and it can never regress silently.
/// </summary>
internal static class SelfTest
{
    private static int _pass, _fail;

    public static int Run()
    {
        Console.WriteLine("Orion Monitor self-test");
        Console.WriteLine("=======================");
        VersionTags();
        CoreIndexes();
        HybridClocks();
        SensorFamilies();
        Percentages();
        Movement();
        DriveNames();
        DevicePicks();
        RamLocators();
        SettingsPersistence();
        SettingsDefaults();
        Alerts();
        UpdatePace();
        Sessions();
        Console.WriteLine();
        Console.WriteLine($"{_pass} passed, {_fail} failed");
        return _fail == 0 ? 0 : 1;
    }

    private static void Check(string name, bool ok, string detail = "")
    {
        if (ok) { _pass++; Console.WriteLine($"PASS  {name}"); }
        else { _fail++; Console.WriteLine($"FAIL  {name}" + (detail.Length > 0 ? $"  ({detail})" : "")); }
    }

    // ---- UpdateChecker.ParseVersion / Compare -------------------------------
    // The updater compares GitHub release tags against the running assembly
    // version. A misparse here means a wrong "you are up to date" or an
    // update loop. Malformed components are currently coerced to 0 by design
    // (lenient, never blocks an update); these tests pin that contract.

    private static void VersionTags()
    {
        Console.WriteLine();
        Console.WriteLine("[version tags]");

        void Tag(string input, int? major, int? minor, int? build)
        {
            var v = UpdateChecker.ParseVersion(input);
            bool ok = major is null
                ? v is null
                : v is not null && v.Major == major && v.Minor == minor && v.Build == build;
            Check($"ParseVersion(\"{input}\")", ok, v?.ToString() ?? "null");
        }

        Tag("v1.7.8", 1, 7, 8);      // standard GitHub tag
        Tag("1.7.8", 1, 7, 8);       // tag without the v
        Tag("V1.7.8", 1, 7, 8);      // uppercase V
        Tag("  v1.2.3  ", 1, 2, 3);  // stray whitespace
        Tag("v1.7", 1, 7, 0);        // two-component tag -> build 0
        Tag("v1", 1, 0, 0);          // one-component tag
        Tag("v1.x.3", 1, 0, 3);      // malformed component coerced to 0 (documented lenient contract)
        Tag("v1.7.8.1", null, null, null); // four components -> rejected
        // Lenient contract: a single non-numeric component coerces to 0.0.0 rather
        // than rejecting (never blocks an update); pinned here so a future hardening
        // of ParseVersion updates this test deliberately.

        var empty = UpdateChecker.ParseVersion("");
        Check("ParseVersion(\"\") -> 0.0.0 (lenient)", empty is { Major: 0, Minor: 0, Build: 0 }, empty?.ToString() ?? "null");

        // Compare drives the update prompt; sign errors would loop or suppress updates.
        var a = UpdateChecker.ParseVersion("v1.7.8")!;
        var b = UpdateChecker.ParseVersion("v1.7.9")!;
        var same = UpdateChecker.ParseVersion("1.7.8")!;
        Check("Compare older < newer", UpdateChecker.Compare(a, b) < 0);
        Check("Compare equal == 0", UpdateChecker.Compare(a, same) == 0);
        Check("Compare newer > older", UpdateChecker.Compare(b, a) > 0);
        var majorJump = UpdateChecker.ParseVersion("v2.0.0")!;
        Check("Compare major bump", UpdateChecker.Compare(a, majorJump) < 0);
    }

    // ---- MainForm.ParseCoreIndex ------------------------------------------
    // Per-core sensor naming varies by vendor AND generation: "Core #0" (older
    // Intel), "Core 3", "Thread #12", Arrow Lake's "Core Ultra" (must NOT
    // parse). Miscounts here corrupt the P/E split on the Clock card.

    private static void CoreIndexes()
    {
        Console.WriteLine();
        Console.WriteLine("[core indexes]");

        void Idx(string name, int expected)
        {
            int got = MainForm.ParseCoreIndex(name);
            Check($"ParseCoreIndex(\"{name}\") = {expected}", got == expected, $"got {got}");
        }

        Idx("Core #0", 0);
        Idx("Core #15", 15);
        Idx("Core 3", 3);
        Idx("Thread #12", 12);
        Idx("core #7", 7);            // case-insensitive
        Idx("THREAD #2", 2);
        Idx("CPU Package", -1);       // aggregate sensor
        Idx("Bus Speed", -1);         // aggregate
        Idx("GPU Core", -1);          // keyword present but no trailing index
        Idx("Core Ultra 7 265K", -1); // Arrow Lake naming must not fake an index
        Idx("", -1);
    }

    // ---- P/E clock averages --------------------------------------------------
    // Real i7-14700K naming: clocks are "P-Core #1..8" and "E-Core #1..12", each group
    // numbered from 1. Merging same-numbered P- and E-cores once left the E average
    // covering only 4 of the 12 E-cores.

    private static void HybridClocks()
    {
        Console.WriteLine();
        Console.WriteLine("[hybrid clocks]");

        Check("P-Core and E-Core #1 have different keys", MainForm.CoreKey("P-Core #1") != MainForm.CoreKey("E-Core #1"));
        Check("load names keep their number", MainForm.CoreKey("CPU Core #9") == 9);
        Check("aggregate stays -1", MainForm.CoreKey("CPU Core Max") == -1);

        // E-cores 1-8 run at 3000 and 9-12 at 4000, so averaging only 9-12 would give 4000.
        var keys = new int[20];
        var clocks = new float[20];
        int n = 0;
        for (int i = 12; i >= 1; i--) { keys[n] = MainForm.CoreKey($"E-Core #{i}"); clocks[n++] = i <= 8 ? 3000f : 4000f; }
        for (int i = 1; i <= 8; i++) { keys[n] = MainForm.CoreKey($"P-Core #{i}"); clocks[n++] = 5500f; }

        var (distinct, _, max, _) = MainForm.SummarizeCores(keys, clocks, n);
        int p = MainForm.NamedPCores(keys, distinct);
        var (pAvg, eAvg) = MainForm.TierAverages(clocks, distinct, p);
        Check("14700K: 20 cores, 8 of them P", distinct == 20 && p == 8, $"{distinct}, {p}");
        Check("14700K: P average", Math.Abs(pAvg - 5500) < 0.5 && max == 5500, $"{pAvg}");
        Check("14700K: E average covers all 12", Math.Abs(eAvg - (8 * 3000 + 4 * 4000) / 12.0) < 0.5, $"{eAvg}");

        var plain = new[] { 1, 2, 3, 4 };
        Check("unlabelled cores -> no named split", MainForm.NamedPCores(plain, 4) == 0);

        // Load: two threads on a P-core share one bar, showing the busier thread.
        var loadKeys = new[] { MainForm.CoreKey("CPU Core #1 Thread #1"), MainForm.CoreKey("CPU Core #1 Thread #2"), MainForm.CoreKey("CPU Core #9") };
        var loads = new[] { 26f, 3f, 7f };
        var (cores, threaded, _, _) = MainForm.SummarizeCores(loadKeys, loads, 3);
        Check("threads merge into cores", cores == 2 && threaded == 1 && loads[0] == 26f && loads[1] == 7f);
    }

    private static void Percentages()
    {
        Console.WriteLine();
        Console.WriteLine("[percent to gauge]");
        // Core loads once reached the strip unscaled, so 1% drew as a full red bar.
        Check("1% -> 0.01", Math.Abs(Percent.ToFraction(1) - 0.01f) < 1e-6);
        Check("50% -> 0.5", Percent.ToFraction(50) == 0.5f);
        Check("clamped to 0..1", Percent.ToFraction(-5) == 0f && Percent.ToFraction(140) == 1f);
    }

    private static void Movement()
    {
        Console.WriteLine();
        Console.WriteLine("[movement]");

        // Runs a bar 0 -> 1 for `seconds` at a frame rate; returns where it ends and its biggest step.
        static (float end, float step, bool overshoot) Run(int fps, double seconds)
        {
            float v = 0, vel = 0, biggest = 0; bool over = false;
            for (int i = 0; i < fps * seconds; i++)
            {
                float next = Motion.Glide(v, 1f, ref vel, 1f / fps);
                biggest = Math.Max(biggest, next - v);
                over |= next > 1.0001f || next < v - 0.0001f;
                v = next;
            }
            return (v, biggest, over);
        }

        var fast = Run(60, 0.5);
        var slow = Run(30, 0.5);
        Check("same position at 30 and 60 fps", Math.Abs(fast.end - slow.end) < 0.02, $"{slow.end:0.000} vs {fast.end:0.000}");
        Check("no overshoot, never moves backwards", !Run(60, 3).overshoot && !Run(20, 3).overshoot);
        Check("no visible jump (under 5% a frame)", fast.step < 0.05f, $"{fast.step:0.000}");
        Check("arrives before the next reading matters", Run(60, 1.0).end > 0.95f, $"{Run(60, 1.0).end:0.000}");
    }

    private static void DriveNames()
    {
        Console.WriteLine();
        Console.WriteLine("[drive names]");
        void Name(string raw, string expected) => Check($"CleanName(\"{raw}\") = {expected}", DriveSelector.CleanName(raw) == expected, DriveSelector.CleanName(raw));
        Name("Samsung SSD 990 PRO 4TB", "Samsung SSD 990 PRO 4TB"); // the brand must survive
        Name("C: Samsung SSD 870 EVO", "Samsung SSD 870 EVO");
        Name("Disk 0 WD Blue", "WD Blue");
        Name("", "drive");
    }

    private static void DevicePicks()
    {
        Console.WriteLine();
        Console.WriteLine("[remembered devices]");
        var list = new List<string> { "A|0", "B|1", "B|2" };
        string First(string? key) => DeviceList.Promote(list, key, d => d)[0];
        Check("exact match wins between identical models", First("B|2") == "B|2");
        Check("falls back to the name when the id moved", First("B|7") == "B|1");
        Check("missing device keeps the default", First("Z|0") == "A|0");
        Check("no preference keeps the default", First(null) == "A|0");
        DeviceList.Promote(list, 2);
        Check("source list is never edited", list[0] == "A|0" && list.Count == 3);
    }

    // ---- RamSlots.ChannelLabel ---------------------------------------------
    // Firmware Device Locator shapes differ per board brand; the friend's
    // Gigabyte Z390 reports "ChannelA-DIMM0" style strings. A regression here
    // is exactly the "slots didn't relabel" bug report we fixed in 1.7.6.

    private static void RamLocators()
    {
        Console.WriteLine();
        Console.WriteLine("[RAM locators]");

        void Label(string? input, string? expected)
        {
            var got = RamSlots.ChannelLabel(input);
            Check($"ChannelLabel({input ?? "null"}) = {expected ?? "null"}", got == expected, got ?? "null");
        }

        Label("ChannelA-DIMM0", "A1");   // Gigabyte style, 0-based firmware slot
        Label("ChannelB-DIMM1", "B2");
        Label("ChannelA_DIMM0", "A1");   // underscore variant
        Label("Channel A DIMM 0", "A1"); // spaced variant
        Label("channela-dimm0", "A1");   // case-insensitive
        Label("Controller0-DIMM0", "A1"); // ControllerN style -> A1
        Label("Controller1-DIMM3", "B4");
        Label("", null);
        Label(null, null);
        Label("Bank 0", null);            // unknown shape -> caller falls back verbatim
        Label("DIMM 0", null);            // no Channel/Controller prefix -> null
    }

    // ---- Settings persistence ------------------------------------------------
    // The Doc round-trip must survive corrupt, empty and wrong-typed JSON
    // without throwing — settings corruption has to degrade to defaults, never
    // crash at startup. (External review 1.7.2/1.7.3 flagged this path.)

    private static void SettingsPersistence()
    {
        Console.WriteLine();
        Console.WriteLine("[settings persistence]");

        var doc = new Settings.Doc
        {
            version = Settings.CurrentVersion,
            tempUnit = "F",
            ioWindow = 60,
            netWindow = 120,
            trayGpuMode = 2,
            alwaysOnTop = true,
            windowBounds = "0,0,900,640",
        };
        doc.names["cpu"] = "My CPU";
        doc.cardOrder.Add("clock");
        doc.externalGpus.Add("RTX 5070");

        var round = Settings.ParseDocForTest(Settings.WriteDocForTest(doc));
        Check("round-trip non-null", round is not null);
        if (round is not null)
        {
            Check("round-trip preserves values",
                round.version == doc.version && round.tempUnit == "F" &&
                round.ioWindow == 60 && round.netWindow == 120 &&
                round.trayGpuMode == 2 && round.alwaysOnTop &&
                round.windowBounds == "0,0,900,640" &&
                round.names["cpu"] == "My CPU" &&
                round.cardOrder.Count == 1 && round.externalGpus.Count == 1);
        }

        Check("corrupt JSON -> null", Settings.ParseDocForTest("{not json at all") is null);
        Check("empty string -> null", Settings.ParseDocForTest("") is null);
        Check("wrong-typed fields -> null", Settings.ParseDocForTest(@"{""version"":""x""}") is null);

        var partial = Settings.ParseDocForTest("{}");
        Check("empty object -> defaults, no throw", partial is not null && partial.version == Settings.CurrentVersion);
    }

    private static void SettingsDefaults()
    {
        Console.WriteLine();
        Console.WriteLine("[settings defaults]");
        var d = Settings.Sanitize(new Settings.Doc { ioWindow = 9999, netWindow = 1, tempUnit = "X", trayCpuMode = 7, trayGpuMode = -1, cardOrder = new() { "nope" } });
        var fresh = new Settings.Doc();
        Check("bad values fall back to the defaults", d.ioWindow == fresh.ioWindow && d.netWindow == fresh.netWindow &&
            d.tempUnit == fresh.tempUnit && d.trayCpuMode == fresh.trayCpuMode && d.trayGpuMode == fresh.trayGpuMode && d.cardOrder.Count == 0);
        Check("good values are kept", Settings.Sanitize(new Settings.Doc { ioWindow = 60, tempUnit = "F" }) is { ioWindow: 60, tempUnit: "F" });
        Check("default graph length is one of the shortcuts", Array.IndexOf(Settings.GraphPresetsSec, fresh.ioWindow) >= 0);
        var devices = new Settings.Doc { cardDevices = new() { "", "RTX 5070|/gpu/1" } };
        Check("CPU clock view defaults to detailed and round-trips",
            fresh.cpuClocksDetailed && Settings.ParseDocForTest("{}")!.cpuClocksDetailed &&
            !Settings.ParseDocForTest(Settings.WriteDocForTest(new Settings.Doc { cpuClocksDetailed = false }))!.cpuClocksDetailed);
        Check("layout ignores which digits are showing", UiLayout.WidestDigits("5.60 GHz") == UiLayout.WidestDigits("1.23 GHz"));
        Check("card devices round-trip", Settings.ParseDocForTest(Settings.WriteDocForTest(devices))?.cardDevices[1] == "RTX 5070|/gpu/1");
    }

    // ---- alerts ---------------------------------------------------------------
    // The clock is passed in, so whole minutes are simulated in one loop.

    private static void Alerts()
    {
        Console.WriteLine();
        Console.WriteLine("[alerts]");
        AlertMetric Find(string id) => Array.Find(AlertMetric.All, m => m.Id == id)!;
        var load = Find("cpu.load");
        var rule = new AlertRule { on = true, limit = 90, seconds = 60 };

        // Feeds one value per second and returns the seconds at which the alert fired.
        static List<int> Play(AlertMetric metric, AlertRule rule, int seconds, Func<int, double?> value)
        {
            var engine = new AlertEngine();
            var fired = new List<int>();
            for (int t = 0; t <= seconds; t++)
                if (value(t) is double v && engine.Observe(metric, rule, "device", v, t)) fired.Add(t);
            return fired;
        }
        void Fires(string name, AlertMetric metric, int seconds, Func<int, double?> value, params int[] expected)
        {
            var got = Play(metric, rule with { limit = metric == load ? 90 : 10 }, seconds, value);
            Check(name, got.SequenceEqual(expected), string.Join(",", got));
        }

        Fires("fires once, at the end of the time set", load, 1000, t => 95, 60);
        Fires("exactly at the limit counts", load, 70, t => 90, 60);
        Fires("one dip restarts the count", load, 100, t => t == 30 ? 50 : 95, 91);
        Fires("short spikes never fire", load, 600, t => t % 60 < 50 ? 100 : 20);
        Fires("hovering at the limit doesn't repeat", load, 2000, t => t % 100 < 80 ? 91 : 88, 60);
        Fires("fires again after a real recovery", load, 700, t => t is > 200 and < 400 ? 40 : 95, 60, 460);
        Fires("not again within the quiet time", load, 370, t => t is > 100 and < 110 ? 40 : 95, 60, 360);
        Fires("a gap in readings restarts the count", load, 130, t => t is > 30 and < 60 ? null : 95, 120);
        Fires("'or lower' alerts work the other way round", Find("health.life"), 100, t => 8, 60);
        Fires("'or lower' stays quiet above the limit", Find("health.life"), 100, t => 98);

        var engine = new AlertEngine();
        bool any = false;
        for (int t = 0; t < 200; t++) any |= engine.Observe(load, rule, t % 2 == 0 ? "a" : "b", t % 2 == 0 ? 95 : 20, t);
        Check("devices are timed separately", any);

        Check("ids are unique", AlertMetric.All.Select(m => m.Id).Distinct().Count() == AlertMetric.All.Length);
        Check("defaults are off and in range", AlertMetric.All.All(m => !m.DefaultRule().on && m.Clamp(m.DefaultRule()) == m.DefaultRule()));

        var saved = new Settings.Doc();
        saved.alerts["cpu.load"] = rule;
        saved.alerts["gpu.temp"] = new AlertRule { on = true, limit = 9999, seconds = 0 };
        saved.alerts["gone"] = rule;
        saved.alerts["ram.load"] = null!;
        var back = Settings.Sanitize(Settings.ParseDocForTest(Settings.WriteDocForTest(saved))!).alerts;
        Check("alerts round-trip", back["cpu.load"] == rule);
        Check("saved alerts are cleaned up", back.Count == 2 && back["gpu.temp"] is { on: true, limit: 120, seconds: AlertMetric.MinSec });
        Check("settings from before alerts load", Settings.Sanitize(Settings.ParseDocForTest("{}")!).alerts.Count == 0
            && Settings.Sanitize(Settings.ParseDocForTest(@"{""alerts"":null}")!).alerts.Count == 0);
    }

    // ---- readings per hardware family -----------------------------------------
    // Sensor names as the library reports them; the NVIDIA and Intel values are from a real
    // sensor report (i7-14700K, RTX 4080 SUPER, RTX 5070).

    private static void SensorFamilies()
    {
        Console.WriteLine();
        Console.WriteLine("[readings per hardware family]");
        const SensorType T = SensorType.Temperature, V = SensorType.Voltage, P = SensorType.Power, L = SensorType.Load;
        static SensorValue[] S(params (SensorType type, string name, double value)[] sensors) =>
            Array.ConvertAll(sensors, s => new SensorValue(s.type, s.name, (float)s.value));
        void Cpu(string name, CpuReading expected, params (SensorType, string, double)[] sensors) =>
            Check(name, CpuReading.From(S(sensors)) == expected, CpuReading.From(S(sensors)).ToString());
        void Gpu(string name, GpuReading expected, params (SensorType, string, double)[] sensors) =>
            Check(name, GpuReading.From(S(sensors)) == expected, GpuReading.From(S(sensors)).ToString());

        Cpu("Intel hybrid", new(60, 64, 52, false, 1.25, 80, 6),
            (T, "P-Core #1", 64), (T, "P-Core #1 Distance to TjMax", 36), (T, "E-Core #1", 50), (T, "Core Max", 64), (T, "Core Average", 52), (T, "CPU Package", 60),
            (V, "CPU Core", 1.25), (V, "P-Core #1", 1.5), (P, "CPU Package", 80), (P, "CPU Cores", 60), (P, "CPU Memory", 5), (P, "CPU Platform", 140),
            (L, "CPU Total", 6), (L, "CPU Core Max", 48), (L, "CPU Core #1 Thread #1", 32));
        Cpu("Intel without a package sensor", new(47, 47, 0, false, 0, 0, 0), (T, "CPU Core #1", 45), (T, "CPU Core #2", 47));
        Cpu("Ryzen 7 1800X: the offset sensor is ignored", new(50, 0, 0, false, 0.875, 30, 9),
            (T, "Core (Tctl)", 70), (T, "Core (Tdie)", 50), (V, "Core (SVI2 TFN)", 0.875), (V, "SoC (SVI2 TFN)", 1.125), (V, "Core #1 VID", 1.375),
            (P, "Package", 30), (P, "Core #1 (SMU)", 9), (L, "CPU Total", 9));
        Cpu("Ryzen with two chiplets", new(62, 66, 60, true, 1.25, 90, 40),
            (T, "Core (Tctl/Tdie)", 62), (T, "CCD1 (Tdie)", 66), (T, "CCD2 (Tdie)", 54), (T, "CCDs Max (Tdie)", 66), (T, "CCDs Average (Tdie)", 60),
            (V, "VDDCR SoC", 1.375), (V, "Core #1 VID", 1.25), (P, "Package", 90), (L, "CPU Total", 40));
        Cpu("Ryzen APU with per-core sensors", new(55, 57, 0, false, 0, 15, 0), (T, "Core (Tctl/Tdie)", 55), (T, "Core #1", 57), (T, "Core #2", 53), (V, "GFX", 0.75), (P, "Package", 15));
        Cpu("AMD FX and Phenom", new(48, 48, 0, false, 1.25, 0, 0), (T, "CPU Cores", 48), (V, "CPU Cores", 1.25), (V, "Northbridge", 1.5));

        Gpu("RTX 4080 SUPER: hot spot isn't the memory", new(30, 36.78125, 34, 0.875, 3),
            (T, "GPU Core", 30), (T, "GPU Hot Spot", 36.78125), (T, "GPU Memory Junction", 34), (V, "GPU Core Voltage", 0.875), (V, "12VHPWR Pin 1", 12), (L, "GPU Core", 3), (L, "D3D 3D", 8), (L, "GPU Memory", 88));
        Gpu("RTX 5070: no hot spot reported", new(27, 0, 30, 0, 0), (T, "GPU Core", 27), (T, "GPU Memory Junction", 30), (L, "GPU Core", 0));
        Gpu("Radeon: core, not the hotter memory", new(55, 70, 84, 0.75, 20),
            (T, "GPU Core", 55), (T, "GPU Memory", 84), (T, "GPU VR SoC", 60), (T, "GPU Hot Spot", 70), (V, "GPU Core", 0.75), (V, "GPU Memory", 1.375), (V, "GPU SoC", 1), (L, "GPU Core", 20));
        Gpu("Intel Arc", new(50, 0, 62, 1, 33), (T, "GPU Core", 50), (T, "GPU Memory", 62), (V, "GPU Core", 1), (V, "GPU Memory", 1.25), (L, "GPU Core", 33), (L, "GPU Render/Compute", 30));
        Gpu("Intel integrated: 3D load", new(0, 0, 0, 0, 25), (L, "D3D 3D", 25), (L, "D3D Video Decode", 80));
        Gpu("no load sensor is unknown, not 0%", new(40, 0, 0, 0, null), (T, "GPU Core", 40));

        var board = BoardReading.From(S((T, "CPU PWM", 70), (T, "PCH CPU", 60), (T, "CPU", 44), (T, "Agent 0 DIMM 0", 39), (T, "Agent 0 DIMM 1", 41), (V, "CPU Core", 1.2)));
        Check("motherboard CPU and memory temperatures", board == new BoardReading(44, 41), board.ToString());
        Check("unconnected motherboard inputs are ignored", BoardReading.From(S((T, "CPU", 127), (T, "CPU", -55), (T, "Temperature #1", 30))) == default);
    }

    // ---- update speed and graph time ------------------------------------------

    private static void UpdatePace()
    {
        Console.WriteLine();
        Console.WriteLine("[update speed]");
        Check("automatic follows the power source", Pace.Seconds(UpdateSpeed.Automatic, false) == Pace.FullSec && Pace.Seconds(UpdateSpeed.Automatic, true) == Pace.SavingSec);
        Check("a fixed choice ignores it", Pace.Seconds(UpdateSpeed.Full, true) == Pace.FullSec && Pace.Seconds(UpdateSpeed.Saving, false) == Pace.SavingSec);
        Check("unknown saved speed becomes automatic", Settings.Sanitize(new Settings.Doc { updateSpeed = (UpdateSpeed)9 }).updateSpeed == UpdateSpeed.Automatic);

        // Total samples after readings at these times.
        static int Total(IEnumerable<double> times) { var c = new SampleClock(); return times.Sum(c.Due); }
        static IEnumerable<double> Every(double step, double end) { for (double t = 0; t <= end; t += step) yield return 50 + t; }
        Check("graphs keep time at one reading a second", Total(Every(1, 300)) == 301);
        Check("graphs keep time at one reading every 3 s", Total(Every(3, 300)) == 301);
        Check("late timers don't add up", Total(Every(1.015, 609)) is >= 609 and <= 611);
        Check("showing a reading again records nothing", Total(new[] { 50, 51, 51.1, 51.2, 52 }) == 3);
        Check("a long sleep isn't filled in", Total(new double[] { 50, 51, 4000, 4001 }) == 4);

        Check("drive speed can be read without its health", DriveReads.CanSplit);
    }

    // ---- session reports --------------------------------------------------------

    private static void Sessions()
    {
        Console.WriteLine();
        Console.WriteLine("[session reports]");
        AlertMetric Find(string id) => Array.Find(AlertMetric.All, m => m.Id == id)!;
        var temp = Find("cpu.temp");
        var power = Find(AlertMetric.TotalPowerId);
        var clock = new DateTime(2026, 12, 24, 17, 0, 0);

        // Plays a session: one poll per entry of times, with a temperature and a power for each.
        SessionReport? Play(IEnumerable<double> times, Func<double, double> heat, double watts = 360)
        {
            var rec = new SessionRecorder();
            rec.Start(clock);
            foreach (double t in times)
                rec.Add(new[] { (temp, new AlertReading("CPU", "CPU", heat(t)), 85.0), (power, new AlertReading("PC", "PC", watts), 600.0) }, 1000 + t, clock.AddSeconds(t), "Test CPU");
            return rec.Stop();
        }
        static IEnumerable<double> Every(double step, double end) { for (double t = 0; t <= end; t += step) yield return t; }

        var hour = Play(Every(1, 3600), t => t == 1800 ? 90 : 60)!;
        var heat = hour.series[0];
        Check("length and energy", hour.seconds == 3600 && Math.Abs(hour.energyWh - 360) < 0.01, $"{hour.seconds} s, {hour.energyWh} Wh");
        Check("peak and when it happened", heat.peak == 90 && heat.peakAt == 1800);
        Check("average and time at the limit", Math.Abs(heat.average - (60 + 30 / 3600.0)) < 0.001 && heat.pastLimit == 1);
        Check("long sessions keep few points and never lose a peak", heat.points.Count <= SessionRecorder.MaxPoints && heat.points.Max() == 90, heat.points.Count.ToString());
        Check("points still span the whole session", Math.Abs(heat.points.Count * hour.slotSeconds - hour.seconds) <= hour.slotSeconds);

        var slow = Play(Every(3, 3600), t => 60)!;
        Check("reading every 3 s gives the same totals", slow.seconds == 3600 && Math.Abs(slow.energyWh - 360) < 0.01 && !slow.series[0].points.Any(float.IsNaN));
        var slept = Play(new double[] { 0, 1, 2, 5000, 5001, 5002 }, t => 50)!;
        Check("sleep isn't counted", slept.seconds == 4 && slept.series[0].seconds == 4, slept.seconds.ToString());
        Check("nothing measured gives no report", Play(Array.Empty<double>(), t => 0) is null && Play(new double[] { 0 }, t => 50) is null);

        var saved = SessionStore.Read(SessionStore.Write(hour));
        Check("sessions round-trip", saved is not null && saved.series.Count == 2 && saved.series[0].peak == 90 && saved.started == hour.started);
        Check("damaged sessions are refused", SessionStore.Read("{") is null && SessionStore.Read("{}") is null && SessionStore.Read("null") is null);
        Check("times read naturally", ReportPage.Length(6120) == "1 h 42 min" && ReportPage.Length(3599) == "1 h 0 min" && ReportPage.Length(40) == "40 s" && ReportPage.At(2830) == "47:10" && ReportPage.At(3725) == "1:02:05");
        Check("graph scales", ReportPage.Scale(power, new[] { hour.series[1] }) == (0, 400) && ReportPage.Scale(temp, new[] { heat }) is { low: 50, high: >= 90 and <= 110 }, ReportPage.Scale(temp, new[] { heat }).ToString());

        // The file must say exactly where each of its objects starts, or readers reject it.
        string pdf = System.Text.Encoding.Latin1.GetString(ReportPdf.Write(hour));
        int index = int.Parse(pdf[(pdf.LastIndexOf("startxref", StringComparison.Ordinal) + 10)..].Split('\n')[0]);
        var entries = pdf[index..].Split('\n').Skip(3).TakeWhile(l => l.EndsWith(" n ")).ToList();
        Check("the PDF's index is right", entries.Count >= 7 && entries.Select((l, i) => pdf.AsSpan(int.Parse(l[..10])).StartsWith($"{i + 1} 0 obj")).All(ok => ok));
    }
}
