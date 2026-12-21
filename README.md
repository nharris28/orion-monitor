# Orion Monitor

A minimalist, monochrome hardware monitor for Windows that shows **live temperatures** and usage for your **CPU, GPU, RAM, and SSDs** — plus voltage, power, and drive read/write rates where your hardware exposes them.

## Features

- **Live temperature bars** with a heat-map gradient that shifts red as a component approaches its safe limit (CPU/GPU 100 °C, SSD 80 °C, RAM 95 °C).
- **Usage rings** for CPU / RAM / GPU load and for the space used on the selected drive.
- **Multi-GPU and multi-drive** — click a card's title to switch between GPUs or drives; the selection is pinned to the top of the list.
- **Live read/write graph** for the selected drive, with a configurable time window (5–300 s).
- **Rename any card** (right-click a card title) — your names persist between launches.
- **Temperature units**: Celsius, Fahrenheit, or Kelvin.
- **Per-user install** (no administrator rights needed to install) and a diagnostic log (off by default).
- Built on the open-source [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) library.

## Requirements

- Windows 10 or later (x64).
- The installer ships the .NET 8 runtime self-contained, so there is nothing else to install.

## Getting started

1. Run the installer, or launch the desktop / Start Menu shortcut.
2. Windows will ask for permission to run with administrator rights — click **Yes**. The app needs this to read your hardware sensors.
3. The **Monitor** tab shows live readings; the **Options** tab has units, logging, and graph-window settings.

## About the Windows security prompt

If you see "Windows protected your PC" or "Unknown publisher," that is expected: Orion Monitor is not code-signed (code signing requires a paid certificate). It is safe to run — click **More info**, then **Run anyway**.

## Privacy

Orion Monitor reads local hardware sensors and does not collect, store remotely, or transmit any usage data. Your settings are stored locally at `%LocalAppData%\Orion Monitor\settings.json`. The only outbound network activity is, when a Network card is displayed, a short connectivity probe (a TCP connect attempt to 1.1.1.1:53) used solely to decide whether the card's glow shows "internet reachable"; no identifiers are sent and nothing is recorded. The optional update checker contacts the GitHub Releases API only when you click Check for updates.

## Build from source

```powershell
dotnet publish HwMonitor.csproj -c Release -r win-x64 --self-contained true -o "D:\Orion Monitor"
```

An Inno Setup script (`OrionMonitor.iss`) produces the installer.

## Credits

Built on [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) (open source).
