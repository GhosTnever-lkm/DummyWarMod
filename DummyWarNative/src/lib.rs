use std::slice;
use std::thread;

/// ABI version returned to DummyWarMod.Diagnostics for startup verification.
#[no_mangle]
pub extern "C" fn dw_native_version() -> i32 {
    280
}

/// Fast SIMD-vectorizable radial mesh deformation (crater + raised tissue rim).
/// `verts_xyz` is a flat array of `vert_count * 3` f32 values (x, y, z interleaved).
/// Returns number of modified vertices.
#[no_mangle]
pub unsafe extern "C" fn dw_deform_mesh_vertices(
    verts_xyz: *mut f32,
    vert_count: i32,
    hit_x: f32,
    hit_y: f32,
    hit_z: f32,
    dir_x: f32,
    dir_y: f32,
    dir_z: f32,
    radius: f32,
    depth: f32,
    rim_height: f32,
    rim_outer_mult: f32,
) -> i32 {
    if verts_xyz.is_null() || vert_count <= 0 || radius <= 1e-5 {
        return 0;
    }

    let n = vert_count as usize;
    let verts = slice::from_raw_parts_mut(verts_xyz, n * 3);
    let outer_r = radius * rim_outer_mult.max(1.05);
    let outer_r_sq = outer_r * outer_r;
    let inv_r = 1.0 / radius;
    let rim_span = (outer_r - radius).max(1e-4);
    let inv_rim_span = 1.0 / rim_span;

    let mut modified: i32 = 0;

    for i in 0..n {
        let base = i * 3;
        let vx = verts[base];
        let vy = verts[base + 1];
        let vz = verts[base + 2];

        let dx = vx - hit_x;
        let dy = vy - hit_y;
        let dz = vz - hit_z;
        let dist_sq = dx * dx + dy * dy + dz * dz;
        if dist_sq >= outer_r_sq {
            continue;
        }

        let dist = dist_sq.sqrt();
        if dist < radius {
            let t = dist * inv_r;
            let one_minus_t = 1.0 - t;
            // Sharp natural wound falloff (1 - t)^2.2 approximated cleanly via (1-t)^2 * (1-t)^0.2
            let falloff = one_minus_t * one_minus_t * one_minus_t.powf(0.2);
            let push = depth * falloff;
            verts[base] = vx + dir_x * push;
            verts[base + 1] = vy + dir_y * push;
            verts[base + 2] = vz + dir_z * push;
            modified += 1;
        } else if rim_height > 1e-5 {
            let rt = (dist - radius) * inv_rim_span;
            // Smooth bell curve sin(pi * rt) -> 4 * rt * (1 - rt)
            let bell = 4.0 * rt * (1.0 - rt);
            let lift = -rim_height * bell;
            verts[base] = vx + dir_x * lift;
            verts[base + 1] = vy + dir_y * lift;
            verts[base + 2] = vz + dir_z * lift;
            modified += 1;
        }
    }

    modified
}

/// Fast native smooth vertex normal recalculation (avoids Mono array overhead).
#[no_mangle]
pub unsafe extern "C" fn dw_recalculate_normals(
    verts_xyz: *const f32,
    vert_count: i32,
    tris: *const i32,
    tri_index_count: i32,
    normals_out_xyz: *mut f32,
) -> i32 {
    if verts_xyz.is_null()
        || tris.is_null()
        || normals_out_xyz.is_null()
        || vert_count <= 0
        || tri_index_count < 3
    {
        return 0;
    }

    let vn = vert_count as usize;
    let tn = (tri_index_count as usize / 3) * 3;
    let verts = slice::from_raw_parts(verts_xyz, vn * 3);
    let indices = slice::from_raw_parts(tris, tn);
    let norms = slice::from_raw_parts_mut(normals_out_xyz, vn * 3);

    for v in norms.iter_mut() {
        *v = 0.0;
    }

    let mut t = 0;
    while t + 2 < tn {
        let i0 = indices[t] as usize;
        let i1 = indices[t + 1] as usize;
        let i2 = indices[t + 2] as usize;
        t += 3;
        if i0 >= vn || i1 >= vn || i2 >= vn {
            continue;
        }

        let b0 = i0 * 3;
        let b1 = i1 * 3;
        let b2 = i2 * 3;

        let e1x = verts[b1] - verts[b0];
        let e1y = verts[b1 + 1] - verts[b0 + 1];
        let e1z = verts[b1 + 2] - verts[b0 + 2];

        let e2x = verts[b2] - verts[b0];
        let e2y = verts[b2 + 1] - verts[b0 + 1];
        let e2z = verts[b2 + 2] - verts[b0 + 2];

        let nx = e1y * e2z - e1z * e2y;
        let ny = e1z * e2x - e1x * e2z;
        let nz = e1x * e2y - e1y * e2x;

        norms[b0] += nx;
        norms[b0 + 1] += ny;
        norms[b0 + 2] += nz;

        norms[b1] += nx;
        norms[b1 + 1] += ny;
        norms[b1 + 2] += nz;

        norms[b2] += nx;
        norms[b2 + 1] += ny;
        norms[b2 + 2] += nz;
    }

    for i in 0..vn {
        let b = i * 3;
        let nx = norms[b];
        let ny = norms[b + 1];
        let nz = norms[b + 2];
        let len_sq = nx * nx + ny * ny + nz * nz;
        if len_sq > 1e-12 {
            let inv = len_sq.sqrt().recip();
            norms[b] = nx * inv;
            norms[b + 1] = ny * inv;
            norms[b + 2] = nz * inv;
        } else {
            norms[b] = 0.0;
            norms[b + 1] = 1.0;
            norms[b + 2] = 0.0;
        }
    }

    1
}

/// Vectorized batch transonic ballistic step (positions + velocities updated in-place).
#[no_mangle]
pub unsafe extern "C" fn dw_batch_ballistic_step(
    pos_xyz: *mut f32,
    vel_xyz: *mut f32,
    drag_k: *const f32,
    count: i32,
    dt: f32,
    gravity: f32,
) {
    if pos_xyz.is_null() || vel_xyz.is_null() || drag_k.is_null() || count <= 0 || dt <= 0.0 {
        return;
    }
    let n = count as usize;
    let pos = slice::from_raw_parts_mut(pos_xyz, n * 3);
    let vel = slice::from_raw_parts_mut(vel_xyz, n * 3);
    let dk = slice::from_raw_parts(drag_k, n);

    for i in 0..n {
        let b = i * 3;
        let vx = vel[b];
        let vy = vel[b + 1];
        let vz = vel[b + 2];
        let speed = (vx * vx + vy * vy + vz * vz).sqrt();
        if speed > 0.1 {
            // Transonic Mach-1 drag bump (~340 m/s)
            let mach = speed * (1.0 / 340.3);
            let transonic = if mach > 0.85 && mach < 1.35 {
                let d = (mach - 1.05) * 4.0;
                1.0 + 0.32 * (-d * d).exp()
            } else {
                1.0
            };
            let decel = (dk[i] * transonic * speed * dt).min(0.45);
            let keep = 1.0 - decel;
            vel[b] = vx * keep;
            vel[b + 1] = vy * keep - gravity * dt;
            vel[b + 2] = vz * keep;
        } else {
            vel[b + 1] = vy - gravity * dt;
        }

        pos[b] += vel[b] * dt;
        pos[b + 1] += vel[b + 1] * dt;
        pos[b + 2] += vel[b + 2] * dt;
    }
}

/// Parallel batch nearest-enemy & nearby-ally counter for large battles (50v50 / 100v100).
/// Automatically uses multi-threading via std::thread::scope when count >= 48.
#[no_mangle]
pub unsafe extern "C" fn dw_batch_nearest_threats(
    pos_xz: *const f32,
    teams: *const i32,
    alive_flags: *const u8,
    count: i32,
    ally_radius_sq: f32,
    out_nearest_enemy_idx: *mut i32,
    out_nearest_enemy_dist_sq: *mut f32,
    out_nearby_allies: *mut i32,
) {
    if pos_xz.is_null()
        || teams.is_null()
        || alive_flags.is_null()
        || out_nearest_enemy_idx.is_null()
        || out_nearest_enemy_dist_sq.is_null()
        || out_nearby_allies.is_null()
        || count <= 0
    {
        return;
    }

    let n = count as usize;
    let pxz = slice::from_raw_parts(pos_xz, n * 2);
    let tm = slice::from_raw_parts(teams, n);
    let alv = slice::from_raw_parts(alive_flags, n);
    let out_idx = slice::from_raw_parts_mut(out_nearest_enemy_idx, n);
    let out_dsq = slice::from_raw_parts_mut(out_nearest_enemy_dist_sq, n);
    let out_ally = slice::from_raw_parts_mut(out_nearby_allies, n);

    let compute_range = |start: usize,
                         end: usize,
                         o_idx: &mut [i32],
                         o_dsq: &mut [f32],
                         o_ally: &mut [i32]| {
        for local_i in 0..(end - start) {
            let i = start + local_i;
            if alv[i] == 0 {
                o_idx[local_i] = -1;
                o_dsq[local_i] = 1e9;
                o_ally[local_i] = 0;
                continue;
            }
            let xi = pxz[i * 2];
            let zi = pxz[i * 2 + 1];
            let ti = tm[i];
            let mut best_idx: i32 = -1;
            let mut best_dsq: f32 = 1e9;
            let mut allies: i32 = 0;

            for j in 0..n {
                if i == j || alv[j] == 0 {
                    continue;
                }
                let dx = pxz[j * 2] - xi;
                let dz = pxz[j * 2 + 1] - zi;
                let dsq = dx * dx + dz * dz;
                if tm[j] != ti {
                    if dsq < best_dsq {
                        best_dsq = dsq;
                        best_idx = j as i32;
                    }
                } else if dsq <= ally_radius_sq {
                    allies += 1;
                }
            }

            o_idx[local_i] = best_idx;
            o_dsq[local_i] = best_dsq;
            o_ally[local_i] = allies;
        }
    };

    if n < 48 {
        compute_range(0, n, out_idx, out_dsq, out_ally);
        return;
    }

    let threads = 4usize;
    let chunk = (n + threads - 1) / threads;
    thread::scope(|s| {
        let mut rem_idx = out_idx;
        let mut rem_dsq = out_dsq;
        let mut rem_ally = out_ally;
        let mut start = 0usize;

        while start < n {
            let len = chunk.min(n - start);
            let end = start + len;
            let (c_idx, rest_idx) = rem_idx.split_at_mut(len);
            let (c_dsq, rest_dsq) = rem_dsq.split_at_mut(len);
            let (c_ally, rest_ally) = rem_ally.split_at_mut(len);
            rem_idx = rest_idx;
            rem_dsq = rest_dsq;
            rem_ally = rest_ally;

            let s_idx = start;
            s.spawn(move || {
                compute_range(s_idx, end, c_idx, c_dsq, c_ally);
            });
            start = end;
        }
    });
}

/// Vectorized batch ATLS hemodynamics / shock / oxygenation step for up to hundreds of soldiers.
/// Updates blood_ml, sys_bp, hr_bpm, spo2_pct, and out_shock_stage in-place in < 0.02 ms.
#[no_mangle]
pub unsafe extern "C" fn dw_batch_step_physiology(
    blood_ml: *mut f32,
    bleed_rate: *const f32,
    pneumo_sev: *const f32,
    chest_sealed: *const u8,
    infusion_active: *const u8,
    pain01: *const f32,
    sys_bp: *mut f32,
    hr_bpm: *mut f32,
    spo2_pct: *mut f32,
    out_shock_stage: *mut u8,
    count: i32,
    dt: f32,
) {
    if blood_ml.is_null()
        || bleed_rate.is_null()
        || pneumo_sev.is_null()
        || chest_sealed.is_null()
        || infusion_active.is_null()
        || pain01.is_null()
        || sys_bp.is_null()
        || hr_bpm.is_null()
        || spo2_pct.is_null()
        || out_shock_stage.is_null()
        || count <= 0
        || dt <= 0.0
    {
        return;
    }

    let n = count as usize;
    let blood = slice::from_raw_parts_mut(blood_ml, n);
    let bleed = slice::from_raw_parts(bleed_rate, n);
    let pneumo = slice::from_raw_parts(pneumo_sev, n);
    let sealed = slice::from_raw_parts(chest_sealed, n);
    let infuse = slice::from_raw_parts(infusion_active, n);
    let pain = slice::from_raw_parts(pain01, n);
    let bp = slice::from_raw_parts_mut(sys_bp, n);
    let hr = slice::from_raw_parts_mut(hr_bpm, n);
    let spo2 = slice::from_raw_parts_mut(spo2_pct, n);
    let shock = slice::from_raw_parts_mut(out_shock_stage, n);

    let step_dt = dt.min(1.0);
    let lerp = (step_dt * 2.5).min(1.0);

    for i in 0..n {
        let p_factor = (bp[i] * (1.0 / 120.0)).clamp(0.30, 1.15);
        let mut vol = (blood[i] - bleed[i].max(0.0) * p_factor * step_dt).clamp(0.0, 5000.0);
        if infuse[i] != 0 {
            vol = (vol + 28.0 * step_dt).min(5000.0);
        }
        blood[i] = vol;

        let loss = (1.0 - vol * (1.0 / 5000.0)).clamp(0.0, 1.0);
        shock[i] = if loss < 0.05 {
            0
        } else if loss < 0.15 {
            1
        } else if loss < 0.30 {
            2
        } else if loss < 0.40 {
            3
        } else {
            4
        };

        let mut o2 = spo2[i];
        if pneumo[i] > 0.05 && sealed[i] == 0 {
            let drop = 1.6 + 4.8 * pneumo[i].clamp(0.0, 1.0);
            o2 = (o2 - drop * step_dt).clamp(35.0, 99.0);
        } else {
            let target_o2 = if sealed[i] != 0 { 95.0 } else { 99.0 };
            let diff = target_o2 - o2;
            let max_step = 4.5 * step_dt;
            if diff.abs() <= max_step {
                o2 = target_o2;
            } else {
                o2 += diff.signum() * max_step;
            }
        }
        spo2[i] = o2;

        let mut target_sys: f32;
        let mut target_hr = 72.0 + pain[i].clamp(0.0, 1.0) * 28.0;
        if loss <= 0.15 {
            let t = loss * (1.0 / 0.15);
            target_sys = 120.0 - t * 8.0;
            target_hr += t * 28.0;
        } else if loss <= 0.30 {
            let t = (loss - 0.15) * (1.0 / 0.15);
            target_sys = 112.0 - t * 28.0;
            target_hr += 28.0 + t * 38.0;
        } else if loss <= 0.42 {
            let t = (loss - 0.30) * (1.0 / 0.12);
            target_sys = 84.0 - t * 34.0;
            target_hr += 66.0 + t * 18.0;
        } else {
            let t = ((loss - 0.42) * (1.0 / 0.20)).clamp(0.0, 1.0);
            target_sys = 50.0 * (1.0 - t);
            target_hr = 154.0 * (1.0 - t * 0.78);
        }

        let o2_pen = ((92.0 - o2) * (1.0 / 45.0)).clamp(0.0, 1.0);
        target_sys = (target_sys - o2_pen * 25.0).max(0.0);

        bp[i] += (target_sys - bp[i]) * lerp;
        hr[i] = (hr[i] + (target_hr - hr[i]) * lerp).clamp(0.0, 185.0);
    }
}

/// Vectorized batch ballistic step with crosswind drift, transonic drag, and gravity (v270).
#[no_mangle]
pub unsafe extern "C" fn dw_batch_wind_ballistics(
    pos_xyz: *mut f32,
    vel_xyz: *mut f32,
    drag_k: *const f32,
    count: i32,
    dt: f32,
    gravity: f32,
    wind_x: f32,
    wind_z: f32,
) {
    if pos_xyz.is_null() || vel_xyz.is_null() || drag_k.is_null() || count <= 0 || dt <= 0.0 {
        return;
    }
    let n = count as usize;
    let pos = slice::from_raw_parts_mut(pos_xyz, n * 3);
    let vel = slice::from_raw_parts_mut(vel_xyz, n * 3);
    let drag = slice::from_raw_parts(drag_k, n);

    for i in 0..n {
        let b = i * 3;
        let rvx = vel[b] - wind_x;
        let rvy = vel[b + 1];
        let rvz = vel[b + 2] - wind_z;
        let speed = (rvx * rvx + rvy * rvy + rvz * rvz).sqrt();
        if speed > 0.1 {
            let mach = speed * (1.0 / 340.3);
            let transonic = if mach > 0.85 && mach < 1.35 {
                let d = (mach - 1.05) * 4.0;
                1.0 + 0.32 * (-d * d).exp()
            } else {
                1.0
            };
            let decel = (drag[i] * transonic * speed * dt).min(0.45);
            vel[b] -= rvx * decel;
            vel[b + 1] -= rvy * decel + gravity * dt;
            vel[b + 2] -= rvz * decel;
        } else {
            vel[b + 1] -= gravity * dt;
        }
        pos[b] += vel[b] * dt;
        pos[b + 1] += vel[b + 1] * dt;
        pos[b + 2] += vel[b + 2] * dt;
    }
}

/// Vectorized batch 3D ray-sphere chord optical smoke occlusion check (v270).
/// `rays_from_to` is `[ax,ay,az, bx,by,bz]` (6 floats per ray); `clouds_xyzr_d` is `[cx,cy,cz, r, density]` (5 floats per cloud).
#[no_mangle]
pub unsafe extern "C" fn dw_batch_smoke_occlusion(
    rays_from_to: *const f32,
    ray_count: i32,
    clouds_xyzr_d: *const f32,
    cloud_count: i32,
    threshold: f32,
    out_blocked: *mut u8,
) {
    if rays_from_to.is_null() || out_blocked.is_null() || ray_count <= 0 {
        return;
    }
    let rc = ray_count as usize;
    let out = slice::from_raw_parts_mut(out_blocked, rc);
    if clouds_xyzr_d.is_null() || cloud_count <= 0 {
        for v in out.iter_mut() {
            *v = 0;
        }
        return;
    }
    let rays = slice::from_raw_parts(rays_from_to, rc * 6);
    let cc = cloud_count as usize;
    let clouds = slice::from_raw_parts(clouds_xyzr_d, cc * 5);

    for i in 0..rc {
        let rb = i * 6;
        let ax = rays[rb];
        let ay = rays[rb + 1];
        let az = rays[rb + 2];
        let dx = rays[rb + 3] - ax;
        let dy = rays[rb + 4] - ay;
        let dz = rays[rb + 5] - az;
        let len_sq = dx * dx + dy * dy + dz * dz;
        if len_sq < 10.24 {
            // Point-blank < 3.2 m
            out[i] = 0;
            continue;
        }
        let len = len_sq.sqrt();
        let inv_len = 1.0 / len;
        let ux = dx * inv_len;
        let uy = dy * inv_len;
        let uz = dz * inv_len;

        let mut optical = 0.0f32;
        for c in 0..cc {
            let cb = c * 5;
            let r = clouds[cb + 3];
            let dens = clouds[cb + 4];
            if r <= 0.1 || dens <= 0.01 {
                continue;
            }
            let ox = ax - clouds[cb];
            let oy = ay - clouds[cb + 1];
            let oz = az - clouds[cb + 2];
            let proj = ox * ux + oy * uy + oz * uz;
            let c_val = ox * ox + oy * oy + oz * oz - r * r;
            let disc = proj * proj - c_val;
            if disc <= 0.0 {
                continue;
            }
            let s = disc.sqrt();
            let t0 = (-proj - s).clamp(0.0, len);
            let t1 = (-proj + s).clamp(0.0, len);
            let chord = t1 - t0;
            if chord > 0.05 {
                optical += (chord / (r * 1.45)) * dens;
                if optical >= threshold {
                    break;
                }
            }
        }
        out[i] = if optical >= threshold { 1 } else { 0 };
    }
}

/// Vectorized batch mine trigger evaluation (v270).
/// `mines_xyz_r_at`: `[x, y, z, radius, is_at_only]` (5 floats/mine).
/// `targets_xyz_veh`: `[x, y, z, is_vehicle]` (4 floats/target).
/// Writes index of first triggering target into `out_trigger_idx` (-1 if none).
#[no_mangle]
pub unsafe extern "C" fn dw_batch_mine_triggers(
    mines_xyz_r_at: *const f32,
    mine_count: i32,
    targets_xyz_veh: *const f32,
    target_count: i32,
    out_trigger_idx: *mut i32,
) {
    if mines_xyz_r_at.is_null() || out_trigger_idx.is_null() || mine_count <= 0 {
        return;
    }
    let mc = mine_count as usize;
    let out = slice::from_raw_parts_mut(out_trigger_idx, mc);
    if targets_xyz_veh.is_null() || target_count <= 0 {
        for v in out.iter_mut() {
            *v = -1;
        }
        return;
    }
    let mines = slice::from_raw_parts(mines_xyz_r_at, mc * 5);
    let tc = target_count as usize;
    let targets = slice::from_raw_parts(targets_xyz_veh, tc * 4);

    for m in 0..mc {
        let mb = m * 5;
        let mx = mines[mb];
        let my = mines[mb + 1];
        let mz = mines[mb + 2];
        let r_sq = mines[mb + 3] * mines[mb + 3];
        let at_only = mines[mb + 4] > 0.5;
        let mut hit = -1i32;

        for t in 0..tc {
            let tb = t * 4;
            if at_only && targets[tb + 3] < 0.5 {
                continue;
            }
            let dx = targets[tb] - mx;
            let dy = targets[tb + 1] - my;
            let dz = targets[tb + 2] - mz;
            if dy.abs() <= 2.4 && (dx * dx + dz * dz) <= r_sq {
                hit = t as i32;
                break;
            }
        }
        out[m] = hit;
    }
}

/// Vectorized batch blast overpressure & fragmentation damage evaluator (v280).
/// `targets_xyz_cov`: `[x, y, z, cover_shield01]` (4 floats/target; cover_shield01 in 0..1 where 1=behind solid wall).
/// `out_frag_dmg` and `out_overpressure01` are written for each target.
#[no_mangle]
pub unsafe extern "C" fn dw_batch_fragmentation_eval(
    blast_x: f32,
    blast_y: f32,
    blast_z: f32,
    blast_radius: f32,
    blast_power: f32,
    indoor_mult: f32,
    targets_xyz_cov: *const f32,
    target_count: i32,
    out_frag_dmg: *mut f32,
    out_overpressure01: *mut f32,
) {
    if targets_xyz_cov.is_null() || out_frag_dmg.is_null() || out_overpressure01.is_null() || target_count <= 0 || blast_radius <= 0.1 {
        return;
    }
    let tc = target_count as usize;
    let targets = slice::from_raw_parts(targets_xyz_cov, tc * 4);
    let dmg = slice::from_raw_parts_mut(out_frag_dmg, tc);
    let overp = slice::from_raw_parts_mut(out_overpressure01, tc);

    let inv_r = 1.0 / blast_radius;
    let p_scale = (blast_power * 0.15).clamp(0.35, 2.5);
    let in_m = indoor_mult.clamp(1.0, 1.85);

    for i in 0..tc {
        let tb = i * 4;
        let dx = targets[tb] - blast_x;
        let dy = targets[tb + 1] - blast_y;
        let dz = targets[tb + 2] - blast_z;
        let cover = targets[tb + 3].clamp(0.0, 1.0);
        let dist = (dx * dx + dy * dy + dz * dz).sqrt();
        if dist >= blast_radius * 1.35 {
            dmg[i] = 0.0;
            overp[i] = 0.0;
            continue;
        }

        // Fragmentation falls off inverse-square and is strongly blocked by cover (up to 92%)
        let norm_d = (dist * inv_r).clamp(0.0, 1.35);
        let frag_base = if norm_d < 1.0 {
            let falloff = (1.0 - norm_d).powi(2);
            85.0 * p_scale * falloff * (1.0 - cover * 0.92)
        } else {
            0.0
        };
        dmg[i] = frag_base;

        // Barotrauma overpressure wraps partially around corners and amplifies indoors
        let op_falloff = (1.0 - (dist / (blast_radius * 1.35))).clamp(0.0, 1.0).powi(2);
        let cover_att = 1.0 - cover * 0.48;
        overp[i] = (op_falloff * p_scale * in_m * cover_att).clamp(0.0, 1.0);
    }
}
