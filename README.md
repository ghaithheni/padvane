# Padvane (beta)

Use a game controller as a mouse and keyboard on Windows: move the cursor, click, scroll, type and switch apps from the couch.

> **Beta (0.10.0).** Everything works day to day, but expect rough edges. An installer is planned before 1.0.

> **Coming next:** a native Windows version written in C#, in the [`windows`](windows) folder. It will replace this Python version once it can do everything this one does. It already supports thousands of controller models (Xbox, PlayStation, Switch, 8BitDo and more) and can learn unknown ones.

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
- **Admin rights (optional):** Windows blocks normal apps from controlling windows that run as administrator (Task Manager, installers). Turn on **Options → Run with admin rights** to control every window; you confirm it once
- **Steam check:** warns you when Steam is running, because Steam Input can move the mouse at the same time and cause double clicks or a cursor that's too fast
- **Updates:** checks GitHub for a new version about once a day and installs it when you say so. Your settings and profiles are kept and the previous version is backed up
- **Diagnostics:** **Options → Copy diagnostics** puts your setup and the app's recent log on the clipboard, ready to paste into a bug report

## Requirements

- Windows 10 or 11
- [Python](https://www.python.org/downloads/) 3.10 or newer. Nothing else: the app uses only the standard library.

## Getting started

1. Plug in your controller, or pair it over Bluetooth.
2. Double-click **`Start Padvane.bat`**, or run:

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

The log file and update backups are in `%LOCALAPPDATA%\ControllerMouse` (**Options → Open log folder**).

## Steam

If Steam is running with Steam Input on for your controller, both Steam and Padvane react to it. In Steam, open **Settings → Controller** and turn off Steam Input for your controller type (or close Steam while using Padvane).

## Project layout

```
controller_mouse.py      launcher
cmouse/
  main.py                start-up, single instance, admin hand-over
  engine.py              reads the controller and drives the mouse and keyboard
  pads.py                XInput and DirectInput controllers, vibration
  win32.py               Windows API bindings
  config.py              settings and profile files
  actions.py             the action list and default layouts
  system.py              start with Windows, admin rights, Steam detection
  updater.py             update check and install
  diagnostics.py         log file and diagnostics report
  tray.py, icons.py      system tray
  ui/                    the window, floating keyboard, overlays and tour
tests/                   unit tests
```

## Running the tests

```
python -m unittest discover -s tests
```

The tests also run on every push (GitHub Actions, Windows, Python 3.10 to 3.14).

## Feedback

This is a beta. Please report bugs and ideas in [Issues](../../issues), and include the text from **Options → Copy diagnostics**.
