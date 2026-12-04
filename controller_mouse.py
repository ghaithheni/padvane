"""
Controller Mouse - use a game controller as a mouse and keyboard on Windows.

Works with Xbox-compatible (XInput) controllers and generic USB/Bluetooth gamepads
(DirectInput). Pure Python standard library, no packages to install.

Run with pythonw (no console):  pythonw controller_mouse.py
Start hidden in the tray:        pythonw controller_mouse.py --minimized
"""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

from cmouse.main import run  # noqa: E402

if __name__ == "__main__":
    run()
