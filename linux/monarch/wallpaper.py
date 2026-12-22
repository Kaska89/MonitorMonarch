##/##/## Monitor Monarch ##/##/## Linux: Wallpaper Engine ##/##/##
#////////////////////////////////////////////////////////////////#
    ### Kaska Young
        ### 12/21/26
        ##//##//## Fit, stretch or span images // Run slideshows // Hand the results to the desktop ##//##//##

import json
import os
import random
import re
import threading
import time

from gi.repository import GdkPixbuf, Gio, GLib

from Xlib import X, Xatom, display, error

from . import core
from .core import Rect, clamp, log, union

FITS = ("Fill", "Fit", "Stretch", "Center", "Tile")
## Image types this system can open
EXT = tuple(sorted({"." + e.lower() for f in GdkPixbuf.Pixbuf.get_formats() for e in f.get_extensions()} - {".svg", ".svgz", ".svg.gz", ".ico", ".cur", ".icns", ".ani"}))


def is_image(path):
    return path.lower().endswith(EXT)


def images(folder):
    try:
        found = [os.path.join(folder, n) for n in os.listdir(folder) if is_image(n) and not n.startswith(".")]
        return sorted((f for f in found if os.path.isfile(f)), key=str.casefold)
    except OSError:
        return []


################################ Options ################################

## What to show in one area // One monitor, or the whole desktop when spanning
class WallSpec:
    ## Read all options for one area // Clamp numbers to safe ranges // Resolve a folder to its current image
    def __init__(self, s, sec):
        self.section = sec
        self.source = s.get(sec, "Source")
        self.fit = s.get(sec, "Fit", "Fill")
        if self.fit not in FITS:
            self.fit = "Fill"
        color = s.get(sec, "Color", "#000000")
        self.color = color if re.fullmatch("#[0-9A-Fa-f]{6}", color) else "#000000"
        self.pan_x, self.pan_y = clamp(s.int(sec, "PanX", 50), 0, 100), clamp(s.int(sec, "PanY", 50), 0, 100)
        self.minutes, self.shuffle = clamp(s.int(sec, "Minutes", 30), 1, 10080), s.bool(sec, "Shuffle", True)
        self.is_folder = bool(self.source) and os.path.isdir(self.source)
        self.unset = not self.source and not s.get(sec, "Color")
        self.file = self.source
        if self.is_folder:
            self.file = s.get("State", sec)
            if not os.path.isfile(self.file) or os.path.dirname(self.file) != self.source.rstrip("/"):
                self.file = (images(self.source) or [""])[0]

    @property
    def rgb(self):
        return tuple(int(self.color[i:i + 2], 16) for i in (1, 3, 5))


## Pick the settings section for a monitor based on the mode
def section_for(mode, mon):
    return "Wall:Span" if mode == "Span" else "Wall:Same" if mode == "Same" else "Wall:" + mon.id


################################ Drawing ################################

## Read the image // Rotate photos using their orientation tag
def load(path):
    return GdkPixbuf.Pixbuf.new_from_file(path).apply_embedded_orientation()


## Work out the image rectangle // Fill = bigger scale, Fit = smaller scale, Center = no scale // Shift by the pan position
def place(area, iw, ih, w):
    if w.fit == "Stretch":
        return area.copy()
    sx, sy = area.w / iw, area.h / ih
    k = max(sx, sy) if w.fit == "Fill" else min(sx, sy) if w.fit == "Fit" else 1
    nw, nh = max(1, round(iw * k)), max(1, round(ih * k))
    return Rect(area.x + int((area.w - nw) * w.pan_x / 100), area.y + int((area.h - nh) * w.pan_y / 100), nw, nh)


## Fill the background color // Draw the part of the image that lands on this monitor // Repeat it for tiles
def draw(dest, at, area, img, w):
    r, g, b = w.rgb
    dest.fill(r << 24 | g << 16 | b << 8 | 255)
    if img is None:
        return
    iw, ih = img.get_width(), img.get_height()
    if w.fit == "Tile":
        for y in range(area.y, area.bottom, ih):
            for x in range(area.x, area.right, iw):
                blit(dest, at, img, Rect(x, y, iw, ih), area)
    else:
        blit(dest, at, img, place(area, iw, ih, w), area)


def blit(dest, at, img, r, area):
    x0, y0 = max(r.x, at.x, area.x), max(r.y, at.y, area.y)
    x1, y1 = min(r.right, at.right, area.right), min(r.bottom, at.bottom, area.bottom)
    if x1 <= x0 or y1 <= y0:
        return
    sx, sy = r.w / img.get_width(), r.h / img.get_height()
    img.composite(dest, x0 - at.x, y0 - at.y, x1 - x0, y1 - y0, r.x - at.x, r.y - at.y, sx, sy, GdkPixbuf.InterpType.BILINEAR, 255)


################################ Desktops ################################

## What a monitor shows now // File, fit & if it covers all monitors together
class Shown:
    def __init__(self, file, fit="Fill", span=False, color="#000000"):
        self.file, self.fit, self.span, self.color = file, fit, span, color
        self.pan_x = self.pan_y = 50

    @property
    def rgb(self):
        return tuple(int(self.color[i:i + 2], 16) for i in (1, 3, 5))


def file_of(uri):
    return Gio.File.new_for_uri(uri).get_path() or "" if "://" in uri else uri


## XFCE // Has its own image per monitor & workspace // Uses the xfconf service
class Xfce:
    per_monitor = True

    def call(self, method, args, reply=None):
        bus = Gio.bus_get_sync(Gio.BusType.SESSION, None)
        return bus.call_sync("org.xfce.Xfconf", "/org/xfce/Xfconf", "org.xfce.Xfconf", method, args, reply, Gio.DBusCallFlags.NONE, 5000, None)

    def base(self, mon, workspace):
        return "/backdrop/screen0/monitor%s/workspace%d/" % (mon.id, workspace)

    def set(self, items, all_file, xs):
        count = max(1, xs.number(xs.root.id, "_NET_NUMBER_OF_DESKTOPS", 1))
        for mon, file in items:
            for i in range(count):
                for key, value in (("last-image", GLib.Variant("s", file)), ("image-style", GLib.Variant("i", 5)), ("cycle-enable", GLib.Variant("b", False))):
                    self.call("SetProperty", GLib.Variant("(ssv)", ("xfce4-desktop", self.base(mon, i) + key, value)))

    def current(self, mons, xs):
        now, out = xs.number(xs.root.id, "_NET_CURRENT_DESKTOP"), {}
        styles = {1: "Center", 2: "Tile", 3: "Stretch", 4: "Fit", 5: "Fill", 6: "Fill"}
        for m in mons:
            try:
                got = self.call("GetAllProperties", GLib.Variant("(ss)", ("xfce4-desktop", self.base(m, now)[:-1])), GLib.VariantType("(a{sv})")).unpack()[0]
            except GLib.Error:
                got = {}
            style = got.get(self.base(m, now) + "image-style", 5)
            file = got.get(self.base(m, now) + "last-image", "")
            out[m.id] = Shown(file if style else "", styles.get(style, "Fill"), style == 6)
        return out


## MATE, Cinnamon & GNOME // One image for the whole desktop // 'spanned' lays it across all monitors
class GSettings:
    per_monitor = False

    def __init__(self, schema, key, uri, dark=None):
        self.s, self.key, self.uri, self.dark = Gio.Settings.new(schema), key, uri, dark
        self.keys = self.s.list_keys()

    def set(self, items, all_file, xs):
        value = Gio.File.new_for_path(all_file).get_uri() if self.uri else all_file
        self.s.set_string("picture-options", "spanned")
        self.s.set_string(self.key, value)
        if self.dark in self.keys:
            self.s.set_string(self.dark, value)
        Gio.Settings.sync()

    def current(self, mons, xs):
        option = self.s.get_string("picture-options")
        fit = {"wallpaper": "Tile", "centered": "Center", "scaled": "Fit", "stretched": "Stretch"}.get(option, "Fill")
        color = self.s.get_string("primary-color") if "primary-color" in self.keys else ""
        color = color if re.fullmatch("#[0-9A-Fa-f]{6}", color) else "#000000"
        file = "" if option == "none" else file_of(self.s.get_string(self.key))
        return {m.id: Shown(file, fit, option == "spanned", color) for m in mons}


## KDE Plasma // Runs a small script inside the desktop // Matches each desktop to its monitor by position
class Plasma:
    per_monitor = True

    def set(self, items, all_file, xs):
        todo = [{"x": m.bounds.x, "y": m.bounds.y, "file": Gio.File.new_for_path(f).get_uri()} for m, f in items]
        script = """var todo = %s; var all = desktops();
for (var i = 0; i < all.length; i++) { var d = all[i]; if (d.screen < 0) continue; var g = screenGeometry(d.screen);
  for (var j = 0; j < todo.length; j++) if (todo[j].x == g.x && todo[j].y == g.y) {
    d.wallpaperPlugin = "org.kde.image"; d.currentConfigGroup = ["Wallpaper", "org.kde.image", "General"];
    d.writeConfig("FillMode", 2); d.writeConfig("Image", todo[j].file); } }""" % json.dumps(todo)
        bus = Gio.bus_get_sync(Gio.BusType.SESSION, None)
        bus.call_sync("org.kde.plasmashell", "/PlasmaShell", "org.kde.PlasmaShell", "evaluateScript", GLib.Variant("(s)", (script,)), None, Gio.DBusCallFlags.NONE, 10000, None)

    def current(self, mons, xs):
        return {}


## Plain window managers such as Openbox & i3 // Paint the root window directly // Other programs find it by its usual name
class RootWindow:
    per_monitor = False

    def __init__(self):
        self.file = ""

    def set(self, items, all_file, xs):
        pix = GdkPixbuf.Pixbuf.new_from_file(all_file)
        d = display.Display()
        try:
            d.set_error_handler(lambda err, req: None)
            scr = d.screen()
            if scr.root_depth not in (24, 32):
                raise RuntimeError("needs a 24 bit screen")
            w, h, n, stride, data = pix.get_width(), pix.get_height(), pix.get_n_channels(), pix.get_rowstride(), pix.get_pixels()
            pm = scr.root.create_pixmap(w, h, scr.root_depth)
            gc = pm.create_gc()
            rows = max(1, 200000 // (w * 4))  # an X request has a size limit so send a few rows at a time
            for y in range(0, h, rows):
                part = bytearray()
                for line in range(y, min(h, y + rows)):
                    src = data[line * stride:line * stride + w * n]
                    row = bytearray(w * 4)
                    row[0::4], row[1::4], row[2::4] = src[2::n], src[1::n], src[0::n]
                    part += row
                pm.put_image(gc, 0, y, w, min(rows, h - y), X.ZPixmap, scr.root_depth, 0, bytes(part))
            ## Free the old image if a wallpaper program left one // Keep ours after this connection closes
            names = [d.intern_atom(n) for n in ("_XROOTPMAP_ID", "ESETROOT_PMAP_ID")]
            old = [scr.root.get_full_property(a, Xatom.PIXMAP) for a in names]
            scr.root.change_attributes(background_pixmap=pm)
            scr.root.clear_area(0, 0, 0, 0)
            for a in names:
                scr.root.change_property(a, Xatom.PIXMAP, 32, [pm.id])
            if all(o is not None and len(o.value) for o in old) and old[0].value[0] == old[1].value[0]:
                d.create_resource_object("pixmap", old[0].value[0]).kill_client()
            d.set_close_down_mode(X.RetainPermanent)
            d.sync()
        finally:
            d.close()
        self.file = all_file

    def current(self, mons, xs):
        return {m.id: Shown(self.file, "Fill", True) for m in mons}


## Find out which desktop is running // Return None if its wallpaper can't be changed from outside
def find_desktop():
    names = os.environ.get("XDG_CURRENT_DESKTOP", "").lower().replace("x-", "").split(":")
    source = Gio.SettingsSchemaSource.get_default()

    def has(schema):
        return source is not None and source.lookup(schema, True) is not None
    if "xfce" in names:
        return Xfce()
    if "mate" in names and has("org.mate.background"):
        return GSettings("org.mate.background", "picture-filename", False)
    if "cinnamon" in names and has("org.cinnamon.desktop.background"):
        return GSettings("org.cinnamon.desktop.background", "picture-uri", True)
    if any(n in names for n in ("gnome", "unity", "budgie", "pantheon")) and has("org.gnome.desktop.background"):
        return GSettings("org.gnome.desktop.background", "picture-uri", True, "picture-uri-dark")
    if "kde" in names:
        return Plasma()
    if any(n in names for n in ("lxqt", "lxde", "deepin", "enlightenment")):
        return None
    return RootWindow()


################################ Engine ################################

## Build exact size images in the background // Hand them to the desktop
class Engine:
    def __init__(self, settings, xs):
        self.settings, self.xs, self.due = settings, xs, {}
        self.lock, self.pending, self.running = threading.Lock(), None, False
        self.serial = int(time.time()) & 0xFFFFFF
        try:
            self.desktop = find_desktop()
        except GLib.Error as e:
            log("Wallpaper: %s" % e.message)
            self.desktop = None

    @property
    def mode(self):
        m = self.settings.get("Wallpaper", "Mode", "Off")
        return m if m in ("PerMonitor", "Span", "Same") and self.desktop is not None else "Off"

    def sections(self):
        mode = self.mode
        return [] if mode == "Off" else sorted({section_for(mode, m) for m in self.xs.monitors()})

    def current(self, mons):
        if self.desktop is None:
            return {}
        try:
            return self.desktop.current(mons, self.xs)
        except (GLib.Error, error.XError) as e:
            log("Current wallpaper: %s" % e)
            return {}

    ## Collect the options of every monitor // Leave monitors alone that have nothing chosen // Start the worker if it isn't running
    def apply(self, only=None):
        mode = self.mode
        if mode == "Off":
            return
        mons = self.xs.monitors()
        jobs = [(m, WallSpec(self.settings, section_for(mode, m))) for m in mons]
        if all(w.unset for m, w in jobs):
            return
        changed = {m.id for m, w in jobs if not w.unset and (only is None or w.section in only)}
        if not changed:
            return
        shown = self.current(mons)
        with self.lock:
            if self.pending is not None:
                changed |= self.pending[3]
            self.pending = (mode, jobs, shown, changed)
            if self.running:
                return
            self.running = True
        threading.Thread(target=self.work, daemon=True).start()

    def work(self):
        while True:
            with self.lock:
                job, self.pending = self.pending, None
                if job is None:
                    self.running = False
                    return
            try:
                self.render(*job)
            except Exception as e:
                log("Wallpaper: %r" % e)

    ## Load each file once // Skip broken images & log them
    def render(self, mode, jobs, shown, changed):
        folder = os.path.join(core.FOLDER, "wallpaper-cache")
        os.makedirs(folder, exist_ok=True)
        whole = union([m.bounds for m, w in jobs])
        cache, parts = {}, []

        def get(path):
            if path and path not in cache:
                try:
                    cache[path] = load(path)
                except GLib.Error as e:
                    log("Wallpaper skipped (%s): %s" % (path, e.message))
                    cache[path] = None
            return cache.get(path)

        self.serial += 1
        for m, w in jobs:
            if self.desktop.per_monitor and m.id not in changed:
                continue
            dest = GdkPixbuf.Pixbuf.new(GdkPixbuf.Colorspace.RGB, False, 8, m.bounds.w, m.bounds.h)
            area = whole if mode == "Span" else m.bounds
            if w.unset:
                ## Desktops with a single image need every monitor drawn // Repeat what this one shows now
                now = shown.get(m.id) or Shown("")
                w, area = now, whole if now.span else m.bounds
            img = get(w.file)
            if w.file and img is None and self.desktop.per_monitor:
                continue
            draw(dest, m.bounds, area, img, w)
            parts.append((m, dest))
        if not parts:
            return
        if self.desktop.per_monitor:
            items = []
            for m, dest in parts:
                file = os.path.join(folder, "monitor-%s-%d.png" % (re.sub(r"[^\w-]", "_", m.id), self.serial))
                dest.savev(file, "png", ["compression"], ["2"])
                items.append((m, file))
            done, keep = (items, ""), [f for m, f in items]
        else:
            full = GdkPixbuf.Pixbuf.new(GdkPixbuf.Colorspace.RGB, False, 8, whole.w, whole.h)
            full.fill(255)
            for m, dest in parts:
                dest.copy_area(0, 0, m.bounds.w, m.bounds.h, full, m.bounds.x - whole.x, m.bounds.y - whole.y)
            file = os.path.join(folder, "desktop-%d.png" % self.serial)
            full.savev(file, "png", ["compression"], ["2"])
            done, keep = ([], file), [file]
        GLib.idle_add(self.finish, done, keep, folder)

    ## Set the new images from the main thread // Delete old files a bit later so the desktop can fade between them
    def finish(self, done, keep, folder):
        try:
            self.desktop.set(done[0], done[1], self.xs)
        except Exception as e:
            log("Could not set the wallpaper: %s" % e)
            return False

        def tidy():
            for new in keep:
                prefix = os.path.basename(new).rsplit("-", 1)[0] + "-"
                number = int(new.rsplit("-", 1)[1][:-4])
                for name in os.listdir(folder):
                    old = re.fullmatch(re.escape(prefix) + r"(\d+)\.png", name)
                    if old and int(old.group(1)) < number:
                        try:
                            os.remove(os.path.join(folder, name))
                        except OSError:
                            pass
            return False
        GLib.timeout_add_seconds(5, tidy)
        return False

    ################################ Slideshow ################################

    ## Check each slideshow // Move on the ones that are due
    def tick(self):
        turn, now = [], time.monotonic()
        for sec in self.sections():
            w = WallSpec(self.settings, sec)
            nxt = now + w.minutes * 60
            if not w.is_folder:
                self.due.pop(sec, None)
            elif sec not in self.due or self.due[sec] > nxt:
                self.due[sec] = nxt
            elif self.due[sec] <= now:
                turn.append(sec)
        if turn:
            self.advance(turn)
        return True

    def next(self):
        self.advance(self.sections())

    ## Find the current image in its folder // Pick the next or a random one // Save the spot & redraw
    def advance(self, sections):
        changed = []
        for sec in sections:
            w = WallSpec(self.settings, sec)
            if not w.is_folder:
                continue
            self.due[sec] = time.monotonic() + w.minutes * 60
            files = images(w.source)
            if len(files) < 2:
                continue
            i = files.index(w.file) if w.file in files else 0
            i = (i + 1 + (random.randrange(len(files) - 1) if w.shuffle else 0)) % len(files)
            self.settings.set("State", sec, files[i])
            changed.append(sec)
        if changed:
            self.settings.save()
            self.apply(changed)
