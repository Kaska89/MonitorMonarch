//##/##/## Monitor Monarch ##/##/## Start Menu ##/##/##
//////////////////////////////////////////////////////#
    //### Kaska Young
        //### 12/21/26
        //##//##//## Search & Launch installed apps from any monitor ##//##//##

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace MonitorMonarch
{
    //## Light start menu // Type to search, Enter to launch // Most used apps first
    class StartMenu : Form
    {
        class Entry { public string Name, Id; public Bitmap Icon; public int Uses; }
        class Canvas : Panel { public Canvas() { DoubleBuffered = true; ResizeRedraw = true; } }

        readonly App app; readonly TextBox search = new TextBox { BorderStyle = BorderStyle.None };
        readonly Panel list = new Canvas(); readonly VScrollBar bar = new VScrollBar();
        List<Entry> all = new List<Entry>(), shown = new List<Entry>();
        float s = 1; int sel, row = 36; bool loading; DateTime loaded; Rectangle power, settings; Font font, small; ContextMenu menu;

        //## Build the search box, list & scrollbar // Hook up mouse events
        public StartMenu(App app)
        {
            this.app = app; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; KeyPreview = true; Text = "Monitor Monarch start menu";
            StartPosition = FormStartPosition.Manual; AutoScaleMode = AutoScaleMode.None; DoubleBuffered = true;
            Controls.Add(list); Controls.Add(bar); Controls.Add(search);
            search.TextChanged += delegate { Filter(); };
            bar.ValueChanged += delegate { list.Invalidate(); };
            list.Paint += PaintList;
            list.MouseMove += delegate(object o, MouseEventArgs e) { int i = bar.Value + e.Y / row; if (i != sel && i < shown.Count) { sel = i; list.Invalidate(); } };
            list.MouseUp += delegate(object o, MouseEventArgs e) { int i = bar.Value + e.Y / row; if (e.Button == MouseButtons.Left && i < shown.Count) { sel = i; Launch(); } };
        }

        protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x80; return p; } }
        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); Hide(); }
        protected override void WndProc(ref Message m) { if (m.Msg != 0x2E0) base.WndProc(ref m); }
        int P(double v) { return (int)Math.Round(v * s); }

        //## Scale to the monitor // Place above the taskbar // Clear the search & take focus // Refresh the app list every 5 minutes
        public void ShowAt(Mon m, Rectangle taskbar, bool below)
        {
            s = m.Scale; row = P(36); int w = P(340), h = Math.Min(P(560), m.Bounds.Height - taskbar.Height), foot = P(44), head = P(52), sb = P(12);
            font = Theme.Font(13 * s, FontStyle.Regular); small = Theme.Font(12 * s, FontStyle.Regular);
            BackColor = list.BackColor = Theme.Back; search.BackColor = Theme.Hover; search.ForeColor = Theme.Text; search.Font = Theme.Font(14 * s, FontStyle.Regular);
            var place = new Rectangle(taskbar.X, below ? taskbar.Bottom : taskbar.Top - h, w, h);
            Bounds = place;
            search.SetBounds(P(20), P(25) - search.PreferredHeight / 2, w - P(40), search.PreferredHeight);
            list.SetBounds(0, head, w - sb, h - head - foot); bar.SetBounds(w - sb, list.Top, sb, list.Height);
            settings = new Rectangle(P(8), h - foot, P(120), foot); power = new Rectangle(w - P(88), h - foot, P(80), foot);
            search.Text = ""; Filter(); Show(); Bounds = place;
            Native.SendMessage(search.Handle, 0x1501, (IntPtr)1, "Type to search"); Native.SetForegroundWindow(Handle); search.Focus();
            if (!loading && (DateTime.UtcNow - loaded).TotalMinutes > 5) LoadApps();
        }

        //## List apps in the background // Show names first // Load the icons after
        void LoadApps()
        {
            loading = true; int px = P(24); var ui = SynchronizationContext.Current;
            var icons = all.Where(e => e.Icon != null).GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.First().Icon);
            var t = new Thread(delegate()
            {
                try
                {
                    var fresh = new List<Entry>();
                    foreach (var a in Native.InstalledApps()) { Bitmap b; icons.TryGetValue(a.Value, out b); fresh.Add(new Entry { Name = a.Key, Id = a.Value, Icon = b }); }
                    fresh = fresh.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
                    ui.Post(delegate { all = fresh; Filter(); }, null);
                    int n = 0;
                    foreach (var e in fresh)
                    {
                        if (e.Icon != null) continue;
                        e.Icon = Native.ShellIcon(@"shell:AppsFolder\" + e.Id, px);
                        if (++n % 12 == 0) ui.Post(delegate { list.Invalidate(); }, null);
                    }
                }
                catch (Exception ex) { Log.Write("Start menu: " + ex.Message); }
                ui.Post(delegate { loading = false; loaded = DateTime.UtcNow; list.Invalidate(); }, null);
            }) { IsBackground = true };
            t.SetApartmentState(ApartmentState.STA); t.Start();
        }

        //## No search = most used first, then A to Z // Search = names that start with it first, then the rest
        void Filter()
        {
            string q = search.Text.Trim(); var cmp = StringComparison.CurrentCultureIgnoreCase;
            foreach (var e in all) e.Uses = app.Settings.Int("Launches", Key(e), 0);
            if (q == "")
            {
                var top = all.Where(e => e.Uses > 0).OrderByDescending(e => e.Uses).Take(6).ToList();
                shown = top.Concat(all.Except(top)).ToList();
            }
            else shown = all.Where(e => e.Name.IndexOf(q, cmp) >= 0)
                    .OrderBy(e => e.Name.StartsWith(q, cmp) ? 0 : e.Name.IndexOf(" " + q, cmp) >= 0 ? 1 : 2).ThenByDescending(e => e.Uses).ToList();
            sel = 0; int page = Math.Max(1, list.Height / row);
            bar.Value = 0; bar.Maximum = Math.Max(0, shown.Count - 1); bar.LargeChange = page; bar.Visible = shown.Count > page;
            list.Invalidate();
        }
        static string Key(Entry e) { return e.Id.Replace('=', '_'); }

        //## Launch the selected app & count it // No match = run the text like the Run box
        void Launch()
        {
            string typed = search.Text.Trim(); Hide();
            if (sel < shown.Count)
            {
                var e = shown[sel];
                app.Settings.Set("Launches", Key(e), e.Uses + 1); app.Settings.Save();
                App.Open("explorer.exe", "\"shell:AppsFolder\\" + e.Id + "\"");
            }
            else if (typed != "") App.Open(typed, null); // like Run: a path, address or program name
        }

        void ScrollBy(int by) { bar.Value = Math.Max(0, Math.Min(Math.Max(0, shown.Count - bar.LargeChange), bar.Value + by)); }

        //## Handle keys // Escape closes, Enter launches, arrows move & scroll
        protected override bool ProcessCmdKey(ref Message msg, Keys k)
        {
            if (k == Keys.Escape) { Hide(); return true; }
            if (k == Keys.Enter) { Launch(); return true; }
            int d = k == Keys.Down ? 1 : k == Keys.Up ? -1 : k == Keys.PageDown ? bar.LargeChange : k == Keys.PageUp ? -bar.LargeChange : 0;
            if (d == 0) return base.ProcessCmdKey(ref msg, k);
            sel = Math.Max(0, Math.Min(shown.Count - 1, sel + d));
            if (sel < bar.Value) ScrollBy(sel - bar.Value); else if (sel >= bar.Value + bar.LargeChange) ScrollBy(sel - bar.Value - bar.LargeChange + 1);
            list.Invalidate(); return true;
        }
        protected override void OnMouseWheel(MouseEventArgs e) { ScrollBy(-Math.Sign(e.Delta) * 3); }

        //## Draw only the visible rows // Icon & name // Highlight the selected one
        void PaintList(object o, PaintEventArgs e)
        {
            const TextFormatFlags f = TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
            if (shown.Count == 0)
                TextRenderer.DrawText(e.Graphics, all.Count == 0 ? "Loading programs..." : "No match. Press Enter to run it.", small, new Rectangle(P(18), 0, list.Width - P(24), row), Theme.Dim, f);
            for (int i = bar.Value, y = 0; i < shown.Count && y < list.Height; i++, y += row)
            {
                var a = shown[i];
                if (i == sel) using (var b = new SolidBrush(Theme.Active)) e.Graphics.FillRectangle(b, P(8), y, list.Width - P(12), row);
                if (a.Icon != null) e.Graphics.DrawImage(a.Icon, P(18), y + (row - P(24)) / 2, P(24), P(24));
                TextRenderer.DrawText(e.Graphics, a.Name, font, new Rectangle(P(52), y, list.Width - P(62), row), Theme.Text, f);
            }
        }

        //## Draw the search box background & bottom buttons
        protected override void OnPaint(PaintEventArgs e)
        {
            using (var b = new SolidBrush(Theme.Hover)) e.Graphics.FillRectangle(b, P(10), P(8), Width - P(20), P(34));
            const TextFormatFlags f = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter;
            TextRenderer.DrawText(e.Graphics, "Windows Settings", small, settings, Theme.Text, f);
            TextRenderer.DrawText(e.Graphics, "Power", small, power, Theme.Text, f);
        }

        //## Handle the bottom buttons // Windows Settings & Power menu
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (settings.Contains(e.Location)) { Hide(); App.Open("ms-settings:", null); }
            else if (power.Contains(e.Location))
            {
                menu = new ContextMenu();
                menu.MenuItems.Add("Lock", delegate { Hide(); Native.LockWorkStation(); });
                menu.MenuItems.Add("Sleep", delegate { Hide(); Application.SetSuspendState(PowerState.Suspend, false, false); });
                menu.MenuItems.Add("Sign out", delegate { App.Open("shutdown.exe", "/l"); });
                menu.MenuItems.Add("-");
                menu.MenuItems.Add("Restart", delegate { App.Open("shutdown.exe", "/r /t 0"); });
                menu.MenuItems.Add("Shut down", delegate { App.Open("shutdown.exe", "/s /t 0"); });
                menu.Show(this, e.Location);
            }
        }
    }
}
