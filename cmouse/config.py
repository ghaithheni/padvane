"""Settings: defaults, loading/saving and cleaning up imported data."""
import json

from . import CONFIG_PATH
from .actions import ACTION_LABEL, DEFAULT_MAPPINGS, DEFAULT_RADIAL


# =====================================================================
#  Settings
# =====================================================================
DEFAULTS = {
    "speed": 18, "precision": 30, "boost": 220, "curve": 2.0, "deadzone": 18, "scroll": 6,
    "accel": True, "invert_scroll": False, "swap_sticks": False,
    "notifications": True, "rumble": True, "auto_pause_fullscreen": False,
    "start_minimized": False, "tray_hint_shown": False,
    "locate_on_resume": True, "onboarded": False, "geometry": None, "kb_v1": False,
    "radial_items": list(DEFAULT_RADIAL),
    "theme": "dark", "accent": "green", "ui_scale": 1.0,
    "momentum": True, "magnet": True, "crosshair": True,
    "rumble_strength": 70, "rumble_clicks": True, "rumble_nav": True, "rumble_edges": True,
    "rumble_modes": True,
    "overlay": False, "overlay_corner": "br", "overlay_size": "m", "overlay_opacity": 90,
    "overlay_names": True, "overlay_autohide": False,
    "app_profiles": [],
    "profiles": {"xinput": {}, "generic": {}},
}


def default_config():
    return json.loads(json.dumps(DEFAULTS))


def clean_buttons(d):
    """Keep only known controller types and known actions from an imported button layout."""
    out = {"generic": {}, "xinput": {}}
    if isinstance(d, dict):
        for pad, m in d.items():
            if pad in out and isinstance(m, dict):
                out[pad] = {str(b): a for b, a in m.items() if a in ACTION_LABEL}
    return out


def clean_app_profiles(lst):
    import uuid
    out, ids = [], set()
    for p in lst if isinstance(lst, list) else []:
        if not isinstance(p, dict) or not str(p.get("name", "")).strip():
            continue
        pid = str(p.get("id") or uuid.uuid4().hex[:8])
        if pid in ids:
            pid = uuid.uuid4().hex[:8]
        ids.add(pid)
        apps = [str(a).lower() for a in p.get("apps", []) if isinstance(a, str) and a.strip()]
        out.append({"id": pid, "name": str(p["name"]).strip()[:60], "apps": apps,
                    "buttons": clean_buttons(p.get("buttons"))})
    return out


def merge_config(data):
    """Defaults + saved values (unknown keys ignored, broken values repaired)."""
    cfg = default_config()
    if isinstance(data, dict):
        for k, v in data.items():
            if k == "profiles":
                cfg["profiles"] = clean_buttons(v)
            elif k == "app_profiles":
                cfg["app_profiles"] = clean_app_profiles(v)
            elif k in cfg and (cfg[k] is None or v is None or isinstance(v, type(cfg[k]))
                               or (isinstance(cfg[k], float) and isinstance(v, int))):
                cfg[k] = v
    items = cfg.get("radial_items")
    if not isinstance(items, list) or len(items) != 8 or any(i not in ACTION_LABEL for i in items):
        cfg["radial_items"] = list(DEFAULT_RADIAL)
    if not cfg.get("kb_v1"):  # one-time upgrade: the new controller keyboard replaces Windows' OSK
        cfg["radial_items"] = ["keyboard" if i == "osk" else i for i in cfg["radial_items"]]
        cfg["kb_v1"] = True
    return cfg


def load_config():
    try:
        data = json.loads(CONFIG_PATH.read_text(encoding="utf-8"))
    except (OSError, ValueError):
        data = {}
    return merge_config(data)


def save_config(cfg):
    try:
        CONFIG_PATH.write_text(json.dumps(cfg, indent=2), encoding="utf-8")
    except OSError:
        pass


def find_app_profile(cfg, pid):
    for p in cfg.get("app_profiles", []):
        if p.get("id") == pid:
            return p
    return None


def get_mapping(cfg, profile, app_profile=None):
    """Button layout for a controller type, plus the overrides of an app profile (by id)."""
    m = dict(DEFAULT_MAPPINGS.get(profile, {}))
    m.update(cfg["profiles"].get(profile, {}))
    p = find_app_profile(cfg, app_profile) if app_profile else None
    if p:
        m.update(p.get("buttons", {}).get(profile, {}))
    return m
