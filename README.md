# Orion Monitor

**A clean, fast hardware monitor for Windows — live temperatures, clocks, power, network and drive activity in one dark window.**

![Orion Monitor main window](docs/shot-main.png)
*Main window (demo data shown in QA renders).* ![Settings window](docs/shot-settings.png)
*Settings window: Card Preferences, Diagnostics, Application.*

## Why Orion Monitor?

- **Dark, minimal, DPI-aware** — built with Windows Forms on .NET 8; renders crisply at any display scaling.
- **Every card is optional** — build your dashboard from the `+` menu and drag cards into any order.
- **Honest numbers** — real sensor readings, clearly labeled estimates, nothing fabricated.
- **Light on the system** — cached fonts, brushes and glyphs; slow hardware I/O runs off the UI thread.
- **Alerts & session reports** — Windows notifications when a reading stays past your limit, and one-click session reports with PDF export.
- **Power-friendly** — slows its update speed automatically on battery.

## Cards

| Card | Shows |
| --- | --- |
| **CPU** | Temperature with heat-map bar, load, voltage and package power |
| **Clocks** | Per-core frequency grid with P-core / E-core divider on hybrid CPUs |
| **GPU** | Temperature, load, hotspot, voltage, board power — multi-GPU aware, eGPU toggle |
| **RAM** | Usage, used/total, and a physical slot map (A1/B1/… with capacity, vacant slots hollow) |
| **Storage** | Drive temperature, SMART health, live read/write graph, used/total |
| **Network** | Adapter picker, link speed, Wi-Fi/Ethernet state, up/down traffic graph |
| **Power** | Stacked area chart of CPU + GPU draw with an estimated system total |

Extras: system-tray temperature icons (color-coded like the on-screen bars), card renaming, a lock to freeze your layout, °C/°F/K units, start-with-Windows, start-minimized, always-on-top, a `?` help mode that explains any element on hover, and a built-in updater with SHA256-verified downloads.

## Install

1. Download the latest installer from [Releases](https://github.com/nharris28/orion-monitor/releases).
2. Run `OrionMonitorSetup-x.y.z.exe`. No admin rights are needed to install.
3. The app asks for elevation **at launch** — that's when it reads hardware sensors. The installer also checks for the [PawnIO](https://pawnio.eu/) sensor driver (needed for CPU/memory temperatures) and offers to install it if missing.
4. Update in-app any time: Settings → Application → Check for updates.

**Requirements:** Windows 10 or later (x64). The runtime is bundled — nothing else to install.

> **SmartScreen:** Orion Monitor is not code-signed (signing certificates cost money), so Windows may show "Windows protected your PC". That's expected — click **More info → Run anyway**.

## Privacy

Orion Monitor reads local hardware sensors and does not collect, store remotely, or transmit any usage data. Your settings are stored locally at `%LocalAppData%\Orion Monitor\settings.json`. Session reports are stored locally in `%LocalAppData%\Orion Monitor\Sessions`, and PDF exports go to a folder you pick (default `Documents\Orion Monitor Reports`) — nothing is ever uploaded, and session reports add no new network connections. The only outbound network activity is:

- a short connectivity probe (a TCP connect attempt to 1.1.1.1:53) when a Network card is displayed, used solely to decide whether the card's glow shows "internet reachable" — no identifiers are sent and nothing is recorded;
- the GitHub Releases API, contacted **only** when you click Check for updates.

## Build from source

```powershell
dotnet publish HwMonitor.csproj -c Release -r win-x64 --self-contained true -o publish
```

An Inno Setup script (`OrionMonitor.iss`) produces the installer:

```powershell
iscc /DMyAppSource=publish /DMyAppVersion=1.8.0 OrionMonitor.iss
```

See `RELEASING.md` for the full release checklist. GitHub Actions builds every push as an early-warning compile check (`.github/workflows/build.yml`).

## Credits

Built on the open-source [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) library.