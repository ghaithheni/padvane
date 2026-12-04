# Controller Mouse for Windows (C#)

The native Windows version of Controller Mouse, in progress. It will replace the Python version once it can do everything that one does. Until then, keep using the Python version day to day.

## Status

| Part | State |
| --- | --- |
| Engine: controller reading (XInput and generic pads), mouse, clicks, scrolling, keys, vibration, stray-click filters, per-app profiles, fullscreen auto-pause, admin-window detection | Done |
| Main window (movement, buttons, controller, appearance, options), tray icon and menu, notifications, single instance, start with Windows, crash logging | Done |
| Wide controller support through SDL3 (Xbox, PlayStation, Switch, 8BitDo and thousands more, with their real button names), "press each button" setup for unknown controllers, "controller not detected" help with copyable details | Done |
| Controller keyboard (accents, shortcuts, drag to move), quick menu, find-cursor ring, precision crosshair | Done |
| Quick menu and profiles editors, controller overlay, admin mode, Steam warning, updater, first-run tour | Next |
| Installer (Program Files, admin mode, updates) | Last |

Settings are kept in `%LOCALAPPDATA%\ControllerMouse\settings.json`. The first time it runs from inside the project folder, it imports the Python version's `config.json`.

## Requirements

- Windows 10 or 11
- [.NET 10 SDK](https://dotnet.microsoft.com/download) to build

## Run it

Quit the Python version from its tray icon first (only one copy can run at a time).

```
cd windows
dotnet run --project src/ControllerMouse.App -c Release
```

## Engine preview (console)

Quit the Python version from its tray icon first. The preview refuses to start while it runs, so the two never move the mouse at the same time.

```
cd windows
dotnet run --project src/ControllerMouse.Preview -c Release
```

It uses your settings. The controller keyboard and quick menu aren't in the preview yet. Press Enter in the console to stop.

## Tests

```
cd windows
dotnet test
```

## Layout

```
src/ControllerMouse.Core/       engine, settings, actions, filters (testable, no UI)
  Windows/                      SDL3 controllers (XInput / WinMM fallback), SendInput, foreground window checks
  Native/                       Windows API declarations
src/ControllerMouse.App/        the WPF app: window, tray, notifications
src/ControllerMouse.Preview/    console preview of the engine
tests/ControllerMouse.Tests/    unit tests (fake controller and desktop)
lib/SDL3/                       the official SDL3 library and its licence (see lib/SDL3/README.md)
```
