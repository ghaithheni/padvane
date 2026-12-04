# Controller Mouse for Windows (C#)

The native Windows version of Controller Mouse, in progress. It will replace the Python version once it can do everything that one does. Until then, keep using the Python version day to day.

## Status

| Part | State |
| --- | --- |
| Engine: controller reading (XInput and generic pads), mouse, clicks, scrolling, keys, vibration, stray-click filters, per-app profiles, fullscreen auto-pause, admin-window detection | Done |
| Main window and tray | Next |
| Controller keyboard, quick menu, overlays, profiles editor, updater, diagnostics | Planned |
| Installer (Program Files, admin mode, updates) | Last |

Settings are kept in `%LOCALAPPDATA%\ControllerMouse\settings.json`. The first time it runs from inside the project folder, it imports the Python version's `config.json`.

## Requirements

- Windows 10 or 11
- [.NET 10 SDK](https://dotnet.microsoft.com/download) to build

## Try the engine preview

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
  Windows/                      XInput / WinMM controllers, SendInput, foreground window checks
  Native/                       Windows API declarations
src/ControllerMouse.Preview/    console preview of the engine
tests/ControllerMouse.Tests/    unit tests (fake controller and desktop)
```
