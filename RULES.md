# Orion Monitor — Standing Rules (set by Nick)

## Honesty (added 2026-12-15)
- Never lie. Never present fake data. Never create anything under a false pretense or assumption.
- If unsure about a response or directive, ask to clarify — never proceed on a guess presented as fact.
- Never present something based on false or superficial data. When claiming something works or is
  verified, only claim what was actually verified, and say plainly when something was not verified.

## Release / deploy (established earlier)
- Never update the installer, push to GitHub, or bump the version without explicit approval from Nick.
- Nick boots the app from `D:\Orion Monitor` — keep that folder refreshed for local testing.
- Every GitHub release gets a commensurate version bump and a succinct patch-notes section
  (full checklist in RELEASING.md).

## Style (established earlier)
- Rounded/curved corners everywhere, consistent radii across layers; nothing clipped.
- All elements scale with window resize; layouts must hold at every DPI/scale.
- Plain, warm, concise language. Never fabricate sensor data.

## Strict DRY — Don't Repeat Yourself (added 2026-12-19)
1. **Search Before Writing:** Before creating any new function, component, type, constant, or validation
   rule, search the existing codebase for an implementation. In this repo: `Layout/` (theme, fonts, gfx,
   layout math), `Widgets/` (reusable controls), `Data/` (sensors, settings, models), `Cards/`, `App/` partials.
2. **Single Source of Truth:** Never hardcode magic numbers, configuration values, or business rules inline.
   Extract them to a centralized constants/config source (e.g., `Layout/Theme.cs`, `Layout/Fonts.cs`,
   `Data/Settings.cs`) and import from there.
3. **Reuse Over Rewrite:** If an existing helper covers 80% of the requirement, extend or parameterize it
   cleanly rather than writing a duplicate function.
4. **Rule of Three:** Do not abstract prematurely on the first or second occurrence unless it is core business
   logic. If the same logic or pattern appears a third time, stop and refactor it into a shared utility.
5. **Post-Generation Audit:** Before finishing a task, review generated code for duplicated logic across files
   and consolidate them into one authoritative definition.

## Audit Protocol (added 2026-12-21)
Lessons from the external review of v1.7.2 — every finding below was a real bug that survived my
previous visual-only audits. These are standing checks for every bug sweep:
1. **State lifecycle across cycles:** When reusing buffers/counters for performance, verify every
   counter is reset at the start of each cycle. A bug that only manifests over successive polling
   cycles is invisible to single-frame screenshot QA — trace the data across at least 3 cycles.
2. **Interop contracts:** Never hand-write a native struct layout from assumption. Verify field
   ordering, sizes, and calling conventions against the Microsoft docs before trusting it. If a
   managed fallback exists, it silently masks broken native code — delete the broken native path
   rather than leave dead code that will rot.
3. **Fallback masking is a blind spot:** If a managed fallback works, QA passes, and no one ever
   verifies the primary path, the primary path can stay broken for the app's entire life. Any time
   a fallback is added, the primary path must be verified independently at least once (diagnostic
   log or direct test).
4. **Shutdown races:** Any background task touching shared hardware/API state must be cancelled and
   drained before resources are closed. Cancellation should be wired at every user-initiated exit
   point (form close, tray exit, new download replacing an old one), not just one.
   IMPLEMENTED 2026-12-21: sensor engine lifecycle (`_shuttingDown` flag + `_pollTask` drain in
   `OnFormClosing`) — see MainForm.Data.cs / MainForm.cs.
5. **No infinite waits:** Never ship `Timeout.Infinite` on a user-initiated network operation
   without a cancellation path. Prefer a generous finite ceiling plus explicit cancellation.
6. **Honesty extends to docs:** Every outbound network connection the app makes must be disclosed in
   the README privacy section, even when benign (connectivity probe, update check).

## Audit Protocol II — added 2026-12-21 after the v1.7.3 review
The v1.7.3 audit was high quality; every HIGH/MEDIUM claim I checked was real, including two misses
in my own same-day fixes. New standing checks:
7. **Verify a mitigation covers the WHOLE failure window, not its first phase.** `HttpClient.Timeout`
   silently stops applying once the response headers arrive when using
   `HttpCompletionOption.ResponseHeadersRead` — the stream-read loop runs uncovered. Any timeout,
   guard, or retry I add must be traced end-to-end through the actual operation (connect → headers →
   body → completion) and provably cover every phase. When a finite deadline is needed for a
   streaming operation, use a linked `CancellationTokenSource` + `CancelAfter` around the whole
   sequence, and distinguish a timeout from a user cancellation in the catch blocks.
8. **Guard polarity is a first-class bug class.** A condition like `if (!IsDisposed && x != null)`
   is the exact inverse of the safe guard `if (IsDisposed || x != null)`. When auditing (or writing)
   a guard, read it against its stated intent in plain English: "this returns early when ___". If the
   blank doesn't match the intent, the polarity is wrong. Check BOTH halves of every compound guard.
9. **Rules without implementation are theater.** Writing a rule in this file does not fix anything;
   every rule must either be implemented in the same pass or added to the open-work list explicitly.
   When an audit finding contradicts a standing rule (e.g., rule 4 vs. the unfixed sensor-engine
   shutdown race), that contradiction IS the finding — resolve it, don't document around it.
10. **Reconcile external audits line-by-line before agreeing.** Open every cited file/line and verify
    each claim before accepting the review's verdict (including its "fixed" column). External reviews
    can be right about real bugs and still misstate intent or miss context; my own fixes can be
    partially effective (see rule 7 — I shipped a timeout that didn't cover the download body).
11. **Correctness before features.** When an audit confirms a HIGH-severity data or lifecycle defect,
    the next release is a reliability release, not a feature release. Features wait.

## Audit Protocol III — added 2026-12-21 after the "no sensor data" v1.7.4 incident
The v1.7.4 install broke sensor reading for everyone who installed from GitHub, while the source code
was correct. The bug lived in the *publish pipeline*, invisible to source audits. New standing checks:

12. **Published artifacts are a separate attack surface from source.** A correct source tree can still
    produce a broken binary. Root cause of the v1.7.4 incident: NuGet `System.Threading.AccessControl
    10.0.3` (pulled transitively by LibreHardwareMonitorLib 0.9.6) ships TWO different net8.0 builds —
    `lib/net8.0` (MD5 `ddfa8a21…`, 33,072 bytes) **breaks** LHM sensor reading in a self-contained
    layout (`ArgumentNullException('identity')` in `MutexAccessRule..ctor` → all hardware polling dies),
    while `runtimes/win/lib/net8.0` (MD5 `0fa42eca…`, 41,224 bytes) **works** in every context.
    Which build ships depends on the publish command. **Deterministic rule: always publish with
    `-r win-x64` (RID publish always selects the win variant), always into a WIPED/EMPTY directory —
    never package from an incrementally updated deployed folder.** Verify the packaged DLL's MD5 matches
    `0fa42eca…` before building the installer.
13. **Mandatory pre-packaging smoke gate: run the REAL app, not the QA harness.** Before any installer is
    built, execute `<publish-output>\OrionMonitor.exe --dump` and require real sensor lines (≈200 lines,
    0 exceptions). RenderShot/QA modes emit fake demo data and must NEVER be used to verify sensor data —
    they are structurally incapable of catching a dead sensor engine.
14. **Size anomalies are a first-class signal.** Installer size jumped 135MB→191MB between 1.7.3 and 1.7.4 —
    that alone flagged a polluted payload (stale runtime files accumulating in the deployed folder, which the
    .iss packs wholesale via `{#MyAppSource}`). Track expected installer size per release; investigate any
    unexpected jump/drop before publishing, and treat "it works in the IDE" as irrelevant to shipped bytes.
15. **Verify what you shipped, not what you wrote.** After every push, confirm the GitHub release asset exists
    and matches expectations (name, size, provenance). The v1.7.4 tainted asset sat on GitHub while local
    testing passed — because local testing tested the local folder, not the published artifact.

## Threaded acquisition — Fetch/Apply split (added 2026-12-22)
Standing rule after audit item #2 moved SMART ioctls, adapter enumeration and DriveInfo volume
queries off the UI thread (NetworkCard, HealthCard, DriveSelector now implement IFetchable):
1. **No OS/hardware queries on the UI tick path.** Any per-tick work that touches the OS (SMART,
   network enumeration, volume scans, WMI) lives in a card's `Fetch()` (poll thread). `ApplyFetch()`
   may only paint pre-fetched fields. A new hardware-backed card must implement `IFetchable` or
   document why it is pure (e.g., GpuSelector only reads LHM's already-cached sensor values).
2. **Handshake fields are single-assignment writes.** Background thread writes; UI thread consumes.
   Reference/aligned-long writes are atomic on x64; worst-case torn read costs one frame of stale text.
   Never mutate a control from `Fetch()`, and never query the OS from `ApplyFetch()`.
3. **Ordering guarantee depends on OnTick structure.** Fetch() completes before the blocking Invoke
   delivers Apply(); the handle release/acquire inside Invoke is what publishes the fields. If OnTick
   is ever restructured (Fetch moved after Invoke, or made asynchronous), this guarantee breaks —
   re-verify memory visibility when touching OnTick.
4. **Composition keeps old callers honest.** `Refresh*()` remains as `Fetch(); ApplyFetch();` for
   one-shot UI-thread callers (unit change, QA). Do not re-inline those bodies into callers.
5. **UI-affine enumeration stays on the UI thread.** `RebuildFetchTargets()` walks the control tree
   under `_fetchGate`; the background thread only snapshots the array. Keep it that way.