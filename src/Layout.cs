//##/##/## Monitor Monarch ##/##/## Monitor Layout ##/##/##
//////////////////////////////////////////////////////////#
    //### Kaska Young
        //### 12/21/26
        //##//##//## Rearrange the real monitor layout // Undo if it goes wrong ##//##//##

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MonitorMonarch
{
    //## Rearrange the real monitor layout in Windows // Same result as Display settings
    static class DisplayLayout
    {
        const int MinTouch = 100; // monitors must share at least this much edge or the mouse can't cross
        static int Clamp(int v, int a, int b) { return v < a ? a : v > b ? b : v; }

        //## Snap to a nearby top, bottom or middle line of a neighbor
        static int Snap(int y, int h, Rectangle o)
        {
            foreach (int t in new[] { o.Top, o.Bottom - h, o.Top + (o.Height - h) / 2 }) if (Math.Abs(y - t) < 60) return t;
            return y;
        }

        //## Tidy up after a drop // Monitors may not overlap or leave gaps // Main monitor always ends at 0,0 since Windows requires it
        public static void Settle(List<Mon> mons, Mon moved, Rectangle before)
        {
            var others = mons.Where(m => m != moved).ToList(); if (others.Count == 0) { moved.Bounds.Location = Point.Empty; return; }
            var start = others.Select(m => m.Bounds).Concat(new[] { before }).OrderBy(r => r.X).ToList();
            bool row = true; for (int i = 1; i < start.Count; i++) if (start[i].Left < start[i - 1].Right) row = false;
            int mid = moved.Bounds.Y + moved.Bounds.Height / 2;

            if (row && mid > others.Min(m => m.Bounds.Top) && mid < others.Max(m => m.Bounds.Bottom))
            {
                //## Side by side // Sort by center // Pack from left to right // Keep each height offset
                bool sideways = Math.Abs(moved.Bounds.Y - before.Y) < moved.Bounds.Height * 0.15; if (sideways) moved.Bounds.Y = before.Y;
                Mon prev = null; int x = 0;
                foreach (var m in mons.OrderBy(m => m.Bounds.X + m.Bounds.Width / 2).ToList())
                {
                    if (prev != null)
                    {
                        if (m == moved && !sideways) m.Bounds.Y = Snap(m.Bounds.Y, m.Bounds.Height, prev.Bounds);
                        m.Bounds.Y = Clamp(m.Bounds.Y, prev.Bounds.Top - m.Bounds.Height + MinTouch, prev.Bounds.Bottom - MinTouch);
                    }
                    m.Bounds.X = x; x += m.Bounds.Width; prev = m;
                }
            }
            else
            {
                //## Stacked or mixed // Attach the dropped monitor to the closest free edge
                moved.Bounds = Attach(moved.Bounds, others.Select(m => m.Bounds).ToList());
            }

            //## Start from the main monitor // Pull in any monitor left on its own
            var done = new List<Mon> { mons.FirstOrDefault(m => m.Primary) ?? mons[0] }; var left = mons.Where(m => m != done[0]).ToList();
            while (left.Count > 0)
            {
                var next = left.FirstOrDefault(m => done.Any(d => Touches(d.Bounds, m.Bounds)) && !done.Any(d => d.Bounds.IntersectsWith(m.Bounds)));
                if (next == null) { next = left[0]; next.Bounds = Attach(next.Bounds, done.Select(d => d.Bounds).ToList()); }
                done.Add(next); left.Remove(next);
            }
            Point zero = done[0].Bounds.Location; foreach (var m in mons) m.Bounds.Offset(-zero.X, -zero.Y);
        }

        public static bool Touches(Rectangle a, Rectangle b)
        {
            int x = Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left), y = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top);
            return x == 0 && y > 0 || y == 0 && x > 0;
        }

        //## Try all 4 sides of every monitor // Drop spots that overlap // Return the closest one
        static Rectangle Attach(Rectangle r, List<Rectangle> to)
        {
            var spots = new List<Rectangle>();
            foreach (var o in to)
            {
                int y = Clamp(Snap(r.Y, r.Height, o), o.Top - r.Height + MinTouch, o.Bottom - MinTouch), x = Clamp(Snap(r.X, r.Width, new Rectangle(o.Y, o.X, o.Height, o.Width)), o.Left - r.Width + MinTouch, o.Right - MinTouch);
                foreach (var p in new[] { new Point(o.Left - r.Width, y), new Point(o.Right, y), new Point(x, o.Top - r.Height), new Point(x, o.Bottom) }) spots.Add(new Rectangle(p, r.Size));
            }
            return spots.Where(s => !to.Any(o => o.IntersectsWith(s))).OrderBy(s => Math.Pow(s.X - r.X, 2) + Math.Pow(s.Y - r.Y, 2)).First();
        }

        //## Queue the new spot of each monitor // Apply them all in one go // Return false if Windows says no
        public static bool Apply(IEnumerable<KeyValuePair<string, Point>> spots)
        {
            foreach (var s in spots)
            {
                var d = new DEVMODE { Size = (short)Marshal.SizeOf(typeof(DEVMODE)), Fields = 0x20, X = s.Value.X, Y = s.Value.Y };
                int code = Native.ChangeDisplaySettingsEx(s.Key, ref d, IntPtr.Zero, 0x10000001, IntPtr.Zero); // save + no reset yet
                if (code != 0) { Log.Write("Layout refused for " + s.Key + ": " + code); return false; }
            }
            return Native.ChangeDisplaySettingsEx(null, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero) == 0;
        }

        public static List<KeyValuePair<string, Point>> Spots(IEnumerable<Mon> mons) { return mons.Select(m => new KeyValuePair<string, Point>(m.Device, m.Bounds.Location)).ToList(); }
    }

    //## Ask to keep the new layout // Undo by itself after 15 seconds in case a screen can't be reached
    class KeepLayout : Form
    {
        readonly Timer t = new Timer { Interval = 1000 }; int left = 15; readonly Label text = new Label();
        public KeepLayout(float s)
        {
            Text = "Monitor Monarch"; AutoScaleMode = AutoScaleMode.None; Font = Theme.Font(12 * s, FontStyle.Regular); FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false; TopMost = true; StartPosition = FormStartPosition.Manual; ClientSize = new Size((int)(340 * s), (int)(110 * s));
            var b = Mon.All().First(m => m.Primary).Bounds; Location = new Point(b.X + (b.Width - Width) / 2, b.Y + (b.Height - Height) / 2);
            var keep = new Button { Text = "Keep this layout", DialogResult = DialogResult.OK }; var undo = new Button { Text = "Undo", DialogResult = DialogResult.Cancel };
            text.SetBounds((int)(16 * s), (int)(16 * s), (int)(308 * s), (int)(36 * s)); keep.SetBounds((int)(110 * s), (int)(68 * s), (int)(124 * s), (int)(28 * s)); undo.SetBounds((int)(242 * s), (int)(68 * s), (int)(82 * s), (int)(28 * s));
            Controls.AddRange(new Control[] { text, keep, undo }); AcceptButton = keep; CancelButton = undo;
            t.Tick += delegate { left--; Count(); if (left <= 0) DialogResult = DialogResult.Cancel; }; Count(); t.Start();
        }
        void Count() { text.Text = "Keep this monitor layout?\nIt goes back to the old one in " + left + " seconds."; }
        protected override void Dispose(bool d) { if (d) t.Dispose(); base.Dispose(d); }
    }
}
