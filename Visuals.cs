using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

// Current colours, shared by everything that draws itself.
class Look
{
    public bool Light;
    public Color Accent, Bg, Text, Muted, Track;

    public static Color Hex(string s) { return (Color)ColorConverter.ConvertFromString(s); }
    public static Color Mix(Color a, Color b, double t)
    {
        t = Math.Max(0, Math.Min(1, t));
        return Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
    }

    static double Channel(byte c) { double v = c / 255.0; return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); }
    static double Luminance(Color c) { return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B); }
    public static double Contrast(Color a, Color b)
    {
        double x = Luminance(a), y = Luminance(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    // Any colour the user picks stays readable: shift it towards black or white until it is.
    public static Color Readable(Color c, Color bg)
    {
        var goal = Luminance(bg) > 0.4 ? Colors.Black : Colors.White;
        var result = c;
        for (int i = 1; i <= 20 && Contrast(result, bg) < 4.6; i++) result = Mix(c, goal, i / 20.0);
        return result;
    }

    public static Color ForTemp(int temp, Settings s, Color bg)
    {
        Color cool = Hex(s.CoolColor), warm = Hex(s.WarmColor), hot = Hex(s.HotColor);
        var c = temp <= s.Warm ? Mix(cool, warm, (temp - (s.Warm - 10)) / 10.0) : Mix(warm, hot, (temp - s.Warm) / (double)(s.Hot - s.Warm));
        return Readable(c, bg);
    }

    public static SolidColorBrush Brush(Color c, double alpha)
    {
        var b = new SolidColorBrush(Color.FromArgb((byte)(alpha * 255), c.R, c.G, c.B));
        b.Freeze();
        return b;
    }

    public static FormattedText Words(Visual v, string text, double size, Color c, bool bold)
    {
        return new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Bahnschrift, Segoe UI"), FontStyles.Normal, bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal),
            size, Brush(c, 1), VisualTreeHelper.GetDpi(v).PixelsPerDip);
    }
}

// Air leaving both fans and crossing the window. It bends around the mouse.
class WindField : FrameworkElement
{
    class Streak { public double X, Y, Lane, Speed, Phase; }
    const int Levels = 6;
    readonly List<Streak> streaks = new List<Streak>();
    readonly Random random = new Random(7);
    readonly Look look;
    readonly Pen[] pens = new Pen[Levels];
    Color penColor;
    double time;

    public Point[] Sources = new Point[0];
    public double SourceRadius = 95;
    public Point? Mouse;
    public double Flow, Boost;
    public int Count;

    public WindField(Look look) { this.look = look; IsHitTestVisible = false; ClipToBounds = true; }

    void Launch(Streak s, bool anywhere)
    {
        var src = Sources[random.Next(Sources.Length)];
        double offset = (random.NextDouble() + random.NextDouble() - 1) * SourceRadius;
        s.X = anywhere ? src.X + random.NextDouble() * (ActualWidth - src.X) : src.X + random.NextDouble() * SourceRadius;
        s.Y = src.Y + offset;
        s.Lane = src.Y + offset * 2.1;  // the stream widens as it leaves the fan
        s.Speed = 0.6 + random.NextDouble() * 0.8;
        s.Phase = random.NextDouble() * 6.28;
    }

    public void Tick(double dt)
    {
        time += dt;
        Boost = Math.Max(0, Boost - dt * 1.2);
        if (Sources.Length > 0 && ActualWidth > 0)
        {
            while (streaks.Count > Count) streaks.RemoveAt(streaks.Count - 1);
            while (streaks.Count < Count) { var s = new Streak(); Launch(s, true); streaks.Add(s); }
            double speed = 50 + 620 * Flow + 700 * Boost;
            foreach (var s in streaks)
            {
                s.X += s.Speed * speed * dt;
                s.Y += (s.Lane - s.Y) * dt * 0.9 + Math.Sin(time * 1.4 + s.Phase + s.X * 0.009) * 14 * dt;
                if (Mouse != null)
                {
                    double dx = s.X - Mouse.Value.X, dy = s.Y - Mouse.Value.Y, d2 = dx * dx + dy * dy;
                    if (d2 < 14400) s.Y += (dy >= 0 ? 1 : -1) * (1 - d2 / 14400) * (90 + speed * 0.4) * dt;
                }
                if (s.X > ActualWidth + 60) Launch(s, false);
            }
        }
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (Mouse != null)
        {
            var glow = new RadialGradientBrush(Color.FromArgb(look.Light ? (byte)36 : (byte)46, look.Accent.R, look.Accent.G, look.Accent.B), Color.FromArgb(0, look.Accent.R, look.Accent.G, look.Accent.B));
            dc.DrawEllipse(glow, null, Mouse.Value, 210, 210);
        }
        if (streaks.Count == 0 || Sources.Length == 0) return;

        if (pens[0] == null || penColor != look.Accent)
        {
            penColor = look.Accent;
            for (int i = 0; i < Levels; i++)
            {
                pens[i] = new Pen(Look.Brush(penColor, (i + 1) * (look.Light ? 0.085 : 0.075)), 1.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                pens[i].Freeze();
            }
        }
        // One shape per opacity level: a few draw calls instead of hundreds.
        var shapes = new StreamGeometry[Levels];
        var open = new StreamGeometryContext[Levels];
        for (int i = 0; i < Levels; i++) { shapes[i] = new StreamGeometry(); open[i] = shapes[i].Open(); }
        double start = Sources[0].X, length = 10 + 60 * Flow + 60 * Boost;
        foreach (var s in streaks)
        {
            double along = (s.X - start) / Math.Max(1, ActualWidth - start);
            double strength = Math.Min(1, along * 7 + 0.15) * (1 - Math.Min(1, along * 1.5) * 0.85) * (0.55 + 0.45 * s.Speed / 1.4);
            int level = Math.Max(0, Math.Min(Levels - 1, (int)(strength * Levels)));
            double slope = (s.Lane - s.Y) * 0.0016;
            open[level].BeginFigure(new Point(s.X, s.Y), false, false);
            open[level].LineTo(new Point(s.X - length * s.Speed, s.Y - slope * length), true, false);
        }
        for (int i = 0; i < Levels; i++) { open[i].Close(); shapes[i].Freeze(); dc.DrawGeometry(null, pens[i], shapes[i]); }
    }
}

// A fan that is also the max fan button.
class FanDial
{
    public readonly Button Button;
    readonly RotateTransform spin = new RotateTransform(0, 105, 105);
    readonly TextBlock rpmText, name;
    readonly DropShadowEffect glow = new DropShadowEffect { ShadowDepth = 0, BlurRadius = 30, Opacity = 0.9 };
    readonly Ellipse wave;
    double shown, target;

    public FanDial(Button button)
    {
        Button = button;
        var dial = new Grid { Width = 210, Height = 210 };
        wave = new Ellipse { StrokeThickness = 3, Opacity = 0, IsHitTestVisible = false, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(1, 1) };
        wave.SetResourceReference(Shape.StrokeProperty, "Accent");
        dial.Children.Add(wave);

        var ring = new Ellipse { StrokeThickness = 5, Effect = glow };
        ring.SetResourceReference(Shape.StrokeProperty, "Accent");
        ring.SetResourceReference(Shape.FillProperty, "Raised");
        dial.Children.Add(ring);

        var blades = new Canvas { Width = 210, Height = 210, RenderTransform = spin };
        var shape = Geometry.Parse("M 96,66 C 86,45 90,25 110,14 C 124,14 134,18 141,25 C 124,36 117,50 117,67 Z");
        for (int i = 0; i < 9; i++)
        {
            var blade = new Path { Data = shape, RenderTransform = new RotateTransform(i * 40, 105, 105) };
            blade.SetResourceReference(Shape.FillProperty, "Blade");
            blades.Children.Add(blade);
        }
        dial.Children.Add(blades);

        var hub = new Ellipse { Width = 98, Height = 98 };
        hub.SetResourceReference(Shape.FillProperty, "Bg");
        dial.Children.Add(hub);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        rpmText = new TextBlock { Text = "--", FontSize = 28, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center };
        name = new TextBlock { FontSize = 13, MaxWidth = 84, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        text.Children.Add(rpmText);
        text.Children.Add(name);
        dial.Children.Add(text);
        button.Content = dial;
    }

    public string Name { set { name.Text = value; } }
    public Color Accent { set { if (glow.Color != value) glow.Color = value; } }
    public double Speed { get { return shown; } }

    public void Show(int? rpm)
    {
        target = rpm ?? 0;
        rpmText.Text = rpm == null ? "--" : rpm.ToString();
    }

    public void Burst()
    {
        var ease = new QuarticEase { EasingMode = EasingMode.EaseOut };
        var time = TimeSpan.FromMilliseconds(700);
        var grow = new DoubleAnimation(1, 1.35, time) { EasingFunction = ease };
        ((ScaleTransform)wave.RenderTransform).BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        ((ScaleTransform)wave.RenderTransform).BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        wave.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, 0, time) { EasingFunction = ease });
    }

    // Slower than real life: true speed would only blur or appear to run backwards.
    public void Tick(double dt)
    {
        shown += (target - shown) * Math.Min(1, dt * 2.5);
        spin.Angle = (spin.Angle + shown / 4300 * 600 * dt) % 360;
    }
}

// CPU temperature arc. Its Value is the max fan trigger: drag the marker or use the arrow keys.
class HeatDial : RangeBase
{
    const double Low = 30, High = 100, From = 135, Sweep = 270, R = 100;
    readonly Look look;
    readonly Settings settings;
    readonly string chip;
    double shown = Low;
    int temp;
    bool dragging, hover;

    public HeatDial(Look look, Settings settings, string chip)
    {
        this.look = look; this.settings = settings; this.chip = chip;
        LayoutTransform = new ScaleTransform(0.8, 0.8);  // two dials share the row
        Minimum = 65; Maximum = 90; SmallChange = 1; LargeChange = 5;
        Focusable = true; FocusVisualStyle = null; Width = 280; Height = 250;
        System.Windows.Automation.AutomationProperties.SetName(this, chip + " temperature that starts max fan");
        IsEnabledChanged += delegate { InvalidateVisual(); };
    }

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() { return new System.Windows.Automation.Peers.RangeBaseAutomationPeer(this); }

    Point Centre { get { return new Point(ActualWidth / 2, 128); } }
    static double Angle(double t) { return From + Sweep * (Math.Max(Low, Math.Min(High, t)) - Low) / (High - Low); }
    Point At(double angle, double r) { double a = angle * Math.PI / 180; return new Point(Centre.X + Math.Cos(a) * r, Centre.Y + Math.Sin(a) * r); }

    public int Temp { set { temp = value; InvalidateVisual(); } }

    public void Tick(double dt)
    {
        double goal = temp > 0 ? temp : Low;
        if (Math.Abs(goal - shown) < 0.05) return;
        shown += (goal - shown) * Math.Min(1, dt * 4);
        InvalidateVisual();
    }

    // Without animation the arc jumps straight to the value.
    public void Settle() { shown = temp > 0 ? temp : Low; InvalidateVisual(); }

    double ValueAt(Point p)
    {
        double a = Math.Atan2(p.Y - Centre.Y, p.X - Centre.X) * 180 / Math.PI;
        double rel = (a - From + 720) % 360;
        if (rel > Sweep) rel = rel > (Sweep + 360) / 2 ? 0 : Sweep;
        return Math.Max(Minimum, Math.Min(Maximum, Math.Round(Low + rel / Sweep * (High - Low))));
    }

    bool OnRing(Point p) { double d = (p - Centre).Length; return d > R - 24 && d < R + 34; }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        var p = e.GetPosition(this);
        if (!OnRing(p)) return;
        Focus();
        dragging = CaptureMouse();
        Value = ValueAt(p);
        e.Handled = true;
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        bool over = OnRing(p);
        Cursor = over || dragging ? Cursors.Hand : null;
        if (over != hover) { hover = over; InvalidateVisual(); }
        if (dragging) Value = ValueAt(p);
    }
    protected override void OnMouseLeave(MouseEventArgs e) { hover = false; InvalidateVisual(); }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { if (dragging) ReleaseMouseCapture(); }
    protected override void OnLostMouseCapture(MouseEventArgs e) { dragging = false; InvalidateVisual(); }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        double step = e.Key == Key.Up || e.Key == Key.Right ? SmallChange : e.Key == Key.Down || e.Key == Key.Left ? -SmallChange
                    : e.Key == Key.PageUp ? LargeChange : e.Key == Key.PageDown ? -LargeChange : 0;
        if (step == 0) return;
        Value = Math.Max(Minimum, Math.Min(Maximum, Value + step));
        e.Handled = true;
    }
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) { InvalidateVisual(); }
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) { InvalidateVisual(); }
    protected override void OnValueChanged(double o, double n) { base.OnValueChanged(o, n); InvalidateVisual(); }

    void Arc(DrawingContext dc, double a, double b, Pen pen)
    {
        if (b - a < 0.2) return;
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(At(a, R), false, false);
            c.ArcTo(At(b, R), new Size(R, R), 0, b - a > 180, SweepDirection.Clockwise, true, false);
        }
        dc.DrawGeometry(null, pen, g);
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        var own = Look.ForTemp(temp, settings, look.Bg);  // each dial shows its own chip's heat
        dc.DrawEllipse(Look.Brush(look.Bg, 0.72), null, Centre, R, R);
        Arc(dc, From, From + Sweep, new Pen(Look.Brush(look.Track, 0.55), 12) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
        Arc(dc, From, Angle(shown), new Pen(Look.Brush(own, 1), 12) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
        for (int t = 30; t <= 100; t += 10) dc.DrawLine(new Pen(Look.Brush(look.Muted, 0.7), 1.5), At(Angle(t), R - 12), At(Angle(t), R - 18));

        var big = Look.Words(this, temp > 0 ? temp + "°" : "--", 66, own, true);
        dc.DrawText(big, new Point(Centre.X - big.Width / 2 + (temp > 0 ? 7 : 0), Centre.Y - big.Height / 2 - 6));
        var label = Look.Words(this, chip, 17, look.Muted, false);
        dc.DrawText(label, new Point(Centre.X - label.Width / 2, Centre.Y + 32));

        double a = Angle(Value);
        double alpha = IsEnabled ? 1 : 0.4;
        double size = dragging ? 13 : hover ? 12 : 10;
        dc.DrawEllipse(Look.Brush(look.Text, alpha), new Pen(Look.Brush(look.Bg, 1), 3), At(a, R), size, size);
        if (IsKeyboardFocused) dc.DrawEllipse(null, new Pen(Look.Brush(look.Text, 1), 2), At(a, R), size + 5, size + 5);
        var mark = Look.Words(this, (int)Value + "°", 17, look.Text, true);
        mark.SetForegroundBrush(Look.Brush(look.Text, IsEnabled ? 1 : 0.6));
        var m = At(a, R + 28);
        dc.DrawText(mark, new Point(m.X - mark.Width / 2, m.Y - mark.Height / 2));
    }
}

// Readings for the graph. Lives outside the window, which is unloaded in the tray.
class History
{
    public struct Sample { public DateTime At; public int Cpu, Rpm; }
    public readonly List<Sample> Items = new List<Sample>();

    public void Add(DateTime at, int cpu, int rpm)
    {
        Items.Add(new Sample { At = at, Cpu = cpu, Rpm = rpm });
        Items.RemoveAll(s => (at - s.At).TotalMinutes > 31);
    }
}

// Temperature and fan speed over the last minutes, with exact values under the mouse.
class HistoryGraph : FrameworkElement
{
    readonly List<History.Sample> samples;
    readonly Look look;
    double? mouseX;
    public int Minutes = 5;

    public HistoryGraph(Look look, History history) { this.look = look; samples = history.Items; ClipToBounds = true; }

    protected override void OnMouseMove(MouseEventArgs e) { mouseX = e.GetPosition(this).X; InvalidateVisual(); }
    protected override void OnMouseLeave(MouseEventArgs e) { mouseX = null; InvalidateVisual(); }
    public void PointAt(double? x) { mouseX = x; InvalidateVisual(); }

    const double Left = 34, Right = 44, Top = 34, Bottom = 24;
    double Y(double part) { return Top + (ActualHeight - Top - Bottom) * (1 - Math.Max(0, Math.Min(1, part))); }

    void Line(DrawingContext dc, List<History.Sample> list, Func<History.Sample, Point> point, Pen pen)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
            for (int i = 0; i < list.Count; i++)
            {
                // A gap in readings, such as sleep, is left empty instead of drawn across.
                if (i == 0 || (list[i].At - list[i - 1].At).TotalSeconds > 15) c.BeginFigure(point(list[i]), false, false);
                else c.LineTo(point(list[i]), true, true);
            }
        dc.DrawGeometry(null, pen, g);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 200 || h < 90) return;
        dc.DrawRoundedRectangle(Look.Brush(look.Bg, 0.8), new Pen(Look.Brush(look.Track, 0.45), 1), new Rect(0.5, 0.5, w - 1, h - 1), 8, 8);
        for (int t = 40; t <= 100; t += 20)
        {
            double y = Y((t - 30) / 70.0);
            dc.DrawLine(new Pen(Look.Brush(look.Track, 0.3), 1), new Point(Left, y), new Point(w - Right, y));
            var n = Look.Words(this, t + "°", 12, look.Muted, false);
            dc.DrawText(n, new Point(Left - n.Width - 6, y - n.Height / 2));
        }
        foreach (int r in new[] { 0, 2000, 4000 })
        {
            var n = Look.Words(this, r == 0 ? "0" : r / 1000 + "k", 12, look.Muted, false);
            dc.DrawText(n, new Point(w - Right + 8, Y(r / 4500.0) - n.Height / 2));
        }
        var cpuKey = Look.Words(this, "CPU temperature", 13, look.Accent, true);
        var rpmKey = Look.Words(this, "Fan RPM", 13, look.Text, true);
        dc.DrawText(cpuKey, new Point(14, 10));
        dc.DrawText(rpmKey, new Point(28 + cpuKey.Width, 10));
        var span = Look.Words(this, Minutes + " min ago", 12, look.Muted, false);
        dc.DrawText(span, new Point(Left, h - 19));
        var nowText = Look.Words(this, "Now", 12, look.Muted, false);
        dc.DrawText(nowText, new Point(w - Right - nowText.Width, h - 19));

        if (samples.Count < 2)
        {
            var wait = Look.Words(this, "The graph fills in as readings arrive.", 14, look.Muted, false);
            dc.DrawText(wait, new Point((w - wait.Width) / 2, (h - wait.Height) / 2));
            return;
        }
        var end = samples[samples.Count - 1].At;
        var seen = samples.FindAll(s => (end - s.At).TotalMinutes <= Minutes);
        double plot = w - Left - Right;
        Func<History.Sample, double> x = s => w - Right - (end - s.At).TotalMinutes / Minutes * plot;
        Line(dc, seen, s => new Point(x(s), Y(s.Rpm / 4500.0)), new Pen(Look.Brush(look.Text, 0.75), 1.6) { DashStyle = new DashStyle(new double[] { 3, 2 }, 0), LineJoin = PenLineJoin.Round });
        Line(dc, seen, s => new Point(x(s), Y((s.Cpu - 30) / 70.0)), new Pen(Look.Brush(look.Accent, 1), 2.6) { LineJoin = PenLineJoin.Round });

        if (mouseX == null) return;
        var near = seen[0];
        foreach (var s in seen) if (Math.Abs(x(s) - mouseX.Value) < Math.Abs(x(near) - mouseX.Value)) near = s;
        double px = x(near);
        dc.DrawLine(new Pen(Look.Brush(look.Text, 0.6), 1), new Point(px, Top), new Point(px, h - Bottom));
        dc.DrawEllipse(Look.Brush(look.Accent, 1), null, new Point(px, Y((near.Cpu - 30) / 70.0)), 4.5, 4.5);
        dc.DrawEllipse(Look.Brush(look.Text, 1), null, new Point(px, Y(near.Rpm / 4500.0)), 4, 4);
        int ago = (int)(end - near.At).TotalSeconds;
        string when = ago < 3 ? "now" : ago < 60 ? ago + " s ago" : ago / 60 + " min " + ago % 60 + " s ago";
        var tip = Look.Words(this, near.Cpu + "°C, " + near.Rpm + " RPM, " + when, 13, look.Text, true);
        dc.DrawText(tip, new Point(w - 14 - tip.Width, 10));
    }
}
