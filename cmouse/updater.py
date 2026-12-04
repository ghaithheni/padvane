"""Checks GitHub releases for a newer version and installs it in place."""
import io
import json
import re
import shutil
import time
import urllib.error
import urllib.request
import zipfile
from pathlib import Path

from . import APP_ID, BASE_DIR, DATA_DIR, REPO, VERSION

API = f"https://api.github.com/repos/{REPO}/releases?per_page=20"
UA = f"{APP_ID}-updater/{VERSION}"
MAX_ZIP = 20 * 1024 * 1024
# files an update may write (relative to the app folder); everything else in the archive is ignored
ALLOWED = re.compile(r"^(controller_mouse\.py|Start (Controller Mouse|Padvane)\.bat|README\.md|cmouse/[\w/]+\.py)$")


class UpdateError(Exception):
    pass


def parse_version(v):
    """'v0.10.2-beta' -> (0, 10, 2, 0, 'beta'). Final releases sort above pre-releases of the same number."""
    m = re.match(r"^\s*v?(\d+)\.(\d+)(?:\.(\d+))?(?:[-.]?([0-9A-Za-z.]+))?\s*$", str(v))
    if not m:
        return None
    major, minor, patch, pre = int(m[1]), int(m[2]), int(m[3] or 0), (m[4] or "")
    return (major, minor, patch, 0 if pre else 1, pre.lower())


def is_newer(candidate, current=VERSION):
    a, b = parse_version(candidate), parse_version(current)
    return bool(a and b and a > b)


def pick_latest(releases):
    """Newest non-draft release from the GitHub API list (pre-releases included: this is a beta)."""
    best = None
    for r in releases if isinstance(releases, list) else []:
        if not isinstance(r, dict) or r.get("draft"):
            continue
        v = parse_version(r.get("tag_name", ""))
        if v and (best is None or v > best[0]):
            best = (v, r)
    if not best:
        return None
    r = best[1]
    return {"version": str(r.get("tag_name", "")).lstrip("v"), "url": r.get("html_url", ""),
            "zip": r.get("zipball_url", ""), "notes": (r.get("body") or "")[:2000]}


def _get(url, timeout=10):
    if not url.startswith("https://"):
        raise UpdateError("Refusing a non-HTTPS download")
    req = urllib.request.Request(url, headers={"User-Agent": UA, "Accept": "application/vnd.github+json"})
    try:
        with urllib.request.urlopen(req, timeout=timeout) as resp:
            data = resp.read(MAX_ZIP + 1)
    except urllib.error.HTTPError as e:
        if e.code == 404:
            raise UpdateError("No public releases found") from e
        if e.code == 403:
            raise UpdateError("GitHub is rate-limiting update checks, try again later") from e
        raise UpdateError(f"GitHub answered {e.code}") from e
    except (urllib.error.URLError, OSError) as e:
        raise UpdateError("Couldn't reach GitHub - are you online?") from e
    if len(data) > MAX_ZIP:
        raise UpdateError("Download is unexpectedly large")
    return data


def check():
    """Latest release info (see pick_latest), or None if there's none. Raises UpdateError."""
    try:
        releases = json.loads(_get(API).decode("utf-8"))
    except ValueError as e:
        raise UpdateError("Unexpected answer from GitHub") from e
    return pick_latest(releases)


def extract_update(zip_bytes, dest):
    """Unpack the app files from a GitHub source archive into dest. Returns the list of files written.
    Only known app files are taken, every Python file must compile, and nothing escapes dest."""
    try:
        zf = zipfile.ZipFile(io.BytesIO(zip_bytes))
    except zipfile.BadZipFile as e:
        raise UpdateError("The download is damaged") from e
    files = {}
    for info in zf.infolist():
        if info.is_dir():
            continue
        parts = info.filename.split("/", 1)   # GitHub archives wrap everything in one top folder
        if len(parts) != 2 or not ALLOWED.match(parts[1]) or ".." in parts[1]:
            continue
        files[parts[1]] = zf.read(info)
    if "controller_mouse.py" not in files or "cmouse/__init__.py" not in files:
        raise UpdateError("The download doesn't look like this app")
    for name, data in files.items():
        if name.endswith(".py"):
            try:
                compile(data.decode("utf-8"), name, "exec")
            except (SyntaxError, UnicodeDecodeError, ValueError) as e:
                raise UpdateError(f"The new version has a broken file ({name})") from e
    dest = Path(dest)
    written = []
    for name, data in files.items():
        target = (dest / name).resolve()
        if dest.resolve() not in target.parents:
            raise UpdateError("Unsafe file path in the download")
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_bytes(data)
        written.append(name)
    return sorted(written)


def install(info):
    """Download and install a release over the current app (with a backup). Returns the backup folder."""
    data = _get(info["zip"], timeout=60)
    stage = DATA_DIR / "update-staging"
    shutil.rmtree(stage, ignore_errors=True)
    names = extract_update(data, stage)          # validate everything before touching the app
    backup = DATA_DIR / f"backup-{VERSION}-{time.strftime('%Y%m%d-%H%M%S')}"
    for name in names + ["controller_mouse.py"]:
        src = BASE_DIR / name
        if src.exists():
            (backup / name).parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(src, backup / name)
    if (BASE_DIR / "cmouse").exists():
        shutil.copytree(BASE_DIR / "cmouse", backup / "cmouse", dirs_exist_ok=True,
                        ignore=shutil.ignore_patterns("__pycache__"))
    for name in names:
        dst = BASE_DIR / name
        dst.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(stage / name, dst)
    shutil.rmtree(stage, ignore_errors=True)
    return backup
