using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Forms;

// Owns the hardware on one background thread. The UI only leaves requests.
class Controller
{
    readonly Hardware hw = new Hardware();
    readonly GpuLoad gpu = new GpuLoad();
    readonly Policy policy = new Policy();
    readonly Settings settings;
    readonly Action<Snapshot> report;
    readonly AutoResetEvent wake = new AutoResetEvent(false);
    readonly object gate = new object();
    readonly Thread thread;
    readonly Stopwatch clock = Stopwatch.StartNew();

    volatile bool stopping;
    bool? maxRequest;
    int modeRequest, issued, handled;
    bool manual, applied;
    double load, nextLoad, manualUntil;

    public Controller(Settings settings, Action<Snapshot> report)
    {
        this.settings = settings;
        this.report = report;
        thread = new Thread(Run) { IsBackground = true };
    }

    public void Start() { thread.Start(); }
    // Each request returns a ticket. Snapshots with a lower Handled value were taken before it.
    public int RequestMax(bool on) { lock (gate) { maxRequest = on; issued++; wake.Set(); return issued; } }
    public int RequestMode(int mode) { lock (gate) { modeRequest = mode; issued++; wake.Set(); return issued; } }
    public void SettingsChanged() { wake.Set(); }

    // Returns false if the fans could not be handed back in time.
    public bool Stop()
    {
        stopping = true;
        wake.Set();
        return thread.Join(8000) && !applied;
    }

    void SaveRestore(int mode)
    {
        settings.Restore = mode;
        // Cooling matters more than the file: without it, only crash recovery is lost.
        try { settings.Save(); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    void Run()
    {
        while (!stopping)
        {
            Snapshot s;
            try { s = Step(); }
            catch (Exception e) { hw.Reset(); s = new Snapshot { Error = e.Message, MaxOn = applied, Handled = handled }; }
            report(s);
            wake.WaitOne(2000);
        }
        for (int i = 0; i < 3 && applied; i++)
            try { Release(); } catch (Exception) { hw.Reset(); Thread.Sleep(300); }
    }

    Snapshot Step()
    {
        bool? max; int newMode;
        lock (gate)
        {
            max = maxRequest; maxRequest = null;
            newMode = modeRequest; modeRequest = 0;
            handled = issued;
        }

        double now = clock.Elapsed.TotalSeconds;
        if (max == true) { manual = true; manualUntil = settings.MaxMinutes > 0 ? now + settings.MaxMinutes * 60 : 0; }
        if (max == false) { manual = false; policy.Dismiss(); }
        if (manual && manualUntil > 0 && now >= manualUntil) manual = false;

        bool onAc = SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Online;
        int mode = hw.Mode();

        // A previous run ended without handing the fans back.
        if (!applied && settings.Restore != 0)
        {
            if (mode == Hardware.Custom) applied = true; else SaveRestore(0);
        }
        else if (applied && mode != Hardware.Custom)
        {
            // Fn+Q or another app changed the mode: accept that instead of fighting it.
            hw.SetFull(false);
            applied = false; manual = false;
            SaveRestore(0);
            if (onAc) policy.Dismiss();
        }

        if (!settings.Auto && !settings.GpuAuto) load = 0;
        else if (now >= nextLoad)
        {
            nextLoad = now + 5;  // reading all GPU counters takes about half a second
            try { load = gpu.Read(); } catch (Exception) { load = 0; }
        }

        int cpu = hw.CpuTemp(), gpuTemp;
        try { gpuTemp = hw.GpuTemp(); } catch (Exception) { gpuTemp = 0; }  // a missing GPU sensor must not stop CPU cooling
        policy.Update(now, cpu, gpuTemp, load, onAc, settings);
        if (!onAc) manual = false;

        if (newMode != 0)
        {
            if (applied) SaveRestore(newMode);
            else { hw.SetMode(newMode); Thread.Sleep(300); mode = hw.Mode(); }
        }

        bool want = onAc && (manual || policy.MaxOn);
        if (want && !applied) Apply(mode);
        else if (!want && applied) Release();
        else if (applied && !hw.Full()) hw.SetFull(true);

        return new Snapshot
        {
            Fan1 = hw.Rpm(0), Fan2 = hw.Rpm(1), Cpu = cpu, Gpu = gpuTemp,
            Mode = applied ? settings.Restore : hw.Mode(),
            MaxOn = applied, Automatic = applied && !manual, ByGpu = policy.ByGpu, OnAc = onAc, Gaming = policy.Gaming,
            Load = load, Dismissed = policy.Dismissed, Handled = handled,
            MinutesLeft = applied && manual && manualUntil > 0 ? (int)Math.Ceiling((manualUntil - now) / 60) : 0
        };
    }

    void Apply(int mode)
    {
        SaveRestore(mode >= 1 && mode <= 3 ? mode : 2);  // saved first, so a crash can still be undone
        applied = true;
        hw.SetMode(Hardware.Custom);
        Thread.Sleep(1000);  // the firmware ignores max fan until Custom Mode is active
        hw.SetFull(true);
    }

    void Release()
    {
        try { hw.SetFull(false); }
        finally { hw.SetMode(settings.Restore); }
        applied = false;
        SaveRestore(0);
    }
}
