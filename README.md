<p align="center">
  <img src="assets/logo.png" width="128" alt="Padvane logo: a game controller with a mouse pointer">
</p>

<h1 align="center">Padvane</h1>

<p align="center">Use a game controller as a mouse and keyboard on Windows.<br>Browse, watch and type from the couch.</p>

<p align="center">
  <a href="https://github.com/ghaithheni/padvane/releases/latest"><b>Download for Windows</b></a>
</p>

---

## What it does

- **Works with your controller:** Xbox, PlayStation, Switch, 8BitDo and thousands more, over USB or Bluetooth, with their real button names. An unknown controller can be taught by pressing each button once.
- **Smooth cursor:** precision and boost modes, momentum scrolling, and a slowdown over links and buttons that makes them easier to hit
- **Type with the controller:** an on-screen keyboard that follows your Windows keyboard languages, with accents and editing shortcuts
- **Quick menu:** hold the right stick in and point to pick an action, like a screenshot, task view or media keys
- **Per-app profiles:** different buttons for your browser, video player and other apps, switched automatically
- **Stick drift check:** finds out where your sticks rest on their own and suggests the right deadzone, so the cursor never creeps
- **Live overlay:** a see-through picture of your controller that lights up as you press, for streams or learning the buttons
- **Stays out of the way:** pauses itself in fullscreen games, lives in the system tray and can start with Windows

## Install

**From the Microsoft Store** (coming soon; the easiest way: no warnings, automatic updates).

**Or from GitHub:**

1. Download **Padvane-…-setup.exe** from the [latest release](https://github.com/ghaithheni/padvane/releases/latest).
2. Run it. Windows may show "Windows protected your PC" because the installer is new and not yet widely downloaded: choose **More info**, then **Run anyway**.
3. Plug in your controller or pair it over Bluetooth. A short tour shows you the basics.

Requires Windows 10 (version 1809 or later) or Windows 11, 64-bit. Nothing else to install.

The GitHub version checks for new versions about once a day and tells you when one is ready. To update, run the new installer: it recognises the installed version and keeps your settings. To remove Padvane, use **Settings → Apps** in Windows. Both versions are the same app, released together; the Store version can't use admin rights, because Windows doesn't allow it for Store apps.

## Default buttons

| Button | Action |
| --- | --- |
| Left stick | Move the cursor |
| Right stick | Scroll |
| A | Left click (hold to drag) |
| B | Right click |
| X | On-screen keyboard |
| Y | Enter |
| LB / RB (hold) | Precision / boost |
| LT / RT | Back / forward |
| Back / View | Switch windows |
| Start / Menu | Pause or resume |
| Left stick press | Middle click |
| Right stick press (hold) | Quick menu |
| D-pad | Arrow keys |

Change any button on the **Buttons** page, or per app on **Profiles**. On Switch-style controllers, A/B and X/Y follow the Nintendo positions.

## Good to know

- **Steam:** if Steam Input is on for your controller, Steam and Padvane both react to it, causing double clicks or a racing cursor. Padvane warns you; turn Steam Input off for your controller type in **Steam → Settings → Controller**, or close Steam.
- **Admin windows:** Windows stops normal apps from controlling windows that run as administrator, like Task Manager. Turn on **Options → Run with admin rights** to control those too.
- **Something wrong?** **Options → Copy diagnostics** copies your setup and recent log, ready to paste into a [bug report](https://github.com/ghaithheni/padvane/issues/new/choose).

Settings live in `%LOCALAPPDATA%\Padvane`. **Options → Back up settings** saves them to a file you can move to another PC.

## Build it yourself

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```
dotnet run --project src/Padvane.App -c Release    run the app
dotnet test                                        run the tests
./tools/build-release.ps1                          build the installer (needs Inno Setup 6.7+)
./tools/build-store.ps1 [-Register]                build the Microsoft Store package (and try it)
```

```
src/Padvane.Core/      engine, settings, actions (no UI, fully tested)
src/Padvane.App/       the WPF app: window, tray, overlays
src/Padvane.Preview/   console preview of the engine
tests/Padvane.Tests/   unit tests with a fake controller and desktop
installer/             the Inno Setup script and its artwork
store/                 the Store package manifest, artwork, listing text and screenshots
lib/SDL3/              the SDL3 controller library and its licence
assets/logo.png        the logo; tools/make_icon.py and tools/make_art.py build every icon and image from it
```

Releases are built by GitHub Actions: update `<Version>` in `Directory.Build.props` and `CHANGELOG.md`, then push a tag such as `v1.0.0-beta`. The same tag publishes the GitHub release and submits the same version to the Microsoft Store. The Store needs a new version number each time (1.0.0-beta becomes 1.0.0.0), so don't follow a beta with a final release of the same numbers: go from 1.0.0-beta to 1.0.1.

## Licence

Padvane is free and open source under the [MIT licence](LICENSE), and collects no data ([privacy](PRIVACY.md)). It includes [SDL3](https://libsdl.org) (zlib licence) and the [Figtree](https://github.com/erikdkennedy/figtree) font (SIL Open Font Licence).
