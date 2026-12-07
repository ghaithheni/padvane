<div align="center">

<img src="assets/logo.png" width="112" alt="Padvane logo: a game controller with a mouse pointer">

# Padvane

**Your game controller, as a mouse and keyboard for Windows.**<br>
Browse, watch and type from the couch.

<a href="https://apps.microsoft.com/detail/9PG7LQ7NBV3P"><img src="https://get.microsoft.com/images/en-us%20dark.svg" height="40" alt="Get it from Microsoft"></a>
&nbsp;
<a href="https://github.com/ghaithheni/padvane/releases/latest"><img src="https://img.shields.io/badge/Download_for_Windows-3A52E0?style=for-the-badge&logo=github&logoColor=white" height="40" alt="Download for Windows"></a>

[![Latest release](https://img.shields.io/github/v/release/ghaithheni/padvane?include_prereleases&label=version&color=3A52E0)](https://github.com/ghaithheni/padvane/releases)
[![Build](https://img.shields.io/github/actions/workflow/status/ghaithheni/padvane/ci.yml?branch=main&label=build)](https://github.com/ghaithheni/padvane/actions/workflows/ci.yml)
![Windows 10 and 11](https://img.shields.io/badge/Windows-10_%7C_11-3A52E0)
[![MIT licence](https://img.shields.io/badge/licence-MIT-3A52E0)](LICENSE)

<br>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/img/home-dark.png">
  <img src="docs/img/home-light.png" width="860" alt="Padvane's home screen: a picture of the connected controller with what each button does">
</picture>

</div>

<br>

Plug in a controller and the left stick moves the cursor, the right stick scrolls, and A and B click. No setup, no drivers: Padvane recognises your controller and shows you what every button does.

<table>
  <tr>
    <td width="33%" valign="top">
      <h3>🎮 Any controller</h3>
      Xbox, PlayStation, Switch, 8BitDo and thousands more, over USB or Bluetooth, with their real button names. Teach it an unknown one by pressing each button once.
    </td>
    <td width="33%" valign="top">
      <h3>🖱️ A cursor that feels right</h3>
      Precision and boost buttons, momentum scrolling, and a gentle slowdown over links and buttons so they're easy to hit.
    </td>
    <td width="33%" valign="top">
      <h3>⌨️ Type from the couch</h3>
      An on-screen keyboard that follows your Windows languages, with accents and shortcuts like copy, paste and undo.
    </td>
  </tr>
  <tr>
    <td valign="top">
      <h3>🗂️ Per-app profiles</h3>
      Different buttons for your browser and video player, switched automatically when the app comes to the front.
    </td>
    <td valign="top">
      <h3>🎯 Stick drift check</h3>
      Finds where your sticks rest on their own and suggests the right deadzone, so the cursor never creeps.
    </td>
    <td valign="top">
      <h3>🌙 Stays out of the way</h3>
      Pauses itself in fullscreen games, lives in the tray and can start with Windows. Dark and light themes.
    </td>
  </tr>
</table>

<table>
  <tr>
    <td width="33%">
      <picture>
        <source media="(prefers-color-scheme: dark)" srcset="docs/img/drift-dark.png">
        <img src="docs/img/drift-light.png" alt="Stick drift check suggesting a deadzone">
      </picture>
    </td>
    <td width="33%">
      <picture>
        <source media="(prefers-color-scheme: dark)" srcset="docs/img/profiles-dark.png">
        <img src="docs/img/profiles-light.png" alt="A video player profile linked to vlc.exe">
      </picture>
    </td>
    <td width="33%">
      <picture>
        <source media="(prefers-color-scheme: dark)" srcset="docs/img/search-dark.png">
        <img src="docs/img/search-light.png" alt="Searching the settings for 'cursor'">
      </picture>
    </td>
  </tr>
  <tr>
    <td align="center"><sub>Fix stick drift in one click</sub></td>
    <td align="center"><sub>Buttons that change with the app</sub></td>
    <td align="center"><sub>Find any setting with Ctrl+F</sub></td>
  </tr>
</table>

## Install

<table>
  <tr>
    <th width="50%">Microsoft Store <sub>(recommended)</sub></th>
    <th width="50%">GitHub</th>
  </tr>
  <tr>
    <td valign="top">
      <a href="https://apps.microsoft.com/detail/9PG7LQ7NBV3P">Get Padvane from the Microsoft Store</a>, or search for Padvane in the Store app. It installs in one click, without security warnings, and updates itself.
    </td>
    <td valign="top">
      Download <b>Padvane-…-setup.exe</b> from the <a href="https://github.com/ghaithheni/padvane/releases/latest">latest release</a> and run it. Padvane tells you when a new version is out; run the new installer to update, and your settings are kept.
      <br><br>
      Windows may say <i>"Windows protected your PC"</i>, because the installer isn't signed with a paid certificate. Choose <b>More info → Run anyway</b>.
    </td>
  </tr>
</table>

Both are the same app, released together. To check that your download is genuine, compare its SHA-256 fingerprint (listed in the release notes) with `Get-FileHash Padvane-*-setup.exe` in PowerShell. You need Windows 10 (1809 or later) or Windows 11, 64-bit. Nothing else to install.

Then plug in your controller or pair it over Bluetooth: a short tour shows you the basics.

<details>
<summary><b>Default buttons</b></summary>
<br>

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

</details>

<details>
<summary><b>The cursor goes wild or clicks twice</b></summary>
<br>

That's usually Steam: with Steam Input on, Steam moves the mouse with your controller too. Padvane warns you when Steam is running. Turn Steam Input off for your controller type in **Steam → Settings → Controller**, or close Steam while using Padvane.

</details>

<details>
<summary><b>It doesn't work in Task Manager or installers</b></summary>
<br>

Windows stops normal apps from controlling windows that run as administrator. In the GitHub version, turn on **Options → Run with admin rights** to control those too. Windows doesn't allow this for Store apps.

</details>

<details>
<summary><b>Where are my settings?</b></summary>
<br>

In `%LOCALAPPDATA%\Padvane` (the Store version keeps them in its own app folder). **Options → Back up settings** saves them to a file you can move to another PC. Uninstalling asks whether to keep them.

</details>

<details>
<summary><b>Something's wrong</b></summary>
<br>

Open **Options → Copy diagnostics** and paste the result into a [bug report](https://github.com/ghaithheni/padvane/issues/new/choose). Ideas are welcome there too.

</details>

## Support Padvane

Padvane is free, with no ads and no tracking, and it will stay that way. If it makes your couch time easier, you can buy me a coffee. It helps me keep improving it.

<a href="https://ko-fi.com/nova_thegoat"><img src="https://img.shields.io/badge/Ko--fi-Support_Padvane-FF5E5B?style=for-the-badge&logo=kofi&logoColor=white" height="34" alt="Support Padvane on Ko-fi"></a>
&nbsp;
<a href="https://buymeacoffee.com/ghaithheni"><img src="https://img.shields.io/badge/Buy_Me_a_Coffee-Support_Padvane-FFDD00?style=for-the-badge&logo=buymeacoffee&logoColor=black" height="34" alt="Buy me a coffee"></a>
&nbsp;
<a href="https://paypal.me/ghaithheni"><img src="https://img.shields.io/badge/PayPal-Support_Padvane-003087?style=for-the-badge&logo=paypal&logoColor=white" height="34" alt="Support Padvane with PayPal"></a>

Not in a position to give? A star on GitHub, a review on the Store or telling a friend helps just as much.

## Build it yourself

<details>
<summary>For developers: build, test and release</summary>
<br>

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
docs/img/              the screenshots on this page
lib/SDL3/              the SDL3 controller library and its licence
assets/logo.png        the logo; tools/make_icon.py and tools/make_art.py build every icon and image from it
```

Releases are built by GitHub Actions: update `<Version>` in `Directory.Build.props` and `CHANGELOG.md`, then push a tag such as `v1.0.0-beta`. The same tag publishes the GitHub release and submits the same version to the Microsoft Store. The Store needs a new version number each time (1.0.0-beta becomes 1.0.0.0), so don't follow a beta with a final release of the same numbers: go from 1.0.0-beta to 1.0.1.

</details>

## Licence

Free and open source under the [MIT licence](LICENSE). Padvane collects no data ([privacy](PRIVACY.md)). It includes [SDL3](https://libsdl.org) (zlib licence) and the [Figtree](https://github.com/erikdkennedy/figtree) font (SIL Open Font Licence).
