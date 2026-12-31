using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Management;
using Microsoft.Win32;

// Lenovo firmware calls, verified on Legion S7 15ACH6 (82K8), BIOS HACN46WW.
class Hardware
{
    public const int Custom = 255;  // max fan is ignored in every other mode
    ManagementObject fan, game;

    // Lenovo's model code, such as 82K8. Empty if Windows does not say.
    public static string Model()
    {
        try
        {
            using (var s = new ManagementObjectSearcher("SELECT Model FROM Win32_ComputerSystem"))
                foreach (ManagementObject o in s.Get()) return ((o["Model"] as string) ?? "").Trim();
        }
        catch (Exception) { }  // unknown counts as untested, so the user is asked
        return "";
    }

    static ManagementObject First(string cls)
    {
        using (var s = new ManagementObjectSearcher("root\\WMI", "SELECT * FROM " + cls))
            foreach (ManagementObject o in s.Get()) return o;
        throw new InvalidOperationException("This laptop has no Lenovo fan control (" + cls + ").");
    }

    // Cached objects can go stale, for example after sleep. Forget them so the next reading starts fresh.
    public void Reset() { fan = null; game = null; }

    static object Call(ManagementObject o, string method, string arg, object value, string result)
    {
        ManagementBaseObject input = null;
        if (arg != null) { input = o.GetMethodParameters(method); input[arg] = value; }
        using (var r = o.InvokeMethod(method, input, null)) return result == null ? null : r[result];
    }

    ManagementObject Fan { get { return fan ?? (fan = First("LENOVO_FAN_METHOD")); } }
    ManagementObject Game { get { return game ?? (game = First("LENOVO_GAMEZONE_DATA")); } }

    public int Rpm(int id) { return Convert.ToInt32(Call(Fan, "Fan_GetCurrentFanSpeed", "FanID", (byte)id, "CurrentFanSpeed")); }
    public int CpuTemp() { return Convert.ToInt32(Call(Fan, "Fan_GetCurrentSensorTemperature", "SensorID", (byte)3, "CurrentSensorTemperature")); }
    public int GpuTemp() { return Convert.ToInt32(Call(Fan, "Fan_GetCurrentSensorTemperature", "SensorID", (byte)4, "CurrentSensorTemperature")); }
    public bool Full() { return Convert.ToBoolean(Call(Fan, "Fan_Get_FullSpeed", null, null, "Status")); }
    public void SetFull(bool on) { Call(Fan, "Fan_Set_FullSpeed", "Status", on, null); }
    public int Mode() { return Convert.ToInt32(Call(Game, "GetSmartFanMode", null, null, "Data")); }
    public void SetMode(int mode) { Call(Game, "SetSmartFanMode", "Data", (uint)mode, null); }
}

// NVIDIA 3D load from Windows counters. nvidia-smi would keep the GPU awake.
class GpuLoad
{
    Dictionary<string, CounterSample> last = new Dictionary<string, CounterSample>();
    readonly PerformanceCounterCategory category = new PerformanceCounterCategory("GPU Engine");

    static List<string> NvidiaLuids()
    {
        var found = new List<string>();
        using (var root = Registry.LocalMachine.OpenSubKey("SOFTWARE\\Microsoft\\DirectX"))
        {
            if (root == null) return found;
            foreach (var name in root.GetSubKeyNames())
                using (var k = root.OpenSubKey(name))
                {
                    var desc = k.GetValue("Description") as string;
                    var luid = k.GetValue("AdapterLuid");
                    if (desc == null || luid == null || desc.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    long v = Convert.ToInt64(luid);
                    found.Add(string.Format(CultureInfo.InvariantCulture, "luid_0x{0:x8}_0x{1:x8}_", (uint)(v >> 32), (uint)v));
                }
        }
        return found;
    }

    public double Read()
    {
        var luids = NvidiaLuids();
        var now = new Dictionary<string, CounterSample>();
        double total = 0;
        var data = category.ReadCategory()["Utilization Percentage"];
        if (data != null)
            foreach (InstanceData d in data.Values)
            {
                var name = d.InstanceName.ToLowerInvariant();
                if (!name.EndsWith("engtype_3d") || !luids.Exists(name.Contains)) continue;
                now[name] = d.Sample;
                CounterSample old;
                if (last.TryGetValue(name, out old)) total += CounterSample.Calculate(old, d.Sample);
            }
        last = now;
        return Math.Min(100, total);
    }
}
