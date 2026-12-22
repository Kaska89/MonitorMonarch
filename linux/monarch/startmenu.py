##/##/## Monitor Monarch ##/##/## Linux: Start Menu ##/##/##
#//////////////////////////////////////////////////////////#
    ### Kaska Young
        ### 12/21/26
        ##//##//## Search & Launch installed apps from any monitor ##//##//##

import os
import shlex
import shutil
import subprocess

from gi.repository import Gdk, GdkPixbuf, Gio, GLib, Gtk, Pango

from .core import log
from .popups import Flyout
from .windows import launch, load_icon


## First command that exists for each desktop // Used by the bottom buttons
SETTINGS = ("xfce4-settings-manager", "cinnamon-settings", "mate-control-center", "systemsettings", "systemsettings5", "gnome-control-center", "lxqt-config")
LEAVE = {
    "xfce": ("xfce4-session-logout",), "cinnamon": ("cinnamon-session-quit --logout",), "mate": ("mate-session-save --logout-dialog",),
    "kde": ("qdbus org.kde.LogoutPrompt /LogoutPrompt promptLogout", "qdbus6 org.kde.LogoutPrompt /LogoutPrompt promptLogout"),
    "gnome": ("gnome-session-quit --logout",), "lxqt": ("lxqt-leave",),
}
POWER = {
    "xfce": ("xfce4-session-logout",), "cinnamon": ("cinnamon-session-quit --power-off",), "mate": ("mate-session-save --shutdown-dialog",),
    "kde": ("qdbus org.kde.LogoutPrompt /LogoutPrompt promptShutDown", "qdbus6 org.kde.LogoutPrompt /LogoutPrompt promptShutDown"),
    "gnome": ("gnome-session-quit --power-off",), "lxqt": ("lxqt-leave",),
}
LOCK = ("xflock4", "cinnamon-screensaver-command --lock", "mate-screensaver-command --lock", "loginctl lock-session")


def desktop_names():
    return os.environ.get("XDG_CURRENT_DESKTOP", "").lower().replace("x-", "").split(":")


def first(commands):
    return next((c for c in commands if shutil.which(c.split()[0])), None)


## Pick the command that belongs to this desktop
def for_desktop(table):
    return next((first(table[n]) for n in desktop_names() if n in table and first(table[n])), None)


## Settings program of this desktop first // Any other one if that is missing
def settings_command():
    mine = {"xfce": SETTINGS[0], "cinnamon": SETTINGS[1], "mate": SETTINGS[2], "gnome": SETTINGS[5], "lxqt": SETTINGS[6]}
    return first([mine[n] for n in desktop_names() if n in mine] + list(SETTINGS))


## Start a program that keeps running after we close
def run(args):
    try:
        subprocess.Popen(args, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, start_new_session=True, cwd=os.path.expanduser("~"))
        return True
    except (OSError, ValueError) as e:
        log("Could not run %s: %s" % (args, e))
        return False


class StartMenu(Flyout):
    WIDTH, HEIGHT = 340, 560

    ## Build the search box, list & bottom buttons
    def __init__(self, app):
        super().__init__("Monitor Monarch start menu")
        self.app = app
        box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=6)
        box.set_border_width(8)
        frame = Gtk.Frame()
        frame.add(box)
        self.add(frame)
        self.search = Gtk.Entry()
        self.search.set_placeholder_text("Type to search")
        self.search.set_icon_from_icon_name(Gtk.EntryIconPosition.PRIMARY, "edit-find-symbolic")
        box.pack_start(self.search, False, False, 0)
        ## Columns // Icon, name, app ID
        self.store = Gtk.ListStore(GdkPixbuf.Pixbuf, str, str)
        self.view = Gtk.TreeView(model=self.store)
        self.view.set_headers_visible(False)
        self.view.set_enable_search(False)
        self.view.set_can_focus(False)
        self.view.set_hover_selection(True)
        self.view.set_activate_on_single_click(True)
        col = Gtk.TreeViewColumn()
        pic, text = Gtk.CellRendererPixbuf(), Gtk.CellRendererText()
        pic.set_padding(6, 5)
        text.set_property("ellipsize", Pango.EllipsizeMode.END)
        col.pack_start(pic, False)
        col.pack_start(text, True)
        col.add_attribute(pic, "pixbuf", 0)
        col.add_attribute(text, "text", 1)
        self.view.append_column(col)
        self.scroll = Gtk.ScrolledWindow()
        self.scroll.set_policy(Gtk.PolicyType.NEVER, Gtk.PolicyType.AUTOMATIC)
        self.scroll.add(self.view)
        box.pack_start(self.scroll, True, True, 0)
        self.none = Gtk.Label(label="No match. Press Enter to run it.")
        self.none.set_no_show_all(True)
        box.pack_start(self.none, False, False, 0)
        row = Gtk.Box(spacing=6)
        config, power = Gtk.Button(label="Settings"), Gtk.Button(label="Power")
        row.pack_start(config, False, False, 0)
        row.pack_end(power, False, False, 0)
        box.pack_end(row, False, False, 0)
        config.set_sensitive(settings_command() is not None)
        config.connect("clicked", lambda *a: self.go(settings_command()))
        power.connect("clicked", self.power_menu)
        self.search.connect("changed", lambda *a: self.filter())
        self.search.connect("activate", lambda *a: self.launch())
        self.view.connect("row-activated", lambda *a: self.launch())
        self.icons, self.menu = {}, None
        self.watch = Gio.AppInfoMonitor.get()
        self.watch.connect("changed", lambda *a: self.reload_soon())
        self.reloading = 0

    ## An app was installed or removed // Read the list again once things are quiet
    def reload_soon(self):
        if self.reloading:
            GLib.source_remove(self.reloading)

        def go():
            self.reloading = 0
            self.app.apps.reload()
            if self.get_visible():
                self.filter()
            return False
        self.reloading = GLib.timeout_add(1500, go)

    ## Place next to the taskbar // Clear the search & take focus // Clicking the button again closes it
    def toggle(self, mon, bar, below):
        if self.get_visible() or self.just_closed():
            self.dismiss()
            return
        room = bar.y - mon.y if not below else mon.bottom - bar.bottom
        height = min(self.HEIGHT, room)
        self.set_size_request(self.WIDTH, height)
        self.search.set_text("")
        self.filter()
        self.show_at(max(mon.x, min(bar.x, mon.right - self.WIDTH)), bar.bottom if below else bar.y - height)
        self.search.grab_focus()

    def dismiss(self):
        ## The power menu takes the focus for a moment // Stay open while it shows
        if self.menu is None or not self.menu.get_visible():
            super().dismiss()

    ## No search = most used first, then A to Z // Search = names that start with it first, then the rest
    def filter(self):
        q = self.search.get_text().strip().casefold()
        uses = {a.get_id(): self.app.settings.int("Launches", a.get_id(), 0) for a in self.app.apps.list}
        if not q:
            top = sorted((a for a in self.app.apps.list if uses[a.get_id()] > 0), key=lambda a: -uses[a.get_id()])[:6]
            shown = top + [a for a in self.app.apps.list if a not in top]
        else:
            def rank(a):
                name = a.get_display_name().casefold()
                return 0 if name.startswith(q) else 1 if " " + q in name else 2 if q in name else 3
            shown = [a for a in self.app.apps.list if q in " ".join([a.get_display_name(), a.get_generic_name() or "", " ".join(a.get_keywords())]).casefold()]
            shown.sort(key=lambda a: (rank(a), -uses[a.get_id()], a.get_display_name().casefold()))
        self.store.clear()
        for a in shown:
            ident = a.get_id()
            if ident not in self.icons:
                self.icons[ident] = load_icon(a.get_icon(), 24)
            self.store.append([self.icons[ident], a.get_display_name(), ident])
        self.none.set_visible(not shown)
        if shown:
            self.view.set_cursor(Gtk.TreePath.new_first(), None, False)
            self.view.scroll_to_cell(Gtk.TreePath.new_first(), None, True, 0, 0)

    ## Launch the selected app & count it // No match = run the text like a Run box
    def launch(self):
        typed = self.search.get_text().strip()
        model, it = self.view.get_selection().get_selected()
        if it is None and len(model):
            it = model.get_iter_first()
        self.dismiss()
        if it is not None:
            ident = model.get_value(it, 2)
            a = self.app.apps.by_id.get(ident)
            if a is not None and launch(a):
                self.app.settings.set("Launches", ident, self.app.settings.int("Launches", ident, 0) + 1)
                self.app.settings.save()
        elif typed:
            self.run_text(typed)

    ## Open a file, folder or address // Otherwise run it as a command
    def run_text(self, typed):
        path = os.path.expanduser(typed)
        try:
            if os.path.exists(path) and (os.path.isdir(path) or not os.access(path, os.X_OK)):
                Gio.AppInfo.launch_default_for_uri(Gio.File.new_for_path(path).get_uri(), None)
            elif "://" in typed:
                Gio.AppInfo.launch_default_for_uri(typed, None)
            else:
                args = shlex.split(path)
                if args and shutil.which(args[0]):
                    run(args)
                else:
                    self.app.say("Could not find \"%s\"." % typed)
        except (GLib.Error, ValueError) as e:
            self.app.say("Could not open \"%s\".\n\n%s" % (typed, getattr(e, "message", e)))

    ## Arrows & page keys move the selection while typing stays in the search box
    def on_key(self, widget, e):
        by = {Gdk.KEY_Down: 1, Gdk.KEY_Up: -1, Gdk.KEY_Page_Down: 10, Gdk.KEY_Page_Up: -10}.get(e.keyval)
        if by is None:
            return super().on_key(widget, e)
        if len(self.store):
            path = self.view.get_cursor()[0]
            i = max(0, min(len(self.store) - 1, (path.get_indices()[0] if path else 0) + by))
            self.view.set_cursor(Gtk.TreePath.new_from_indices([i]), None, False)
        return True

    def go(self, command):
        self.dismiss()
        if command:
            run(shlex.split(command))

    def power_menu(self, button):
        self.menu = Gtk.Menu()
        self.menu.attach_to_widget(button, None)
        for label, command in (("Lock", first(LOCK)), ("Sleep", first(("systemctl suspend", "loginctl suspend"))), ("Log out...", for_desktop(LEAVE)), ("Restart or shut down...", for_desktop(POWER))):
            m = Gtk.MenuItem(label=label)
            m.set_sensitive(command is not None)
            m.connect("activate", lambda w, c=command: (self.menu.popdown(), self.go(c)))
            self.menu.append(m)
        self.menu.show_all()
        self.menu.popup_at_widget(button, Gdk.Gravity.NORTH_WEST, Gdk.Gravity.SOUTH_WEST, None)
