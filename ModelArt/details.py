"""Small hardware laid on the finished bodies. Every part is probed onto the real surface, so nothing floats."""
import numpy as np

AK = ('akm', 'aks74u', 'vityaz', 'rpk74', 'ak12', 'saiga12','ak74','ak74m','ak200','vepr12')
AR = ('hk416', 'm4a1', 'm110')
PISTOL = ('g19', 'aps', 'deagle')


class Fitter:
    def __init__(self, m):
        self.m = m
        self.t = np.concatenate([np.array(v, float) for k, v in m.groups.items() if not k.startswith('mag')])
        self.count = 0

    def probe(self, z, y, side):
        t = self.t
        a, b, c = t[:, 0], t[:, 1], t[:, 2]
        area = (b[:, 2] - a[:, 2]) * (c[:, 1] - a[:, 1]) - (c[:, 2] - a[:, 2]) * (b[:, 1] - a[:, 1])
        with np.errstate(divide='ignore', invalid='ignore'):
            u = ((z - a[:, 2]) * (c[:, 1] - a[:, 1]) - (c[:, 2] - a[:, 2]) * (y - a[:, 1])) / area
            v = ((b[:, 2] - a[:, 2]) * (y - a[:, 1]) - (z - a[:, 2]) * (b[:, 1] - a[:, 1])) / area
            hit = (abs(area) > 1e-6) & (u >= -1e-6) & (v >= -1e-6) & (u + v <= 1 + 1e-6)
        if not hit.any():
            return None
        u, v = u[hit], v[hit]
        x = ((1 - u - v) * a[hit, 0] + u * b[hit, 0] + v * c[hit, 0]) * side
        return x.max() if x.max() > 0 else None

    def flat(self, z, y, r, side, slack=.35):
        xs = [self.probe(z + r * p, y + r * q, side) for p, q in ((0, 0), (1, 0), (-1, 0), (0, 1), (0, -1))]
        return None if None in xs or max(xs) - min(xs) > slack else max(xs)

    def disc(self, mat, z, y, d, proud, side, x, n=16):
        self.m.pin(mat, z, y, d, proud + 1.2, side * (x + (proud - 1.2) / 2), n)

    def screw(self, z, y, d=6, sides=(-1, 1)):
        for s in sides:
            x = self.flat(z, y, d * .6, s)
            if x is None: continue
            self.disc('shadow', z, y, d + 1.4, .25, s, x)
            self.disc('edge', z, y, d, .8, s, x)
            self.disc('shadow', z, y, d * .52, 1., s, x, 6)
            self.count += 1

    def weld(self, z, y, d=5.5, mat='steel', sides=(-1, 1)):
        for s in sides:
            x = self.flat(z, y, d * .5, s)
            if x is None: continue
            self.disc(mat, z, y, d, .35, s, x, 12)
            self.count += 1

    def line(self, mat, z1, y1, z2, y2, h=1.4, proud=.3, sides=(-1, 1)):
        """Groove or rib following a flat side; runs that leave the surface are dropped."""
        n = max(1, int(np.hypot(z2 - z1, y2 - y1) / 6))
        for s in sides:
            run = []
            for i in range(n + 2):
                f = min(i / n, 1)
                x = self.flat(z1 + (z2 - z1) * f, y1 + (y2 - y1) * f, h * .5, s) if i <= n else None
                if x is not None and (not run or abs(run[-1][2] - x) < .1):
                    run.append((z1 + (z2 - z1) * f, y1 + (y2 - y1) * f, x))
                    continue
                if len(run) > 1:
                    a, b = run[0], run[-1]
                    self.m.slab(mat, a[0], a[1], b[0], b[1], h, proud + .6, .15, s * (max(p[2] for p in run) + (proud - .6) / 2))
                    self.count += 1
                run = [] if x is None else [(z1 + (z2 - z1) * f, y1 + (y2 - y1) * f, x)]


def _ak(m, f, id):
    for z in (-52, -34, 128, 142, 172):
        f.weld(z, 26)
    f.weld(150, 38); f.weld(172, 32)
    m.slab('steel', 104, 37, 128, 37, 8, 37.2, .5)          # magazine well dimple
    m.slab('shadow', 108, 37, 124, 37, 3.4, 37.7, .2)
    f.line('shadow', -60, 15, 52, 9.5, 1.2)                 # folded lower edge
    for y in (47, 41, 35):                                   # selector stops
        f.line('accent', 109, y + 9, 114, y + 9, 1.1, .2, (1,))
    for i in range(5):                                       # recoil spring button and cover ribs
        f.line('steel', -24 + 34 * i, 63, -24 + 34 * i, 75, 3, .5, (-1,))
    m.pin('edge', 181, 74, 5, 33)                           # rear sight leaf axis
    m.rod('shadow', 165, 64, 200, 64, 3, -13)
    if id in ('ak12', 'vityaz', 'saiga12'):
        for z in (222, 262, 302, 342): f.screw(z, 34, 5)
    else:
        for z in (196, 330): f.line('shadow', z, 34, z, 52, 1.2)
        f.screw(-300, -10, 6); f.screw(0, -40, 7)


def _ar(m, f, id):
    # Forward assist, ejection cover hinge, magazine catch, castle nut and detents.
    for d, w, mat in ((15, 9, 'steel'), (11, 13, 'edge')):
        m.cylinder(mat, (15, 47, -20), (15 + w, 47, -20 - w * .6), d, 18)
    m.rod('edge', 52, 40, 132, 40, 3.2, 18, 10)
    for z in (56, 90, 128): m.rod('steel', z - 3, 40, z + 3, 40, 5, 18, 10)
    f.line('edge', 82, 24, 90, 24, 9, 1.2, (1,)); f.line('shadow', 82, 24, 90, 24, 1.2, 1.5, (1,))
    f.line('shadow', -44, 40.5, 172, 40.5, 1)                # upper / lower parting line
    for z, y in ((-33, 32), (152, 32)): f.screw(z, y, 6)
    for z in (-12, 20, 52): f.weld(z, 12, 3.4, 'edge')
    m.box('steel', -49, 67, 13, 5, 31, 1)                   # charging handle wings
    m.slab('edge', -52, 67, -44, 67, 4, 9, .8, -18)
    if id == 'm4a1':
        for a in range(0, 360, 60):
            c, s = np.cos(np.radians(a)), np.sin(np.radians(a))
            m.box('shadow', -54, 52 + 17.6 * s, 6, 3, 3, 0, 17.6 * c)
    for z in range(205, 480, 45): f.screw(z, 31, 4.6)


def _pistol(m, f, id):
    if id == 'g19':
        for i in range(6): m.slab('steel', 112 + 4 * i, 46, 114 + 4 * i, 60, 1.6, 28.2, .25)
        m.slab('steel', 28, 55, 52, 55, 5, 1.6, .3, 13.6)     # extractor
        m.slab('shadow', 38, 22, 40, 10, 2, 9)                # trigger safety blade
        for z in (100, 109, 118): m.box('shadow', z, 25, 3.5, 3, 24, .3)
        m.pin('edge', 60, 33, 4.5, 30.4); m.pin('edge', 24, 32, 4, 30.4)
        for i in range(6):
            for j in range(4): f.weld(-20 + j * 7 - i * 1.6, -12 - 7 * i, 2.4, 'black')
    elif id == 'aps':
        for i in range(6): m.slab('steel', -30 + 5 * i, 44, -30 + 5 * i, 60, 1.7, 29.4, .25)
        m.slab('steel', 34, 57, 62, 57, 5, 1.6, .3, 14)
        m.pin('edge', 34, 30, 5, 30.4); m.pin('edge', 88, 30, 5, 30.4)
        f.screw(-14, -62, 5)
    else:
        for z in (112, 134, 156, 178): f.line('shadow', z, 43, z + 14, 43, 3, .3)
        m.pin('edge', 72, 29, 5, 35.6); m.pin('edge', -14, 24, 5, 36)
        m.slab('steel', 22, 60, 50, 60, 6, 1.8, .3, 17)
        f.screw(-24, -48, 5)


def _bolt(m, f, id):
    # Precision rifles: action screws, bolt handle knurl, flutes and adjustment wheels.
    if id == 'm82':
        for z in (-110, -70, -10, 60, 120, 200, 240, 300, 350): f.screw(z, 78, 5.5)
        f.line('shadow', -140, 37, 375, 37, 1.3)
        for z in range(478, 920, 36): f.line('shadow', z, 56, z + 20, 56, 4, .2)
        m.pin('edge', -122, 36, 9, 57)
        return
    bore = 58 if id == 'awm' else 55
    for z in (-20, 24, 60, 176): f.screw(z, 34, 6.5)
    f.line('shadow', -90, 44, 200, 44, 1.2)
    if id == 'awm':
        for y in (52, 64):
            for x in (-11, 11): m.slab('shadow', 300, y, 760, y, 3, 1.6, .3, x)
        for i in range(5): m.pin('shadow', -46, 12, 26.6, 1.6, 34 + 4.4 * i, 16)
        for z in (230, 300, 340): f.screw(z, 25, 5)
    else:
        for z in range(390, 625, 26): m.barrel('black', z, z + 2.4, bore, 48.7)
        for z in (190, 310): f.screw(z, 14, 5)
    for y in (-30, -6, 18, 42): f.line('shadow', -290, y, -262, y, 1.6)


def _mg(m, f, id):
    for z in (-44, -8, 60, 110, 205, 226): f.weld(z, 26); f.weld(z, 62)
    for z in (12, 100, 180): f.screw(z, 20, 6)
    f.line('shadow', -48, 67.5, 240, 67.5, 1.4)              # feed cover seam
    top = 90 if id == 'pkp' else 84
    for z in range(-10, 190, 25): f.line('steel', z, top - 10, z + 12, top - 10, 3.5, .7)
    bore = 62 if id == 'pkp' else 58
    for z in range(430, 670, 40): m.barrel('edge', z, z + 3, bore, 36 if id == 'pkp' else 24)


def _rest(m, f, id):
    if id == 'scarh':
        for z in (-30, 40, 150, 184, 270, 330): f.screw(z, 74 if z < 200 else 29, 5.5)
        f.line('shadow', -46, 39, 200, 39, 1.2)
        for z in (-250, -200, -120): f.screw(z, 60, 5)
        for y in (-40, -10, 20, 48): f.line('shadow', -286, y, -270, y, 1.6)
    elif id == 'x95':
        for z in (-250, -120, 10, 100, 200): f.screw(z, 72, 5.5)
        f.line('shadow', -290, 78, 60, 78, 1.3)
        for i in range(7): f.line('shadow', -300 + 9 * i, 5, -296 + 9 * i, 40, 1.5)
    elif id in ('asval', 'vss'):
        for z in (-46, 6, 60, 120, 150): f.weld(z, 44)
        for z in range(330, 500, 14): m.pin('shadow', z, 55, 4.6, 41.4)
        for z in range(337, 500, 28): m.pin('shadow', z, 64, 4, 37.4)
        for z in (200, 270): f.screw(z, 14, 5)
        for y in (0, 34): f.line('shadow', -290, y, -262, y, 1.4)
    elif id == 'mp5sd':
        for z in (-40, 20, 66, 150): f.weld(z, 40)
        f.line('steel', -40, 34, 140, 34, 2.4, .6)
        for z in range(366, 480, 12): m.barrel('black', z, z + 2, 55, 44.7)
        for z in (-30, 60): f.screw(z, 28, 5)
    elif id == 'p90':
        for z in (-270, -200, -40, 140): f.screw(z, 58, 6)
        f.line('shadow', -275, 61, 160, 61, 1.3)
        for i in range(8): f.line('shadow', -262 + 9 * i, -30, -262 + 9 * i, 0, 1.6)
        for i in range(6): f.weld(4 - i, 4 - 9 * i, 3, 'black')
    elif id in ('mp7', 'vector'):
        for z in (-50, 20, 60, 110, 160, 200): f.screw(z, 58, 5.2); f.screw(z, 24, 4.6)
        f.line('shadow', -60, 40, 215, 40, 1.2)
        for z in range(150, 320, 16): f.line('shadow', z, 14, z, 30, 1.8)
    elif id == 'ks23':
        for z in (30, 60, 110, 190): f.weld(z, 14)
        for z in range(250, 620, 60): m.barrel('edge', z, z + 2.5, 55, 36)
        f.screw(-60, -8, 7); f.screw(-300, -40, 6)
        f.line('shadow', 20, 68, 205, 68, 1.2)


def dress(m, id):
    f = Fitter(m)
    group = _ak if id in AK else _ar if id in AR else _pistol if id in PISTOL else _bolt if id in ('m82', 'awm', 'dvl10') else _mg if id in ('pkp', 'm249') else _rest
    group(m, f, id)
    return f.count
