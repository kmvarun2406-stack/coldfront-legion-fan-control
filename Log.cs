using System;
using System.Globalization;
using System.IO;

// One line per reading, for checking a gaming session afterwards. Keeps two files of up to 5 MB, about two days each.
static class Log
{
    const long Limit = 5 * 1024 * 1024;
    const string Header = "time,cpu,gpu,fan1,fan2,nvidia_load,mode,max,auto,game,plugged_in,event";

    public static void Write(Snapshot s, string alert)
    {
        try
        {
            Directory.CreateDirectory(Settings.Dir);
            var file = Path.Combine(Settings.Dir, "log.csv");
            var info = new FileInfo(file);
            if (info.Exists && info.Length > Limit)
            {
                var old = Path.Combine(Settings.Dir, "log.old.csv");
                File.Delete(old);
                File.Move(file, old);
            }
            string note = s.Error != null ? "ERROR " + s.Error : alert ?? "";
            string line = string.Format(CultureInfo.InvariantCulture, "{0:yyyy-MM-dd HH:mm:ss},{1},{2},{3},{4},{5:0},{6},{7},{8},{9},{10},\"{11}\"",
                DateTime.Now, s.Cpu, s.Gpu, s.Fan1, s.Fan2, s.Load, s.Mode, s.MaxOn ? 1 : 0, s.Automatic ? 1 : 0, s.Gaming ? 1 : 0, s.OnAc ? 1 : 0,
                note.Replace("\"", "'").Replace("\r", " ").Replace("\n", " "));
            File.AppendAllText(file, (File.Exists(file) ? "" : Header + Environment.NewLine) + line + Environment.NewLine);
        }
        catch (IOException) { }  // a locked log must never stop fan control
        catch (UnauthorizedAccessException) { }
    }
}
