using System;
using System.IO;
static class LogicTest
{
    static void Check(bool ok, string what) { if (!ok) { Console.WriteLine("FAIL " + what); Environment.Exit(1); } }
    static readonly Settings S = new Settings { Always = false };

    static Policy Playing()
    {
        var p = new Policy();
        for (int t = 0; t <= 10; t += 2) p.Update(t, 60, 40, 90, true, S);
        return p;
    }

    static void TestPolicy()
    {
        var p = new Policy();
        p.Update(0, 95, 40, 5, true, S); Check(!p.MaxOn, "hot but not gaming stays off");
        p.Update(1, 95, 40, 90, true, S); p.Update(5, 95, 40, 90, true, S); Check(!p.Gaming, "short GPU burst is not a game");

        p = Playing(); Check(p.Gaming && !p.MaxOn, "cool game stays off");
        p.Update(12, 75, 40, 90, true, S); Check(p.MaxOn, "on at trigger");
        p.Update(14, 66, 40, 90, true, S); Check(p.MaxOn, "stays on inside the cool-down gap");
        p.Update(16, 0, 40, 90, true, S); Check(p.MaxOn, "missing reading keeps state");
        p.Update(18, 65, 40, 90, true, S); Check(p.MaxOn, "runs for at least a minute");
        p.Update(71, 65, 40, 90, true, S); Check(p.MaxOn, "still on just before a minute");
        p.Update(72, 65, 40, 90, true, S); Check(!p.MaxOn, "off at trigger - gap");
        p = Playing();
        p.Update(20, 80, 40, 90, true, S); p.Dismiss();
        p.Update(22, 85, 40, 90, true, S); Check(!p.MaxOn, "dismissed stays off");
        p.Update(24, 85, 40, 0, true, S); p.Update(50, 85, 40, 0, true, S); Check(p.Gaming, "loading screen does not end game");
        p.Update(84, 85, 40, 0, true, S); Check(!p.Gaming, "game ends after 60 s idle");
        p.Update(86, 85, 40, 90, true, S); p.Update(96, 85, 40, 90, true, S); Check(p.MaxOn, "next game works after dismiss");
        p.Update(98, 85, 40, 90, false, S); Check(!p.MaxOn, "off on battery, even inside the first minute");
        p.Update(99, 85, 40, 90, true, new Settings { Auto = false }); Check(!p.MaxOn, "off when disabled");
    }

    static void TestAlways()
    {
        var s = new Settings();
        var p = new Policy();
        p.Update(0, 80, 40, 0, true, s); p.Update(8, 80, 40, 0, true, s); Check(!p.MaxOn, "short spike is ignored");
        p.Update(9, 70, 40, 0, true, s); p.Update(11, 80, 40, 0, true, s); p.Update(19, 80, 40, 0, true, s); Check(!p.MaxOn, "spike timer restarts");
        p.Update(21, 80, 40, 0, true, s); Check(p.MaxOn && !p.Gaming, "on without a game after 10 s of heat");
        p.Update(23, 70, 40, 0, true, s); Check(p.MaxOn, "stays on inside the gap");
        p.Update(81, 65, 40, 0, true, s); Check(!p.MaxOn, "off when cooled");
        p = new Policy();
        p.Update(30, 80, 40, 0, true, s); p.Update(40, 80, 40, 0, true, s); p.Dismiss();
        p.Update(42, 85, 40, 0, true, s); p.Update(90, 85, 40, 0, true, s); Check(!p.MaxOn && p.Dismissed, "turned off by hand stays off while hot");
        p.Update(92, 64, 40, 0, true, s); p.Update(94, 80, 40, 0, true, s); p.Update(104, 80, 40, 0, true, s); Check(p.MaxOn, "works again after cooling");
        p.Update(106, 80, 40, 0, false, s); Check(!p.MaxOn, "off on battery without a game");

        p = new Policy();
        p.Update(0, 80, 40, 0, true, s); p.Update(10, 80, 40, 0, true, s); p.Dismiss(); p.Update(12, 80, 40, 0, true, s); p.Dismiss();
        p.Update(14, 80, 40, 0, true, s); Check(!p.MaxOn, "turning it off twice while hot keeps it off");
        p = new Policy();
        p.Update(0, 80, 40, 0, true, s); p.Dismiss(); p.Update(12, 80, 40, 0, true, s); Check(!p.MaxOn, "turning it off during the 10 s wait keeps it off");
        p = new Policy();
        p.Update(0, 60, 40, 0, true, s); p.Dismiss(); p.Update(2, 80, 40, 0, true, s); p.Update(12, 80, 40, 0, true, s); Check(p.MaxOn, "turning it off while cool does not pause automatic");

        p = new Policy();
        for (int t = 0; t <= 10; t += 2) p.Update(t, 60, 40, 90, true, s);
        p.Update(12, 76, 40, 90, true, s); Check(p.MaxOn, "no wait inside a game");
        p.Dismiss(); p.Update(14, 85, 40, 0, true, s); p.Update(80, 85, 40, 0, true, s);
        Check(!p.Gaming && !p.MaxOn, "game ending does not undo turning it off");
        p.Update(82, 85, 40, 0, true, S); p.Update(84, 95, 40, 0, true, S); Check(!p.MaxOn, "gaming only: hot desktop stays off");
    }

    static void TestGpu()
    {
        var s = new Settings { GpuTrigger = 70 };
        var p = new Policy();
        p.Update(0, 60, 72, 0, true, s); p.Update(8, 60, 72, 0, true, s); Check(!p.MaxOn, "short GPU spike is ignored");
        p.Update(10, 60, 72, 0, true, s); Check(p.MaxOn && p.ByGpu, "a hot GPU starts max fan while the CPU is cool");
        p.Update(12, 80, 61, 0, true, s); p.Update(22, 80, 61, 0, true, s); Check(p.MaxOn && !p.ByGpu, "CPU joins");
        p.Update(24, 80, 60, 0, true, s); Check(p.MaxOn, "GPU cooling does not stop max fan the CPU still needs");
        p.Update(82, 65, 60, 0, true, s); Check(!p.MaxOn, "off when both have cooled");

        p = new Policy();
        for (int t = 0; t <= 10; t += 2) p.Update(t, 60, 60, 90, true, s);
        p.Update(12, 60, 70, 90, true, s); Check(p.MaxOn, "GPU has no wait inside a game");
        p.Update(14, 60, 0, 90, true, s); p.Update(40, 60, 0, 90, true, s); Check(p.MaxOn, "short missing GPU reading keeps state");
        p.Update(45, 60, 0, 90, true, s); Check(!p.MaxOn, "a sleeping GPU lets go of max fan");

        var off = new Settings { GpuAuto = false };
        p = new Policy(); p.Update(0, 60, 88, 0, true, off); p.Update(20, 60, 88, 0, true, off); Check(!p.MaxOn, "GPU switch off: GPU is ignored");
        p.Update(22, 80, 88, 0, true, off); p.Update(32, 80, 88, 0, true, off); Check(p.MaxOn, "GPU switch off: CPU still works");
        off = new Settings { Auto = false };
        p = new Policy(); p.Update(0, 95, 40, 0, true, off); p.Update(20, 95, 40, 0, true, off); Check(!p.MaxOn, "CPU switch off: CPU is ignored");
        p.Update(22, 95, 80, 0, true, off); p.Update(32, 95, 80, 0, true, off); Check(p.ByGpu, "CPU switch off: GPU still works");

        p = new Policy(); p.Update(0, 60, 80, 0, true, s); p.Update(10, 60, 80, 0, true, s); p.Dismiss();
        p.Update(12, 60, 80, 0, true, s); p.Update(30, 60, 80, 0, true, s); Check(!p.MaxOn && p.Dismissed, "turned off by hand stays off while the GPU is hot");
        p.Update(32, 60, 60, 0, true, s); Check(!p.Dismissed, "automatic returns once the GPU cools");

        var a = new Alerts(); a.Next(Snap(60, false), s);
        var g = Snap(60, true); g.Gpu = 72; g.ByGpu = true; Check(a.Next(g, s) == "Max fan on. GPU reached 72°C.", "alert names the GPU");
        var c = Snap(60, false); c.Gpu = 60; Check(a.Next(c, s) == "Max fan off. GPU cooled to 60°C.", "cooled alert names the GPU");
    }

    static Snapshot Snap(int cpu, bool max) { return new Snapshot { Cpu = cpu, MaxOn = max, Automatic = max, OnAc = true, Gaming = true }; }

    static void TestAlerts()
    {
        var a = new Alerts();
        Check(a.Next(Snap(60, false), S) == null, "no alert at start");
        Check(a.Next(Snap(76, true), S) == "Max fan on. CPU reached 76°C.", "auto on alert");
        Check(a.Next(Snap(74, true), S) == null, "no repeat");
        Check(a.Next(Snap(65, false), S) == "Max fan off. CPU cooled to 65°C.", "cooled alert");
        a.Next(Snap(76, true), S);
        var d = Snap(76, false); d.Dismissed = true; Check(a.Next(d, S) == null, "no alert when the user turned it off");
        a.Next(Snap(76, true), S);
        var u = Snap(76, false); u.OnAc = false; Check(a.Next(u, S).Contains("charger"), "unplugged alert");
        var m = Snap(60, true); m.Automatic = false; Check(a.Next(m, S) == null, "manual max is silent");

        a = new Alerts(); a.Next(Snap(80, true), S);
        var g = Snap(80, false); g.Gaming = false; Check(a.Next(g, S).Contains("game ended"), "game ended alert");
        var q = Snap(80, true); q.Gaming = false; a.Next(q, S); Check(a.Next(g, S) == null, "changing a setting is silent");

        a = new Alerts();
        a.Next(Snap(91, false), S); a.Next(Snap(92, false), S);
        Check(a.Next(Snap(93, false), S).Contains("93"), "hot after three readings");
        Check(a.Next(Snap(94, false), S) == null, "hot alert only once");
        a.Next(Snap(70, false), S); a.Next(Snap(91, false), S); a.Next(Snap(91, false), S);
        Check(a.Next(Snap(91, false), S) != null, "hot alert again after cooling");

        var e = new Snapshot { Error = "x" };
        a.Next(e, S); a.Next(e, S);
        Check(a.Next(e, S) != null && a.Next(e, S) == null, "error alert once, after three failures");
        var off = new Settings { AlertOn = false, AlertHot = false, AlertError = false, AlertOff = false };
        a = new Alerts(); a.Next(Snap(60, false), off); Check(a.Next(Snap(95, true), off) == null, "alerts can be disabled");
    }

    static void TestSettings()
    {
        Settings.Dir = Path.Combine(Path.GetTempPath(), "coldfront-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            Check(Settings.Load().Trigger == 75, "missing file gives defaults");
            Directory.CreateDirectory(Settings.Dir);
            var file = Path.Combine(Settings.Dir, "settings.txt");
            File.WriteAllLines(file, new[] { "auto=0", "trigger=80", "restore=2" });
            var s = Settings.Load(); Check(!s.Auto && s.Trigger == 80 && s.Restore == 2, "old settings file still loads");
            s.Fan1 = "Left = CPU"; s.Save(); s.Save();
            Check(Settings.Load().Fan1 == "Left = CPU", "text with = survives");
            Check(s.MayRunOn("82K8") && !s.MayRunOn("82JQ") && !s.MayRunOn(""), "only the tested model runs without asking");
            s.AcceptedModel = "82JQ"; s.Save(); s = Settings.Load(); s.Reset();
            Check(s.MayRunOn("82JQ") && !s.MayRunOn("82JU") && !s.MayRunOn(""), "an accepted laptop is remembered, another one is not");
            Check(s.Trigger == 75 && s.Restore == 2, "reset keeps the pending mode restore");
            File.WriteAllLines(file, new[] { "junk", "=", "Trigger=999", "GpuTrigger=5", "Warm=80", "Hot=10", "HotColor=red", "Fan2=   ", "History=7", "Restore=255", "Motion=x" });
            s = Settings.Load();
            Check(s.Trigger == 90 && s.GpuTrigger == 65 && s.Hot == 85 && s.HotColor == "#FF5A52" && s.Fan2 == "Fan 2" && s.History == 5 && s.Restore == 0 && s.Motion == 2, "bad values are repaired");

            var log = Path.Combine(Settings.Dir, "log.csv");
            Log.Write(Snap(76, true), "Max fan on, really");
            Log.Write(new Snapshot { Error = "line1\nline \"2\"" }, null);
            var lines = File.ReadAllLines(log);
            Check(lines.Length == 3 && lines[1].EndsWith(",1,1,1,1,\"Max fan on, really\"") && lines[2].EndsWith("\"ERROR line1 line '2'\""), "log lines");
            using (var f = File.Open(log, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { Log.Write(Snap(60, false), null); f.SetLength(6 * 1024 * 1024); }
            Log.Write(Snap(60, false), null);
            Check(File.ReadAllLines(log).Length == 2 && File.Exists(Path.Combine(Settings.Dir, "log.old.csv")), "log rolls over, and survives a locked file");
        }
        finally { if (Directory.Exists(Settings.Dir)) Directory.Delete(Settings.Dir, true); }
    }

    static void Main()
    {
        TestPolicy(); TestAlways(); TestGpu(); TestAlerts(); TestSettings();
        Console.WriteLine("logic tests passed");
    }
}
