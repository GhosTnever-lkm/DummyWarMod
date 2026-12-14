using System;
using System.Runtime.InteropServices;

namespace DummyWarMod.Simulation
{
    /// <summary>
    /// Zero-copy P/Invoke bridge to native Rust AVX2/multi-threaded library (dummywar_native.dll).
    /// Automatically falls back to pure C# if the native DLL is unavailable.
    /// </summary>
    public static class NativeRustBridge
    {
        private const string DllName = "dummywar_native";

        private static bool initialized;
        private static bool available;
        private static int nativeVersion;

        public static bool IsAvailable
        {
            get
            {
                EnsureInitialized();
                return available;
            }
        }

        public static int NativeVersion
        {
            get
            {
                EnsureInitialized();
                return nativeVersion;
            }
        }

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        private static extern int dw_native_version();

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        private static extern int dw_deform_mesh_vertices(
            [In, Out] float[] vertsXyz,
            int vertCount,
            float hitX, float hitY, float hitZ,
            float dirX, float dirY, float dirZ,
            float radius, float depth, float rimHeight, float rimOuterMult);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        private static extern int dw_recalculate_normals(
            [In] float[] vertsXyz,
            int vertCount,
            [In] int[] tris,
            int triIndexCount,
            [Out] float[] normalsOutXyz);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        private static extern void dw_batch_ballistic_step(
            [In, Out] float[] posXyz,
            [In, Out] float[] velXyz,
            [In] float[] dragK,
            int count,
            float dt,
            float gravity);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        private static extern void dw_batch_nearest_threats(
            [In] float[] posXz,
            [In] int[] teams,
            [In] byte[] aliveFlags,
            int count,
            float allyRadiusSq,
            [Out] int[] outNearestEnemyIdx,
            [Out] float[] outNearestEnemyDistSq,
            [Out] int[] outNearbyAllies);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        private static extern void dw_batch_step_physiology(
            [In, Out] float[] bloodMl,
            [In] float[] bleedRate,
            [In] float[] pneumoSev,
            [In] byte[] chestSealed,
            [In] byte[] infusionActive,
            [In] float[] pain01,
            [In, Out] float[] sysBp,
            [In, Out] float[] hrBpm,
            [In, Out] float[] spo2Pct,
            [Out] byte[] outShockStage,
            int count,
            float dt);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        private static extern void dw_batch_wind_ballistics(
            [In, Out] float[] posXyz,
            [In, Out] float[] velXyz,
            [In] float[] dragK,
            int count,
            float dt,
            float gravity,
            float windX,
            float windZ);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        private static extern void dw_batch_smoke_occlusion(
            [In] float[] raysFromTo,
            int rayCount,
            [In] float[] cloudsXyzrD,
            int cloudCount,
            float threshold,
            [Out] byte[] outBlocked);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        private static extern void dw_batch_mine_triggers(
            [In] float[] minesXyzRAt,
            int mineCount,
            [In] float[] targetsXyzVeh,
            int targetCount,
            [Out] int[] outTriggerIdx);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        private static extern void dw_batch_fragmentation_eval(
            float blastX, float blastY, float blastZ,
            float blastRadius, float blastPower, float indoorMult,
            [In] float[] targetsXyzCov,
            int targetCount,
            [Out] float[] outFragDmg,
            [Out] float[] outOverpressure01);

        public static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            try
            {
                nativeVersion = dw_native_version();
                available = nativeVersion >= 250;
            }
            catch
            {
                available = false;
                nativeVersion = 0;
            }
        }

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        public static int DeformMeshVertices(
            float[] vertsXyz,
            int vertCount,
            float hitX, float hitY, float hitZ,
            float dirX, float dirY, float dirZ,
            float radius, float depth, float rimHeight, float rimOuterMult)
        {
            if (vertsXyz == null || vertCount <= 0 || vertsXyz.Length < vertCount * 3 || !IsFinite(radius) || radius <= 1e-5f
                || !IsFinite(hitX) || !IsFinite(hitY) || !IsFinite(hitZ)
                || !IsFinite(dirX) || !IsFinite(dirY) || !IsFinite(dirZ)
                || !IsFinite(depth) || !IsFinite(rimHeight) || !IsFinite(rimOuterMult))
                return 0;

            EnsureInitialized();
            if (available)
            {
                return dw_deform_mesh_vertices(
                    vertsXyz, vertCount,
                    hitX, hitY, hitZ,
                    dirX, dirY, dirZ,
                    radius, depth, rimHeight, rimOuterMult);
            }

            // Pure C# fallback (identical math)
            float outerR = radius * (rimOuterMult > 1.05f ? rimOuterMult : 1.05f);
            float outerRSq = outerR * outerR;
            float invR = 1f / radius;
            float rimSpan = outerR - radius;
            if (rimSpan < 1e-4f) rimSpan = 1e-4f;
            float invRimSpan = 1f / rimSpan;
            int modified = 0;

            for (int i = 0; i < vertCount; i++)
            {
                int b = i * 3;
                float vx = vertsXyz[b];
                float vy = vertsXyz[b + 1];
                float vz = vertsXyz[b + 2];
                float dx = vx - hitX;
                float dy = vy - hitY;
                float dz = vz - hitZ;
                float distSq = dx * dx + dy * dy + dz * dz;
                if (distSq >= outerRSq) continue;

                float dist = (float)Math.Sqrt(distSq);
                if (dist < radius)
                {
                    float omt = 1f - dist * invR;
                    float falloff = omt * omt * (float)Math.Pow(omt, 0.2);
                    float push = depth * falloff;
                    vertsXyz[b] = vx + dirX * push;
                    vertsXyz[b + 1] = vy + dirY * push;
                    vertsXyz[b + 2] = vz + dirZ * push;
                    modified++;
                }
                else if (rimHeight > 1e-5f)
                {
                    float rt = (dist - radius) * invRimSpan;
                    float bell = 4f * rt * (1f - rt);
                    float lift = -rimHeight * bell;
                    vertsXyz[b] = vx + dirX * lift;
                    vertsXyz[b + 1] = vy + dirY * lift;
                    vertsXyz[b + 2] = vz + dirZ * lift;
                    modified++;
                }
            }
            return modified;
        }

        public static bool RecalculateNormals(float[] vertsXyz, int vertCount, int[] tris, int triIndexCount, float[] normalsOutXyz)
        {
            if (vertsXyz == null || tris == null || normalsOutXyz == null || vertCount <= 0 || triIndexCount < 3
                || vertsXyz.Length < vertCount * 3 || tris.Length < triIndexCount || normalsOutXyz.Length < vertCount * 3)
                return false;

            EnsureInitialized();
            if (available)
            {
                return dw_recalculate_normals(vertsXyz, vertCount, tris, triIndexCount, normalsOutXyz) != 0;
            }
            return false;
        }

        public static void BatchBallisticStep(float[] posXyz, float[] velXyz, float[] dragK, int count, float dt, float gravity = 9.81f)
        {
            if (posXyz == null || velXyz == null || dragK == null || count <= 0
                || posXyz.Length < count * 3 || velXyz.Length < count * 3 || dragK.Length < count
                || !IsFinite(dt) || dt <= 0f || !IsFinite(gravity))
                return;

            EnsureInitialized();
            if (available)
            {
                dw_batch_ballistic_step(posXyz, velXyz, dragK, count, dt, gravity);
                return;
            }

            for (int i = 0; i < count; i++)
            {
                int b = i * 3;
                float vx = velXyz[b];
                float vy = velXyz[b + 1];
                float vz = velXyz[b + 2];
                float speed = (float)Math.Sqrt(vx * vx + vy * vy + vz * vz);
                if (speed > 0.1f)
                {
                    float mach = speed / 340.3f;
                    float transonic = 1f;
                    if (mach > 0.85f && mach < 1.35f)
                    {
                        float d = (mach - 1.05f) * 4f;
                        transonic = 1f + 0.32f * (float)Math.Exp(-d * d);
                    }
                    float decel = dragK[i] * transonic * speed * dt;
                    if (decel > 0.45f) decel = 0.45f;
                    float keep = 1f - decel;
                    velXyz[b] = vx * keep;
                    velXyz[b + 1] = vy * keep - gravity * dt;
                    velXyz[b + 2] = vz * keep;
                }
                else
                {
                    velXyz[b + 1] = vy - gravity * dt;
                }

                posXyz[b] += velXyz[b] * dt;
                posXyz[b + 1] += velXyz[b + 1] * dt;
                posXyz[b + 2] += velXyz[b + 2] * dt;
            }
        }

        public static void BatchNearestThreats(
            float[] posXz,
            int[] teams,
            byte[] aliveFlags,
            int count,
            float allyRadiusSq,
            int[] outNearestEnemyIdx,
            float[] outNearestEnemyDistSq,
            int[] outNearbyAllies)
        {
            if (posXz == null || teams == null || aliveFlags == null
                || outNearestEnemyIdx == null || outNearestEnemyDistSq == null || outNearbyAllies == null
                || count <= 0 || posXz.Length < count * 2 || teams.Length < count || aliveFlags.Length < count
                || outNearestEnemyIdx.Length < count || outNearestEnemyDistSq.Length < count || outNearbyAllies.Length < count
                || !IsFinite(allyRadiusSq) || allyRadiusSq < 0f)
                return;

            EnsureInitialized();
            if (available)
            {
                dw_batch_nearest_threats(
                    posXz, teams, aliveFlags, count, allyRadiusSq,
                    outNearestEnemyIdx, outNearestEnemyDistSq, outNearbyAllies);
                return;
            }

            for (int i = 0; i < count; i++)
            {
                if (aliveFlags[i] == 0)
                {
                    outNearestEnemyIdx[i] = -1;
                    outNearestEnemyDistSq[i] = 1e9f;
                    outNearbyAllies[i] = 0;
                    continue;
                }
                float xi = posXz[i * 2];
                float zi = posXz[i * 2 + 1];
                int ti = teams[i];
                int bestIdx = -1;
                float bestDsq = 1e9f;
                int allies = 0;

                for (int j = 0; j < count; j++)
                {
                    if (i == j || aliveFlags[j] == 0) continue;
                    float dx = posXz[j * 2] - xi;
                    float dz = posXz[j * 2 + 1] - zi;
                    float dsq = dx * dx + dz * dz;
                    if (teams[j] != ti)
                    {
                        if (dsq < bestDsq)
                        {
                            bestDsq = dsq;
                            bestIdx = j;
                        }
                    }
                    else if (dsq <= allyRadiusSq)
                    {
                        allies++;
                    }
                }

                outNearestEnemyIdx[i] = bestIdx;
                outNearestEnemyDistSq[i] = bestDsq;
                outNearbyAllies[i] = allies;
            }
        }

        public static void BatchStepPhysiology(
            float[] bloodMl,
            float[] bleedRate,
            float[] pneumoSev,
            byte[] chestSealed,
            byte[] infusionActive,
            float[] pain01,
            float[] sysBp,
            float[] hrBpm,
            float[] spo2Pct,
            byte[] outShockStage,
            int count,
            float dt)
        {
            if (bloodMl == null || bleedRate == null || pneumoSev == null || chestSealed == null
                || infusionActive == null || pain01 == null || sysBp == null || hrBpm == null
                || spo2Pct == null || outShockStage == null || count <= 0 || !IsFinite(dt) || dt <= 0f
                || bloodMl.Length < count || bleedRate.Length < count || pneumoSev.Length < count
                || chestSealed.Length < count || infusionActive.Length < count || pain01.Length < count
                || sysBp.Length < count || hrBpm.Length < count || spo2Pct.Length < count || outShockStage.Length < count)
                return;

            EnsureInitialized();
            if (available && nativeVersion >= 260)
            {
                dw_batch_step_physiology(
                    bloodMl, bleedRate, pneumoSev, chestSealed, infusionActive, pain01,
                    sysBp, hrBpm, spo2Pct, outShockStage, count, dt);
                return;
            }

            float stepDt = dt > 1f ? 1f : dt;
            float lerp = stepDt * 2.5f;
            if (lerp > 1f) lerp = 1f;

            for (int i = 0; i < count; i++)
            {
                float pFactor = SimMath.Clamp(sysBp[i] / 120f, 0.30f, 1.15f);
                float br = bleedRate[i] > 0f ? bleedRate[i] : 0f;
                float vol = SimMath.Clamp(bloodMl[i] - br * pFactor * stepDt, 0f, 5000f);
                if (infusionActive[i] != 0) vol = Math.Min(5000f, vol + 28f * stepDt);
                bloodMl[i] = vol;

                float loss = SimMath.Clamp(1f - vol / 5000f, 0f, 1f);
                outShockStage[i] = (byte)(loss < 0.05f ? 0 : (loss < 0.15f ? 1 : (loss < 0.30f ? 2 : (loss < 0.40f ? 3 : 4))));

                float o2 = spo2Pct[i];
                if (pneumoSev[i] > 0.05f && chestSealed[i] == 0)
                {
                    float drop = 1.6f + 4.8f * SimMath.Clamp(pneumoSev[i], 0f, 1f);
                    o2 = SimMath.Clamp(o2 - drop * stepDt, 35f, 99f);
                }
                else
                {
                    float targetO2 = chestSealed[i] != 0 ? 95f : 99f;
                    o2 = SimMath.MoveTowards(o2, targetO2, 4.5f * stepDt);
                }
                spo2Pct[i] = o2;

                float targetSys;
                float targetHr = 72f + SimMath.Clamp(pain01[i], 0f, 1f) * 28f;
                if (loss <= 0.15f) { float t = loss / 0.15f; targetSys = 120f - t * 8f; targetHr += t * 28f; }
                else if (loss <= 0.30f) { float t = (loss - 0.15f) / 0.15f; targetSys = 112f - t * 28f; targetHr += 28f + t * 38f; }
                else if (loss <= 0.42f) { float t = (loss - 0.30f) / 0.12f; targetSys = 84f - t * 34f; targetHr += 66f + t * 18f; }
                else { float t = SimMath.Clamp((loss - 0.42f) / 0.20f, 0f, 1f); targetSys = 50f * (1f - t); targetHr = 154f * (1f - t * 0.78f); }

                float o2Pen = SimMath.Clamp((92f - o2) / 45f, 0f, 1f);
                targetSys = Math.Max(0f, targetSys - o2Pen * 25f);
                sysBp[i] += (targetSys - sysBp[i]) * lerp;
                hrBpm[i] = SimMath.Clamp(hrBpm[i] + (targetHr - hrBpm[i]) * lerp, 0f, 185f);
            }
        }

        public static void BatchWindBallistics(
            float[] posXyz, float[] velXyz, float[] dragK, int count,
            float dt, float gravity, float windX, float windZ)
        {
            if (posXyz == null || velXyz == null || dragK == null || count <= 0
                || posXyz.Length < count * 3 || velXyz.Length < count * 3 || dragK.Length < count
                || !IsFinite(dt) || dt <= 0f || !IsFinite(gravity) || !IsFinite(windX) || !IsFinite(windZ))
                return;

            EnsureInitialized();
            if (available && nativeVersion >= 270)
            {
                dw_batch_wind_ballistics(posXyz, velXyz, dragK, count, dt, gravity, windX, windZ);
                return;
            }

            for (int i = 0; i < count; i++)
            {
                int b = i * 3;
                float rvx = velXyz[b] - windX;
                float rvy = velXyz[b + 1];
                float rvz = velXyz[b + 2] - windZ;
                float speed = (float)Math.Sqrt(rvx * rvx + rvy * rvy + rvz * rvz);
                if (speed > 0.1f)
                {
                    float mach = speed / 340.3f;
                    float transonic = 1f;
                    if (mach > 0.85f && mach < 1.35f)
                    {
                        float d = (mach - 1.05f) * 4f;
                        transonic = 1f + 0.32f * (float)Math.Exp(-d * d);
                    }
                    float decel = dragK[i] * transonic * speed * dt;
                    if (decel > 0.45f) decel = 0.45f;
                    velXyz[b] -= rvx * decel;
                    velXyz[b + 1] -= rvy * decel + gravity * dt;
                    velXyz[b + 2] -= rvz * decel;
                }
                else
                {
                    velXyz[b + 1] -= gravity * dt;
                }
                posXyz[b] += velXyz[b] * dt;
                posXyz[b + 1] += velXyz[b + 1] * dt;
                posXyz[b + 2] += velXyz[b + 2] * dt;
            }
        }

        public static void BatchSmokeOcclusion(
            float[] raysFromTo, int rayCount, float[] cloudsXyzrD, int cloudCount,
            float threshold, byte[] outBlocked)
        {
            if (raysFromTo == null || outBlocked == null || rayCount <= 0
                || raysFromTo.Length < rayCount * 6 || outBlocked.Length < rayCount || !IsFinite(threshold))
                return;
            if (cloudsXyzrD == null || cloudCount <= 0) cloudCount = 0;
            else if (cloudsXyzrD.Length < cloudCount * 5) cloudCount = cloudsXyzrD.Length / 5;

            EnsureInitialized();
            if (available && nativeVersion >= 270)
            {
                dw_batch_smoke_occlusion(raysFromTo, rayCount, cloudsXyzrD, cloudCount, threshold, outBlocked);
                return;
            }

            if (cloudsXyzrD == null || cloudCount <= 0)
            {
                for (int i = 0; i < rayCount; i++) outBlocked[i] = 0;
                return;
            }

            for (int i = 0; i < rayCount; i++)
            {
                int rb = i * 6;
                float ax = raysFromTo[rb], ay = raysFromTo[rb + 1], az = raysFromTo[rb + 2];
                float dx = raysFromTo[rb + 3] - ax, dy = raysFromTo[rb + 4] - ay, dz = raysFromTo[rb + 5] - az;
                float lenSq = dx * dx + dy * dy + dz * dz;
                if (lenSq < 10.24f) { outBlocked[i] = 0; continue; }
                float len = (float)Math.Sqrt(lenSq);
                float inv = 1f / len;
                float ux = dx * inv, uy = dy * inv, uz = dz * inv;
                float optical = 0f;
                for (int c = 0; c < cloudCount; c++)
                {
                    int cb = c * 5;
                    float r = cloudsXyzrD[cb + 3], dens = cloudsXyzrD[cb + 4];
                    if (r <= 0.1f || dens <= 0.01f) continue;
                    float ox = ax - cloudsXyzrD[cb], oy = ay - cloudsXyzrD[cb + 1], oz = az - cloudsXyzrD[cb + 2];
                    float proj = ox * ux + oy * uy + oz * uz;
                    float disc = proj * proj - (ox * ox + oy * oy + oz * oz - r * r);
                    if (disc <= 0f) continue;
                    float s = (float)Math.Sqrt(disc);
                    float t0 = SimMath.Clamp(-proj - s, 0f, len);
                    float t1 = SimMath.Clamp(-proj + s, 0f, len);
                    if (t1 - t0 > 0.05f)
                    {
                        optical += ((t1 - t0) / (r * 1.45f)) * dens;
                        if (optical >= threshold) break;
                    }
                }
                outBlocked[i] = optical >= threshold ? (byte)1 : (byte)0;
            }
        }

        public static void BatchMineTriggers(
            float[] minesXyzRAt, int mineCount, float[] targetsXyzVeh, int targetCount,
            int[] outTriggerIdx)
        {
            if (minesXyzRAt == null || outTriggerIdx == null || mineCount <= 0
                || minesXyzRAt.Length < mineCount * 5 || outTriggerIdx.Length < mineCount)
                return;
            if (targetsXyzVeh == null || targetCount <= 0) targetCount = 0;
            else if (targetsXyzVeh.Length < targetCount * 4) targetCount = targetsXyzVeh.Length / 4;

            EnsureInitialized();
            if (available && nativeVersion >= 270)
            {
                dw_batch_mine_triggers(minesXyzRAt, mineCount, targetsXyzVeh, targetCount, outTriggerIdx);
                return;
            }

            if (targetsXyzVeh == null || targetCount <= 0)
            {
                for (int m = 0; m < mineCount; m++) outTriggerIdx[m] = -1;
                return;
            }

            for (int m = 0; m < mineCount; m++)
            {
                int mb = m * 5;
                float mx = minesXyzRAt[mb], my = minesXyzRAt[mb + 1], mz = minesXyzRAt[mb + 2];
                float rSq = minesXyzRAt[mb + 3] * minesXyzRAt[mb + 3];
                bool atOnly = minesXyzRAt[mb + 4] > 0.5f;
                int hit = -1;
                for (int t = 0; t < targetCount; t++)
                {
                    int tb = t * 4;
                    if (atOnly && targetsXyzVeh[tb + 3] < 0.5f) continue;
                    float dx = targetsXyzVeh[tb] - mx;
                    float dy = targetsXyzVeh[tb + 1] - my;
                    float dz = targetsXyzVeh[tb + 2] - mz;
                    if (Math.Abs(dy) <= 2.4f && (dx * dx + dz * dz) <= rSq)
                    {
                        hit = t;
                        break;
                    }
                }
                outTriggerIdx[m] = hit;
            }
        }

        public static void BatchFragmentationEval(
            float blastX, float blastY, float blastZ,
            float blastRadius, float blastPower, float indoorMult,
            float[] targetsXyzCov, int targetCount,
            float[] outFragDmg, float[] outOverpressure01)
        {
            if (targetsXyzCov == null || outFragDmg == null || outOverpressure01 == null || targetCount <= 0
                || targetsXyzCov.Length < targetCount * 4 || outFragDmg.Length < targetCount || outOverpressure01.Length < targetCount
                || !IsFinite(blastX) || !IsFinite(blastY) || !IsFinite(blastZ)
                || !IsFinite(blastRadius) || blastRadius <= 0.1f || !IsFinite(blastPower) || !IsFinite(indoorMult))
                return;

            EnsureInitialized();
            if (available && nativeVersion >= 280)
            {
                dw_batch_fragmentation_eval(
                    blastX, blastY, blastZ, blastRadius, blastPower, indoorMult,
                    targetsXyzCov, targetCount, outFragDmg, outOverpressure01);
                return;
            }

            float invR = 1f / blastRadius;
            float pScale = SimMath.Clamp(blastPower * 0.15f, 0.35f, 2.5f);
            float inM = SimMath.Clamp(indoorMult, 1.0f, 1.85f);
            for (int i = 0; i < targetCount; i++)
            {
                int tb = i * 4;
                float dx = targetsXyzCov[tb] - blastX;
                float dy = targetsXyzCov[tb + 1] - blastY;
                float dz = targetsXyzCov[tb + 2] - blastZ;
                float cover = SimMath.Clamp(targetsXyzCov[tb + 3], 0f, 1f);
                float dist = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
                if (dist >= blastRadius * 1.35f)
                {
                    outFragDmg[i] = 0f;
                    outOverpressure01[i] = 0f;
                    continue;
                }
                float normD = SimMath.Clamp(dist * invR, 0f, 1.35f);
                outFragDmg[i] = normD < 1f ? 85f * pScale * (1f - normD) * (1f - normD) * (1f - cover * 0.92f) : 0f;
                float opF = SimMath.Clamp(1f - dist / (blastRadius * 1.35f), 0f, 1f);
                outOverpressure01[i] = SimMath.Clamp(opF * opF * pScale * inM * (1f - cover * 0.48f), 0f, 1f);
            }
        }
    }
}
