# Monitor Monarch

A small, portable multi-monitor tool for Windows 10 and above: a copy of your taskbar on every screen, flexible wallpapers and window hotkeys.
One small exe, no installer, no background service, no network access.

## Use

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
| `src/Popups.cs` | Previews, hidden icons, calendar |
| `src/MainBar.cs`, `src/Modern.cs` | Reading the main taskbar on Windows 10 and 11 |
| `src/Layout.cs` | Rearranging monitors |
| `src/Tray.cs` | System tray mirroring |
| `src/StartMenu.cs` | Start menu |
| `src/SettingsForm.cs` | Settings window |
| `src/Native.cs` | Windows API declarations |

MIT license.
