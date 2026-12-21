//##/##/## Monitor Monarch ##/##/## Window Tools ##/##/##
////////////////////////////////////////////////////////#
    //### Kaska Young
        //### 12/21/26
        //##//##//## Track open windows // Move, snap & span them // Dim unused monitors ##//##//##

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace MonitorMonarch
{
    //## One open window // Title, icon, monitor & the names its app goes by
    class Win
    {
        public IntPtr Hwnd, Monitor; public string Title, Path, AppId; public Bitmap Icon; public bool Flash; public List<string> Names = new List<string>();
    }

    //## Keep a list of the windows a taskbar should show // React to events // Poll slowly as a backup
    class WindowTracker : NativeWindow, IDisposable
    {
        public readonly List<Win> Windows = new List<Win>();
        public IntPtr Active;
        //## Monitors with a full screen window in front // Games & videos
        public HashSet<IntPtr> FullScreen = new HashSet<IntPtr>();
        public event Action Changed;

        readonly int shellMsg; readonly WinEventProc proc; readonly List<IntPtr> hooks = new List<IntPtr>();
        readonly Timer soon = new Timer { Interval = 40 }, poll = new Timer { Interval = 1000 };
        readonly HashSet<IntPtr> redraw = new HashSet<IntPtr>();

        //## Register for window events // Start the backup timer // Do the first read
        public WindowTracker()
        {
            CreateHandle(new CreateParams { Caption = "MonitorMonarchTracker" });
            shellMsg = Native.RegisterWindowMessage("SHELLHOOK");
            Native.RegisterShellHookWindow(Handle);
            proc = delegate(IntPtr k, uint ev, IntPtr h, int obj, int child, uint t, uint tm) { if (obj == 0) soon.Start(); };
            foreach (uint ev in new uint[] { 0x0003, 0x000B, 0x0016, 0x0017, 0x8017, 0x8018 }) // foreground, move end, minimise, cloak
                hooks.Add(Native.SetWinEventHook(ev, ev, IntPtr.Zero, proc, 0, 0, 0));
            soon.Tick += delegate { soon.Stop(); Refresh(); };
            poll.Tick += delegate { Refresh(); };
            poll.Start(); Refresh();
        }

        //## Remove all hooks & timers
        public void Dispose()
        {
            soon.Dispose(); poll.Dispose();
            foreach (var h in hooks) Native.UnhookWinEvent(h);
            Native.DeregisterShellHookWindow(Handle); DestroyHandle();
        }

        //## Handle shell messages // Mark flashing windows // Queue a refresh
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == shellMsg)
            {
                int code = m.WParam.ToInt32() & 0xFFFF;
                IntPtr target = m.LParam;
                if (code == 0x8006) { var w = Windows.FirstOrDefault(x => x.Hwnd == target); if (w != null && !w.Flash) { w.Flash = true; Raise(); } }
                else if (code == 6) redraw.Add(m.LParam);
                soon.Start(); return;
            }
            base.WndProc(ref m);
        }
        void Raise() { if (Changed != null) Changed(); }

        //## Filter windows // Skip tool windows, owned popups, hidden & cloaked ones
        static bool Wanted(IntPtr h)
        {
            if (!Native.IsWindowVisible(h)) return false;
            long ex = Native.GetWindowLongPtr(h, -20).ToInt64();
            bool app = (ex & 0x40000) != 0;
            if (!app && ((ex & 0x80) != 0 || (ex & 0x08000000) != 0 || Native.GetWindow(h, 4) != IntPtr.Zero)) return false;
            int cloaked; if (Native.DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && cloaked != 0) return false;
            string c = Native.Class(h);
            return c != "Progman" && c != "WorkerW" && c != "Windows.UI.Core.CoreWindow";
        }

        //## Loop through all windows // Remove closed ones // Add new ones next to the same app // Update title, monitor, icon & active window
        void Refresh()
        {
            var seen = new List<IntPtr>(); var full = new HashSet<IntPtr>(); var fronts = new HashSet<IntPtr>(); bool dirty = false;
            Native.EnumWindows(delegate(IntPtr h, IntPtr l) { if (Wanted(h)) seen.Add(h); return true; }, IntPtr.Zero);

            foreach (var gone in Windows.Where(w => !seen.Contains(w.Hwnd)).ToList())
            {
                Windows.Remove(gone); if (gone.Icon != null) gone.Icon.Dispose(); dirty = true;
            }
            foreach (IntPtr h in seen)
            {
                string title = Native.Text(h); IntPtr mon = Native.MonitorFromWindow(h, 2);
                if (!Native.IsIconic(h) && fronts.Add(mon)) // EnumWindows goes front to back
                {
                    var i = new MONITORINFOEX { Size = System.Runtime.InteropServices.Marshal.SizeOf(typeof(MONITORINFOEX)) };
                    Native.GetMonitorInfo(mon, ref i);
                    if (Native.WindowRect(h).Contains(i.Monitor.ToRectangle()) && !HasCaption(h)) full.Add(mon);
                }
                var w = Windows.FirstOrDefault(x => x.Hwnd == h);
                if (w == null)
                {
                    if (title == "") continue;
                    uint pid; Native.GetWindowThreadProcessId(h, out pid);
                    w = new Win { Hwnd = h, Title = title, Monitor = mon, Path = Native.ProcessPath(pid) };
                    w.Icon = IconOf(w); w.Names = NamesOf(w);
                    int at = Windows.FindLastIndex(x => x.Path == w.Path && w.Path != ""); // keep an app's windows together
                    if (at >= 0) Windows.Insert(at + 1, w); else Windows.Add(w);
                    dirty = true; continue;
                }
                if (w.Title != title || w.Monitor != mon) { w.Title = title; w.Monitor = mon; dirty = true; }
                if (redraw.Contains(h))
                {
                    var icon = IconOf(w);
                    if (icon != null) { if (w.Icon != null) w.Icon.Dispose(); w.Icon = icon; dirty = true; }
                }
            }
            redraw.Clear();
            IntPtr act = Native.GetForegroundWindow();
            if (act != Active)
            {
                Active = act; dirty = true;
                var a = Windows.FirstOrDefault(x => x.Hwnd == act); if (a != null) a.Flash = false;
            }
            if (!full.SetEquals(FullScreen)) { FullScreen = full; dirty = true; }
            if (dirty) Raise();
        }

        static bool HasCaption(IntPtr h) { return Native.IsZoomed(h) && (Native.GetWindowLongPtr(h, -16).ToInt64() & 0xC00000) == 0xC00000; }

        //## Collect the names Windows may use for this app on the taskbar // Best match first // Cache file info since it reads from disk
        static readonly Dictionary<string, string> described = new Dictionary<string, string>();
        public static List<string> NamesOf(Win w)
        {
            var list = new List<string>(); string id = Native.WindowProp(w.Hwnd, 5), relaunch = Native.WindowProp(w.Hwnd, 4), desc;
            if (relaunch != null && !relaunch.StartsWith("@")) list.Add(relaunch);
            if (w.Path.EndsWith("\\explorer.exe", StringComparison.OrdinalIgnoreCase) && id == null) id = "Microsoft.Windows.Explorer";
            w.AppId = id; if (id != null) list.Add(Native.ShellName(@"shell:AppsFolder\" + id));
            if (!described.TryGetValue(w.Path, out desc))
            {
                try { desc = System.Diagnostics.FileVersionInfo.GetVersionInfo(w.Path).FileDescription; } catch { desc = null; }
                described[w.Path] = desc;
            }
            list.Add(desc); list.Add(w.Title);
            return list.Where(n => n != null && n.Trim().Length > 1).Select(n => n.Trim()).ToList();
        }

        //## Get the best icon // Store apps use their package icon // Others are asked directly, then the class, then the exe
        static Bitmap IconOf(Win w)
        {
            if (w.Path.EndsWith("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
            {
                string id = Native.WindowProp(w.Hwnd, 5);
                var b = id == null ? null : Native.ShellIcon(@"shell:AppsFolder\" + id, 32);
                if (b != null) return b;
            }
            foreach (int kind in new[] { 1, 2, 0 })
            {
                IntPtr r;
                if (Native.SendMessageTimeout(w.Hwnd, 0x7F, (IntPtr)kind, IntPtr.Zero, 2, 60, out r) == IntPtr.Zero) break; // hung
                var b = Native.FromHicon(r); if (b != null) return b;
            }
            return Native.FromHicon(Native.GetClassLongPtr(w.Hwnd, -14)) ?? Native.FromHicon(Native.GetClassLongPtr(w.Hwnd, -34))
                ?? (w.Path == "" ? null : Native.ShellIcon(w.Path, 32));
        }
    }

    //## Actions for windows // Activate, close, move & snap
    static class WinOps
    {
        //## Restore if minimized // Bring the window or its open dialog to the front
        public static void Activate(IntPtr h)
        {
            if (Native.IsIconic(h)) Native.ShowWindowAsync(h, 9);
            IntPtr pop = Native.GetLastActivePopup(h);
            Native.SetForegroundWindow(pop != IntPtr.Zero && Native.IsWindowVisible(pop) ? pop : h);
        }
        public static void Minimize(IntPtr h) { Native.ShowWindowAsync(h, 6); }
        public static void Close(IntPtr h) { Native.PostMessage(h, 0x112, (IntPtr)0xF060, IntPtr.Zero); }

        //## Check that it is a normal window // Never move the desktop or a taskbar
        static bool Movable(IntPtr h)
        {
            string c = Native.Class(h);
            return h != IntPtr.Zero && c != "Progman" && c != "WorkerW" && c != "Shell_TrayWnd" && !(Control.FromHandle(h) is Bar);
        }

        //## Keep the same relative spot & size on the new monitor // Maximize again if it was before
        public static void MoveToMonitor(IntPtr h, Mon to)
        {
            if (!Movable(h)) return;
            if (Native.IsIconic(h)) Native.ShowWindow(h, 9);
            bool max = Native.IsZoomed(h);
            if (max) Native.ShowWindow(h, 9);
            Rectangle a = Mon.Of(h).Work, b = to.Work, r = Native.WindowRect(h);
            double fx = (double)b.Width / a.Width, fy = (double)b.Height / a.Height;
            bool sizable = (Native.GetWindowLongPtr(h, -16).ToInt64() & 0x40000) != 0;
            int w = sizable ? Math.Min(b.Width, (int)(r.Width * fx)) : r.Width, hh = sizable ? Math.Min(b.Height, (int)(r.Height * fy)) : r.Height;
            Place(h, new Rectangle(b.X + (int)((r.X - a.X) * fx), b.Y + (int)((r.Y - a.Y) * fy), w, hh));
            if (max) Native.ShowWindow(h, 3);
        }

        //## Move the active window to the next or previous monitor // Wrap around at the ends
        public static void Step(int dir)
        {
            IntPtr h = Native.GetForegroundWindow(); if (!Movable(h)) return;
            var all = Mon.All(); IntPtr cur = Native.MonitorFromWindow(h, 2);
            int i = all.FindIndex(m => m.Handle == cur);
            if (all.Count > 1) MoveToMonitor(h, all[(i + dir + all.Count) % all.Count]);
        }

        //## Snap the active window // Spots match the number pad // 5 = maximize on/off
        public static void Snap(int pad)
        {
            IntPtr h = Native.GetForegroundWindow(); if (!Movable(h)) return;
            if (pad == 5) { Native.ShowWindow(h, Native.IsZoomed(h) ? 9 : 3); return; }
            Rectangle w = Mon.Of(h).Work; int col = (pad - 1) % 3, row = 2 - (pad - 1) / 3;
            int x = col == 2 ? w.X + w.Width / 2 : w.X, y = row == 2 ? w.Y + w.Height / 2 : w.Y;
            SnapTo(h, new Rectangle(x, y, col == 1 ? w.Width : w.Width / 2, row == 1 ? w.Height : w.Height / 2));
        }

        //## Center the active window // Keep its size
        public static void Center()
        {
            IntPtr h = Native.GetForegroundWindow(); if (!Movable(h) || Native.IsZoomed(h)) return;
            Rectangle w = Mon.Of(h).Work, r = Native.WindowRect(h);
            Native.SetWindowPos(h, IntPtr.Zero, w.X + (w.Width - r.Width) / 2, w.Y + (w.Height - r.Height) / 2, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
        }

        //## Stretch the active window across all monitors // Use the height they all share
        public static void SpanAll()
        {
            IntPtr h = Native.GetForegroundWindow(); if (!Movable(h)) return;
            var m = Mon.All(); int top = m.Max(x => x.Work.Top), bottom = m.Min(x => x.Work.Bottom);
            if (bottom - top < 200) { top = m.Min(x => x.Work.Top); bottom = m.Max(x => x.Work.Bottom); }
            SnapTo(h, Rectangle.FromLTRB(m.Min(x => x.Work.Left), top, m.Max(x => x.Work.Right), bottom));
        }

        //## Measure the invisible resize borders // Add them so the visible edges line up
        static void SnapTo(IntPtr h, Rectangle r)
        {
            if (Native.IsZoomed(h)) Native.ShowWindow(h, 9);
            RECT f; Rectangle outer = Native.WindowRect(h);
            if (Native.DwmGetWindowAttribute(h, 9, out f, 16) == 0)
                r = Rectangle.FromLTRB(r.Left - (f.L - outer.Left), r.Top - (f.T - outer.Top), r.Right + (outer.Right - f.R), r.Bottom + (outer.Bottom - f.B));
            Place(h, r);
        }

        //## Set the position twice // Some windows resize themselves on a monitor with a different scale
        static void Place(IntPtr h, Rectangle r)
        {
            for (int i = 0; i < 2; i++)
                Native.SetWindowPos(h, IntPtr.Zero, r.X, r.Y, r.Width, r.Height, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
        }
    }

    //## Darken every monitor except the one in use
    class Dimmer : IDisposable
    {
        class Shade : Form
        {
            public Mon Mon;
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams
            {
                get { var p = base.CreateParams; p.ExStyle |= 0x08000000 | 0x80 | 0x20 | 0x80000 | 8; return p; } // no-activate, tool, click-through, layered, topmost
            }
        }
        readonly List<Shade> shades = new List<Shade>();

        //## Create one black see through cover per monitor
        public Dimmer(int percent)
        {
            foreach (var m in Mon.All())
                shades.Add(new Shade { Mon = m, FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, ShowInTaskbar = false, BackColor = Color.Black, Opacity = percent / 100.0, Bounds = m.Bounds });
            Update();
        }
        //## Show the cover everywhere except the active monitor
        public void Update()
        {
            IntPtr fg = Native.GetForegroundWindow(); if (fg == IntPtr.Zero) return;
            IntPtr cur = Native.MonitorFromWindow(fg, 2);
            foreach (var s in shades) s.Visible = s.Mon.Handle != cur;
        }
        public void Dispose() { foreach (var s in shades) s.Dispose(); shades.Clear(); }
    }

    //## One hotkey action // ID, label, default keys & what to run
    class HotAction
    {
        public string Id, Label, Default; public Action Run;
    }

    static class HotText
    {
        //## Split text like Ctrl+Alt+Right // Convert to modifier & key codes // Return false if it isn't valid
        public static bool Parse(string s, out int mod, out int vk)
        {
            mod = 0; vk = 0; if (string.IsNullOrEmpty(s)) return false;
            foreach (string p in s.Split('+'))
            {
                Keys k;
                if (p == "Ctrl") mod |= 2; else if (p == "Alt") mod |= 1; else if (p == "Shift") mod |= 4; else if (p == "Win") mod |= 8;
                else if (Enum.TryParse(p, out k)) vk = (int)k; else return false;
            }
            return vk != 0;
        }
    }
}
