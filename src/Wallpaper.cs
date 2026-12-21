//##/##/## Monitor Monarch ##/##/## Wallpaper Engine ##/##/##
////////////////////////////////////////////////////////////#
    //### Kaska Young
        //### 12/21/26
        //##//##//## Fit, stretch or span images // Run slideshows // Hand the results to Windows ##//##//##

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace MonitorMonarch
{
    enum Fit { Fill, Fit, Stretch, Center, Tile }

    //## What to show in one area // One monitor, or the whole desktop when spanning
    class WallSpec
    {
        public string Section, Source, File; public Fit Fit; public Color Color;
        public int PanX, PanY, Minutes; public bool Shuffle;
        public bool IsFolder { get { return Source.Length > 0 && Directory.Exists(Source); } }

        public const string Span = "Wall:Span", Same = "Wall:Same";

        //## Pick the settings section for a monitor based on the mode
        public static string SectionFor(string mode, Mon m)
        {
            return mode == "Span" ? Span : mode == "Same" ? Same : "Wall:" + m.Id;
        }

        //## Read all options for one area // Clamp numbers to safe ranges // Resolve a folder to its current image
        public static WallSpec Read(Settings s, string sec)
        {
            Fit fit; if (!Enum.TryParse(s.Get(sec, "Fit", "Fill"), out fit)) fit = Fit.Fill;
            Color c; try { c = ColorTranslator.FromHtml(s.Get(sec, "Color", "#000000")); } catch { c = Color.Black; }
            var w = new WallSpec
            {
                Section = sec, Source = s.Get(sec, "Source", ""), Fit = fit, Color = c,
                PanX = Clamp(s.Int(sec, "PanX", 50), 0, 100), PanY = Clamp(s.Int(sec, "PanY", 50), 0, 100),
                Minutes = Clamp(s.Int(sec, "Minutes", 30), 1, 10080), Shuffle = s.Bool(sec, "Shuffle", true)
            };
            w.File = w.Source;
            if (w.IsFolder)
            {
                w.File = s.Get("State", sec, "");
                if (!System.IO.File.Exists(w.File) || !string.Equals(Path.GetDirectoryName(w.File), w.Source.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    w.File = Images(w.Source).FirstOrDefault() ?? "";
            }
            return w;
        }

        //## List supported image types // Collect matching files in a folder
        static readonly string[] Ext = { ".jpg", ".jpeg", ".jfif", ".png", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".heic", ".avif" };
        public static bool IsImage(string f) { return Ext.Contains(Path.GetExtension(f).ToLowerInvariant()); }
        public static List<string> Images(string folder)
        {
            try { return Directory.GetFiles(folder).Where(IsImage).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList(); }
            catch { return new List<string>(); }
        }
        static int Clamp(int v, int a, int b) { return v < a ? a : v > b ? b : v; }
    }

    //## Load, place & draw images
    static class Pictures
    {
        //## Read the whole file so it never stays locked // Try the normal loader, then Windows codecs // Rotate photos using their orientation tag
        public static Image Load(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            Image img;
            try { img = Image.FromStream(new MemoryStream(bytes)); }  // the image keeps the stream alive
            catch (ArgumentException) { img = LoadWic(bytes); }
            const int orientation = 0x112;
            if (img.PropertyIdList.Contains(orientation))
            {
                RotateFlipType r;
                switch (img.GetPropertyItem(orientation).Value[0])
                {
                    case 2: r = RotateFlipType.RotateNoneFlipX; break;
                    case 3: r = RotateFlipType.Rotate180FlipNone; break;
                    case 4: r = RotateFlipType.RotateNoneFlipY; break;
                    case 5: r = RotateFlipType.Rotate90FlipX; break;
                    case 6: r = RotateFlipType.Rotate90FlipNone; break;
                    case 7: r = RotateFlipType.Rotate270FlipX; break;
                    case 8: r = RotateFlipType.Rotate270FlipNone; break;
                    default: r = RotateFlipType.RotateNoneFlipNone; break;
                }
                if (r != RotateFlipType.RotateNoneFlipNone) img.RotateFlip(r);
            }
            return img;
        }

        //## Load WebP, HEIC & AVIF using the codecs in Windows // Kept separate so the extra libraries only load when needed
        [MethodImpl(MethodImplOptions.NoInlining)]
        static Image LoadWic(byte[] bytes)
        {
            var dec = System.Windows.Media.Imaging.BitmapDecoder.Create(new MemoryStream(bytes),
                System.Windows.Media.Imaging.BitmapCreateOptions.IgnoreColorProfile, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
            var src = new System.Windows.Media.Imaging.FormatConvertedBitmap(dec.Frames[0], System.Windows.Media.PixelFormats.Pbgra32, null, 0);
            var bmp = new Bitmap(src.PixelWidth, src.PixelHeight, PixelFormat.Format32bppPArgb);
            var d = bmp.LockBits(new Rectangle(Point.Empty, bmp.Size), ImageLockMode.WriteOnly, bmp.PixelFormat);
            src.CopyPixels(System.Windows.Int32Rect.Empty, d.Scan0, d.Stride * d.Height, d.Stride);
            bmp.UnlockBits(d);
            return bmp;
        }

        //## Fill the background color // Draw the image using the chosen fit // 'real' is the full image size so previews can pass a small copy & still line up
        public static void Draw(Graphics g, Rectangle area, Image img, Size real, WallSpec w)
        {
            using (var b = new SolidBrush(w.Color)) g.FillRectangle(b, area);
            if (img == null) return;
            var state = g.Save();
            g.SetClip(area, CombineMode.Intersect);
            using (var attr = new ImageAttributes())
            {
                attr.SetWrapMode(WrapMode.TileFlipXY); // no pale edges when scaling
                if (w.Fit == Fit.Tile)
                {
                    for (int y = area.Y; y < area.Bottom; y += real.Height)
                        for (int x = area.X; x < area.Right; x += real.Width)
                            Blit(g, img, new Rectangle(x, y, real.Width, real.Height), attr);
                }
                else Blit(g, img, Place(area, real, w), attr);
            }
            g.Restore(state);
        }

        //## Work out the image rectangle // Fill = bigger scale, Fit = smaller scale, Center = no scale // Shift by the pan position
        public static Rectangle Place(Rectangle a, Size i, WallSpec w)
        {
            if (w.Fit == Fit.Stretch) return a;
            double sx = (double)a.Width / i.Width, sy = (double)a.Height / i.Height;
            double s = w.Fit == Fit.Fill ? Math.Max(sx, sy) : w.Fit == Fit.Fit ? Math.Min(sx, sy) : 1;
            int iw = (int)Math.Round(i.Width * s), ih = (int)Math.Round(i.Height * s);
            return new Rectangle(a.X + (int)((a.Width - iw) * (w.PanX / 100.0)), a.Y + (int)((a.Height - ih) * (w.PanY / 100.0)), iw, ih);
        }

        static void Blit(Graphics g, Image img, Rectangle r, ImageAttributes attr)
        {
            g.DrawImage(img, r, 0, 0, img.Width, img.Height, GraphicsUnit.Pixel, attr);
        }
    }

    //## Build one exact size image per monitor in the background // Hand them to Windows
    class WallpaperEngine
    {
        readonly Settings settings; readonly object gate = new object();
        List<Job> pending; bool running; int serial = Environment.TickCount & 0xFFFFFF;
        readonly Dictionary<string, DateTime> due = new Dictionary<string, DateTime>();
        readonly Random rnd = new Random();

        class Job { public string MonId; public int Number; public Rectangle Mon, Area; public WallSpec Spec; }

        //## Set up the engine // Get the mode & the sections it uses
        public WallpaperEngine(Settings s) { settings = s; }
        string Mode { get { return settings.Get("Wallpaper", "Mode", "Off"); } }
        IEnumerable<string> ActiveSections()
        {
            string m = Mode;
            return m == "Off" ? new string[0] : Mon.All().Select(x => WallSpec.SectionFor(m, x)).Distinct();
        }

        //## Create a job per monitor // Only redraw the given sections, or everything if null // Start the worker thread if it isn't running
        public void Apply(ICollection<string> only)
        {
            string mode = Mode; if (mode == "Off") return;
            var mons = Mon.All(); var all = Mon.Union(mons);
            var jobs = new List<Job>();
            foreach (var m in mons)
            {
                string sec = WallSpec.SectionFor(mode, m);
                if (only != null && !only.Contains(sec)) continue;
                var spec = WallSpec.Read(settings, sec);
                //## Skip monitors with nothing chosen // They keep what they show now
                if (spec.Source == "" && settings.Get(sec, "Color", "") == "") continue;
                jobs.Add(new Job { MonId = m.Id, Number = m.Number, Mon = m.Bounds, Area = mode == "Span" ? all : m.Bounds, Spec = spec });
            }
            if (jobs.Count == 0) return;
            lock (gate)
            {
                if (pending != null) jobs = pending.Where(p => jobs.All(j => j.MonId != p.MonId)).Concat(jobs).ToList();
                pending = jobs;
                if (running) return;
                running = true;
            }
            var t = new Thread(Work) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
            t.SetApartmentState(ApartmentState.STA); t.Start();
        }

        //## Check each slideshow // Move on the ones that are due
        public void Tick()
        {
            var turn = new List<string>();
            foreach (string sec in ActiveSections())
            {
                var w = WallSpec.Read(settings, sec);
                if (!w.IsFolder) { due.Remove(sec); continue; }
                DateTime d; var next = DateTime.UtcNow.AddMinutes(w.Minutes);
                if (!due.TryGetValue(sec, out d) || d > next) due[sec] = next;
                else if (d <= DateTime.UtcNow) turn.Add(sec);
            }
            Advance(turn);
        }

        //## Move every active slideshow on by one
        public void Next() { Advance(ActiveSections().ToList()); }

        //## Find the current image in its folder // Pick the next or a random one // Save the spot & redraw
        void Advance(List<string> sections)
        {
            var changed = new List<string>();
            foreach (string sec in sections)
            {
                var w = WallSpec.Read(settings, sec); if (!w.IsFolder) continue;
                due[sec] = DateTime.UtcNow.AddMinutes(w.Minutes);
                var files = WallSpec.Images(w.Source); if (files.Count < 2) continue;
                int i = files.FindIndex(f => string.Equals(f, w.File, StringComparison.OrdinalIgnoreCase));
                i = w.Shuffle ? (Math.Max(i, 0) + 1 + rnd.Next(files.Count - 1)) % files.Count : (i + 1) % files.Count;
                settings.Set("State", sec, files[i]); changed.Add(sec);
            }
            if (changed.Count == 0) return;
            settings.Save(); Apply(changed);
        }

        //## Keep taking jobs until none are left // Free the big images right after
        void Work()
        {
            while (true)
            {
                List<Job> jobs;
                lock (gate) { jobs = pending; pending = null; if (jobs == null) { running = false; break; } }
                try { Render(jobs); } catch (Exception e) { Log.Write("Wallpaper: " + e); }
            }
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); // large bitmaps: give the memory back now
        }

        //## Connect to the Windows wallpaper service
        public static IDesktopWallpaper Desktop() { return (IDesktopWallpaper)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("C2CF3110-460E-4FC1-B9D0-8A1C0C9CC4BD"))); }

        //## Group jobs by image so each file loads once // Skip broken images & log them // Set position to Fill
        void Render(List<Job> jobs)
        {
            string dir = Path.Combine(Settings.Folder, "wallpaper-cache");
            Directory.CreateDirectory(dir);
            var dw = Desktop();
            try
            {
                foreach (var group in jobs.GroupBy(j => j.Spec.File))
                {
                    Image img = null;
                    try
                    {
                        if (group.Key != "") img = Pictures.Load(group.Key);
                        foreach (var j in group) RenderOne(dw, dir, j, img);
                    }
                    catch (Exception e) { Log.Write("Wallpaper skipped (" + group.Key + "): " + e.Message); }
                    finally { if (img != null) img.Dispose(); }
                }
                if (dw.GetPosition() != 4) dw.SetPosition(4);
            }
            finally { Marshal.ReleaseComObject(dw); }
        }

        //## Draw one monitor's part // Save as PNG // Set it as wallpaper // Delete the old file
        void RenderOne(IDesktopWallpaper dw, string dir, Job j, Image img)
        {
            //## Use a new file name each time // Windows may ignore a repeated one
            string prefix = "monitor" + j.Number + "-", file = Path.Combine(dir, prefix + (++serial) + ".png");
            using (var bmp = new Bitmap(j.Mon.Width, j.Mon.Height, PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    var area = j.Area; area.Offset(-j.Mon.X, -j.Mon.Y);
                    Pictures.Draw(g, area, img, img == null ? Size.Empty : img.Size, j.Spec);
                }
                bmp.Save(file, ImageFormat.Png);
            }
            dw.SetWallpaper(j.MonId, file);
            foreach (string old in Directory.GetFiles(dir, prefix + "*.png"))
                if (old != file) try { File.Delete(old); } catch { }
        }
    }
}
