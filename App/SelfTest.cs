using System;
using System.Collections.Generic;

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
        HybridTiers();
        HybridClocks();
        Percentages();
        Movement();
        DriveNames();
        DevicePicks();
        RamLocators();
        SettingsPersistence();
        SettingsDefaults();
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

    // ---- MainForm.CountFasterTier ------------------------------------------
    // Hybrid classification for CPUs with one sensor per core (Arrow Lake and
    // friends): sorted ascending per-core clocks, count the faster tier after
    // the biggest relative jump. Guards must hold at idle (flat array) and for
    // tiny core counts.

    private static void HybridTiers()
    {
        Console.WriteLine();
        Console.WriteLine("[hybrid tiers]");

        // Flat idle array -> no tier gap -> 0 (divider hidden).
        var flat = new float[8];
        Array.Fill(flat, 4500f);
        Check("flat 8-core idle -> 0", MainForm.CountFasterTier(flat, 8) == 0);

        // Tiny arrays are guarded (count < 4).
        var tiny = new float[] { 100f, 9000f, 100f, 9000f };
        Check("count < 4 -> 0", MainForm.CountFasterTier(tiny, 2) == 0);

        // Classic hybrid: 8 E-cores at 800 MHz + 12 P-cores at 5000 MHz, ascending.
        var hybrid = new float[20];
        for (int i = 0; i < 8; i++) hybrid[i] = 800f;
        for (int i = 8; i < 20; i++) hybrid[i] = 5000f;
        Check("8E+12P hybrid -> 12", MainForm.CountFasterTier(hybrid, 20) == 12);

        // 2E + 18P (e.g. small hybrid laptop part).
        var hybrid2 = new float[20];
        for (int i = 0; i < 2; i++) hybrid2[i] = 800f;
        for (int i = 2; i < 20; i++) hybrid2[i] = 5000f;
        Check("2E+18P hybrid -> 18", MainForm.CountFasterTier(hybrid2, 20) == 18);

        // Within-tier spread only (no gap above the 1.08 ratio) -> 0.
        var spread = new float[8];
        for (int i = 0; i < 8; i++) spread[i] = 4400f + i * 20f; // ~0.4% spread
        Check("uniform-with-spread -> 0", MainForm.CountFasterTier(spread, 8) == 0);

        // Zeros/degenerate input must not throw or produce nonsense.
        var zeros = new float[8];
        Check("all zeros -> 0", MainForm.CountFasterTier(zeros, 8) == 0);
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
}
