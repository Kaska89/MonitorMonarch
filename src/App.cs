//##/##/## Monitor Monarch ##/##/## App Core ##/##/##
////////////////////////////////////////////////////#
    //### Kaska Young
        //### 12/21/26
        //##//##//## Start the app // Run the tray icon, bars, wallpapers & hotkeys // Clean up on exit ##//##//##

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Timer = System.Windows.Forms.Timer;

[assembly: AssemblyTitle("Monitor Monarch")]
[assembly: AssemblyDescription("Portable multi-monitor taskbars, wallpapers and window tools")]
[assembly: AssemblyProduct("Monitor Monarch")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

namespace MonitorMonarch
{
    //## Program entry point
    static class Program
    {
        //## Read the command // Pass it to the running copy if there is one // Otherwise start up & log any crash
        [STAThread]
        static void Main(string[] args)
        {
            Settings.FindFolder();
            int cmd = args.Length == 0 ? 1 : args[0] == "--exit" ? 2 : args[0] == "--next" ? 3 : args[0] == "--dim" ? 4 : args[0] == "--hidden" ? 0 : 1;
            bool first;
            using (var mutex = new Mutex(true, "MonitorMonarch-single-instance", out first))
            {
                if (!first)
                {
                    if (cmd != 0) Native.PostMessage((IntPtr)0xFFFF, App.CommandMsg, (IntPtr)cmd, IntPtr.Zero); // tell the running copy
                    return;
                }
                if (cmd == 2) return;
                Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += delegate(object o, ThreadExceptionEventArgs e) { Log.Write("Error: " + e.Exception); };
                AppDomain.CurrentDomain.UnhandledException += delegate(object o, UnhandledExceptionEventArgs e) { Log.Write("Fatal: " + e.ExceptionObject); };
                //## Log every start & normal close // A start with no close before it means something ended the program from outside
                Log.Write("Started");
                using (var app = new App(cmd == 1)) Application.Run(app);
                Log.Write("Closed normally");
            }
        }
    }

    //## Own everything that runs // Tray icon, bars, wallpapers, hotkeys & dimming
    class App : ApplicationContext
    {
        public static readonly int CommandMsg = Native.RegisterWindowMessage("MonitorMonarchCommand");
        static readonly int explorerMsg = Native.RegisterWindowMessage("TaskbarCreated");
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public readonly Settings Settings = Settings.Load();
        public WindowTracker Tracker; public Tray Tray; public MainBar Main; public readonly WallpaperEngine Wallpapers;
        public readonly List<HotAction> Actions; public List<string> FailedHotkeys = new List<string>();

        readonly Hub hub; readonly NotifyIcon icon; readonly List<Bar> bars = new List<Bar>();
        readonly Timer slides = new Timer { Interval = 5000 }, settle = new Timer { Interval = 1200 };
        StartMenu start; SettingsForm form; Dimmer dimmer; string layout; int hotCount; string mainShape = "";

        //## Hidden window // Receives hotkeys & system messages
        class Hub : NativeWindow
        {
            readonly App app;
            public Hub(App a) { app = a; CreateHandle(new CreateParams { Caption = "MonitorMonarchHub" }); }
            //## Sort incoming messages // Hotkeys, display & theme changes, Explorer restarts, commands & shutdown
            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x312) { int i = m.WParam.ToInt32() - 1; if (i >= 0 && i < app.Actions.Count) app.Actions[i].Run(); }
                else if (m.Msg == 0x7E) app.settle.Start(); // display change
                else if (m.Msg == 0x1A) // setting change
                {
                    if (m.LParam != IntPtr.Zero && Marshal.PtrToStringUni(m.LParam) == "ImmersiveColorSet") { Theme.Load(); foreach (var b in app.bars) b.Invalidate(); }
                    app.settle.Start();
                }
                else if (m.Msg == explorerMsg) app.RebuildBars();
                else if (m.Msg == CommandMsg) app.Command(m.WParam.ToInt32());
                else if (m.Msg == 0x16 && m.WParam != IntPtr.Zero) { Log.Write("Closed by Windows sign-out or shutdown"); app.CloseBars(); }
                base.WndProc(ref m);
            }
        }

        //## Define hotkey actions // Start the window tracker, bars & tray icon // Apply wallpapers
        public App(bool showSettings)
        {
            Theme.Load();
            Actions = new List<HotAction>
            {
                Act("NextMonitor", "Move window to next monitor", "Ctrl+Alt+Right", delegate { WinOps.Step(1); }),
                Act("PrevMonitor", "Move window to previous monitor", "Ctrl+Alt+Left", delegate { WinOps.Step(-1); }),
                Act("Center", "Center window on its monitor", "Ctrl+Alt+Home", WinOps.Center),
                Act("SpanAll", "Stretch window across all monitors", "Ctrl+Alt+Up", WinOps.SpanAll),
                Act("Dim", "Dim inactive monitors on/off", "Ctrl+Alt+NumPad0", ToggleDim),
                Act("NextWallpaper", "Next slideshow image", "", delegate { Wallpapers.Next(); }),
                Act("OpenSettings", "Open Monitor Monarch settings", "", ShowSettings)
            };
            string[] names = { "bottom left quarter", "bottom half", "bottom right quarter", "left half", "full screen on/off", "right half", "top left quarter", "top half", "top right quarter" };
            for (int i = 1; i <= 9; i++) { int pad = i; Actions.Add(Act("Snap" + i, "Snap: " + names[i - 1], "Ctrl+Alt+NumPad" + i, delegate { WinOps.Snap(pad); })); }

            hub = new Hub(this); Wallpapers = new WallpaperEngine(Settings); layout = Mon.Signature();
            Tracker = new WindowTracker(); Tracker.Changed += delegate { if (dimmer != null) dimmer.Update(); };
            RegisterHotkeys(); RebuildBars();
            if (RunsAtStartup) RunsAtStartup = true; // refresh the path in case the folder was moved

            var menu = new ContextMenu(); menu.Popup += delegate { menu.MenuItems.Clear(); FillMenu(menu); }; FillMenu(menu);
            icon = new NotifyIcon { Icon = AppIcon(), Text = "Monitor Monarch", ContextMenu = menu, Visible = true };
            icon.MouseClick += delegate(object o, MouseEventArgs e) { if (e.Button == MouseButtons.Left) ShowSettings(); };

            slides.Tick += delegate { Wallpapers.Tick(); }; slides.Start();
            settle.Tick += delegate { settle.Stop(); CheckLayout(); };
            Wallpapers.Apply(null);
            if (showSettings) ShowSettings();
        }

        static HotAction Act(string id, string label, string def, Action run) { return new HotAction { Id = id, Label = label, Default = def, Run = run }; }
        public static Icon AppIcon() { return new Icon(typeof(App).Assembly.GetManifestResourceStream("app.ico")); }

        //## Run a command sent from the command line
        void Command(int c)
        {
            if (c == 1) ShowSettings(); else if (c == 2) Quit(); else if (c == 3) Wallpapers.Next(); else if (c == 4) ToggleDim();
        }

        //## Compare monitors with the last known setup // Rebuild bars & wallpapers if anything changed
        void CheckLayout()
        {
            string now = Mon.Signature(); if (now == layout) { if (MainShape() != mainShape) RebuildBars(); return; }
            layout = now; RebuildBars(); Wallpapers.Apply(null);
            if (dimmer != null) { ToggleDim(); ToggleDim(); }
            if (form != null && !form.IsDisposed) form.MonitorsChanged();
        }

        //////////////////////////////// Taskbars ////////////////////////////////

        //## Check if Windows already draws its own taskbar here // Skip those monitors
        public static bool HasWindowsBar(Mon m)
        {
            if (m.Primary) return true;
            for (IntPtr h = IntPtr.Zero; (h = Native.FindWindowEx(IntPtr.Zero, h, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero; )
                if (Native.IsWindowVisible(h) && Native.MonitorFromWindow(h, 2) == m.Handle) return true;
            return false;
        }

        void CloseBars() { foreach (var b in bars) b.Dispose(); bars.Clear(); }

        //## Remove old bars // Start the taskbar readers // Add a bar to each monitor the user turned on
        void RebuildBars()
        {
            CloseBars(); HideStart();
            bool on = Settings.Bool("Taskbar", "On", true);
            if (!on) { if (Tray != null) Tray.Dispose(); if (Main != null) Main.Dispose(); Tray = null; Main = null; return; }
            if (Tray == null) Tray = new Tray();
            if (Main == null) { Main = new MainBar(Tracker); Main.Changed += delegate { if (MainShape() != mainShape) settle.Start(); }; }
            mainShape = MainShape();
            foreach (var m in Mon.All())
                if (!HasWindowsBar(m) && Settings.Bool("Taskbar", "On:" + m.Id, true)) { var b = new Bar(this, m); bars.Add(b); b.Show(); }
        }

        //## Track if the main taskbar can be copied & its height // A change means the bars need a rebuild
        string MainShape() { return Main == null ? "" : Main.Found + " " + Main.Bounds.Height; }

        //## Open or close the start menu
        public void ToggleStart(Mon m, Rectangle bar, bool below)
        {
            if (start == null) start = new StartMenu(this);
            if (start.Visible) start.Hide(); else start.ShowAt(m, bar, below);
        }
        public void HideStart() { if (start != null) start.Hide(); }

        //////////////////////////////// Hotkeys & Dimming ////////////////////////////////

        //## Get the user's keys for an action // Release or register all hotkeys // Remember the ones another app already uses
        public string HotkeyOf(Settings s, HotAction a) { return s.Get("Hotkeys", a.Id, a.Default); }

        public void ReleaseHotkeys() { for (int i = 1; i <= hotCount; i++) Native.UnregisterHotKey(hub.Handle, i); hotCount = 0; }

        public void RegisterHotkeys()
        {
            ReleaseHotkeys(); FailedHotkeys.Clear(); hotCount = Actions.Count;
            for (int i = 0; i < Actions.Count; i++)
            {
                int mod, vk; string t = HotkeyOf(Settings, Actions[i]);
                if (HotText.Parse(t, out mod, out vk) && !Native.RegisterHotKey(hub.Handle, i + 1, mod | 0x4000, vk)) FailedHotkeys.Add(t);
            }
            if (FailedHotkeys.Count > 0) Log.Write("Hotkeys already in use: " + string.Join(", ", FailedHotkeys));
        }

        //## Turn dimming on or off
        void ToggleDim()
        {
            if (dimmer != null) { dimmer.Dispose(); dimmer = null; }
            else dimmer = new Dimmer(Math.Max(10, Math.Min(95, Settings.Int("General", "Dim", 60))));
        }

        //////////////////////////////// Shared ////////////////////////////////

        //## Take over the edited settings // Save // Compare old & new // Refresh only what changed
        public void Accept(Settings edited)
        {
            Func<string, bool> walls = x => x.StartsWith("Wall"), task = x => x == "Taskbar", keys = x => x == "Hotkeys";
            string w = Settings.Dump(walls), t = Settings.Dump(task), k = Settings.Dump(keys);
            Settings.CopyFrom(edited, false); Settings.Save();
            if (w != Settings.Dump(walls)) Wallpapers.Apply(null);
            if (t != Settings.Dump(task)) RebuildBars();
            if (k != Settings.Dump(keys)) RegisterHotkeys();
            if (dimmer != null) { ToggleDim(); ToggleDim(); }
        }

        //## Add or remove the startup entry for this user
        public static bool RunsAtStartup
        {
            get { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue("MonitorMonarch") != null; }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                    if (value) k.SetValue("MonitorMonarch", "\"" + Application.ExecutablePath + "\" --hidden"); else k.DeleteValue("MonitorMonarch", false);
            }
        }

        //## Fill the tray & taskbar menu
        public void FillMenu(ContextMenu m)
        {
            m.MenuItems.Add("Monitor Monarch settings...", delegate { ShowSettings(); });
            m.MenuItems.Add("Next slideshow image", delegate { Wallpapers.Next(); });
            m.MenuItems.Add(new MenuItem("Dim inactive monitors", delegate { ToggleDim(); }) { Checked = dimmer != null });
            m.MenuItems.Add("-"); m.MenuItems.Add("Exit Monitor Monarch", delegate { Quit(); });
        }

        //## Open settings or bring the open window to the front
        public void ShowSettings()
        {
            if (form == null || form.IsDisposed) { form = new SettingsForm(this); form.Show(); }
            if (form.WindowState == FormWindowState.Minimized) form.WindowState = FormWindowState.Normal;
            Native.SetForegroundWindow(form.Handle);
        }

        //## Launch a file, app or link // Show a message if it fails
        public static void Open(string file, string args)
        {
            try { Process.Start(new ProcessStartInfo(file, args ?? "") { UseShellExecute = true }); }
            catch (Exception e) { MessageBox.Show("Could not open " + file + ".\n\n" + e.Message, "Monitor Monarch", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        //## Stop everything in order // Give the screen space back
        void Quit()
        {
            slides.Stop(); settle.Stop(); if (dimmer != null) dimmer.Dispose();
            CloseBars(); ReleaseHotkeys(); icon.Visible = false; icon.Dispose();
            if (Tray != null) Tray.Dispose(); if (Main != null) Main.Dispose();
            Tracker.Dispose(); ExitThread();
        }
    }
}
