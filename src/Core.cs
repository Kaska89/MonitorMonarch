//##/##/## Monitor Monarch ##/##/## Monitors, Settings & Theme ##/##/##
//////////////////////////////////////////////////////////////////////#
    //### Kaska Young
        //### 12/21/26
        //##//##//## Read monitor info // Load & Save settings // Match Windows colors ##//##//##

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace MonitorMonarch
{
    //## One physical monitor // All coordinates are real pixels
    class Mon
    {
        public IntPtr Handle; public Rectangle Bounds, Work; public bool Primary;
        public string Device, Id; public int Number; public float Scale;

        public string Label { get { return "Monitor " + Number + (Primary ? " (main)" : ""); } }

        //## Loop through connected monitors // Read bounds, work area, hardware ID & scale // Sort from left to right
        public static List<Mon> All()
        {
            var list = new List<Mon>();
            Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, delegate(IntPtr h, IntPtr dc, IntPtr r, IntPtr l)
            {
                var i = new MONITORINFOEX { Size = Marshal.SizeOf(typeof(MONITORINFOEX)) };
                if (!Native.GetMonitorInfo(h, ref i)) return true;
                var d = new DISPLAY_DEVICE { Size = Marshal.SizeOf(typeof(DISPLAY_DEVICE)) };
                Native.EnumDisplayDevices(i.Device, 0, ref d, 1);
                int dx, dy; if (Native.GetDpiForMonitor(h, 0, out dx, out dy) != 0) dx = 96;
                int num; int.TryParse(new string(i.Device.Where(char.IsDigit).ToArray()), out num);
                list.Add(new Mon
                {
                    Handle = h, Bounds = i.Monitor.ToRectangle(), Work = i.Work.ToRectangle(), Primary = (i.Flags & 1) != 0,
                    Device = i.Device, Id = string.IsNullOrEmpty(d.Id) ? i.Device : d.Id, Number = num, Scale = dx / 96f
                });
                return true;
            }, IntPtr.Zero);
            return list.OrderBy(m => m.Bounds.X).ThenBy(m => m.Bounds.Y).ToList();
        }

        //## Find the monitor a window is on
        public static Mon Of(IntPtr hwnd)
        {
            IntPtr h = Native.MonitorFromWindow(hwnd, 2);
            var all = All();
            return all.FirstOrDefault(m => m.Handle == h) ?? all.First();
        }

        //## Combine all monitors into one big rectangle
        public static Rectangle Union(IEnumerable<Mon> mons)
        {
            return mons.Select(m => m.Bounds).Aggregate(Rectangle.Union);
        }

        //## Build a text fingerprint of the setup // Changes when a monitor is added, removed, moved, resized or rescaled
        public static string Signature()
        {
            return string.Join("|", All().Select(m => m.Id + m.Bounds + m.Scale + m.Primary));
        }
    }

    //## Settings file next to the program // Stored as sections of KVPs // UI thread only
    class Settings
    {
        readonly Dictionary<string, Dictionary<string, string>> data =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        public static string Folder;
        static string FilePath { get { return Path.Combine(Folder, "MonitorMonarch.ini"); } }

        //## Sections the settings window must not overwrite // Slideshow position & app launch counts
        static readonly string[] Runtime = { "State", "Launches" };

        //## Try to write in the program's own folder // Fall back to AppData if it is read only
        public static void FindFolder()
        {
            string exe = AppDomain.CurrentDomain.BaseDirectory;
            try
            {
                string t = Path.Combine(exe, ".monitormonarch-write-test");
                File.WriteAllText(t, ""); File.Delete(t); Folder = exe;
            }
            catch
            {
                Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MonitorMonarch");
                Directory.CreateDirectory(Folder);
            }
        }

        //## Open the settings file // Skip blank lines & comments // Store KVPs by section
        public static Settings Load()
        {
            var s = new Settings();
            if (!File.Exists(FilePath)) return s;
            string sec = "";
            foreach (string raw in File.ReadAllLines(FilePath, Encoding.UTF8))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == ';') continue;
                if (line[0] == '[' && line.EndsWith("]")) { sec = line.Substring(1, line.Length - 2); continue; }
                int eq = line.IndexOf('=');
                if (eq > 0) s.Set(sec, line.Substring(0, eq).Trim(), line.Substring(eq + 1).Trim());
            }
            return s;
        }

        //## Write to a temp file first // Swap it in so a crash can't ruin the settings
        public void Save()
        {
            try
            {
                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, Dump(x => true), new UTF8Encoding(false));
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null); else File.Move(tmp, FilePath);
            }
            catch (Exception e) { Log.Write("Could not save settings: " + e.Message); }
        }

        //## Turn the chosen sections into text // Also used to compare old & new settings
        public string Dump(Func<string, bool> pick)
        {
            var b = new StringBuilder();
            foreach (var s in data.Where(x => pick(x.Key)).OrderBy(x => x.Key))
            {
                b.Append('[').Append(s.Key).Append("]\r\n");
                foreach (var kv in s.Value.OrderBy(x => x.Key)) b.Append(kv.Key).Append('=').Append(kv.Value).Append("\r\n");
                b.Append("\r\n");
            }
            return b.ToString();
        }

        //## Copy settings // Skip the runtime sections unless asked
        public Settings Clone() { var s = new Settings(); s.CopyFrom(this, true); return s; }

        public void CopyFrom(Settings o, bool withRuntime)
        {
            foreach (var k in data.Keys.Where(k => withRuntime || !Runtime.Contains(k)).ToList()) data.Remove(k);
            foreach (var kv in o.data)
                if (withRuntime || !Runtime.Contains(kv.Key))
                    data[kv.Key] = new Dictionary<string, string>(kv.Value, StringComparer.OrdinalIgnoreCase);
        }

        //## Read a value // Return the default if it is missing or invalid
        public string Get(string sec, string key, string def)
        {
            Dictionary<string, string> d; string v;
            return data.TryGetValue(sec, out d) && d.TryGetValue(key, out v) ? v : def;
        }
        public int Int(string sec, string key, int def)
        {
            int v; return int.TryParse(Get(sec, key, ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : def;
        }
        public bool Bool(string sec, string key, bool def) { return Int(sec, key, def ? 1 : 0) != 0; }

        //## Store a value // Create the section if needed
        public void Set(string sec, string key, string v)
        {
            Dictionary<string, string> d;
            if (!data.TryGetValue(sec, out d)) data[sec] = d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            d[key] = v;
        }
        public void Set(string sec, string key, int v) { Set(sec, key, v.ToString(CultureInfo.InvariantCulture)); }
        public void Set(string sec, string key, bool v) { Set(sec, key, v ? 1 : 0); }
        public IEnumerable<string> Keys(string sec)
        {
            Dictionary<string, string> d; return data.TryGetValue(sec, out d) ? d.Keys.ToArray() : new string[0];
        }
    }

    //## Append errors to a log file // Start over once it gets too big
    static class Log
    {
        public static void Write(string s)
        {
            try
            {
                string f = Path.Combine(Settings.Folder, "MonitorMonarch.log");
                if (File.Exists(f) && new FileInfo(f).Length > 200000) File.Delete(f);
                File.AppendAllText(f, DateTime.Now.ToString("s") + "  " + s + "\r\n");
            }
            catch { }
        }
    }

    //## Store colors that follow the Windows light/dark setting & accent color
    static class Theme
    {
        public static Color Back, Hover, Active, Text, Dim, Accent, Line;

        //## Read light/dark mode & accent color from the registry // Build the shades from them
        public static void Load()
        {
            bool light = Reg(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0) != 0;
            int a = Reg(@"Software\Microsoft\Windows\DWM", "AccentColor", unchecked((int)0xFFD77800));
            Accent = Color.FromArgb(a & 255, (a >> 8) & 255, (a >> 16) & 255);
            Back = light ? Color.FromArgb(238, 238, 238) : Color.FromArgb(16, 16, 16);
            Line = Accent;
            //## Match the accent colored taskbar if the user turned that on // Palette holds 8 RGBA shades // Shade 6 = taskbar background
            byte[] pal = null;
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent")) if (k != null) pal = k.GetValue("AccentPalette") as byte[];
            if (!light && pal != null && pal.Length >= 28)
            {
                bool tinted = Reg(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "ColorPrevalence", 0) != 0;
                if (tinted) Back = Color.FromArgb(pal[24], pal[25], pal[26]);
                Line = tinted ? Color.FromArgb(179, 179, 179) : Color.FromArgb(pal[4], pal[5], pal[6]);
            }
            Hover = light ? Color.FromArgb(218, 218, 220) : Mix(Back, 0.10);
            Active = light ? Color.FromArgb(252, 252, 252) : Mix(Back, 0.17);
            Text = light ? Color.FromArgb(20, 20, 20) : Color.FromArgb(242, 242, 242);
            Dim = light ? Color.FromArgb(95, 95, 95) : Color.FromArgb(165, 165, 170);
        }

        static Color Mix(Color c, double w) { return Color.FromArgb((int)(c.R + (255 - c.R) * w), (int)(c.G + (255 - c.G) * w), (int)(c.B + (255 - c.B) * w)); }
        static int Reg(string key, string name, int def)
        {
            using (var k = Registry.CurrentUser.OpenSubKey(key))
            {
                object v = k == null ? null : k.GetValue(name);
                return v is int ? (int)v : def;
            }
        }

        public static Font Font(float px, FontStyle st) { return new Font("Segoe UI", px, st, GraphicsUnit.Pixel); }
    }
}
