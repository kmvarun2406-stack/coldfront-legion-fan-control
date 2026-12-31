// Decides when automatic max fan is on. No hardware access, so LogicTest can check it.
class Policy
{
    const double SpikeAfter = 10;  // outside games the CPU must stay hot this long, so opening an app does not start the fans
    const double StartAfter = 10, StopAfter = 60;  // seconds; the long stop rides out menus and loading screens

    double? busySince, idleSince, hotSince;

    public bool Gaming { get; private set; }
    public bool MaxOn { get; private set; }
    public bool Dismissed { get; private set; }

    // User turned max fan off, or pressed Fn+Q: stay off until this game ends, or outside games until the CPU cools.
    public void Dismiss() { Dismissed = Dismissed || Gaming || MaxOn || hotSince != null; MaxOn = false; }

    public void Update(double now, int temp, double load, bool onAc, Settings s)
    {
        if (load >= s.GameLoad) { if (busySince == null) busySince = now; } else busySince = null;
        if (load < s.GameLoad / 2.0) { if (idleSince == null) idleSince = now; } else idleSince = null;

        if (!Gaming && busySince != null && now - busySince >= StartAfter) Gaming = true;
        if (Gaming && idleSince != null && now - idleSince >= StopAfter) Gaming = false;

        bool cooled = temp > 0 && temp <= s.Trigger - s.CoolDown;  // 0 means the sensor gave no reading
        if (temp >= s.Trigger) { if (hotSince == null) hotSince = now; } else if (temp > 0) hotSince = null;
        if (Dismissed && !Gaming && (cooled || !s.Always)) Dismissed = false;

        if (!s.Auto || !onAc || Dismissed || !(Gaming || s.Always)) MaxOn = false;
        else if (temp >= s.Trigger && (Gaming || now - hotSince >= SpikeAfter)) MaxOn = true;
        else if (cooled) MaxOn = false;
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
                text = "Max fan on. CPU reached " + s.Cpu + "°C.";
            if (last.MaxOn && last.Automatic && !s.MaxOn && !s.Dismissed && set.Auto && set.AlertOff)
                text = !s.OnAc ? "Max fan off. The charger was unplugged."
                     : s.Cpu <= set.Trigger - set.CoolDown ? "Max fan off. CPU cooled to " + s.Cpu + "°C."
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
