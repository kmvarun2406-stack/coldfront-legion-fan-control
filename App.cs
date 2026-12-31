using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using D = System.Drawing;
using F = System.Windows.Forms;

[assembly: AssemblyTitle("Coldfront")]
[assembly: AssemblyProduct("Coldfront")]
[assembly: AssemblyVersion("2.0.0.0")]

class MainUi
{
    public readonly Window Window;
    readonly Settings settings;
    readonly Look look = new Look();
    readonly WindField wind;
    readonly FanDial fanA, fanB;
    readonly HeatDial dial, gpuDial;
    readonly HistoryGraph graph;
    readonly Grid root;
    readonly TextBlock status, autoText, hotkeyNote;
    readonly ToggleButton max;
    readonly Border panel;
    readonly RadioButton[] modes;
    readonly Control[] reactive;
    readonly DispatcherTimer frames = new DispatcherTimer(DispatcherPriority.Render);
    readonly DispatcherTimer saveDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
    DateTime lastFrame;
    Snapshot last;
    bool loading;     // true while code, not the user, changes the controls
    bool saveFailed;
    int waiting;      // newest request sent to the controller

    public Func<bool, int> MaxClicked = on => 0;
    public Func<int, int> ModeClicked = mode => 0;
    public Action SettingsChanged = delegate { };

    static readonly string[] ModeNames = { "Quiet", "Balanced", "Performance" };
    static readonly string[][] Swatches =
    {
        new[] { "#4CC2FF", "Ice blue" }, new[] { "#5B8CFF", "Blue" }, new[] { "#A78BFA", "Violet" }, new[] { "#FF7AC6", "Pink" }, new[] { "#2DD4BF", "Teal" },
        new[] { "#4ADE80", "Green" }, new[] { "#FFD24A", "Yellow" }, new[] { "#FF9D3B", "Orange" }, new[] { "#FF5A52", "Red" }, new[] { "#E8EEF2", "White" }
    };
    static readonly Dictionary<string, string> SliderText = new Dictionary<string, string>
    {
        { "Warm", "Warm at {0}°C" }, { "Hot", "Hot at {0}°C" }, { "Airflow", "Amount of air: {0}%" },
        { "CoolDown", "Turn off after cooling by {0}°C" }, { "GameLoad", "Counts as a game above {0}% NVIDIA load" }
    };

    public T Find<T>(string name) where T : class { return Window.FindName(name) as T; }

    public MainUi(Settings settings, History history)
    {
        this.settings = settings;
        using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("MainWindow.xaml"))
            Window = (Window)XamlReader.Load(s);
        using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Coldfront.ico"))
            if (s != null) Window.Icon = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);

        // Small or highly scaled screens: never open taller than the space above the taskbar.
        Fit(SystemParameters.WorkArea.Size);

        root = Find<Grid>("Root");
        status = Find<TextBlock>("Status"); autoText = Find<TextBlock>("AutoText"); hotkeyNote = Find<TextBlock>("HotkeyNote");
        max = Find<ToggleButton>("MaxFan"); panel = Find<Border>("Panel");
        modes = new[] { Find<RadioButton>("Mode1"), Find<RadioButton>("Mode2"), Find<RadioButton>("Mode3") };
        fanA = new FanDial(Find<Button>("FanA")); fanB = new FanDial(Find<Button>("FanB"));
        wind = new WindField(look); Find<Grid>("WindHost").Children.Add(wind);
        dial = new HeatDial(look, settings, "CPU"); Find<Grid>("DialHost").Children.Add(dial);
        gpuDial = new HeatDial(look, settings, "GPU"); Find<Grid>("GpuDialHost").Children.Add(gpuDial);
        graph = new HistoryGraph(look, history); Find<Grid>("GraphHost").Children.Add(graph);
        reactive = new Control[] { max, modes[0], modes[1], modes[2] };

        max.IsEnabled = fanA.Button.IsEnabled = fanB.Button.IsEnabled = false;
        max.Checked += delegate { if (!loading) AskMax(true); };
        max.Unchecked += delegate { if (!loading) AskMax(false); };
        fanA.Button.Click += delegate { AskMax(max.IsChecked != true); };
        fanB.Button.Click += delegate { AskMax(max.IsChecked != true); };
        for (int i = 0; i < 3; i++)
        {
            int mode = i + 1;
            modes[i].Checked += delegate { if (!loading) waiting = ModeClicked(mode); };
        }

        BindSettings();
        dial.ValueChanged += delegate { if (!loading) { settings.Trigger = (int)dial.Value; Changed(); } };
        gpuDial.ValueChanged += delegate { if (!loading) { settings.GpuTrigger = (int)gpuDial.Value; Changed(); } };
        saveDelay.Tick += delegate { Flush(); };
        Find<Button>("Reset").Click += delegate { settings.Reset(); Changed(); };
        Find<Button>("Customise").Click += delegate { OpenPanel(panel.Visibility != Visibility.Visible); };
        Find<Button>("Done").Click += delegate { OpenPanel(false); };

        frames.Tick += delegate
        {
            var now = DateTime.UtcNow;
            double dt = Math.Min(0.1, (now - lastFrame).TotalSeconds);
            lastFrame = now;
            Tick(dt);
        };
        Window.PreviewKeyDown += (o, e) => { if (e.Key == Key.Escape && panel.Visibility == Visibility.Visible) { OpenPanel(false); e.Handled = true; } };
        Window.Closing += delegate { OpenPanel(false); };  // commits a half-typed fan name
        Window.PreviewMouseMove += (o, e) => MouseAt(e.GetPosition(root));
        Window.MouseLeave += delegate { MouseAt(null); };
        Window.IsVisibleChanged += delegate { UpdateAnimation(); };
        Window.StateChanged += delegate { UpdateAnimation(); };
        Window.Activated += delegate { UpdateAnimation(); };
        Window.Deactivated += delegate { UpdateAnimation(); };
        Apply();
    }

    // Shrinks the content too, so the controls are never squeezed or cut off.
    public void Fit(Size screen)
    {
        double scale = Math.Min(1, Math.Min(screen.Width / Window.MinWidth, screen.Height / Window.MinHeight));
        if (scale < 1) Find<Grid>("Main").LayoutTransform = new ScaleTransform(scale, scale);
        Window.MinHeight = Math.Min(Window.MinHeight, screen.Height); Window.Height = Math.Min(Window.Height, screen.Height);
        Window.MinWidth = Math.Min(Window.MinWidth, screen.Width); Window.Width = Math.Min(Window.Width, screen.Width);
    }

    // ---- settings ----

    void BindSettings()
    {
        foreach (var name in new[] { "CoolColor", "WarmColor", "HotColor" })
            foreach (var s in Swatches)
            {
                var b = new RadioButton { GroupName = name, CommandParameter = s[0], ToolTip = s[1], Background = Look.Brush(Look.Hex(s[0]), 1) };
                b.SetResourceReference(FrameworkElement.StyleProperty, "Swatch");
                AutomationProperties.SetName(b, s[1]);
                Find<Panel>("S_" + name).Children.Add(b);
            }

        foreach (var field in Settings.Fields)
        {
            var f = field;
            var c = Window.FindName("S_" + f.Name);
            var check = c as CheckBox; var slider = c as Slider; var text = c as TextBox; var choice = c as Panel;
            if (check != null)
            {
                check.Checked += delegate { Set(f, true); };
                check.Unchecked += delegate { Set(f, false); };
            }
            if (slider != null) slider.ValueChanged += delegate { Set(f, (int)slider.Value); };
            if (text != null)
            {
                text.LostKeyboardFocus += delegate { Set(f, text.Text); };
                text.KeyDown += (o, e) => { if (e.Key == Key.Enter) Set(f, text.Text); };
            }
            if (choice != null)
                foreach (RadioButton b in choice.Children)
                {
                    var value = (string)b.CommandParameter;
                    b.Checked += delegate { Set(f, f.FieldType == typeof(int) ? (object)int.Parse(value) : value); };
                }
        }
    }

    void Set(FieldInfo f, object value)
    {
        if (loading || Equals(f.GetValue(settings), value)) return;
        f.SetValue(settings, value);
        Changed();
    }

    void Changed()
    {
        settings.Normalize();
        Apply();
        saveDelay.Stop(); saveDelay.Start();
        SettingsChanged();
    }

    public void Flush()
    {
        saveDelay.Stop();
        try { settings.Save(); saveFailed = false; }
        catch (IOException) { saveFailed = true; }
        catch (UnauthorizedAccessException) { saveFailed = true; }
        if (last != null) ShowStatus(last);
    }

    void LoadControls()
    {
        loading = true;
        foreach (var f in Settings.Fields)
        {
            var c = Window.FindName("S_" + f.Name);
            var v = f.GetValue(settings);
            if (c is CheckBox) ((CheckBox)c).IsChecked = (bool)v;
            if (c is Slider) ((Slider)c).Value = (int)v;
            if (c is TextBox) ((TextBox)c).Text = (string)v;
            if (c is Panel) foreach (RadioButton b in ((Panel)c).Children) b.IsChecked = (string)b.CommandParameter == v.ToString();
            string format;
            if (SliderText.TryGetValue(f.Name, out format)) Find<TextBlock>("L_" + f.Name).Text = string.Format(format, v);
        }
        dial.Value = settings.Trigger; gpuDial.Value = settings.GpuTrigger;
        dial.IsEnabled = settings.Auto; gpuDial.IsEnabled = settings.GpuAuto;
        loading = false;
    }

    bool AnyAuto { get { return settings.Auto || settings.GpuAuto; } }
    // "CPU 75°C or GPU 75°C", naming only the chips that are switched on.
    string Chips(int lower, string join)
    {
        string c = "CPU " + (settings.Trigger - lower) + "°C", g = "GPU " + (settings.GpuTrigger - lower) + "°C";
        return settings.Auto && settings.GpuAuto ? c + join + g : settings.Auto ? c : g;
    }

    // Brings the whole window in line with the settings.
    void Apply()
    {
        LoadControls();
        autoText.Text = AnyAuto
            ? "Starts at " + Chips(0, " or ") + (settings.Always ? "" : " in games") + ". Stops " + settings.CoolDown + "° lower, after 1 min or more. Drag a marker to change it."
            : "Off. Max fan only runs when you turn it on.";
        fanA.Name = settings.Fan1; fanB.Name = settings.Fan2;
        graph.Minutes = settings.History;
        Window.Topmost = settings.OnTop;
        if (!settings.MouseFx) MouseAt(null);
        ApplyTheme();
        UpdateAnimation();
        if (last != null) { ShowStatus(last); NameFans(last.MaxOn); }
    }

    public bool HotkeyFailed { set { hotkeyNote.Visibility = value ? Visibility.Visible : Visibility.Collapsed; } }

    // ---- look ----

    static bool WindowsIsLight(string key, bool fallback)
    {
        var v = Registry.GetValue("HKEY_CURRENT_USER\\Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize", key, null);
        return v is int ? (int)v != 0 : fallback;
    }
    public static bool TaskbarIsLight() { return WindowsIsLight("SystemUsesLightTheme", false); }

    Color Put(string key, string hex)
    {
        var c = Look.Hex(hex);
        Window.Resources[key] = Look.Brush(c, 1);
        return c;
    }

    public void ApplyTheme()
    {
        bool light = look.Light = settings.Theme == "light" || settings.Theme == "windows" && WindowsIsLight("AppsUseLightTheme", true);
        look.Bg = Put("Bg", light ? "#F3F5F7" : "#0E1114");
        Put("Raised", light ? "#E1E6EA" : "#181D22");
        Put("Hover", light ? "#D0D7DD" : "#262E36");
        look.Track = Put("Track", light ? "#87919B" : "#56616C");
        Put("Blade", light ? "#5C6772" : "#3A4550");
        look.Text = Put("Text", light ? "#12161A" : "#F1F4F6");
        look.Muted = Put("Muted", light ? "#47515B" : "#A5B0BA");
        SetAccent();
        int dark = light ? 0 : 1;
        DwmSetWindowAttribute(new WindowInteropHelper(Window).EnsureHandle(), 20, ref dark, 4);  // title bar follows the theme
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    void SetAccent()
    {
        look.Accent = Look.ForTemp(last != null && last.Error == null ? Math.Max(last.Cpu, last.Gpu) : 0, settings, look.Bg);
        Window.Resources["Accent"] = Look.Brush(look.Accent, 1);
        Window.Resources["OnAccent"] = Look.Brush(Look.Contrast(look.Accent, Colors.White) > Look.Contrast(look.Accent, Colors.Black) ? Colors.White : Colors.Black, 1);
        fanA.Accent = fanB.Accent = look.Accent;
        dial.InvalidateVisual(); gpuDial.InvalidateVisual(); graph.InvalidateVisual(); wind.InvalidateVisual();
    }

    void OpenPanel(bool open)
    {
        if (open == (panel.Visibility == Visibility.Visible)) return;
        if (open)
        {
            panel.Visibility = Visibility.Visible;
            if (SystemParameters.ClientAreaAnimation)
                ((TranslateTransform)panel.RenderTransform).BeginAnimation(TranslateTransform.XProperty,
                    new DoubleAnimation(panel.Width, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut } });
            Find<Button>("Done").Focus();
        }
        else
        {
            Find<Button>("Customise").Focus();  // also commits a half-typed fan name
            panel.Visibility = Visibility.Collapsed;
        }
    }

    // ---- motion ----

    void UpdateAnimation()
    {
        lastFrame = DateTime.UtcNow;
        bool calm = !SystemParameters.ClientAreaAnimation;
        wind.Count = calm || settings.Motion == 0 ? 0 : settings.Airflow * (settings.Motion == 2 ? 4 : 2);
        // Slower while another window, such as a game, has focus.
        frames.Interval = TimeSpan.FromMilliseconds(!Window.IsActive ? 66 : settings.Motion == 2 ? 16 : 33);
        frames.IsEnabled = Window.IsVisible && Window.WindowState != WindowState.Minimized && !calm;
        if (calm) { dial.Settle(); gpuDial.Settle(); wind.Tick(0); }
    }

    public void Tick(double dt)
    {
        fanA.Tick(dt); fanB.Tick(dt); dial.Tick(dt); gpuDial.Tick(dt);
        if (wind.ActualWidth > 0)
            wind.Sources = new[] { fanA.Button.TranslatePoint(new Point(105, 105), root), fanB.Button.TranslatePoint(new Point(105, 105), root) };
        wind.Flow = Math.Min(1, (fanA.Speed + fanB.Speed) / 2 / 4300);
        wind.Tick(dt);
    }

    public void MouseAt(Point? p)
    {
        if (!settings.MouseFx) p = null;
        wind.Mouse = p;
        if (!frames.IsEnabled) wind.InvalidateVisual();
        foreach (var c in reactive)
        {
            double close = 0;
            if (p != null && c.IsEnabled)
            {
                var at = root.TranslatePoint(p.Value, c);
                double dx = Math.Max(0, Math.Max(-at.X, at.X - c.ActualWidth)), dy = Math.Max(0, Math.Max(-at.Y, at.Y - c.ActualHeight));
                close = Math.Max(0, 1 - Math.Sqrt(dx * dx + dy * dy) / 130) * 0.7;
            }
            c.Tag = close;
        }
    }

    // ---- fan state ----

    void AskMax(bool on)
    {
        loading = true; max.IsChecked = on; loading = false;
        max.IsEnabled = fanA.Button.IsEnabled = fanB.Button.IsEnabled = false;
        status.Text = on ? "Turning on max fan..." : "Turning off max fan...";
        if (on && settings.Motion > 0 && SystemParameters.ClientAreaAnimation) { fanA.Burst(); fanB.Burst(); wind.Boost = 1; }
        waiting = MaxClicked(on);
    }

    void NameFans(bool on)
    {
        string tip = on ? "Click to turn off max fan" : "Click to turn on max fan";
        fanA.Button.ToolTip = fanB.Button.ToolTip = tip;
        AutomationProperties.SetName(fanA.Button, settings.Fan1 + ". " + tip);
        AutomationProperties.SetName(fanB.Button, settings.Fan2 + ". " + tip);
    }

    void ShowStatus(Snapshot s)
    {
        if (s.Handled < waiting) return;
        string text;
        if (s.Error != null) text = "Can't read the fans. Trying again. " + s.Error;
        else if (!s.OnAc) text = "On battery. Plug in the charger to use max fan.";
        else if (s.MaxOn)
            text = (s.Automatic ? (s.Gaming ? "Max fan is on for your game. " : (s.ByGpu ? "GPU" : "CPU") + " got hot, so max fan is on. ") : s.MinutesLeft > 0 ? "Max fan is on for " + s.MinutesLeft + " more min. " : "Max fan is on. ")
                 + (s.Mode >= 1 && s.Mode <= 3 ? ModeNames[s.Mode - 1] + " mode applies when it turns off." : "");
        else if (s.Gaming && AnyAuto) text = s.Dismissed ? "Game detected. Automatic max fan is paused until it ends." : "Game detected. Max fan starts at " + Chips(0, " or ") + ".";
        else if (s.Dismissed && AnyAuto) text = "Automatic max fan is paused until " + Chips(settings.CoolDown, " and ") + ".";
        else if (s.Fan1 > 3000) text = "Max fan is off. The fans take about a minute to slow down.";
        else text = "Lenovo is controlling the fans.";
        status.Text = saveFailed ? "Couldn't save your settings. They will be lost when you exit." : text;
        status.ToolTip = s.Error;
    }

    public void Show(Snapshot s)
    {
        last = s;
        bool ok = s.Error == null;
        fanA.Show(ok ? s.Fan1 : (int?)null); fanB.Show(ok ? s.Fan2 : (int?)null);
        dial.Temp = ok ? s.Cpu : 0; gpuDial.Temp = ok ? s.Gpu : 0;
        if (ok) SetAccent();  // also redraws the graph
        if (!frames.IsEnabled) { dial.Settle(); gpuDial.Settle(); }
        ShowStatus(s);
        if (s.Handled < waiting) return;  // taken before the user's last click

        loading = true;
        max.IsEnabled = fanA.Button.IsEnabled = fanB.Button.IsEnabled = ok && s.OnAc;
        for (int i = 0; i < 3; i++) modes[i].IsEnabled = ok && (i < 2 || s.OnAc);
        if (ok)
        {
            max.IsChecked = s.MaxOn;
            max.Content = s.MaxOn ? "Turn off max fan" : "Turn on max fan";
            NameFans(s.MaxOn);
            for (int i = 0; i < 3; i++) modes[i].IsChecked = s.Mode == i + 1;
        }
        loading = false;
    }
}

static class Icons
{
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

    // The clone owns its own handle, so the original can be freed. Leaking one per update would exhaust GDI.
    public static D.Icon Number(string text, Color c)
    {
        using (var bmp = new D.Bitmap(32, 32))
        {
            using (var g = D.Graphics.FromImage(bmp))
            using (var font = new D.Font("Segoe UI", text.Length > 2 ? 17 : 25, D.FontStyle.Bold, D.GraphicsUnit.Pixel))
            using (var brush = new D.SolidBrush(D.Color.FromArgb(c.R, c.G, c.B)))
            using (var fmt = new D.StringFormat(D.StringFormat.GenericTypographic) { Alignment = D.StringAlignment.Center, LineAlignment = D.StringAlignment.Center })
            {
                g.TextRenderingHint = D.Text.TextRenderingHint.AntiAliasGridFit;
                g.DrawString(text, font, brush, new D.RectangleF(0, 0, 32, 32), fmt);
            }
            IntPtr h = bmp.GetHicon();
            try { using (var i = D.Icon.FromHandle(h)) return (D.Icon)i.Clone(); }
            finally { DestroyIcon(h); }
        }
    }
}

static class Memory
{
    [DllImport("kernel32.dll")] static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr min, IntPtr max);

    // Runs once after the window closes: frees it, then hands idle pages back to Windows.
    public static void Trim()
    {
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        using (var p = System.Diagnostics.Process.GetCurrentProcess()) SetProcessWorkingSetSize(p.Handle, new IntPtr(-1), new IntPtr(-1));
    }
}

static class App
{
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr window, int id);

    [STAThread]
    static int Main(string[] args)
    {
#if PREVIEW
        return Preview.Run(args);
#else
        bool first;
        using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\ColdfrontShow", out first))
        {
            if (first) Run(show); else show.Set();  // already running: bring that window up instead
        }
        return 0;
#endif
    }

    static bool ModelOk(Settings settings)
    {
        string model = Hardware.Model();
        if (settings.MayRunOn(model)) return true;
        var answer = MessageBox.Show("Coldfront has only been tested on the Legion S7 15ACH6 (82K8). "
            + (model == "" ? "This laptop's model could not be read." : "This laptop is " + model + ".")
            + "\n\nFan control may not work here, or may behave in unexpected ways. Continue anyway?",
            "Coldfront", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return false;
        settings.AcceptedModel = model;
        try { settings.Save(); } catch (IOException) { } catch (UnauthorizedAccessException) { }  // then it asks again next time
        return true;
    }

    static void Run(EventWaitHandle show)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var settings = Settings.Load();
        if (!ModelOk(settings)) return;  // before anything touches the fans
        var history = new History();
        MainUi ui = null;  // exists only while the window is open
        var alerts = new Alerts();
        var tray = new F.NotifyIcon { Text = "Coldfront", Icon = Icons.Number("--", Look.ForTemp(0, settings, TaskbarColor())), Visible = true };
        Snapshot now = null;
        bool quitting = false;
        string iconKey = null;

        var controller = new Controller(settings, s => app.Dispatcher.BeginInvoke((Action)delegate
        {
            if (quitting) return;
            now = s;
            if (s.Error == null) history.Add(DateTime.UtcNow, s.Cpu, Math.Max(s.Fan1, s.Fan2));
            if (ui != null) ui.Show(s);
            string text = s.Error != null ? "!" : s.Cpu.ToString();
            var color = Look.ForTemp(s.Error != null ? 100 : s.Cpu, settings, TaskbarColor());
            if (iconKey != text + color)
            {
                iconKey = text + color;
                var old = tray.Icon;
                tray.Icon = Icons.Number(text, color);
                old.Dispose();
            }
            tray.Text = s.Error != null ? "Coldfront: can't read the fans"
                : "CPU " + s.Cpu + "°C, fans " + s.Fan1 + " / " + s.Fan2 + " RPM" + (s.MaxOn ? ", max on" : "");
            var alert = alerts.Next(s, settings);
            Log.Write(s, alert);
            if (alert != null) tray.ShowBalloonTip(5000, "Coldfront", alert, F.ToolTipIcon.None);
        }));
        Action toggle = delegate { if (now != null && now.Error == null && now.OnAc) controller.RequestMax(!now.MaxOn); };

        var keys = new HwndSource(new HwndSourceParameters("ColdfrontKeys") { WindowStyle = 0, ParentWindow = new IntPtr(-3) });  // message-only window
        var handle = keys.Handle;
        keys.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) =>
        {
            if (msg == 0x0312) { toggle(); handled = true; }  // WM_HOTKEY
            return IntPtr.Zero;
        });
        bool registered = false;
        Action hotkey = delegate
        {
            if (settings.Hotkey && !registered) registered = RegisterHotKey(handle, 1, 0x4003, 0x4D);  // Ctrl+Alt+M, no repeat while held
            if (!settings.Hotkey && registered) { UnregisterHotKey(handle, 1); registered = false; }
            if (ui != null) ui.HotkeyFailed = settings.Hotkey && !registered;
        };
        hotkey();

        var trim = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        trim.Tick += delegate { trim.Stop(); if (ui == null) Memory.Trim(); };
        Action open = delegate
        {
            if (quitting) return;
            if (ui == null)
            {
                ui = new MainUi(settings, history) { MaxClicked = controller.RequestMax, ModeClicked = controller.RequestMode };
                ui.SettingsChanged = delegate { hotkey(); controller.SettingsChanged(); };
                ui.Window.Closed += delegate { ui.Flush(); ui = null; trim.Start(); };
                hotkey();
                if (now != null) ui.Show(now);
            }
            ui.Window.Show(); if (ui.Window.WindowState == WindowState.Minimized) ui.Window.WindowState = WindowState.Normal;
            ui.Window.Activate();
        };
        Action quit = delegate
        {
            if (quitting) return;
            quitting = true;
            tray.Visible = false;
            if (ui != null) ui.Flush();
            if (!controller.Stop())
                MessageBox.Show("Coldfront could not return the fans to Lenovo's control. Press Fn+Q to change mode, or restart the laptop.", "Coldfront");
            app.Shutdown();
        };

        var menu = new F.ContextMenuStrip();
        menu.Items.Add("Open Coldfront", null, delegate { open(); });
        var maxItem = menu.Items.Add("Turn on max fan", null, delegate { toggle(); });
        menu.Items.Add("Exit", null, delegate { quit(); });
        menu.Opening += delegate
        {
            maxItem.Text = now != null && now.MaxOn ? "Turn off max fan" : "Turn on max fan";
            maxItem.Enabled = now != null && now.Error == null && now.OnAc;
        };
        tray.ContextMenuStrip = menu;
        tray.MouseClick += (o, e) => { if (e.Button == F.MouseButtons.Left) open(); };
        tray.BalloonTipClicked += delegate { open(); };

        app.SessionEnding += delegate { quit(); };
        SystemEvents.UserPreferenceChanged += delegate { app.Dispatcher.BeginInvoke((Action)delegate { if (ui != null) ui.ApplyTheme(); }); };
        ThreadPool.RegisterWaitForSingleObject(show, delegate { app.Dispatcher.BeginInvoke(open); }, null, -1, false);

        AppDomain.CurrentDomain.UnhandledException += delegate { controller.Stop(); };  // even a crash hands the fans back
        controller.Start();
        open();
        app.Run();
        tray.Dispose();
    }

    static Color TaskbarColor() { return Look.Hex(MainUi.TaskbarIsLight() ? "#EEEEEE" : "#1C1C1C"); }
}
