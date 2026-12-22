##/##/## Monitor Monarch ##/##/## Linux: Settings Window ##/##/##
#///////////////////////////////////////////////////////////////#
    ### Kaska Young
        ### 12/21/26
        ##//##//## Wallpaper, Taskbars, Hotkeys & General tabs // Monitor preview ##//##//##

import os

import cairo
from gi.repository import Gdk, GdkPixbuf, Gio, GLib, GObject, Gtk

from . import core, layout
from .core import Rect, clamp, log, main_monitor, union
from .popups import Theme, draw_text, text_width
from .wallpaper import EXT, FITS, WallSpec, images, is_image, load, place, section_for

MODES = ("Off", "PerMonitor", "Span", "Same")


################################ Monitor Preview ################################

## To scale preview of the desktop // Click to select a monitor // Drag to move the image or the monitor // Drop files to use them
class DesktopView(Gtk.DrawingArea):
    __gsignals__ = {n: (GObject.SignalFlags.RUN_FIRST, None, a) for n, a in (("picked", ()), ("arranged", ()), ("dropped", (str,)))}

    def __init__(self, app, draft):
        super().__init__()
        self.app, self.draft, self.thumbs = app, draft, {}
        self.mons = app.xs.monitors()
        self.selected = main_monitor(self.mons).id
        self.arrange = self.changed = self.drag = False
        self.frozen, self.before, self.last, self.rest = None, None, (0, 0), (50, 50)
        self.current = app.wallpapers.current(self.mons)
        self.set_size_request(720, 290)
        self.add_events(Gdk.EventMask.BUTTON_PRESS_MASK | Gdk.EventMask.BUTTON_RELEASE_MASK | Gdk.EventMask.BUTTON1_MOTION_MASK)
        self.connect("draw", self.on_draw)
        self.connect("button-press-event", self.on_down)
        self.connect("button-release-event", self.on_up)
        self.connect("motion-notify-event", self.on_move)
        self.drag_dest_set(Gtk.DestDefaults.ALL, [], Gdk.DragAction.COPY)
        self.drag_dest_add_uri_targets()
        self.connect("drag-data-received", self.on_drop)

    @property
    def mode(self):
        m = self.draft.get("Wallpaper", "Mode", "Off")
        return m if m in MODES else "Off"

    @property
    def section(self):
        return section_for(self.mode, self.mon())

    def mon(self):
        return next((m for m in self.mons if m.id == self.selected), self.mons[0])

    ## Read the monitors again // Drop any changes that were not applied
    def reload(self):
        self.mons = self.app.xs.monitors()
        self.changed = self.drag = False
        self.frozen = None
        if all(m.id != self.selected for m in self.mons):
            self.selected = self.mons[0].id
        self.read_current()

    ## Ask the desktop what each monitor shows right now // Used until the user picks something here
    def read_current(self):
        self.current = self.app.wallpapers.current(self.app.xs.monitors())
        self.queue_draw()

    ## Work out the preview scale & offset // Freeze it while dragging a monitor
    def view(self):
        if self.frozen:
            return self.frozen
        u, w, h = union([m.bounds for m in self.mons]), self.get_allocated_width(), self.get_allocated_height()
        k = min((w - 24) / u.w, (h - 24) / u.h)
        return k, (w - u.w * k) / 2 - u.x * k, (h - u.h * k) / 2 - u.y * k

    def at(self, x, y):
        k, ox, oy = self.view()
        return next((m for m in self.mons if m.bounds.contains(int((x - ox) / k), int((y - oy) / k))), None)

    ## Load a small copy for the preview // Keep the last few in memory // Remember broken files too
    def thumb(self, file):
        if not file:
            return None
        if file not in self.thumbs:
            if len(self.thumbs) > 12:
                self.thumbs.clear()
            self.thumbs[file] = None
            try:
                img = load(file)
                w, h = img.get_width(), img.get_height()
                k = min(1, 900 / max(w, h))
                self.thumbs[file] = (img.scale_simple(max(1, int(w * k)), max(1, int(h * k)), GdkPixbuf.InterpType.BILINEAR), w, h)
            except GLib.Error as e:
                log("Preview (%s): %s" % (file, e.message))
        return self.thumbs[file]

    ## Draw an image the way the desktop will // Coordinates are real pixels
    def paint_image(self, cr, area, spec, clip):
        cr.save()
        cr.rectangle(*clip.tuple())
        cr.clip()
        cr.set_source_rgb(*[c / 255 for c in spec.rgb])
        cr.paint()
        t = self.thumb(spec.file)
        if t is not None:
            img, w, h = t
            spots = [Rect(x, y, w, h) for y in range(area.y, area.bottom, h) for x in range(area.x, area.right, w)] if spec.fit == "Tile" else [place(area, w, h, spec)]
            for r in spots[:3000]:
                if r.overlap(clip):
                    cr.save()
                    cr.translate(r.x, r.y)
                    cr.scale(r.w / img.get_width(), r.h / img.get_height())
                    Gdk.cairo_set_source_pixbuf(cr, img, 0, 0)
                    cr.get_source().set_extend(cairo.Extend.PAD)
                    cr.rectangle(0, 0, img.get_width(), img.get_height())
                    cr.fill()
                    cr.restore()
        cr.restore()

    ## Draw each monitor to scale // Show its chosen image or current wallpaper, black if there is none // Add number, size & selection border
    def on_draw(self, widget, cr):
        cr.set_source_rgb(0.18, 0.185, 0.2)
        cr.paint()
        k, ox, oy = self.view()
        mode, real = self.mode, self.app.xs.monitors()
        whole, before = union([m.bounds for m in self.mons]), union([m.bounds for m in real])
        for m in sorted(self.mons, key=lambda m: self.arrange and m.id == self.selected):
            b = m.bounds
            cr.save()
            cr.translate(ox, oy)
            cr.scale(k, k)
            spec = WallSpec(self.draft, section_for(mode, m))
            if mode == "Off" or spec.unset:
                shown = self.current.get(m.id)
                if shown is None:
                    cr.set_source_rgb(0, 0, 0)
                    cr.rectangle(*b.tuple())
                    cr.fill()
                else:
                    ## A spanned image belongs to the real layout // Shift it along while a monitor is being moved
                    now = next((r.bounds for r in real if r.id == m.id), b)
                    cr.translate(b.x - now.x, b.y - now.y)
                    self.paint_image(cr, before if shown.span else now, shown, now)
            else:
                self.paint_image(cr, whole if mode == "Span" else b, spec, b)
            cr.restore()
            x, y, w, h = ox + b.x * k, oy + b.y * k, b.w * k, b.h * k
            sel = (self.arrange or mode == "PerMonitor") and m.id == self.selected
            if sel:
                Theme.use(cr, Theme.accent)
            else:
                cr.set_source_rgb(0.6, 0.6, 0.6)
            cr.set_line_width(4 if sel else 1)
            cr.rectangle(x, y, w, h)
            cr.stroke()
            label = "%d   %d x %d" % (m.number, b.w, b.h)
            tw = text_width(self, label) + 12
            cr.set_source_rgba(0, 0, 0, 0.67)
            cr.rectangle(x + 6, y + 6, tw, 22)
            cr.fill()
            draw_text(self, cr, label, x + 12, y + 6, tw, 22, Gdk.RGBA(1, 1, 1, 1))
        return True

    def pick(self, x, y):
        m = self.at(x, y)
        if m is not None and m.id != self.selected:
            self.selected = m.id
            self.queue_draw()
            self.emit("picked")
        return m

    ## Select the clicked monitor // Start dragging it or its image
    def on_down(self, widget, e):
        if e.button != 1 or e.type != Gdk.EventType.BUTTON_PRESS:
            return False
        hit = self.pick(e.x, e.y)
        self.last = (e.x, e.y)
        if hit is None:
            return True
        if self.arrange:
            self.frozen, self.before = self.view(), hit.bounds.copy()
            self.drag = True
        elif self.mode != "Off":
            w = WallSpec(self.draft, self.section)
            self.rest = (w.pan_x, w.pan_y)
            self.drag = True
        return True

    ## Move the monitor, or convert mouse movement to a pan position
    def on_move(self, widget, e):
        if not self.drag:
            return True
        k = self.view()[0]
        dx, dy = (e.x - self.last[0]) / k, (e.y - self.last[1]) / k
        m = self.mon()
        if self.arrange:
            m.bounds.x, m.bounds.y = self.before.x + int(dx), self.before.y + int(dy)
            self.queue_draw()
            return True
        w = WallSpec(self.draft, self.section)
        t = self.thumb(w.file)
        if t is None or w.fit in ("Stretch", "Tile"):
            return True
        area = union([o.bounds for o in self.mons]) if self.mode == "Span" else m.bounds
        r = place(area, t[1], t[2], w)
        free = area.w - r.w, area.h - r.h  # free play in each direction
        px = clamp(self.rest[0] + dx / free[0] * 100, 0, 100) if abs(free[0]) > 1 else self.rest[0]
        py = clamp(self.rest[1] + dy / free[1] * 100, 0, 100) if abs(free[1]) > 1 else self.rest[1]
        self.rest, self.last = (px, py), (e.x, e.y)
        self.draft.set(self.section, "PanX", round(px))
        self.draft.set(self.section, "PanY", round(py))
        self.queue_draw()
        return True

    ## Drop the monitor // Tidy up the layout
    def on_up(self, widget, e):
        if self.drag and self.arrange:
            self.frozen = None
            m = self.mon()
            if m.bounds != self.before:
                layout.settle(self.mons, m, self.before)
                self.changed = True
                self.emit("arranged")
            self.queue_draw()
        self.drag = False
        return True

    ## Accept one dropped image or folder
    def on_drop(self, widget, ctx, x, y, data, info, when):
        for uri in data.get_uris() or []:
            path = Gio.File.new_for_uri(uri).get_path()
            if path and (os.path.isdir(path) or is_image(path)):
                self.pick(x, y)
                self.emit("dropped", path)
                break


################################ Hotkey Box ################################

## Text box that records a key combo // Backspace clears it
class HotkeyBox(Gtk.Entry):
    PAD = {"KP_End": "KP_1", "KP_Down": "KP_2", "KP_Next": "KP_3", "KP_Page_Down": "KP_3", "KP_Left": "KP_4", "KP_Begin": "KP_5", "KP_Right": "KP_6",
           "KP_Home": "KP_7", "KP_Up": "KP_8", "KP_Prior": "KP_9", "KP_Page_Up": "KP_9", "KP_Insert": "KP_0", "KP_Delete": "KP_Decimal"}

    def __init__(self, text, changed):
        super().__init__()
        self.set_text(text)
        self.set_width_chars(26)
        self.changed = changed
        self.connect("key-press-event", self.on_key)
        for n in ("button-release-event", "paste-clipboard"):
            self.connect(n, lambda *a: False)
        self.set_editable(False)

    def on_key(self, widget, e):
        s = e.state
        ctrl, alt, shift = bool(s & Gdk.ModifierType.CONTROL_MASK), bool(s & Gdk.ModifierType.MOD1_MASK), bool(s & Gdk.ModifierType.SHIFT_MASK)
        sup = bool(s & (Gdk.ModifierType.MOD4_MASK | Gdk.ModifierType.SUPER_MASK))
        ## Look up the plain key without Shift or NumLock so it matches what gets reserved
        ok, sym = Gdk.Keymap.get_for_display(self.get_display()).translate_keyboard_state(e.hardware_keycode, Gdk.ModifierType(0), e.group)[:2]
        name = Gdk.keyval_name(sym if ok else e.keyval) or ""
        name = self.PAD.get(name, name)
        if name in ("Tab", "ISO_Left_Tab") and not (ctrl or alt or sup):
            return False
        if name == "Escape" and not (ctrl or alt or sup):
            return False
        if name in ("BackSpace", "Delete") and not (ctrl or alt or sup or shift):
            self.save("")
            return True
        if e.is_modifier or not name:
            return True
        fn = name[0] == "F" and name[1:].isdigit()
        if not fn and not (ctrl or alt or sup):
            return True  # plain typing must stay usable
        self.save(("Super+" if sup else "") + ("Ctrl+" if ctrl else "") + ("Alt+" if alt else "") + ("Shift+" if shift else "") + name)
        return True

    def save(self, text):
        self.set_text(text)
        self.changed(text)


################################ Settings Window ################################

class SettingsWindow(Gtk.Window):
    ## Work on a copy of the settings // Build the window & tabs // Nothing is saved until OK or Apply
    def __init__(self, app):
        super().__init__(title=core.NAME)
        self.app, self.draft, self.filling = app, app.settings.clone(), False
        self.set_resizable(False)
        self.set_position(Gtk.WindowPosition.CENTER)
        if app.icon_file:
            self.set_icon_from_file(app.icon_file)
        outer = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=8)
        outer.set_border_width(10)
        self.add(outer)
        self.tabs = Gtk.Notebook()
        outer.pack_start(self.tabs, True, True, 0)
        self.status = Gtk.Label(xalign=0)
        self.status.set_ellipsize(3)
        self.build_wallpaper()
        self.build_taskbars()
        self.build_hotkeys()
        self.build_general()

        ## Startup option & buttons stay visible on every tab
        row = Gtk.Box(spacing=8)
        outer.pack_start(row, False, False, 0)
        boot = Gtk.CheckButton(label="Start Monitor Monarch when I sign in")
        boot.set_active(app.runs_at_startup())
        boot.connect("toggled", self.on_boot)
        row.pack_start(boot, False, False, 0)
        ok, cancel, apply = Gtk.Button(label="OK"), Gtk.Button(label="Cancel"), Gtk.Button(label="Apply")
        for b in (apply, cancel, ok):
            b.set_size_request(86, -1)
            row.pack_end(b, False, False, 0)
        ok.connect("clicked", lambda *a: (self.commit(), self.destroy()))
        cancel.connect("clicked", lambda *a: self.destroy())
        apply.connect("clicked", lambda *a: self.commit())
        outer.pack_start(self.status, False, False, 0)
        self.connect("focus-in-event", lambda *a: self.on_focus())
        self.connect("key-press-event", lambda w, e: e.keyval == Gdk.KEY_Escape and (self.destroy() or True))
        self.connect("destroy", lambda *a: app.settings_closed())
        self.fill()
        self.show_failed()

    ## Another program may have changed the wallpaper while we were in the background
    def on_focus(self):
        if not self.view.arrange:
            self.view.read_current()
        return False

    def on_boot(self, box):
        problem = self.app.set_startup(box.get_active())
        self.say(problem or ("Monitor Monarch will start when you sign in." if box.get_active() else "Monitor Monarch will no longer start by itself."))

    def say(self, text):
        self.status.set_text(text)

    def show_failed(self):
        if self.app.failed_hotkeys:
            self.say("Hotkeys used by another program: " + ", ".join(self.app.failed_hotkeys))

    ################################ Layout Helpers ################################

    def page(self, name):
        box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=8)
        box.set_border_width(12)
        self.tabs.append_page(box, Gtk.Label(label=name))
        return box

    @staticmethod
    def row(parent, *widgets):
        row = Gtk.Box(spacing=8)
        for w in widgets:
            row.pack_start(Gtk.Label(label=w, xalign=0) if isinstance(w, str) else w, False, False, 0)
        parent.pack_start(row, False, False, 0)
        return row

    @staticmethod
    def combo(items):
        c = Gtk.ComboBoxText()
        for i in items:
            c.append_text(i)
        return c

    ## Add a checkbox or dropdown tied to one setting
    def check(self, parent, text, key, default, indent=0):
        c = Gtk.CheckButton(label=text)
        c.set_active(self.draft.bool("Taskbar", key, default))
        c.set_margin_start(indent)
        c.connect("toggled", lambda *a: self.draft.set("Taskbar", key, c.get_active()))
        parent.pack_start(c, False, False, 0)
        return c

    def choice(self, parent, text, key, values, names):
        label = Gtk.Label(label=text, xalign=0)
        label.set_size_request(150, -1)
        c = self.combo(names)
        now = self.draft.get("Taskbar", key, values[0])
        c.set_active(values.index(now) if now in values else 0)
        c.connect("changed", lambda *a: self.draft.set("Taskbar", key, values[c.get_active()]))
        self.row(parent, label, c)
        return c

    ################################ Wallpaper Tab ################################

    ## Mode, monitor preview, image & slideshow options
    def build_wallpaper(self):
        p = self.page("Wallpaper")
        self.mode = self.combo(("Leave my wallpaper alone", "Different image on each monitor", "One image stretched across all monitors", "Same image on every monitor"))
        self.arrange = Gtk.Button(label="Rearrange monitors")
        self.apply_layout = Gtk.Button(label="Apply layout")
        top = self.row(p, "Wallpaper mode", self.mode)
        top.pack_end(self.apply_layout, False, False, 0)
        top.pack_end(self.arrange, False, False, 0)
        self.view = DesktopView(self.app, self.draft)
        p.pack_start(self.view, False, False, 0)
        self.target = Gtk.Label(xalign=0)
        p.pack_start(self.target, False, False, 0)
        self.path = Gtk.Entry()
        self.path.set_editable(False)
        self.path.set_can_focus(False)
        self.image, self.folder, self.clear = (Gtk.Button(label=t) for t in ("Choose image...", "Choose folder...", "Clear"))
        row = Gtk.Box(spacing=8)
        row.pack_start(self.path, True, True, 0)
        for b in (self.image, self.folder, self.clear):
            row.pack_start(b, False, False, 0)
        p.pack_start(row, False, False, 0)
        self.fit = self.combo(("Fill (crop to cover)", "Fit (shrink to show all of it)", "Stretch (ignore proportions)", "Center (original size)", "Tile (repeat)"))
        self.color = Gtk.Button(label="Background color...")
        self.row(p, "Image fit", self.fit, self.color)
        self.minutes = Gtk.SpinButton.new_with_range(1, 10080, 1)
        self.shuffle = Gtk.CheckButton(label="Shuffle")
        self.next = Gtk.Button(label="Next image now")
        self.row(p, "Change every", self.minutes, "minutes", self.shuffle, self.next)
        tip = Gtk.Label(label="Tip: drop an image or folder onto a monitor above, or drag an image to choose which part shows. A folder becomes a slideshow.", xalign=0)
        tip.set_line_wrap(True)
        tip.set_max_width_chars(90)
        tip.get_style_context().add_class("dim-label")
        p.pack_start(tip, False, False, 0)

        self.mode.set_active(MODES.index(self.view.mode))
        self.mode.connect("changed", lambda *a: (self.draft.set("Wallpaper", "Mode", MODES[self.mode.get_active()]), self.fill()))
        self.arrange.connect("clicked", lambda *a: self.set_arrange(not self.view.arrange))
        self.apply_layout.connect("clicked", lambda *a: self.change_layout())
        self.view.connect("arranged", lambda *a: self.apply_layout.set_sensitive(True))
        self.view.connect("picked", lambda *a: self.fill())
        self.view.connect("dropped", self.on_dropped)
        self.image.connect("clicked", lambda *a: self.choose(False))
        self.folder.connect("clicked", lambda *a: self.choose(True))
        self.clear.connect("clicked", lambda *a: (self.draft.set(self.view.section, "Color", ""), self.use("")))
        self.color.connect("clicked", lambda *a: self.choose_color())
        self.fit.connect("changed", lambda *a: self.edit("Fit", FITS[self.fit.get_active()]))
        self.minutes.connect("value-changed", lambda *a: self.edit("Minutes", self.minutes.get_value_as_int()))
        self.shuffle.connect("toggled", lambda *a: self.edit("Shuffle", self.shuffle.get_active()))
        self.next.connect("clicked", lambda *a: self.show_next())

    def edit(self, key, value):
        if not self.filling:
            self.draft.set(self.view.section, key, value)
            self.fill()

    def on_dropped(self, view, path):
        if self.view.arrange or self.app.wallpapers.desktop is None:
            return
        if self.mode.get_active() == 0:
            self.mode.set_active(1)
        self.use(path)

    ## Store the chosen image or folder // Reset the pan position
    def use(self, path):
        for key, value in (("Source", path), ("PanX", 50), ("PanY", 50)):
            self.draft.set(self.view.section, key, value)
        self.fill()
        if os.path.isdir(path) and not images(path):
            self.say("That folder has no images directly inside it.")

    ## Show the file window // Start where the last image came from
    def choose(self, folder):
        d = Gtk.FileChooserDialog(title="Choose a folder of images for the slideshow" if folder else "Choose a wallpaper", transient_for=self, modal=True,
                                  action=Gtk.FileChooserAction.SELECT_FOLDER if folder else Gtk.FileChooserAction.OPEN)
        d.add_buttons("Cancel", Gtk.ResponseType.CANCEL, "Choose", Gtk.ResponseType.OK)
        d.set_default_response(Gtk.ResponseType.OK)
        if not folder:
            f = Gtk.FileFilter()
            f.set_name("Images")
            for e in EXT:
                f.add_pattern("*" + "".join("[%s%s]" % (c, c.upper()) if c.isalpha() else c for c in e))
            d.add_filter(f)
        now = self.draft.get(self.view.section, "Source")
        start = now if os.path.isdir(now) else os.path.dirname(now)
        if not os.path.isdir(start):
            start = GLib.get_user_special_dir(GLib.UserDirectory.DIRECTORY_PICTURES) or os.path.expanduser("~")
        d.set_current_folder(start)
        if d.run() == Gtk.ResponseType.OK and d.get_filename():
            self.use(d.get_filename())
        d.destroy()

    def choose_color(self):
        d = Gtk.ColorChooserDialog(title="Background color", transient_for=self, modal=True, use_alpha=False)
        c = Gdk.RGBA()
        c.parse(WallSpec(self.draft, self.view.section).color)
        d.set_rgba(c)
        if d.run() == Gtk.ResponseType.OK:
            c = d.get_rgba()
            self.draft.set(self.view.section, "Color", "#%02X%02X%02X" % tuple(round(v * 255) for v in (c.red, c.green, c.blue)))
            self.fill()
        d.destroy()

    def show_next(self):
        self.commit()
        self.app.wallpapers.next()
        self.draft.copy_from(self.app.settings, True)
        self.view.queue_draw()

    ## Update all controls for the selected monitor // Turn off the ones that don't apply
    def fill(self):
        self.filling = True
        mode, arranging, w = self.view.mode, self.view.arrange, WallSpec(self.draft, self.view.section)
        works = self.app.wallpapers.desktop is not None
        on = mode != "Off" and works
        if arranging:
            text = "Drag the monitors to match your desk, then choose Apply layout. This changes the real layout until you sign out."
        elif not works:
            text = "This desktop does not let other programs change its wallpaper. Use its own settings instead."
        else:
            text = {"Off": "Monitor Monarch will not touch your wallpaper. Choose a mode above to begin.", "Span": "One image across the whole desktop:",
                    "Same": "Every monitor:"}.get(mode, self.view.mon().label + "  (click another monitor to change it)")
        self.target.set_text(text)
        self.path.set_text(w.source.encode("utf-8", "replace").decode())
        self.fit.set_active(FITS.index(w.fit))
        self.minutes.set_value(w.minutes)
        self.shuffle.set_active(w.shuffle)
        self.mode.set_sensitive(works and not arranging)
        for c in (self.path, self.image, self.folder, self.clear, self.color, self.fit):
            c.set_sensitive(on and not arranging)
        for c in (self.minutes, self.shuffle, self.next):
            c.set_sensitive(on and w.is_folder and not arranging)
        self.arrange.set_sensitive(layout.available() and len(self.view.mons) > 1)
        self.arrange.set_label("Stop rearranging" if arranging else "Rearrange monitors")
        self.apply_layout.set_sensitive(arranging and self.view.changed)
        self.say("")
        self.filling = False
        self.view.queue_draw()

    ################################ Monitor Layout ################################

    ## Turn rearranging on or off // Turning it off goes back to the current layout
    def set_arrange(self, on):
        self.view.arrange = on
        self.view.reload()
        self.fill()

    ## Save the old spots // Apply the new ones // Go back unless the user keeps them
    def change_layout(self):
        old = layout.spots(self.app.xs.monitors())
        problem = layout.apply(layout.spots(self.view.mons))
        keep = problem is None and self.ask_keep()
        if not keep:
            layout.apply(old)
        self.set_arrange(False)
        self.say("That layout was not accepted: " + problem.split("\n")[0] if problem else "Monitor layout changed." if keep else "Went back to the old monitor layout.")

    ## Ask to keep the new layout // Undo by itself after 15 seconds in case a screen can't be reached
    def ask_keep(self):
        d = Gtk.MessageDialog(transient_for=self, modal=True, message_type=Gtk.MessageType.QUESTION, text="Keep this monitor layout?")
        d.add_buttons("Undo", Gtk.ResponseType.CANCEL, "Keep this layout", Gtk.ResponseType.OK)
        d.set_keep_above(True)
        left = [15]

        def count():
            if left[0] <= 0:
                timer[0] = 0
                d.response(Gtk.ResponseType.CANCEL)
                return False
            d.format_secondary_text("It goes back to the old one in %d seconds." % left[0])
            left[0] -= 1
            return True
        count()
        timer = [GLib.timeout_add_seconds(1, count)]
        answer = d.run()
        if timer[0]:
            GLib.source_remove(timer[0])
        d.destroy()
        return answer == Gtk.ResponseType.OK

    ################################ Taskbars Tab ################################

    ## Pick monitors, style & what to show
    def build_taskbars(self):
        p = self.page("Taskbars")
        panels, taken = self.app.bars.status()
        self.check(p, "Show Monitor Monarch taskbars", "On", True)
        for m in self.app.xs.monitors():
            has = m.id in taken
            c = Gtk.CheckButton(label="%s  -  %d x %d  (%s)%s" % (m.label, m.bounds.w, m.bounds.h, m.id, "  has a panel already" if has else ""))
            c.set_margin_start(20)
            c.set_sensitive(not has)
            c.set_active(not has and self.draft.bool("Taskbar", "On:" + m.id, True))
            if not has:
                c.connect("toggled", lambda c, key: self.draft.set("Taskbar", key, c.get_active()), "On:" + m.id)
            p.pack_start(c, False, False, 0)
        style = self.choice(p, "Taskbar style", "Style", ("Exact", "Custom"), ("Exact copy of my main panel", "Custom (use the options below)"))
        note = Gtk.Label(xalign=0)
        if not panels:
            note.set_text("Your desktop's panel can't be copied, so the custom style is used.")
        elif not self.app.xs.has_xtest:
            note.set_text("This X server blocks simulated clicks, so an exact copy only shows the panel.")
        if note.get_text():
            p.pack_start(note, False, False, 0)
        look = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=8)
        p.pack_start(look, False, False, 0)
        self.choice(look, "Position", "Edge", ("Bottom", "Top"), ("Bottom", "Top"))
        self.choice(look, "Show windows from", "AllWindows", ("1", "0"), ("All monitors", "The same monitor only"))
        self.check(look, "Show window titles next to icons", "Labels", False)
        self.check(look, "Show pinned apps (right click an app to pin it)", "Pins", True)
        self.check(look, "Show clock and calendar", "Clock", True)
        self.check(look, "Use a thinner taskbar", "Small", False)

        ## Only custom style uses the look options // Gray them out for an exact copy
        def gray(*a):
            look.set_sensitive(style.get_active() == 1 or not panels)
        style.connect("changed", gray)
        gray()

    ################################ Hotkeys Tab ################################

    ## One box per action // Hotkeys are off while this tab has the keyboard so the box can see the keys
    def build_hotkeys(self):
        p = self.page("Hotkeys")
        p.pack_start(Gtk.Label(label="Click a box and press the keys you want. Backspace turns a hotkey off. KP means the number pad.", xalign=0), False, False, 0)
        grid = Gtk.Grid(column_spacing=16, row_spacing=6)
        for i, a in enumerate(self.app.actions):
            grid.attach(Gtk.Label(label=a.label, xalign=0), 0, i, 1, 1)
            box = HotkeyBox(self.app.hotkey_of(self.draft, a), lambda text, ident=a.id: self.draft.set("Hotkeys", ident, text))
            box.connect("focus-in-event", lambda *x: self.app.release_hotkeys() and False)
            box.connect("focus-out-event", lambda *x: self.app.register_hotkeys() and False)
            grid.attach(box, 1, i, 1, 1)
        scroll = Gtk.ScrolledWindow()
        scroll.set_policy(Gtk.PolicyType.NEVER, Gtk.PolicyType.AUTOMATIC)
        scroll.add(grid)
        p.pack_start(scroll, True, True, 0)

    ################################ General Tab ################################

    ## Dimming & settings folder
    def build_general(self):
        p = self.page("General")
        dim = Gtk.SpinButton.new_with_range(10, 95, 5)
        dim.set_value(self.draft.int("General", "Dim", 60))
        dim.connect("value-changed", lambda *a: self.draft.set("General", "Dim", dim.get_value_as_int()))
        self.row(p, "Dim inactive monitors by", dim, "percent")
        p.pack_start(Gtk.Label(label="Settings are stored in:", xalign=0), False, False, 0)
        path = Gtk.Entry()
        path.set_text(core.FOLDER)
        path.set_editable(False)
        p.pack_start(path, False, False, 0)
        p.pack_start(Gtk.Label(label="Monitor Monarch %s for Linux (X11)" % core.VERSION, xalign=0), False, False, 0)

    ################################ Saving ################################

    ## Save & Apply // Report hotkeys that are already in use
    def commit(self):
        self.app.accept(self.draft)
        self.say("Applied.")
        self.show_failed()

    def monitors_changed(self):
        if not (self.view.arrange and self.view.changed):
            self.view.reload()
            self.fill()
