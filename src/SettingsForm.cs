//##/##/## Monitor Monarch ##/##/## Settings Window ##/##/##
///////////////////////////////////////////////////////////#
    //### Kaska Young
        //### 12/21/26
        //##//##//## Wallpaper, Taskbars, Hotkeys & General tabs // Monitor preview ##//##//##

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace MonitorMonarch
{
    //## To scale preview of the desktop // Click to select a monitor // Drag to move the image or the monitor // Drop files to use them
    class DesktopView : Control
    {
        class Thumb { public Bitmap Image; public Size Real; }
        public Settings Draft; public string Selected; // monitor id
        public event Action SelectionChanged, Edited, Arranged; public bool Arrange, Changed; public event Action<string> Dropped;
        readonly Dictionary<string, Thumb> thumbs = new Dictionary<string, Thumb>();
        List<Mon> mons = Mon.All(); Point last; double restX, restY; bool drag; Rectangle before; float frozen; PointF frozenAt;

        //## Turn on smooth drawing & file drops // Select the main monitor
        public DesktopView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            AllowDrop = true; Selected = (mons.FirstOrDefault(m => m.Primary) ?? mons[0]).Id; ReadCurrent();
        }

        //## Ask Windows what each monitor shows right now // Used until the user picks something here
        class Shown { public string File; public int Position; public Color Color; }
        readonly Dictionary<string, Shown> current = new Dictionary<string, Shown>();
        public void ReadCurrent()
        {
            current.Clear();
            try
            {
                var dw = WallpaperEngine.Desktop(); int pos = dw.GetPosition(); uint c = dw.GetBackgroundColor();
                foreach (var m in mons)
                {
                    string f = null; try { f = dw.GetWallpaper(m.Id); } catch { } // fails for a monitor that was just unplugged
                    current[m.Id] = new Shown { File = f ?? "", Position = pos, Color = Color.FromArgb((int)(c & 255), (int)(c >> 8 & 255), (int)(c >> 16 & 255)) };
                }
                System.Runtime.InteropServices.Marshal.ReleaseComObject(dw);
            }
            catch (Exception e) { Log.Write("Current wallpaper: " + e.Message); }
        }

        //## Draw the current wallpaper the way Windows does // Default to black when there is none
        void DrawCurrent(Graphics g, Mon m, Rectangle all)
        {
            Shown w; var t = current.TryGetValue(m.Id, out w) && File.Exists(w.File) ? Load(w.File) : null;
            if (t == null) { g.FillRectangle(Brushes.Black, m.Bounds); return; }
            var spec = new WallSpec { Color = w.Color, PanX = 50, PanY = 50, Fit = w.Position == 0 ? Fit.Center : w.Position == 1 ? Fit.Tile : w.Position == 2 ? Fit.Stretch : w.Position == 3 ? Fit.Fit : Fit.Fill };
            var area = m.Bounds;
            if (w.Position == 5) area = all;
            else if (w.Position == 1) // tiles start at the top left of all monitors together
                area = Rectangle.FromLTRB(all.X + (m.Bounds.X - all.X) / t.Real.Width * t.Real.Width, all.Y + (m.Bounds.Y - all.Y) / t.Real.Height * t.Real.Height, m.Bounds.Right, m.Bounds.Bottom);
            Pictures.Draw(g, area, t.Image, t.Real, spec);
        }

        public string Mode { get { return Draft.Get("Wallpaper", "Mode", "Off"); } }
        public string Section { get { return WallSpec.SectionFor(Mode, mons.FirstOrDefault(m => m.Id == Selected) ?? mons[0]); } }
        //## Read the monitors again // Drop any changes that were not applied
        public void Reload()
        {
            mons = Mon.All(); Changed = false; if (mons.All(m => m.Id != Selected)) Selected = mons[0].Id;
            ReadCurrent(); Invalidate();
        }

        public List<KeyValuePair<string, Point>> Spots { get { return DisplayLayout.Spots(mons); } }

        //## Work out the preview scale & offset // Freeze it while dragging a monitor
        float View(out PointF origin)
        {
            if (frozen > 0) { origin = frozenAt; return frozen; }
            var u = Mon.Union(mons); float k = Math.Min((Width - 24f) / u.Width, (Height - 24f) / u.Height);
            origin = new PointF((Width - u.Width * k) / 2 - u.X * k, (Height - u.Height * k) / 2 - u.Y * k); return k;
        }
        Mon At(Point p)
        {
            PointF o; float k = View(out o);
            return mons.FirstOrDefault(m => m.Bounds.Contains((int)((p.X - o.X) / k), (int)((p.Y - o.Y) / k)));
        }

        //## Load a small copy for the preview // Keep the last few in memory // Remember broken files too
        Thumb Load(string file)
        {
            Thumb t; if (file == "" || thumbs.TryGetValue(file, out t)) return file == "" ? null : thumbs[file];
            t = null;
            try
            {
                using (var img = Pictures.Load(file))
                {
                    double k = Math.Min(1, 900.0 / Math.Max(img.Width, img.Height));
                    t = new Thumb { Real = img.Size, Image = new Bitmap(img, Math.Max(1, (int)(img.Width * k)), Math.Max(1, (int)(img.Height * k))) };
                }
            }
            catch (Exception e) { Log.Write("Preview (" + file + "): " + e.Message); }
            if (thumbs.Count > 12) { foreach (var x in thumbs.Values) if (x != null) x.Image.Dispose(); thumbs.Clear(); }
            thumbs[file] = t; return t;
        }

        //## Draw each monitor to scale // Show its chosen image or current wallpaper // Add number, size & selection border
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Color.FromArgb(45, 47, 51)); if (Draft == null) return;
            PointF o; float k = View(out o); var all = Mon.Union(mons); string mode = Mode;
            foreach (var m in mons.OrderBy(x => Arrange && x.Id == Selected ? 1 : 0))
            {
                var spec = WallSpec.Read(Draft, WallSpec.SectionFor(mode, m)); Thumb t = mode == "Off" ? null : Load(spec.File);
                var st = g.Save(); g.TranslateTransform(o.X, o.Y); g.ScaleTransform(k, k); g.SetClip(m.Bounds);
                bool unset = mode == "Off" || (spec.Source == "" && Draft.Get(spec.Section, "Color", "") == "");
                if (unset) DrawCurrent(g, m, all);
                else Pictures.Draw(g, mode == "Span" ? all : m.Bounds, t == null ? null : t.Image, t == null ? Size.Empty : t.Real, spec);
                g.Restore(st);
                var r = Rectangle.Round(new RectangleF(o.X + m.Bounds.X * k, o.Y + m.Bounds.Y * k, m.Bounds.Width * k, m.Bounds.Height * k));
                bool sel = (Arrange || mode == "PerMonitor") && m.Id == Selected;
                using (var p = new Pen(sel ? Theme.Accent : Color.FromArgb(150, 150, 150), sel ? 4 : 1)) g.DrawRectangle(p, r);
                string label = m.Number + "   " + m.Bounds.Width + " x " + m.Bounds.Height;
                var ts = TextRenderer.MeasureText(label, Font); var lr = new Rectangle(r.X + 6, r.Y + 6, ts.Width + 6, ts.Height + 4);
                using (var b = new SolidBrush(Color.FromArgb(170, 0, 0, 0))) g.FillRectangle(b, lr);
                TextRenderer.DrawText(g, label, Font, lr, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }

        void Pick(Point p) { var m = At(p); if (m != null && m.Id != Selected) { Selected = m.Id; Invalidate(); if (SelectionChanged != null) SelectionChanged(); } }

        //## Select the clicked monitor // Start dragging it or its image
        protected override void OnMouseDown(MouseEventArgs e)
        {
            Pick(e.Location);
            if (Arrange)
            {
                var hit = At(e.Location); if (hit == null || e.Button != MouseButtons.Left) return;
                PointF o; float k = View(out o); frozenAt = o; frozen = k; before = hit.Bounds; last = e.Location; drag = true; return;
            }
            drag = e.Button == MouseButtons.Left && At(e.Location) != null && Mode != "Off"; last = e.Location;
            var w = WallSpec.Read(Draft, Section); restX = w.PanX; restY = w.PanY;
        }
        //## Drop the monitor // Tidy up the layout
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (drag && Arrange)
            {
                frozen = 0; var m = mons.First(x => x.Id == Selected);
                if (m.Bounds != before) { DisplayLayout.Settle(mons, m, before); Changed = true; if (Arranged != null) Arranged(); }
                Invalidate();
            }
            drag = false;
        }
        //## Move the monitor, or convert mouse movement to a pan position
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!drag) return;
            if (Arrange) { var m = mons.First(x => x.Id == Selected); m.Bounds.Location = new Point(before.X + (int)((e.X - last.X) / frozen), before.Y + (int)((e.Y - last.Y) / frozen)); Invalidate(); return; }
            var w = WallSpec.Read(Draft, Section); var t = Load(w.File); if (t == null || w.Fit == Fit.Stretch || w.Fit == Fit.Tile) return;
            PointF o; float k = View(out o); var mon = mons.First(m => m.Id == Selected).Bounds; var area = Mode == "Span" ? Mon.Union(mons) : mon;
            var r = Pictures.Place(area, t.Real, w); double sx = area.Width - r.Width, sy = area.Height - r.Height; // free play in each direction
            if (Math.Abs(sx) > 1) restX = Math.Max(0, Math.Min(100, restX + (e.X - last.X) / k / sx * 100));
            if (Math.Abs(sy) > 1) restY = Math.Max(0, Math.Min(100, restY + (e.Y - last.Y) / k / sy * 100));
            last = e.Location; Draft.Set(Section, "PanX", (int)Math.Round(restX)); Draft.Set(Section, "PanY", (int)Math.Round(restY));
            Invalidate(); if (Edited != null) Edited();
        }

        //## Accept one dropped image or folder
        static string FileOf(DragEventArgs e)
        {
            var f = e.Data.GetData(DataFormats.FileDrop) as string[];
            return f != null && f.Length > 0 && (Directory.Exists(f[0]) || WallSpec.IsImage(f[0])) ? f[0] : null;
        }
        protected override void OnDragEnter(DragEventArgs e) { e.Effect = FileOf(e) == null ? DragDropEffects.None : DragDropEffects.Copy; }
        protected override void OnDragDrop(DragEventArgs e)
        {
            Pick(PointToClient(new Point(e.X, e.Y))); string f = FileOf(e); if (f != null && Dropped != null) Dropped(f);
        }
        protected override void Dispose(bool d) { if (d) foreach (var t in thumbs.Values) if (t != null) t.Image.Dispose(); base.Dispose(d); }
    }

    //## Text box that records a key combo // Backspace clears it
    class HotkeyBox : TextBox
    {
        public HotkeyBox() { ReadOnly = true; BackColor = SystemColors.Window; ShortcutsEnabled = false; }
        protected override bool ProcessCmdKey(ref Message msg, Keys k)
        {
            Keys key = k & Keys.KeyCode, mod = k & Keys.Modifiers;
            if (key == Keys.Tab) return base.ProcessCmdKey(ref msg, k);
            if (key == Keys.Back || key == Keys.Delete && mod == 0) { Text = ""; return true; }
            if (key == Keys.ControlKey || key == Keys.Menu || key == Keys.ShiftKey || key == Keys.LWin || key == Keys.RWin) return true;
            bool fn = key >= Keys.F1 && key <= Keys.F24;
            if (!fn && (mod & (Keys.Control | Keys.Alt)) == 0) return true; // plain typing must stay usable
            Text = ((mod & Keys.Control) != 0 ? "Ctrl+" : "") + ((mod & Keys.Alt) != 0 ? "Alt+" : "") + ((mod & Keys.Shift) != 0 ? "Shift+" : "") + key;
            return true;
        }
    }

    class SettingsForm : Form
    {
        readonly App app; readonly Settings draft; float s; bool filling;
        readonly TabControl tabs = new TabControl(); readonly DesktopView view = new DesktopView();
        readonly ComboBox mode = Combo("Leave my wallpaper alone", "Different image on each monitor", "One image stretched across all monitors", "Same image on every monitor");
        readonly ComboBox fit = Combo("Fill (crop to cover)", "Fit (shrink to show all of it)", "Stretch (ignore proportions)", "Center (original size)", "Tile (repeat)");
        readonly TextBox path = new TextBox { ReadOnly = true }; readonly Label target = new Label(), status = new Label();
        readonly NumericUpDown minutes = new NumericUpDown { Minimum = 1, Maximum = 10080 }; readonly CheckBox shuffle = new CheckBox { Text = "Shuffle" };
        readonly Button image, folder, clear, color, next, apply, arrange, applyLayout; readonly CheckBox boot;
        static readonly string[] Modes = { "Off", "PerMonitor", "Span", "Same" };

        static ComboBox Combo(params string[] items) { var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }; c.Items.AddRange(items); return c; }

        //## Work on a copy of the settings // Build the window & tabs // Nothing is saved until OK or Apply
        public SettingsForm(App app)
        {
            this.app = app; draft = app.Settings.Clone(); view.Draft = draft;
            var home = Mon.All().First(m => m.Primary); s = home.Scale;
            Text = "Monitor Monarch"; Icon = App.AppIcon(); AutoScaleMode = AutoScaleMode.None; Font = Theme.Font(12 * s, FontStyle.Regular);
            FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; StartPosition = FormStartPosition.Manual;
            ClientSize = new Size(P(760), P(612));
            Location = new Point(home.Work.X + (home.Work.Width - Width) / 2, home.Work.Y + (home.Work.Height - Height) / 2);
            Put(this, tabs, 10, 10, 740, 532);

            var ok = new Button { Text = "OK" }; var cancel = new Button { Text = "Cancel" }; apply = new Button { Text = "Apply" };
            Put(this, status, 14, 584, 736, 20); boot = new CheckBox { Text = "Start Monitor Monarch when I sign in to Windows", Checked = App.RunsAtStartup }; Put(this, boot, 16, 553, 400, 24);
            boot.CheckedChanged += delegate { App.RunsAtStartup = boot.Checked; status.Text = boot.Checked ? "Monitor Monarch will start when you sign in." : "Monitor Monarch will no longer start by itself."; };
            Put(this, ok, 478, 551, 86, 28); Put(this, cancel, 571, 551, 86, 28); Put(this, apply, 664, 551, 86, 28);
            ok.Click += delegate { Commit(); Close(); }; cancel.Click += delegate { Close(); }; apply.Click += delegate { Commit(); };
            AcceptButton = ok; CancelButton = cancel;

            //## Wallpaper tab // Mode, monitor preview, image & slideshow options
            var t = Page("Wallpaper");
            Say(t, "Wallpaper mode", 12, 15, 105); Put(t, mode, 120, 12, 300, 24);
            arrange = new Button { Text = "Rearrange monitors" }; applyLayout = new Button { Text = "Apply layout", Enabled = false }; Put(t, arrange, 452, 10, 142, 27); Put(t, applyLayout, 600, 10, 120, 27);
            arrange.Click += delegate { Arrange(!view.Arrange); }; applyLayout.Click += delegate { ApplyLayout(); }; view.Arranged += delegate { applyLayout.Enabled = true; };
            Put(t, view, 12, 46, 708, 284);
            Put(t, target, 12, 340, 700, 20);
            image = new Button { Text = "Choose image..." }; folder = new Button { Text = "Choose folder..." }; clear = new Button { Text = "Clear" }; color = new Button { Text = "Background color..." }; next = new Button { Text = "Next image now" };
            Put(t, path, 12, 365, 360, 24); Put(t, image, 382, 363, 122, 27); Put(t, folder, 510, 363, 122, 27); Put(t, clear, 639, 363, 81, 27);
            Say(t, "Image fit", 12, 405, 80); Put(t, fit, 95, 402, 230, 24); Put(t, color, 340, 400, 142, 27);
            Say(t, "Change every", 12, 441, 85); Put(t, minutes, 98, 438, 65, 24); Say(t, "minutes", 168, 441, 55); Put(t, shuffle, 232, 439, 80, 22); Put(t, next, 340, 436, 142, 27);
            Say(t, "Tip: drop an image or folder onto a monitor above, or drag an image to choose which part shows. A folder becomes a slideshow.", 12, 473, 700).ForeColor = SystemColors.GrayText;

            mode.SelectedIndex = Math.Max(0, Array.IndexOf(Modes, view.Mode));
            mode.SelectedIndexChanged += delegate { draft.Set("Wallpaper", "Mode", Modes[mode.SelectedIndex]); Fill(); };
            Activated += delegate { if (!view.Arrange) { view.ReadCurrent(); view.Invalidate(); } }; // another program may have changed it
            view.SelectionChanged += Fill; view.Edited += delegate { status.Text = ""; };
            view.Dropped += delegate(string f) { NeedMode(); Source(f); };
            image.Click += delegate
            {
                using (var d = new OpenFileDialog { Title = "Choose a wallpaper", Filter = "Images|*.jpg;*.jpeg;*.jfif;*.png;*.bmp;*.gif;*.tif;*.tiff;*.webp;*.heic;*.avif|All files|*.*" })
                    if (d.ShowDialog(this) == DialogResult.OK) Source(d.FileName);
            };
            folder.Click += delegate
            {
                using (var d = new FolderBrowserDialog { Description = "Choose a folder of images for the slideshow", ShowNewFolderButton = false })
                    if (d.ShowDialog(this) == DialogResult.OK) Source(d.SelectedPath);
            };
            clear.Click += delegate { draft.Set(view.Section, "Color", ""); Source(""); };
            color.Click += delegate
            {
                using (var d = new ColorDialog { FullOpen = true, Color = WallSpec.Read(draft, view.Section).Color })
                    if (d.ShowDialog(this) == DialogResult.OK) { draft.Set(view.Section, "Color", "#" + (d.Color.ToArgb() & 0xFFFFFF).ToString("X6")); Fill(); }
            };
            fit.SelectedIndexChanged += delegate { if (!filling) { draft.Set(view.Section, "Fit", ((Fit)fit.SelectedIndex).ToString()); Fill(); } };
            minutes.ValueChanged += delegate { if (!filling) draft.Set(view.Section, "Minutes", (int)minutes.Value); };
            shuffle.CheckedChanged += delegate { if (!filling) draft.Set(view.Section, "Shuffle", shuffle.Checked); };
            next.Click += delegate { Commit(); app.Wallpapers.Next(); draft.CopyFrom(app.Settings, true); view.Invalidate(); };

            //## Taskbars tab // Pick monitors, style & what to show
            t = Page("Taskbars"); int y = 14;
            Check(t, "Show Monitor Monarch taskbars", "Taskbar", "On", true, 12, ref y);
            foreach (var m in Mon.All())
            {
                bool win = App.HasWindowsBar(m); var c = Check(t, m.Label + "  -  " + m.Bounds.Width + " x " + m.Bounds.Height + (win ? "  (has a Windows taskbar)" : ""), "Taskbar", "On:" + m.Id, true, 32, ref y);
                if (win) { c.Enabled = false; c.Checked = false; draft.Set("Taskbar", "On:" + m.Id, app.Settings.Bool("Taskbar", "On:" + m.Id, true)); }
            }
            y += 8;
            Choice(t, "Position", "Edge", new[] { "Bottom", "Top" }, new[] { "Bottom", "Top" }, ref y);
            Choice(t, "Start button opens", "Start", new[] { "Own", "Windows" }, new[] { "Monitor Monarch menu, on that monitor", "Windows Start menu, on the main monitor" }, ref y);
            var styleBox = Choice(t, "Taskbar style", "Style", new[] { "Exact", "Custom" }, new[] { "Exact copy of my main taskbar", "Custom (use the options below)" }, ref y); y += 8;
            Choice(t, "Show windows from", "AllWindows", new[] { "1", "0" }, new[] { "All monitors", "The same monitor only" }, ref y);
            y += 6;
            Check(t, "Show window titles next to icons", "Taskbar", "Labels", false, 12, ref y);
            Check(t, "Show the programs pinned to my Windows taskbar", "Taskbar", "Pins", true, 12, ref y);
            Check(t, "Show system tray icons", "Taskbar", "Tray", true, 12, ref y);
            Check(t, "Show clock and calendar", "Taskbar", "Clock", true, 12, ref y);
            Check(t, "Use a thinner taskbar", "Taskbar", "Small", false, 12, ref y);

            //## Only custom style uses the look options // Gray them out for an exact copy
            var look = t.Controls.Cast<Control>().Where(c => c.Top > styleBox.Bottom).ToList();
            Action gray = delegate { foreach (var c in look) c.Enabled = styleBox.SelectedIndex == 1; }; styleBox.SelectedIndexChanged += delegate { gray(); }; gray();

            //## Hotkeys tab // One box per action
            t = Page("Hotkeys"); t.AutoScroll = true; y = 12;
            Say(t, "Click a box and press the keys you want. Backspace turns a hotkey off.", 12, y, 680); y += 28;
            foreach (var a in app.Actions)
            {
                string id = a.Id; Say(t, a.Label, 12, y + 3, 270); var b = new HotkeyBox { Text = app.HotkeyOf(draft, a) }; Put(t, b, 290, y, 220, 24); y += 28;
                b.TextChanged += delegate { draft.Set("Hotkeys", id, b.Text); };
                b.Enter += delegate { app.ReleaseHotkeys(); }; b.Leave += delegate { app.RegisterHotkeys(); }; // let the box see the keys
            }

            //## General tab // Dimming & settings folder
            t = Page("General"); y = 14;
            Say(t, "Dim inactive monitors by", 12, y + 3, 160); var dim = new NumericUpDown { Minimum = 10, Maximum = 95, Value = Math.Max(10, Math.Min(95, draft.Int("General", "Dim", 60))) };
            Put(t, dim, 175, y, 60, 24); Say(t, "percent", 241, y + 3, 80); y += 40; dim.ValueChanged += delegate { draft.Set("General", "Dim", (int)dim.Value); };
            Say(t, "Settings are stored in:", 12, y, 400); y += 22; Put(t, new TextBox { ReadOnly = true, Text = Settings.Folder }, 12, y, 560, 24);

            Fill(); if (app.FailedHotkeys.Count > 0) status.Text = "Hotkeys used by another program: " + string.Join(", ", app.FailedHotkeys);
        }

        //////////////////////////////// Layout Helpers (numbers are for 100% scale) ////////////////////////////////

        int P(double v) { return (int)Math.Round(v * s); }
        void Put(Control parent, Control c, int x, int y, int w, int h) { c.SetBounds(P(x), P(y), P(w), P(h)); parent.Controls.Add(c); }
        TabPage Page(string name) { var p = new TabPage(name) { UseVisualStyleBackColor = true }; tabs.TabPages.Add(p); return p; }
        Label Say(Control parent, string text, int x, int y, int w) { var l = new Label { Text = text, UseMnemonic = false }; Put(parent, l, x, y, w, 20); return l; }

        //## Add a checkbox or dropdown tied to one setting
        CheckBox Check(Control parent, string text, string sec, string key, bool def, int x, ref int y)
        {
            var c = new CheckBox { Text = text, Checked = draft.Bool(sec, key, def), UseMnemonic = false }; Put(parent, c, x, y, 600, 24); y += 27;
            c.CheckedChanged += delegate { draft.Set(sec, key, c.Checked); }; return c;
        }

        ComboBox Choice(Control parent, string label, string key, string[] values, string[] names, ref int y)
        {
            Say(parent, label, 12, y + 3, 140); var c = Combo(names); Put(parent, c, 155, y, 290, 24); y += 32;
            c.SelectedIndex = Math.Max(0, Array.IndexOf(values, draft.Get("Taskbar", key, values[0])));
            c.SelectedIndexChanged += delegate { draft.Set("Taskbar", key, values[c.SelectedIndex]); }; return c;
        }

        //////////////////////////////// Monitor Layout ////////////////////////////////

        //## Turn rearranging on or off // Turning it off goes back to the current layout
        void Arrange(bool on)
        {
            view.Arrange = on; arrange.Text = on ? "Stop rearranging" : "Rearrange monitors"; applyLayout.Enabled = false; view.Reload(); Fill();
        }

        //## Save the old spots // Apply the new ones // Go back unless the user keeps them
        void ApplyLayout()
        {
            var old = DisplayLayout.Spots(Mon.All()); bool ok = DisplayLayout.Apply(view.Spots), keep = false;
            if (ok) using (var ask = new KeepLayout(s)) keep = ask.ShowDialog(this) == DialogResult.OK;
            if (!keep) DisplayLayout.Apply(old);
            Arrange(false); status.Text = !ok ? "Windows did not accept that layout." : keep ? "Monitor layout saved." : "Went back to the old monitor layout.";
        }

        //////////////////////////////// Wallpaper Tab ////////////////////////////////

        void NeedMode() { if (mode.SelectedIndex == 0) mode.SelectedIndex = 1; }
        //## Store the chosen image or folder // Reset the pan position
        void Source(string f)
        {
            draft.Set(view.Section, "Source", f); draft.Set(view.Section, "PanX", 50); draft.Set(view.Section, "PanY", 50);
            Fill(); if (Directory.Exists(f) && WallSpec.Images(f).Count == 0) status.Text = "That folder has no images directly inside it.";
        }

        //## Update all controls for the selected monitor // Turn off the ones that don't apply
        void Fill()
        {
            filling = true; string m = view.Mode; bool on = m != "Off"; var w = WallSpec.Read(draft, view.Section); bool slides = on && w.IsFolder;
            var mon = Mon.All().FirstOrDefault(x => x.Id == view.Selected);
            target.Text = m == "Off" ? "Monitor Monarch will not touch your wallpaper. Choose a mode above to begin."
                : m == "Span" ? "One image across the whole desktop:" : m == "Same" ? "Every monitor:" : (mon == null ? "" : mon.Label) + "  (click another monitor to change it)";
            if (view.Arrange) target.Text = "Drag the monitors to match your desk, then choose Apply layout. This changes the real layout in Windows.";
            path.Text = w.Source; fit.SelectedIndex = (int)w.Fit; minutes.Value = w.Minutes; shuffle.Checked = w.Shuffle;
            foreach (Control c in new Control[] { path, image, folder, clear, color, fit }) c.Enabled = on && !view.Arrange;
            foreach (Control c in new Control[] { minutes, shuffle, next }) c.Enabled = slides && !view.Arrange;
            status.Text = ""; filling = false; view.Invalidate();
        }

        //## Save & Apply // Report hotkeys that are already in use
        void Commit()
        {
            app.Accept(draft);
            status.Text = app.FailedHotkeys.Count > 0 ? "Hotkeys used by another program: " + string.Join(", ", app.FailedHotkeys) : "Applied.";
        }

        public void MonitorsChanged() { if (view.Arrange && view.Changed) return; view.Reload(); Fill(); }

        //## Resize everything when moved to a monitor with a different scale
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x2E0) // moved to a monitor with another scale
            {
                float to = (m.WParam.ToInt32() & 0xFFFF) / 96f, k = to / s; if (Math.Abs(k - 1) < 0.01) return;
                s = to; SuspendLayout(); Font = Theme.Font(12 * s, FontStyle.Regular);
                foreach (Control c in Controls) c.Scale(new SizeF(k, k));
                ResumeLayout(); var r = (RECT)System.Runtime.InteropServices.Marshal.PtrToStructure(m.LParam, typeof(RECT));
                Location = new Point(r.L, r.T); ClientSize = new Size(P(760), P(612)); return;
            }
            base.WndProc(ref m);
        }

        //## Turn hotkeys back on // Free the preview images
        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e); app.RegisterHotkeys();
            BeginCleanup();
        }
        static void BeginCleanup() { var t = new Timer { Interval = 1500 }; t.Tick += delegate { t.Dispose(); GC.Collect(); }; t.Start(); }
    }
}
