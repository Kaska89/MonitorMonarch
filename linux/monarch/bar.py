##/##/## Monitor Monarch ##/##/## Linux: Extra Taskbars ##/##/##
#//////////////////////////////////////////////////////////////#
    ### Kaska Young
        ### 12/21/26
        ##//##//## Copy the main panel to other monitors // Or show our own taskbar // Handle clicks, previews & menus ##//##//##

import os
import re
import time

import cairo
from gi.repository import Gdk, Gio, GLib, Gtk

from .core import Rect, log, main_monitor, monitor_of
from .popups import CalendarPopup, Preview, Theme, draw_icon, draw_text, foreign, text_width
from .windows import launch, load_icon
from .x11 import GONE


################################ Main Panel ################################

## One panel of the desktop // Where it sits & which monitor it belongs to
class Panel:
    def __init__(self, xid, rect, mon, strut):
        self.xid, self.rect, self.mon, self.strut = xid, rect, mon, strut
        self.top = rect.center[1] < mon.bounds.center[1]

    def key(self):
        b = self.mon.bounds
        return self.xid, self.rect.x - b.x, self.rect.y - b.y, self.rect.w, self.rect.h, self.strut


## Find the panels of the desktop // Only horizontal ones at the top or bottom edge can be copied
def find_panels(xs, tracker, mons):
    out = []
    for xid in tracker.docks:
        try:
            r = xs.geometry(xid)
            mapped = xs.window(xid).get_attributes().map_state == 2
        except GONE:
            continue
        ## Skip hidden panels, small helper windows & vertical ones
        if not mapped or r.w < 100 or not 14 <= r.h <= 200 or r.h >= r.w:
            continue
        mon = monitor_of(mons, r)
        if mon.bounds.overlap(r) < r.w * r.h * 0.9:
            continue
        if min(r.y - mon.bounds.y, mon.bounds.bottom - r.bottom) > 60:
            continue
        s = xs.prop(xid, "_NET_WM_STRUT_PARTIAL")
        out.append(Panel(xid, r, mon, s is not None and any(int(v) for v in s[:4])))
    return out


## Ask Cinnamon which monitors have its panels // Each entry is id:monitor:side // Its monitors have the order of the work areas
def cinnamon_panels(xs, mons):
    source = Gio.SettingsSchemaSource.get_default()
    if source is None or source.lookup("org.cinnamon", True) is None:
        return set()
    areas = xs.root_list("_GTK_WORKAREAS_D0")
    ids = set()
    for entry in Gio.Settings.new("org.cinnamon").get_strv("panels-enabled"):
        part = entry.split(":")
        i = int(part[1]) * 4 if len(part) == 3 and part[1].isdigit() else -1
        if 0 <= i and i + 4 <= len(areas):
            ids.add(monitor_of(mons, Rect(*(int(v) for v in areas[i:i + 4]))).id)
    return ids


## Monitors that already have a panel of their own // Cinnamon & GNOME draw theirs without a window so expect one on the main monitor
def monitors_with_panels(xs, tracker, mons, panels):
    ids = {p.mon.id for p in panels}
    for xid in tracker.docks:
        try:
            r = xs.geometry(xid)
        except GONE:
            continue
        m = monitor_of(mons, r)
        if m.bounds.overlap(r) > 0 and max(r.w, r.h) >= 300 and min(r.w, r.h) >= 14:
            ids.add(m.id)
    desk = os.environ.get("XDG_CURRENT_DESKTOP", "").lower()
    if "cinnamon" in desk:
        ids |= cinnamon_panels(xs, mons)
    if not ids and any(n in desk for n in ("cinnamon", "gnome", "xfce", "mate", "kde", "unity", "budgie", "pantheon", "deepin")):
        ids.add(main_monitor(mons).id)
    return ids


## Find the longest stretch of identical columns // That is empty space which can be cut or widened
def flat_run(pix):
    w, h, n, stride, data = pix.get_width(), pix.get_height(), pix.get_n_channels(), pix.get_rowstride(), pix.get_pixels()
    different = 0
    for y in range(h):
        row = int.from_bytes(data[y * stride:y * stride + w * n], "big")
        different |= (row ^ (row >> 8 * n)) & ((1 << 8 * n * (w - 1)) - 1)
    cols = different.to_bytes(w * n, "big")[n:]  # entry i compares column i with column i + 1
    flags = 0
    for c in range(n):
        flags |= int.from_bytes(cols[c::n], "big")
    best = max(re.finditer(b"\0+", flags.to_bytes(w - 1, "big")), key=lambda m: m.end() - m.start(), default=None)
    return (best.start(), best.end() + 1) if best else (0, 0)


## Work out how the panel fits a monitor with another width // Returns pieces of (source x, source width, target x, target width) & the height scale
def fit_pieces(src, dst, run):
    a, b = run
    if src == dst:
        return [(0, src, 0, dst)], 1.0
    if src > dst and b - a >= src - dst + 8:
        cut = a + (b - a - (src - dst)) // 2
        return [p for p in ((0, cut, 0, cut), (cut + src - dst, dst - cut, cut, dst - cut)) if p[1] > 0], 1.0
    if src < dst and b - a >= 8:
        mid = (a + b) // 2
        return [(0, mid, 0, mid), (mid, 1, mid, dst - src + 1), (mid + 1, src - mid - 1, mid + 1 + dst - src, src - mid - 1)], 1.0
    if src > dst:
        return [(0, src, 0, dst)], dst / src
    return [(0, src, (dst - src) // 2, src)], 1.0


################################ Shared Window ################################

class BarWindow(Gtk.Window):
    def __init__(self, app, mon, title):
        super().__init__(type=Gtk.WindowType.TOPLEVEL)
        self.app, self.mon, self.u = app, mon, app.scale
        self.set_title(title)
        self.set_type_hint(Gdk.WindowTypeHint.DOCK)
        self.set_decorated(False)
        self.set_resizable(True)
        self.set_accept_focus(False)
        self.set_skip_taskbar_hint(True)
        self.set_skip_pager_hint(True)
        self.set_app_paintable(True)
        self.stick()
        visual = self.get_screen().get_rgba_visual()
        if visual is not None and self.get_screen().is_composited():
            self.set_visual(visual)
        self.xid = 0

    ## Place the bar // Reserve its space first so maximized windows stop there // Remember it as our own window
    def put(self, rect, strut):
        self.rect = rect
        u = self.u
        self.set_size_request(max(1, rect.w // u), max(1, rect.h // u))
        self.resize(max(1, rect.w // u), max(1, rect.h // u))
        self.move(rect.x // u, rect.y // u)
        if not self.xid:
            self.realize()
            self.xid = self.get_window().get_xid()
            self.app.tracker.own.add(self.xid)
            Gdk.Display.get_default().sync()
        self.reserve(strut)
        self.show()
        self.move(rect.x // u, rect.y // u)

    def reserve(self, on):
        xs, r, b = self.app.xs, self.rect, self.mon.bounds
        g = xs.root.get_geometry()
        v = [0] * 12
        others = [m.bounds for m in xs.monitors() if m.id != self.mon.id and m.bounds.x < b.right and m.bounds.right > b.x]
        if on and r.center[1] < b.center[1]:
            ## X11 counts from the edge of the whole desktop // Skip it if another monitor is in between
            if not any(o.y < b.y for o in others):
                v[2], v[8], v[9] = r.bottom, b.x, b.right - 1
        elif on and not any(o.bottom > b.bottom for o in others):
            v[3], v[10], v[11] = g.height - r.y, b.x, b.right - 1
        xs.set_cardinals(self.xid, "_NET_WM_STRUT_PARTIAL", v)
        xs.set_cardinals(self.xid, "_NET_WM_STRUT", v[:4])

    def close_bar(self):
        self.app.tracker.own.discard(self.xid)
        self.destroy()


################################ Exact Copy ################################

## Live copy of one panel // Redraws only when the real one does // Clicks are passed on to the real one
class CopyBar(BarWindow):
    def __init__(self, app, mon, panel):
        super().__init__(app, mon, "Monitor Monarch taskbar")
        self.panel, self.pieces, self.k = panel, [], 1.0
        self.live, self.queued, self.measured, self.closed = foreign(panel.xid), 0, 0.0, False
        self.add_events(Gdk.EventMask.BUTTON_PRESS_MASK | Gdk.EventMask.BUTTON_RELEASE_MASK | Gdk.EventMask.SCROLL_MASK)
        self.connect("draw", self.on_draw)
        self.connect("button-release-event", self.on_click)
        self.connect("scroll-event", self.on_scroll)
        app.xs.redirect(panel.xid)
        self.damage = app.xs.watch_damage(panel.xid)
        self.slow = 0 if self.damage else GLib.timeout_add(1000, self.redraw)
        self.measure()

    ## Fit the panel to this monitor // Full width panels lose or gain empty space // Shorter ones keep their size & place
    def measure(self):
        self.measured = time.monotonic()
        p, a, b = self.panel.rect, self.panel.mon.bounds, self.mon.bounds
        full = p.w >= a.w * 0.98
        width = b.w if full else min(p.w, b.w)
        run = (0, 0)
        if full and p.w != width:
            pix = self.picture()
            if pix is not None:
                run = flat_run(pix)
        pieces, k = fit_pieces(p.w, width, run)
        if full:
            x = b.x
        else:
            free = a.w - p.w
            x = b.x + round((b.w - width) * ((p.x - a.x) / free if free > 0 else 0))
        height = max(1, round(p.h * k))
        gap = p.y - a.y if self.panel.top else a.bottom - p.bottom
        y = b.y + gap if self.panel.top else b.bottom - gap - height
        rect = Rect(x, y, width, height)
        self.pieces, self.k = pieces, k
        if not self.xid or rect != self.rect:
            self.put(rect, self.panel.strut)

    def picture(self):
        if self.live is None:
            return None
        Gdk.error_trap_push()
        try:
            return Gdk.pixbuf_get_from_window(self.live, 0, 0, self.live.get_width(), self.live.get_height())
        except (GLib.Error, TypeError):
            return None
        finally:
            Gdk.error_trap_pop_ignored()

    ## The real panel changed // Redraw at most 15 times a second
    def damaged(self):
        if not self.queued and not self.closed:
            self.queued = GLib.timeout_add(66, self.redraw_once)

    def redraw_once(self):
        self.queued = 0
        if not self.closed:
            self.app.xs.clear_damage(self.damage)
            self.redraw()
        return False

    def redraw(self):
        if self.panel.rect.w != self.mon.bounds.w and time.monotonic() - self.measured > 0.5:
            self.measure()
        self.queue_draw()
        return True

    def on_draw(self, widget, cr):
        cr.set_operator(cairo.Operator.SOURCE)
        if self.get_visual().get_depth() == 32:
            cr.set_source_rgba(0, 0, 0, 0)
        else:
            Theme.use(cr, Theme.back)
        cr.paint()
        if self.live is None:
            return True
        u, h = self.u, self.panel.rect.h
        cr.set_operator(cairo.Operator.OVER)
        for sx, sw, dx, dw in self.pieces:
            cr.save()
            cr.rectangle(dx / u, 0, dw / u, h * self.k / u)
            cr.clip()
            if sw == 1:
                ## Stretch one empty column over the extra space
                cr.translate(dx / u, 0)
                cr.scale(dw, 1)
                cr.translate(-sx / u, 0)
                self.paint_source(cr, cairo.Filter.NEAREST)
            else:
                cr.translate(dx / u, 0)
                cr.scale(dw / sw, self.k)
                cr.translate(-sx / u, 0)
                self.paint_source(cr, cairo.Filter.NEAREST if dw == sw and self.k == 1 else cairo.Filter.GOOD)
            cr.restore()
        return True

    def paint_source(self, cr, quality):
        Gdk.error_trap_push()
        try:
            Gdk.cairo_set_source_window(cr, self.live, 0, 0)
            cr.get_source().set_filter(quality)
            cr.paint()
            cr.get_target().flush()
        finally:
            Gdk.error_trap_pop_ignored()

    ## Find the spot on the real panel that matches a spot on the copy
    def source_point(self, x, y):
        x, y = x * self.u, y * self.u
        for sx, sw, dx, dw in self.pieces:
            if dx <= x < dx + dw:
                px = sx if sw == 1 else sx + (x - dx) * sw / dw
                r = self.panel.rect
                return r.x + int(px), r.y + min(r.h - 1, int(y / self.k))
        return None

    ## Pass a click on once the button is up // Our menu opens with Ctrl + right click
    def on_click(self, widget, e):
        if e.button == 3 and e.state & Gdk.ModifierType.CONTROL_MASK:
            menu_at(self.app, self, e, None)
        elif e.button in (1, 2, 3):
            self.forward(e.x, e.y, e.button)
        return True

    def on_scroll(self, widget, e):
        button = {Gdk.ScrollDirection.UP: 4, Gdk.ScrollDirection.DOWN: 5}.get(e.direction)
        if button:
            self.forward(e.x, e.y, button)
        return True

    def forward(self, x, y, button):
        at = self.source_point(x, y)
        if at is not None:
            GLib.timeout_add(20, lambda: self.app.xs.click_through(self.panel.xid, at[0], at[1], button) and False)

    def close_bar(self):
        self.closed = True
        for t in (self.queued, self.slow):
            if t:
                GLib.source_remove(t)
        if self.damage:
            self.app.xs.drop_damage(self.damage)
        self.app.xs.unredirect(self.panel.xid)
        super().close_bar()


################################ Custom Style ################################

## One spot on the taskbar // Kind, position & what it stands for
class Item:
    __slots__ = ("kind", "x", "w", "name", "wins", "app", "titled")

    def __init__(self, kind, x, w, name="", wins=(), app=None, titled=False):
        self.kind, self.x, self.w, self.name, self.wins, self.app, self.titled = kind, x, w, name, list(wins), app, titled


class CustomBar(BarWindow):
    def __init__(self, app, mon):
        super().__init__(app, mon, "Monitor Monarch taskbar")
        s = app.settings
        self.top = s.get("Taskbar", "Edge", "Bottom") == "Top"
        self.small, self.labels = s.bool("Taskbar", "Small", False), s.bool("Taskbar", "Labels", False)
        self.all, self.clock = s.get("Taskbar", "AllWindows", "1") == "1", s.bool("Taskbar", "Clock", True)
        self.show_pins = s.bool("Taskbar", "Pins", True)
        self.h = 28 if self.small else 40
        self.icon_size = 16 if self.small else 24
        self.items, self.hot, self.waiting, self.cal = [], None, 0, None
        self.preview = Preview(app)
        self.area = Gtk.DrawingArea()
        self.area.set_has_tooltip(True)
        self.area.connect("query-tooltip", self.on_tooltip)
        self.area.connect("draw", self.on_draw)
        self.add(self.area)
        self.area.show()
        self.add_events(Gdk.EventMask.BUTTON_PRESS_MASK | Gdk.EventMask.BUTTON_RELEASE_MASK | Gdk.EventMask.POINTER_MOTION_MASK | Gdk.EventMask.ENTER_NOTIFY_MASK | Gdk.EventMask.LEAVE_NOTIFY_MASK)
        self.connect("motion-notify-event", self.on_move)
        self.connect("enter-notify-event", self.on_move)
        self.connect("leave-notify-event", self.on_leave)
        self.connect("button-press-event", self.on_press)
        self.connect("button-release-event", self.on_click)
        b, h = mon.bounds, self.h * self.u
        self.put(Rect(b.x, b.y if self.top else b.bottom - h, b.w, h), True)
        app.tracker.listeners.append(self.update)
        self.minute = GLib.timeout_add_seconds(1, self.tick)
        self.shown = self.time_text()
        self.update()

    def time_text(self):
        now = GLib.DateTime.new_now_local()
        t = re.sub(r"(\d+:\d+):\d+", r"\1", now.format("%X"))
        return t if self.small else t + "\n" + now.format("%x")

    def tick(self):
        t = self.time_text()
        if t != self.shown:
            self.shown = t
            self.update()
        return True

    ## Titles on = one button per window // Titles off = one button per app // Pinned apps come first
    def entries(self):
        wins = [w for w in self.app.tracker.here() if self.all or w.monitor == self.mon.id]
        groups = {}
        for ident in (self.app.pins() if self.show_pins else []):
            a = self.app.apps.by_id.get(ident)
            if a is not None:
                groups[ident] = (a.get_display_name(), a, [])
        for w in wins:
            groups.setdefault(w.group, (w.title, w.app, []))[2].append(w)
        out = []
        for name, a, ws in groups.values():
            if self.labels and ws:
                out += [Item("app", 0, 0, w.title, [w], w.app, True) for w in ws]
            else:
                out.append(Item("app", 0, 0, a.get_display_name() if a else name, ws, a))
        return out

    ## Place everything from left to right // Clock & show desktop go on the right
    def update(self):
        width = self.mon.bounds.w // self.u
        square = 36 if self.small else 48
        items, x, right = [Item("start", 0, square, "Start")], square, width - 6
        tail = [Item("desktop", right, 6, "Show desktop")]
        if self.clock:
            w = max(text_width(self, t, 0.92) for t in self.shown.split("\n")) + 16
            right -= w
            tail.append(Item("clock", right, w, GLib.DateTime.new_now_local().format("%A, %x")))
        entries = self.entries()
        titled = sum(e.titled for e in entries)
        room = right - 8 - x - (len(entries) - titled) * square
        wide = max(square, min(160, room // titled)) if titled else 0
        for e in entries:
            e.x, e.w = x, wide if e.titled else square
            if x + e.w > right:
                break
            items.append(e)
            x += e.w
        self.items = items + tail
        if self.hot is not None:
            self.hot = next((i for i in self.items if i.kind == self.hot.kind and i.x == self.hot.x), None)
        self.area.queue_draw()

    ################################ Drawing ################################

    def on_draw(self, widget, cr):
        Theme.use(cr, Theme.back)
        cr.paint()
        for i in self.items:
            active = any(w.xid == self.app.tracker.active for w in i.wins)
            if any(w.urgent for w in i.wins):
                cr.set_source_rgb(0.80, 0.44, 0.08)
                cr.rectangle(i.x, 0, i.w, self.h)
                cr.fill()
            elif active or i is self.hot:
                Theme.use(cr, Theme.fore, 0.18 if active else 0.10)
                cr.rectangle(i.x, 0, i.w, self.h)
                cr.fill()
            if i.kind == "start":
                self.draw_start(cr, i)
            elif i.kind == "clock":
                draw_text(self, cr, self.shown, i.x, 0, i.w, self.h, Theme.fore, True, 0.92, 2)
            elif i.kind == "desktop":
                Theme.use(cr, Theme.fore, 0.4)
                cr.rectangle(i.x, 0, 1, self.h)
                cr.fill()
            else:
                self.draw_app(cr, i, active)
        return True

    ## Draw a simple 3 by 3 grid for the start button
    def draw_start(self, cr, i):
        d = 3 if self.small else 4
        x0, y0 = i.x + (i.w - 5 * d) / 2, (self.h - 5 * d) / 2
        Theme.use(cr, Theme.accent if i is self.hot else Theme.fore)
        for n in range(9):
            cr.rectangle(x0 + n % 3 * 2 * d, y0 + n // 3 * 2 * d, d, d)
        cr.fill()

    ## Draw one app button // Icon, title if turned on & a line under running apps
    def draw_app(self, cr, i, active):
        k, text = self.get_scale_factor(), i.titled and i.w >= 72
        pix = self.app.tracker.icon(i.wins[0], self.icon_size, k) if i.wins else load_icon(i.app.get_icon(), self.icon_size, k)
        draw_icon(self, cr, pix, i.x + 8 if text else i.x, 0, self.icon_size if text else i.w, self.h)
        if text:
            draw_text(self, cr, i.name, i.x + self.icon_size + 14, 0, i.w - self.icon_size - 18, self.h, Theme.fore)
        if i.wins:
            inset = 0 if active else 4
            Theme.use(cr, Theme.accent)
            cr.rectangle(i.x + inset, 0 if self.top else self.h - 2, i.w - 2 * inset, 2)
            cr.fill()

    ################################ Mouse ################################

    def at(self, x):
        return next((i for i in self.items if i.x <= x < i.x + i.w), None)

    ## Position of a button on the desktop in GTK units
    def spot(self, i):
        return Rect(self.rect.x // self.u + i.x, self.rect.y // self.u, i.w, self.h)

    def mon_rect(self):
        b = self.mon.bounds
        return Rect(b.x // self.u, b.y // self.u, b.w // self.u, b.h // self.u)

    def on_tooltip(self, widget, x, y, keyboard, tip):
        i = self.at(x)
        if i is None or i.wins or not i.name:
            return False
        tip.set_text(i.name)
        return True

    ## Track the hovered button // Open the preview after a short wait
    def on_move(self, widget, e):
        i = self.at(e.x)
        if i is self.hot:
            return False
        self.hot = i
        self.area.queue_draw()
        self.stop_waiting()
        if i is not None and i.wins:
            if self.preview.get_visible():
                self.show_preview()
            else:
                self.waiting = GLib.timeout_add(400, self.show_preview)
        elif self.preview.get_visible():
            self.preview.leave_soon()
        return False

    def stop_waiting(self):
        if self.waiting:
            GLib.source_remove(self.waiting)
            self.waiting = 0

    def show_preview(self):
        self.waiting = 0
        if self.hot is not None and self.hot.wins:
            self.preview.show_for(self.hot.wins, self.spot(self.hot), self.mon_rect(), self.top)
        return False

    def on_leave(self, widget, e):
        if e.detail == Gdk.NotifyType.INFERIOR:
            return
        self.hot = None
        self.stop_waiting()
        if self.preview.get_visible():
            self.preview.leave_soon()
        self.area.queue_draw()

    def on_press(self, widget, e):
        self.stop_waiting()
        i = self.at(e.x)
        if i is None or not i.wins:
            self.preview.close_now()
        return True

    ## Handle each click once // GTK sends it a second time unless we say it is done
    def on_click(self, widget, e):
        self.clicked(e)
        return True

    ## Work out what was clicked // Middle click opens a new window // Right click opens a menu
    def clicked(self, e):
        if not 0 <= e.y < self.h:
            return
        i = self.at(e.x)
        if e.button == 3:
            self.preview.close_now()
            menu_at(self.app, self, e, i if i is not None and i.kind == "app" else None)
        elif i is None:
            return
        elif i.kind == "app" and e.button == 2:
            self.app.new_window(i)
        elif e.button != 1:
            return
        elif i.kind == "start":
            self.app.toggle_start(self.mon, self.spot(i), self.top)
        elif i.kind == "clock":
            if self.cal is None:
                self.cal = CalendarPopup()
            self.cal.toggle(self.spot(i), self.top)
        elif i.kind == "desktop":
            xs = self.app.xs
            xs.ask(xs.root.id, "_NET_SHOWING_DESKTOP", [0 if xs.number(xs.root.id, "_NET_SHOWING_DESKTOP") else 1])
        else:
            self.click_app(i)

    ## No windows = launch it // One window = switch or minimize // Many windows = show previews to pick from
    def click_app(self, i):
        if not i.wins:
            launch(i.app)
        elif len(i.wins) == 1:
            self.preview.close_now()
            w = i.wins[0]
            if w.xid == self.app.xs.active() and not w.minimized:
                self.app.xs.minimize(w.xid)
            else:
                self.app.xs.activate(w.xid)
        else:
            self.preview.show_for(i.wins, self.spot(i), self.mon_rect(), self.top)

    def close_bar(self):
        self.stop_waiting()
        GLib.source_remove(self.minute)
        self.app.tracker.listeners.remove(self.update)
        self.preview.close_now()
        self.preview.destroy()
        if self.cal is not None:
            self.cal.destroy()
        super().close_bar()


################################ Menus ################################

## Build the right click menu // App actions first if an app was clicked
def menu_at(app, bar, event, item):
    menu = Gtk.Menu()
    menu.attach_to_widget(bar, None)

    def add(text, run=None):
        if text == "-":
            m = Gtk.SeparatorMenuItem()
        else:
            m = Gtk.MenuItem(label=text)
            m.connect("activate", lambda *a: run())
        menu.append(m)
    if item is not None:
        xs, ops, wins = app.xs, app.ops, item.wins
        if item.app is not None:
            add("New window" if wins else "Open", lambda: app.new_window(item))
            pinned = item.app.get_id() in app.pins()
            add("Unpin from taskbar" if pinned else "Pin to taskbar", lambda: app.pin(item.app.get_id(), not pinned))
        if wins:
            if item.app is not None:
                add("-")
            if len(wins) == 1:
                w = wins[0]
                add("Restore" if w.minimized else "Minimize", lambda: xs.activate(w.xid) if w.minimized else xs.minimize(w.xid))
                add("Maximize on/off", lambda: xs.maximize(w.xid, not xs.is_maximized(w.xid)))
            for to in xs.monitors():
                if len(wins) == 1 and wins[0].monitor == to.id:
                    continue
                add("Move to " + to.label, lambda to=to: [ops.move_to(w.xid, to) for w in wins] and xs.activate(wins[0].xid))
            add("-")
            add("Close window" if len(wins) == 1 else "Close all windows", lambda: [xs.close(w.xid) for w in wins])
        add("-")
    app.fill_menu(add)
    menu.show_all()
    menu.popup_at_pointer(event)


################################ All Bars ################################

## Keep the right set of bars open // Rebuild when monitors, panels or settings change
class Bars:
    def __init__(self, app):
        self.app, self.bars, self.key, self.checking = app, [], None, 0
        if app.xs.has_damage:
            app.xs.on(app.xs.ev.extension_event.DamageNotify, self.on_damage)
        app.tracker.listeners.append(self.check_soon)

    def on_damage(self, e):
        for b in self.bars:
            if isinstance(b, CopyBar) and b.damage == e.damage:
                b.damaged()

    def check_soon(self):
        if not self.checking:
            self.checking = GLib.timeout_add(400, self.check)

    def check(self):
        self.checking = 0
        self.rebuild(False)
        return False

    ## Exact copy needs a horizontal panel with its own window // Otherwise use the custom style
    def style(self, panels):
        return "Exact" if self.app.settings.get("Taskbar", "Style", "Exact") == "Exact" and panels and self.app.xs.has_composite else "Custom"

    def status(self):
        mons = self.app.xs.monitors()
        panels = find_panels(self.app.xs, self.app.tracker, mons)
        return panels, monitors_with_panels(self.app.xs, self.app.tracker, mons, panels)

    ## Compare with what is open now // Only rebuild if something is different
    def rebuild(self, force=True):
        app = self.app
        mons = app.xs.monitors()
        panels = find_panels(app.xs, app.tracker, mons)
        taken = monitors_with_panels(app.xs, app.tracker, mons, panels)
        on = app.settings.bool("Taskbar", "On", True)
        want = [m for m in mons if on and m.id not in taken and app.settings.bool("Taskbar", "On:" + m.id, True)]
        style = self.style(panels)
        ## Copy the panels of one monitor // The main one if it has any
        source = min((p.mon for p in panels), key=lambda m: (not m.primary, m.number), default=None)
        copies = [p for p in panels if style == "Exact" and p.mon.id == source.id]
        look = app.settings.dump(lambda s: s == "Taskbar")
        key = (style, [p.key() for p in copies], [(m.id, m.bounds.tuple()) for m in want], look)
        if not force and key == self.key:
            return
        self.key = key
        self.close()
        for m in want:
            try:
                if style == "Exact":
                    for p in copies:
                        self.bars.append(CopyBar(app, m, p))
                else:
                    self.bars.append(CustomBar(app, m))
            except GONE as e:
                log("Taskbar: %r" % e)
                self.key = None

    def close(self):
        for b in self.bars:
            b.close_bar()
        self.bars = []
