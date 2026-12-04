"""Padvane - use a game controller as a mouse and keyboard on Windows."""
import os
from pathlib import Path

APP_NAME = "Padvane"
OLD_NAMES = ("Controller Mouse",)                # earlier names, still accepted in exported files
APP_ID = "ControllerMouse"                  # internal id (data folder, task and window names): kept so updates keep working
VERSION = "0.10.0-beta"
REPO = "ghaithheni/padvane"          # GitHub repository used for update checks

BASE_DIR = Path(__file__).resolve().parent.parent   # the folder with controller_mouse.py
SCRIPT = BASE_DIR / "controller_mouse.py"           # launcher (used for startup entries)
CONFIG_PATH = BASE_DIR / "config.json"
DATA_DIR = Path(os.environ.get("LOCALAPPDATA", str(BASE_DIR))) / APP_ID
TICK = 1 / 120
