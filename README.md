# Controller Mouse (beta)

Use a game controller as a mouse and keyboard on Windows: move the cursor, click, scroll, type and switch apps from the couch.

> **Beta (0.9.0).** Everything works day to day, but expect rough edges. An installer is planned before 1.0.

## Features

- **Mouse control:** smooth cursor movement with precision and boost modes, momentum scrolling, and a slowdown over links and buttons that makes them easier to hit
- **Works with most controllers:** Xbox-compatible (XInput) and generic USB/Bluetooth gamepads (DirectInput), including Switch-style pads
- **Floating keyboard:** type with the controller, with editing shortcuts (undo, redo, cut, copy, paste, select all, tab) and accents (hold A on any key marked with a dot)
- **Quick menu:** hold a button and point the stick to pick an action (screenshot, task view, media keys, and more)
- **Per-app profiles:** different button layouts for different programs (browser, video player and more), switched automatically when the app comes to the front
- **Remap by pressing:** click *Press to change*, press a button and pick its new action
- **Live controller overlay:** a see-through picture of your controller that lights up as you press buttons. Handy for streaming, recording or learning the layout
- **Vibration feedback:** separate patterns for clicks, menus, screen edges and status changes, with adjustable strength (Xbox-compatible mode)
- **Battery and connection status:** shows USB or Bluetooth and the battery level when the controller reports it, and warns you when the battery is low
- **Backup and sharing:** export and import single profiles, or back up all your settings to a file
- **Comfort:** dark and light themes, six accent colors, three text sizes, a guided tour, a system tray icon, start with Windows, and auto-pause in fullscreen games

## Requirements

- Windows 10 or 11
- [Python](https://www.python.org/downloads/) 3.10 or newer. Nothing else: the app uses only the standard library.

## Getting started

1. Plug in your controller, or pair it over Bluetooth.
2. Double-click **`Start Controller Mouse.bat`**, or run:

   ```
   pythonw controller_mouse.py
   ```

3. A short tour walks you through the basics the first time.

Closing the window keeps the app running in the system tray. Right-click the tray icon to quit.

To start hidden in the tray, use `pythonw controller_mouse.py --minimized`.

## Default controls

| Button | Action |
| --- | --- |
| Left stick | Move cursor |
| Right stick | Scroll |
| A | Left click / drag |
| B | Right click |
| X | Floating keyboard |
| Y | Enter |
| LB / RB (hold) | Precision / boost |
| LT / RT | Browser back / forward |
| Back | Switch window |
| Start | Pause / resume mouse mode |
| Left stick press | Middle click |
| Right stick press (hold) | Quick menu |
| D-pad | Arrow keys |

Every button can be changed on the **Buttons** tab, and per app on the **Profiles** tab. On Switch-style pads, A/B and X/Y sit in the Nintendo positions.

## Settings

Settings are saved to `config.json` next to the script. Use **Options → Back up settings…** to keep a copy or move it to another PC.

## Feedback

This is a beta. Please report bugs and ideas in [Issues](../../issues).
