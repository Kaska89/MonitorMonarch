//##/##/## Monitor Monarch ##/##/## Extra Taskbars ##/##/##
//////////////////////////////////////////////////////////#
    //### Kaska Young
        //### 12/21/26
        //##//##//## Copy the main taskbar to other monitors // Handle clicks, previews & menus ##//##//##

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MonitorMonarch
{
    //## One extra taskbar on one monitor // Exact style = live copy of the main taskbar // Custom style = drawn here using the user's options
    class Bar : QuietForm
    {
        enum Kind { Start, Search, TaskView, App, Weather, Chevron, Tray, Clock, Action, Desktop, Native }
        class Item { public Rectangle R; public Kind Kind; public object Data; public string Tip; }
        class Entry { public TaskButton Button; public List<Win> Windows; public Bitmap Icon; public string Name; public bool Titled; }

        public readonly Mon Mon;
        readonly App app; readonly float s; readonly bool exact, top, allWindows, labels, showPins, showTray, showClock;
        readonly int thickness, callback = Native.RegisterWindowMessage("MonitorMonarchAppBar");
        readonly Font font, small; readonly ToolTip tip = new ToolTip { ShowAlways = true, InitialDelay = 500 };
        readonly Timer clock = new Timer { Interval = 1000 }, hover = new Timer { Interval = 400 };
        readonly Dictionary<string, string> pins = new Dictionary<string, string>(StringComparer.CurrentCultureIgnoreCase); // name, shortcut
        readonly Dictionary<string, Bitmap> pinIcons = new Dictionary<string, Bitmap>(); readonly List<IntPtr> slices = new List<IntPtr>();
        List<Item> items = new List<Item>(); Item hot; string timeText = ""; bool registered, lowered;
        Preview preview; HiddenIcons hidden; Glow glow; CalendarPopup calendar; ContextMenu menu;

        public Bar(App app, Mon mon)
        {
            //## Read the user's options // Exact style ignores the look options // Fall back to custom if the main taskbar can't be copied
            this.app = app; Mon = mon; s = mon.Scale; var c = app.Settings;
            exact = c.Get("Taskbar", "Style", "Exact") == "Exact" && app.Main.Found;
            top = c.Get("Taskbar", "Edge", "Bottom") == "Top"; allWindows = c.Bool("Taskbar", "AllWindows", true);
            labels = c.Bool("Taskbar", "Labels", false); showPins = c.Bool("Taskbar", "Pins", true); showTray = c.Bool("Taskbar", "Tray", true); showClock = c.Bool("Taskbar", "Clock", true);

            //## Set the height // Exact style takes the main taskbar's height & scales it to this monitor
            float mainScale = Mon.All().First(m => m.Primary).Scale;
            thickness = exact ? (int)Math.Round(app.Main.Bounds.Height * s / mainScale) : Px(c.Bool("Taskbar", "Small", false) ? 30 : 40);
            font = Theme.Font(12 * s, FontStyle.Regular); small = Theme.Font(12 * s, FontStyle.Regular);
            Text = "Monitor Monarch taskbar"; Bounds = Edge(mon.Bounds); BackColor = Theme.Back;

            //## Hook up change events // Start the clock & hover timers
            if (!exact) LoadPins();
            app.Tracker.Changed += OnWindows; app.Main.Changed += Relayout; app.Tray.Changed += Relayout;
            clock.Tick += delegate { string t = Now(); if (t != timeText) { timeText = t; if (!exact) Relayout(); } };
            hover.Tick += delegate { hover.Stop(); ShowPreview(); };
            timeText = Now(); clock.Start();
        }

        int Px(double v) { return (int)Math.Round(v * s); }
        static string Now() { return DateTime.Now.ToString("t") + "\n" + DateTime.Now.ToString("d"); }
        Rectangle Edge(Rectangle b) { return new Rectangle(b.X, top ? b.Y : b.Bottom - thickness, b.Width, thickness); }

        //## Find shortcuts pinned to the Windows taskbar // Store name & path as KVPs
        void LoadPins()
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
            if (Directory.Exists(dir)) foreach (string f in Directory.GetFiles(dir, "*.lnk")) pins[Path.GetFileNameWithoutExtension(f)] = f;
        }

        //////////////////////////////// Screen Space ////////////////////////////////

        APPBARDATA Data() { return new APPBARDATA { Size = Marshal.SizeOf(typeof(APPBARDATA)), Hwnd = Handle, Callback = callback, Edge = top ? 1 : 3 }; }

        //## Register with Windows as an app bar // Ask for a spot on the edge // Move there so maximized windows leave room
        void Reserve()
        {
            var d = Data();
            if (!registered) { Native.SHAppBarMessage(0, ref d); registered = true; }
            d.Rect = new RECT(Edge(Mon.Bounds));
            Native.SHAppBarMessage(2, ref d);
            if (top) d.Rect.B = d.Rect.T + thickness; else d.Rect.T = d.Rect.B - thickness;
            Native.SHAppBarMessage(3, ref d);
            var r = d.Rect.ToRectangle();
            Native.SetWindowPos(Handle, lowered ? (IntPtr)1 : (IntPtr)(-1), r.X, r.Y, r.Width, r.Height, Native.SWP_NOACTIVATE);
        }

        protected override void OnShown(EventArgs e) { base.OnShown(e); Reserve(); OnWindows(); }

        //## Give the screen space back // Unhook events // Free thumbnails, icons & popups
        protected override void Dispose(bool disposing)
        {
            if (registered) { var d = Data(); Native.SHAppBarMessage(1, ref d); registered = false; }
            foreach (var t in slices) Native.DwmUnregisterThumbnail(t); slices.Clear();
            if (disposing)
            {
                app.Tracker.Changed -= OnWindows; app.Main.Changed -= Relayout; app.Tray.Changed -= Relayout;
                clock.Dispose(); hover.Dispose(); tip.Dispose();
                foreach (var f in new Form[] { preview, hidden, glow, calendar }) if (f != null) f.Dispose();
                foreach (var b in pinIcons.Values) if (b != null) b.Dispose();
            }
            base.Dispose(disposing);
            if (disposing) { font.Dispose(); small.Dispose(); }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == callback && callback != 0) { if (m.WParam.ToInt32() == 1 && registered) Reserve(); return; }
            base.WndProc(ref m);
        }

        //## Drop behind full screen games & videos // Come back on top once they close
        void OnWindows()
        {
            bool low = app.Tracker.FullScreen.Contains(Mon.Handle);
            if (low != lowered)
            {
                lowered = low; if (low && glow != null) glow.Hide();
                Native.SetWindowPos(Handle, low ? (IntPtr)1 : (IntPtr)(-1), 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            }
            if (!exact) Relayout();
        }

        void Relayout()
        {
            if (!IsHandleCreated || IsDisposed) return;
            var list = exact ? LayoutExact() : LayoutCustom();
            var old = hot; items = list;
            hot = old == null ? null : items.FirstOrDefault(i => i.Kind == old.Kind && i.R == old.R);
            if (hot == null && glow != null) glow.Hide();
            Invalidate();
        }

        //////////////////////////////// Exact Copy ////////////////////////////////

        //## Show live slices of the main taskbar // Left side = Start through last app // Right side = weather through show desktop // Fill the middle with its empty area
        List<Item> LayoutExact()
        {
            var m = app.Main; var list = new List<Item>(); if (!m.Found) return list; if (m.Modern) return LayoutModern();
            Rectangle b = m.Bounds; double k = (double)Height / b.Height, room = Width / k;
            var buttons = m.Buttons.ToList(); bool weather = m.Weather.Width > 0;
            int leftEnd = (buttons.Count > 0 ? buttons.Max(x => x.R.Right) : m.Tasks.Left) - b.X, rightStart = (weather ? Math.Min(m.Weather.Left, m.Notify.Left) : m.Notify.Left) - b.X;
            int cutA = 0, cutB = 0; double over = leftEnd + (b.Width - rightStart) - room;

            //## Make it fit on narrower monitors // Shorten the search box first // Then hide weather // Then drop the last apps
            if (over > 0 && m.Search.Width > 120)
            {
                int r = m.Search.Right - b.X, spare = m.Search.Width - Px(48) - 4, text = m.Search.Width - 184;
                int cut = over <= text ? (int)Math.Ceiling(over) : spare; cutB = r - 4; cutA = cutB - cut; over -= cut;
            }
            if (over > 0 && weather) { over -= m.Notify.Left - b.X - rightStart; rightStart = m.Notify.Left - b.X; weather = false; }
            while (over > 0 && buttons.Count > 0) { var last = buttons.OrderBy(x => x.R.X).Last(); buttons.Remove(last); leftEnd = last.R.Left - b.X; over -= last.R.Width; }

            //## Work out each slice // Source comes from the main taskbar // Destination is on this bar
            var src = new List<Rectangle>(); var dst = new List<Rectangle>(); int x0 = 0;
            Action<int, int> slice = delegate(int from, int to)
            {
                if (to <= from) return; int w = (int)Math.Round((to - from) * k);
                src.Add(new Rectangle(from, 0, to - from, b.Height)); dst.Add(new Rectangle(x0, 0, w, Height)); x0 += w;
            };
            if (cutB > 0) { slice(0, cutA); slice(cutB, leftEnd); } else slice(0, leftEnd);
            int middle = x0; x0 = Width - (int)Math.Round((b.Width - rightStart) * k); int gap = x0 - middle; slice(rightStart, b.Width);
            int emptyA = (m.Buttons.Count > 0 ? m.Buttons.Max(z => z.R.Right) : m.Tasks.Left) - b.X + 2, empty = m.Tasks.Right - b.X - emptyA - 2;
            if (gap > 0 && empty > 4) { src.Add(new Rectangle(emptyA, 0, Math.Min(empty, Math.Max(1, (int)(gap / k))), b.Height)); dst.Add(new Rectangle(middle, 0, gap, Height)); }
            Mirror(src, dst);
            Func<Rectangle, Rectangle> map = Mapper(src, dst, k, b);
            Action<Kind, Rectangle, object, string> add = delegate(Kind kind, Rectangle r, object d, string t) { var at = r.Width > 0 ? map(r) : r; if (at.Width > 0) list.Add(new Item { Kind = kind, R = at, Data = d, Tip = t }); };
            add(Kind.Start, m.Start, null, "Start"); add(Kind.TaskView, m.TaskView, null, "Task View");
            if (m.Search.Width > 0)
            {
                int l = (int)Math.Round((m.Search.Left - b.X) * k), w = (int)Math.Round((m.Search.Width - (cutB - cutA)) * k); list.Add(new Item { Kind = Kind.Search, R = new Rectangle(l, 0, w, Height), Tip = "Search" });
            }
            foreach (var t in buttons) add(Kind.App, t.R, new Entry { Button = t, Windows = t.Windows, Name = t.Name }, t.Windows.Count == 0 ? t.Name : null);
            if (weather) add(Kind.Weather, m.Weather, null, null);
            add(Kind.Chevron, m.Chevron, null, "Show hidden icons");
            var icons = app.Tray.Icons.Where(i => !i.Overflow).ToList();
            for (int i = 0; i < icons.Count; i++) { int w = m.Icons.Width / icons.Count; add(Kind.Tray, new Rectangle(m.Icons.X + i * w, b.Y, w, b.Height), icons[i], icons[i].Tip); }
            add(Kind.Clock, m.Clock, null, DateTime.Now.ToString("D")); add(Kind.Action, m.Action, null, "Notifications"); add(Kind.Desktop, m.Desktop, null, "Show desktop");
            return list;
        }

        //## Map each real part to its spot on this bar // Return empty for parts that were cut off
        static Func<Rectangle, Rectangle> Mapper(List<Rectangle> src, List<Rectangle> dst, double k, Rectangle b)
        {
            return delegate(Rectangle r)
            {
                int c = r.X + r.Width / 2 - b.X;
                for (int i = 0; i < src.Count; i++)
                    if (c >= src[i].Left && c < src[i].Right)
                    {
                        int l = Math.Max(r.Left - b.X, src[i].Left), e = Math.Min(r.Right - b.X, src[i].Right);
                        return new Rectangle(dst[i].X + (int)Math.Round((l - src[i].X) * k), 0, (int)Math.Round((e - l) * k), dst[i].Height);
                    }
                return Rectangle.Empty;
            };
        }

        //## Same idea for Windows 11 // 3 groups = widgets, Start through apps & tray // Keep the middle group centered or on the left like the real one
        List<Item> LayoutModern()
        {
            var m = app.Main; var list = new List<Item>(); Rectangle b = m.Bounds; double k = (double)Height / b.Height;
            var tray = m.Parts.Where(p => p.IsTray).ToList(); var start = m.Parts.First(p => p.Id == "StartButton");
            int right = tray.Min(p => p.R.Left) - 4 - b.X; var mid = m.Parts.Where(p => !p.IsTray && p.R.Left >= start.R.Left && p.R.Right - b.X <= right && p.Id != "WidgetsButton").ToList();
            var side = m.Parts.Where(p => !p.IsTray && !mid.Contains(p)).ToList(); // widgets move between the far left & the tray
            foreach (var p in side.Where(p => p.R.Left > start.R.Left)) right = Math.Min(right, p.R.Left - 2 - b.X);
            int left = side.Where(p => p.R.Left < start.R.Left).Select(p => p.R.Right - b.X + 2).DefaultIfEmpty(0).Max();
            bool centered = start.R.Left - b.X - left > 60; int realA = start.R.Left - 2 - b.X, realB = mid.Max(p => p.R.Right) + 2 - b.X, endB = realB;

            //## Drop widgets first when space is tight // Then the last apps
            Func<double> over = () => (left + (endB - realA) + (b.Width - right)) * k - Width;
            if (over() > 0) left = 0;
            while (over() > 0 && mid.Count > 1) { mid.RemoveAt(mid.Count - 1); endB = mid.Last().R.Right + 2 - b.X; }

            //## Place the 3 groups // Fill the gaps with an empty piece of the real bar
            var src = new List<Rectangle>(); var dst = new List<Rectangle>(); int wL = (int)(left * k), wM = (int)((endB - realA) * k), wR = (int)((b.Width - right) * k);
            int at = centered ? Math.Max(wL, Math.Min((Width - wM) / 2, Width - wR - wM)) : wL;
            Action<int, int, int, int> put = delegate(int from, int w, int to, int tw) { if (w > 0 && tw > 0) { src.Add(new Rectangle(from, 0, w, b.Height)); dst.Add(new Rectangle(to, 0, tw, Height)); } };
            put(0, left, 0, wL); put(realA, endB - realA, at, wM); put(right, b.Width - right, Width - wR, wR); int groups = src.Count, spare = right - realB - 4;
            if (spare > 2) { put(realB + 2, spare, wL, at - wL); put(realB + 2, spare, at + wM, Width - wR - at - wM); }
            Mirror(src, dst); var map = Mapper(src.Take(groups).ToList(), dst.Take(groups).ToList(), k, b);

            //## Hook up clicks // Apps, Start & Search work on this monitor // Anything else presses the real button
            foreach (var p in m.Parts)
            {
                var r = map(p.R); if (r.Width <= 0) continue; var btn = p.IsApp ? m.Buttons.FirstOrDefault(x => x.Element == p.Element) : null;
                if (btn != null) list.Add(new Item { Kind = Kind.App, R = r, Data = new Entry { Button = btn, Windows = btn.Windows, Name = btn.Name }, Tip = btn.Windows.Count == 0 ? btn.Name : null });
                else list.Add(new Item { Kind = p.Id == "StartButton" ? Kind.Start : p.Id == "SearchButton" ? Kind.Search : p.Id == "TaskViewButton" ? Kind.TaskView : Kind.Native, R = r, Data = p, Tip = p.Name });
            }
            return list;
        }

        //## Point one live thumbnail at each slice // Reuse old ones // Remove extras
        void Mirror(List<Rectangle> src, List<Rectangle> dst)
        {
            while (slices.Count > src.Count) { Native.DwmUnregisterThumbnail(slices.Last()); slices.RemoveAt(slices.Count - 1); }
            while (slices.Count < src.Count) { IntPtr t; if (Native.DwmRegisterThumbnail(Handle, app.Main.Hwnd, out t) != 0) return; slices.Add(t); }
            for (int i = 0; i < src.Count; i++)
            {
                var p = new THUMBPROPS { Flags = 31, Dest = new RECT(dst[i]), Source = new RECT(src[i]), Opacity = 255, Visible = true };
                Native.DwmUpdateThumbnailProperties(slices[i], ref p);
            }
        }

        //////////////////////////////// Custom Style ////////////////////////////////

        List<Item> LayoutCustom()
        {
            var list = new List<Item>(); int h = Height, x = 0, r = Width;
            Action<Kind, int, object, string> left = delegate(Kind k, int w, object d, string t) { list.Add(new Item { Kind = k, R = new Rectangle(x, 0, w, h), Data = d, Tip = t }); x += w; };
            Action<Kind, int, object, string> right = delegate(Kind k, int w, object d, string t) { r -= w; list.Add(new Item { Kind = k, R = new Rectangle(r, 0, w, h), Data = d, Tip = t }); };
            left(Kind.Start, Px(48), null, "Start"); left(Kind.TaskView, Px(48), null, "Task View");

            //## Build the right side first // Show desktop, clock, tray icons & hidden icons arrow
            right(Kind.Desktop, Px(5), null, "Show desktop");
            if (showClock)
            {
                string t = thickness < Px(36) ? timeText.Split('\n')[0] : timeText;
                right(Kind.Clock, TextRenderer.MeasureText(t, small).Width + Px(8), t, DateTime.Now.ToString("D"));
            }
            if (showTray)
            {
                foreach (var t in app.Tray.Icons.Where(i => !i.Overflow).Reverse()) right(Kind.Tray, Px(24), t, t.Tip);
                if (app.Tray.Icons.Any(i => i.Overflow)) right(Kind.Chevron, Px(24), null, "Show hidden icons");
            }

            //## Add apps in the same order as the main taskbar // Titles on = one button per window // Titles off = one button per app
            var entries = Entries(); int titled = entries.Count(e => e.Titled), room = r - Px(8) - x - (entries.Count - titled) * Px(48);
            int wide = titled == 0 ? 0 : Math.Min(Px(160), Math.Max(Px(48), room / titled));
            foreach (var e in entries) { int w = e.Titled ? wide : Px(48); if (x + w > r) break; left(Kind.App, w, e, e.Windows.Count == 0 ? e.Name : null); }
            return list;
        }

        List<Entry> Entries()
        {
            var list = new List<Entry>(); var used = new HashSet<Win>();
            Func<Win, bool> here = w => allWindows || w.Monitor == Mon.Handle;
            Action<TaskButton, string, List<Win>> add = delegate(TaskButton b, string name, List<Win> wins)
            {
                string pin = pins.Keys.FirstOrDefault(p => name.StartsWith(p, StringComparison.CurrentCultureIgnoreCase)); var icon = pin == null ? null : PinIcon(pin);
                if (wins.Count == 0 && (!showPins || b == null || b.Running && pin == null)) return;
                if (labels && wins.Count > 0) foreach (var w in wins) list.Add(new Entry { Button = b, Name = w.Title, Windows = new List<Win> { w }, Icon = w.Icon ?? icon, Titled = true });
                else list.Add(new Entry { Button = b, Name = pin ?? name, Windows = wins, Icon = icon ?? wins.Select(w => w.Icon).FirstOrDefault() });
            };
            foreach (var b in app.Main.Buttons) { foreach (var w in b.Windows) used.Add(w); add(b, b.Name, b.Windows.Where(here).ToList()); }
            //## Add leftovers that had no matching button // Group them by program
            foreach (var g in app.Tracker.Windows.Where(w => !used.Contains(w) && here(w)).GroupBy(w => w.Path)) add(null, g.First().Title, g.ToList());
            return list;
        }

        //## Load a pinned icon at the exact size needed // Cache it
        Bitmap PinIcon(string pin)
        {
            Bitmap b; if (!pinIcons.TryGetValue(pin, out b)) pinIcons[pin] = b = Native.ShellIcon(pins[pin], Px(thickness < Px(36) ? 16 : 24)); return b;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Theme.Back); if (exact) return; // live slices cover everything
            foreach (var i in items)
            {
                var entry = i.Data as Entry; bool active = entry != null && entry.Windows.Any(w => w.Hwnd == app.Tracker.Active);
                if (active || i == hot) Fill(g, active ? Theme.Active : Theme.Hover, i.R);
                switch (i.Kind)
                {
                    case Kind.Start: PaintStart(g, i.R, i == hot ? Theme.Line : Theme.Text); break;
                    case Kind.TaskView: PaintTaskView(g, i.R); break;
                    case Kind.Tray: DrawIcon(g, ((TrayIcon)i.Data).Image, i.R, Px(16)); break;
                    case Kind.Chevron: PaintChevron(g, i.R); break;
                    case Kind.Clock: TextRenderer.DrawText(g, (string)i.Data, small, i.R, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter); break;
                    case Kind.Desktop: Fill(g, Theme.Dim, new Rectangle(i.R.X, 0, 1, i.R.Height)); break;
                    case Kind.App: PaintApp(g, i.R, entry, active); break;
                }
            }
        }

        void PaintStart(Graphics g, Rectangle r, Color c)
        {
            //## Draw the Windows logo // 4 panes // Left ones a bit shorter for the slant
            int q = Px(8), gap = Math.Max(1, Px(1)), x = r.X + (r.Width - 2 * q - gap) / 2, y = (r.Height - 2 * q - gap) / 2; var sm = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias;
            float d = 1.1f * s; using (var b = new SolidBrush(c))
            {
                g.FillPolygon(b, new[] { new PointF(x, y + 2 * d), new PointF(x + q, y + d), new PointF(x + q, y + q), new PointF(x, y + q) });
                g.FillPolygon(b, new[] { new PointF(x + q + gap, y + d), new PointF(x + 2 * q + gap, y), new PointF(x + 2 * q + gap, y + q), new PointF(x + q + gap, y + q) });
                g.FillPolygon(b, new[] { new PointF(x, y + q + gap), new PointF(x + q, y + q + gap), new PointF(x + q, y + 2 * q + gap - d), new PointF(x, y + 2 * q + gap - 2 * d) });
                g.FillPolygon(b, new[] { new PointF(x + q + gap, y + q + gap), new PointF(x + 2 * q + gap, y + q + gap), new PointF(x + 2 * q + gap, y + 2 * q + gap), new PointF(x + q + gap, y + 2 * q + gap - d) });
            }
            g.SmoothingMode = sm;
        }
        void PaintTaskView(Graphics g, Rectangle r)
        {
            int w = Px(10), h = Px(8), x = r.X + (r.Width - Px(16)) / 2, y = (r.Height - h) / 2, t = Math.Max(1, Px(1));
            using (var p = new Pen(Theme.Text, t))
            {
                g.DrawRectangle(p, x, y, w, h); g.DrawLines(p, new[] { new Point(x, y - Px(4)), new Point(x, y - Px(2)), new Point(x + w, y - Px(2)), new Point(x + w, y - Px(4)) });
                g.DrawLines(p, new[] { new Point(x, y + h + Px(4)), new Point(x, y + h + Px(2)), new Point(x + w, y + h + Px(2)), new Point(x + w, y + h + Px(4)) });
                g.DrawLine(p, x + Px(14), y - Px(4), x + Px(14), y + h + Px(4));
            }
            Fill(g, Theme.Text, new Rectangle(x + Px(13), y + Px(1), Px(3), Px(3)));
        }
        void PaintChevron(Graphics g, Rectangle r)
        {
            float d = 4 * s, cx = r.X + r.Width / 2f, cy = r.Height / 2f + d / 2; var sm = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = new Pen(Theme.Text, 1.2f * s)) g.DrawLines(p, new[] { new PointF(cx - d - 1, cy), new PointF(cx, cy - d - 1), new PointF(cx + d + 1, cy) });
            g.SmoothingMode = sm;
        }

        //## Draw one app button // Icon, title if turned on & a line under running apps // Orange when it wants attention
        void PaintApp(Graphics g, Rectangle r, Entry e, bool active)
        {
            if (e.Windows.Any(w => w.Flash)) Fill(g, Color.FromArgb(200, 110, 20), r);
            int icon = Px(thickness < Px(36) ? 16 : 24); bool text = e.Titled && r.Width >= Px(72);
            var ir = text ? new Rectangle(r.X + Px(8), 0, icon, r.Height) : r; DrawIcon(g, e.Icon, ir, icon);
            if (text) TextRenderer.DrawText(g, e.Name, font, Rectangle.FromLTRB(ir.Right + Px(5), 0, r.Right - Px(4), r.Height), Theme.Text, TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            if (e.Windows.Count == 0) return;
            int line = Math.Max(2, Px(2)), inset = active ? 0 : Px(4); Fill(g, Theme.Line, new Rectangle(r.X + inset, top ? 0 : r.Height - line, r.Width - 2 * inset, line));
        }

        //////////////////////////////// Mouse ////////////////////////////////

        Item At(Point p) { return items.FirstOrDefault(i => i.R.Contains(p)); }

        //## Track the hovered part // Update highlight & tooltip // Open the preview after a short wait
        protected override void OnMouseMove(MouseEventArgs e)
        {
            var i = At(e.Location); if (i == hot) return;
            hot = i; tip.SetToolTip(this, i == null || i.Tip == null ? "" : i.Tip); hover.Stop();
            if (exact)
            {
                if (glow == null) glow = new Glow();
                if (i == null || i.Kind == Kind.Tray) glow.Hide(); else glow.ShowOn(RectangleToScreen(i.R));
            }
            else Invalidate();
            if (i != null && i.Kind == Kind.App) { if (preview != null && preview.Visible) ShowPreview(); else hover.Start(); }
        }
        protected override void OnMouseLeave(EventArgs e) { hot = null; hover.Stop(); if (glow != null) glow.Hide(); Invalidate(); }

        void ShowPreview()
        {
            var e = hot == null ? null : hot.Data as Entry; if (e == null) return;
            if (e.Windows.Count == 0) { if (preview != null) preview.Hide(); return; }
            if (preview == null) preview = new Preview(s);
            preview.ShowFor(e.Windows.ToList(), RectangleToScreen(hot.R), Mon.Bounds, top);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            hover.Stop(); var i = At(e.Location);
            if (i == null || i.Kind != Kind.App) { if (preview != null) preview.Hide(); }
            if (i == null || i.Kind != Kind.Start && i.Kind != Kind.Search) app.HideStart();
        }

        //## Work out what was clicked // Tray clicks go to the app that owns the icon // Right click opens a menu
        protected override void OnMouseUp(MouseEventArgs e)
        {
            var i = At(e.Location);
            if (i == null) { if (e.Button == MouseButtons.Right) BarMenu(e.Location); return; }
            if (i.Kind == Kind.Tray) { MonitorMonarch.Tray.Click((TrayIcon)i.Data, e.Button, e.Clicks > 1); return; }
            var entry = i.Data as Entry;
            if (e.Button == MouseButtons.Middle && entry != null) { NewWindow(entry); return; }
            if (e.Button == MouseButtons.Right)
            {
                if (entry != null && entry.Windows.Count > 0) AppMenu(entry, e.Location); else if (i.Kind == Kind.Start) StartExtras(e.Location); else BarMenu(e.Location);
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            bool windowsStart = app.Settings.Get("Taskbar", "Start", "Own") == "Windows"; var at = RectangleToScreen(i.R);
            switch (i.Kind)
            {
                case Kind.Start: if (windowsStart) Native.PressWin(0); else app.ToggleStart(Mon, Bounds, top); break;
                case Kind.Search: if (windowsStart) Native.PressWin((byte)'S'); else app.ToggleStart(Mon, Bounds, top); break;
                case Kind.TaskView: Native.PressWin(9); break;
                case Kind.App: ClickApp(entry, at); break;
                case Kind.Weather: Native.PostMessage(app.Main.WeatherHwnd, 0x201, (IntPtr)1, (IntPtr)0x140014); Native.PostMessage(app.Main.WeatherHwnd, 0x202, IntPtr.Zero, (IntPtr)0x140014); break;
                case Kind.Chevron: if (hidden == null) hidden = new HiddenIcons(app.Tray, s); hidden.Toggle(at, Mon.Bounds, top); break;
                case Kind.Clock:
                    if (calendar != null && !calendar.IsDisposed) calendar.Close(); else { calendar = new CalendarPopup(s); calendar.ShowAt(Bounds, top); }
                    break;
                case Kind.Native: ModernBar.Press(((Part)i.Data).Element); break;
                case Kind.Action: Native.PressWin((byte)'A'); break;
                case Kind.Desktop: Native.PressWin((byte)'D'); break;
            }
        }

        //## No windows = launch it // One window = switch or minimize // Many windows = show previews to pick from
        void ClickApp(Entry e, Rectangle at)
        {
            if (e.Windows.Count == 0) { if (e.Button != null) app.Main.Press(e.Button); return; }
            if (e.Windows.Count == 1)
            {
                if (preview != null) preview.Hide(); var w = e.Windows[0]; w.Flash = false;
                if (w.Hwnd == Native.GetForegroundWindow() && !Native.IsIconic(w.Hwnd)) WinOps.Minimize(w.Hwnd); else WinOps.Activate(w.Hwnd);
                return;
            }
            if (preview == null) preview = new Preview(s);
            preview.ShowFor(e.Windows.ToList(), at, Mon.Bounds, top);
        }

        void NewWindow(Entry e)
        {
            string path = e.Windows.Select(w => w.Path).FirstOrDefault(p => p != "" && !p.EndsWith("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase));
            if (path != null) App.Open(path, null); else if (e.Windows.Count == 0 && e.Button != null) app.Main.Press(e.Button);
        }

        //////////////////////////////// Menus ////////////////////////////////

        void Popup(ContextMenu m, Point p)
        {
            if (preview != null) preview.Hide();
            menu = m; // chosen item arrives after Show returns // keep the menu alive
            Native.SetForegroundWindow(Handle); // lets a click elsewhere close the menu
            m.Show(this, p);
        }

        void AppMenu(Entry e, Point p)
        {
            var m = new ContextMenu(); var hs = e.Windows.Select(w => w.Hwnd).ToList(); IntPtr h = hs[0];
            m.MenuItems.Add("New window", delegate { NewWindow(e); }); m.MenuItems.Add("-");
            if (hs.Count == 1)
            {
                m.MenuItems.Add("Restore", delegate { Native.ShowWindowAsync(h, 9); });
                m.MenuItems.Add("Minimize", delegate { WinOps.Minimize(h); });
                m.MenuItems.Add("Maximize", delegate { Native.ShowWindowAsync(h, 3); }); m.MenuItems.Add("-");
            }
            foreach (var o in Mon.All()) { var to = o; if (hs.Count == 1 && e.Windows[0].Monitor == to.Handle) continue; m.MenuItems.Add("Move to " + to.Label, delegate { foreach (var x in hs) WinOps.MoveToMonitor(x, to); WinOps.Activate(h); }); }
            m.MenuItems.Add("-"); m.MenuItems.Add(hs.Count == 1 ? "Close window" : "Close all windows", delegate { foreach (var x in hs) WinOps.Close(x); });
            Popup(m, p);
        }

        void BarMenu(Point p)
        {
            var m = new ContextMenu();
            m.MenuItems.Add("Task Manager", delegate { App.Open("taskmgr.exe", null); });
            m.MenuItems.Add("-"); app.FillMenu(m); Popup(m, p);
        }

        void StartExtras(Point p)
        {
            var m = new ContextMenu();
            m.MenuItems.Add("Windows Start menu", delegate { Native.PressWin(0); });
            m.MenuItems.Add("Windows power-user menu", delegate { Native.PressWin((byte)'X'); });
            m.MenuItems.Add("-");
            m.MenuItems.Add("File Explorer", delegate { App.Open("explorer.exe", null); });
            m.MenuItems.Add("Windows Settings", delegate { App.Open("ms-settings:", null); });
            m.MenuItems.Add("Task Manager", delegate { App.Open("taskmgr.exe", null); });
            m.MenuItems.Add("Run...", delegate { Native.PressWin((byte)'R'); });
            m.MenuItems.Add("-"); m.MenuItems.Add("Monitor Monarch settings...", delegate { app.ShowSettings(); });
            Popup(m, p);
        }
    }
}
