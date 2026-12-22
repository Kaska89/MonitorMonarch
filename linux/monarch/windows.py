##/##/## Monitor Monarch ##/##/## Linux: Window Tools ##/##/##
#////////////////////////////////////////////////////////////#
    ### Kaska Young
        ### 12/21/26
        ##//##//## Track open windows // Move, snap & span them // Dim unused monitors ##//##//##

import os

import cairo
import gi
gi.require_version("Gtk", "3.0")
from gi.repository import Gdk, GdkPixbuf, Gio, GLib, Gtk

from Xlib import X

from .core import Rect, log, monitor_of
from .x11 import ALL_DESKTOPS, GONE


################################ Installed Apps ################################

## Every app with a menu entry // Used by the start menu, pins & app icons
class Apps:
    def __init__(self):
        self.list, self.by_id, self.lookup = [], {}, {}
        self.reload()

    ## Read all apps // Index them by window class, ID & program name so windows can be matched to them
    def reload(self):
        self.list, self.by_id, self.lookup = [], {}, {}
        for a in Gio.AppInfo.get_all():
            ident = a.get_id()
            if not ident:
                continue
            self.by_id[ident] = a
            wm = a.get_startup_wm_class() if hasattr(a, "get_startup_wm_class") else None
            if wm:
                self.lookup.setdefault(wm.lower(), a)
            if a.should_show():
                self.list.append(a)
        for ident, a in self.by_id.items():
            base = ident[:-8] if ident.endswith(".desktop") else ident
            for k in (base, base.split(".")[-1]):
                self.lookup.setdefault(k.lower(), a)
        for a in self.list:
            exe = os.path.basename(a.get_executable() or "")
            if exe and exe not in ("sh", "bash", "env", "python3", "flatpak", "snap", "exo-open", "pkexec"):
                self.lookup.setdefault(exe.lower(), a)
        self.list.sort(key=lambda a: a.get_display_name().casefold())

    def match(self, classes):
        for c in classes:
            a = self.lookup.get(c.lower())
            if a is not None:
                return a
        return None


## Load a theme icon at the exact size // Fall back to a generic app icon
def load_icon(gicon, size, scale=1):
    theme = Gtk.IconTheme.get_default()
    names = [gicon] if gicon is not None else []
    for icon in names + [Gio.ThemedIcon.new("application-x-executable")]:
        try:
            info = theme.lookup_by_gicon_for_scale(icon, size, scale, Gtk.IconLookupFlags.FORCE_SIZE)
            if info is not None:
                return info.load_icon()
        except GLib.Error:
            pass
    return None


################################ Open Windows ################################

## One open window // Title, app, monitor & state
class Win:
    __slots__ = ("xid", "title", "classes", "app", "monitor", "desktop", "minimized", "urgent", "icons")

    def __init__(self, xid):
        self.xid, self.title, self.classes, self.app = xid, "", (), None
        self.monitor, self.desktop, self.minimized, self.urgent, self.icons = "", 0, False, False, {}

    ## Windows of the same app share this name
    @property
    def group(self):
        if self.app is not None:
            return self.app.get_id()
        return self.classes[-1].lower() if self.classes else "window-%d" % self.xid


## Keep a list of the windows a taskbar should show // React to X events // No polling
class Tracker:
    def __init__(self, xs, apps):
        self.xs, self.apps = xs, apps
        self.windows, self.known, self.active, self.docks = [], {}, 0, []
        self.dirty, self.waiting, self.listeners, self.own = set(), 0, [], set()
        self.current = 0
        xs.on(X.PropertyNotify, self.property_changed)
        xs.on(X.ConfigureNotify, self.moved)
        xs.evroot.change_attributes(event_mask=X.PropertyChangeMask)
        xs.ev.flush()
        self.refresh()

    def property_changed(self, e):
        if e.window.id == self.xs.root.id:
            name = {self.xs.atom(n) for n in ("_NET_CLIENT_LIST", "_NET_ACTIVE_WINDOW", "_NET_CURRENT_DESKTOP")}
            if e.atom in name:
                self.queue()
        elif e.window.id in self.known:
            self.dirty.add(e.window.id)
            self.queue()

    def moved(self, e):
        if e.window.id in self.known:
            self.dirty.add(e.window.id)
            self.queue()

    ## Wait a moment so many small changes become one refresh
    def queue(self):
        if not self.waiting:
            self.waiting = GLib.timeout_add(60, self.run)

    def run(self):
        self.waiting = 0
        self.refresh()
        return False

    ## Loop through all windows // Remove closed ones // Read new & changed ones // Tell everyone listening
    def refresh(self):
        xs = self.xs
        ids = xs.root_list("_NET_CLIENT_LIST")
        for xid in list(self.known):
            if xid not in ids:
                del self.known[xid]
        for xid in ids:
            if xid not in self.known:
                self.known[xid] = Win(xid)
                self.dirty.add(xid)
                w = xs.ev.create_resource_object("window", xid)
                w.change_attributes(event_mask=X.PropertyChangeMask | X.StructureNotifyMask)
        xs.ev.flush()
        mons = xs.monitors()
        for xid in list(self.dirty):
            if xid in self.known:
                try:
                    self.read(self.known[xid], mons)
                except GONE:
                    pass
        self.dirty.clear()
        self.current = xs.number(xs.root.id, "_NET_CURRENT_DESKTOP")
        self.active = xs.active()
        xs.follow_active(self.active)
        self.windows = [self.known[x] for x in ids if x in self.known and self.wanted(x)]
        self.docks = [x for x in ids if x not in self.own and xs.is_type(x, "_NET_WM_WINDOW_TYPE_DOCK")]
        for f in list(self.listeners):
            f()

    def read(self, w, mons):
        xs = self.xs
        w.title = xs.text(w.xid, "_NET_WM_NAME") or xs.text(w.xid, "WM_NAME")
        raw = xs.prop(w.xid, "WM_CLASS")
        parts = raw.decode("utf-8", "replace").split("\0") if isinstance(raw, bytes) else str(raw or "").split("\0")
        w.classes = tuple(p for p in (parts[1:2] + parts[:1]) if p)
        w.app = self.apps.match(w.classes)
        w.desktop = xs.number(w.xid, "_NET_WM_DESKTOP", ALL_DESKTOPS)
        state = xs.states(w.xid)
        w.minimized = xs.atom("_NET_WM_STATE_HIDDEN") in state
        hints = xs.prop(w.xid, "WM_HINTS")
        w.urgent = xs.atom("_NET_WM_STATE_DEMANDS_ATTENTION") in state or bool(hints is not None and len(hints) and int(hints[0]) & 256)
        w.icons = {}
        if not w.minimized or not w.monitor:
            w.monitor = monitor_of(mons, xs.visible_rect(w.xid)).id

    ## Filter windows // Skip panels, desktops, popups & anything that asks to stay off the taskbar
    def wanted(self, xid):
        xs = self.xs
        if xid in self.own or xs.has_state(xid, "_NET_WM_STATE_SKIP_TASKBAR"):
            return False
        kinds = xs.prop(xid, "_NET_WM_WINDOW_TYPE")
        if kinds is not None:
            skip = {xs.atom("_NET_WM_WINDOW_TYPE_" + n) for n in ("DOCK", "DESKTOP", "MENU", "TOOLBAR", "SPLASH", "UTILITY", "NOTIFICATION")}
            if any(k in skip for k in kinds):
                return False
        owner = xs.number(xid, "WM_TRANSIENT_FOR")
        return not (owner and owner != xs.root.id and owner in self.known)

    ## Windows on the workspace in use
    def here(self):
        return [w for w in self.windows if w.desktop in (ALL_DESKTOPS, self.current)]

    ## Use the crisp icon of its app // Otherwise the one the window carries // Cache it per size
    def icon(self, w, size, scale=1):
        key = (size, scale)
        if key not in w.icons:
            pix = None
            if w.app is None or w.app.get_icon() is None:
                pix = self.window_icon(w.xid, size * scale)
            w.icons[key] = pix or load_icon(w.app.get_icon() if w.app else None, size, scale)
        return w.icons[key]

    ## Read all icon sizes of a window // Pick the smallest that is big enough // Convert ARGB to RGBA
    def window_icon(self, xid, size):
        v = self.xs.prop(xid, "_NET_WM_ICON")
        if v is None or isinstance(v, (bytes, str)):
            return None
        best, i = None, 0
        while i + 2 < len(v):
            w, h = int(v[i]), int(v[i + 1])
            if w <= 0 or h <= 0 or w > 1024 or h > 1024 or i + 2 + w * h > len(v):
                break
            if best is None or (w >= size and (best[0] < size or w < best[0])) or (w < size and w > best[0]):
                best = (w, h, i + 2)
            i += 2 + w * h
        if best is None:
            return None
        w, h, at = best
        out = bytearray(w * h * 4)
        px = [int(p) & 0xFFFFFFFF for p in v[at:at + w * h]]
        out[0::4] = bytes(p >> 16 & 255 for p in px)
        out[1::4] = bytes(p >> 8 & 255 for p in px)
        out[2::4] = bytes(p & 255 for p in px)
        out[3::4] = bytes(p >> 24 for p in px)
        pix = GdkPixbuf.Pixbuf.new_from_bytes(GLib.Bytes.new(bytes(out)), GdkPixbuf.Colorspace.RGB, True, 8, w, h, w * 4)
        if w != size or h != size:
            k = min(size / w, size / h)
            pix = pix.scale_simple(max(1, round(w * k)), max(1, round(h * k)), GdkPixbuf.InterpType.BILINEAR)
        return pix


################################ Window Actions ################################

## Move, snap & center windows // Same behavior as the Windows version
class WinOps:
    def __init__(self, xs, tracker):
        self.xs, self.tracker = xs, tracker

    ## Get the window in use // Never move the desktop or a taskbar
    def target(self):
        xid = self.xs.active()
        if not xid or xid in self.tracker.own:
            return 0
        if self.xs.is_type(xid, "_NET_WM_WINDOW_TYPE_DOCK") or self.xs.is_type(xid, "_NET_WM_WINDOW_TYPE_DESKTOP"):
            return 0
        return xid

    ## Run an action // A window may close at any time so ignore that
    def safely(self, action, *args):
        try:
            action(*args)
        except GONE:
            pass

    def monitor(self, xid, mons):
        return monitor_of(mons, self.xs.visible_rect(xid))

    def resizable(self, xid):
        hints = self.xs.prop(xid, "WM_NORMAL_HINTS")
        if hints is None or len(hints) < 9:
            return True
        flags, low, high = int(hints[0]), (int(hints[5]), int(hints[6])), (int(hints[7]), int(hints[8]))
        return not (flags & 16 and flags & 32 and low == high)

    ## Keep the same relative spot & size on the new monitor // Maximize again if it was before
    def move_to(self, xid, to):
        self.safely(self._move_to, xid, to)

    def _move_to(self, xid, to):
        xs, mons = self.xs, self.xs.monitors()
        big = xs.is_maximized(xid)
        xs.unmaximize(xid)
        r = xs.visible_rect(xid)
        a, b = xs.work_area(monitor_of(mons, r)), xs.work_area(to)
        fx, fy = b.w / a.w, b.h / a.h
        w, h = (min(b.w, int(r.w * fx)), min(b.h, int(r.h * fy))) if self.resizable(xid) else (r.w, r.h)
        x = max(b.x, min(b.x + int((r.x - a.x) * fx), b.right - w))
        y = max(b.y, min(b.y + int((r.y - a.y) * fy), b.bottom - h))
        xs.move(xid, Rect(x, y, w, h))
        if big:
            xs.d.sync()
            GLib.timeout_add(120, lambda: xs.maximize(xid, True) and False)

    ## Move the active window to the next or previous monitor // Wrap around at the ends
    def step(self, by):
        self.safely(self._step, by)

    def _step(self, by):
        xid, mons = self.target(), self.xs.monitors()
        if xid and len(mons) > 1:
            i = next(i for i, m in enumerate(mons) if m.id == self.monitor(xid, mons).id)
            self._move_to(xid, mons[(i + by) % len(mons)])

    ## Snap the active window // Spots match the number pad // 5 = maximize on/off
    def snap(self, pad):
        self.safely(self._snap, pad)

    def _snap(self, pad):
        xid = self.target()
        if not xid:
            return
        if pad == 5:
            self.xs.maximize(xid, not self.xs.is_maximized(xid))
            return
        w = self.xs.work_area(self.monitor(xid, self.xs.monitors()))
        col, row = (pad - 1) % 3, 2 - (pad - 1) // 3
        x = w.x + w.w // 2 if col == 2 else w.x
        y = w.y + w.h // 2 if row == 2 else w.y
        self.xs.move(xid, Rect(x, y, w.w if col == 1 else w.w // 2, w.h if row == 1 else w.h // 2))

    ## Center the active window // Keep its size
    def center(self):
        self.safely(self._center)

    def _center(self):
        xid = self.target()
        if not xid or self.xs.is_maximized(xid):
            return
        w, r = self.xs.work_area(self.monitor(xid, self.xs.monitors())), self.xs.visible_rect(xid)
        self.xs.move(xid, Rect(w.x + (w.w - r.w) // 2, w.y + (w.h - r.h) // 2, r.w, r.h))

    ## Stretch the active window across all monitors // Use the height they all share
    def span_all(self):
        self.safely(self._span_all)

    def _span_all(self):
        xid = self.target()
        if not xid:
            return
        areas = [self.xs.work_area(m) for m in self.xs.monitors()]
        top, bottom = max(a.y for a in areas), min(a.bottom for a in areas)
        if bottom - top < 200:
            top, bottom = min(a.y for a in areas), max(a.bottom for a in areas)
        left, right = min(a.x for a in areas), max(a.right for a in areas)
        self.xs.move(xid, Rect(left, top, right - left, bottom - top))


################################ Dimming ################################

## Darken every monitor except the one in use // Needs a compositor for see through windows
class Dimmer:
    def __init__(self, xs, tracker, percent, scale):
        self.xs, self.tracker, self.shades = xs, tracker, []
        screen_visual = Gdk.Screen.get_default().get_rgba_visual()
        for m in xs.monitors():
            w = Gtk.Window(type=Gtk.WindowType.POPUP)
            w.set_title("Monitor Monarch dimmer")
            w.set_visual(screen_visual)
            w.set_app_paintable(True)
            w.set_accept_focus(False)
            w.connect("draw", self.draw, percent / 100)
            w.realize()
            w.get_window().input_shape_combine_region(cairo.Region(), 0, 0)  # clicks go to what is below
            w.move(m.bounds.x // scale, m.bounds.y // scale)
            w.resize(m.bounds.w // scale, m.bounds.h // scale)
            self.shades.append((m, w))
        tracker.listeners.append(self.update)
        self.update()

    @staticmethod
    def draw(widget, cr, dark):
        cr.set_operator(cairo.Operator.SOURCE)
        cr.set_source_rgba(0, 0, 0, dark)
        cr.paint()
        return True

    ## Show the cover everywhere except the active monitor
    def update(self):
        xid = self.xs.active()
        if not xid or xid in self.tracker.own:
            return
        try:
            cur = monitor_of([m for m, w in self.shades], self.xs.visible_rect(xid)).id
        except GONE:
            return
        for m, w in self.shades:
            w.set_visible(m.id != cur)

    def close(self):
        self.tracker.listeners.remove(self.update)
        for m, w in self.shades:
            w.destroy()
        self.shades = []


## Launch an app or a typed command // Show what went wrong in the log
def launch(app, files=None):
    try:
        app.launch(files or [], Gdk.Display.get_default().get_app_launch_context())
        return True
    except GLib.Error as e:
        log("Could not open %s: %s" % (app.get_display_name(), e.message))
        return False
