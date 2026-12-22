##/##/## Monitor Monarch ##/##/## Linux: Monitors, Settings & Log ##/##/##
#//////////////////////////////////////////////////////////////////////#
    ### Kaska Young
        ### 12/21/26
        ##//##//## Read monitor info // Load & Save settings // Write the log ##//##//##

import os
import sys
import time

VERSION = "1.0"
NAME = "Monitor Monarch"
## Folder that holds the monitor-monarch launcher // Settings stay here so the whole thing is portable
HOME = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
FOLDER = HOME


## Try to write in the program's own folder // Fall back to the user's config folder if it is read only
def find_folder():
    global FOLDER
    test = os.path.join(HOME, ".monitormonarch-write-test")
    try:
        with open(test, "w"):
            pass
        os.remove(test)
        FOLDER = HOME
    except OSError:
        base = os.environ.get("XDG_CONFIG_HOME") or os.path.expanduser("~/.config")
        FOLDER = os.path.join(base, "MonitorMonarch")
        os.makedirs(FOLDER, exist_ok=True)


## Append to a log file // Start over once it gets too big
def log(text):
    try:
        path = os.path.join(FOLDER, "MonitorMonarch.log")
        if os.path.exists(path) and os.path.getsize(path) > 200000:
            os.remove(path)
        with open(path, "a", encoding="utf-8") as f:
            f.write(time.strftime("%Y-%m-%dT%H:%M:%S") + "  " + str(text) + "\n")
    except OSError:
        print(text, file=sys.stderr)


################################ Settings ################################

## Settings file next to the program // Stored as sections of KVPs // Same layout as the Windows version
class Settings:
    ## Sections the settings window must not overwrite // Slideshow position, app launch counts & taskbar pins
    RUNTIME = ("State", "Launches", "Pins")

    def __init__(self):
        self.data = {}

    @staticmethod
    def path():
        return os.path.join(FOLDER, "MonitorMonarch.ini")

    ## Open the settings file // Skip blank lines & comments // Store KVPs by section
    @classmethod
    def load(cls):
        s = cls()
        try:
            with open(cls.path(), encoding="utf-8", errors="surrogateescape") as f:
                lines = f.read().split("\n")
        except OSError:
            return s
        sec = ""
        for raw in lines:
            line = raw.strip()
            if not line or line[0] == ";":
                continue
            if line[0] == "[" and line[-1] == "]":
                sec = line[1:-1]
                continue
            key, eq, value = line.partition("=")
            if eq and key:
                s.set(sec, key.strip(), value.strip())
        return s

    ## Write to a temp file first // Swap it in so a crash can't ruin the settings
    def save(self):
        tmp = self.path() + ".tmp"
        try:
            with open(tmp, "w", encoding="utf-8", errors="surrogateescape") as f:
                f.write(self.dump(lambda sec: True))
            os.replace(tmp, self.path())
        except OSError as e:
            log("Could not save settings: %s" % e)

    ## Turn the chosen sections into text // Also used to compare old & new settings
    def dump(self, pick):
        out = []
        for sec in sorted(k for k in self.data if pick(k)):
            out.append("[%s]" % sec)
            out += ["%s=%s" % kv for kv in sorted(self.data[sec].items())]
            out.append("")
        return "\n".join(out)

    ## Copy settings // Skip the runtime sections unless asked
    def clone(self):
        s = Settings()
        s.copy_from(self, True)
        return s

    def copy_from(self, other, with_runtime):
        for k in list(self.data):
            if with_runtime or k not in self.RUNTIME:
                del self.data[k]
        for k, v in other.data.items():
            if with_runtime or k not in self.RUNTIME:
                self.data[k] = dict(v)

    ## Read a value // Return the default if it is missing or invalid
    def get(self, sec, key, default=""):
        return self.data.get(sec, {}).get(key, default)

    def int(self, sec, key, default):
        try:
            return int(self.get(sec, key, ""))
        except ValueError:
            return default

    def bool(self, sec, key, default):
        return self.int(sec, key, 1 if default else 0) != 0

    ## Store a value // Line breaks would damage the file so replace them
    def set(self, sec, key, value):
        if isinstance(value, bool):
            value = 1 if value else 0
        self.data.setdefault(sec, {})[key] = str(value).replace("\r", " ").replace("\n", " ")


################################ Rectangles & Monitors ################################

## Simple rectangle // All values are real pixels
class Rect:
    __slots__ = ("x", "y", "w", "h")

    def __init__(self, x, y, w, h):
        self.x, self.y, self.w, self.h = x, y, w, h

    @property
    def right(self):
        return self.x + self.w

    @property
    def bottom(self):
        return self.y + self.h

    @property
    def center(self):
        return self.x + self.w // 2, self.y + self.h // 2

    def copy(self):
        return Rect(self.x, self.y, self.w, self.h)

    def tuple(self):
        return self.x, self.y, self.w, self.h

    def contains(self, x, y):
        return self.x <= x < self.right and self.y <= y < self.bottom

    ## Overlapping area in pixels // 0 if they only touch
    def overlap(self, o):
        w = min(self.right, o.right) - max(self.x, o.x)
        h = min(self.bottom, o.bottom) - max(self.y, o.y)
        return w * h if w > 0 and h > 0 else 0

    def __eq__(self, o):
        return isinstance(o, Rect) and self.tuple() == o.tuple()

    def __repr__(self):
        return "Rect%r" % (self.tuple(),)


## One physical monitor // The ID is its connector name such as HDMI-1
class Mon:
    def __init__(self, ident, bounds, primary):
        self.id, self.bounds, self.primary, self.number = ident, bounds, primary, 0

    @property
    def label(self):
        return "Monitor %d%s" % (self.number, " (main)" if self.primary else "")


## Sort from left to right & number them // Make sure exactly one is the main monitor
def number_monitors(mons):
    mons = sorted(mons, key=lambda m: (m.bounds.x, m.bounds.y))
    for i, m in enumerate(mons):
        m.number = i + 1
    main = [m for m in mons if m.primary]
    if mons and not main:
        min(mons, key=lambda m: (abs(m.bounds.x) + abs(m.bounds.y))).primary = True
    for m in main[1:]:
        m.primary = False
    return mons


def main_monitor(mons):
    return next((m for m in mons if m.primary), mons[0])


## Combine all monitors into one big rectangle
def union(rects):
    x, y = min(r.x for r in rects), min(r.y for r in rects)
    return Rect(x, y, max(r.right for r in rects) - x, max(r.bottom for r in rects) - y)


## Find the monitor that shows most of a rectangle // Closest one if it is off screen
def monitor_of(mons, rect):
    best = max(mons, key=lambda m: m.bounds.overlap(rect))
    if best.bounds.overlap(rect) > 0:
        return best
    cx, cy = rect.center
    return min(mons, key=lambda m: (m.bounds.center[0] - cx) ** 2 + (m.bounds.center[1] - cy) ** 2)


## Build a text fingerprint of the setup // Changes when a monitor is added, removed, moved or resized
def signature(mons):
    return ";".join("%s:%d,%d,%d,%d,%d" % ((m.id,) + m.bounds.tuple() + (m.primary,)) for m in mons)


def clamp(v, low, high):
    return low if v < low else high if v > high else v
