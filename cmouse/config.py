"""Settings: defaults, loading/saving and cleaning up imported data."""
import json

from . import APP_NAME, CONFIG_PATH, OLD_NAMES, VERSION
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
    "start_with_windows": False, "admin_mode": False, "steam_warning": True,
    "auto_update_check": True, "last_update_check": 0.0, "skip_version": "",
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


# =====================================================================
#  Profile files (export / import / backup)
# =====================================================================
FILE_FORMAT = 1
BACKUP_SKIP = ("geometry", "tray_hint_shown", "onboarded", "last_update_check", "skip_version")


def file_payload(kind, cfg, profile=None):
    """What goes into an exported .cmprofile file. kind: 'profile', 'default' or 'backup'."""
    if kind == "profile":
        data = {"name": profile["name"], "apps": profile["apps"], "buttons": profile["buttons"]}
    elif kind == "default":
        data = {"buttons": cfg["profiles"], "radial_items": cfg["radial_items"]}
    elif kind == "backup":
        data = {k: v for k, v in cfg.items() if k not in BACKUP_SKIP}
    else:
        raise ValueError(kind)
    return {"app": APP_NAME, "format": FILE_FORMAT, "version": VERSION, "type": kind, "data": data}


def parse_file(data):
    """Validate a loaded .cmprofile file. Returns (kind, cleaned data); raises ValueError if unusable.
      profile -> a ready-to-add app profile (new id)
      default -> {"profiles": ..., "radial_items": ... or None}
      backup  -> a complete, repaired config"""
    if not isinstance(data, dict) or data.get("app") not in (APP_NAME, *OLD_NAMES) or not isinstance(data.get("data"), dict):
        raise ValueError(f"not a {APP_NAME} file")
    kind, body = data.get("type"), data["data"]
    if kind == "profile":
        cleaned = clean_app_profiles([{**body, "id": None}])
        if not cleaned:
            raise ValueError("the profile is empty or damaged")
        return kind, cleaned[0]
    if kind == "default":
        items = body.get("radial_items")
        ok = isinstance(items, list) and len(items) == 8 and all(i in ACTION_LABEL for i in items)
        return kind, {"profiles": clean_buttons(body.get("buttons")), "radial_items": list(items) if ok else None}
    if kind == "backup":
        return kind, merge_config(body)
    raise ValueError("this file type isn't supported by this version")


def unique_name(name, taken):
    base, n, out = name, 2, name
    while out in taken:
        out, n = f"{base} {n}", n + 1
    return out
