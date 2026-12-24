##/##/## Monitor Monarch ##/##/## Linux: X11 Access ##/##/##
#////////////////////////////////////////////////////////#
    ### Kaska Young
        ### 12/21/26
        ##//##//## Talk to the X server & window manager // Monitors, windows, hotkeys & clicks ##//##//##

import ctypes
import ctypes.util
import time

import gi
gi.require_version("Gdk", "3.0")
gi.require_version("GLib", "2.0")
from gi.repository import Gdk, GLib

from Xlib import X, Xatom, Xutil, display, error
from Xlib.ext import composite, damage, randr, xtest
from Xlib.protocol import event as xevent

from .core import Mon, Rect, log, number_monitors

ALL_DESKTOPS = 0xFFFFFFFF

## Errors that only mean a window closed while we were looking at it
GONE = (error.XError, error.ConnectionClosedError)


## Ignore X errors in GTK's connection // GTK would end the whole program when a copied window closes at the wrong moment
def ignore_gtk_errors():
    lib = ctypes.util.find_library("X11") or "libX11.so.6"
    kind = ctypes.CFUNCTYPE(ctypes.c_int, ctypes.c_void_p, ctypes.c_void_p)
    ignore_gtk_errors.keep = kind(lambda dpy, ev: 0)  # must stay alive or C calls freed memory
    ctypes.CDLL(lib).XSetErrorHandler(ignore_gtk_errors.keep)


class XServer:
    ## Use 2 connections // One only receives events so none get stuck behind a reply // One asks questions
    def __init__(self):
        self.d = display.Display()
        self.ev = display.Display()
        for d in (self.d, self.ev):
            d.set_error_handler(lambda err, req: None)
        self.root = self.d.screen().root
        self.evroot = self.ev.screen().root
        self.atoms = {}
        self.handlers = {}
        self.numlock = self.find_numlock()
        self.has_composite = self.d.has_extension("Composite")
        self.has_damage = self.ev.has_extension("DAMAGE")
        self.has_xtest = self.d.has_extension("XTEST")
        if self.has_damage:
            self.ev.damage_query_version()
        if self.has_composite:
            self.d.composite_query_version()
        self.hot, self.near, self.last_spot = {}, 0, None

    ## Feed X events into the GTK main loop
    def start(self):
        GLib.io_add_watch(self.ev.fileno(), GLib.PRIORITY_DEFAULT, GLib.IO_IN | GLib.IO_HUP, self.pump)
        GLib.idle_add(self.pump_once)

    def pump_once(self):
        self.pump()
        return False

    def pump(self, *unused):
        try:
            while self.ev.pending_events():
                e = self.ev.next_event()
                for f in list(self.handlers.get(e.type, ())):
                    try:
                        f(e)
                    except GONE:
                        pass
                    except Exception as err:
                        log("X event: %r" % err)
        except error.ConnectionClosedError:
            return False
        return True

    def on(self, kind, handler):
        self.handlers.setdefault(kind, []).append(handler)

    def atom(self, name):
        a = self.atoms.get(name)
        if a is None:
            a = self.atoms[name] = self.d.intern_atom(name)
        return a

    def window(self, xid):
        return self.d.create_resource_object("window", xid)

    ################################ Properties ################################

    ## Read a window property // Return None if it is missing or the window is gone
    def prop(self, xid, name, kind=X.AnyPropertyType):
        try:
            p = self.window(xid).get_full_property(self.atom(name), kind)
            return p.value if p is not None else None
        except GONE:
            return None

    def number(self, xid, name, default=0):
        v = self.prop(xid, name)
        return int(v[0]) if v is not None and len(v) and not isinstance(v, (bytes, str)) else default

    def text(self, xid, name):
        v = self.prop(xid, name)
        if v is None:
            return ""
        return v.decode("utf-8", "replace") if isinstance(v, bytes) else str(v)

    def root_list(self, name):
        v = self.prop(self.root.id, name)
        return [int(i) for i in v] if v is not None and not isinstance(v, (bytes, str)) else []

    def set_cardinals(self, xid, name, values):
        self.window(xid).change_property(self.atom(name), Xatom.CARDINAL, 32, [int(v) for v in values])
        self.d.flush()

    def states(self, xid):
        v = self.prop(xid, "_NET_WM_STATE", Xatom.ATOM)
        return set(v) if v is not None else set()

    def has_state(self, xid, *names):
        s = self.states(xid)
        return all(self.atom(n) in s for n in names)

    def is_type(self, xid, name):
        v = self.prop(xid, "_NET_WM_WINDOW_TYPE", Xatom.ATOM)
        return v is not None and self.atom(name) in v

    ################################ Monitors ################################

    ## Loop through connected monitors // Skip any without a size // Use the whole screen if RandR gives nothing
    def monitors(self):
        out = []
        try:
            for m in self.root.xrandr_get_monitors().monitors:
                if m.width_in_pixels > 0 and m.height_in_pixels > 0:
                    out.append(Mon(self.d.get_atom_name(m.name), Rect(m.x, m.y, m.width_in_pixels, m.height_in_pixels), bool(m.primary)))
        except (error.XError, AttributeError) as e:
            log("Monitors: %r" % e)
        if not out:
            g = self.root.get_geometry()
            out = [Mon("screen", Rect(0, 0, g.width, g.height), True)]
        ## Mirrored monitors sit on the same spot // Keep the first one
        seen, unique = set(), []
        for m in out:
            if m.bounds.tuple() not in seen:
                seen.add(m.bounds.tuple())
                unique.append(m)
        return number_monitors(unique)

    ## Work out the free space of a monitor // Subtract the room that taskbars & docks reserve
    def work_area(self, mon):
        g = self.root.get_geometry()
        b = mon.bounds
        left, top, right, bottom = b.x, b.y, b.right, b.bottom
        for xid in self.root_list("_NET_CLIENT_LIST"):
            s = self.prop(xid, "_NET_WM_STRUT_PARTIAL")
            if s is None or len(s) < 12:
                continue
            l, r, t, bo, ly0, ly1, ry0, ry1, tx0, tx1, bx0, bx1 = [int(v) for v in s[:12]]
            if l and ly0 < b.bottom and ly1 >= b.y and b.x < l < b.right:
                left = max(left, l)
            if r and ry0 < b.bottom and ry1 >= b.y and b.x < g.width - r < b.right:
                right = min(right, g.width - r)
            if t and tx0 < b.right and tx1 >= b.x and b.y < t < b.bottom:
                top = max(top, t)
            if bo and bx0 < b.right and bx1 >= b.x and b.y < g.height - bo < b.bottom:
                bottom = min(bottom, g.height - bo)
        ## Cinnamon & GNOME draw their own panels without a window // They list the free space per monitor instead
        areas = self.root_list("_GTK_WORKAREAS_D%d" % self.number(self.root.id, "_NET_CURRENT_DESKTOP"))
        for i in range(0, len(areas) - 3, 4):
            a = Rect(*areas[i:i + 4])
            if b.x <= a.x and b.y <= a.y and a.right <= b.right and a.bottom <= b.bottom and a.w > 0 and a.h > 0:
                left, top, right, bottom = max(left, a.x), max(top, a.y), min(right, a.right), min(bottom, a.bottom)
        if right - left < 100 or bottom - top < 100:
            return b.copy()
        return Rect(left, top, right - left, bottom - top)

    ################################ Windows ################################

    ## Position of a window's content on the desktop
    def geometry(self, xid):
        w = self.window(xid)
        g = w.get_geometry()
        p = self.root.translate_coords(w, 0, 0)
        return Rect(p.x, p.y, g.width, g.height)

    ## Title bar & borders added by the window manager // Left, right, top, bottom
    def frame(self, xid):
        v = self.prop(xid, "_NET_FRAME_EXTENTS")
        return tuple(int(i) for i in v[:4]) if v is not None and len(v) >= 4 else (0, 0, 0, 0)

    ## Invisible shadow that apps with their own title bar draw around themselves
    def shadow(self, xid):
        v = self.prop(xid, "_GTK_FRAME_EXTENTS")
        return tuple(int(i) for i in v[:4]) if v is not None and len(v) >= 4 else (0, 0, 0, 0)

    ## What the user sees as the window // Content plus frame minus shadow
    def visible_rect(self, xid):
        g, f, s = self.geometry(xid), self.frame(xid), self.shadow(xid)
        return Rect(g.x - f[0] + s[0], g.y - f[2] + s[2], g.w + f[0] + f[1] - s[0] - s[1], g.h + f[2] + f[3] - s[2] - s[3])

    ## Ask the window manager to do something // Same messages a normal taskbar sends
    def ask(self, xid, name, data):
        data = (list(data) + [0] * 5)[:5]
        e = xevent.ClientMessage(window=self.window(xid), client_type=self.atom(name), data=(32, [int(v) & 0xFFFFFFFF for v in data]))
        self.root.send_event(e, event_mask=X.SubstructureRedirectMask | X.SubstructureNotifyMask)
        self.d.flush()

    def activate(self, xid):
        self.ask(xid, "_NET_ACTIVE_WINDOW", [2, Gdk.CURRENT_TIME, 0])

    def minimize(self, xid):
        self.ask(xid, "WM_CHANGE_STATE", [Xutil.IconicState])

    def close(self, xid):
        self.ask(xid, "_NET_CLOSE_WINDOW", [Gdk.CURRENT_TIME, 2])

    def is_maximized(self, xid):
        return self.has_state(xid, "_NET_WM_STATE_MAXIMIZED_VERT", "_NET_WM_STATE_MAXIMIZED_HORZ")

    def maximize(self, xid, on):
        self.ask(xid, "_NET_WM_STATE", [1 if on else 0, self.atom("_NET_WM_STATE_MAXIMIZED_VERT"), self.atom("_NET_WM_STATE_MAXIMIZED_HORZ"), 2])

    ## Undo every kind of maximize // Wait a moment for the window manager since its new size is needed next
    def unmaximize(self, xid):
        names = {self.atom("_NET_WM_STATE_MAXIMIZED_VERT"), self.atom("_NET_WM_STATE_MAXIMIZED_HORZ")}
        if not names & self.states(xid):
            return
        self.maximize(xid, False)
        for i in range(30):
            time.sleep(0.01)
            if not names & self.states(xid):
                break
        time.sleep(0.03)

    ## Clear every kind of maximize & tiling first // Move the window so its visible edges match the rectangle
    def move(self, xid, r):
        self.unmaximize(xid)
        f, sh = self.frame(xid), self.shadow(xid)
        w = max(1, r.w - f[0] - f[1] + sh[0] + sh[1])
        h = max(1, r.h - f[2] - f[3] + sh[2] + sh[3])
        flags = X.NorthWestGravity | 1 << 8 | 1 << 9 | 1 << 10 | 1 << 11 | 2 << 12  # x, y, width & height are set // from a taskbar
        spot = self.last_spot = [flags, r.x - sh[0], r.y - sh[2], w, h]
        self.ask(xid, "_NET_MOVERESIZE_WINDOW", spot)

        ## XFCE can put a window on the wrong monitor when only its width changes // Look where it landed & ask once more unless it was moved again
        def check():
            try:
                g = self.visible_rect(xid)
                if self.last_spot is spot and (abs(g.x - r.x) > 8 or abs(g.y - r.y) > 8):
                    self.ask(xid, "_NET_MOVERESIZE_WINDOW", spot)
            except GONE:
                pass
            return False
        GLib.timeout_add(150, check)

    def active(self):
        v = self.root_list("_NET_ACTIVE_WINDOW")
        return v[0] if v else 0

    ################################ Hotkeys ################################

    MODS = {"Ctrl": X.ControlMask, "Alt": X.Mod1Mask, "Shift": X.ShiftMask, "Super": X.Mod4Mask}

    ## Find which modifier bit NumLock uses
    def find_numlock(self):
        code = self.d.keysym_to_keycode(Gdk.keyval_from_name("Num_Lock"))
        if code:
            for i, keys in enumerate(self.d.get_modifier_mapping()):
                if code in keys:
                    return 1 << i
        return X.Mod2Mask

    ## Split text like Super+Alt+Right // Convert to modifier & key code // Return None if it isn't valid
    def parse_key(self, text):
        mods, code = 0, 0
        for part in text.split("+") if text else ():
            if part in self.MODS:
                mods |= self.MODS[part]
            else:
                sym = Gdk.keyval_from_name(part)
                code = 0 if sym in (0, Gdk.KEY_VoidSymbol) else self.d.keysym_to_keycode(sym)
                if not code:
                    return None
        return (code, mods) if code else None

    ## Reserve a hotkey // Repeat for CapsLock & NumLock since X11 counts them as different keys // False if another program has it
    def grab(self, text, run):
        key = self.parse_key(text)
        if key is None or key in self.hot:
            return False
        code, mods = key
        failed = error.CatchError(error.BadAccess)
        for extra in {0, X.LockMask, self.numlock, X.LockMask | self.numlock}:
            self.evroot.grab_key(code, mods | extra, True, X.GrabModeAsync, X.GrabModeAsync, onerror=failed)
        self.ev.sync()
        if failed.get_error():
            self.ungrab(key)
            return False
        self.hot[key] = run
        return True

    def ungrab(self, key):
        for extra in {0, X.LockMask, self.numlock, X.LockMask | self.numlock}:
            self.evroot.ungrab_key(key[0], key[1] | extra)
        self.ev.sync()

    ## Cinnamon & GNOME watch the Super key and hand the next key straight to the active window // That skips hotkeys
    ## reserved on the desktop so reserve them on the active window too
    def follow_active(self, xid):
        if self.near == xid:
            return
        if self.near:
            self.each_near(lambda w, code, mods: w.ungrab_key(code, mods))
        self.near = xid if xid and self.hot and self.watches_super() else 0
        if self.near:
            self.each_near(lambda w, code, mods: w.grab_key(code, mods, True, X.GrabModeAsync, X.GrabModeAsync))

    def each_near(self, run):
        w = self.ev.create_resource_object("window", self.near)
        for code, mods in self.hot:
            if mods & X.Mod4Mask:
                for extra in {0, X.LockMask, self.numlock, X.LockMask | self.numlock}:
                    run(w, code, mods | extra)
        self.ev.flush()

    ## Ask for the name of the window manager
    def watches_super(self):
        name = self.text(self.number(self.root.id, "_NET_SUPPORTING_WM_CHECK"), "_NET_WM_NAME").lower()
        return any(n in name for n in ("muffin", "mutter", "cinnamon", "gnome"))

    def ungrab_all(self):
        self.follow_active(0)
        for key in list(self.hot):
            self.ungrab(key)
        self.hot.clear()
        GLib.idle_add(self.pump_once)

    def key_event(self, e):
        mods = e.state & (X.ControlMask | X.Mod1Mask | X.ShiftMask | X.Mod4Mask)
        run = self.hot.get((e.detail, mods))
        if run:
            run()

    ################################ Copying & Clicking the Main Taskbar ################################

    ## Keep a full copy of the window in memory // Lets us draw it even without a compositor or while covered
    def redirect(self, xid):
        if self.has_composite:
            self.window(xid).composite_redirect_window(composite.RedirectAutomatic)
            self.d.flush()

    def unredirect(self, xid):
        if self.has_composite:
            self.window(xid).composite_unredirect_window(composite.RedirectAutomatic)
            self.d.flush()

    ## Get told when a window redraws itself
    def watch_damage(self, xid):
        if not self.has_damage:
            return None
        w = self.ev.create_resource_object("window", xid)
        ident = w.damage_create(damage.DamageReportNonEmpty)
        self.ev.flush()
        return ident

    def clear_damage(self, ident):
        self.ev.damage_subtract(ident)
        self.ev.flush()

    def drop_damage(self, ident):
        self.ev.damage_destroy(ident)
        self.ev.flush()

    ## Go up to the window directly below the desktop
    def top_level(self, xid):
        w = self.window(xid)
        while True:
            t = w.query_tree()
            if t.parent == 0 or t.parent.id == self.root.id:
                return w.id
            w = t.parent

    ## Move the mouse onto the real taskbar // Make sure nothing covers that spot // Click & move the mouse back
    def click_through(self, xid, x, y, button):
        if not self.has_xtest:
            return False
        try:
            top = self.top_level(xid)
            was = self.root.query_pointer()
            self.root.warp_pointer(x, y)
            self.d.sync()
            under = self.root.query_pointer().child
            if under == 0 or under.id != top:
                self.root.warp_pointer(was.root_x, was.root_y)
                self.d.flush()
                return False
            xtest.fake_input(self.d, X.ButtonPress, button)
            xtest.fake_input(self.d, X.ButtonRelease, button)
            self.d.sync()
        except GONE:
            return False

        def back():
            try:
                self.root.warp_pointer(was.root_x, was.root_y)
                self.d.flush()
            except GONE:
                pass
            return False
        GLib.timeout_add(60, back)
        return True

    ## Get told when monitors change
    def watch_monitors(self):
        self.evroot.xrandr_select_input(randr.RRScreenChangeNotifyMask | randr.RRCrtcChangeNotifyMask | randr.RROutputChangeNotifyMask)
        self.ev.flush()
