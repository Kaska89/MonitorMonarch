//##/##/## Monitor Monarch ##/##/## Main Taskbar Reader ##/##/##
///////////////////////////////////////////////////////////////#
    //### Kaska Young
        //### 12/21/26
        //##//##//## Find every part of the real taskbar // Match app buttons to open windows ##//##//##

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Accessibility;

namespace MonitorMonarch
{
    //## One app button on the main taskbar // Holds its name, spot & matching windows
    class TaskButton
    {
        public string Name; public Rectangle R; public int Child; public string AppId; public object Element; public bool Running; public List<Win> Windows = new List<Win>();
    }

    //## Read the layout of the real Windows taskbar // Lets the extra taskbars copy it exactly // Windows 10 = classic windows, Windows 11 = UI Automation
    class MainBar : IDisposable
    {
        public IntPtr Hwnd; public bool Found; public Rectangle Bounds;
        public Rectangle Start, Search, TaskView, Weather, Chevron, Icons, Clock, Action, Desktop, Notify, Tasks; // empty = turned off by the user
        public IntPtr WeatherHwnd;
        public List<TaskButton> Buttons = new List<TaskButton>();
        public bool Modern; public List<Part> Parts = new List<Part>(); // Windows 11 only
        public event Action Changed;

        readonly WindowTracker tracker; readonly Timer poll = new Timer { Interval = 2000 }, soon = new Timer { Interval = 120 };
        IAccessible list; IntPtr listHwnd; string last = "";

        public MainBar(WindowTracker t)
        {
            tracker = t; tracker.Changed += Soon;
            poll.Tick += delegate { Read(); }; soon.Tick += delegate { soon.Stop(); Read(); };
            poll.Start(); Read();
        }
        void Soon() { soon.Start(); }
        public void Dispose() { tracker.Changed -= Soon; poll.Dispose(); soon.Dispose(); }

        static IntPtr Child(IntPtr p, string cls)
        {
            for (IntPtr h = IntPtr.Zero; p != IntPtr.Zero && (h = Native.FindWindowEx(p, h, cls, null)) != IntPtr.Zero; ) if (Native.IsWindowVisible(h)) return h;
            return IntPtr.Zero;
        }
        static Rectangle Rect(IntPtr h) { return h == IntPtr.Zero ? Rectangle.Empty : Native.WindowRect(h); }

        //## Find each part of the main taskbar // Store where it sits // Raise Changed only when something moved
        void Read()
        {
            Hwnd = Native.FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Shell_TrayWnd", null);
            IntPtr rebar = Child(Hwnd, "ReBarWindow32"), tasks = Child(Child(rebar, "MSTaskSwWClass"), "MSTaskListWClass"), notify = Child(Hwnd, "TrayNotifyWnd");
            Bounds = Rect(Hwnd);
            Found = tasks != IntPtr.Zero && notify != IntPtr.Zero && Bounds.Width > Bounds.Height; // side docked bars can't be copied
            if (Found)
            {
                WeatherHwnd = Child(Hwnd, "DynamicContent2");
                Start = Rect(Child(Hwnd, "Start")); Search = Rect(Child(Hwnd, "TrayDummySearchControl")); TaskView = Rect(Child(Hwnd, "TrayButton"));
                Weather = Rect(WeatherHwnd); Tasks = Rect(rebar); Notify = Rect(notify); Chevron = Rect(Child(notify, "Button"));
                Icons = Rect(Child(Child(notify, "SysPager"), "ToolbarWindow32")); Clock = Rect(Child(notify, "TrayClockWClass"));
                Action = Rect(Child(notify, "TrayButton")); Desktop = Rect(Child(notify, "TrayShowDesktopButtonWClass"));
                try { ReadButtons(tasks); } catch (Exception e) { list = null; Log.Write("Main taskbar: " + e.Message); }
            }
            else if (Hwnd != IntPtr.Zero && Bounds.Width > Bounds.Height) { ReadModern(); return; }
            Modern = false; Report();
        }

        void Report()
        {
            string now = Found + "|" + Bounds + Search + TaskView + Weather + Tasks + Notify + Icons + Clock + Action + string.Join("", Parts.Select(p => p.R.ToString())) + "|"
                + string.Join("|", Buttons.Select(b => b.Name + b.R + string.Join(",", b.Windows.Select(w => w.Hwnd))));
            if (now == last) return;
            last = now; if (Changed != null) Changed();
        }

        //## No classic app list = Windows 11 // Ask UI Automation instead // Only count it as found once apps & tray both show up
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        void ReadModern()
        {
            Found = Modern && Parts.Count > 0; var ui = System.Threading.SynchronizationContext.Current;
            ModernBar.Read(Hwnd, delegate(List<Part> parts) { ui.Post(delegate { UseModern(parts); }, null); });
        }
        public void UseModern(List<Part> parts)
        {
            Modern = true; Parts = parts.Where(p => p.R.IntersectsWith(Bounds)).ToList(); Found = Parts.Any(p => p.Id == "StartButton") && Parts.Any(p => p.IsTray);
            Buttons = Parts.Where(p => p.IsApp && p.Name != "").Select(p => new TaskButton { Name = p.Name, R = p.R, AppId = p.AppId, Element = p.Element, Running = true }).ToList();
            Match(); Report();
        }

        //## Ask the accessibility layer for each app button // Read Name, State & Location // Skip hidden entries
        void ReadButtons(IntPtr h)
        {
            if (list == null || listHwnd != h)
            {
                Guid iid = typeof(IAccessible).GUID; object o;
                if (Native.AccessibleObjectFromWindow(h, 0xFFFFFFFC, ref iid, out o) != 0) return;
                list = (IAccessible)o; listHwnd = h;
            }
            var found = new List<TaskButton>(); int n = list.accChildCount;
            for (int i = 1; i <= n; i++)
            {
                int x, y, w, hh; list.accLocation(out x, out y, out w, out hh, i); if (w <= 0 || hh <= 0) continue;
                string name = list.get_accName(i); if (string.IsNullOrEmpty(name)) continue;
                found.Add(new TaskButton { Name = name, R = new Rectangle(x, y, w, hh), Child = i, Running = (Convert.ToInt32(list.get_accState(i)) & 0x40000000) != 0 });
            }
            Buttons = found; Match();
        }

        //## Loop through open windows // Compare each of its names to the running buttons // First & best match wins
        void Match()
        {
            foreach (var w in tracker.Windows)
            {
                if (Find(w) != null) { Find(w).Windows.Add(w); continue; }
                w.Names = WindowTracker.NamesOf(w); // some apps set their name late, read it again
                var b = Find(w); if (b != null) b.Windows.Add(w);
            }
        }
        TaskButton Find(Win w)
        {
            var exact = w.AppId == null ? null : Buttons.FirstOrDefault(b => string.Equals(b.AppId, w.AppId, StringComparison.OrdinalIgnoreCase)); if (exact != null) return exact;
            foreach (string n in w.Names) { var b = Buttons.FirstOrDefault(x => x.Running && x.Name.StartsWith(n, StringComparison.CurrentCultureIgnoreCase)); if (b != null) return b; }
            return null;
        }

        //## Press the real button // Launches pinned apps the same way the main taskbar does
        public void Press(TaskButton b)
        {
            if (b.Element != null) { ModernBar.Press(b.Element); return; }
            uint pid; Native.GetWindowThreadProcessId(Hwnd, out pid); Native.AllowSetForegroundWindow(pid);
            try
            {
                var now = Buttons.FirstOrDefault(x => x.Name == b.Name) ?? b; list.accDoDefaultAction(now.Child);
            }
            catch (Exception e) { Log.Write("Button press: " + e.Message); }
        }
    }
}
