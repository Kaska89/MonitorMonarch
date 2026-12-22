##/##/## Monitor Monarch ##/##/## Linux: App Core ##/##/##
#////////////////////////////////////////////////////////#
    ### Kaska Young
        ### 12/21/26
        ##//##//## Start the app // Run the tray icon, bars, wallpapers & hotkeys // Clean up on exit ##//##//##

import os
import signal
import socket
import struct
import sys

import gi
gi.require_version("Gdk", "3.0")
gi.require_version("Gtk", "3.0")
from gi.repository import Gdk, GLib, Gtk

from Xlib import X

from . import core
from .bar import Bars
from .core import Settings, log, monitor_of, signature
from .popups import Theme
from .startmenu import StartMenu
from .wallpaper import Engine, WallSpec
from .windows import Apps, Dimmer, Tracker, WinOps, launch
from .x11 import GONE, XServer, ignore_gtk_errors

COMMANDS = ("--hidden", "--settings", "--next", "--dim", "--start", "--exit")


## One hotkey action // ID, label, default keys & what to run
class Action:
    def __init__(self, ident, label, default, run):
        self.id, self.label, self.default, self.run = ident, label, default, run


################################ Single Copy ################################

## Only one copy may run per user & screen // Later copies send their command to the first one
class Door:
    def __init__(self):
        screen = os.environ.get("DISPLAY", "").split(".")[0]
        self.name = "\0monitor-monarch-%d-%s" % (os.getuid(), screen)
        self.sock = socket.socket(socket.AF_UNIX, socket.SOCK_DGRAM)

    ## Return True if we are the first copy
    def first(self):
        try:
            self.sock.bind(self.name)
        except OSError:
            return False
        self.sock.setsockopt(socket.SOL_SOCKET, socket.SO_PASSCRED, 1)
        self.sock.setblocking(False)
        return True

    def send(self, command):
        self.sock.sendto(command.encode(), self.name)

    ## Read a command // Ignore other users
    def read(self):
        try:
            data, extra = self.sock.recvmsg(100, socket.CMSG_SPACE(12))[:2]
        except OSError:
            return ""
        for level, kind, cred in extra:
            if level == socket.SOL_SOCKET and kind == socket.SCM_CREDENTIALS and struct.unpack("3i", cred[:12])[1] == os.getuid():
                return data.decode("ascii", "replace")
        return ""


################################ App ################################

## Own everything that runs // Tray icon, bars, wallpapers, hotkeys & dimming
class App:
    def __init__(self, door, show):
        self.settings = Settings.load()
        self.xs = XServer()
        self.scale = Gdk.Display.get_default().get_monitor(0).get_scale_factor()
        icon = os.path.join(core.HOME, "monitor-monarch.png")
        self.icon_file = icon if os.path.exists(icon) else None
        self.failed_hotkeys, self.dimmer, self.window, self.start, self.settling = [], None, None, None, 0
        Theme.load()
        self.apps = Apps()
        self.tracker = Tracker(self.xs, self.apps)
        self.ops = WinOps(self.xs, self.tracker)
        self.wallpapers = Engine(self.settings, self.xs)
        self.bars = Bars(self)
        ops, step, snap = self.ops, self.ops.step, self.ops.snap
        spots = ("bottom left quarter", "bottom half", "bottom right quarter", "left half", "full screen on/off", "right half", "top left quarter", "top half", "top right quarter")
        self.actions = [
            Action("NextMonitor", "Move window to next monitor", "Super+Alt+Right", lambda: step(1)),
            Action("PrevMonitor", "Move window to previous monitor", "Super+Alt+Left", lambda: step(-1)),
            Action("Center", "Center window on its monitor", "Super+Alt+Home", ops.center),
            Action("SpanAll", "Stretch window across all monitors", "Super+Alt+Up", ops.span_all),
            Action("Dim", "Dim inactive monitors on/off", "Super+Alt+KP_0", self.toggle_dim),
            Action("NextWallpaper", "Next slideshow image", "", self.wallpapers.next),
            Action("StartMenu", "Open the start menu on the monitor in use", "", self.start_here),
            Action("OpenSettings", "Open Monitor Monarch settings", "", self.show_settings),
        ] + [Action("Snap%d" % (i + 1), "Snap: " + s, "Super+Alt+KP_%d" % (i + 1), lambda n=i + 1: snap(n)) for i, s in enumerate(spots)]

        self.xs.on(X.KeyPress, self.xs.key_event)
        self.xs.on(X.MappingNotify, lambda e: self.keyboard_changed(e))
        self.register_hotkeys()
        self.layout = signature(self.xs.monitors())
        screen = Gdk.Screen.get_default()
        screen.connect("monitors-changed", lambda *a: self.settle())
        screen.connect("size-changed", lambda *a: self.settle())
        screen.connect("composited-changed", lambda *a: self.composite_changed())
        Gtk.Settings.get_default().connect("notify::gtk-theme-name", lambda *a: self.theme_changed())
        GLib.io_add_watch(door.sock.fileno(), GLib.PRIORITY_DEFAULT, GLib.IO_IN, lambda *a: self.command(door.read()) or True)
        for s in (signal.SIGINT, signal.SIGTERM, signal.SIGHUP):
            GLib.unix_signal_add(GLib.PRIORITY_DEFAULT, s, self.quit)
        self.xs.start()
        self.bars.rebuild()
        self.make_tray()
        GLib.timeout_add_seconds(5, self.wallpapers.tick)
        self.wallpapers.apply()
        if self.runs_at_startup():
            self.set_startup(True)  # refresh the path in case the folder was moved
        if show:
            self.show_settings()

    ## Tray icon // Left click opens settings // Right click shows the menu
    def make_tray(self):
        self.tray = Gtk.StatusIcon()
        if self.icon_file:
            self.tray.set_from_file(self.icon_file)
        else:
            self.tray.set_from_icon_name("video-display")
        self.tray.set_title(core.NAME)
        self.tray.set_tooltip_text(core.NAME)
        self.tray.connect("activate", lambda *a: self.show_settings())
        self.tray.connect("popup-menu", self.tray_menu)

    def tray_menu(self, icon, button, when):
        self.menu = Gtk.Menu()

        def add(text, run=None):
            m = Gtk.SeparatorMenuItem() if text == "-" else Gtk.MenuItem(label=text)
            if run:
                m.connect("activate", lambda *a: run())
            self.menu.append(m)
        self.fill_menu(add)
        self.menu.show_all()
        self.menu.popup(None, None, Gtk.StatusIcon.position_menu, icon, button, when)

    ## Items shared by the tray & taskbar menus
    def fill_menu(self, add):
        add("Monitor Monarch settings...", self.show_settings)
        if any(w.is_folder for w in self.slides()):
            add("Next slideshow image", self.wallpapers.next)
        add("Dim inactive monitors" if self.dimmer is None else "Stop dimming", self.toggle_dim)
        add("-")
        add("Exit Monitor Monarch", self.quit)

    def slides(self):
        return [WallSpec(self.settings, s) for s in self.wallpapers.sections()]

    def command(self, c):
        run = {"--settings": self.show_settings, "--next": self.wallpapers.next, "--dim": self.toggle_dim, "--start": self.start_here, "--exit": self.quit}.get(c)
        if run:
            GLib.idle_add(lambda: run() and False)

    ################################ Changes ################################

    ## Wait until the monitors are done changing // Then compare with the last known setup
    def settle(self):
        if self.settling:
            GLib.source_remove(self.settling)
        self.settling = GLib.timeout_add(1200, self.check_layout)

    def check_layout(self):
        self.settling = 0
        now = signature(self.xs.monitors())
        if now != self.layout:
            self.layout = now
            for w in self.tracker.known:
                self.tracker.dirty.add(w)
            self.tracker.refresh()
            self.bars.rebuild()
            self.wallpapers.apply()
            if self.dimmer is not None:
                self.toggle_dim()
                self.toggle_dim()
            if self.window is not None:
                self.window.monitors_changed()
        return False

    def theme_changed(self):
        Theme.load()
        for w in self.tracker.known.values():
            w.icons = {}
        for b in self.bars.bars:
            b.queue_draw()

    ## See through windows stop working without a compositor // Never leave monitors black
    def composite_changed(self):
        if self.dimmer is not None and not Gdk.Screen.get_default().is_composited():
            self.toggle_dim()
        self.bars.rebuild()

    ## The keyboard layout changed // Keys may have moved so reserve them again
    def keyboard_changed(self, e):
        self.xs.ev.refresh_keyboard_mapping(e)
        self.xs.d.refresh_keyboard_mapping(e)
        if self.window is None or not isinstance(self.window.get_focus(), Gtk.Entry):
            self.register_hotkeys()

    ################################ Hotkeys & Dimming ################################

    ## Get the user's keys for an action // Release or register all hotkeys // Remember the ones another app already uses
    def hotkey_of(self, settings, a):
        return settings.get("Hotkeys", a.id, a.default)

    def release_hotkeys(self):
        self.xs.ungrab_all()

    def register_hotkeys(self):
        self.release_hotkeys()
        self.failed_hotkeys = []
        for a in self.actions:
            keys = self.hotkey_of(self.settings, a)
            if keys and not self.xs.grab(keys, a.run):
                self.failed_hotkeys.append(keys)
        self.xs.follow_active(self.tracker.active)
        if self.failed_hotkeys:
            log("Hotkeys already in use: " + ", ".join(self.failed_hotkeys))

    ## Turn dimming on or off
    def toggle_dim(self):
        if self.dimmer is not None:
            self.dimmer.close()
            self.dimmer = None
        elif Gdk.Screen.get_default().is_composited():
            self.dimmer = Dimmer(self.xs, self.tracker, core.clamp(self.settings.int("General", "Dim", 60), 10, 95), self.scale)
        else:
            self.say("Dimming needs a compositor. Turn on window transparency or compositing in your desktop's settings.")

    ################################ Taskbar Actions ################################

    ## Pinned apps // Stored as numbered entries so the order stays
    def pins(self):
        p = self.settings.data.get("Pins", {})
        return [p[k] for k in sorted(p, key=lambda k: int(k) if k.isdigit() else 0) if p[k]]

    def pin(self, ident, on):
        now = [p for p in self.pins() if p != ident] + ([ident] if on else [])
        self.settings.data["Pins"] = {str(i + 1): p for i, p in enumerate(now)}
        self.settings.save()
        self.bars.rebuild()

    ## Use the app's own "new window" entry if it has one
    def new_window(self, item):
        if item.app is None:
            return
        extra = next((a for a in ("new-window", "NewWindow") if a in item.app.list_actions()), None)
        if item.wins and extra:
            item.app.launch_action(extra, Gdk.Display.get_default().get_app_launch_context())
        else:
            launch(item.app)

    ## Open or close the start menu
    def toggle_start(self, mon, bar, below):
        if self.start is None:
            self.start = StartMenu(self)
        b, u = mon.bounds, self.scale
        self.start.toggle(core.Rect(b.x // u, b.y // u, b.w // u, b.h // u), bar, below)

    ## Open it on the monitor in use // Next to a taskbar if there is one
    def start_here(self):
        mons, xid, u = self.xs.monitors(), self.xs.active(), self.scale
        try:
            m = monitor_of(mons, self.xs.visible_rect(xid)) if xid else core.main_monitor(mons)
        except GONE:
            m = core.main_monitor(mons)
        a = self.xs.work_area(m)
        self.toggle_start(m, core.Rect(a.x // u, a.bottom // u, a.w // u, 0), False)

    ################################ Startup, Settings & Exit ################################

    ## Startup entry for this user // Works on every desktop
    @staticmethod
    def startup_file():
        return os.path.join(os.environ.get("XDG_CONFIG_HOME") or os.path.expanduser("~/.config"), "autostart", "monitor-monarch.desktop")

    def runs_at_startup(self):
        return os.path.exists(self.startup_file())

    ## Add or remove the startup entry // Return a message if it fails
    def set_startup(self, on):
        try:
            if not on:
                if self.runs_at_startup():
                    os.remove(self.startup_file())
                return None
            path = os.path.join(core.HOME, "monitor-monarch")
            for c in "\\\"`$":
                path = path.replace(c, "\\" + c)
            path = path.replace("\\", "\\\\").replace("%", "%%")
            os.makedirs(os.path.dirname(self.startup_file()), exist_ok=True)
            with open(self.startup_file(), "w", encoding="utf-8") as f:
                f.write("[Desktop Entry]\nType=Application\nName=Monitor Monarch\nComment=Multi-monitor taskbars, wallpapers and window tools\n"
                        "Exec=\"%s\" --hidden\nIcon=%s\nTerminal=false\n" % (path, (self.icon_file or "video-display").replace("\\", "\\\\")))
            return None
        except OSError as e:
            log("Startup entry: %s" % e)
            return "Could not change the startup entry: %s" % e.strerror

    ## Open settings or bring the open window to the front
    def show_settings(self):
        from .settings_window import SettingsWindow
        if self.window is None:
            self.window = SettingsWindow(self)
            self.window.show_all()
        self.window.present()

    def settings_closed(self):
        self.window = None
        self.register_hotkeys()

    ## Take over the edited settings // Save // Compare old & new // Refresh only what changed
    def accept(self, draft):
        old = self.settings.clone()
        self.settings.copy_from(draft, False)
        self.settings.save()

        def differs(pick):
            return old.dump(pick) != self.settings.dump(pick)
        if differs(lambda s: s.startswith("Wall")):
            self.wallpapers.apply()
        if differs(lambda s: s == "Taskbar"):
            self.bars.rebuild()
        if differs(lambda s: s == "General") and self.dimmer is not None:
            self.toggle_dim()
            self.toggle_dim()
        self.register_hotkeys()

    def say(self, text):
        d = Gtk.MessageDialog(message_type=Gtk.MessageType.INFO, buttons=Gtk.ButtonsType.OK, text=core.NAME)
        d.format_secondary_text(text)
        d.connect("response", lambda *a: d.destroy())
        d.show()
        d.present()

    ## Stop everything in order // Give the screen space back
    def quit(self):
        if self.window is not None:
            self.window.destroy()
        if self.dimmer is not None:
            self.toggle_dim()
        self.bars.close()
        self.release_hotkeys()
        self.tray.set_visible(False)
        Gdk.Display.get_default().sync()
        Gtk.main_quit()
        return False


################################ Entry Point ################################

## Tell the user in a window & the terminal why we can't start
def refuse(text):
    print(core.NAME + ": " + text, file=sys.stderr)
    if Gtk.init_check(sys.argv)[0]:
        d = Gtk.MessageDialog(message_type=Gtk.MessageType.ERROR, buttons=Gtk.ButtonsType.CLOSE, text=core.NAME)
        d.format_secondary_text(text)
        d.run()
        d.destroy()
    return 1


## Read the command // Pass it to the running copy if there is one // Otherwise start up
def main(args):
    if args and args[0] in ("--help", "-h"):
        print("Usage: monitor-monarch [%s]" % " | ".join(COMMANDS))
        return 0
    if args and args[0] not in COMMANDS:
        print("Unknown option: %s\nUsage: monitor-monarch [%s]" % (args[0], " | ".join(COMMANDS)), file=sys.stderr)
        return 2
    cmd = args[0] if args else "--settings"
    if os.environ.get("XDG_SESSION_TYPE", "").lower() == "wayland" or os.environ.get("WAYLAND_DISPLAY"):
        return refuse("This is a Wayland session, which does not let programs like this one manage taskbars and windows. Sign out and choose an X11 (Xorg) session instead.")
    if not Gtk.init_check(sys.argv)[0]:
        return refuse("No X11 display found.")
    core.find_folder()
    door = Door()
    if not door.first():
        if cmd != "--hidden":
            door.send(cmd)
        return 0
    if cmd == "--exit":
        return 0
    ignore_gtk_errors()

    ## Log every error, start & normal close // A start with no close before it means something ended the program from outside
    def oops(kind, value, trace):
        import traceback
        log("Error: " + "".join(traceback.format_exception(kind, value, trace)))
    sys.excepthook = oops
    log("Started")
    app = App(door, cmd == "--settings")
    if cmd in ("--next", "--dim", "--start"):
        app.command(cmd)
    Gtk.main()
    log("Closed normally")
    return 0
