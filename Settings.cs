using System;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;

// Every public field is saved as Name=value, and drives the control named S_Name in the window.
class Settings
{
    public bool Auto = true, GpuAuto = true, Always = true, MouseFx = true, OnTop, Hotkey;
    public bool AlertOn = true, AlertOff = true, AlertHot = true, AlertError = true;
    public int Trigger = 75, GpuTrigger = 75, CoolDown = 10, GameLoad = 40, MaxMinutes;
    public int Warm = 65, Hot = 80, Motion = 2, Airflow = 60, History = 5;
    public string Theme = "windows", CoolColor = "#4CC2FF", WarmColor = "#FF9D3B", HotColor = "#FF5A52";
    public string Fan1 = "Fan 1", Fan2 = "Fan 2";
    public string AcceptedModel = "";  // untested laptop the user chose to run on anyway
    public int Restore;  // mode to go back to while max fan is on; survives a crash. 0 = none

    public static string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Coldfront");
    static string FilePath { get { return Path.Combine(Dir, "settings.txt"); } }
    public static FieldInfo[] Fields { get { return typeof(Settings).GetFields(BindingFlags.Public | BindingFlags.Instance); } }

    readonly object gate = new object();

    public static Settings Load()
    {
        var s = new Settings();
        string[] lines;
        try { lines = File.ReadAllLines(FilePath); } catch (IOException) { return s; } catch (UnauthorizedAccessException) { return s; }
        foreach (var line in lines)
        {
            int eq = line.IndexOf('=');
            if (eq < 1) continue;
            string key = line.Substring(0, eq), value = line.Substring(eq + 1);
            var f = Array.Find(Fields, x => string.Equals(x.Name, key, StringComparison.OrdinalIgnoreCase));
            int n;
            if (f == null) continue;
            if (f.FieldType == typeof(string)) f.SetValue(s, value);
            else if (int.TryParse(value, out n)) f.SetValue(s, f.FieldType == typeof(bool) ? (object)(n != 0) : n);
        }
        s.Normalize();
        return s;
    }

    public void Save()
    {
        lock (gate)
        {
            Directory.CreateDirectory(Dir);
            var temp = FilePath + ".new";
            File.WriteAllLines(temp, Array.ConvertAll(Fields, f =>
            {
                var v = f.GetValue(this);
                return f.Name + "=" + (v is bool ? ((bool)v ? "1" : "0") : v.ToString());
            }));
            // Swap in one step, so a crash cannot leave half a file.
            if (File.Exists(FilePath)) File.Replace(temp, FilePath, null); else File.Move(temp, FilePath);
        }
    }

    public void Reset()
    {
        var fresh = new Settings();
        foreach (var f in Fields) if (f.Name != "Restore" && f.Name != "AcceptedModel") f.SetValue(this, f.GetValue(fresh));
    }

    public bool MayRunOn(string model) { return model == "82K8" || model != "" && model == AcceptedModel; }

    static int Clamp(int v, int min, int max) { return Math.Max(min, Math.Min(max, v)); }
    static int OneOf(int v, int fallback, params int[] allowed) { return Array.IndexOf(allowed, v) >= 0 ? v : fallback; }
    static string Colour(string v, string fallback) { return v != null && Regex.IsMatch(v, "^#[0-9A-Fa-f]{6}$") ? v : fallback; }
    static string Name(string v, string fallback)
    {
        v = Regex.Replace(v ?? "", "\\s+", " ").Trim();
        return v == "" ? fallback : v.Length > 14 ? v.Substring(0, 14).Trim() : v;
    }

    // Settings can be edited by hand, so nothing from the file is trusted.
    public void Normalize()
    {
        Trigger = Clamp(Trigger, 65, 90);
        GpuTrigger = Clamp(GpuTrigger, 65, 90);
        CoolDown = Clamp(CoolDown, 5, 20);
        GameLoad = Clamp(GameLoad, 20, 80);
        MaxMinutes = OneOf(MaxMinutes, 0, 0, 10, 30, 60);
        Warm = Clamp(Warm, 50, 80);
        Hot = Clamp(Hot, Warm + 5, 95);
        Motion = Clamp(Motion, 0, 2);
        Airflow = Clamp(Airflow, 10, 100);
        History = OneOf(History, 5, 5, 15, 30);
        if (Theme != "dark" && Theme != "light") Theme = "windows";
        CoolColor = Colour(CoolColor, "#4CC2FF"); WarmColor = Colour(WarmColor, "#FF9D3B"); HotColor = Colour(HotColor, "#FF5A52");
        Fan1 = Name(Fan1, "Fan 1"); Fan2 = Name(Fan2, "Fan 2");
        if (Restore < 1 || Restore > 3) Restore = 0;
    }
}

class Snapshot
{
    public int Fan1, Fan2, Cpu, Gpu, Mode;
    public bool MaxOn, Automatic, ByGpu, OnAc, Gaming, Dismissed;
    public int MinutesLeft;  // manual max fan timer, 0 = no timer
    public int Handled;      // last UI request this snapshot includes
    public double Load;      // NVIDIA 3D load, percent
    public string Error;
}
