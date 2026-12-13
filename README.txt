Orion Monitor
=============

A minimalist hardware monitor for CPU, GPU, RAM, and SSD — live
temperatures, a usage ring, and (where your hardware exposes it)
voltage, power, and drive read/write rates.

Getting started
---------------
1. Double-click "Orion Monitor" (desktop or Start Menu shortcut).
2. Windows will ask whether to allow the app to make changes. Click
   "Yes". Orion Monitor needs administrator rights to read your
   hardware sensors.
3. The Monitor tab shows live readings. The Options tab lets you pick
   Celsius / Fahrenheit / Kelvin and toggle the diagnostic log
   (off by default).

About the Windows warning
-------------------------
If you see a screen that says "Windows protected your PC" or mentions
an "Unknown publisher", that is normal. Orion Monitor is not digitally
signed (signing requires a paid certificate), so Windows flags any
program it has never seen before. It is safe to run:
   - Click "More info", then "Run anyway".

Tips
----
- Right-click any card title (CPU, RAM, GPU, a drive) to rename it.
  Your names are remembered between launches.
- Click a GPU or drive title to switch between multiple GPUs or drives.
- Settings are stored in:  %LocalAppData%\Orion Monitor\settings.json

Built with LibreHardwareMonitor (open source).
