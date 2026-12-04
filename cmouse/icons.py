"""App and tray icons, drawn in code (no image files)."""
from pathlib import Path

from . import DATA_DIR


# =====================================================================
#  Icons (drawn in code, no image files needed)
# =====================================================================
def _in_pad(u, v):
    def rrect(cx, cy, hw, hh, r):
        qx = max(abs(u - cx) - (hw - r), 0)
        qy = max(abs(v - cy) - (hh - r), 0)
        return qx * qx + qy * qy <= r * r

    def circ(cx, cy, r):
        return (u - cx) ** 2 + (v - cy) ** 2 <= r * r
    return rrect(0.5, 0.47, 0.44, 0.20, 0.18) or circ(0.25, 0.64, 0.19) or circ(0.75, 0.64, 0.19)


def _in_detail(u, v):
    if (abs(u - 0.28) < 0.035 and abs(v - 0.47) < 0.11) or (abs(u - 0.28) < 0.11 and abs(v - 0.47) < 0.035):
        return True
    for cx, cy in ((0.72, 0.38), (0.72, 0.56), (0.63, 0.47), (0.81, 0.47)):
        if (u - cx) ** 2 + (v - cy) ** 2 <= 0.045 ** 2:
            return True
    return False


def _render(size, rgb, ss=4):
    dark = (14, 16, 20)
    rows = []
    for y in range(size):
        row = bytearray()
        for x in range(size):
            body = det = 0
            for sy in range(ss):
                for sx in range(ss):
                    u = (x + (sx + 0.5) / ss) / size
                    v = (y + (sy + 0.5) / ss) / size
                    if _in_pad(u, v):
                        if _in_detail(u, v):
                            det += 1
                        else:
                            body += 1
            tot = body + det
            if tot:
                a = round(255 * tot / (ss * ss))
                col = [round((rgb[i] * body + dark[i] * det) / tot) for i in range(3)]
                row += bytes((col[2], col[1], col[0], a))
            else:
                row += b"\0\0\0\0"
        rows.append(bytes(row))
    return rows


def write_ico(path, rgb, sizes=(16, 24, 32, 48)):
    images = []
    for s in sizes:
        rows = _render(s, rgb)
        pixels = b"".join(reversed(rows))
        mask_row = ((s + 31) // 32) * 4
        header = (40).to_bytes(4, "little") + s.to_bytes(4, "little") + (s * 2).to_bytes(4, "little")
        header += (1).to_bytes(2, "little") + (32).to_bytes(2, "little") + bytes(4)
        header += (len(pixels) + mask_row * s).to_bytes(4, "little") + bytes(16)
        images.append((s, header + pixels + bytes(mask_row * s)))
    out = bytearray((0).to_bytes(2, "little") + (1).to_bytes(2, "little") + len(images).to_bytes(2, "little"))
    offset = 6 + 16 * len(images)
    for s, data in images:
        out += bytes((s % 256, s % 256, 0, 0)) + (1).to_bytes(2, "little") + (32).to_bytes(2, "little")
        out += len(data).to_bytes(4, "little") + offset.to_bytes(4, "little")
        offset += len(data)
    for _, data in images:
        out += data
    Path(path).write_bytes(bytes(out))


def ensure_icons(accent="#4ade80"):
    DATA_DIR.mkdir(parents=True, exist_ok=True)
    acc = tuple(int(accent[i:i + 2], 16) for i in (1, 3, 5))
    colors = {"on": acc, "paused": (251, 191, 36), "off": (138, 146, 166)}
    paths = {}
    for name, rgb in colors.items():
        tag = "%02x%02x%02x" % rgb
        p = DATA_DIR / f"icon_{name}_{tag}_v1.ico"
        if not p.exists():
            write_ico(p, rgb)
        paths[name] = p
    return paths
