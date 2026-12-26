"""Generate DWL1 distance-level (.dwlod) files for external non-ModelArt attachments and gear.

Reads DWM1 .dwmesh files from the game Assets folder that are not already covered by ModelArt/staging:
  - 42 Attachments (att_mwp_* high-poly optics/muzzles/grips/stocks + legacy att_*.dwmesh)
  - 5 Gear items (gear_atgm, gear_fpv_drone, gear_gp25, gear_nvg, gear_riot_shield)

Produces binary DWL1 files matching DummyWarMod.Simulation.WeaponLodFile.TryParse byte-for-byte:
  <4sII  magic='DWL1', levels=2, subCount
  per level (LOD1 ~40%, LOD2 ~12%):
    per submesh:
      <I vertCount (0 hides the submesh at this level)
      vertCount * 3 float32 positions
      vertCount * 3 float32 normals
      vertCount * 2 float32 uvs

Usage:
  python build_extra_lods.py            # build into staging_extra/{Attachments,Gear}
  python build_extra_lods.py --verify   # verify staging/ and staging_extra/ DWL1 files
"""
from __future__ import annotations

import math
import struct
import sys
from pathlib import Path

import numpy as np

SCRIPT_DIR = Path(__file__).resolve().parent
REPO_ROOT = SCRIPT_DIR.parent
WORKSPACE_ROOT = REPO_ROOT.parent
ASSETS_ROOT = WORKSPACE_ROOT / "DummyWar Alpha 0.0.5 Hotfix1" / "BepInEx" / "plugins" / "DummyWarMod" / "Assets"
STAGING_MAIN = SCRIPT_DIR / "staging"
STAGING_EXTRA = SCRIPT_DIR / "staging_extra"

UV_CHART_CELL = 0.0625


def parse_dwm1(path: Path) -> list[tuple[np.ndarray, np.ndarray, np.ndarray]] | None:
    data = path.read_bytes()
    if len(data) < 8 or data[:4] != b"DWM1":
        return None
    sub_count, = struct.unpack_from("<I", data, 4)
    if sub_count == 0 or sub_count > 64:
        return None
    off = 8
    subs: list[tuple[np.ndarray, np.ndarray, np.ndarray]] = []
    for _ in range(sub_count):
        if off + 28 > len(data):
            return None
        # rgba, metallic, gloss, vertexCount
        _, _, _, _, _, _, v_count = struct.unpack_from("<6fI", data, off)
        off += 28
        if v_count < 3 or v_count > 65000 or v_count % 3 != 0:
            return None
        p_bytes = v_count * 12
        uv_bytes = v_count * 8
        if off + p_bytes * 2 + uv_bytes > len(data):
            return None
        pos = np.frombuffer(data, dtype="<f4", count=v_count * 3, offset=off).reshape(v_count, 3).copy()
        off += p_bytes
        nrm = np.frombuffer(data, dtype="<f4", count=v_count * 3, offset=off).reshape(v_count, 3).copy()
        off += p_bytes
        uv = np.frombuffer(data, dtype="<f4", count=v_count * 2, offset=off).reshape(v_count, 2).copy()
        off += uv_bytes
        subs.append((pos, nrm, uv))
    return subs


def _dominant_octant(nrm: np.ndarray) -> np.ndarray:
    an = np.abs(nrm)
    ax_dom = (an[:, 0] >= an[:, 1]) & (an[:, 0] >= an[:, 2])
    ay_dom = (~ax_dom) & (an[:, 1] >= an[:, 2])
    out = np.where(nrm[:, 2] >= 0.0, 5, 6)
    out = np.where(ay_dom, np.where(nrm[:, 1] >= 0.0, 3, 4), out)
    out = np.where(ax_dom, np.where(nrm[:, 0] >= 0.0, 1, 2), out)
    return out.astype(np.int64)


def simplify_submesh(
    pos: np.ndarray, nrm: np.ndarray, uv: np.ndarray, cell_size: float
) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
    v_count = pos.shape[0]
    if v_count < 9 or cell_size <= 0.0:
        return pos, nrm, uv

    qx = np.floor(pos[:, 0] / cell_size + 0.5).astype(np.int64)
    qy = np.floor(pos[:, 1] / cell_size + 0.5).astype(np.int64)
    qz = np.floor(pos[:, 2] / cell_size + 0.5).astype(np.int64)
    dom = _dominant_octant(nrm)
    qu = np.floor(uv[:, 0] / UV_CHART_CELL + 0.5).astype(np.int64)
    qv = np.floor(uv[:, 1] / UV_CHART_CELL + 0.5).astype(np.int64)

    keys = np.column_stack((qx, qy, qz, dom, qu, qv))
    _, inv, counts = np.unique(keys, axis=0, return_inverse=True, return_counts=True)
    cc = counts.shape[0]

    inv_c = (1.0 / counts.astype(np.float64))[:, None]
    new_pos = np.zeros((cc, 3), dtype=np.float64)
    new_nrm = np.zeros((cc, 3), dtype=np.float64)
    new_uv = np.zeros((cc, 2), dtype=np.float64)
    np.add.at(new_pos, inv, pos)
    np.add.at(new_nrm, inv, nrm)
    np.add.at(new_uv, inv, uv)
    new_pos *= inv_c
    new_uv *= inv_c
    n_len = np.linalg.norm(new_nrm, axis=1, keepdims=True)
    bad = n_len[:, 0] < 1e-6
    new_nrm = np.where(bad[:, None], np.array([0.0, 1.0, 0.0]), new_nrm / np.maximum(n_len, 1e-6))

    tris = inv.reshape(-1, 3)
    valid = (tris[:, 0] != tris[:, 1]) & (tris[:, 1] != tris[:, 2]) & (tris[:, 0] != tris[:, 2])
    tris = tris[valid]
    if tris.shape[0] == 0:
        return np.empty((0, 3), dtype="<f4"), np.empty((0, 3), dtype="<f4"), np.empty((0, 2), dtype="<f4")

    # Deduplicate winding-preserving triangles by rotating smallest vertex index first
    a, b, c = tris[:, 0], tris[:, 1], tris[:, 2]
    b_min = (b < a) & (b < c)
    c_min = (c < a) & (c < b)
    r0 = np.where(b_min, b, np.where(c_min, c, a))
    r1 = np.where(b_min, c, np.where(c_min, a, b))
    r2 = np.where(b_min, a, np.where(c_min, b, c))
    rot = np.column_stack((r0, r1, r2))
    _, unique_idx = np.unique(rot, axis=0, return_index=True)
    tris = tris[np.sort(unique_idx)]

    flat = tris.reshape(-1)
    op = new_pos[flat].astype("<f4")
    on = new_nrm[flat].astype("<f4")
    ou = new_uv[flat].astype("<f4")
    # Drop any degenerate triangles with NaN/Inf
    if not np.all(np.isfinite(op)) or not np.all(np.isfinite(on)) or not np.all(np.isfinite(ou)):
        return pos, nrm, uv
    return op, on, ou


def _keeps_bounds(
    op: np.ndarray, lo: np.ndarray, hi: np.ndarray, tol: float
) -> bool:
    if op.shape[0] == 0:
        return False
    olo = op.min(axis=0)
    ohi = op.max(axis=0)
    return bool(np.all(np.abs(olo - lo) <= tol) and np.all(np.abs(ohi - hi) <= tol))


def simplify_to_ratio(
    pos: np.ndarray, nrm: np.ndarray, uv: np.ndarray, ratio: float, min_tris: int = 12
) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
    tris = pos.shape[0] // 3
    if tris <= min_tris or ratio >= 1.0:
        return pos, nrm, uv
    lo = pos.min(axis=0)
    hi = pos.max(axis=0)
    size = float(np.max(hi - lo))
    if size <= 1e-6 or not math.isfinite(size):
        return pos, nrm, uv

    target = max(min_tris, int(tris * ratio))
    lo_cell = size / 2000.0
    hi_cell = size / 4.0
    tol = size * 0.06
    best = None
    smallest_ok = None

    for _ in range(12):
        mid = math.sqrt(lo_cell * hi_cell)
        op, on, ou = simplify_submesh(pos, nrm, uv, mid)
        nt = op.shape[0] // 3
        ok = nt > 0 and _keeps_bounds(op, lo, hi, tol)
        if ok and (smallest_ok is None or nt < smallest_ok[0].shape[0] // 3):
            smallest_ok = (op, on, ou)
        if ok and nt <= target:
            best = (op, on, ou)
            hi_cell = mid
        elif not ok:
            hi_cell = mid
        else:
            lo_cell = mid
        if best is not None and best[0].shape[0] // 3 >= int(target * 0.85):
            break

    if best is not None:
        return best
    if smallest_ok is not None and smallest_ok[0].shape[0] < pos.shape[0]:
        return smallest_ok
    return pos, nrm, uv


def write_dwl1(path: Path, levels: list[list[tuple[np.ndarray, np.ndarray, np.ndarray]]]) -> None:
    sub_count = len(levels[0])
    buf = bytearray(struct.pack("<4sII", b"DWL1", len(levels), sub_count))
    for lvl in levels:
        for op, on, ou in lvl:
            vc = int(op.shape[0])
            if vc == 0:
                buf.extend(struct.pack("<I", 0))
                continue
            buf.extend(struct.pack("<I", vc))
            buf.extend(op.astype("<f4").tobytes())
            buf.extend(on.astype("<f4").tobytes())
            buf.extend(ou.astype("<f4").tobytes())
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(bytes(buf))


def verify_dwl1(dwl_path: Path, dwm_path: Path) -> tuple[bool, str, tuple[int, int, int]]:
    subs = parse_dwm1(dwm_path)
    if subs is None:
        return False, f"bad DWM1: {dwm_path.name}", (0, 0, 0)
    data = dwl_path.read_bytes()
    if len(data) < 12 or data[:4] != b"DWL1":
        return False, f"bad DWL1 magic: {dwl_path.name}", (0, 0, 0)
    levels, sub_count = struct.unpack_from("<II", data, 4)
    if levels != 2 or sub_count != len(subs):
        return False, f"header mismatch {dwl_path.name}: levels={levels}, subs={sub_count} vs {len(subs)}", (0, 0, 0)
    off = 12
    t0 = sum(s[0].shape[0] // 3 for s in subs)
    totals = [t0]
    for l in range(levels):
        tl = 0
        for s in range(sub_count):
            if off + 4 > len(data):
                return False, f"truncated {dwl_path.name} l={l} s={s}", (0, 0, 0)
            vc, = struct.unpack_from("<I", data, off)
            off += 4
            if vc == 0:
                continue
            if vc < 3 or vc > 65000 or vc % 3 != 0:
                return False, f"bad vc={vc} in {dwl_path.name}", (0, 0, 0)
            p_bytes = vc * 12
            uv_bytes = vc * 8
            if off + p_bytes * 2 + uv_bytes > len(data):
                return False, f"truncated body {dwl_path.name}", (0, 0, 0)
            pos = np.frombuffer(data, dtype="<f4", count=vc * 3, offset=off)
            off += p_bytes
            nrm = np.frombuffer(data, dtype="<f4", count=vc * 3, offset=off)
            off += p_bytes
            uv = np.frombuffer(data, dtype="<f4", count=vc * 2, offset=off)
            off += uv_bytes
            if not (np.all(np.isfinite(pos)) and np.all(np.isfinite(nrm)) and np.all(np.isfinite(uv))):
                return False, f"non-finite data in {dwl_path.name}", (0, 0, 0)
            tl += vc // 3
        totals.append(tl)
    if off != len(data):
        return False, f"trailing bytes in {dwl_path.name}: {len(data) - off}", (0, 0, 0)
    if totals[1] > totals[0] or totals[2] > totals[1]:
        return False, f"non-monotonic tris {totals} in {dwl_path.name}", (totals[0], totals[1], totals[2])
    return True, "ok", (totals[0], totals[1], totals[2])


def build_all() -> int:
    main_att_names = {p.stem for p in STAGING_MAIN.glob("att_*.dwmesh")} if STAGING_MAIN.exists() else set()
    targets: list[tuple[str, Path]] = []
    att_dir = ASSETS_ROOT / "Attachments"
    if att_dir.exists():
        for p in sorted(att_dir.glob("*.dwmesh")):
            if p.stem not in main_att_names:
                targets.append(("Attachments", p))
    gear_dir = ASSETS_ROOT / "Gear"
    if gear_dir.exists():
        for p in sorted(gear_dir.glob("*.dwmesh")):
            targets.append(("Gear", p))

    if not targets:
        print("No target .dwmesh files found.")
        return 1

    sum0 = sum1 = sum2 = 0
    built = 0
    for category, path in targets:
        subs = parse_dwm1(path)
        if subs is None:
            print(f"SKIP {category}/{path.name}: not valid DWM1")
            continue
        t0 = sum(s[0].shape[0] // 3 for s in subs)
        lod1 = []
        lod2 = []
        for s_idx, (pos, nrm, uv) in enumerate(subs):
            st = pos.shape[0] // 3
            p1, n1, u1 = simplify_to_ratio(pos, nrm, uv, 0.40, min_tris=12)
            lod1.append((p1, n1, u1))
            # Drop tiny decorative trims (<24 tris) at far LOD2 if another submesh carries the body
            if s_idx > 0 and st < 24 and len(subs) > 1:
                empty = (np.empty((0, 3), dtype="<f4"), np.empty((0, 3), dtype="<f4"), np.empty((0, 2), dtype="<f4"))
                lod2.append(empty)
            else:
                p2, n2, u2 = simplify_to_ratio(p1, n1, u1, 0.30, min_tris=8)
                lod2.append((p2, n2, u2))
        out_path = STAGING_EXTRA / category / f"{path.stem}.dwlod"
        write_dwl1(out_path, [lod1, lod2])
        t1 = sum(x[0].shape[0] // 3 for x in lod1)
        t2 = sum(x[0].shape[0] // 3 for x in lod2)
        sum0 += t0
        sum1 += t1
        sum2 += t2
        built += 1
        print(f"{category:11s} {path.stem:38s} tris={t0:5d} -> {t1:5d} ({t1*100/max(1,t0):4.1f}%) -> {t2:4d} ({t2*100/max(1,t0):4.1f}%)")

    print(f"\nBuilt {built} .dwlod files: total tris {sum0:,} -> {sum1:,} ({sum1*100/max(1,sum0):.1f}%) -> {sum2:,} ({sum2*100/max(1,sum0):.1f}%)")
    return 0


def verify_all() -> int:
    checked = 0
    failed = 0
    for dwl in sorted(STAGING_MAIN.glob("*.dwlod")):
        dwm = dwl.with_suffix(".dwmesh")
        ok, msg, _ = verify_dwl1(dwl, dwm)
        checked += 1
        if not ok:
            print(f"FAIL main {msg}")
            failed += 1
    for category in ("Attachments", "Gear"):
        d = STAGING_EXTRA / category
        if not d.exists():
            continue
        for dwl in sorted(d.glob("*.dwlod")):
            dwm = ASSETS_ROOT / category / f"{dwl.stem}.dwmesh"
            ok, msg, _ = verify_dwl1(dwl, dwm)
            checked += 1
            if not ok:
                print(f"FAIL extra {msg}")
                failed += 1
    print(f"Verified {checked} .dwlod files: {failed} failed.")
    return 0 if failed == 0 and checked > 0 else 1


if __name__ == "__main__":
    if "--verify" in sys.argv:
        raise SystemExit(verify_all())
    raise SystemExit(build_all())
