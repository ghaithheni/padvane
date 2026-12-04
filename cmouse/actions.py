"""Everything a button can do, the default layouts and how buttons are named."""



# =====================================================================
#  Actions and default button layouts
# =====================================================================
ACTIONS = [
    ("none", "-  Nothing"),
    ("left_click", "Left click / drag"),
    ("right_click", "Right click"),
    ("middle_click", "Middle click"),
    ("double_click", "Double click"),
    ("precision", "Precision - slow cursor (hold)"),
    ("boost", "Boost - fast cursor (hold)"),
    ("toggle", "Pause / resume mouse mode"),
    ("keyboard", "Controller keyboard (toggle)"),
    ("osk", "Windows on-screen keyboard"),
    ("radial_menu", "Quick menu (hold, point stick)"),
    ("find_cursor", "Find cursor (highlight it)"),
    ("enter", "Enter"),
    ("escape", "Escape"),
    ("backspace", "Backspace"),
    ("space", "Space"),
    ("tab", "Tab"),
    ("up", "Arrow up"),
    ("down", "Arrow down"),
    ("left", "Arrow left"),
    ("right", "Arrow right"),
    ("alt_tab", "Switch window (Alt+Tab)"),
    ("task_view", "Task view (Win+Tab)"),
    ("start_menu", "Start menu"),
    ("show_desktop", "Show desktop (Win+D)"),
    ("close_window", "Close window (Alt+F4)"),
    ("browser_back", "Back (browser)"),
    ("browser_forward", "Forward (browser)"),
    ("new_tab", "New tab (Ctrl+T)"),
    ("close_tab", "Close tab (Ctrl+W)"),
    ("reopen_tab", "Reopen closed tab (Ctrl+Shift+T)"),
    ("next_tab", "Next tab (Ctrl+Tab)"),
    ("prev_tab", "Previous tab (Ctrl+Shift+Tab)"),
    ("refresh", "Refresh (F5)"),
    ("fullscreen", "Fullscreen (F11)"),
    ("f_key", "F key (fullscreen in video players)"),
    ("zoom_in", "Zoom in (Ctrl +)"),
    ("zoom_out", "Zoom out (Ctrl -)"),
    ("copy", "Copy (Ctrl+C)"),
    ("paste", "Paste (Ctrl+V)"),
    ("undo", "Undo (Ctrl+Z)"),
    ("screenshot", "Screenshot (Win+Shift+S)"),
    ("play_pause", "Media play / pause"),
    ("next_track", "Media next track"),
    ("prev_track", "Media previous track"),
    ("vol_up", "Volume up"),
    ("vol_down", "Volume down"),
    ("mute", "Mute"),
]
ACTION_LABEL = dict(ACTIONS)
LABEL_ACTION = {v: k for k, v in ACTIONS}
HOLD_ACTIONS = {"precision", "boost", "radial_menu"}
ONE_SHOT_ACTIONS = [(k, v) for k, v in ACTIONS if k not in HOLD_ACTIONS]

# Segoe Fluent Icons / MDL2 glyphs for the quick menu
ACTION_GLYPH = {
    "keyboard": "", "osk": "", "start_menu": "", "task_view": "", "show_desktop": "",
    "screenshot": "", "close_window": "", "play_pause": "", "mute": "",
    "vol_up": "", "vol_down": "", "next_track": "", "prev_track": "",
    "copy": "", "paste": "", "undo": "", "browser_back": "",
    "browser_forward": "", "enter": "", "escape": "", "find_cursor": "",
    "toggle": "", "alt_tab": "", "zoom_in": "", "zoom_out": "",
    "left_click": "", "right_click": "", "middle_click": "", "double_click": "",
    "backspace": "", "space": "", "tab": "",
    "up": "", "down": "", "left": "", "right": "", "none": "",
    "new_tab": "", "close_tab": "", "reopen_tab": "", "next_tab": "",
    "prev_tab": "", "refresh": "", "fullscreen": "", "f_key": "",
}

# Starting points for per-app profiles (button overrides on top of your normal layout)
PROFILE_TEMPLATES = {
    "Browser": {
        "apps": ["chrome.exe", "msedge.exe", "firefox.exe", "opera.exe", "brave.exe", "vivaldi.exe"],
        "buttons": {
            "generic": {"7": "prev_tab", "8": "next_tab", "3": "new_tab", "9": "close_tab"},
            "xinput": {"LT": "prev_tab", "RT": "next_tab", "Y": "new_tab", "Back": "close_tab"},
        },
    },
    "Video player": {
        "apps": ["vlc.exe", "mpc-hc64.exe", "mpc-hc.exe", "mpc-be64.exe", "potplayermini64.exe",
                 "wmplayer.exe", "video.ui.exe", "microsoft.media.player.exe"],
        "buttons": {
            "generic": {"3": "play_pause", "Up": "vol_up", "Down": "vol_down", "7": "prev_track",
                        "8": "next_track", "9": "f_key"},
            "xinput": {"Y": "play_pause", "Up": "vol_up", "Down": "vol_down", "LT": "prev_track",
                       "RT": "next_track", "Back": "f_key"},
        },
    },
    "Blank": {"apps": [], "buttons": {"generic": {}, "xinput": {}}},
}
SAME_AS_DEFAULT = "inherit"
RADIAL_SLOTS = ["Top", "Top-right", "Right", "Bottom-right", "Bottom", "Bottom-left", "Left", "Top-left"]
DEFAULT_RADIAL = ["keyboard", "start_menu", "task_view", "show_desktop",
                  "screenshot", "close_window", "play_pause", "mute"]

DEFAULT_MAPPINGS = {
    "xinput": {
        "A": "left_click", "B": "right_click", "X": "keyboard", "Y": "enter",
        "LB": "precision", "RB": "boost", "LT": "browser_back", "RT": "browser_forward",
        "Back": "alt_tab", "Start": "toggle", "LS": "middle_click", "RS": "radial_menu",
        "Up": "up", "Down": "down", "Left": "left", "Right": "right",
    },
    "generic": {
        "2": "left_click", "1": "right_click", "4": "keyboard", "3": "enter",
        "5": "precision", "6": "boost", "7": "browser_back", "8": "browser_forward",
        "9": "alt_tab", "10": "toggle", "11": "middle_click", "12": "find_cursor",
        "13": "radial_menu", "14": "screenshot",
        "Up": "up", "Down": "down", "Left": "left", "Right": "right",
    },
}

XINPUT_LABELS = {
    "A": "A", "B": "B", "X": "X", "Y": "Y", "LB": "LB  (left bumper)", "RB": "RB  (right bumper)",
    "LT": "LT  (left trigger)", "RT": "RT  (right trigger)", "Back": "Back / View",
    "Start": "Start / Menu", "LS": "Left stick press", "RS": "Right stick press",
}
# Typical layout of Switch-style generic pads (the live highlight shows the truth)
GENERIC_HINTS = {
    "1": "B", "2": "A", "3": "Y", "4": "X", "5": "L", "6": "R", "7": "ZL", "8": "ZR",
    "9": "-", "10": "+", "11": "left stick press", "12": "right stick press",
    "13": "Home", "14": "Capture",
}
# What each physical button does while the controller keyboard is open
KB_ROLES = {
    "generic": {"2": "press", "1": "backspace", "3": "space", "5": "shift", "6": "symbols",
                "7": "caret_left", "8": "caret_right", "10": "enter", "4": "close", "9": "close",
                "11": "click", "12": "click"},
    "xinput": {"A": "press", "B": "backspace", "Y": "space", "LB": "shift", "RB": "symbols",
               "LT": "caret_left", "RT": "caret_right", "Start": "enter", "X": "close", "Back": "close",
               "LS": "click", "RS": "click"},
}
KB_REPEAT = {"press", "backspace", "space", "caret_left", "caret_right"}
KB_LEGEND = {
    "generic": [("A", "Type"), ("B", "Delete"), ("Y", "Space"), ("L", "Shift"), ("R", "123"),
                ("ZL ZR", "Move caret"), ("+", "Enter"), ("X", "Close"), ("R-stick", "Mouse")],
    "xinput": [("A", "Type"), ("B", "Delete"), ("Y", "Space"), ("LB", "Shift"), ("RB", "123"),
               ("LT RT", "Move caret"), ("Start", "Enter"), ("X", "Close"), ("R-stick", "Mouse")],
}
DPAD_LABELS = {"Up": "D-pad up", "Down": "D-pad down", "Left": "D-pad left", "Right": "D-pad right"}


def button_label(profile, bid):
    if bid in DPAD_LABELS:
        return DPAD_LABELS[bid]
    if profile == "xinput":
        return XINPUT_LABELS.get(bid, bid)
    hint = GENERIC_HINTS.get(bid)
    return f"Button {bid}  ({hint})" if hint else f"Button {bid}"


def short_label(profile, bid):
    if bid in DPAD_LABELS:
        return "D-" + bid.lower()
    if profile == "xinput":
        return bid
    hint = GENERIC_HINTS.get(bid)
    if not hint:
        return f"Btn {bid}"
    return {"left stick press": "L-stick", "right stick press": "R-stick"}.get(hint, hint)


def short_action(act):
    return ACTION_LABEL.get(act, "?").split(" (")[0].split(" - ")[0]
