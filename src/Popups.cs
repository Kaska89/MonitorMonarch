//##/##/## Monitor Monarch ##/##/## Popups ##/##/##
//////////////////////////////////////////////////#
    //### Kaska Young
        //### 12/21/26
        //##//##//## Window previews // Hidden icons // Calendar // Hover highlight ##//##//##

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace MonitorMonarch
{
    //## Base form for bars & popups // Never steals focus from the active window
    class QuietForm : Form
    {
        public QuietForm()
        {
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; AutoScaleMode = AutoScaleMode.None;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get { var p = base.CreateParams; p.ExStyle |= 0x08000000 | 0x80 | 8; return p; } // no activate, tool window, topmost
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x21) { m.Result = (IntPtr)3; return; } // WM_MOUSEACTIVATE // answer MA_NOACTIVATE
            if (m.Msg == 0x2E0) return; // WM_DPICHANGED // the app rebuilds everything instead
            base.WndProc(ref m);
        }

        //## Draw an icon at an exact size // Copy pixels 1:1 when sizes match so it stays sharp // Otherwise resample smoothly
        public static void DrawIcon(Graphics g, Bitmap b, Rectangle r, int size)
        {
            if (b == null) return;
            bool same = b.Width == size && b.Height == size;
            g.InterpolationMode = same ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = same ? PixelOffsetMode.Half : PixelOffsetMode.HighQuality;
            g.DrawImage(b, new Rectangle(r.X + (r.Width - size) / 2, r.Y + (r.Height - size) / 2, size, size));
            g.PixelOffsetMode = PixelOffsetMode.Default;
        }
        public static void Fill(Graphics g, Color c, Rectangle r) { using (var b = new SolidBrush(c)) g.FillRectangle(b, r); }
    }

    //## See-through highlight for the hovered button // Sits above the live copy since nothing can be drawn on it
    class Glow : QuietForm
    {
        public Glow() { BackColor = Color.White; Opacity = 0.10; Text = "Monitor Monarch highlight"; }
        protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x20 | 0x80000; return p; } } // click through, layered
        public void ShowOn(Rectangle r)
        {
            if (!Visible) Visible = true;
            Native.SetWindowPos(Handle, (IntPtr)(-1), r.X, r.Y, r.Width, r.Height, Native.SWP_NOACTIVATE);
        }
    }

    //## Live previews for one app // One tile per window // Click to switch, X or middle click to close
    class Preview : QuietForm
    {
        class Tile { public Win Win; public Rectangle R, X; public IntPtr Thumb; }
        readonly float s; readonly Font font; readonly Timer watch = new Timer { Interval = 120 };
        readonly List<Tile> tiles = new List<Tile>(); Rectangle anchor; Tile hot; bool onX;

        public Preview(float scale)
        {
            s = scale; font = Theme.Font(12 * s, FontStyle.Regular); Text = "Monitor Monarch preview";
            //## Hide once the mouse leaves both the button & the preview
            watch.Tick += delegate { var c = Cursor.Position; if (!anchor.Contains(c) && !Rectangle.Inflate(Bounds, 0, P(8)).Contains(c)) Hide(); };
        }
        int P(double v) { return (int)Math.Round(v * s); }

        public void ShowFor(IList<Win> wins, Rectangle button, Rectangle mon, bool below)
        {
            //## Size the tiles to fit the monitor // Shrink them when an app has many windows
            Drop(); anchor = button; int pad = P(8), head = P(28), n = Math.Max(1, wins.Count);
            int maxW = Math.Max(P(90), Math.Min(P(240), (mon.Width - 2 * pad) / n - pad)), maxH = maxW * 5 / 8, x = pad, height = head + maxH + pad;
            Visible = true;
            foreach (var w in wins)
            {
                //## Register a live thumbnail // Scale to fit the tile & keep proportions // Center it
                var t = new Tile { Win = w, R = new Rectangle(x, 0, maxW, height) }; t.X = new Rectangle(t.R.Right - P(24), P(2), P(24), P(24)); SIZE src = new SIZE();
                if (Native.DwmRegisterThumbnail(Handle, w.Hwnd, out t.Thumb) == 0) Native.DwmQueryThumbnailSourceSize(t.Thumb, out src); else t.Thumb = IntPtr.Zero;
                if (src.W > 0 && src.H > 0)
                {
                    double k = Math.Min(1, Math.Min((double)maxW / src.W, (double)maxH / src.H)); int tw = (int)(src.W * k), th = (int)(src.H * k);
                    var p = new THUMBPROPS { Flags = 1 | 4 | 8, Dest = new RECT(new Rectangle(x + (maxW - tw) / 2, head + (maxH - th) / 2, tw, th)), Opacity = 255, Visible = true };
                    Native.DwmUpdateThumbnailProperties(t.Thumb, ref p);
                }
                tiles.Add(t); x += maxW + pad;
            }
            int left = Math.Max(mon.Left, Math.Min(button.X + (button.Width - x) / 2, mon.Right - x));
            Native.SetWindowPos(Handle, (IntPtr)(-1), left, below ? button.Bottom + P(4) : button.Top - height - P(4), x, height, Native.SWP_NOACTIVATE);
            Invalidate(); watch.Start();
        }

        void Drop() { foreach (var t in tiles) if (t.Thumb != IntPtr.Zero) Native.DwmUnregisterThumbnail(t.Thumb); tiles.Clear(); hot = null; }
        protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); if (!Visible) { watch.Stop(); Drop(); } }
        protected override void OnMouseMove(MouseEventArgs e) { hot = tiles.FirstOrDefault(t => t.R.Contains(e.Location)); onX = hot != null && hot.X.Contains(e.Location); Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            var t = tiles.FirstOrDefault(i => i.R.Contains(e.Location)); if (t == null) return;
            bool close = e.Button == MouseButtons.Middle || t.X.Contains(e.Location); IntPtr h = t.Win.Hwnd;
            Hide(); if (close) WinOps.Close(h); else WinOps.Activate(h);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Theme.Hover);
            foreach (var t in tiles)
            {
                if (t == hot) { Fill(e.Graphics, Theme.Active, Rectangle.Inflate(t.R, P(4), 0)); Fill(e.Graphics, onX ? Color.FromArgb(196, 43, 28) : Theme.Active, t.X); }
                DrawIcon(e.Graphics, t.Win.Icon, new Rectangle(t.R.X, 0, P(16), P(28)), P(16));
                TextRenderer.DrawText(e.Graphics, t.Win.Title, font, Rectangle.FromLTRB(t.R.X + P(20), 0, t.X.Left, P(28)), Theme.Text, TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                if (t == hot) TextRenderer.DrawText(e.Graphics, "\u2715", font, t.X, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }
        protected override void Dispose(bool d) { Drop(); if (d) watch.Dispose(); base.Dispose(d); }
    }

    //## Popup grid of hidden tray icons // Opens above the arrow like the Windows one
    class HiddenIcons : QuietForm
    {
        readonly Tray tray; readonly float s; readonly ToolTip tip = new ToolTip { ShowAlways = true }; readonly Timer watch = new Timer { Interval = 100 };
        const int Cols = 5; int cell, hot = -1; Rectangle anchor;
        List<TrayIcon> Hidden { get { return tray.Icons.Where(i => i.Overflow).ToList(); } }

        public HiddenIcons(Tray t, float scale)
        {
            tray = t; s = scale; cell = (int)(40 * s); Text = "Monitor Monarch hidden icons"; tray.Changed += Redraw;
            //## Close on any click outside of the popup // Mouse buttons are checked directly since this form never has focus
            watch.Tick += delegate { if (Control.MouseButtons != MouseButtons.None && !Bounds.Contains(Cursor.Position) && !anchor.Contains(Cursor.Position)) Hide(); };
        }
        void Redraw() { if (Visible) Invalidate(); }

        public void Toggle(Rectangle button, Rectangle mon, bool below)
        {
            if (Visible) { Hide(); return; }
            anchor = button; int n = Hidden.Count, cols = Math.Min(Cols, Math.Max(1, n)), w = cols * cell, h = (n + cols - 1) / cols * cell; if (n == 0) return;
            Visible = true; watch.Start();
            Native.SetWindowPos(Handle, (IntPtr)(-1), Math.Max(mon.Left, Math.Min(button.X + (button.Width - w) / 2, mon.Right - w)), below ? button.Bottom : button.Top - h, w, h, Native.SWP_NOACTIVATE);
        }
        int At(Point p) { int i = p.Y / cell * Cols + p.X / cell; return i >= 0 && i < Hidden.Count ? i : -1; }
        protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); if (!Visible) watch.Stop(); }
        protected override void OnMouseMove(MouseEventArgs e) { int i = At(e.Location); if (i == hot) return; hot = i; tip.SetToolTip(this, i < 0 ? "" : Hidden[i].Tip); Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { hot = -1; Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { int i = At(e.Location); if (i < 0) return; var t = Hidden[i]; Hide(); Tray.Click(t, e.Button, e.Clicks > 1); }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Theme.Hover); var all = Hidden;
            for (int i = 0; i < all.Count; i++)
            {
                var r = new Rectangle(i % Cols * cell, i / Cols * cell, cell, cell); if (i == hot) Fill(e.Graphics, Theme.Active, r);
                DrawIcon(e.Graphics, all[i].Image, r, (int)(16 * s));
            }
        }
        protected override void Dispose(bool d) { if (d) { tray.Changed -= Redraw; watch.Dispose(); tip.Dispose(); } base.Dispose(d); }
    }

    //## Month calendar above the clock // Closes when it loses focus
    class CalendarPopup : Form
    {
        readonly MonthCalendar cal = new MonthCalendar { MaxSelectionCount = 1, Location = new Point(1, 1) };
        public CalendarPopup(float s)
        {
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None; BackColor = Theme.Dim; cal.Font = Theme.Font(12 * s, FontStyle.Regular); Text = "Monitor Monarch calendar";
            Controls.Add(cal);
        }
        public void ShowAt(Rectangle bar, bool below)
        {
            Location = bar.Location; Show(); // calendar only knows its size once it exists
            ClientSize = new Size(cal.Width + 2, cal.Height + 2);
            Location = new Point(bar.Right - Width, below ? bar.Bottom : bar.Top - Height);
            Native.SetForegroundWindow(Handle);
        }
        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); if (IsHandleCreated && !Disposing) BeginInvoke((Action)Close); }
    }
}
