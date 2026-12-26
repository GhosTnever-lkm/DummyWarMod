"""Compare rig points of two DWM1 weapon sets (before/after an art change) and check the DWL1 distance levels.

Usage: check_rig.py <before dir> <after dir>
Rig points mirror CustomWeaponMeshBuilder.CalibrateDwMeshRigPoints: muzzle, iron-sight tops, bounds and the
magazine pivot. Optic seating and mounts depend on them, so a level of detail change must not move them.
Exit code 1 lists every weapon that moved more than the tolerance.
"""
import struct, sys
from pathlib import Path
import numpy as np

TOL = 0.0006  # metres; the optic calibration rounds to a millimetre
PISTOL, SHOTGUN, BULLPUP = ('deagle', 'aps', 'g19'), ('ks23', 'saiga12'), ('p90', 'x95')


def load(path):
    d = Path(path).read_bytes()
    assert d[:4] == b'DWM1', path
    count, pos, subs = struct.unpack_from('<I', d, 4)[0], 8, []
    for _ in range(count):
        n = struct.unpack_from('<6fI', d, pos)[6]; pos += 28
        subs.append(np.frombuffer(d, '<f4', n * 3, pos).reshape(-1, 3)); pos += n * 32
    rest = d[pos:]
    tag, pivot, bore = 255, None, None
    if rest[:4] == b'ART1':
        tag, _, px, py, pz, bore = struct.unpack_from('<BB4f', rest, 4); pivot = (px, py, pz)
    return subs, tag, pivot, bore


def load_lods(path, count):
    d = Path(path).read_bytes()
    magic, levels, subs = struct.unpack_from('<4sII', d, 0)
    assert magic == b'DWL1' and subs == count, (path, magic, subs, count)
    pos, out = 12, []
    for _ in range(levels):
        level = []
        for _ in range(subs):
            n = struct.unpack_from('<I', d, pos)[0]; pos += 4
            assert n % 3 == 0 and n <= 65000, (path, n)
            a = np.frombuffer(d, '<f4', n * 8, pos); pos += n * 32
            assert np.all(np.isfinite(a)), path
            level.append(a[:n * 3].reshape(-1, 3))
        out.append(level)
    assert pos == len(d), (path, 'trailing bytes', len(d) - pos)
    return out


def rig(key, subs, bore):
    v = np.vstack(subs)
    lo, hi = v.min(0), v.max(0); length = hi[2] - lo[2]
    tip = v[(v[:, 2] >= hi[2] - np.clip(length * .015, .005, .010)) & (abs(v[:, 0]) <= .036)]
    if len(tip) < 4:
        tip = v[(v[:, 2] >= hi[2] - np.clip(length * .015, .005, .010)) & (abs(v[:, 0]) <= .060)]
    by = bore if bore and .01 < bore < .15 else (tip[:, 1].min() + tip[:, 1].max()) / 2
    pistol, bull = key in PISTOL, key in BULLPUP
    r0, r1 = (.05, .45) if pistol else (.45, .78) if bull else (.24, .56)
    f0 = .65 if pistol else .72 if bull else .68
    c = v[abs(v[:, 0]) <= .022]
    rear = c[(c[:, 2] >= lo[2] + length * r0) & (c[:, 2] <= lo[2] + length * r1), 1].max()
    front = c[(c[:, 2] >= lo[2] + length * f0) & (c[:, 2] <= hi[2] - .004), 1].max()
    return dict(lo=lo, hi=hi, muzzle=np.array([(tip[:, 0].min() + tip[:, 0].max()) / 2, by]), rear=rear, front=front)


def main(before, after):
    bad = []
    for path in sorted(Path(after).glob('weapon_*.dwmesh')):
        key = path.stem[7:]
        old = Path(before) / path.name
        subs, tag, pivot, bore = load(path)
        a = rig(key, subs, bore)
        if old.exists():
            osubs, otag, opivot, obore = load(old)
            b = rig(key, osubs, obore)
            moved = {k: float(np.max(abs(np.subtract(a[k], b[k])))) for k in a}
            if opivot and pivot: moved['pivot'] = float(np.max(abs(np.subtract(pivot, opivot))))
            if obore: moved['bore'] = abs(bore - obore)
            worst = max(moved, key=moved.get)
            ok = moved[worst] <= TOL
            if not ok: bad.append(key)
            print('%-8s %s  worst %-6s %.2f mm' % (key, 'ok  ' if ok else 'MOVED', worst, moved[worst] * 1000))
        lod = path.with_suffix('.dwlod')
        if lod.exists():
            for i, level in enumerate(load_lods(lod, len(subs)), 1):
                lv = np.vstack([s for s in level if len(s)])
                # A far level may be slimmer, never bigger than the close model, and keeps the muzzle and magazine.
                grow = float(max(np.max(lv.min(0) - a['lo']) * -1, np.max(lv.max(0) - a['hi'])))
                if grow > .002 or (tag != 255 and not len(level[tag])) or lv[:, 2].max() < a['hi'][2] - .015:
                    bad.append(key + '/lod%d' % i); print('   lod%d BAD grow %.1f mm' % (i, grow * 1000))
        elif old.exists():
            bad.append(key + '/no-lod'); print('   no .dwlod')
    print('FAILED: ' + ', '.join(bad) if bad else 'all rig points kept')
    return 1 if bad else 0


if __name__ == '__main__':
    sys.exit(main(sys.argv[1], sys.argv[2]))
