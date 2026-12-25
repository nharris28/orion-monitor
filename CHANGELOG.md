## Orion Monitor 1.8.1

**Fixes & polish**
- GPU card: the eGPU button has a smoother, fully rounded shape and cleaner text.
- The "eGPU" label is now properly centered in its button at every window size.
- The button is easier to spot, with a soft raised background. It still turns amber when it's on.

**Download & Install**
Unzip OrionMonitorSetup-1.8.1.zip and run the installer. No admin rights are needed to install; the app requests elevation at launch to read hardware sensors. The installer checks for the PawnIO sensor driver and offers to install it if missing (that step needs administrator permission).

## Orion Monitor 1.8.0

**New**
- Alerts: get a Windows notification when a reading such as temperature, usage, power or disk and network speed stays past your limit for a time you choose. Set them up in Settings → Alerts.
- Session reports: press the new record button in the top bar, then stop to see averages, peaks, estimated energy use, alerts and graphs. Save it as a PDF, or record every session automatically.
- Update Speed: Orion now slows down on battery to save power, or you can choose a fixed speed.

**Fixes & polish**
- More accurate readings: the GPU hot spot no longer shows the memory temperature, RAM usage no longer includes virtual memory, and AMD, Intel Arc and older CPUs are read more reliably.
- Lighter in the background: cards stop redrawing while the window is hidden, and drive health and temperature are read every 10 seconds instead of every second.
- "Start Minimized to Tray" now really starts hidden.
- Settings text no longer clips when your monitors use different scaling.

**Download & Install**
Unzip OrionMonitorSetup-1.8.0.zip and run the installer. No admin rights are needed to install; the app requests elevation at launch to read hardware sensors. The installer checks for the PawnIO sensor driver and offers to install it if missing (that step needs administrator permission).

## Orion Monitor 1.7.9

**Fixes & polish**
- Network card: the "link speed" label can no longer overlap the Wi-Fi/Ethernet glyphs on first load — the title row now re-anchors itself the moment the label text changes, at any display scaling.
- Header and footer buttons (+, padlock, ?, gear) now scale with your display's DPI setting, so they no longer look tiny on 125%/150% scaled monitors.
- Settings → Application: "Restore Defaults" now sits at the very bottom of the list, keeping the destructive action last.
- The Check for Updates card now shows your installed version at a glance.

**Download & Install**
Unzip OrionMonitorSetup-1.7.9.zip and run the installer. No admin rights are needed to install; the app requests elevation at launch to read hardware sensors. The installer checks for the PawnIO sensor driver and offers to install it if missing (that step needs administrator permission).

## Orion Monitor 1.7.8

**Reliability**
- Smoother operation on slower systems: drive health (SMART) checks, network adapter detection, and drive usage scans now run in the background instead of on the interface thread — slow USB drives, VPN switches, or flaky network drivers can no longer make the UI hitch.
- The network card's display (adapter name, link speed, and Wi-Fi/Ethernet glow) now updates in a single consistent step each poll, so labels and graphs can never show mismatched states for a frame.
- Internal: installer builds no longer depend on one developer machine's paths, and the standing audit checklist was expanded with a threaded-acquisition section.

**Download & Install**
Unzip OrionMonitorSetup-1.7.8.zip and run the installer. No admin rights are needed to install; the app requests elevation at launch to read hardware sensors. The installer checks for the PawnIO sensor driver and offers to install it if missing (that step needs administrator permission).

## Orion Monitor 1.7.7

**Fixes (multi-system compatibility)**
- RAM slot labels now read correctly on Gigabyte boards: memory channel names like "ChannelA-DIMM0" are recognized and shown in the familiar A1/A2/B1/B2 style, matching other vendors.
- Dropdown menus (storage drive picker and friends) can no longer open off-screen — popups are kept inside the visible area, flipping above the menu when it's near the bottom edge.
- Network card glyphs (Wi-Fi / Ethernet) are normalized to the same size and stay crisp at any window scale and DPI.
- The eGPU toggle on the GPU card now positions itself immediately when a GPU is detected — no window resize needed to make it appear correctly.
- The Power card's graph now stays visible at every window size and display scaling — it no longer disappears in certain window-height bands (most noticeable on high-DPI displays).

**Download & Install**
Unzip OrionMonitorSetup-1.7.7.zip and run the installer. No admin rights are needed to install; the app requests elevation at launch to read hardware sensors. The installer checks for the PawnIO sensor driver and offers to install it if missing (that step needs administrator permission).

## Orion Monitor 1.7.6

**Power card**
- The Power card's bolt glyph is now a button: click it to hide the legend strip, and the chart expands to use the freed space. Your choice is remembered between launches, the same way the header collapse works.
- Shortened the legend wording: the estimated remainder of the system now reads "misc." and externally-powered (eGPU) GPUs read "excl." — same honest labeling, less clutter.

**Download & Install**
Unzip OrionMonitorSetup-1.7.6.zip and run the installer. No admin rights are needed to install; the app requests elevation at launch to read hardware sensors. The installer checks for the PawnIO sensor driver and offers to install it if missing (that step needs administrator permission).

## Orion Monitor 1.7.5

**Fixes & packaging**
- The 1.7.4 installer package accidentally bundled extra files carried over from the development machine — that is why it was ~191 MB. 1.7.5 is built from a clean, checksum-verified publish: the download is now ~66 MB.
- The release checklist now checksum-verifies the Windows compatibility library (System.Threading.AccessControl) whose mismatched variant stopped hardware sensor data from loading — a mismatched copy can no longer slip into a package unnoticed.
- Settings are now saved atomically: a crash or power loss mid-save can no longer corrupt the settings file — the previous good copy always survives.
- The error log now records full stack traces instead of one-line messages, so field problems can be diagnosed instead of staying mysterious.
- More internal audit rules were added after two rounds of outside code review, so this class of bug is caught before it ships.

**Download & Install**
Unzip OrionMonitorSetup-1.7.5.zip and run the installer. No admin rights are needed to install; the app requests elevation at launch to read hardware sensors. The installer checks for the PawnIO sensor driver and offers to install it if missing (that step needs administrator permission).

## Orion Monitor 1.7.4

**Reliability**
- Fixed a rare exit error: closing the app now always lets any in-flight sensor reading finish before the hardware is released, so quitting mid-poll can no longer throw.
- Fixed a rare case where the sensor engine could reopen hardware during shutdown and leave it dangling; hardware handles are now only released after all background work has drained.
- The updater's download limit now covers the whole download, including slow streaming — a stalled connection can no longer hang the update check indefinitely.
- An update download that times out now says so clearly instead of reporting a plain "cancelled".
- Internal audit rules were strengthened after an outside review, so this class of bug (state lifecycle, guard checks, timeout coverage) gets caught before it ships.

**Download & Install**
Unzip OrionMonitorSetup-1.7.4.zip and run the installer. No admin rights are needed to install; the app requests elevation at launch to read hardware sensors. The installer checks for the PawnIO sensor driver and offers to install it if missing (that step needs administrator permission).

## Orion Monitor 1.7.3

**Fixes**
- Fixed a data bug that slowly distorted CPU per-core readings during long sessions: per-core load and clock values blended with readings from earlier polling cycles, making hybrid P-core/E-core numbers drift toward old peaks. Each refresh now starts from a clean slate, so the Core card reports true live numbers.
- Network link speed now reads reliably instead of relying on a broken low-level Windows call that could return wrong data; speeds show correctly on modern high-speed adapters.
- A failed network adapter scan no longer wipes the network card's current selection, graph, or history — your view stays put.
- The built-in updater can no longer hang forever on a stalled download: it now has a generous time limit, shows clear progress, and stops cleanly when the app closes.
- The README's privacy section now fully discloses the two small outbound connections the app can make (the network card's connectivity probe and the manual update check).

**Download & Install**
Unzip OrionMonitorSetup-1.7.3.zip and run the installer. No admin rights are needed to install; the app requests elevation at launch to read hardware sensors. The installer checks for the PawnIO sensor driver and offers to install it if missing (that step needs administrator permission).

## Orion Monitor 1.7.2

**Changes**
- One term everywhere for externally-powered GPUs: "eGPU". The Power card's strip line now reads "eGPU …W — not in total", the GPU picker tags marked cards "eGPU", and the toggle button on the GPU card says "eGPU" instead of "EXT PSU" — shorter, and it fits cleanly inside the button at every window size.
- The eGPU toggle's hover tip is now brief: "Excludes this GPU's wattage from the power card's system total".

**Download & Install**
Unzip OrionMonitorSetup-1.7.2.zip and run the installer. No admin rights are needed to install; the app requests elevation at launch to read hardware sensors. The installer checks for the PawnIO sensor driver and offers to install it if missing (that step needs administrator permission).

## Orion Monitor 1.7.1

**Fixes**
- Orion Monitor now guards against running two copies at once: launching a second one tells you it's already running and exits, instead of two instances fighting over sensors and tray icons.
- Long sessions stay leaner: a few internal caches (glyph glows, network card tooltips) could grow without limit when resizing windows or adding/removing cards repeatedly, slowly eating memory. They're now bounded and released properly.
- Toggling a GPU between internal and eGPU now snaps the Power card's footer into place immediately — no more gap waiting for a window resize.
- Reduced background drive scanning on machines where drive-health sensors aren't reported, trimming needless work each poll cycle.

**Download & Install**
Unzip OrionMonitorSetup-1.7.1.zip and run the installer. No admin rights are needed to install; the app requests elevation at launch to read hardware sensors. The installer checks for the PawnIO sensor driver and offers to install it if missing (that step needs administrator permission).

## Orion Monitor 1.7.0

**New**
- New Power card (add it from the card picker, under the GPU group): a stacked area chart of live power draw in watts — CPU package power and each internal GPU's board power, both real sensor measurements.
- The big number on the Power card is the estimated total system draw, and it says so with an "≈" prefix: true wall draw can't be measured in software, so it's measured CPU + GPU plus a fixed ~60 W allowance for everything else (board, RAM, drives, fans, PSU losses).
- A legend strip along the bottom names every colored band with a matching dot, so you can always tell which band is which.
- eGPU support: mark a GPU as external-PSU on the GPU card, and its draw gets its own band floating above a gap, excluded from the system total — it runs on a different power domain (its own PSU). Marked GPUs are tagged "ext PSU" in the GPU picker list too.

**Fixes**
- Fixed the last RAM slot block (e.g. B2) showing a clipped right edge at certain window widths.

**Download & Install**
Unzip OrionMonitorSetup-1.7.0.zip and run the installer. No admin rights are needed to install; the app requests elevation at launch to read hardware sensors. The installer checks for the PawnIO sensor driver and offers to install it if missing (that step needs administrator permission).

## Orion Monitor 1.6.0

**New**
- The RAM card now draws a map of your motherboard's physical memory slots, with each slot's channel name (A1/B1/A2/B2 style) beneath it.
- Filled slots appear as solid blocks labelled with that stick's capacity (e.g. "16 GB"); empty slots stay hollow - so you can see at a glance how much memory is installed and which slots are free for an upgrade.
- The map reads the board's own firmware table, so it reflects the actual hardware rather than an estimate.

**Note**
- The installer is larger than previous releases (~66 MB): it now truly bundles the .NET runtime, as the README has always described, so nothing else needs to be installed on the target machine.
- The "?" help button next to the settings gear now uses the app's own bold typeface, so it reads clearly as a question mark instead of a vaguely drawn shape.

**Download & Install**
Unzip OrionMonitorSetup-1.6.0.zip and run the installer. No admin rights are needed to install; the app requests elevation at launch to read hardware sensors. The installer checks for the PawnIO sensor driver and offers to install it if missing (that step needs administrator permission).

## Orion Monitor 1.5.3

**Fixes**
- The installer's offer to install the PawnIO sensor driver (needed for CPU and memory temperatures) now works on machines where that driver is missing. It asks Windows for administrator permission so the driver installer can run, instead of failing with "Could not start the PawnIO installer".
- If the permission prompt is declined or blocked by security software, the installer now offers to open the PawnIO download page in your browser, so there is always a working path to install the driver.

**Download & Install**
Unzip OrionMonitorSetup-1.5.3.zip and run the installer. No admin rights are needed to install; the app requests elevation at launch to read hardware sensors. The installer checks for the PawnIO sensor driver and offers to install it if missing (that step needs administrator permission).

## Orion Monitor 1.5.2

**Fixes**
- Fixed the window opening with cards jumbled or overlapping on machines with 100% display scaling (no DPI scaling). The layout is now applied the moment the app opens, on every display - no resize needed.
- This only affected machines whose display scale is exactly 100%; scaled displays (125%, 150%) were unaffected.

**Download & Install**
Unzip OrionMonitorSetup-1.5.2.zip and run the installer. No admin rights are needed to install; the app requests elevation at launch to read hardware sensors. The installer checks for the PawnIO sensor driver and offers to install it if missing.

## Orion Monitor 1.5.1

**New Features**
- New "?" help button next to the settings gear: click it to turn on help mode, then hover over any element to see what it does. It stays in the inactive grey until clicked, and nothing is ever tracked or recorded.

**Fixes & Improvements**
- The network card now uses the exact WiFi and Ethernet artwork you supplied. The traffic graph lines are smoother and auto-scale so small changes stay visible, the up/down chevrons line up with their numbers, and wide cards show the two feeds side by side for a taller graph.
- The clock card was rebuilt around the app's standard temperature bar: the P/E divider now reads as one connected line, the core grid is centered, and the clock numbers fill wide screens.
- The RAM card gained a clean used/total line in its header (with GB), aligned to the glyph, and now uses the thinner-line glyph artwork.
- Tray temperature numbers are larger and easier to read at a glance.
- The storage card's drive menu now lists drive names only, and the settings gear uses your custom artwork.

**Download & Install**
Unzip OrionMonitorSetup-1.5.1.zip and run the installer. No admin rights are needed to install; the app requests elevation at launch to read hardware sensors. The installer checks for the PawnIO sensor driver and offers to install it if missing.

## Orion Monitor 1.5.0

**New Features**
- New CPU core & clock card: live per-core clock speeds and utilization bars, with the P-core and E-core sections clearly separated
- New system tray temperature readouts: small tray icons showing CPU or GPU temperature in the app's heat colors (glyph, number, or both - your choice)
- Redesigned settings: a gear icon opens a dedicated window with a left-hand navigation rail (Card Preferences, Diagnostics, Application) and card-style sections that scale with your display
- New "Always on top" option keeps Orion Monitor visible above every other window (off by default)

**Fixes & Improvements**
- The settings window now opens fully sized, so every option is visible without scrolling
- Tray temperature icons no longer churn memory on every refresh
- Hover and surface colors are now unified across the whole app for a consistent look

**Download & Install**
Unzip OrionMonitorSetup-1.5.0.zip and run the installer. No admin rights are needed to install; the app requests elevation at launch to read hardware sensors. The installer checks for the PawnIO sensor driver and offers to install it if missing.

## Orion Monitor 1.4.5

**Fixes**
- Usage ring gauges no longer shift sideways when the temperature reading changes - they now stay perfectly fixed in place on every card
- The CPU, RAM, GPU, and storage gauge rings are now all the same size (5% larger), so the cards read as one consistent column

**Download & Install**
Unzip OrionMonitorSetup-1.4.5.zip and run the installer. No admin rights are needed to install; the app requests elevation at launch to read hardware sensors. The installer checks for the PawnIO sensor driver and offers to install it if missing.

## Orion Monitor 1.4.4

**New Features**
- "Check for Updates" now updates the app in place: it downloads the newest release directly from GitHub, shows live download progress, and launches the installer for you - no need to visit the repository page

**Download & Install**
Unzip OrionMonitorSetup-1.4.4.zip and run the installer. No admin rights are needed to install; the app requests elevation at launch to read hardware sensors. The installer checks for the PawnIO sensor driver and offers to install it if missing.

## Orion Monitor 1.4.3

**New Features**
- New Network card: a live upload/download traffic graph, color-coded up/down chevrons, link speed readout, and WiFi/Ethernet glyphs that glow to match the active connection type
- Temperature unit setting: view all temperatures in Celsius, Fahrenheit, or Kelvin from the Options tab
- "Start minimized to tray" option, plus a chevron button that collapses the menu bar for a clean, cards-only view
- Graphs now auto-scale so small fluctuations stay visible

**Fixes**
- Fixed a rendering bug where the bottom half of glowing glyphs (such as the Ethernet jack) drew in a lighter color and heavier line weight
- Updated the RAM, SSD, GPU, WiFi, and Ethernet glyph artwork for consistent line weight and color across all cards
- Unified hover colors, button sizing, and glyph tinting across the app

**Download & Install**
Unzip OrionMonitorSetup-1.4.3.zip and run the installer. No admin rights are needed to install; the app requests elevation at launch to read hardware sensors. The installer checks for the PawnIO sensor driver and offers to install it if missing.

## Orion Monitor 1.4.2

**Fixes**
- The app now checks for the small sensor driver (PawnIO) every time it starts and offers to install it on the spot if it's missing - the official driver installer is built into the app, so nothing extra needs to be downloaded
- This is the fix for machines where CPU and memory temperatures showed as "-" (GPU and SSD temperatures already worked on those machines)
- The sensor report (Options -> Diagnostics) now includes whether the sensor driver is installed, which makes remote troubleshooting instant

**Download:** unzip `OrionMonitorSetup-1.4.2.zip` and run the installer. No admin needed to install; the app elevates at launch to read hardware sensors.

## Orion Monitor 1.4.1

**Fixes**
- The installer now checks whether the small sensor driver (PawnIO) is installed on your PC and offers to install it if it's missing. Without this driver, CPU and memory temperatures show as "—" on some machines (GPU and SSD temperatures still work)
- If the driver install fails or is skipped, the installer explains how to get it

**Download:** unzip `OrionMonitorSetup-1.4.1.zip` and run the installer. No admin needed to install; the app elevates at launch to read hardware sensors.

## Orion Monitor 1.4.0

**New cards & layout**
- New Drive Health card: live SSD health percentage (ring gauge), power-on hours, and power-cycle count
- Add or remove cards: unlock the layout (padlock), press "+" to add any card - including duplicates - and press the round "X" on a card to remove it; the window resizes to fit
- Drag cards to swap them between slots while unlocked

**Fixes**
- Ring gauges now sit perfectly centered under the temperature digits (the degree symbol was nudging them off-center)
- Layout spacing and alignment tidy-ups across cards

**Download:** unzip `OrionMonitorSetup-1.4.0.zip` and run the installer. No admin needed to install; the app elevates at launch to read hardware sensors.

## Orion Monitor 1.3.0

**What's new**
- Options page reorganized into four tidy grouped cards (Temperature, Storage Graph, Diagnostics, App) in a 2x2 layout - easier to scan, and nothing clips even on small windows
- New "Check for Updates" button (Options -> App card) - see at a glance whether a newer version is available on GitHub

**Fixes**
- Corner "breakout pixels" removed: the light-grey card border is now the final visual containment on every card, including the GPU and Storage cards

**Download:** unzip `OrionMonitorSetup-1.3.0.zip` and run the installer. No admin needed to install; the app elevates at launch to read hardware sensors.

## Orion Monitor 1.2.1

**Stability & polish**
- Fixed a latent crash hazard when resizing the window (font-cache hardening)
- Guarded startup handling - closing the app during a background sensor retry no longer throws
- Minor code cleanup (dead parameter removal)

**Download:** unzip `OrionMonitorSetup-1.2.1.zip` and run the installer. No admin needed to install; the app elevates at launch to read hardware sensors.