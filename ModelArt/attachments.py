"""Original attachment art for the gunsmith. One function per module, millimetres, mount point at the origin.

Axes: z forward, y up, x to the right. Mount conventions (must match AttachmentMeshFactory):
  optic      y=0 rail top                grip       y=0 lower rail, body hangs below
  muzzle     y=0 bore, z=0 barrel crown  barrel     y=0 bore, z=0 original crown
  stock      z=+30 receiver face         handguard  centred, z -82..82, half width 26, bottom -23
  laser      x=0 right surface, body +x  flashlight / accessory  x=0 left surface, body -x
Run:  python attachments.py [--install] [--sheet file.png]
"""
from math import cos, sin, pi, radians
from pathlib import Path
import struct, sys
import numpy as np
from art import Mesh, PALETTE
from forms import Furniture

PALETTE.update({
    'carbon': ('1d2023', .30, .58), 'heat': ('6b5a50', .66, .46), 'titan': ('6e7073', .62, .48),
    'signal': ('b5482a', .10, .38), 'glass': ('16242c', .85, .88), 'red_shell': ('8e2b22', .04, .34),
})
PLUGIN = Path(__file__).resolve().parents[2] / 'DummyWar Alpha 0.0.5 Hotfix1/BepInEx/plugins/DummyWarMod/Assets/Attachments'


class Part(Furniture, Mesh):
    def lathe(self, mat, pts, y=0, x=0, n=24):
        """Closed (z, radius) outline revolved about a Z axis. Keeps real through-holes open."""
        if self.lod:  # distance levels only; the close model keeps its exact glass windows
            n = self.segments(n, 2 * max(r for _, r in pts))
        ring = [[(x + r * cos(2 * pi * i / n), y + r * sin(2 * pi * i / n), z) for i in range(n)] for z, r in pts]
        tris = []
        for a, b in zip(ring, ring[1:] + ring[:1]):
            for i in range(n):
                j = (i + 1) % n
                tris += [(a[i], a[j], b[j]), (a[i], b[j], b[i])]
        t = np.array(tris, float)
        keep = np.linalg.norm(np.cross(t[:, 1] - t[:, 0], t[:, 2] - t[:, 0]), axis=1) > 1e-5
        t = t[keep]
        if np.einsum('ij,ij->i', t[:, 0] - (x, y, 0), np.cross(t[:, 1] - (x, y, 0), t[:, 2] - (x, y, 0))).sum() < 0:
            t = t[:, ::-1]
        self.groups[mat].extend(t.tolist())

    def tube(self, mat, z1, z2, dout, din, y=0, x=0, n=24, c=.8):
        o, i = dout / 2, din / 2
        c = min(c, (o - i) * .4, (z2 - z1) * .3)
        self.lathe(mat, [(z1 + c, o), (z2 - c, o), (z2, o - c), (z2, i + c), (z2 - c, i), (z1 + c, i), (z1, i + c), (z1, o - c)], y, x, n)

    def post(self, mat, z, y1, y2, d, x=0, n=16):
        self.cylinder(mat, (x, y1, z), (x, y2, z), d, n)

    def turned(self, build, angle=0, x=0, y=0, z=0, sy=1.0):
        """Build in a scratch part, roll it about Z, then move it here."""
        p = type(self)(); p.lod = self.lod; build(p)
        a = radians(angle); c, s = cos(a), sin(a)
        for mat, tris in p.groups.items():
            self.groups[mat].extend([tuple((x + vx * c - vy * s, y + (vx * s + vy * c) * sy, z + vz) for vx, vy, vz in t) for t in tris])

    def strut(self, mat, z1, y1, z2, y2, t, width, x=0):
        L = np.hypot(z2 - z1, y2 - y1); a, b = -(y2 - y1) / L * t / 2, (z2 - z1) / L * t / 2
        self.profile(mat, [(z1 + a, y1 + b), (z2 + a, y2 + b), (z2 - a, y2 - b), (z1 - a, y1 - b)], width, .35, x)

    def shoe(self, length=42, mat='steel', width=23, z=0):
        self.box(mat, z, -3.6, length, 8, width, 1.4)
        for u in (-.28, .28):
            self.rivet(z + u * length, -4, width, 5)

    def rail_clamp(self, z=0, length=44, width=24, lever=True):
        self.box('black', z, 3.6, length, 7.6, width, 1.3)
        self.box('steel', z, .2, length - 4, 3, width + 2, .6)
        self.pin('edge', z + length * .28, 1.5, 5, width + 5)
        self.pin('edge', z - length * .28, 1.5, 5, width + 5)
        if lever:
            self.slab('steel', z - length * .25, 3, z + length * .20, 4.6, 5.5, 3.2, .8, -width / 2 - 2.4)

    def turret(self, z, y, d=14, h=9, side=0, x=0):
        """side 0 = on top, +1/-1 = on that flank."""
        if side == 0:
            self.post('black', z, y, y + h * .55, d + 2, x, 20); self.post('steel', z, y + h * .5, y + h, d, x, 20)
            for i in range(10):
                a = i * pi / 5
                self.box('shadow', z + cos(a) * d * .49, y + h * .75, 1.4, h * .36, 1.4, 0, x + sin(a) * d * .49)
        else:
            self.pin('black', z, y, d + 2, h * .6, x + side * h * .3, 20)
            self.pin('steel', z, y, d, h * .5, x + side * h * .8, 20)

    @staticmethod
    def surface(key, name, tris):
        t = np.array(tris, float).reshape(-1, 3, 3)
        n = np.cross(t[:, 1] - t[:, 0], t[:, 2] - t[:, 0]); L = np.linalg.norm(n, axis=1)
        t, n, L = t[L > 1e-6], n[L > 1e-6], L[L > 1e-6]
        normals = np.repeat(n / L[:, None], 3, axis=0); v = t.reshape(-1, 3)
        if len(v) > 65000 or not np.all(np.isfinite(v)): raise ValueError((key, name, len(v)))
        if not len(v): return v, normals, np.zeros((0, 2)), 0
        _, inv = np.unique(np.round(v, 4), axis=0, return_inverse=True); inv = inv.ravel()
        w = np.zeros((inv.max() + 1, 3)); np.add.at(w, inv, normals)
        avg = w[inv]; avg /= np.maximum(1e-8, np.linalg.norm(avg, axis=1)[:, None])
        smooth = np.sum(avg * normals, axis=1) > .93; normals[smooth] = avg[smooth]
        axis = np.argmax(abs(normals), axis=1)
        uv = np.c_[np.where(axis == 2, v[:, 0], v[:, 2]), np.where(axis == 1, v[:, 0], v[:, 1])] * .005
        return v, normals, uv, len(t)

    def export(self, key, dest, levels=()):
        mats = sorted(self.groups); out = bytearray(struct.pack('<4sI', b'DWM1', len(mats))); total = 0; lo = np.full(3, 1e9); hi = -lo
        for name in mats:
            tint, metal, gloss = PALETTE[name]
            v, normals, uv, count = self.surface(key, name, self.groups[name])
            out += struct.pack('<6fI', *(c / 255 for c in bytes.fromhex(tint)), 1, metal, gloss, len(v))
            out += (v * .001).astype('<f4').tobytes() + normals.astype('<f4').tobytes() + uv.astype('<f4').tobytes()
            total += count; lo = np.minimum(lo, v.min(0)); hi = np.maximum(hi, v.max(0))
        (dest / ('att_dw_' + key + '.dwmesh')).write_bytes(out)
        if levels:
            # DWL1 distance levels: same finishes in the same order; an empty finish hides that part at that level.
            lod = bytearray(struct.pack('<4sII', b'DWL1', len(levels), len(mats)))
            for level in levels:
                extra = set(k for k, t in level.groups.items() if t) - set(mats)
                if extra: raise ValueError((key, 'finish missing from the close model', extra))
                for name in mats:
                    v, normals, uv, _ = self.surface(key, name, level.groups.get(name, []))
                    lod += struct.pack('<I', len(v))
                    lod += (v * .001).astype('<f4').tobytes() + normals.astype('<f4').tobytes() + uv.astype('<f4').tobytes()
            (dest / ('att_dw_' + key + '.dwlod')).write_bytes(lod)
        return total, lo, hi


# ------------------------------------------------------------------ optics
def optic_cobra(m):
    m.rail_clamp(0, 66, 25)
    m.profile('black', [(-36, 7), (34, 7), (34, 12), (24, 15), (-20, 15), (-36, 13)], 25, 1.6)
    m.box('steel', -16, 12, 30, 7, 28, 1.6)
    m.pin('edge', -24, 12, 9, 31, n=18)
    for s in (-1, 1):
        m.profile('black', [(4, 14), (34, 14), (34, 45), (25, 47), (17, 38), (8, 20)], 3, .9, s * 15.5)
    m.profile('black', [(22, 45), (34, 45), (39, 48), (37, 50.5), (20, 49)], 34, .9)
    m.box('black', 28, 15.5, 12, 3.4, 31, .7)
    m.box('shadow', -6, 16, 8, 2.4, 6, .4)
    for i in range(3): m.post('rubber', -28 + i * 8, 14, 17, 5.4, 8)


def optic_panorama(m):
    m.rail_clamp(0, 58, 27)
    m.profile('black', [(-30, 7), (30, 7), (33, 13), (26, 17), (-30, 17), (-33, 12)], 32, 2)
    for s in (-1, 1):
        m.profile('black', [(-12, 16), (26, 16), (26, 53), (16, 56), (2, 53), (-8, 34)], 3.6, 1.1, s * 22.6)
        m.profile('steel', [(-2, 24), (20, 24), (20, 46), (6, 46), (0, 36)], 1.4, .4, s * 24.6)
        m.rivet(12, 18, 49, 4)
    m.box('black', 11, 54.6, 29, 3.6, 48.6, 1)
    m.box('black', 11, 17.6, 30, 3, 45, .8)
    m.box('fde', -18, 18.6, 20, 5, 25, 1.6)
    m.barrel('steel', -34, -10, 13, 12, x=17)
    for i in range(2): m.box('rubber', -22 + i * 9, 21.6, 6, 1.6, 12, .4)


def _scope(m, y, rear, front, tube, eye, eye_in, bell, bell_in, rings, tint='black', turrets=0, big=1.0):
    m.tube(tint, rear, rear + 34, eye, eye_in, y)
    m.tube('rubber', rear - .6, rear + 6, eye + 2.4, eye_in, y)
    m.lathe(tint, [(rear + 32, eye / 2 - .6), (rear + 44, tube / 2), (front - 62, tube / 2), (front - 42, bell / 2), (front - 42, 1), (rear + 32, 1)], y)
    m.tube(tint, front - 43, front, bell, bell_in, y)
    m.tube('steel', front - 4, front + .2, bell + 1.6, bell_in, y)
    m.lathe('glass', [(front - 9, bell_in / 2 + .4), (front - 11, bell_in / 2 + .4), (front - 11, .5), (front - 7.5, .5)], y)
    m.tube('steel', rear + 36, rear + 46, tube + 7, tube - 2, y)
    for i in range(12):
        a = i * pi / 6
        m.box('shadow', rear + 41, y + sin(a) * (tube / 2 + 3.4), 8, 1.4, 1.4, 0, cos(a) * (tube / 2 + 3.4))
    m.box(tint, turrets, y, 30, tube + 5, tube + 5, 4)
    m.turret(turrets, y + tube / 2 + 1, 15 * big, 12 * big); m.turret(turrets, y, 14 * big, 10 * big, 1, tube / 2 + 2); m.turret(turrets, y, 14 * big, 8 * big, -1, -tube / 2 - 2)
    for z in rings:
        m.tube('steel', z - 8, z + 8, tube + 8, tube - .4, y)
        m.profile('steel', [(z - 12, 6), (z + 12, 6), (z + 8, y - tube / 2 + 1), (z - 8, y - tube / 2 + 1)], 16, 1.4)
        for s in (-1, 1):
            m.box('steel', z, y, 15, 8, 5, 1, s * (tube / 2 + 4)); m.pin('edge', z, y + 1, 4, 7, s * (tube / 2 + 4))
    m.rail_clamp((rings[0] + rings[-1]) / 2, rings[-1] - rings[0] + 34, 24)


def optic_prism25(m):
    y = 34
    m.tube('fde', -58, -34, 37, 29.6, y); m.tube('rubber', -58.6, -52, 39.6, 29.6, y)
    m.lathe('fde', [(-36, 18), (-24, 16.5), (34, 16.5), (40, 18), (40, 1), (-36, 1)], y)
    m.tube('fde', 38, 60, 38, 30, y); m.tube('black', 56, 60.2, 40, 30, y)
    m.lathe('glass', [(52, 15.4), (50, 15.4), (50, .5), (53.5, .5)], y)
    m.box('fde', 0, y - 4, 58, 27, 31, 4); m.profile('fde', [(-26, 7), (28, 7), (24, 24), (-22, 24)], 21, 2)
    m.rail_clamp(0, 62, 25)
    m.turret(-4, y + 16, 13, 9); m.turret(-4, y, 13, 8, 1, 16.5)
    m.barrel('black', -16, 18, y + 3, 14, x=-20); m.barrel('steel', 16, 22, y + 3, 15, x=-20)
    m.box('black', 24, y + 18, 26, 5, 17, 1); m.rail(12, 36, y + 19, 16)


def optic_longrange(m):
    _scope(m, 46, -170, 172, 34, 45, 37, 60, 50, (-52, 50), 'black', 0, 1.35)
    m.slab('edge', -128, 62, -128, 76, 6, 5)
    m.tube('fde', 116, 124, 62, 50, 46)


# ------------------------------------------------------------------ muzzles
def muzzle_slot_compensator(m):
    m.tube('steel', -6, 14, 24, 11); m.box('edge', 4, 0, 11, 17, 25, .8)
    m.tube('steel', 12, 40, 28, 13)
    for s in (-1, 1):
        for i in range(2):
            z = 46 + i * 16
            m.profile('steel', [(z - 6, -12), (z - 2, -13), (z + 2, 13), (z - 6, 12)], 5, .9, s * 10)
    m.box('steel', 58, 12, 44, 5, 23, 1.2); m.box('steel', 58, -12, 44, 5, 23, 1.2)
    m.tube('steel', 76, 88, 28, 11)
    for i in range(3): m.post('shadow', 48 + i * 9, 13.5, 14.8, 5, -4)
    m.tube('edge', 38, 42, 29, 13)


def muzzle_booster_cone(m):
    m.tube('steel', -6, 12, 25, 11); m.tube('edge', 9, 15, 29, 11)
    m.tube('steel', 13, 52, 32, 14)
    for i in range(6):
        a = i * pi / 3
        m.box('edge', 32, sin(a) * 16, 34, 2.6, 2.6, .6, cos(a) * 16)
    m.lathe('steel', [(50, 15), (56, 13), (82, 19.5), (84, 18.5), (58, 9), (50, 9)])
    m.tube('heat', 80, 85, 40, 34)


def muzzle_tank_brake(m):
    m.tube('steel', -6, 16, 28, 12); m.box('steel', 6, 0, 18, 24, 32, 2)
    m.pin('edge', 4, -8, 5, 34)
    for i in range(3):
        z = 22 + i * 24
        for s in (-1, 1):
            m.profile('steel', [(z, -15), (z + 7, -15), (z + 7, 15), (z, 15)], 13, 1.4, s * 14)
            m.profile('edge', [(z - 5, -12), (z, -14), (z, 14), (z - 5, 12)], 9, 1, s * 17)
    m.box('steel', 50, 12, 80, 7, 21, 1.6); m.box('steel', 50, -12, 80, 7, 21, 1.6)
    m.tube('steel', 82, 98, 29, 14); m.tube('heat', 95, 99, 30.5, 14)


def muzzle_hybrid_can(m):
    m.tube('edge', -6, 16, 31, 12); m.tube('steel', 14, 24, 37, 12)
    for i in range(10):
        a = i * pi / 5
        m.box('shadow', 5, sin(a) * 15.6, 16, 2, 2, 0, cos(a) * 15.6)
    m.tube('carbon', 22, 134, 38, 14, n=8)
    for i in range(8):
        a = (i + .5) * pi / 4
        for k in range(4):
            m.turned(lambda p, k=k: p.slab('shadow', 40 + k * 24, 0, 52 + k * 24, 0, 5, 1, .3, 17.3), a * 180 / pi)
    m.tube('steel', 132, 146, 39.5, 14)
    for i in range(4):
        a = i * pi / 2 + pi / 4
        m.box('titan', 150, sin(a) * 13, 12, 7, 7, 1.4, cos(a) * 13)
    m.tube('titan', 144, 151, 32, 12)


# ------------------------------------------------------------------ grips
def _ribs(m, mat, z, y1, y2, n, length, width):
    for i in range(n): m.box(mat, z, y1 + (y2 - y1) * i / (n - 1), length, 2.4, width, .7)


def grip_stubby(m):
    m.shoe(40)
    m.profile('black', [(-15, -7), (15, -7), (13, -14), (12, -46), (15, -55), (11, -60), (-11, -60), (-15, -55), (-12, -46), (-13, -14)], 25, 4)
    _ribs(m, 'rubber', 0, -18, -48, 7, 26.5, 27)
    m.box('steel', 0, -60, 20, 3, 18, 1); m.pin('edge', 0, -60, 4, 19)


def grip_handstop(m):
    m.shoe(52, 'black', 22)
    m.profile('fde', [(-26, -6), (22, -6), (18, -10), (-4, -12), (-12, -18), (-16, -33), (-23, -35), (-25, -26)], 21, 2.4)
    _ribs(m, 'rubber', 0, -10.5, -10.6, 2, 18, 19)
    for i in range(4): m.slab('black', -12 + i * 7, -9, -9 + i * 7, -9, 3, 22.5, .4)


def grip_skeleton_vertical(m):
    m.shoe(42)
    m.profile('edge', [(-18, -7), (18, -7), (14, -16), (12, -80), (6, -80), (8, -20), (-8, -20), (-6, -80), (-12, -80), (-14, -16)], 17, 1.6)
    for y in (-34, -50, -66):
        m.slab('edge', -8, y - 5, 8, y + 5, 4.4, 13, 1)
    m.profile('black', [(-15, -78), (15, -78), (17, -84), (13, -90), (-13, -90), (-17, -84)], 22, 2.4)
    m.box('rubber', 11.5, -48, 4, 44, 19, 1); m.box('rubber', -11.5, -48, 4, 44, 19, 1)


def grip_compact_angled(m):
    m.shoe(70, 'black')
    m.profile('black', [(-36, -6), (32, -6), (33, -36), (28, -41), (21, -38), (8, -25), (-14, -14), (-34, -11)], 22, 3)
    m.profile('fde', [(-26, -8), (24, -8), (25, -32), (10, -20), (-12, -11)], 24, 1.2)
    for i in range(5): m.slab('black', -14 + i * 7, -10 - i * 2.6, -11 + i * 7, -13 - i * 3.6, 2.6, 25.5, .4)


def grip_bipod(m):
    # Mesh origin is 30 mm behind the hinge, legs folded to the rear.
    m.box('black', 30, -2.5, 44, 9, 28, 1.6); m.pin('edge', 40, -2, 6, 34); m.pin('edge', 20, -2, 6, 34)
    m.profile('steel', [(12, -6), (48, -6), (44, -15), (32, -20), (16, -17)], 30, 2)
    m.pin('edge', 30, -14, 9, 46, n=18)
    for s in (-1, 1):
        x = s * 19
        m.rod('black', 34, -15, -52, -19, 11, x, 14); m.rod('edge', -48, -19, -92, -20.6, 7.6, x, 14)
        for i in range(5): m.pin('shadow', -54 - i * 7, -19.2 - i * .25, 2.6, 8.4, x)
        m.rod('steel', -44, -18.6, -54, -19, 14, x, 14)
        m.profile('rubber', [(-88, -13), (-102, -13), (-106, -20), (-101, -28), (-90, -27)], 12, 2, x)
        m.rod('edge', 26, -10, -8, -12.5, 4.4, s * 11, 10)
        for i in range(7): m.rod('steel', 20 - i * 4, -10.4 - i * .3, 18.4 - i * 4, -10.5 - i * .3, 6.6, s * 11, 10)


def grip_ergo_slanted(m):
    m.shoe(46, 'black', 24)
    a = [(-14, -7), (16, -7), (17, -15), (11, -22), (14, -30), (8, -38), (11, -47), (5, -55), (8, -65), (4, -78), (-3, -84), (-22, -80), (-25, -72), (-20, -46), (-16, -22)]
    m.profile('fde', a, 27, 5)
    m.profile('black', [(-10, -20), (6, -20), (2, -70), (-17, -68), (-13, -42)], 29, 1.6)
    for i in range(8): m.slab('rubber', -13 - i * .5, -28 - i * 5.2, 2 - i * .4, -25 - i * 5.2, 1.8, 30.4, .3)
    m.box('steel', -9, -82, 20, 4, 20, 1)


def grip_grip_pod(m):
    m.shoe(44)
    m.post('steel', 0, -6, -14, 30, n=20)
    m.cylinder('black', (0, -12, 0), (0, -74, 0), 27, 20)
    for i in range(6): m.cylinder('rubber', (0, -20 - i * 8, 0), (0, -24 - i * 8, 0), 29.4, 20)
    m.cylinder('edge', (0, -73, 0), (0, -80, 0), 23, 20)
    for s in (-1, 1):
        m.turned(lambda p: (p.box('steel', 0, -10, 12, 26, 6, 1.4), p.profile('rubber', [(-9, -21), (9, -21), (12, -27), (-12, -27)], 10, 1.4)), s * 28, s * 5, -80)
    m.slab('signal', 13, -30, 13, -40, 6, 9, .8)


def grip_barricade_stop(m):
    m.shoe(58, 'steel', 24)
    m.profile('black', [(-26, -6), (28, -6), (32, -14), (31, -36), (24, -40), (18, -34), (15, -20), (6, -14), (-22, -12)], 26, 2)
    for i in range(4): m.profile('titan', [(31, -13 - i * 6), (37, -15.5 - i * 6), (31, -18 - i * 6)], 24, .5)
    m.pin('shadow', 23, -24, 11, 27); m.pin('edge', 23, -24, 6, 28); m.slab('rubber', -16, -12.4, 4, -13.4, 3, 20, .5)


# ------------------------------------------------------------------ barrels
def barrel_short_cqb(m):
    m.tube('steel', -70, -4, 24, 11); m.box('black', -46, 10, 30, 20, 20, 2.4)
    m.barrel('steel', -62, -28, 18, 11); m.pin('edge', -53, 7, 4, 22); m.pin('edge', -39, 7, 4, 22)
    m.profile('black', [(-56, 18), (-38, 18), (-42, 25), (-50, 25)], 8, 1)
    m.tube('edge', -6, 10, 21, 10)
    for i in range(6):
        a = i * pi / 3
        m.box('shadow', 2, sin(a) * 10.4, 12, 1.6, 1.6, 0, cos(a) * 10.4)


def barrel_heavy_long(m):
    m.tube('black', -44, 6, 26, 11); m.tube('edge', 3, 9, 27, 11)
    m.lathe('steel', [(6, 12), (30, 12), (36, 10.6), (84, 10.6), (88, 9), (88, 5.4), (6, 5.4)])
    for z in (48, 56, 64): m.tube('shadow', z, z + 2.4, 21.8, 12)
    m.tube('titan', 82, 92, 23, 10.8); m.tube('edge', 22, 27, 25.6, 12)


def barrel_fluted_match(m):
    m.tube('titan', -50, 4, 24, 11); m.tube('steel', 1, 6, 25, 11)
    m.tube('titan', 4, 46, 16, 10)
    for i in range(6): m.turned(lambda p: p.slab('titan', -40, 0, 38, 0, 5, 3.4, 1, 10.6), i * 60)
    for i in range(6): m.turned(lambda p: p.slab('shadow', -36, 0, -4, 0, 2.4, 1.2, .3, 11.9), i * 60 + 30)
    m.tube('steel', 38, 48, 20.5, 10.4)


def barrel_shrouded(m):
    m.tube('steel', -22, 4, 28, 11); m.tube('steel', 0, 85, 17, 10.4)
    for i in range(6): m.turned(lambda p: p.box('black', 40, 0, 80, 5.6, 3, .8, 15), i * 60)
    for k in range(5): m.tube('black', 2 + k * 18.6, 9 + k * 18.6, 33, 26.6)
    m.lathe('black', [(80, 16.5), (85, 14), (85, 8), (80, 8)])


def barrel_carbon_wrap(m):
    m.tube('steel', -48, 4, 25, 11); m.tube('titan', 1, 8, 28, 11)
    m.tube('carbon', 6, 62, 26, 12)
    for i in range(9):
        z = 9 + i * 5.6
        m.lathe('black', [(z, 13), (z + 1.2, 13.35), (z + 2.4, 13)] + [(z + 2.4, 12), (z, 12)])
    m.tube('titan', 60, 72, 24, 10.6)


def barrel_finned_heavy(m):
    m.tube('steel', -40, 6, 26, 11); m.tube('steel', 4, 98, 18, 10.6)
    for i in range(12): m.tube('heat' if i > 8 else 'edge', 8 + i * 6.6, 11.4 + i * 6.6, 31 - i * .5, 16)
    m.tube('steel', 88, 100, 23, 10.6)
    for s in (0, 180): m.turned(lambda p: p.box('steel', 46, 0, 80, 5, 3, .8, 14.6), s)


def barrel_assault_mid(m):
    m.tube('steel', -46, 4, 23, 11); m.tube('steel', 2, 58, 17, 10.4)
    m.box('steel', 12, 9, 26, 22, 19, 2.4); m.barrel('steel', -34, 26, 19, 12)
    m.profile('black', [(20, 18), (30, 18), (28, 34), (24, 34)], 5, .8); m.tube('black', 21, 30, 15, 12, 35)
    m.pin('edge', 18, 8, 4, 21); m.box('edge', 12, -11, 14, 5, 9, 1)
    m.tube('edge', 47, 60, 20.5, 10.4)


# ------------------------------------------------------------------ stocks
def _plate(m, mat='steel'):
    m.box(mat, 23, 4, 16, 46, 36, 3); m.box('edge', 30, 4, 4, 38, 30, 1.4); m.rivet(23, 20, 36, 5); m.rivet(23, -11, 36, 5)


def _pad(m, z, y, height, width, t=14, mat='rubber'):
    h = height / 2
    m.profile(mat, [(z, y + h), (z - t * .5, y + h), (z - t, y + h - 9), (z - t * .82, y), (z - t, y - h + 6), (z - t * .6, y - h), (z, y - h)], width, 3)
    for i in range(int(height / 9)): m.box('shadow', z - t * .55, y - h + 7 + i * 9, t * .5, 1.8, width + .8, 0)


def stock_wire_pdw(m):
    _plate(m)
    for s in (-1, 1):
        m.rod('edge', 26, 12, -128, 12, 8, s * 14, 14); m.rod('black', 18, 12, -12, 12, 13, s * 14, 16)
        m.rod('edge', -126, 14, -132, -48, 8, s * 14, 14)
        for i in range(4): m.pin('shadow', -34 - i * 20, 12, 3, 8.8, s * 14)
    m.box('black', -20, 12, 12, 12, 38, 2); _pad(m, -124, -14, 84, 37, 14)
    m.slab('signal', 2, 1, 12, 1, 5, 24, .8)


def stock_adjustable_dmr(m):
    _plate(m); m.barrel('black', -110, 24, 10, 30)
    m.profile('fde', [(-34, 24), (-22, 10), (-30, -6), (-60, -20), (-96, -60), (-122, -66), (-122, 26)], 32, 4)
    m.profile('shadow', [(-52, -6), (-76, -14), (-104, -44), (-104, -6)], 33.4, 1)
    m.profile('black', [(-24, 28), (-112, 28), (-110, 40), (-98, 45), (-42, 45), (-26, 37)], 33, 5)
    for z in (-46, -88): m.post('edge', z, 18, 32, 7)
    m.pin('edge', -67, 22, 13, 38, n=18); m.box('steel', -121, -18, 8, 90, 28, 1.4)
    m.pin('edge', -112, -30, 11, 36, n=18); _pad(m, -127, -16, 104, 37, 16)


def stock_triangle_folder(m):
    _plate(m); m.post('edge', 12, -20, 28, 13, -16); m.box('steel', 10, 4, 14, 36, 26, 2)
    for s in (-1, 1):
        m.rod('steel', 8, 16, -122, 19, 9, s * 9, 14); m.rod('steel', 6, -8, -126, -56, 9, s * 9, 14)
    m.profile('steel', [(-52, 15), (-60, 15), (-58, -28), (-50, -26)], 23, 1.2)
    m.profile('steel', [(-116, 26), (-130, 26), (-136, -14), (-134, -64), (-122, -68), (-124, -14)], 30, 2.4)
    for i in range(7): m.box('edge', -133, 14 - i * 11, 6, 3, 28, .6)
    m.slab('black', -20, 23, -100, 25, 7, 23, 2)


def stock_sport_thumbhole(m):
    _plate(m, 'black')
    m.profile('amber', [(24, 24), (-44, 26), (-60, 34), (-118, 34), (-124, 28), (-124, 16), (24, 12)], 36, 5)
    m.profile('amber', [(24, 14), (4, 14), (-10, -6), (-34, -20), (-60, -26), (-86, -26), (-104, -34), (-124, -62), (-100, -66), (-72, -48), (-30, -42), (6, -26), (24, -14)], 34, 5)
    m.profile('amber', [(-98, 22), (-124, 22), (-124, -62), (-106, -58)], 35, 4)
    m.box('black', -123, -16, 6, 98, 33, 1); _pad(m, -126, -16, 100, 36, 16, 'signal')
    for i in range(5): m.slab('wood', 6 - i * 6, -6 - i * 4, 10 - i * 6, -14 - i * 4, 2.4, 35.4, .5)


def stock_carbon_light(m):
    _plate(m, 'titan'); m.barrel('carbon', -116, 24, 11, 27)
    for i in range(6): m.tube('titan' if i in (0, 5) else 'black', -6 - i * 18, -2 - i * 18, 28.6, 24, 11)
    m.profile('carbon', [(-54, 2), (-72, 2), (-122, -34), (-122, -56), (-108, -52)], 15, 3)
    m.profile('carbon', [(-108, 24), (-122, 26), (-122, -60), (-112, -58)], 26, 3)
    m.profile('black', [(-40, 23), (-104, 23), (-100, 31), (-48, 31)], 23, 4); _pad(m, -121, -16, 90, 31, 12)


def stock_chassis_precision(m):
    _plate(m, 'olive')
    m.profile('olive', [(24, 20), (-30, 20), (-30, -8), (24, -14)], 30, 3)
    m.profile('olive', [(-26, 12), (-122, 12), (-122, -2), (-26, -6)], 26, 3)
    m.profile('olive', [(-30, -34), (-22, -40), (-112, -66), (-122, -66), (-122, -54), (-44, -34)], 24, 3)
    m.profile('olive', [(-24, 0), (-38, 0), (-44, -40), (-30, -40)], 24, 2); m.box('olive', -112, -26, 16, 82, 26, 3)
    m.profile('black', [(-28, 30), (-108, 30), (-104, 43), (-94, 48), (-40, 48), (-30, 42)], 34, 6)
    for z in (-48, -88): m.post('titan', z, 8, 34, 8)
    m.turret(-68, 12, 14, 8, 1, 13); m.rail(-106, -58, -68, 18)
    m.box('steel', -122, -14, 5, 100, 32, 1); m.box('edge', -127, -14, 5, 92, 28, 1); _pad(m, -129, -14, 110, 39, 17)


# ------------------------------------------------------------------ handguards
Z1, Z2 = -82, 82


def _shell(m, mat, sides, r, sy, slot_len, gap, thick=3.6, z1=Z1, z2=Z2, skew=0, skip=()):
    """Hollow faceted tube. Each facet is a slotted plate, so light really passes through the vents."""
    half = r * np.tan(pi / sides) + .7
    def facet(p):
        p.box(mat, (z1 + z2) / 2, half * .74, z2 - z1, half * .54, thick, .9, r - thick / 2)
        p.box(mat, (z1 + z2) / 2, -half * .74, z2 - z1, half * .54, thick, .9, r - thick / 2)
        n = max(1, round((z2 - z1) / (slot_len + gap)))
        step = (z2 - z1 - gap) / n; h = half * .54
        for i in range(n + 1):
            z = z1 + gap / 2 + i * step
            a, b = z - gap / 2, z + gap / 2
            s = skew if 0 < i < n else 0
            p.profile(mat, [(a - s, -h), (b - s, -h), (b + s, h), (a + s, h)], thick - .4, .5, r - thick / 2)
    for k in range(sides):
        if k not in skip: m.turned(facet, k * 360 / sides, sy=sy)


def _collar(m, sy=.9, mat='steel', d=50, z=Z1):
    m.turned(lambda p: p.tube(mat, z - 2, z + 16, d, d - 12), sy=sy)
    m.pin('edge', z + 7, -17, 5, 44)


def handguard_lightweight_mlok(m):
    _shell(m, 'black', 8, 25.6, .89, 27, 8); _collar(m); m.rail(Z1, Z2, 21, 21)
    m.turned(lambda p: p.tube('edge', Z2 - 3, Z2 + 1, 51, 45), sy=.89)


def handguard_tactical_quadrail(m):
    _shell(m, 'fde', 8, 23.5, .97, 14, 8, skip=(0, 2, 4, 6)); _collar(m, 1, 'black', 48)
    for a in (0, 90, 180, 270):
        def side(p):
            p.box('fde', 0, 0, 164, 20, 5, 1, 22.4)
            for i in range(16): p.box('fde', -77 + i * 10.2, 0, 5.4, 21, 5.4, .5, 26.6)
        m.turned(side, a)


def handguard_carbon_freefloat(m):
    m.tube('carbon', Z1, 100, 48, 41, n=32)
    for i in range(12): m.lathe('black', [(-70 + i * 13, 24), (-69 + i * 13, 24.35), (-66 + i * 13, 24.35), (-65 + i * 13, 24), (-65 + i * 13, 23), (-70 + i * 13, 23)], n=32)
    m.tube('titan', Z1 - 2, Z1 + 14, 52, 41, n=32); m.tube('titan', 97, 104, 50, 41, n=32)
    m.rail(28, 96, 22.6, 20); m.turned(lambda p: p.rail(18, 72, 21.5, 18), 180)


def handguard_skeleton_frame(m):
    for a, sy in ((0, 1), (180, 1)):
        def side(p):
            p.box('edge', 0, 14, 164, 6, 4, 1.2, 23.6); p.box('edge', 0, -14, 164, 6, 4, 1.2, 23.6)
            for i in range(6):
                z = -70 + i * 28; d = 11 if i % 2 else -11
                p.slab('edge', z - 11, -d, z + 11, d, 5, 3.6, 1, 23.6)
        m.turned(side, a)
    for y in (19, -19.5): m.box('black', 0, y, 164, 5, 44, 1.6)
    _collar(m); m.rail(Z1, Z2, 20, 21); m.box('steel', Z2 - 3, 0, 7, 7, 51, 1.2)
    for s in (-1, 1): m.box('steel', Z2 - 3, 0, 7, 38, 4, 1, s * 23.6)


def handguard_ribbed_polymer(m):
    m.turned(lambda p: p.tube('fde', Z1, Z2, 50, 40, n=20), sy=.88)
    for i in range(15): m.turned(lambda p, i=i: p.tube('fde', -73 + i * 10, -67 + i * 10, 53, 46, n=20), sy=.88)
    m.box('fde', 0, 20, 164, 6, 26, 2)
    for z in (Z1, Z2 - 6): m.turned(lambda p, z=z: p.tube('steel', z - 1, z + 7, 54, 42, n=20), sy=.9)
    for i in range(4): m.slab('shadow', -56 + i * 34, 23.4, -44 + i * 34, 23.4, 1.2, 12, .2)


def handguard_b30_rail(m):
    _shell(m, 'black', 6, 25.4, .87, 16, 9, 4, skew=3); _collar(m, .92, 'steel', 51)
    m.rail(Z1, Z2, 20.6, 21)
    for a in (0, 180): m.turned(lambda p: [p.box('steel', -60 + i * 40, 0, 24, 11, 3, .8, 26) for i in range(4)], a)
    m.turned(lambda p: p.rail(-40, 74, 19.8, 19), 180); m.box('signal', -66, 24, 5, 3.4, 22, .4)


def handguard_honeycomb(m):
    for a in range(0, 360, 60):
        def side(p, a=a):
            h = 13.5
            for s in (-1, 1): p.box('titan', 0, s * h, 164, 4.4, 3.4, .8, 23)
            for i in range(9):
                z = -72.5 + i * 18.1
                for u in (-1, 1):
                    p.strut('titan', z + u * 9, -h, z, -4.5, 3.4, 3, 23); p.strut('titan', z, 4.5, z + u * 9, h, 3.4, 3, 23)
                p.strut('titan', z, -5, z, 5, 3.4, 3, 23)
        m.turned(side, a, sy=.91)
    _collar(m, .93, 'black', 51); m.turned(lambda p: p.tube('black', Z2 - 7, Z2 + 1, 52, 44), sy=.93); m.rail(Z1, Z2, 21, 21)


def handguard_walnut_classic(m):
    for s in (-1, 1):
        m.profile('wood', [(-80, -18), (-76, 17), (66, 17), (80, 10), (80, -13), (58, -19), (-20, -22), (-62, -22)], 15, 5, s * 18)
        for i in range(3): m.slab('shadow', -40 + i * 34, 3, -20 + i * 34, 3, 7, 2, .5, s * 25.2)
    m.box('wood', 0, -19.5, 150, 6, 32, 2); m.box('wood', -4, 18, 142, 7, 30, 3)
    for z in (Z1 - 1, Z2 - 9): m.box('steel', z + 5, -1, 11, 45, 53, 3)
    for i in range(4): m.post('shadow', -48 + i * 30, 20, 21.8, 9)


def handguard_heat_shield(m):
    _shell(m, 'olive', 8, 24.6, .91, 12, 11); _collar(m, .95, 'steel', 50)
    for i in range(6): m.turned(lambda p, i=i: p.tube('heat', -62 + i * 25, -58 + i * 25, 52.4, 47), sy=.91)
    m.rail(-60, 70, 21, 20); m.turned(lambda p: p.tube('steel', Z2 - 6, Z2 + 1, 51.5, 44), sy=.93)


# ------------------------------------------------------------------ lasers
def _side_clamp(m, s, length=40):
    m.box('steel', 0, 0, length, 15, 7, 1.2, s * 1.5)
    for u in (-.3, .3): m.pin('edge', u * length, 0, 6, 9, s * 1.5)


def laser_red_peq15(m):
    _side_clamp(m, 1, 46); m.profile('fde', [(-34, -8), (30, -8), (33, -5), (33, 6), (26, 9), (-30, 9), (-34, 5)], 22, 2, 14)
    m.barrel('black', 30, 39, 1.5, 11, 6, 18.5); m.barrel('black', 30, 38, 1.5, 9, 5, 8)
    m.box('black', -4, 9.6, 22, 3, 13, 1, 14); m.box('rubber', -4, 11.2, 14, 1.4, 8, .4, 14)
    m.post('steel', -22, 8, 12.5, 11, 14); m.post('edge', 17, 8, 11.5, 6, 19); m.pin('edge', 17, 1, 6, 3, 26)
    for i in range(5): m.box('black', -26 + i * 11, -3, 6, 7, 23, .5, 14)


def laser_green_perst4(m):
    _side_clamp(m, 1, 40); m.profile('black', [(-28, -7), (28, -7), (30, 4), (24, 8), (-24, 8), (-28, 4)], 20, 2, 12.5)
    m.barrel('steel', 27, 37, 1, 12, 7, 15.5); m.box('steel', -2, 8.4, 40, 2.6, 15, .8, 12.5)
    m.post('edge', -16, 9, 13.5, 10, 12.5); m.box('rubber', 6, 10, 14, 2, 9, .6, 12.5)
    for i in range(6): m.box('steel', -20 + i * 7, 0, 2, 11, 21.4, .4, 12.5)


def laser_ir_tactical(m):
    _side_clamp(m, 1, 48); m.profile('olive', [(-35, -9), (32, -9), (35, -5), (35, 7), (28, 10), (-32, 10), (-35, 6)], 24, 2.4, 14)
    m.barrel('black', 32, 40, 2, 11, 6, 18.5); m.barrel('steel', 32, 44, 1, 13, 9, 7.5)
    m.box('black', -4, 10.6, 26, 3, 16, 1, 14); m.post('steel', -24, 9, 14, 12, 14); m.barrel('rubber', -44, -34, 2, 7, x=14)
    for i in range(3): m.slab('black', -18 + i * 14, -1, -8 + i * 14, -1, 6, 25, .5, 14)


def laser_violet_compact(m):
    _side_clamp(m, 1, 32); m.box('black', 1, 0, 40, 19, 18, 4, 11.5); m.barrel('steel', 18, 31, 1.5, 14, 8, 11.5)
    m.box('edge', -2, 0, 28, 13, 3, 1, 20.5); m.pin('rubber', -10, 0, 8, 3, 22.5)
    for i in range(3): m.box('shadow', -2 + i * 6, 9.4, 3, 1.4, 12, .2, 11.5)


def laser_blue_slim(m):
    _side_clamp(m, 1, 36); m.barrel('titan', -36, 34, 1, 14, 0, 12); m.barrel('black', 32, 41, 1, 16, 8, 12)
    for i in range(5): m.tube('black', -22 + i * 8, -18 + i * 8, 15.6, 12, 1, 12)
    m.barrel('steel', -40, -34, 1, 12, x=12); m.profile('steel', [(-14, -9), (14, -9), (18, 3), (-18, 3)], 10, 1.4, 7)


def laser_amber_combo(m):
    _side_clamp(m, 1, 50); m.profile('black', [(-36, -13), (28, -13), (34, -8), (34, 8), (24, 13), (-30, 13), (-36, 7)], 21, 3, 13)
    m.barrel('steel', 32, 40, 6, 10, 6, 16); m.barrel('steel', 32, 41, -5.5, 13, 9, 12)
    m.profile('signal', [(-24, -5), (12, -5), (18, 5), (-20, 5)], 22, 1, 13)
    m.box('rubber', -6, 13.6, 24, 2.6, 12, .8, 13); m.post('edge', 18, 12, 16, 7, 13); m.barrel('black', -40, -35, -2, 15, x=13)


# ------------------------------------------------------------------ flashlights
def _torch(m, x, d, rear, front, tint='black', fins=4, head=1.2, y=0, lens=True):
    m.barrel(tint, rear, front - 22, y, d * .86, 0, x); m.barrel('steel', rear - 3, rear + 8, y, d * .95, 0, x)
    m.barrel('rubber', rear - 6, rear - 2, y, d * .6, 0, x)
    m.lathe(tint, [(front - 24, d * .43), (front - 15, d * head / 2), (front - 1, d * head / 2), (front, d * head / 2 - 1), (front, d * head * .40), (front - 3, d * head * .40), (front - 3, .5), (front - 24, .5)], y, x)
    for i in range(fins): m.tube('steel', front - 28 - i * 4.4, front - 25.6 - i * 4.4, d * 1.04, d * .7, y, x)
    for i in range(6):
        a = i * pi / 3
        m.box('edge', front + .2, y + sin(a) * d * head * .45, 2.6, 2.4, 2.4, .5, x + cos(a) * d * head * .45)


def flashlight_tactical_surefire(m):
    _side_clamp(m, -1, 38); _torch(m, -11.1, 14.5, -30, 35.6)
    m.tube('steel', -14, -6, 17, 12, 0, -11.1)


def flashlight_highpower_flood(m):
    _side_clamp(m, -1, 42); _torch(m, -12.8, 17.5, -34, 41, 'fde', 5, 1.28)


def flashlight_twin_lamp(m):
    _side_clamp(m, -1, 38); m.box('black', -5, 0, 44, 29, 14, 4, -11.5)
    for y in (-8.2, 8.2): _torch(m, -11.5, 13, -20, 37, 'black', 2, 1.16, y)
    m.box('rubber', -28, 0, 5, 16, 10, 1, -11.5)


def flashlight_long_throw(m):
    _side_clamp(m, -1, 46); _torch(m, -13.5, 15, -48, 24, 'titan', 3, 1.1)
    m.lathe('titan', [(14, 7.4), (30, 12.5), (48, 13), (50, 12), (50, 10.6), (46, 10.6), (46, .5), (14, .5)], 0, -13.5)
    for i in range(3): m.tube('black', 29 + i * 5, 31.4 + i * 5, 27, 22, 0, -13.5)


def flashlight_red_night(m):
    _side_clamp(m, -1, 36); m.box('olive', -4, 0, 46, 20, 15, 4, -11); _torch(m, -11, 14, -22, 34, 'olive', 2, 1.25)
    m.tube('signal', 27, 30, 19, 15, 0, -11); m.box('rubber', -8, 10.6, 16, 2, 9, .6, -11)


# ------------------------------------------------------------------ accessories (new slot, left side)
def accessory_rangefinder(m):
    _side_clamp(m, -1, 40); m.profile('black', [(-28, -13), (22, -13), (28, -8), (28, 9), (20, 14), (-24, 14), (-28, 9)], 17, 3, -11)
    m.barrel('steel', 25, 32, 5.5, 13, 9, -11); m.barrel('steel', 25, 31, -6.5, 9, 6, -11)
    m.box('steel', -29, 3, 4, 14, 13, 1, -11); m.box('glass', -31, 3, 1.2, 10, 10, .2, -11)
    for i in range(3): m.post('rubber', -14 + i * 9, 13, 16, 6, -11)
    m.profile('fde', [(-18, -7), (14, -7), (18, 7), (-14, 7)], 18.4, .9, -11)


def accessory_counterweight(m):
    _side_clamp(m, -1, 44); m.barrel('titan', -27, 27, 0, 17, 0, -11.5)
    for i in range(6): m.tube('steel', -24 + i * 8.6, -19 + i * 8.6, 19.6, 14, 0, -11.5)
    m.barrel('edge', 26, 30, 0, 12, 0, -11.5, 6); m.barrel('edge', -30, -26, 0, 12, 0, -11.5, 6)


def accessory_shell_holder(m):
    m.box('black', 0, 0, 58, 30, 4, 1.2, -2); m.rivet(-25, 11, 8, 5); m.rivet(25, 11, 8, 5)
    for i in range(5):
        z = -23 + i * 11.5
        m.post('red_shell', z, -20, 19, 9.6, -8.6, 16); m.post('brass', z, -27, -18, 10.2, -8.6, 16)
        m.post('brass', z, -28.4, -26.6, 11.2, -8.6, 16)
        m.box('rubber', z, 2, 11, 11, 11.6, 1.6, -8)


def accessory_damper(m):
    _side_clamp(m, -1, 44); m.barrel('steel', -28, 2, 0, 14, 0, -11); m.barrel('edge', 0, 26, 0, 7, 0, -11)
    for i in range(7): m.tube('signal', 2 + i * 3.6, 4.2 + i * 3.6, 14.4, 8, 0, -11)
    m.box('black', 28, 0, 7, 17, 17, 2, -10); m.box('black', -29, 0, 7, 17, 17, 2, -10); m.pin('edge', 28, 0, 6, 18, -10)


def accessory_quick_sling(m):
    _side_clamp(m, -1, 30); m.pin('edge', 0, 0, 14, 7, -7, 18)
    m.profile('edge', [(-13, -2), (13, -2), (13, -6), (-13, -6)], 4, .9, -11)
    for z in (-12, 12): m.box('edge', z, -11, 4, 20, 4, 1, -11)
    m.box('edge', 0, -20, 28, 4, 4, 1, -11)
    m.profile('fde', [(-10, -17), (10, -17), (11, -24), (8, -52), (-4, -66), (-14, -58), (-8, -40)], 3, .8, -11)
    m.box('black', 0, -29, 23, 6, 6, 1.2, -11)


# ------------------------------------------------------------------ magazines
def mag_drum(m):
    # Origin = heel of the box magazine. The twin drums hug it from both sides.
    m.box('black', 0, 12, 58, 40, 33, 3); m.box('black', 0, -10, 44, 22, 36, 3)
    for s in (-1, 1):
        def d(p):
            p.cylinder('black', (0, 0, -26), (0, 0, 26), 58, 32); p.cylinder('steel', (0, 0, 25), (0, 0, 30), 47, 32)
            p.cylinder('steel', (0, 0, -30), (0, 0, -25), 47, 32); p.cylinder('edge', (0, 0, 29), (0, 0, 33), 14, 16)
            for i in range(12):
                a = i * pi / 6
                p.box('rubber', 0, sin(a) * 29, 40, 3.4, 3.4, .8, cos(a) * 29)
            for i in range(6):
                a = i * pi / 3
                p.box('shadow', 30, sin(a) * 16, 1.2, 5, 5, .4, cos(a) * 16)
        m.turned(d, x=s * 34, y=-14)


PARTS = {k: f for k, f in list(globals().items()) if callable(f) and k.split('_')[0] in
         ('optic', 'muzzle', 'grip', 'barrel', 'stock', 'handguard', 'laser', 'flashlight', 'accessory', 'mag')}


def render(part, w, h):
    """Small z-buffer preview, 3/4 view. Returns an RGB array."""
    tris, cols = [], []
    for name, t in part.groups.items():
        t = np.array(t, float); tris.append(t); cols.append(np.tile([c for c in bytes.fromhex(PALETTE[name][0])], (len(t), 1)))
    t = np.vstack(tris); cols = np.vstack(cols).astype(float) * 1.35 + 18
    f = np.array([-.72, .36, .60]); f /= np.linalg.norm(f)
    r = np.cross([0, 1, 0], f); r /= np.linalg.norm(r); u = np.cross(f, r)
    p = np.stack([t @ -r, t @ u, t @ f], -1)
    n = np.cross(t[:, 1] - t[:, 0], t[:, 2] - t[:, 0]); n /= np.maximum(1e-9, np.linalg.norm(n, axis=1))[:, None]
    front = n @ f > 0; p, n, cols = p[front], n[front], cols[front]
    key = np.array([-.4, .8, .45]); key /= np.linalg.norm(key)
    shade = .38 + .75 * np.clip(n @ key, 0, 1) + .22 * np.clip(n @ f, 0, 1) ** 3
    rgb = np.clip(cols * shade[:, None], 0, 255)
    lo, hi = p.reshape(-1, 3).min(0), p.reshape(-1, 3).max(0); s = min((w - 14) / (hi[0] - lo[0]), (h - 30) / (hi[1] - lo[1]))
    X = (p[..., 0] - (lo[0] + hi[0]) / 2) * s + w / 2; Y = h / 2 + 8 - (p[..., 1] - (lo[1] + hi[1]) / 2) * s; Z = p[..., 2]
    img = np.full((h, w, 3), 34, np.uint8); zb = np.full((h, w), -1e9)
    for x, y, z, c in zip(X, Y, Z, rgb):
        x0, x1, y0, y1 = int(max(0, x.min())), int(min(w - 1, x.max() + 1)), int(max(0, y.min())), int(min(h - 1, y.max() + 1))
        d = (y[1] - y[2]) * (x[0] - x[2]) + (x[2] - x[1]) * (y[0] - y[2])
        if abs(d) < 1e-9 or x1 < x0 or y1 < y0: continue
        gx, gy = np.meshgrid(np.arange(x0, x1 + 1), np.arange(y0, y1 + 1))
        a = ((y[1] - y[2]) * (gx - x[2]) + (x[2] - x[1]) * (gy - y[2])) / d; b = ((y[2] - y[0]) * (gx - x[2]) + (x[0] - x[2]) * (gy - y[2])) / d
        zz = a * z[0] + b * z[1] + (1 - a - b) * z[2]; sub = zb[y0:y1 + 1, x0:x1 + 1]
        ok = (a >= -.001) & (b >= -.001) & (a + b <= 1.001) & (zz > sub); sub[ok] = zz[ok]; img[y0:y1 + 1, x0:x1 + 1][ok] = c
    return img


if __name__ == '__main__':
    dest = Path(__file__).resolve().parent / 'staging'; dest.mkdir(exist_ok=True)
    built = {}
    for key, build in PARTS.items():
        p = Part(); build(p); built[key] = p
        levels = []
        for lod in (1, 2):
            q = Part(); q.lod = lod; build(q); q.fold(); levels.append(q)
        tris, lo, hi = p.export(key, dest, levels)
        print('%-30s %5d tris  x %4d..%-4d y %4d..%-4d z %4d..%-4d' % (key, tris, lo[0], hi[0], lo[1], hi[1], lo[2], hi[2]))
    if '--install' in sys.argv:
        for key in PARTS:
            for ext in ('.dwmesh', '.dwlod'): (PLUGIN / ('att_dw_%s%s' % (key, ext))).write_bytes((dest / ('att_dw_%s%s' % (key, ext))).read_bytes())
        print('installed', len(PARTS))
    if '--sheet' in sys.argv:
        from PIL import Image, ImageDraw
        only = sys.argv[sys.argv.index('--sheet') + 2:]; keys = [k for k in built if not only or any(k.startswith(o) for o in only)]
        cols, w, h = 5, 254, 172
        for page in range(0, len(keys), 20):
            sheet = Image.new('RGB', (cols * w, 4 * h), (22, 22, 24)); d = ImageDraw.Draw(sheet)
            for i, k in enumerate(keys[page:page + 20]):
                x, y = i % cols * w, i // cols * h
                sheet.paste(Image.fromarray(render(built[k], w - 4, h - 4)), (x + 2, y + 2)); d.text((x + 6, y + 4), k, fill=(255, 200, 120))
            sheet.save(sys.argv[sys.argv.index('--sheet') + 1].replace('.png', '_%d.png' % (page // 20)))
