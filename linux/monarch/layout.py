##/##/## Monitor Monarch ##/##/## Linux: Monitor Layout ##/##/##
#////////////////////////////////////////////////////////////#
    ### Kaska Young
        ### 12/21/26
        ##//##//## Rearrange the real monitor layout // Undo if it goes wrong ##//##//##

import shutil
import subprocess

from .core import Rect, clamp, log, main_monitor

MIN_TOUCH = 100  # monitors must share at least this much edge or the mouse can't cross


## Snap to a nearby top, bottom or middle line of a neighbor
def snap(pos, size, other_pos, other_size):
    for t in (other_pos, other_pos + other_size - size, other_pos + (other_size - size) // 2):
        if abs(pos - t) < 60:
            return t
    return pos


def touches(a, b):
    x = min(a.right, b.right) - max(a.x, b.x)
    y = min(a.bottom, b.bottom) - max(a.y, b.y)
    return (x == 0 and y > 0) or (y == 0 and x > 0)


## Try all 4 sides of every monitor // Drop spots that overlap // Return the closest one
def attach(r, to):
    spots = []
    for o in to:
        y = clamp(snap(r.y, r.h, o.y, o.h), o.y - r.h + MIN_TOUCH, o.bottom - MIN_TOUCH)
        x = clamp(snap(r.x, r.w, o.x, o.w), o.x - r.w + MIN_TOUCH, o.right - MIN_TOUCH)
        spots += [Rect(o.x - r.w, y, r.w, r.h), Rect(o.right, y, r.w, r.h),
                  Rect(x, o.y - r.h, r.w, r.h), Rect(x, o.bottom, r.w, r.h)]
    free = [s for s in spots if not any(o.overlap(s) for o in to)]
    return min(free, key=lambda s: (s.x - r.x) ** 2 + (s.y - r.y) ** 2)


## Tidy up after a drop // Monitors may not overlap or leave gaps // Top left ends at 0,0 since X11 requires it
def settle(mons, moved, before):
    others = [m for m in mons if m is not moved]
    if not others:
        moved.bounds.x = moved.bounds.y = 0
        return
    start = sorted([m.bounds for m in others] + [before], key=lambda r: r.x)
    row = all(b.x >= a.right for a, b in zip(start, start[1:]))
    mid = moved.bounds.y + moved.bounds.h // 2

    if row and min(m.bounds.y for m in others) < mid < max(m.bounds.bottom for m in others):
        ## Side by side // Sort by center // Pack from left to right // Keep each height offset
        sideways = abs(moved.bounds.y - before.y) < moved.bounds.h * 0.15
        if sideways:
            moved.bounds.y = before.y
        prev, x = None, 0
        for m in sorted(mons, key=lambda m: m.bounds.x + m.bounds.w // 2):
            if prev is not None:
                if m is moved and not sideways:
                    m.bounds.y = snap(m.bounds.y, m.bounds.h, prev.y, prev.h)
                m.bounds.y = clamp(m.bounds.y, prev.y - m.bounds.h + MIN_TOUCH, prev.bottom - MIN_TOUCH)
            m.bounds.x = x
            x += m.bounds.w
            prev = m.bounds
    else:
        ## Stacked or mixed // Attach the dropped monitor to the closest free edge
        moved.bounds = attach(moved.bounds, [m.bounds for m in others])

    ## Start from the main monitor // Pull in any monitor left on its own
    done = [main_monitor(mons)]
    left = [m for m in mons if m is not done[0]]
    while left:
        placed = [d.bounds for d in done]
        nxt = next((m for m in left if any(touches(d, m.bounds) for d in placed)
                    and not any(d.overlap(m.bounds) for d in placed)), None)
        if nxt is None:
            nxt = left[0]
            nxt.bounds = attach(nxt.bounds, placed)
        done.append(nxt)
        left.remove(nxt)
    x0, y0 = min(m.bounds.x for m in mons), min(m.bounds.y for m in mons)
    for m in mons:
        m.bounds.x -= x0
        m.bounds.y -= y0


def spots(mons):
    return [(m.id, m.bounds.x, m.bounds.y) for m in mons]


def available():
    return shutil.which("xrandr") is not None


## Move all monitors in one go with xrandr // Return an error text, or None if it worked
def apply(places):
    args = ["xrandr"]
    for name, x, y in places:
        args += ["--output", name, "--pos", "%dx%d" % (x, y)]
    try:
        r = subprocess.run(args, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, timeout=15)
    except (OSError, subprocess.SubprocessError) as e:
        log("Layout: %s" % e)
        return str(e)
    if r.returncode != 0:
        text = r.stdout.decode("utf-8", "replace").strip()
        log("Layout refused: " + text)
        return text or "xrandr failed"
    return None
