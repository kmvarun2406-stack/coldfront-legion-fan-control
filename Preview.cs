// Build-time only: makes the icon, renders the window to PNG and clicks through the controls. Never touches the fans.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

static class Preview
{
    static string dir;
    static int failures;
    static readonly StringWriter log = new StringWriter();

    public static int Run(string[] args)
    {
        dir = args[0];
        Settings.Dir = Path.Combine(dir, "settings");  // never the user's own settings
        if (Directory.Exists(Settings.Dir)) Directory.Delete(Settings.Dir, true);
        new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        if (args.Length > 1) return args[1] == "frames" ? Frames() : MemoryTest();
        try
        {
            MakeIcon();
            Shots();
            Controls();
            Speed();
        }
        catch (Exception e) { failures++; log.WriteLine("FAIL " + e); }
        log.WriteLine(failures == 0 ? "window tests passed" : failures + " window test(s) failed");
        File.WriteAllText(Path.Combine(dir, "window-test.txt"), log.ToString());
        return failures;
    }

    static void Check(bool ok, string what) { if (!ok) { failures++; log.WriteLine("FAIL " + what); } }
    static void Pump(int ms)
    {
        var frame = new DispatcherFrame();
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        t.Tick += delegate { t.Stop(); frame.Continue = false; };
        t.Start();
        Dispatcher.PushFrame(frame);
    }

    static History history = new History();

    static string Mb()
    {
        using (var p = Process.GetCurrentProcess()) return p.PrivateMemorySize64 / 1048576 + " MB private, " + p.WorkingSet64 / 1048576 + " MB in RAM";
    }

    static WeakReference OpenAndClose(string label)
    {
        var ui = Open(new Settings { Theme = "dark" });
        ui.Window.Left = 0;
        ui.Show(Snap(60, 4300));
        Click(ui.Find<Button>("Customise"));
        Pump(3000);
        log.WriteLine(label + " open:    " + Mb());
        ui.Window.Close();
        return new WeakReference(ui);
    }

    // Separate process, so other tests do not affect the numbers.
    static int MemoryTest()
    {
        log.WriteLine("before window: " + Mb());
        for (int i = 1; i <= 3; i++)
        {
            var gone = OpenAndClose("window " + i);
            Pump(1500); Memory.Trim(); Pump(1500);
            log.WriteLine("window " + i + " in tray: " + Mb());
            Check(!gone.IsAlive, "window " + i + " is freed");
        }
        log.WriteLine(failures == 0 ? "memory test passed" : "memory test failed");
        File.WriteAllText(Path.Combine(dir, "memory-test.txt"), log.ToString());
        return failures;
    }

    // Frames for the README animation: the CPU heats up, max fan starts, the CPU cools. Sample values.
    static int Frames()
    {
        var ui = Open(new Settings { Theme = "dark" });
        FillGraph(ui, 50, 1500);
        ((HistoryGraph)ui.Find<Grid>("GraphHost").Children[0]).PointAt(null);
        var start = DateTime.UtcNow;
        const int count = 160;
        for (int i = -60; i < count; i++)
        {
            double t = Math.Max(0, i) / (double)count;
            bool max = t > 0.28 && t < 0.62;  // 75 degrees on the way up, 65 on the way down
            double heat = t < 0.4 ? t / 0.4 : t < 0.8 ? 1 - (t - 0.4) / 0.4 : 0;
            double fast = t < 0.28 ? 0 : t < 0.34 ? (t - 0.28) / 0.06 : t < 0.65 ? 1 : 1 - (t - 0.65) / 0.35;
            if (i % 8 == 0)
            {
                var s = Snap((int)(49 + 35 * heat * heat * (3 - 2 * heat)), (int)(15 + 28 * fast) * 100);
                s.Fan2 = Math.Min(4300, s.Fan2); s.MaxOn = s.Automatic = max; s.Mode = 2;
                if (i >= 0) history.Add(start.AddSeconds(i * 0.6), s.Cpu, s.Fan1);
                ui.Show(s);
            }
            for (int k = 0; k < 2; k++) ui.Tick(0.014);
            if (i >= 0) Save(ui, "frame-" + i.ToString("000"));
        }
        ui.Window.Close();
        return 0;
    }

    static MainUi Open(Settings s)
    {
        var ui = new MainUi(s, history);
        ui.Window.ShowInTaskbar = false; ui.Window.ShowActivated = false;
        ui.Window.WindowStartupLocation = WindowStartupLocation.Manual; ui.Window.Left = -5000; ui.Window.Top = 0;
        ui.Window.Show();
        ui.Window.UpdateLayout();
        return ui;
    }

    static Snapshot Snap(int cpu, int rpm) { return new Snapshot { Fan1 = rpm, Fan2 = rpm + 100, Cpu = cpu, Gpu = 41, Mode = 1, OnAc = true, Handled = int.MaxValue }; }

    static BitmapSource Picture(Visual v, int w, int h) { var b = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); b.Render(v); return b; }
    static void Save(MainUi ui, string name)
    {
        ui.Window.UpdateLayout();
        var root = (FrameworkElement)ui.Window.Content;
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(Picture(ui.Window, (int)root.ActualWidth, (int)root.ActualHeight)));
        using (var f = File.Create(Path.Combine(dir, name + ".png"))) png.Save(f);
    }

    static void FillGraph(MainUi ui, int cpu, int rpm)
    {
        var graph = (HistoryGraph)ui.Find<Grid>("GraphHost").Children[0];
        history.Items.Clear();
        for (int i = 150; i > 0; i--)
        {
            double t = (150 - i) / 150.0;
            history.Add(DateTime.UtcNow.AddSeconds(-2 * i), (int)(46 + (cpu - 46) * t + 6 * Math.Sin(i * 0.23)), t > 0.7 ? rpm : 1500 + (i % 3) * 100);
        }
        graph.PointAt(520);
    }

    static void Shots()
    {
        Shot("dark-cool", new Settings { Theme = "dark" }, Snap(47, 1500), new Point(560, 330), false);
        var hot = Snap(83, 4200); hot.MaxOn = hot.Automatic = hot.Gaming = true; hot.Mode = 3; hot.Gpu = 77;
        Shot("dark-hot", new Settings { Theme = "dark" }, hot, new Point(860, 180), false);
        var battery = Snap(66, 1900); battery.OnAc = false; battery.Mode = 2;
        Shot("light-battery", new Settings { Theme = "light" }, battery, new Point(500, 600), false);
        Shot("panel", new Settings { Theme = "dark", CoolColor = "#A78BFA", Fan1 = "Left", Fan2 = "Right" }, Snap(50, 2400), new Point(500, 600), true);
    }

    static void Shot(string name, Settings s, Snapshot snap, Point mouse, bool panel)
    {
        var ui = Open(s);
        FillGraph(ui, snap.Cpu, snap.Fan1);
        ui.Show(snap);
        ui.MouseAt(mouse);
        if (panel) { Click(ui.Find<Button>("Customise")); Pump(300); }
        for (int i = 0; i < 200; i++) ui.Tick(0.016);
        Save(ui, name);
        ui.Window.Close();
    }

    static void Click(UIElement e)
    {
        var peer = UIElementAutomationPeer.CreatePeerForElement(e);
        var invoke = peer.GetPattern(PatternInterface.Invoke) as IInvokeProvider;
        var toggle = peer.GetPattern(PatternInterface.Toggle) as IToggleProvider;
        var select = peer.GetPattern(PatternInterface.SelectionItem) as ISelectionItemProvider;
        if (invoke != null) invoke.Invoke(); else if (toggle != null) toggle.Toggle(); else select.Select();
        Pump(20);  // Invoke raises the click on the next message
    }

    static void Controls()
    {
        var s = new Settings { Theme = "dark" };
        var ui = Open(s);
        var asked = new List<string>();
        int ticket = 0, changes = 0;
        ui.MaxClicked = on => { asked.Add("max " + on); return ++ticket; };
        ui.ModeClicked = m => { asked.Add("mode " + m); return ++ticket; };
        ui.SettingsChanged = delegate { changes++; };
        var max = ui.Find<ToggleButton>("MaxFan"); var fan = ui.Find<Button>("FanA");
        Check(!max.IsEnabled && !fan.IsEnabled, "max is disabled before the first reading");

        ui.Show(Snap(50, 1500));
        Check(asked.Count == 0, "showing a reading sends nothing");
        Click(fan);
        Check(asked.Count == 1 && asked[0] == "max True", "clicking a fan asks for max");
        Check(!max.IsEnabled, "no double click while waiting");
        var old = Snap(50, 1500); old.Handled = 0; ui.Show(old);
        Check(max.IsChecked == true && !max.IsEnabled, "an older reading does not undo the click");
        var on1 = Snap(50, 4300); on1.MaxOn = true; on1.Handled = ticket; ui.Show(on1);
        Check(max.IsEnabled && (string)max.Content == "Turn off max fan", "max on is shown");
        Click(max); Check(asked[asked.Count - 1] == "max False", "button turns max off");
        ui.Show(Snap(50, 1500));
        Click(ui.Find<RadioButton>("Mode2")); Check(asked[asked.Count - 1] == "mode 2", "mode button asks for mode 2");

        int before = asked.Count;
        var bat = Snap(50, 1500); bat.OnAc = false; ui.Show(bat);
        Check(!max.IsEnabled && !fan.IsEnabled && !ui.Find<RadioButton>("Mode3").IsEnabled && ui.Find<RadioButton>("Mode1").IsEnabled, "battery limits controls");
        ui.Show(new Snapshot { Error = "Access denied", Handled = int.MaxValue });
        Check(!max.IsEnabled && ui.Find<TextBlock>("Status").Text.StartsWith("Can't read"), "error is shown");
        ui.Show(Snap(50, 1500)); Check(max.IsEnabled && asked.Count == before, "recovers after an error");

        Click(ui.Find<Button>("Customise"));
        Check(ui.Find<Border>("Panel").Visibility == Visibility.Visible, "panel opens");
        foreach (var f in Settings.Fields)
        {
            var c = ui.Window.FindName("S_" + f.Name);
            if (f.Name == "Trigger" || f.Name == "GpuTrigger" || f.Name == "Restore" || f.Name == "AcceptedModel") continue;
            Check(c != null, f.Name + " has a control");
            int was = changes; var v0 = f.GetValue(s);
            if (c is CheckBox) Click((CheckBox)c);
            else if (c is Slider) { var sl = (Slider)c; sl.Value = sl.Value > sl.Minimum + 5 ? sl.Value - 5 : sl.Value + 5; }
            else if (c is TextBox) { ((TextBox)c).Text = "Test " + f.Name; ((TextBox)c).RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, (TextBox)c, max) { RoutedEvent = Keyboard.LostKeyboardFocusEvent }); }
            else if (c is Panel)
                foreach (RadioButton b in ((Panel)c).Children) if (b.IsChecked != true) { Click(b); break; }
            Check(changes > was && !Equals(v0, f.GetValue(s)), f.Name + " changes its setting");
        }
        foreach (var sw in ui.Find<Panel>("S_CoolColor").Children) Click((RadioButton)sw);

        var dial = (HeatDial)ui.Find<Grid>("DialHost").Children[0];
        Check(!dial.IsEnabled, "dial marker is off when auto is off");
        s.Auto = true; dial.Value = 82; Check(s.Trigger == 82, "dial sets the trigger");
        dial.Value = 500; Check(s.Trigger == 90, "dial cannot leave its range");
        var gpuDial = (HeatDial)ui.Find<Grid>("GpuDialHost").Children[0];
        Check(!gpuDial.IsEnabled, "GPU marker is off when GPU auto is off");
        s.GpuAuto = true; gpuDial.Value = 70; Check(s.GpuTrigger == 70 && s.Trigger == 90, "each dial sets only its own trigger");
        Pump(500); Check(Settings.Load().Trigger == 90, "changes are saved");

        s.Restore = 2;
        Click(ui.Find<Button>("Reset"));
        Check(s.Trigger == 75 && s.Fan1 == "Fan 1" && s.Restore == 2 && dial.Value == 75 && ui.Find<TextBox>("S_Fan1").Text == "Fan 1", "reset restores defaults");
        Click(ui.Find<Button>("Done")); Check(ui.Find<Border>("Panel").Visibility == Visibility.Collapsed, "panel closes");

        // Every colour choice must stay readable in both themes.
        foreach (var bg in new[] { "#0E1114", "#F3F5F7" })
            foreach (RadioButton b in ui.Find<Panel>("S_CoolColor").Children)
                for (int t = 0; t <= 110; t += 5)
                {
                    var set = new Settings { CoolColor = (string)b.CommandParameter, HotColor = (string)b.CommandParameter };
                    Check(Look.Contrast(Look.ForTemp(t, set, Look.Hex(bg)), Look.Hex(bg)) >= 4.5, "contrast " + b.CommandParameter + " at " + t);
                }

        foreach (var size in new[] { new Size(1100, 660), new Size(1700, 1000) })
        {
            ui.Window.Width = size.Width; ui.Window.Height = size.Height; ui.Window.UpdateLayout(); Pump(50);
            for (int i = 0; i < 100; i++) ui.Tick(0.016);
            Save(ui, "size-" + (int)size.Width);
        }
        ui.Fit(new Size(960, 560));
        ui.Window.Width = 960; ui.Window.Height = 560; ui.Window.UpdateLayout(); Pump(50);
        for (int i = 0; i < 100; i++) ui.Tick(0.016);
        Save(ui, "size-small");
        Check(max.ActualWidth >= 220 && ui.Find<Grid>("GraphHost").ActualHeight >= 150, "controls keep their size on a small screen");
        ui.Window.Close();
    }

    // CPU cost of the busiest setting, with the window drawing at full rate for a few seconds.
    static void Speed()
    {
        var ui = Open(new Settings { Theme = "dark", Airflow = 100 });
        ui.Window.Left = 0; ui.Window.Activate();
        ui.Show(Snap(60, 4300));
        Pump(1000);
        var p = Process.GetCurrentProcess(); var cpu = p.TotalProcessorTime; var sw = Stopwatch.StartNew();
        Pump(5000);
        p.Refresh();
        log.WriteLine("maximum motion CPU: " + ((p.TotalProcessorTime - cpu).TotalSeconds / sw.Elapsed.TotalSeconds / Environment.ProcessorCount * 100).ToString("n1") + "% of the laptop, focused=" + ui.Window.IsActive + ", render tier " + (RenderCapability.Tier >> 16));
        ui.Window.Close();
    }

    static void MakeIcon()
    {
        var images = new List<byte[]>();
        var sizes = new[] { 16, 24, 32, 48, 64, 256 };
        foreach (int n in sizes)
        {
            var v = new DrawingVisual();
            using (var dc = v.RenderOpen())
            {
                dc.DrawRoundedRectangle(Look.Brush(Look.Hex("#10202C"), 1), null, new Rect(0, 0, n, n), n * 0.2, n * 0.2);
                dc.PushTransform(new ScaleTransform(n / 64.0, n / 64.0));
                var pen = new Pen(Look.Brush(Look.Hex("#7AD4FF"), 1), n < 32 ? 6 : 4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                for (int i = 0; i < 6; i++)
                {
                    dc.PushTransform(new RotateTransform(i * 60, 32, 32));
                    dc.DrawLine(pen, new Point(32, 32), new Point(32, 9));
                    if (n >= 24) { dc.DrawLine(pen, new Point(32, 19), new Point(25, 13)); dc.DrawLine(pen, new Point(32, 19), new Point(39, 13)); }
                    dc.Pop();
                }
                dc.Pop();
            }
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(Picture(v, n, n)));
            using (var m = new MemoryStream()) { png.Save(m); images.Add(m.ToArray()); }
        }
        using (var w = new BinaryWriter(File.Create(Path.Combine(dir, "Coldfront.ico"))))
        {
            w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
            int at = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                w.Write((byte)(sizes[i] % 256)); w.Write((byte)(sizes[i] % 256)); w.Write((short)0);
                w.Write((short)1); w.Write((short)32); w.Write(images[i].Length); w.Write(at);
                at += images[i].Length;
            }
            foreach (var b in images) w.Write(b);
        }
    }
}
