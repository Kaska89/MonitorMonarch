//##/##/## Monitor Monarch ##/##/## Calendar ##/##/##
////////////////////////////////////////////////////#
    //### Kaska Young
        //### 12/25/26
        //##//##//## Clock & calendar popup drawn like the Windows 10 one ##//##//##

using System;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace MonitorMonarch
{
    //## Clock, date & month grid above the taskbar clock // Click the month to zoom out to months, then years // Closes when it loses focus
    class CalendarPopup : Form
    {
        const TextFormatFlags Mid = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
        const TextFormatFlags Near = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        const int MinYear = 1900, MaxYear = 2100;

        readonly float s; readonly Font big, medium, normal; readonly Timer tick = new Timer { Interval = 250 }; readonly CultureInfo culture = Gregorian();
        readonly Rectangle date, title, up, down; DateTime shown, picked, now = DateTime.Now; Point mouse = new Point(-1, -1); int zoom, wheel; // zoom 0 = days, 1 = months, 2 = years

        public CalendarPopup(float scale)
        {
            //## Set up the window & fonts // Place the fixed parts // Start on today
            s = scale; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual; AutoScaleMode = AutoScaleMode.None;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true); Text = "Monitor Monarch calendar"; BackColor = Theme.Back;
            big = new Font("Segoe UI Light", 46 * s, FontStyle.Regular, GraphicsUnit.Pixel); medium = new Font("Segoe UI Light", 24 * s, FontStyle.Regular, GraphicsUnit.Pixel); normal = Theme.Font(15 * s, FontStyle.Regular);
            ClientSize = new Size(P(360), P(476));
            date = new Rectangle(P(24), P(78), TextRenderer.MeasureText(now.ToString("D", culture), normal, Size.Empty, Near).Width, P(24));
            title = new Rectangle(P(12), P(132), P(220), P(36)); up = new Rectangle(P(252), P(132), P(48), P(36)); down = new Rectangle(P(300), P(132), P(48), P(36));
            shown = picked = now.Date;
            //## Update the clock once the second changes // Follow along if the day rolls over
            tick.Tick += delegate
            {
                var t = DateTime.Now; if (t.Second == now.Second && t.Date == now.Date) return;
                if (t.Date != now.Date && picked == now.Date) shown = picked = t.Date;
                now = t; Invalidate();
            };
            tick.Start();
        }

        int P(double v) { return (int)Math.Round(v * s); }

        //## Use the user's language & date formats // Switch to the Gregorian calendar so the grid & titles always agree
        static CultureInfo Gregorian()
        {
            var c = (CultureInfo)CultureInfo.CurrentCulture.Clone(); var g = c.OptionalCalendars.OfType<GregorianCalendar>().FirstOrDefault();
            if (!(c.Calendar is GregorianCalendar) && g != null) c.DateTimeFormat.Calendar = g;
            return c;
        }

        protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x80; return p; } } // tool window, keeps it out of Alt+Tab
        protected override void WndProc(ref Message m) { if (m.Msg != 0x2E0) base.WndProc(ref m); } // WM_DPICHANGED // already sized for its monitor
        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); if (IsHandleCreated && !Disposing) BeginInvoke((Action)Close); }
        protected override void Dispose(bool d) { if (d) { tick.Dispose(); big.Dispose(); medium.Dispose(); normal.Dispose(); } base.Dispose(d); }

        //## Sit against the taskbar in the corner by the clock // Take focus so a click elsewhere closes it
        public void ShowAt(Rectangle bar, bool below)
        {
            var place = new Rectangle(bar.Right - Width, below ? bar.Bottom : bar.Top - Height, Width, Height);
            Bounds = place; Show(); Bounds = place;
            Native.SetForegroundWindow(Handle);
        }

        //////////////////////////////// Grid ////////////////////////////////

        int Cols { get { return zoom == 0 ? 7 : 4; } }
        int Count { get { return zoom == 0 ? 42 : 16; } }
        Rectangle Cell(int i)
        {
            int w = zoom == 0 ? 48 : 84, h = zoom == 0 ? 42 : 70, y = zoom == 0 ? 210 : 178;
            return Rectangle.FromLTRB(P(12 + i % Cols * w), P(y + i / Cols * h), P(12 + (i % Cols + 1) * w) - P(2), P(y + (i / Cols + 1) * h) - P(2));
        }

        //## Find the date a cell stands for // Days start on the user's first day of the week // Years start at the decade
        DateTime At(int i)
        {
            if (zoom == 1) return new DateTime(shown.Year, 1, 1).AddMonths(i);
            if (zoom == 2) return new DateTime(shown.Year / 10 * 10 + i, 1, 1);
            var first = new DateTime(shown.Year, shown.Month, 1);
            return first.AddDays(i - ((int)first.DayOfWeek - (int)culture.DateTimeFormat.FirstDayOfWeek + 7) % 7);
        }
        bool Same(DateTime a, DateTime b) { return a.Year == b.Year && (zoom == 2 || a.Month == b.Month && (zoom == 1 || a.Day == b.Day)); }
        bool Inside(DateTime d) { return zoom == 0 ? d.Month == shown.Month : zoom == 1 ? d.Year == shown.Year : d.Year / 10 == shown.Year / 10; }

        static DateTime Limit(DateTime d) { return d.Year < MinYear ? new DateTime(MinYear, 1, 1) : d.Year > MaxYear ? new DateTime(MaxYear, 12, 31) : d; }

        //## Step one month, year or decade depending on the zoom
        void Step(int by) { shown = Limit(zoom == 0 ? shown.AddMonths(by) : shown.AddYears(zoom == 1 ? by : by * 10)); Invalidate(); }
        void Pick(DateTime d) { shown = picked = Limit(d); Invalidate(); }

        //////////////////////////////// Mouse & Keys ////////////////////////////////

        protected override void OnMouseMove(MouseEventArgs e) { if (mouse == e.Location) return; mouse = e.Location; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { mouse = new Point(-1, -1); Invalidate(); }
        protected override void OnMouseWheel(MouseEventArgs e) { wheel += e.Delta; int n = wheel / 120; wheel -= n * 120; if (n != 0) Step(-n); }

        //## Date = back to today // Month = zoom out // Arrows = step // Cell = pick a day or zoom back in
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (date.Contains(e.Location)) { zoom = 0; Pick(now.Date); return; }
            if (title.Contains(e.Location)) { zoom = Math.Min(2, zoom + 1); Invalidate(); return; }
            if (up.Contains(e.Location)) { Step(-1); return; }
            if (down.Contains(e.Location)) { Step(1); return; }
            for (int i = 0; i < Count; i++)
            {
                if (!Cell(i).Contains(e.Location)) continue;
                var d = At(i); if (zoom == 0) { Pick(d); return; }
                shown = Limit(zoom == 1 ? d : new DateTime(d.Year, shown.Month, 1)); zoom--; Invalidate(); return;
            }
        }

        //## Escape closes // Arrows move the picked day // Page Up & Down step // Home = today
        protected override bool ProcessCmdKey(ref Message msg, Keys k)
        {
            int d = k == Keys.Left ? -1 : k == Keys.Right ? 1 : k == Keys.Up ? -7 : k == Keys.Down ? 7 : 0;
            if (k == Keys.Escape) Close();
            else if (k == Keys.PageUp) Step(-1);
            else if (k == Keys.PageDown) Step(1);
            else if (k == Keys.Home) { zoom = 0; Pick(now.Date); }
            else if (d != 0) { zoom = 0; Pick(picked.AddDays(d)); }
            else return base.ProcessCmdKey(ref msg, k);
            return true;
        }

        //////////////////////////////// Drawing ////////////////////////////////

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Theme.Back); var f = culture.DateTimeFormat;
            DrawClock(g, f);
            TextRenderer.DrawText(g, now.ToString("D", culture), normal, date, date.Contains(mouse) ? Theme.Dim : Theme.Line, Near);
            QuietForm.Fill(g, Theme.Active, new Rectangle(0, P(118), Width, Math.Max(1, P(1))));

            //## Draw the title & arrows
            int ten = shown.Year / 10 * 10;
            string head = zoom == 0 ? shown.ToString("Y", culture) : zoom == 1 ? shown.Year.ToString() : ten + " - " + (ten + 9);
            TextRenderer.DrawText(g, head, normal, new Rectangle(P(24), title.Y, title.Width, title.Height), title.Contains(mouse) ? Theme.Dim : Theme.Text, Near);
            Arrow(g, up, -1); Arrow(g, down, 1);

            //## Draw the day names // Start on the user's first day of the week
            for (int i = 0; zoom == 0 && i < 7; i++)
            {
                var c = Cell(i); TextRenderer.DrawText(g, f.ShortestDayNames[((int)f.FirstDayOfWeek + i) % 7], normal, new Rectangle(c.X, P(174), c.Width, P(34)), Theme.Text, Mid);
            }

            //## Draw every cell // Fill today with the accent color // Outline the picked day // Outline the one under the mouse // Fade days outside of the month
            for (int i = 0; i < Count; i++)
            {
                var r = Cell(i); var d = At(i); bool today = Same(d, now), chosen = zoom == 0 && Same(d, picked), hot = r.Contains(mouse); int line = Math.Max(1, P(2));
                if (today) QuietForm.Fill(g, Theme.Accent, r);
                if (chosen && today) { Frame(g, Theme.Line, r, line); Frame(g, Theme.Back, Rectangle.Inflate(r, -line, -line), line); }
                else if (chosen) Frame(g, Theme.Line, r, line);
                if (hot && !chosen) Frame(g, Theme.Dim, r, line);
                string text = zoom == 0 ? d.Day.ToString() : zoom == 1 ? f.AbbreviatedMonthNames[d.Month - 1] : d.Year.ToString();
                bool dark = Theme.Accent.R * 299 + Theme.Accent.G * 587 + Theme.Accent.B * 114 > 160000;
                TextRenderer.DrawText(g, text, normal, r, today ? (dark ? Color.Black : Color.White) : Inside(d) ? Theme.Text : Theme.Dim, Mid);
            }
        }

        //## Draw the time large & AM/PM small // Some languages put AM/PM first
        void DrawClock(Graphics g, DateTimeFormatInfo f)
        {
            string pattern = f.LongTimePattern, time = now.ToString(pattern.Replace("t", "").Trim(), culture), half = pattern.Contains("t") ? now.ToString("tt", culture) : "";
            bool first = pattern.TrimStart().StartsWith("t"); int x = P(22), wide = TextRenderer.MeasureText(g, time, big, Size.Empty, Near).Width, small = half == "" ? 0 : TextRenderer.MeasureText(g, half, medium, Size.Empty, Near).Width + P(8);
            TextRenderer.DrawText(g, time, big, new Rectangle(first ? x + small : x, P(14), wide, P(62)), Theme.Text, Near);
            if (half != "") TextRenderer.DrawText(g, half, medium, new Rectangle(first ? x : x + wide + P(8), P(30), small, P(42)), Theme.Text, Near);
        }

        static void Frame(Graphics g, Color c, Rectangle r, int w) { using (var p = new Pen(c, w) { Alignment = System.Drawing.Drawing2D.PenAlignment.Inset }) g.DrawRectangle(p, r.X, r.Y, r.Width - (w == 1 ? 1 : 0), r.Height - (w == 1 ? 1 : 0)); }

        void Arrow(Graphics g, Rectangle r, int dir)
        {
            float x = r.X + r.Width / 2f, y = r.Y + r.Height / 2f, a = 7 * s, b = 3.5f * s * dir; var old = g.SmoothingMode; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var p = new Pen(r.Contains(mouse) ? Theme.Text : Theme.Dim, 1.5f * s)) g.DrawLines(p, new[] { new PointF(x - a, y - b), new PointF(x, y + b), new PointF(x + a, y - b) });
            g.SmoothingMode = old;
        }
    }
}
