//##/##/## Monitor Monarch ##/##/## System Tray ##/##/##
///////////////////////////////////////////////////////#
    //### Kaska Young
        //### 12/21/26
        //##//##//## Mirror the notification icons // Pass clicks on to their apps ##//##//##

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace MonitorMonarch
{
    //## One tray icon // Owner window, message info, image & tooltip
    class TrayIcon
    {
        public IntPtr Hwnd, HIcon; public uint Uid; public int Msg, Version; public bool Overflow; public string Tip; public Bitmap Image;
    }

    //## Mirror the tray icons of the main taskbar // No official way exists so read Explorer's tray toolbars // Windows 11 dropped those, there the live copy & UI Automation take over
    class Tray : IDisposable
    {
        public List<TrayIcon> Icons = new List<TrayIcon>();
        public event Action Changed;
        readonly Timer timer = new Timer { Interval = 1500 };

        //## Read now & then every 1.5 seconds
        public Tray() { timer.Tick += delegate { Read(); }; timer.Start(); Read(); }
        public void Dispose() { timer.Dispose(); }

        //## Find the visible & hidden toolbars // Compare with the last read // Reuse images that didn't change
        void Read()
        {
            var now = new List<TrayIcon>(); IntPtr z = IntPtr.Zero;
            IntPtr main = Native.FindWindowEx(z, z, "Shell_TrayWnd", null);
            IntPtr notify = main == z ? z : Native.FindWindowEx(main, z, "TrayNotifyWnd", null);
            IntPtr pager = notify == z ? z : Native.FindWindowEx(notify, z, "SysPager", null);
            if (pager != z) ReadBar(Native.FindWindowEx(pager, z, "ToolbarWindow32", null), false, now);
            IntPtr over = Native.FindWindowEx(z, z, "NotifyIconOverflowWindow", null);
            if (over != z) ReadBar(Native.FindWindowEx(over, z, "ToolbarWindow32", null), true, now);

            bool dirty = now.Count != Icons.Count;
            for (int i = 0; i < now.Count; i++)
            {
                TrayIcon n = now[i], old = Icons.FirstOrDefault(o => o.Hwnd == n.Hwnd && o.Uid == n.Uid);
                if (old != null && old.HIcon == n.HIcon) n.Image = old.Image;
                else { n.Image = Picture(n); dirty = true; }
                if (!dirty && (Icons[i].Hwnd != n.Hwnd || Icons[i].Uid != n.Uid || Icons[i].Overflow != n.Overflow)) dirty = true;
            }
            var previous = Icons; Icons = now;
            if (dirty && Changed != null) Changed();
            if (dirty) foreach (var o in previous) if (o.Image != null && !now.Any(n => n.Image == o.Image)) o.Image.Dispose();
        }

        //## Copy the icon // Use the app's own icon if it is already gone
        static Bitmap Picture(TrayIcon t)
        {
            var b = Native.FromHicon(t.HIcon); if (b != null) return b;
            uint pid; Native.GetWindowThreadProcessId(t.Hwnd, out pid); // the app already destroyed its icon
            string p = Native.ProcessPath(pid);
            return p == "" ? null : Native.ShellIcon(p, 32);
        }

        //## Borrow a bit of memory in Explorer // Ask for each button // Read its data back // Always free the memory after
        static void ReadBar(IntPtr bar, bool overflow, List<TrayIcon> into)
        {
            uint pid; if (bar == IntPtr.Zero || Native.GetWindowThreadProcessId(bar, out pid) == 0) return;
            IntPtr p = Native.OpenProcess(0x438, false, pid); if (p == IntPtr.Zero) return;
            IntPtr mem = Native.VirtualAllocEx(p, IntPtr.Zero, (IntPtr)4096, 0x1000, 4);
            try
            {
                IntPtr res; if (mem == IntPtr.Zero || Native.SendMessageTimeout(bar, 0x418, IntPtr.Zero, IntPtr.Zero, 2, 200, out res) == IntPtr.Zero) return;
                int count = Math.Min((int)res, 200); var btn = new byte[32]; var data = new byte[32]; var tip = new byte[256];
                for (int i = 0; i < count; i++)
                {
                    if (Native.SendMessageTimeout(bar, 0x417, (IntPtr)i, mem, 2, 200, out res) == IntPtr.Zero) return;
                    IntPtr n;
                    if (!Native.ReadProcessMemory(p, mem, btn, (IntPtr)32, out n) || (btn[8] & 8) != 0) continue; // hidden
                    if (!Native.ReadProcessMemory(p, (IntPtr)BitConverter.ToInt64(btn, 16), data, (IntPtr)32, out n)) continue;
                    var t = new TrayIcon
                    {
                        Hwnd = (IntPtr)BitConverter.ToInt64(data, 0), Uid = BitConverter.ToUInt32(data, 8), Msg = BitConverter.ToInt32(data, 12),
                        Version = BitConverter.ToInt32(data, 20), HIcon = (IntPtr)BitConverter.ToInt64(data, 24), Overflow = overflow, Tip = ""
                    };
                    if (!Native.IsWindow(t.Hwnd)) continue;
                    long s = BitConverter.ToInt64(btn, 24);
                    if (s > 0xFFFF && Native.ReadProcessMemory(p, (IntPtr)s, tip, (IntPtr)256, out n)) t.Tip = Encoding.Unicode.GetString(tip).Split('\0')[0];
                    into.Add(t);
                }
            }
            finally { if (mem != IntPtr.Zero) Native.VirtualFreeEx(p, mem, IntPtr.Zero, 0x8000); Native.CloseHandle(p); }
        }

        //## Pass a click on to the app that owns the icon // Send the same messages Explorer would
        public static void Click(TrayIcon t, MouseButtons b, bool dbl)
        {
            uint pid; Native.GetWindowThreadProcessId(t.Hwnd, out pid); Native.AllowSetForegroundWindow(pid);
            if (b == MouseButtons.Left)
            {
                Send(t, dbl ? 0x203 : 0x201); Send(t, 0x202);
                if (t.Version >= 3 && !dbl) Send(t, 0x400); // NIN_SELECT
            }
            else if (b == MouseButtons.Right) { Send(t, 0x204); Send(t, 0x205); if (t.Version >= 3) Send(t, 0x7B); }
            else if (b == MouseButtons.Middle) { Send(t, 0x207); Send(t, 0x208); }
        }

        //## Pack the message // Newer icons also want the mouse position
        static void Send(TrayIcon t, int msg)
        {
            var c = Cursor.Position;
            if (t.Version >= 4) Native.PostMessage(t.Hwnd, t.Msg, Pack(c.X, c.Y), Pack(msg, (int)t.Uid));
            else Native.PostMessage(t.Hwnd, t.Msg, (IntPtr)t.Uid, (IntPtr)msg);
        }
        static IntPtr Pack(int lo, int hi) { return (IntPtr)unchecked((int)(((uint)(hi & 0xFFFF) << 16) | (uint)(lo & 0xFFFF))); }
    }
}
