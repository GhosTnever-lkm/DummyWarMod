"""Offline side-view preview of DWM1 weapons. Usage: preview.py <weapons dir> <out.jpg> id [id ...]; id@1 / id@2 = distance level."""
import struct, sys
from pathlib import Path
import numpy as np
from PIL import Image, ImageDraw


def load(path):
    d = Path(path).read_bytes()
    if d[:4] != b'DWM1':
        raise ValueError('not DWM1: %s' % path)
    count, pos, subs = struct.unpack_from('<I', d, 4)[0], 8, []
    for _ in range(count):
        r, g, b, a, metal, gloss, n = struct.unpack_from('<6fI', d, pos)
        pos += 28
        arr = np.frombuffer(d, '<f4', n * 8, pos)
        pos += n * 32
        subs.append(((r, g, b), metal, gloss, arr[:n * 3].reshape(-1, 3), arr[n * 3:n * 6].reshape(-1, 3), arr[n * 6:].reshape(-1, 2)))
    kinds = d[pos + 27:] if d[pos + 22:pos + 26] == b'ART2' else [None] * count
    return [s + (k,) for s, k in zip(subs, kinds)]


def load_level(path, level):
    """One distance level from weapon_<id>.dwlod, with the body's finishes. Empty finishes are left out."""
    body = load(path)
    d = Path(path).with_suffix('.dwlod').read_bytes()
    levels, count = struct.unpack_from('<II', d, 4)
    if d[:4] != b'DWL1' or count != len(body) or not 1 <= level <= levels:
        raise ValueError('bad level %d of %s' % (level, path))
    pos, out = 12, []
    for lv in range(1, level + 1):
        for s in body:
            n = struct.unpack_from('<I', d, pos)[0]; pos += 4
            arr = np.frombuffer(d, '<f4', n * 8, pos); pos += n * 32
            if lv == level and n:
                out.append(s[:3] + (arr[:n * 3].reshape(-1, 3), arr[n * 3:n * 6].reshape(-1, 3), arr[n * 6:].reshape(-1, 2), s[6]))
    return out


def surfaces():
    # Reads the PNGs made by textures.py.
    from textures import NAMES
    root = Path(__file__).resolve().parent / 'staging' / 'textures'
    # Averaged down to 128 px, about the mip level a whole gun on screen uses.
    def mip(name):
        a = np.asarray(Image.open(root / name)) / 255.
        return a.reshape(128, 4, 128, 4, -1).mean((1, 3))
    return [(mip(n + '_a.png'), mip(n + '_n.png') * 2 - 1) for n in NAMES]


def render(subs, w=640, h=250, tex=None):
    yaw, pitch = np.radians(-22), np.radians(10)
    # Camera looks at the right side (+x), muzzle to the right.
    ry = np.array([[np.cos(yaw), 0, np.sin(yaw)], [0, 1, 0], [-np.sin(yaw), 0, np.cos(yaw)]])
    rx = np.array([[np.cos(pitch), -np.sin(pitch), 0], [np.sin(pitch), np.cos(pitch), 0], [0, 0, 1]])
    rot = rx @ ry
    pts = np.vstack([s[3] for s in subs]) @ rot.T
    lo, hi = pts.min(0), pts.max(0)
    scale = min((w - 20) / (hi[2] - lo[2]), (h - 20) / (hi[1] - lo[1]))
    img = np.full((h, w, 3), 0.33)
    depth = np.full((h, w), -1e9)
    light = np.array([.65, .65, .4]); light /= np.linalg.norm(light)
    half = light + np.array([1., 0, 0]); half /= np.linalg.norm(half)
    for rgb, metal, gloss, v, n, uv, kind in subs:
        p, nn = v @ rot.T, n @ rot.T
        sx = (p[:, 2] - (lo[2] + hi[2]) / 2) * scale + w / 2
        sy = h / 2 - (p[:, 1] - (lo[1] + hi[1]) / 2) * scale
        base = np.array(rgb) ** 2.2
        for i in range(0, len(p), 3):
            x, y = sx[i:i + 3], sy[i:i + 3]
            area = (x[1] - x[0]) * (y[2] - y[0]) - (x[2] - x[0]) * (y[1] - y[0])
            if abs(area) < 1e-9:
                continue
            x0, x1 = max(0, int(x.min())), min(w - 1, int(x.max()) + 1)
            y0, y1 = max(0, int(y.min())), min(h - 1, int(y.max()) + 1)
            gx, gy = np.meshgrid(np.arange(x0, x1 + 1) + .5, np.arange(y0, y1 + 1) + .5)
            b1 = ((gx - x[0]) * (y[2] - y[0]) - (x[2] - x[0]) * (gy - y[0])) / area
            b2 = ((x[1] - x[0]) * (gy - y[0]) - (gx - x[0]) * (y[1] - y[0])) / area
            b0 = 1 - b1 - b2
            z = b0 * p[i, 0] + b1 * p[i + 1, 0] + b2 * p[i + 2, 0]
            tile = depth[y0:y1 + 1, x0:x1 + 1]
            m = (b0 >= 0) & (b1 >= 0) & (b2 >= 0) & (z > tile)
            if not m.any():
                continue
            tile[m] = z[m]
            q = b0[m][:, None] * nn[i] + b1[m][:, None] * nn[i + 1] + b2[m][:, None] * nn[i + 2]
            q /= np.maximum(1e-8, np.linalg.norm(q, axis=1))[:, None]
            tint, shine = base, gloss
            if tex and kind is not None:
                a, nm = tex[kind]
                t = b0[m][:, None] * uv[i] + b1[m][:, None] * uv[i + 1] + b2[m][:, None] * uv[i + 2]
                tx, ty = np.floor(t[:, 0] * 128).astype(int) % 128, 127 - np.floor(t[:, 1] * 128).astype(int) % 128
                e1, e2, d1, d2 = p[i + 1] - p[i], p[i + 2] - p[i], uv[i + 1] - uv[i], uv[i + 2] - uv[i]
                det = d1[0] * d2[1] - d2[0] * d1[1]
                if abs(det) > 1e-12:
                    tu, tv = (e1 * d2[1] - e2 * d1[1]) / det, (e2 * d1[0] - e1 * d2[0]) / det
                    tu, tv = tu / max(1e-9, np.linalg.norm(tu)), tv / max(1e-9, np.linalg.norm(tv))
                    q = q * nm[ty, tx, 2:3] + tu * nm[ty, tx, 0:1] + tv * nm[ty, tx, 1:2]
                    q /= np.maximum(1e-8, np.linalg.norm(q, axis=1))[:, None]
                tint = base * a[ty, tx, :3] ** 2.2 * 1.3
                shine = a[ty, tx, 3:]
            dif = np.clip(q @ light, 0, 1)[:, None]
            spec = np.clip(q @ half, 0, 1)[:, None] ** (8 + 90 * shine) * (.08 + .35 * metal)
            col = tint * (.45 + .25 * q[:, 1:2] + 2.2 * dif) + spec
            img[y0:y1 + 1, x0:x1 + 1][m] = np.clip(col, 0, 1) ** (1 / 2.2)
    return Image.fromarray((img * 255).astype('uint8'))


if __name__ == '__main__':
    src, out, ids = Path(sys.argv[1]), sys.argv[2], sys.argv[3:]
    rows = (len(ids) + 1) // 2
    sheet = Image.new('RGB', (1280, 250 * rows))
    draw = ImageDraw.Draw(sheet)
    tex = surfaces()
    for i, key in enumerate(ids):
        name, _, level = key.partition('@')  # id@1 / id@2 shows a distance level
        subs = load_level(src / ('weapon_%s.dwmesh' % name), int(level)) if level else load(src / ('weapon_%s.dwmesh' % name))
        at = (640 * (i % 2), 250 * (i // 2))
        sheet.paste(render(subs, 1280, 500, tex).resize((640, 250), Image.BOX), at)
        draw.text((at[0] + 8, at[1] + 6), '%s  %d tris  %d mats' % (key, sum(len(s[3]) for s in subs) // 3, len(subs)), fill='white')
    sheet.save(out, quality=62)
