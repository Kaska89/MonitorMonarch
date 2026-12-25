# Monitor Monarch

A small, portable multi-monitor tool for Windows 10 and above: a copy of your taskbar on every screen, flexible wallpapers and window hotkeys.
One small exe, no installer, no background service, no network access. There is also a [Linux version](#linux).

## Download

| | Download | Needs |
|---|---|---|
| **Windows** | [MonitorMonarch-Windows.zip](https://github.com/Kaska89/MonitorMonarch/raw/main/downloads/MonitorMonarch-Windows.zip) | Windows 10 or newer, 64-bit |
| **Linux** | [MonitorMonarch-Linux.tar.gz](https://github.com/Kaska89/MonitorMonarch/raw/main/downloads/MonitorMonarch-Linux.tar.gz) | An X11 desktop, Python 3.8+, GTK 3 ([details](#linux)) |

Unpack it anywhere you can write to and run it. There is nothing to install.
The Windows exe is not code-signed, so Windows may show a SmartScreen warning the first time. You can also [build it yourself](#build).

## Windows

Run `MonitorMonarch.exe`. It adds a tray icon; click it for settings. Right-click it to exit, and the extra taskbars go with it.
Windows already includes everything it needs (.NET Framework 4.8 or newer).

**Wallpaper** (off until you choose a mode)
- A different image on each monitor, one image stretched across all of them, or the same image everywhere
- Fill, fit, stretch, center or tile, with a background color
- The preview shows what each monitor is displaying; drag an image to choose which part shows, or drop files and folders onto a monitor
- Slideshow from a folder, with its own interval and order per monitor
- **Rearrange monitors** changes the real monitor layout in Windows, and undoes itself unless you confirm

**Taskbars** on every monitor where Windows has none
- *Exact copy* mirrors your main taskbar live: same apps, order, badges, weather, tray and clock
- *Custom* lets you show window titles, a thinner bar, one monitor's windows only, or hide parts
- Hover for live previews, click to switch or minimize, middle-click for a new window, right-click to move or close
- Start menu that opens on that monitor, with search and most used programs first
- Steps aside for full-screen games and videos

**Default hotkeys** (change them in settings)

| Keys | Action |
|---|---|
| Ctrl+Alt+Right / Left | Move window to next / previous monitor |
| Ctrl+Alt+Numpad 1-9 | Snap to half or quarter; 5 is full screen on/off |
| Ctrl+Alt+Home | Center window |
| Ctrl+Alt+Up | Stretch window across all monitors |
| Ctrl+Alt+Numpad 0 | Dim inactive monitors |

**Command line:** `--hidden` (start without the settings window), `--next` (next wallpaper), `--dim`, `--exit`

## Files

Next to the exe: `MonitorMonarch.ini` (settings), `wallpaper-cache` (the images Windows is showing) and `MonitorMonarch.log` (errors only).
If that folder is read-only, `%APPDATA%\MonitorMonarch` is used. The only registry entry Monitor Monarch adds is the optional start-at-sign-in one.
To remove it: turn that option off, exit, delete the folder.

## Limits

- An exact copy is a live picture of the main taskbar, so it looks slightly softer on a monitor with a different scale.
- On Windows 10, tray icons are read from Explorer's memory because Windows has no API for them. Security software may question it.
- On Windows 11 the taskbar is read through UI Automation. This part has only been tested against a simulated taskbar. Turn off
  "Show my taskbar on all displays" in Windows to use these bars instead, and pick *Custom* if the copy looks wrong. Custom bars have no tray icons there.
- Volume, network, weather and notification panels open on the main monitor.
- Programs run as administrator cannot be moved or closed unless Monitor Monarch is too.
- WebP, HEIC and AVIF images need the matching codec installed in Windows.

## Build

Run `build.cmd`. It uses the C# compiler included with Windows. No SDK or packages are needed.

| File | Contents |
|---|---|
| `src/App.cs` | Startup, tray icon, hotkeys |
| `src/Core.cs` | Monitors, settings file, theme |
| `src/Wallpaper.cs` | Image layout, slideshows, rendering |
| `src/Windows.cs` | Window list, snapping, dimming |
| `src/Bar.cs` | Taskbars |
| `src/Popups.cs` | Previews, hidden icons |
| `src/Calendar.cs` | Calendar |
| `src/MainBar.cs`, `src/Modern.cs` | Reading the main taskbar on Windows 10 and 11 |
| `src/Layout.cs` | Rearranging monitors |
| `src/Tray.cs` | System tray mirroring |
| `src/StartMenu.cs` | Start menu |
| `src/SettingsForm.cs` | Settings window |
| `src/Native.cs` | Windows API declarations |

## Linux

The `linux` folder is a separate version for X11 desktops, written in Python and GTK 3. Nothing to compile:
[download it](https://github.com/Kaska89/MonitorMonarch/raw/main/downloads/MonitorMonarch-Linux.tar.gz), then

```
tar -xzf MonitorMonarch-Linux.tar.gz
./MonitorMonarch/monitor-monarch
```

![The XFCE panel copied to a second monitor](screenshots/linux-exact-copy.jpg)
*Exact copy on XFCE*

If something is missing it prints what to install. On Debian, Ubuntu and Mint that is:

```
sudo apt install python3-gi python3-gi-cairo gir1.2-gtk-3.0 python3-xlib x11-xserver-utils
```

It has the same wallpaper modes, taskbars, start menu, previews, snapping, dimming, monitor rearranging and command line as on Windows.
`--settings` and `--start` open the settings window and the start menu.
Hotkeys use **Super+Alt** instead of Ctrl+Alt, because Linux desktops already use Ctrl+Alt+arrows for workspaces.

### Screenshots

Taken on simulated monitors. Click an image to see it at full size.

![Custom taskbar with window titles](screenshots/linux-custom-taskbars.jpg)
*Custom taskbar on the second monitor*

![Start menu, search, window previews and calendar](screenshots/linux-start-menu-previews.jpg)
*Start menu, search, live window previews and calendar*

![Wallpaper settings](screenshots/linux-settings-wallpaper.png)
*Wallpaper settings, showing what is on each monitor*

![Wallpaper modes](screenshots/linux-wallpaper-modes.jpg)
*A different image on each monitor, one image across all of them, or the same image everywhere*

<details>
<summary>More: settings, rearranging, snapping, stretching, dimming, other desktops</summary>

![Taskbar settings](screenshots/linux-settings-taskbars.png)
*Taskbar settings*

![Hotkey settings](screenshots/linux-settings-hotkeys.png)
*Hotkey settings*

![Rearranging monitors](screenshots/linux-rearranging.jpg)
*Rearranging monitors: while dragging, and after dropping*

![Windows snapped to a half and a quarter](screenshots/linux-snapping.jpg)
*Snapped to the left half and the top right quarter*

![Window stretched across both monitors](screenshots/linux-stretch.jpg)
*Stretched across both monitors*

![Inactive monitor dimmed](screenshots/linux-dimming.jpg)
*Inactive monitor dimmed*

![MATE](screenshots/linux-mate.jpg)
*MATE*

![Cinnamon](screenshots/linux-cinnamon.jpg)
*Cinnamon*

![Openbox](screenshots/linux-openbox.jpg)
*Openbox*

</details>

Wallpaper photos are public domain (CC0): [credits](screenshots/CREDITS.md).

### Supported desktops

| Desktop (X11) | Wallpaper | Taskbars | Tested |
|---|---|---|---|
| XFCE | Yes | Exact copy or custom | Yes |
| MATE | Yes | Exact copy or custom | Yes |
| Cinnamon | Yes | Custom only | Yes |
| Openbox, i3 and similar | Yes | Custom, or a copy of your panel | Openbox |
| KDE Plasma, GNOME on X11 | Yes | KDE: copy or custom. GNOME: custom only | No |
| LXQt, LXDE, Deepin, Enlightenment | No | Copy or custom | No |

Tested on Debian 12 with three simulated monitors, not yet on real hardware or with display scaling above 100%.

- **Wayland is not supported.** It does not let programs place taskbars or move other windows. Choose an X11 (Xorg) session when signing in.
- Clicking an exact copy clicks the real panel, so the mouse jumps there for a moment and menus open on that monitor. Ctrl+right-click opens Monitor Monarch's own menu.
- Exact copies hide when the real panel hides itself.
- Custom taskbars have no tray icons.
- A rearranged monitor layout lasts until you sign out. Use your desktop's display settings to keep it.
- MATE and Cinnamon keep every window on one monitor, so stretching a window only fills the monitor it is on.
- Dimming needs a compositor, which most desktops have on by default.

Settings are kept in `MonitorMonarch.ini` next to `monitor-monarch`, or in `~/.config/MonitorMonarch` if that folder is read-only.

| File | Contents |
|---|---|
| `linux/monitor-monarch` | Launcher, checks what is installed |
| `linux/monarch/app.py` | Startup, tray icon, hotkeys, commands |
| `linux/monarch/core.py` | Monitors, settings file |
| `linux/monarch/x11.py` | Talking to the X server |
| `linux/monarch/wallpaper.py` | Image layout, slideshows, desktop support |
| `linux/monarch/windows.py` | Window list, snapping, dimming |
| `linux/monarch/bar.py` | Taskbars |
| `linux/monarch/popups.py` | Previews, calendar |
| `linux/monarch/startmenu.py` | Start menu |
| `linux/monarch/layout.py` | Rearranging monitors |
| `linux/monarch/settings_window.py` | Settings window |

MIT license.
