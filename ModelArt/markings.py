"""Receiver markings: flat stroke lettering laid on whatever flat side surface the finished gun offers."""
import numpy as np

# Strokes on a 2 x 4 cell, points as xy digit pairs, strokes separated by spaces.
FONT = {
    '0': '0024 0004242000', '1': '031410 0020', '2': '03042422020020', '3': '0424200020 0222', '4': '04022220 2224',
    '5': '240402222000', '6': '240400202202', '7': '042410', '8': '0004242000 0222', '9': '200020240402 0222 2420',
    'A': '000314232000 0222', 'B': '0004142313021221201000', 'C': '24040020', 'D': '00041423211000', 'E': '24040020 0212',
    'F': '240400 0212', 'G': '240400202212', 'H': '0004 2024 0222', 'I': '1014', 'K': '0004 240220', 'L': '040020',
    'M': '0004122420', 'N': '00042024', 'O': '0004242000', 'P': '0004242202', 'R': '0004242202 1220', 'S': '240402222000',
    'T': '0424 1410', 'U': '04002024', 'V': '041024', 'W': '0400122024', 'X': '0024 0420', 'Y': '041224 1210', 'Z': '04240020',
    '.': '1011', '-': '0222', '/': '0024', ' ': ''}
CALIBRE = {
    'ak74':'5.45X39', 'ak74m':'5.45X39', 'ak200':'5.45X39', 'urgi':'5.56X45', 'uar10':'7.62X51', 'svd':'7.62X54R',
    'pkm':'7.62X54R', 'm60':'7.62X51', 'g17':'9X19', 'm1911':'.45', 'mp153':'12/76', 'm4super':'12/76',
    'vepr12':'12/76', 'rgm40':'40', 'rpg7':'40',
    'akm': '7.62X39', 'aks74u': '5.45X39', 'vityaz': '9X19', 'rpk74': '5.45X39', 'ak12': '5.45X39', 'saiga12': '12/76',
    'hk416': '5.56X45', 'm4a1': '5.56X45', 'scarh': '7.62X51', 'm110': '7.62X51', 'x95': '5.56X45', 'asval': '9X39',
    'vss': '9X39', 'mp5sd': '9X19', 'dvl10': '7.62X51', 'm82': '12.7X99', 'pkp': '7.62X54R', 'm249': '5.56X45',
    'awm': '8.6X70', 'mp7': '4.6X30', 'p90': '5.7X28', 'vector': '.45', 'ks23': '23X75R', 'aps': '9X18', 'g19': '9X19', 'deagle': '.50'}
Z0, Y0, DZ, DY = -70., -20., 1.5, 1.
NZ, NY = 180, 115


def depth_map(groups, side):
    """Outermost |x| and its material index over the side view."""
    depth, owner = np.full((NY, NZ), -1e9), np.full((NY, NZ), -1)
    for g, name in enumerate(groups):
        t = np.array(groups[name], float)
        X, Y, Z = t[..., 0] * side, (t[..., 1] - Y0) / DY, (t[..., 2] - Z0) / DZ
        area = (Z[:, 1] - Z[:, 0]) * (Y[:, 2] - Y[:, 0]) - (Z[:, 2] - Z[:, 0]) * (Y[:, 1] - Y[:, 0])
        keep = (abs(area) > 1e-6) & (Z.max(1) > 0) & (Z.min(1) < NZ - 1) & (Y.max(1) > 0) & (Y.min(1) < NY - 1) & (X.max(1) > 0)
        for i in np.nonzero(keep)[0]:
            z, y, a = Z[i], Y[i], area[i]
            z0, z1 = max(0, int(np.ceil(z.min()))), min(NZ - 1, int(z.max()))
            y0, y1 = max(0, int(np.ceil(y.min()))), min(NY - 1, int(y.max()))
            if z0 > z1 or y0 > y1:
                continue
            gz, gy = np.arange(z0, z1 + 1)[None, :], np.arange(y0, y1 + 1)[:, None]
            b1 = ((gz - z[0]) * (y[2] - y[0]) - (z[2] - z[0]) * (gy - y[0])) / a
            b2 = ((z[1] - z[0]) * (gy - y[0]) - (gz - z[0]) * (y[1] - y[0])) / a
            b0 = 1 - b1 - b2
            d = b0 * X[i, 0] + b1 * X[i, 1] + b2 * X[i, 2]
            tile = depth[y0:y1 + 1, z0:z1 + 1]
            m = (b0 >= -1e-6) & (b1 >= -1e-6) & (b2 >= -1e-6) & (d > tile)
            tile[m] = d[m]
            owner[y0:y1 + 1, z0:z1 + 1][m] = g
    return depth, owner


def place(m, depth, allowed, side, text, h):
    cell = h * .5
    pitch = cell * 1.5
    length = pitch * len(text) - cell * .5
    w, t = int(np.ceil((length + 4) / DZ)), int(np.ceil((h + 2.5) / DY))
    best = None
    for r in range(NY - t):
        for c in range(NZ - w):
            if not allowed[r, c] or not allowed[r + t, c + w]:
                continue
            if not allowed[r:r + t + 1, c:c + w + 1].all() or np.ptp(depth[r:r + t + 1, c:c + w + 1]) > .05:
                continue
            score = abs(Z0 + (c + w / 2) * DZ - 55) + 2 * abs(Y0 + (r + t / 2) * DY - 38)
            if best is None or score < best[0]:
                best = score, r, c
    if best is None:
        return False
    _, r, c = best
    allowed[max(0, r - 1):r + t + 2, max(0, c - 1):c + w + 2] = False
    x = (depth[r, c] + .12) * side
    mid, y = Z0 + (c + w / 2) * DZ, Y0 + (r + t / 2) * DY - h / 2
    pen = h * .055
    for i, ch in enumerate(text):
        for stroke in FONT[ch].split():
            p = [np.array([mid + side * (-length / 2 + i * pitch + int(stroke[k]) * cell / 2), y + int(stroke[k + 1]) * h / 4]) for k in range(0, len(stroke), 2)]
            for a, b in zip(p, p[1:]):
                u = (b - a) / np.linalg.norm(b - a)
                n = np.array([-u[1], u[0]]) * pen
                q = [(x, v[1], v[0]) for v in (a - u * pen + n, b + u * pen + n, b + u * pen - n, a - u * pen - n)]
                if np.cross(np.subtract(q[1], q[0]), np.subtract(q[2], q[0]))[0] * side < 0:
                    q.reverse()
                m.quad('accent', *q)
    return True


def stamp(m, key):
    from art import PISTOLS
    pistol = key in PISTOLS
    good = {'black', 'fde', 'olive', 'wood', 'sand', 'parker'} | (set() if pistol else {'steel','oxide'})
    if key == 'deagle':
        good.add('edge')
    names = list(m.groups)
    serial = 'DW ' + '%06d' % (sum(ord(c) * 7919 ** (i + 1) for i, c in enumerate(key)) % 1000000)
    done = []
    for side, lines in ((-1, ('CAL ' + CALIBRE[key], serial)), (1, (serial,))):
        depth, owner = depth_map(m.groups, side)
        allowed = np.isin(owner, [i for i, n in enumerate(names) if n in good])
        for line in lines:
            done.append(next((h for h in (5, 4, 3, 2.2) if place(m, depth, allowed, side, line, h)), 0))
    return done
