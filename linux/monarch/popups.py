##/##/## Monitor Monarch ##/##/## Linux: Popups ##/##/##
#//////////////////////////////////////////////////////#
    ### Kaska Young
        ### 12/21/26
        ##//##//## Theme colors // Window previews // Calendar // Menu windows that close by themselves ##//##//##

import cairo
import gi
gi.require_version("GdkX11", "3.0")
gi.require_version("PangoCairo", "1.0")
from gi.repository import Gdk, GdkX11, GLib, Gtk, Pango, PangoCairo

from .core import clamp


################################ Theme ################################

## Colors of the current GTK theme // Read again when the theme changes
class Theme:
    back = fore = accent = Gdk.RGBA(0, 0, 0, 1)

    @classmethod
    def load(cls):
        ctx = Gtk.Window().get_style_context()

        def color(names, default):
            for n in names:
                ok, c = ctx.lookup_color(n)
                if ok:
                    return c
            c = Gdk.RGBA()
            c.parse(default)
            return c
        cls.back = color(("theme_bg_color", "bg_color"), "#2b2b2b")
        cls.fore = color(("theme_fg_color", "fg_color"), "#eeeeee")
        cls.accent = color(("theme_selected_bg_color", "selected_bg_color"), "#3584e4")

    ## Set a color for drawing // Optionally see through
    @staticmethod
    def use(cr, c, alpha=1.0):
        cr.set_source_rgba(c.red, c.green, c.blue, alpha)


## Draw one line of text // Cut it with ... if it is too long // Centered up & down
def draw_text(widget, cr, text, x, y, w, h, color, center=False, scale=1.0, lines=1):
    layout = widget.create_pango_layout(text)
    if scale != 1.0:
        font = layout.get_context().get_font_description().copy()
        font.set_size(int(font.get_size() * scale))
        layout.set_font_description(font)
    layout.set_width(int(max(1, w) * Pango.SCALE))
    layout.set_ellipsize(Pango.EllipsizeMode.END)
    layout.set_alignment(Pango.Alignment.CENTER if center else Pango.Alignment.LEFT)
    if lines == 1:
        layout.set_single_paragraph_mode(True)
    th = layout.get_pixel_size()[1]
    Theme.use(cr, color)
    cr.move_to(x, y + (h - th) / 2)
    PangoCairo.show_layout(cr, layout)


def text_width(widget, text, scale=1.0):
    layout = widget.create_pango_layout(text)
    if scale != 1.0:
        font = layout.get_context().get_font_description().copy()
        font.set_size(int(font.get_size() * scale))
        layout.set_font_description(font)
    return layout.get_pixel_size()[0]


## Draw an icon in the middle of a rectangle // Keeps full sharpness on high resolution screens
def draw_icon(widget, cr, pix, x, y, w, h):
    if pix is None:
        return
    k = widget.get_scale_factor()
    pw, ph = pix.get_width() / k, pix.get_height() / k
    cr.save()
    cr.translate(int(x + (w - pw) / 2), int(y + (h - ph) / 2))
    cr.scale(1 / k, 1 / k)
    Gdk.cairo_set_source_pixbuf(cr, pix, 0, 0)
    cr.paint()
    cr.restore()


################################ Live Copies ################################

## Get another program's window as a drawing source // None if it just closed
def foreign(xid):
    return GdkX11.X11Window.foreign_new_for_display(Gdk.Display.get_default(), xid)


## Draw a live copy of a window // Everything is scaled by the X server so it stays light
def draw_window(cr, win, w, h):
    Gdk.error_trap_push()
    try:
        cr.save()
        cr.scale(w / win.get_width(), h / win.get_height())
        Gdk.cairo_set_source_window(cr, win, 0, 0)
        cr.get_source().set_filter(cairo.Filter.GOOD)
        cr.rectangle(0, 0, win.get_width(), win.get_height())
        cr.fill()
        cr.restore()
        cr.get_target().flush()
    finally:
        Gdk.error_trap_pop_ignored()


################################ Window Previews ################################

## Show a small live copy of each window of an app // Click to switch // X to close
class Preview(Gtk.Window):
    TILE_W, TILE_H, HEAD, PAD = 200, 120, 26, 8

    def __init__(self, app):
        super().__init__(type=Gtk.WindowType.POPUP)
        self.app, self.wins, self.live, self.hot, self.hot_close = app, [], {}, -1, False
        self.timer = self.leaving = 0
        self.tile = self.TILE_W
        self.set_title("Monitor Monarch preview")
        self.set_app_paintable(True)
        self.set_accept_focus(False)
        self.set_type_hint(Gdk.WindowTypeHint.TOOLTIP)
        self.add_events(Gdk.EventMask.POINTER_MOTION_MASK | Gdk.EventMask.BUTTON_RELEASE_MASK | Gdk.EventMask.ENTER_NOTIFY_MASK | Gdk.EventMask.LEAVE_NOTIFY_MASK)
        self.connect("draw", self.on_draw)
        self.connect("motion-notify-event", self.on_move)
        self.connect("enter-notify-event", lambda *a: self.cancel_leave())
        self.connect("leave-notify-event", lambda *a: self.leave_soon())
        self.connect("button-release-event", self.on_click)

    ## Size the tiles so all fit on the monitor // Center above the button // Keep it on screen
    def show_for(self, wins, rect, mon, below):
        if not wins:
            self.close_now()
            return
        self.cancel_leave()
        for x in list(self.live):
            if x not in [w.xid for w in wins]:
                self.app.xs.unredirect(x)
                del self.live[x]
        self.wins = wins
        for w in wins:
            if w.xid not in self.live:
                self.app.xs.redirect(w.xid)
                self.live[w.xid] = foreign(w.xid)
        self.tile = max(70, min(self.TILE_W, (mon.w - 2 * self.PAD) // len(wins) - self.PAD))
        width = min(mon.w, len(wins) * (self.tile + self.PAD) + self.PAD)
        height = self.HEAD + self.TILE_H + 2 * self.PAD
        x = clamp(rect.x + (rect.w - width) // 2, mon.x, mon.right - width)
        y = rect.bottom + 4 if below else rect.y - height - 4
        self.hot = -1
        self.move(x, y)
        self.resize(width, height)
        self.show()
        self.move(x, y)
        self.queue_draw()
        if not self.timer:
            self.timer = GLib.timeout_add(500, self.refresh)

    def refresh(self):
        self.queue_draw()
        return True

    def cancel_leave(self):
        if self.leaving:
            GLib.source_remove(self.leaving)
            self.leaving = 0

    def leave_soon(self):
        self.cancel_leave()

        def go():
            self.leaving = 0
            self.close_now()
            return False
        self.leaving = GLib.timeout_add(350, go)

    ## Hide & stop all live copies
    def close_now(self):
        self.cancel_leave()
        if self.timer:
            GLib.source_remove(self.timer)
            self.timer = 0
        for x in self.live:
            self.app.xs.unredirect(x)
        self.live, self.wins = {}, []
        self.hide()

    def index(self, x):
        i = int((x - self.PAD / 2) // (self.tile + self.PAD))
        return i if 0 <= i < len(self.wins) else -1

    def on_move(self, widget, e):
        self.cancel_leave()
        i = self.index(e.x)
        over = i >= 0 and e.y < self.PAD + self.HEAD and e.x > self.PAD + i * (self.tile + self.PAD) + self.tile - 26
        if (i, over) != (self.hot, self.hot_close):
            self.hot, self.hot_close = i, over
            self.queue_draw()

    def on_click(self, widget, e):
        self.on_move(widget, e)
        if self.hot < 0:
            return True
        w = self.wins[self.hot]
        if e.button == 2 or (e.button == 1 and self.hot_close):
            self.app.xs.close(w.xid)
        elif e.button == 1:
            self.app.xs.activate(w.xid)
        self.close_now()
        return True

    ## Draw each tile // Icon & title on top // Live copy below, or the big icon if it is minimized
    def on_draw(self, widget, cr):
        Theme.use(cr, Theme.back)
        cr.paint()
        Theme.use(cr, Theme.fore, 0.3)
        cr.set_line_width(1)
        cr.rectangle(0.5, 0.5, self.get_allocated_width() - 1, self.get_allocated_height() - 1)
        cr.stroke()
        k = self.get_scale_factor()
        for i, w in enumerate(self.wins):
            x, y = self.PAD + i * (self.tile + self.PAD), self.PAD
            if i == self.hot:
                Theme.use(cr, Theme.accent, 0.35)
                cr.rectangle(x - 4, y - 4, self.tile + 8, self.HEAD + self.TILE_H + 8)
                cr.fill()
            draw_icon(self, cr, self.app.tracker.icon(w, 16, k), x, y, 18, self.HEAD - 4)
            draw_text(self, cr, w.title, x + 22, y, self.tile - 22 - (24 if i == self.hot else 0), self.HEAD - 4, Theme.fore)
            if i == self.hot:
                draw_text(self, cr, "\u2715", x + self.tile - 22, y, 20, self.HEAD - 4, Theme.accent if self.hot_close else Theme.fore, True)
            win = self.live.get(w.xid)
            drawn = False
            if win is not None and not w.minimized and win.get_width() > 1 and win.get_height() > 1:
                f = min(self.tile / win.get_width(), self.TILE_H / win.get_height(), 1)
                tw, th = win.get_width() * f, win.get_height() * f
                cr.save()
                cr.translate(x + (self.tile - tw) / 2, y + self.HEAD + (self.TILE_H - th) / 2)
                draw_window(cr, win, tw, th)
                cr.restore()
                drawn = True
            if not drawn:
                draw_icon(self, cr, self.app.tracker.icon(w, 48, k), x, y + self.HEAD, self.tile, self.TILE_H)
        return True


################################ Menu Style Windows ################################

## Borderless window that takes the keyboard // Closes when the user clicks somewhere else
class Flyout(Gtk.Window):
    def __init__(self, title):
        super().__init__(type=Gtk.WindowType.TOPLEVEL)
        self.set_title(title)
        self.set_decorated(False)
        self.set_resizable(False)
        self.set_skip_taskbar_hint(True)
        self.set_skip_pager_hint(True)
        self.set_keep_above(True)
        self.set_type_hint(Gdk.WindowTypeHint.UTILITY)
        self.stick()
        self.hidden_at = 0
        self.connect("focus-out-event", lambda *a: self.dismiss())
        self.connect("delete-event", lambda *a: self.dismiss() or True)
        self.connect("key-press-event", self.on_key)

    def on_key(self, widget, e):
        if e.keyval == Gdk.KEY_Escape:
            self.dismiss()
            return True
        return False

    def dismiss(self):
        if self.get_visible():
            self.hidden_at = GLib.get_monotonic_time()
            self.hide()

    ## Clicking the button again first closes the window by itself // Don't open it right back up
    def just_closed(self):
        return GLib.get_monotonic_time() - self.hidden_at < 300000

    def show_at(self, x, y):
        self.move(x, y)
        self.show_all()
        self.move(x, y)
        self.present_with_time(Gtk.get_current_event_time() or GdkX11.x11_get_server_time(self.get_window()))


## Month calendar above the clock
class CalendarPopup(Flyout):
    def __init__(self):
        super().__init__("Monitor Monarch calendar")
        self.cal = Gtk.Calendar()
        self.cal.set_margin_top(8)
        self.cal.set_margin_bottom(8)
        self.cal.set_margin_start(8)
        self.cal.set_margin_end(8)
        self.add(self.cal)

    def toggle(self, bar, below):
        if self.get_visible() or self.just_closed():
            self.dismiss()
            return
        now = GLib.DateTime.new_now_local()
        self.cal.select_month(now.get_month() - 1, now.get_year())
        self.cal.select_day(now.get_day_of_month())
        self.cal.show()
        size = self.get_preferred_size()[1]
        self.show_at(bar.right - size.width, bar.bottom if below else bar.y - size.height)
