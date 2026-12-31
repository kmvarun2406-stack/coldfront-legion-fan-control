// One chip's trigger: on when hot, off once it has cooled by the gap.
class Heat
{
    const double SpikeAfter = 10;  // outside games the chip must stay hot this long, so opening an app does not start the fans
    const double LostAfter = 30;   // a sleeping GPU may stop reporting; without this, max fan could stay on for good

    const double MinimumOn = 60;   // stops the fans from switching on and off every few seconds

    double? hotSince, lostSince;
    double onSince;

    public bool On;
    public bool Cooled { get; private set; }
    public bool Hot { get { return hotSince != null; } }

    public void Update(double now, int temp, bool enabled, int trigger, int gap, bool gaming, bool canSleep)
    {
        if (temp > 0) lostSince = null; else if (lostSince == null) lostSince = now;  // 0 means the sensor gave no reading
        bool asleep = canSleep && lostSince != null && now - lostSince >= LostAfter;
        Cooled = !enabled || asleep || temp > 0 && temp <= trigger - gap;

        if (enabled && temp >= trigger) { if (hotSince == null) hotSince = now; }
        else if (!enabled || asleep || temp > 0) hotSince = null;

        if (!enabled || asleep || Cooled && now - onSince >= MinimumOn) On = false;
        else if (!On && temp >= trigger && (gaming || now - hotSince >= SpikeAfter)) { On = true; onSince = now; }
    }
}

// Decides when automatic max fan is on. No hardware access, so LogicTest can check it.
class Policy
{
    const double StartAfter = 10, StopAfter = 60;  // seconds; the long stop rides out menus and loading screens

    readonly Heat cpu = new Heat(), gpu = new Heat();
    double? busySince, idleSince;

    public bool Gaming { get; private set; }
    public bool Dismissed { get; private set; }
    public bool MaxOn { get { return cpu.On || gpu.On; } }
    public bool ByGpu { get { return gpu.On && !cpu.On; } }  // only the GPU is keeping max fan on

    // User turned max fan off, or pressed Fn+Q: stay off until this game ends, or outside games until both chips cool.
    public void Dismiss() { Dismissed = Dismissed || Gaming || MaxOn || cpu.Hot || gpu.Hot; cpu.On = gpu.On = false; }

    public void Update(double now, int cpuTemp, int gpuTemp, double load, bool onAc, Settings s)
    {
        if (load >= s.GameLoad) { if (busySince == null) busySince = now; } else busySince = null;
        if (load < s.GameLoad / 2.0) { if (idleSince == null) idleSince = now; } else idleSince = null;

        if (!Gaming && busySince != null && now - busySince >= StartAfter) Gaming = true;
        if (Gaming && idleSince != null && now - idleSince >= StopAfter) Gaming = false;

        cpu.Update(now, cpuTemp, s.Auto, s.Trigger, s.CoolDown, Gaming, false);
        gpu.Update(now, gpuTemp, s.GpuAuto, s.GpuTrigger, s.CoolDown, Gaming, true);
        if (Dismissed && !Gaming && (cpu.Cooled && gpu.Cooled || !s.Always)) Dismissed = false;
        if (!onAc || Dismissed || !(Gaming || s.Always)) cpu.On = gpu.On = false;
    }
}

// Turns a stream of snapshots into Windows alerts.
class Alerts
{
    Snapshot last;
    int hotCount, errorCount;
    bool hotSent, errorSent;

    public string Next(Snapshot s, Settings set)
    {
        string text = null;
        if (s.Error != null)
        {
            if (++errorCount >= 3 && !errorSent)
            {
                errorSent = true;
                if (set.AlertError) text = "Can't read the fans. Coldfront keeps trying. If this continues, restart the laptop.";
            }
            return text;
        }
        errorCount = 0; errorSent = false;

        if (last != null)
        {
            if (!last.MaxOn && s.MaxOn && s.Automatic && set.AlertOn)
                text = "Max fan on. " + (s.ByGpu ? "GPU reached " + s.Gpu : "CPU reached " + s.Cpu) + "°C.";
            if (last.MaxOn && last.Automatic && !s.MaxOn && !s.Dismissed && (last.ByGpu ? set.GpuAuto : set.Auto) && set.AlertOff)
                text = !s.OnAc ? "Max fan off. The charger was unplugged."
                     : last.ByGpu && s.Gpu <= set.GpuTrigger - set.CoolDown ? "Max fan off. GPU cooled to " + s.Gpu + "°C."
                     : !last.ByGpu && s.Cpu <= set.Trigger - set.CoolDown ? "Max fan off. CPU cooled to " + s.Cpu + "°C."
                     : last.Gaming && !s.Gaming ? "Max fan off. Your game ended."
                     : null;  // the user changed a setting
        }
        last = s;

        hotCount = s.Cpu >= 90 ? hotCount + 1 : 0;
        if (s.Cpu < 80) hotSent = false;
        if (hotCount >= 3 && !hotSent)  // three readings in a row, so a brief spike stays quiet
        {
            hotSent = true;
            if (set.AlertHot) text = "CPU is at " + s.Cpu + "°C. " + (s.MaxOn ? "Max fan is already on. Close heavy apps or check the vents." : "Turn on max fan or close heavy apps.");
        }
        return text;
    }
}
