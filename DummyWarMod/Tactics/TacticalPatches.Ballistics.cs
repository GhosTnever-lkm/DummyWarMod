using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Audio;
using DummyWarMod.Civilians;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics.TerminalBallistics;
using DummyWarMod.Weapons;
using HarmonyLib;
using UnityEngine;

namespace DummyWarMod.Tactics
{
    public static partial class TacticalPatches
    {
        private static readonly Dictionary<int, ObstacleMaterial> obstacleMatCache = new Dictionary<int, ObstacleMaterial>(128);
        internal static bool ActiveSegmentIsBluntHeavyPistol;

        public static void ResetObstacleMaterialCache()
        {
            obstacleMatCache.Clear();
        }

        private const int MaxBarriers = 4;
        private const int MaxRicochets = 3;

        // Round objects are pooled by the game: forget the previous shot before a new one flies.
        [HarmonyPatch(typeof(Ballistics), "Take")]
        private static class Patch_Ballistics_Take
        {
            private static void Postfix(object __result) => RoundSpecs.OnTaken(__result);
        }

        [HarmonyPatch(typeof(Ballistics), nameof(Ballistics.Fire))]
        private static class Patch_Ballistics_Fire
        {
            private static void Prefix(Ballistics __instance)
            {
                // Ricochets are resolved below from the bullet and the surface, not by one flat chance.
                if (RoundSpecs.Enabled && TacticalReflectionCache.RoundRefsReady) __instance.Ricochet = 0f;
            }

            private static void Postfix(object ___flying, WeaponDef weapon)
            {
                if (RoundSpecs.Enabled) RoundSpecs.OnFired(___flying, weapon);
            }
        }

        // One bullet, one crack: the game's own pass-by assumes muzzle speed for the whole flight.
        [HarmonyPatch(typeof(Acoustics), nameof(Acoustics.BulletPassed))]
        private static class Patch_Acoustics_BulletPassed
        {
            private static bool Prefix() => !SupersonicCrackSystem.OwnsFlybys;
        }

        // Sights, scopes and the AI hold over with the same trajectory the bullet really flies.
        [HarmonyPatch(typeof(WeaponDef), nameof(WeaponDef.Drop))]
        private static class Patch_WeaponDef_Drop
        {
            private static bool Prefix(WeaponDef __instance, float distance, ref float __result)
                => !RoundSpecs.Enabled || !RoundSpecs.TryDrop(__instance, distance, out __result);
        }

        [HarmonyPatch(typeof(WeaponDef), nameof(WeaponDef.FlightTime))]
        private static class Patch_WeaponDef_FlightTime
        {
            private static bool Prefix(WeaponDef __instance, float distance, ref float __result)
                => !RoundSpecs.Enabled || !RoundSpecs.TryFlightTime(__instance, distance, out __result);
        }

        // =========================================================================
        //  1. BALLISTICS OVERHAUL (Transonic Drag, Obstacle Penetration, Ricochet)
        // =========================================================================
        [HarmonyPatch]
        private static class Patch_Ballistics_Step
        {
            private static MethodBase TargetMethod() => TacticalReflectionCache.RoundType != null
                ? AccessTools.Method(typeof(Ballistics), "Step", new[] { TacticalReflectionCache.RoundType, typeof(float) })
                : AccessTools.Method(typeof(Ballistics), "Step");

            private static void Prefix(object r)
            {
                if (!ModConfig.EnableBallisticsOverhaul.Value || r == null) return;
                bool useFast = TacticalReflectionCache.RoundRefsReady;
                if (!useFast && (TacticalReflectionCache.fiRoundDrag == null || TacticalReflectionCache.fiRoundVel == null)) return;

                RoundSpecs.RoundInfo ex = RoundSpecs.Of(r);
                float curDrag = useFast ? TacticalReflectionCache.RoundDragRef(r) : (float)TacticalReflectionCache.fiRoundDrag.GetValue(r);
                if (float.IsNaN(curDrag)||float.IsInfinity(curDrag)) return;
                if (ex.BaseDrag < 0f) ex.BaseDrag = curDrag;

                Vector3 vel = useFast ? TacticalReflectionCache.RoundVelRef(r) : (Vector3)TacticalReflectionCache.fiRoundVel.GetValue(r);
                float spd = vel.magnitude;
                if (float.IsNaN(spd)||float.IsInfinity(spd)) return;
                float effDrag = ex.Spec != null
                    ? BulletSpecModel.DragPerMeter(ex.Spec, spd, ex.Tumbling)
                    : BallisticsModel.EffectiveDrag(ex.BaseDrag, spd);
                if (float.IsNaN(effDrag)||float.IsInfinity(effDrag)) return;
                if (useFast) TacticalReflectionCache.RoundDragRef(r) = effDrag;
                else TacticalReflectionCache.fiRoundDrag.SetValue(r, effDrag);
            }
        }

        [HarmonyPatch]
        private static class Patch_Ballistics_Segment
        {
            private struct SegmentPreState
            {
                public HitZone PrevLast;
                public Vector3 PreVelocity;
                public Vector3 EntryPoint;
            }

            private static MethodBase TargetMethod() => TacticalReflectionCache.RoundType != null
                ? AccessTools.Method(typeof(Ballistics), "Segment", new[] { TacticalReflectionCache.RoundType, typeof(Vector3), typeof(Vector3), typeof(Vector3).MakeByRefType() })
                : AccessTools.Method(typeof(Ballistics), "Segment");

            private static void Prefix(object r, ref Vector3 a, Vector3 b, ref Vector3 velocity, out SegmentPreState __state)
            {
                __state = default;
                ActiveSegmentIsBluntHeavyPistol = false;
                RoundSpecs.ActiveSpec = null;
                RoundSpecs.ActiveArmorRetained = -1f;
                if (r == null) return;
                __state.PreVelocity = velocity;
                if (RoundSpecs.Enabled)
                {
                    RoundSpecs.RoundInfo info = RoundSpecs.Of(r);
                    RoundSpecs.ActiveSpec = info.Spec;
                    RoundSpecs.ActiveSpeed = velocity.magnitude;
                    RoundSpecs.ActiveTumbling = info.Tumbling;
                }
                bool useFast = TacticalReflectionCache.RoundRefsReady;
                __state.PrevLast = useFast
                    ? TacticalReflectionCache.RoundLastRef(r)
                    : (TacticalReflectionCache.fiRoundLast?.GetValue(r) as HitZone);

                // BP-003: Flag heavy blunt pistol/SMG projectiles (.45 ACP / .50 AE) before vanilla Segment invokes ArenaTarget.Stops
                bool isFrag = useFast ? TacticalReflectionCache.RoundFragRef(r)
                    : (TacticalReflectionCache.fiRoundFrag != null && (bool)TacticalReflectionCache.fiRoundFrag.GetValue(r));
                bool isPellet = useFast ? TacticalReflectionCache.RoundPelletRef(r)
                    : (TacticalReflectionCache.fiRoundPellet != null && (bool)TacticalReflectionCache.fiRoundPellet.GetValue(r));
                if (!isFrag && !isPellet)
                {
                    float rMass = useFast ? TacticalReflectionCache.RoundMassRef(r)
                        : (TacticalReflectionCache.fiRoundMass != null ? (float)TacticalReflectionCache.fiRoundMass.GetValue(r) : 0.008f);
                    ActiveSegmentIsBluntHeavyPistol = LethalityModel.IsHeavyBluntPistolProjectile(rMass, velocity.magnitude);
                }

                if (!BallisticPenetrationPipeline.IsActive) return;
                BallisticPenetrationPipeline.OnSegmentBeforeVanilla(r, ref a, b, velocity, out __state.EntryPoint);
            }

            private static void Postfix(object r, Vector3 a, Vector3 b, ref Vector3 velocity, ref bool __result, SegmentPreState __state)
            {
                ActiveSegmentIsBluntHeavyPistol = false;
                RoundSpecs.ActiveSpec = null;
                if (!ModConfig.EnableBallisticsOverhaul.Value || r == null) return;
                bool useFast = TacticalReflectionCache.RoundRefsReady;
                if (!useFast && (TacticalReflectionCache.fiRoundDone == null || TacticalReflectionCache.fiRoundEnd == null)) return;

                if (useFast && ModConfig.EnableEnhancedTracers.Value && !TacticalReflectionCache.RoundFragRef(r))
                {
                    RoundSpecs.RoundInfo seen = RoundSpecs.Of(r);
                    bool hot = seen.HotSteps > 0;
                    if (hot) seen.HotSteps--;
                    float v0 = __state.PreVelocity.magnitude;
                    BulletWakeFx.Trace(a, __result ? TacticalReflectionCache.RoundPosRef(r) : b, v0,
                        TacticalReflectionCache.RoundTracerRef != null && TacticalReflectionCache.RoundTracerRef(r), hot,
                        0.5f * TacticalReflectionCache.RoundMassRef(r) * v0 * v0);
                }

                // Supersonic N-wave bullet crack / subsonic whiz audio near player's camera
                if (DummyWarMod.Audio.SupersonicCrackSystem.Instance != null)
                {
                    float segMass = useFast ? TacticalReflectionCache.RoundMassRef(r)
                        : (TacticalReflectionCache.fiRoundMass != null ? (float)TacticalReflectionCache.fiRoundMass.GetValue(r) : 0.008f);
                    RoundSpecs.RoundInfo passing = RoundSpecs.Of(r);
                    bool splinter = useFast && TacticalReflectionCache.RoundFragRef(r);
                    float flown = TacticalReflectionCache.RoundTravelledRef != null ? TacticalReflectionCache.RoundTravelledRef(r) : 10f;
                    // Stop the pass-by where the bullet really ended this step.
                    Vector3 reached = __result && useFast ? TacticalReflectionCache.RoundPosRef(r) : b;
                    DummyWarMod.Audio.SupersonicCrackSystem.Instance.ProcessBulletSegment(a, reached, __state.PreVelocity.magnitude, segMass,
                        passing.Spec != null ? passing.Spec.DiameterM : 0.006f, passing.Tumbling || splinter, flown);
                }

                // Trigger physical anatomy penetration whenever vanilla struck a new HitZone (even if vanilla kept Done=false on high-speed pass-through!)
                if (BallisticPenetrationPipeline.IsActive)
                {
                    HitZone curLast = useFast
                        ? TacticalReflectionCache.RoundLastRef(r)
                        : (TacticalReflectionCache.fiRoundLast?.GetValue(r) as HitZone);
                    if (curLast != null && curLast != __state.PrevLast)
                    {
                        bool resolved = BallisticPenetrationPipeline.OnSegmentAfterBodyHit(r, a, b, __state.PreVelocity, __state.EntryPoint, curLast, ref velocity);
                        // A bullet that gave up real energy in a body leaves it yawing.
                        if (velocity.sqrMagnitude < __state.PreVelocity.sqrMagnitude * 0.72f) RoundSpecs.Of(r).Tumbling = true;
                        if (resolved)
                        {
                            return;
                        }
                    }
                }

                if (!__result) return;
                bool done = useFast ? TacticalReflectionCache.RoundDoneRef(r) : (bool)TacticalReflectionCache.fiRoundDone.GetValue(r);
                if (!done) return;

                string end = useFast ? TacticalReflectionCache.RoundEndRef(r) : TacticalReflectionCache.fiRoundEnd.GetValue(r) as string;
                if (string.IsNullOrEmpty(end) || !end.StartsWith("on ")) return;

                RoundSpecs.RoundInfo ex = RoundSpecs.Of(r);
                if (ex.Barriers >= MaxBarriers || ex.Ricochets >= MaxRicochets) return;

                Vector3 seg = b - a;
                float segLen = seg.magnitude;
                if (segLen < 1e-4f || float.IsNaN(segLen) || float.IsInfinity(segLen)) return;
                Vector3 dir = seg / segLen;
                float speed = velocity.magnitude;
                if (speed < 90f || float.IsNaN(speed) || float.IsInfinity(speed)) return;

                Vector3 hitPos = useFast ? TacticalReflectionCache.RoundPosRef(r) : (Vector3)TacticalReflectionCache.fiRoundPos.GetValue(r);
                if (!Physics.Raycast(hitPos - dir * 0.06f, dir, out RaycastHit hit, 0.16f, -5, QueryTriggerInteraction.Ignore))
                    return;

                Collider col = hit.collider;
                if (col == null) return;

                // Measure real obstacle thickness by casting back from exit side
                const float maxProbe = 1.25f;
                Vector3 backOrigin = hit.point + dir * maxProbe;
                float thickness = maxProbe;
                Vector3 exitPoint = hit.point + dir * 0.05f;
                Vector3 exitNormal = dir;
                if (col.Raycast(new Ray(backOrigin, -dir), out RaycastHit backHit, maxProbe))
                {
                    thickness = Mathf.Max(0.002f, Vector3.Distance(hit.point, backHit.point));
                    exitPoint = backHit.point;
                    exitNormal = backHit.normal;
                }

                int colId = col.GetInstanceID();
                string matName = "";
                if (!obstacleMatCache.TryGetValue(colId, out ObstacleMaterial mat))
                {
                    if (obstacleMatCache.Count >= 2048) obstacleMatCache.Clear();
                    Renderer rend = col.GetComponent<Renderer>();
                    matName = (rend != null && rend.sharedMaterial != null) ? rend.sharedMaterial.name : "";
                    mat = BallisticsModel.ClassifyMaterial(matName, col.name);
                    obstacleMatCache[colId] = mat;
                }
                float mass = useFast ? TacticalReflectionCache.RoundMassRef(r) : (float)TacticalReflectionCache.fiRoundMass.GetValue(r);
                bool frag = useFast ? TacticalReflectionCache.RoundFragRef(r) : (bool)TacticalReflectionCache.fiRoundFrag.GetValue(r);

                // 10-material tactical bullet impact acoustics (Concrete / Brick / Wood / Metal / Dirt / Water / Glass)
                if (TacticalAcousticsEngine.Instance != null)
                {
                    ImpactSurfaceKind impSurf = TacticalAudioModel.ClassifyImpactSurface(string.IsNullOrEmpty(matName) ? col.name : (matName + " " + col.name));
                    float impEnergy = Mathf.Clamp(0.5f * mass * speed * speed * 0.001f, 0.5f, 4.5f);
                    TacticalAcousticsEngine.Instance.PlayMaterialImpact(hit.point, impSurf, impEnergy);
                }

                Vector3 rnd = UnityEngine.Random.insideUnitSphere;
                var simDir = new SimVec3(dir.x, dir.y, dir.z);
                var simNormal = new SimVec3(hit.normal.x, hit.normal.y, hit.normal.z);
                var simScatter = new SimVec3(rnd.x, rnd.y, rnd.z);
                PenetrationResult pen;
                bool tumbles = true;
                if (ex.Spec != null && !frag)
                {
                    BulletSpecModel.BarrierResult real = BulletSpecModel.EvaluateBarrier(ex.Spec, simDir, simNormal, speed, thickness, mat,
                        ex.Tumbling, UnityEngine.Random.value, UnityEngine.Random.value, simScatter);
                    tumbles = real.Tumbling;
                    pen = new PenetrationResult
                    {
                        Penetrated = real.Penetrated,
                        Ricocheted = real.Ricocheted,
                        ExitSpeed = real.ExitSpeed,
                        ExitDirection = real.ExitDirection,
                        EffectiveThickness = thickness,
                        Material = mat
                    };
                }
                else
                {
                    pen = BallisticsModel.EvaluateObstacleImpact(simDir, simNormal, speed, mass, thickness, mat, frag, UnityEngine.Random.value, simScatter);
                }

                if (pen.Penetrated && thickness < maxProbe)
                {
                    ex.Barriers++;
                    ex.Tumbling = tumbles;
                    Vector3 outDir = new Vector3(pen.ExitDirection.X, pen.ExitDirection.Y, pen.ExitDirection.Z);
                    if (useFast)
                    {
                        TacticalReflectionCache.RoundDoneRef(r) = false;
                        TacticalReflectionCache.RoundPosRef(r) = exitPoint + outDir * 0.025f;
                        TacticalReflectionCache.RoundLastRef(r) = null;
                    }
                    else
                    {
                        TacticalReflectionCache.fiRoundDone.SetValue(r, false);
                        TacticalReflectionCache.fiRoundPos.SetValue(r, exitPoint + outDir * 0.025f);
                        TacticalReflectionCache.fiRoundLast.SetValue(r, null);
                    }
                    velocity = outDir * pen.ExitSpeed;
                    TacticalTelemetry.PenetrationHits++;

                    if (ShotEffects.Instance != null)
                    {
                        ShotEffects.Instance.Puff(exitPoint, exitNormal, outDir, mat == ObstacleMaterial.SheetMetal || mat == ObstacleMaterial.SteelArmor);
                    }
                }
                else if (pen.Ricocheted)
                {
                    ex.Ricochets++;
                    ex.Tumbling = true;
                    if (mat != ObstacleMaterial.EarthSandbag && mat != ObstacleMaterial.Wood) ex.HotSteps = 2;
                    Vector3 outDir = new Vector3(pen.ExitDirection.X, pen.ExitDirection.Y, pen.ExitDirection.Z);
                    if (useFast)
                    {
                        TacticalReflectionCache.RoundDoneRef(r) = false;
                        TacticalReflectionCache.RoundPosRef(r) = hit.point + hit.normal * 0.015f;
                        TacticalReflectionCache.RoundLastRef(r) = null;
                    }
                    else
                    {
                        TacticalReflectionCache.fiRoundDone.SetValue(r, false);
                        TacticalReflectionCache.fiRoundPos.SetValue(r, hit.point + hit.normal * 0.015f);
                        TacticalReflectionCache.fiRoundLast.SetValue(r, null);
                    }
                    velocity = outDir * pen.ExitSpeed;
                    TacticalTelemetry.RicochetHits++;

                    if (ShotEffects.Instance != null)
                    {
                        ShotEffects.Instance.Ricochet(hit.point, outDir, hit.normal);
                    }
                    DummyWarMod.Audio.SupersonicCrackSystem.Instance?.PlayRicochet(
                        hit.point,
                        outDir * pen.ExitSpeed,
                        mass,
                        mat == ObstacleMaterial.SheetMetal || mat == ObstacleMaterial.SteelArmor);
                }
            }
        }

        [HarmonyPatch]
        private static class Patch_Ballistics_Finish
        {
            private static MethodBase TargetMethod() => TacticalReflectionCache.RoundType != null
                ? AccessTools.Method(typeof(Ballistics), "Finish", new[] { TacticalReflectionCache.RoundType })
                : AccessTools.Method(typeof(Ballistics), "Finish");

            private static void Postfix(object r)
            {
                BallisticPenetrationPipeline.ReleaseRoundState(r);
            }
        }

        [HarmonyPatch(typeof(ArenaTarget), nameof(ArenaTarget.Initialize), new[] { typeof(RagdollBody), typeof(Vector3) })]
        private static class Patch_ArenaTarget_Initialize_AnatomyRig
        {
            private static void Postfix(ArenaTarget __instance, RagdollBody body)
            {
                if (body == null || __instance == null) return;
                // Build child trigger rig immediately while within the active near-camera budget (<= 24);
                // in 50v50 / 100v100, OptimizationManager dynamically enables the 24 closest living soldiers!
                AnatomyHitboxRig.EnsureOn(body, __instance, respectBudget: true);
            }
        }

        // Enhanced near-miss suppression up to 6m (vanilla only triggers within ~2.5m!)
        [HarmonyPatch(typeof(ReconstructionDemo), nameof(ReconstructionDemo.Sense))]
        private static class Patch_ReconstructionDemo_Sense
        {
            private static void Postfix(ArenaTarget shooter, Vector3 from, Vector3 to)
            {
                if (!ModConfig.EnableSuppressionOverhaul.Value) return;
                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                if (mgr == null) return;

                Vector3 seg = to - from;
                float lenSq = seg.sqrMagnitude;
                if (lenSq < 1f || float.IsNaN(lenSq) || float.IsInfinity(lenSq)) return;

                int shooterTeam = (shooter != null && shooter.Brain != null) ? shooter.Brain.Team : -1;
                float mass = 0.004f;
                float speed = 820f;
                if (shooter != null && shooter.Rifle != null && shooter.Rifle.Def != null)
                {
                    mass = shooter.Rifle.Def.BulletMass;
                    speed = shooter.Rifle.Def.MuzzleVelocity;
                }

                // Sample around impact point & midpoint via O(1) spatial grid (fast even at 100v100!)
                Vector3 samplePt = to;
                mgr.SoldierGrid.QueryRadius(samplePt.x, samplePt.z, 12f, scratchBrains);
                try
                {
                    for (int i = 0; i < scratchBrains.Count; i++)
                {
                    CombatBrain b = scratchBrains[i];
                    if (b == null || !b.Alive || b.PlayerControlled) continue;
                    if (shooterTeam >= 0 && b.Team == shooterTeam) continue;

                    Vector3 p = TacticalCombatManager.SafePos(b) + Vector3.up * 0.6f;
                    float t = Mathf.Clamp01(Vector3.Dot(p - from, seg) / lenSq);
                    Vector3 closest = from + seg * t;
                    float missDist = Vector3.Distance(p, closest);
                    if (missDist <= 6.2f)
                    {
                        SoldierTacticalState st = mgr.GetState(b);
                        st.Belief.ObserveAcousticCue(BeliefSourceKind.Gunshot, TacticalCombatManager.ToSim(from), Mathf.Clamp01(1f - missDist / 8f), Vector3.Distance(p, from), Time.time, b.GetInstanceID() ^ Time.frameCount);
                        CoverPoint cp = TacticalCombatManager.GetVanillaCover(b);
                        bool inCover = cp != null && (cp.Position - p).sqrMagnitude < 4f;
                        float gain = st.Suppression.AddNearMiss(missDist, mass, speed, inCover, st.Morale.Morale * 0.01f);
                        if (gain > 0.02f && st.Suppression.Level > b.Suppression)
                        {
                            TacticalCombatManager.SetVanillaSuppression(b, st.Suppression.Level);
                        }
                    }
                    }
                }
                finally
                {
                    scratchBrains.Clear();
                }
            }
        }

        // Explosion suppression & morale shockwave
        [HarmonyPatch(typeof(ReconstructionDemo), nameof(ReconstructionDemo.Detonate))]
        private static class Patch_ReconstructionDemo_Detonate
        {
            private static void Postfix(Vector3 centre, float power)
            {
                if (float.IsNaN(power)||float.IsInfinity(power)||float.IsNaN(centre.x)||float.IsNaN(centre.y)||float.IsNaN(centre.z)) return;
                CivilianManager.Instance?.BroadcastDanger(centre, power * 1.4f);
                // Multi-layer explosion acoustics (close blast + delayed debris/shrapnel + speed-of-sound thunder; strictly 0% tinnitus per IDEA-004 [NO]!)
                TacticalAcousticsEngine.Instance?.PlayMultiLayerExplosion(centre, 26f * Mathf.Clamp(power, 0.6f, 2.5f), power >= 1.35f);
                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                if (mgr == null) return;
                if (!ModConfig.EnableSuppressionOverhaul.Value && !ModConfig.EnableMoraleSystem.Value) return;

                float radius = 26f * Mathf.Clamp(power, 0.6f, 2.5f);
                mgr.SoldierGrid.QueryRadius(centre.x, centre.z, radius, scratchBrains);
                try
                {
                    for (int i = 0; i < scratchBrains.Count; i++)
                {
                    CombatBrain b = scratchBrains[i];
                    if (b == null || !b.Alive) continue;
                    Vector3 p = TacticalCombatManager.SafePos(b);
                    float d = Vector3.Distance(centre, p);
                    if (d > radius) continue;

                    SoldierTacticalState st = mgr.GetState(b);
                    st.Belief.ObserveAcousticCue(BeliefSourceKind.Explosion, TacticalCombatManager.ToSim(centre), Mathf.Clamp01(1f - d / radius), d, Time.time, b.GetInstanceID() ^ Time.frameCount);
                    CoverPoint cp = TacticalCombatManager.GetVanillaCover(b);
                    bool inCover = cp != null && (cp.Position - p).sqrMagnitude < 4f;
                    if (ModConfig.EnableSuppressionOverhaul.Value)
                    {
                        st.Suppression.AddExplosion(d, power, inCover);
                        TacticalCombatManager.SetVanillaSuppression(b, st.Suppression.Level);
                    }
                    if (ModConfig.EnableMoraleSystem.Value && !b.PlayerControlled)
                    {
                        st.Morale.OnExplosionShock(1f - d / radius);
                    }
                    if (ModConfig.EnableDetailedWoundAnimations.Value && d < 14f && !b.PlayerControlled)
                    {
                        st.WoundAnim.TriggerBlastConcussion(1f - d / 14f);
                    }
                    if (ModConfig.EnableMedicalOverhaul.Value && d < 14f && !b.PlayerControlled)
                    {
                        st.Medical.ApplyConcussion(Mathf.Clamp01((1f - d / 14f) * Mathf.Clamp(power, 0.6f, 2.0f)));
                    }
                    }
                }
                finally
                {
                    scratchBrains.Clear();
                }
            }
        }

        // =========================================================================
        //  2. SUPPRESSION & MORALE BEHAVIOR ENFORCEMENT
        // =========================================================================
        [HarmonyPatch(typeof(CombatBrain), "GoProneWhenPinned")]
        private static class Patch_CombatBrain_GoProneWhenPinned
        {
            private static void Postfix(CombatBrain __instance, ref CombatOrders orders)
            {
                if (!ModConfig.EnableSuppressionOverhaul.Value || __instance == null || __instance.PlayerControlled) return;
                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                if (mgr == null) return;

                SoldierTacticalState st = mgr.GetState(__instance);
                if (st == null) return;
                var snap = st.LastSuppression;
                if (snap.Posture == SuppressionPosture.PinnedProne)
                {
                    if (__instance.Body != null && (__instance.Body.Prone || __instance.Body.ProneRoom()))
                    {
                        orders.Prone = true;
                    }
                    else
                    {
                        orders.Crouch = Mathf.Max(orders.Crouch, 0.95f);
                    }
                    orders.Hunch = Mathf.Max(orders.Hunch, 0.8f);
                }
                else if (snap.Posture == SuppressionPosture.Crouch)
                {
                    orders.Crouch = Mathf.Max(orders.Crouch, 0.78f);
                    orders.Hunch = Mathf.Max(orders.Hunch, 0.55f);
                }
            }
        }

        [HarmonyPatch(typeof(CombatBrain), "AimWithError")]
        private static class Patch_CombatBrain_AimWithError
        {
            private static void Prefix(CombatBrain __instance, ref float extra)
            {
                if (__instance == null || __instance.PlayerControlled) return;
                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                if (mgr == null) return;
                SoldierTacticalState st = mgr.GetState(__instance);

                // Individual soldier marksmanship & reaction-time window on newly acquired targets
                if (st != null)
                {
                    float aimMult = st.Skills.AimErrorMultiplier > 0.1f ? st.Skills.AimErrorMultiplier : 1.0f;
                    extra = Mathf.Max(0.15f, extra * aimMult + (aimMult - 1.0f) * 1.15f);
                    if (Time.time < st.ReactionReadyAt)
                    {
                        float remain = Mathf.Clamp(st.ReactionReadyAt - Time.time, 0f, 0.65f);
                        extra += remain * 3.2f;
                    }
                }

                if (st != null)
                {
                    if (ModConfig.EnableSuppressionOverhaul.Value)
                        extra += st.LastSuppression.AccuracyPenaltyDeg * 0.45f;
                    if (ModConfig.EnableMoraleSystem.Value && st.LastMorale.AccuracyMult > 1.01f)
                        extra += (st.LastMorale.AccuracyMult - 1f) * 2.2f;
                    if (ModConfig.EnableMedicalOverhaul.Value)
                        extra += st.LastMedical.AimPenaltyDeg * 0.5f;
                    // Grip loss affects the AI's aim, never the player's reticle or projectile path.
                    if (ModConfig.EnableDeepAnatomy.Value && st.LastAnatomy.AimSwayMult > 1f)
                        extra += Mathf.Min(1.25f, (st.LastAnatomy.AimSwayMult - 1f) * 0.38f);
                    if (Time.time < st.BlindedUntil && st.BlindAimPenaltyDeg > 0.01f)
                        extra += st.BlindAimPenaltyDeg;
                }
                if (float.IsNaN(extra) || float.IsInfinity(extra)) extra = 0.5f;

                // BP-004: Realistic sustained burst heat dispersion on high-RPM assault rifles (e.g. HK416 850 RPM vs AK-74 650 RPM)
                // Reads vanilla CarriedRifle.Heat (zero-GC, zero catalog mutation, excludes SMGs / AS Val / belt LMGs).
                CarriedRifle curRifle = __instance.Body != null ? __instance.Body.Rifle : null;
                if (curRifle != null && curRifle.Def != null && !curRifle.Def.Pistol
                    && curRifle.Def.Class == WeaponClass.Rifle && curRifle.Def.Rpm > 700f && curRifle.Heat > 0.05f)
                {
                    float rpmFactor = Mathf.Clamp((curRifle.Def.Rpm - 650f) / 200f, 0f, 1.15f);
                    extra += rpmFactor * Mathf.Clamp01(curRifle.Heat) * 0.30f;
                }

                int lighting = ModConfig.LightingMode.Value;
                if (lighting > 0)
                {
                    CombatBrain enemy = __instance.Enemy;
                    bool targetLit = enemy != null && enemy.Body != null
                        && ((TacticalModules.HasAnyActiveFlashlight && TacticalModules.IsFlashlightOn(enemy.Body))
                            || Time.time < mgr.GetState(enemy).MuzzleFlashUntil);
                    float darkPenalty = lighting == 2 ? 0.85f : 0.30f;
                    extra += targetLit ? darkPenalty * 0.40f : darkPenalty;
                }

                if (TacticalModules.HasAnyActiveFlashlight)
                {
                    Vector3 eye = (__instance.Body != null && __instance.Body.Body != null && __instance.Body.Body.Head != null && __instance.Body.Body.Head.Body != null)
                        ? __instance.Body.Body.Head.Body.position
                        : (TacticalCombatManager.SafePos(__instance) + Vector3.up * 1.45f);
                    Vector3 lookDir = (__instance.Enemy != null && __instance.Enemy.Alive)
                        ? (TacticalCombatManager.SafePos(__instance.Enemy) - eye)
                        : __instance.transform.forward;
                    float glare = TacticalModules.GetFlashlightBlindFactor(eye, lookDir, 16f);
                    if (glare > 0.05f)
                    {
                        extra += glare * (lighting == 2 ? 3.2f : (lighting == 1 ? 2.0f : 1.1f));
                    }
                }
            }
        }

        private const float HomeRadius = 5f;
        private const float PanicGoalKeepSec = 4f;

        private static Vector3 HomeFor(CombatBrain brain, Vector3 here)
        {
            Vector3 home = brain.HasHome ? brain.HomeBase : here;
            if (Flat(home - here).sqrMagnitude < 36f && BattleDirector.Instance != null)
                home = BattleDirector.Instance.BasePoint(Mathf.Clamp(brain.Team, 0, 1));
            return home;
        }

        /// <summary>
        /// Where a panicking man runs. Vanilla cover, the way home and the hit reaction each steer him in the same step;
        /// all of them go through here, so he keeps a single destination.
        /// </summary>
        private static bool TryGetPanicGoal(CombatBrain brain, SoldierTacticalState st, Vector3 here, out Vector3 goal)
        {
            if (Time.time < st.PanicGoalUntil && Time.time - st.LastPanicAt < 1f && Flat(st.PanicGoal - here).sqrMagnitude > 1f)
            {
                goal = st.PanicGoal;
                return true;
            }

            CoverPoint cover = TacticalCombatManager.GetVanillaCover(brain);
            if (cover != null) goal = cover.Position;
            else if (Time.time < st.HitReactionUntil && st.HasHitReactionGoal) goal = st.HitReactionGoal;
            else
            {
                goal = HomeFor(brain, here);
                if (!st.LastMorale.ShouldRetreat || Flat(goal - here).sqrMagnitude <= HomeRadius * HomeRadius) return false;
            }
            st.PanicGoal = goal;
            st.PanicGoalUntil = Time.time + PanicGoalKeepSec;
            return true;
        }

        [HarmonyPatch(typeof(CombatBrain), "Panic")]
        private static class Patch_CombatBrain_Panic
        {
            private static void Postfix(CombatBrain __instance, ref CombatOrders orders)
            {
                if (!ModConfig.EnableMoraleSystem.Value || __instance == null || __instance.PlayerControlled) return;
                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                if (mgr == null) return;
                SoldierTacticalState st = mgr.GetState(__instance);
                if (st == null) return;
                RetreatHome(__instance, st, ref orders);
                RecordGoalFlip(__instance, st);
            }

            /// <summary>Counts how often a panicking man turns round to a different place within a second.</summary>
            private static void RecordGoalFlip(CombatBrain brain, SoldierTacticalState st)
            {
                float since = Time.time - st.LastPanicAt;
                if (since > 0f && since < 1f) TacticalTelemetry.PanicSeconds += since;
                st.LastPanicAt = Time.time;
                if (TacticalReflectionCache.BrainHasDestRef == null || TacticalReflectionCache.BrainDestRef == null
                    || !TacticalReflectionCache.BrainHasDestRef(brain)) return;
                Vector3 dest = TacticalReflectionCache.BrainDestRef(brain);
                if (since < 1f && (dest - st.LastPanicDest).sqrMagnitude > 9f) TacticalTelemetry.PanicGoalFlips++;
                st.LastPanicDest = dest;
            }

            private static void RetreatHome(CombatBrain __instance, SoldierTacticalState st, ref CombatOrders orders)
            {
                // Cover comes first: sending him home from there made him run back and forth between the two.
                if (!st.LastMorale.ShouldRetreat || TacticalCombatManager.GetVanillaCover(__instance) != null) return;

                // Direct panicked soldiers toward friendly rear base instead of running randomly into open!
                Vector3 here = TacticalCombatManager.SafePos(__instance);
                Vector3 home = HomeFor(__instance, here);
                if (Flat(home - here).sqrMagnitude > HomeRadius * HomeRadius)
                {
                    if (TacticalReflectionCache.BrainSteer == null) return;
                    TacticalReflectionCache.BrainSteer(__instance, home, ref orders);
                    orders.Crouch = Mathf.Max(orders.Crouch, 0.35f);
                    orders.Hunch = 1f;
                }
                else
                {
                    // Nowhere further to run: get down instead of circling the base.
                    orders.Move = false;
                    orders.Crouch = 1f;
                    orders.Hunch = 1f;
                }
            }
        }
    }
}
