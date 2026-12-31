# Coldfront

Fan control for the Lenovo Legion S7 15ACH6. Shows live fan speed and temperature, and turns on max fan by hand or by itself when the CPU gets hot.

![Coldfront at 47 degrees](docs/cool.png)
![Coldfront at 83 degrees with max fan on](docs/hot.png)

*Screenshots show sample values.*

## Features

- Max fan from the window, either fan, the tray menu or Ctrl+Alt+M (off by default)
- Automatic max fan above a temperature you choose, any time or only while gaming
- Quiet, Balanced and Performance power modes
- Temperature and fan speed graph, Windows alerts, and a CSV log for checking a session later
- Themes, colours, motion and more under Customise
- Unloads its window in the tray to save memory

## Before you use it

**Tested on one laptop only:** Legion S7 15ACH6 (82K8), BIOS HACN46WW. Other Legion models may use different sensors or commands. Use it at your own risk.

- It needs administrator rights, because Windows only allows administrators to reach the fan controls.
- Max fan needs the charger, and switches the laptop to Lenovo's Custom Mode while it is on. That may change CPU and GPU power limits.
- It cannot set an exact speed. This firmware ignores custom fan curves.
- If the fans behave oddly, press Fn+Q to change power mode, or restart the laptop.

## Build

Nothing to install. It uses the C# compiler included in Windows.

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

This runs the logic tests and creates `Coldfront.exe`. To also test the window and save screenshots, without touching the fans:

```powershell
mkdir preview
powershell -ExecutionPolicy Bypass -File build.ps1 -Preview "$PWD\preview"
```

## Files on your laptop

Settings and logs stay in `%LOCALAPPDATA%\Coldfront`. Coldfront sends nothing over the internet.

## Credits

[Lenovo Legion Toolkit](https://github.com/LenovoLegionToolkit-Team/LenovoLegionToolkit) showed which Lenovo firmware commands exist. Coldfront is not affiliated with Lenovo.

## Licence

[MIT](LICENSE)
