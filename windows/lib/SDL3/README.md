# SDL3

`SDL3.dll` (64-bit Windows) is the unmodified official build of [SDL](https://www.libsdl.org/) 3.4.22, from
`SDL3-3.4.22-win32-x64.zip` on https://github.com/libsdl-org/SDL/releases/tag/release-3.4.22.

- SHA-256: `6cffcf8abea2d0368ac7685e1e9bdf02a4f8d02bc33f623801f5898de70c9aa1`
- Licence: zlib, see `LICENSE.txt` (it must ship next to the app)

Controller Mouse uses it only for game controllers. When it is missing or fails to load, the app falls back to
Windows' own XInput and WinMM controller support.
