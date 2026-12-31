# Coldfront

**Keep a Legion S7 cool without watching it.** Coldfront turns on max fan when your CPU or GPU gets hot, then hands the fans back to Lenovo once they cool.

![The CPU heats up, max fan starts by itself, and the CPU cools down](docs/coldfront.gif)

*Animation made in the app's own window with sample values, and sped up.*

> Made for and tested on the **Legion S7 15ACH6 (82K8)** only. It switches between Lenovo's automatic control and max fan, and both fans always go to max together. It cannot hold an exact RPM, because this firmware ignores custom fan curves.

## What it does

- **Cools by itself.** The CPU and GPU each have their own dial, trigger temperature and switch. Drag a marker to choose when max fan starts, any time or only while gaming.
- **One click for max.** Click a fan, use the button or the tray menu, or turn on Ctrl+Alt+M.
- **Shows what is happening.** Live fan speed, CPU and GPU temperature, and a graph of up to 30 minutes.
- **Tells you.** Windows alerts when max fan starts or stops, or the CPU reaches 90°C.
- **Stays out of the way.** Closing the window unloads it. Fan control keeps running in the tray.
- **Switches power mode.** Quiet, Balanced and Performance.

## Make it yours

![The Customise panel with violet as the cool colour](docs/customise.png)

Choose the theme, the colours for cool, warm and hot, fan names, amount of airflow, alerts, a max fan timer and more.

## Before you use it

**Tested on one laptop only,** with BIOS HACN46WW. Other Legion models may use different sensors or commands, so Coldfront warns you and asks before it runs on one. Use it at your own risk.

- It needs administrator rights, because Windows only allows administrators to reach the fan controls.
- Max fan needs the charger, and switches the laptop to Lenovo's Custom Mode while it is on. That may change CPU and GPU power limits.
- **Use one fan app at a time.** Lenovo Vantage, Legion Toolkit and similar apps can change the power mode while Coldfront is using it. Coldfront then turns max fan off and leaves the new mode alone.
- **Exit from the tray, not Task Manager.** If Coldfront is killed while max fan is on, the fans can stay on max. Open Coldfront again and it hands them back. You can also press Fn+Q or restart the laptop.
- **Windows may warn you or block it.** The app is not signed. Smart App Control, if it is on, can stop unsigned apps from running at all.
- Once max fan starts by itself, it runs for at least a minute, so the fans don't keep switching on and off.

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
