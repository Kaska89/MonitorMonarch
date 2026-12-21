//##/##/## Monitor Monarch ##/##/## Windows API ##/##/##
///////////////////////////////////////////////////////#
    //### Kaska Young
        //### 12/21/26
        //##//##//## Declare the Windows functions & structs used by everything else ##//##//##

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;

namespace MonitorMonarch
{
    [StructLayout(LayoutKind.Sequential)]
    struct RECT
    {
        public int L, T, R, B;
        public RECT(Rectangle r) { L = r.Left; T = r.Top; R = r.Right; B = r.Bottom; }
        public Rectangle ToRectangle() { return Rectangle.FromLTRB(L, T, R, B); }
    }

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int W, H; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MONITORINFOEX
    {
        public int Size; public RECT Monitor, Work; public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DISPLAY_DEVICE
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public int State;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct APPBARDATA
    {
        public int Size; public IntPtr Hwnd; public int Callback; public int Edge; public RECT Rect; public IntPtr Param;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct THUMBPROPS
    {
        public int Flags; public RECT Dest, Source; public byte Opacity;
        [MarshalAs(UnmanagedType.Bool)] public bool Visible;
        [MarshalAs(UnmanagedType.Bool)] public bool ClientOnly;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
        public short Spec, DriverVersion, Size, DriverExtra; public int Fields, X, Y, Orientation, FixedOutput;
        public short Color, Duplex, YRes, TTOption, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Form;
        public short LogPixels; public int BitsPerPel, Width, Height, Flags, Frequency, IcmMethod, IcmIntent, MediaType, Dither, R1, R2, PanW, PanH;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFOHEADER
    {
        public int Size, Width, Height; public short Planes, BitCount;
        public int Compression, SizeImage, XPpm, YPpm, ClrUsed, ClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAP { public int Type, Width, Height, WidthBytes; public short Planes, BitsPixel; public IntPtr Bits; }

    [StructLayout(LayoutKind.Sequential, Pack = 4)] struct PROPERTYKEY { public Guid Fmt; public int Pid; }
    [StructLayout(LayoutKind.Sequential)] struct PROPVARIANT { public short Vt, R1, R2, R3; public IntPtr P1, P2; }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        void GetCount(out int n);
        void GetAt(int i, out PROPERTYKEY k);
        [PreserveSig] int GetValue(ref PROPERTYKEY k, out PROPVARIANT v);
        void SetValue(ref PROPERTYKEY k, ref PROPVARIANT v);
        void Commit();
    }

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem
    {
        void BindToHandler(IntPtr bc, ref Guid bhid, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object o);
        void GetParent(out IShellItem p);
        [PreserveSig] int GetDisplayName(uint sigdn, out IntPtr name);
        void GetAttributes(uint mask, out uint attr);
        void Compare(IShellItem o, uint hint, out int order);
    }

    [ComImport, Guid("70629033-E363-4A28-A567-0DB78006E6D7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IEnumShellItems
    {
        [PreserveSig] int Next(int n, out IShellItem item, out int fetched);
    }

    [ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr hbm);
    }

    [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDesktopWallpaper
    {
        void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitor, [MarshalAs(UnmanagedType.LPWStr)] string path);
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitor);
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetMonitorDevicePathAt(uint i);
        uint GetMonitorDevicePathCount();
        [PreserveSig] int GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitor, out RECT r);
        void SetBackgroundColor(uint c);
        uint GetBackgroundColor();
        void SetPosition(int p);
        int GetPosition();
    }

    delegate bool EnumWindowsProc(IntPtr h, IntPtr l);
    delegate bool EnumMonitorsProc(IntPtr m, IntPtr dc, IntPtr r, IntPtr l);
    delegate void WinEventProc(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time);

    static class Native
    {
        [DllImport("user32")] public static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, EnumMonitorsProc cb, IntPtr l);
        [DllImport("user32", CharSet = CharSet.Unicode)] public static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFOEX i);
        [DllImport("user32", CharSet = CharSet.Unicode)] public static extern bool EnumDisplayDevices(string dev, int i, ref DISPLAY_DEVICE d, int flags);
        [DllImport("shcore")] public static extern int GetDpiForMonitor(IntPtr m, int type, out int x, out int y);
        [DllImport("user32")] public static extern IntPtr MonitorFromWindow(IntPtr h, int flags);

        [DllImport("user32")] public static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
        [DllImport("user32")] public static extern bool IsWindow(IntPtr h);
        [DllImport("user32")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32")] public static extern bool IsIconic(IntPtr h);
        [DllImport("user32")] public static extern bool IsZoomed(IntPtr h);
        [DllImport("user32")] public static extern IntPtr GetWindow(IntPtr h, int cmd);
        [DllImport("user32")] public static extern IntPtr GetLastActivePopup(IntPtr h);
        [DllImport("user32", EntryPoint = "GetWindowLongPtrW")] public static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
        [DllImport("user32", EntryPoint = "GetClassLongPtrW")] public static extern IntPtr GetClassLongPtr(IntPtr h, int i);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, int flags);
        [DllImport("user32")] public static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32")] public static extern bool ShowWindowAsync(IntPtr h, int cmd);
        [DllImport("user32")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32")] public static extern bool AllowSetForegroundWindow(uint pid);
        [DllImport("user32", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr p, IntPtr a, string c, string t);
        [DllImport("user32", CharSet = CharSet.Unicode)] public static extern int RegisterWindowMessage(string s);
        [DllImport("user32")] public static extern bool RegisterShellHookWindow(IntPtr h);
        [DllImport("user32")] public static extern bool DeregisterShellHookWindow(IntPtr h);
        [DllImport("user32")] public static extern IntPtr SetWinEventHook(uint a, uint b, IntPtr mod, WinEventProc cb, uint pid, uint tid, uint flags);
        [DllImport("user32")] public static extern bool UnhookWinEvent(IntPtr h);
        [DllImport("user32", CharSet = CharSet.Unicode)] public static extern bool PostMessage(IntPtr h, int m, IntPtr w, IntPtr l);
        [DllImport("user32", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessageTimeout(IntPtr h, int m, IntPtr w, IntPtr l, int flags, int ms, out IntPtr res);
        [DllImport("user32", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, string l);
        [DllImport("user32")] public static extern bool RegisterHotKey(IntPtr h, int id, int mod, int vk);
        [DllImport("user32")] public static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32")] public static extern void keybd_event(byte vk, byte scan, int flags, IntPtr extra);
        [DllImport("user32")] public static extern bool LockWorkStation();
        [DllImport("user32")] public static extern bool DestroyIcon(IntPtr h);

        [DllImport("shell32")] public static extern IntPtr SHAppBarMessage(int msg, ref APPBARDATA d);
        [DllImport("shell32", CharSet = CharSet.Unicode, PreserveSig = true)]
        static extern int SHCreateItemFromParsingName(string name, IntPtr bc, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object o);
        [DllImport("shell32")] static extern int SHGetPropertyStoreForWindow(IntPtr h, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object o);
        [DllImport("ole32")] static extern int PropVariantClear(ref PROPVARIANT v);

        [DllImport("dwmapi")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int size);
        [DllImport("dwmapi")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT v, int size);
        [DllImport("dwmapi")] public static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);
        [DllImport("dwmapi")] public static extern int DwmUnregisterThumbnail(IntPtr thumb);
        [DllImport("dwmapi")] public static extern int DwmQueryThumbnailSourceSize(IntPtr thumb, out SIZE s);
        [DllImport("dwmapi")] public static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref THUMBPROPS p);

        [DllImport("oleacc")] public static extern int AccessibleObjectFromWindow(IntPtr h, uint id, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object o);
        [DllImport("user32", CharSet = CharSet.Unicode)] public static extern int ChangeDisplaySettingsEx(string dev, ref DEVMODE m, IntPtr h, int flags, IntPtr l);
        [DllImport("user32", CharSet = CharSet.Unicode)] public static extern int ChangeDisplaySettingsEx(string dev, IntPtr m, IntPtr h, int flags, IntPtr l);
        [DllImport("gdi32")] public static extern bool DeleteObject(IntPtr h);
        [DllImport("gdi32")] static extern int GetObject(IntPtr h, int n, out BITMAP b);
        [DllImport("gdi32")] static extern int GetDIBits(IntPtr dc, IntPtr bmp, int start, int lines, IntPtr bits, ref BITMAPINFOHEADER bi, int usage);
        [DllImport("user32")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32")] static extern int ReleaseDC(IntPtr h, IntPtr dc);

        [DllImport("kernel32")] public static extern IntPtr OpenProcess(int access, bool inherit, uint pid);
        [DllImport("kernel32")] public static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32")] public static extern IntPtr VirtualAllocEx(IntPtr p, IntPtr a, IntPtr size, int type, int prot);
        [DllImport("kernel32")] public static extern bool VirtualFreeEx(IntPtr p, IntPtr a, IntPtr size, int type);
        [DllImport("kernel32")] public static extern bool ReadProcessMemory(IntPtr p, IntPtr a, byte[] buf, IntPtr size, out IntPtr read);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr p, int flags, StringBuilder s, ref int n);

        public const int SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOZORDER = 4, SWP_NOACTIVATE = 16;

        public static string Text(IntPtr h) { var s = new StringBuilder(512); GetWindowText(h, s, 512); return s.ToString(); }
        public static string Class(IntPtr h) { var s = new StringBuilder(128); GetClassName(h, s, 128); return s.ToString(); }

        public static string ProcessPath(uint pid)
        {
            IntPtr p = OpenProcess(0x1000, false, pid);
            if (p == IntPtr.Zero) return "";
            try
            {
                var s = new StringBuilder(1024); int n = 1024;
                return QueryFullProcessImageName(p, 0, s, ref n) ? s.ToString() : "";
            }
            finally { CloseHandle(p); }
        }

        public static Rectangle WindowRect(IntPtr h) { RECT r; GetWindowRect(h, out r); return r.ToRectangle(); }

        //## Read a taskbar identity prop from a window // 5 = App ID // 4 = Relaunch name (eg. Chrome profiles)
        public static string WindowProp(IntPtr h, int pid)
        {
            Guid iid = typeof(IPropertyStore).GUID; object o;
            if (SHGetPropertyStoreForWindow(h, ref iid, out o) != 0 || o == null) return null;
            try
            {
                var key = new PROPERTYKEY { Fmt = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Pid = pid };
                PROPVARIANT v;
                if (((IPropertyStore)o).GetValue(ref key, out v) != 0) return null;
                string s = v.Vt == 31 ? Marshal.PtrToStringUni(v.P1) : null;
                PropVariantClear(ref v);
                return s;
            }
            catch { return null; }
            finally { Marshal.ReleaseComObject(o); }
        }

        static object ShellItem(string name, Type t)
        {
            Guid iid = t.GUID; object o;
            return SHCreateItemFromParsingName(name, IntPtr.Zero, ref iid, out o) == 0 ? o : null;
        }

        //## Get the friendly name of a shell item // Returns null if there is none
        public static string ShellName(string name)
        {
            var it = ShellItem(name, typeof(IShellItem)) as IShellItem; if (it == null) return null;
            string s = ItemName(it, 0); Marshal.ReleaseComObject(it); return s;
        }

        //## Get the icon of a file or installed app at an exact size // Returns null if there is none
        public static Bitmap ShellIcon(string name, int px)
        {
            object o = ShellItem(name, typeof(IShellItemImageFactory));
            if (o == null) return null;
            IntPtr hbm = IntPtr.Zero;
            try
            {
                var sz = new SIZE { W = px, H = px };
                if (((IShellItemImageFactory)o).GetImage(sz, 4, out hbm) != 0) return null;
                return FromHbitmap(hbm);
            }
            catch { return null; }
            finally { if (hbm != IntPtr.Zero) DeleteObject(hbm); Marshal.ReleaseComObject(o); }
        }

        //## Copy the pixels by hand // The built in converter drops transparency
        static Bitmap FromHbitmap(IntPtr hbm)
        {
            BITMAP b;
            if (GetObject(hbm, Marshal.SizeOf(typeof(BITMAP)), out b) == 0) return null;
            int w = b.Width, h = Math.Abs(b.Height);
            var px = new int[w * h];
            var bi = new BITMAPINFOHEADER { Size = 40, Width = w, Height = -h, Planes = 1, BitCount = 32 };
            IntPtr dc = GetDC(IntPtr.Zero);
            var pin = GCHandle.Alloc(px, GCHandleType.Pinned);
            GetDIBits(dc, hbm, 0, h, pin.AddrOfPinnedObject(), ref bi, 0);
            pin.Free(); ReleaseDC(IntPtr.Zero, dc);

            //## Check how the shell stored alpha // Any color brighter than its alpha means straight, not premultiplied // Wrong guess = ugly bright edges
            bool straight = false;
            foreach (int p in px) { int a = (p >> 24) & 255; if (((p >> 16) & 255) > a || ((p >> 8) & 255) > a || (p & 255) > a) { straight = true; break; } }
            var fmt = straight ? PixelFormat.Format32bppArgb : PixelFormat.Format32bppPArgb;
            var bmp = new Bitmap(w, h, fmt);
            var d = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, fmt);
            Marshal.Copy(px, 0, d.Scan0, px.Length); bmp.UnlockBits(d);
            return bmp;
        }

        public static Bitmap FromHicon(IntPtr h)
        {
            if (h == IntPtr.Zero) return null;
            try { using (var i = Icon.FromHandle(h)) return i.ToBitmap(); }
            catch { return null; }
        }

        //## Loop through every installed app // Desktop & Store apps // Return name & ID as KVPs
        public static List<KeyValuePair<string, string>> InstalledApps()
        {
            var list = new List<KeyValuePair<string, string>>();
            var folder = ShellItem("shell:AppsFolder", typeof(IShellItem)) as IShellItem;
            if (folder == null) return list;
            Guid enumItems = new Guid("94F60519-2850-4924-AA5A-D15E84868039"), iid = typeof(IEnumShellItems).GUID;
            object o; folder.BindToHandler(IntPtr.Zero, ref enumItems, ref iid, out o);
            var en = (IEnumShellItems)o; IShellItem it; int n;
            while (en.Next(1, out it, out n) == 0 && n == 1)
            {
                string name = ItemName(it, 0), id = ItemName(it, 0x80018001);
                if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(id)) list.Add(new KeyValuePair<string, string>(name, id));
                Marshal.ReleaseComObject(it);
            }
            Marshal.ReleaseComObject(o); Marshal.ReleaseComObject(folder);
            return list;
        }

        static string ItemName(IShellItem it, uint kind)
        {
            IntPtr p; if (it.GetDisplayName(kind, out p) != 0) return null;
            string s = Marshal.PtrToStringUni(p); Marshal.FreeCoTaskMem(p); return s;
        }

        //## Press & Release a Windows key combo // 0 = Windows key by itself
        public static void PressWin(byte vk)
        {
            keybd_event(0x5B, 0, 1, IntPtr.Zero);
            if (vk != 0) { keybd_event(vk, 0, 0, IntPtr.Zero); keybd_event(vk, 0, 2, IntPtr.Zero); }
            keybd_event(0x5B, 0, 3, IntPtr.Zero);
        }
    }
}
