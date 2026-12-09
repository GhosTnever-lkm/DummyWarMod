using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Audio;
using DummyWarMod.Civilians;
using DummyWarMod.Diagnostics;
using DummyWarMod.Optimization;
using DummyWarMod.Simulation;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace DummyWarMod.Tactics
{
    public static class TacticalPatches
    {
        // =========================================================================
        //  SCRATCH BUFFERS & CACHES (reflection moved to TacticalReflectionCache)
        // =========================================================================
        private static readonly RaycastHit[] scratchFeel = new RaycastHit[1];
        private static readonly RaycastHit[] deserterClearHits = new RaycastHit[16];
        private static CombatBrain activeDeserterShotTarget;
        private static readonly List<CombatBrain> scratchBrains = new List<CombatBrain>(64);
        private static readonly List<CapturePoint> scratchCaptureKeys = new List<CapturePoint>(16);
        private static readonly Dictionary<int, ObstacleMaterial> obstacleMatCache = new Dictionary<int, ObstacleMaterial>(128);
        private static readonly double MsPerStopwatchTick = 1000.0 / Stopwatch.Frequency;
        private static readonly Func<CombatBrain, CombatBrain, bool> crowdedFilter = (other, self) =>
            other != null && other != self && other.Body != null && other.Body.Body != null
            && (other.Alive || other.Body.Phase == ActiveRagdollPhase.OnGround);

        public static void ResetObstacleMaterialCache()
        {
            obstacleMatCache.Clear();
        }

        private sealed class RoundExtra
        {
            public int Penetrations;
            public float BaseDrag = -1f;
        }
        private static readonly ConditionalWeakTable<object, RoundExtra> roundExtras = new ConditionalWeakTable<object, RoundExtra>();

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        // =========================================================================
        //  1. BALLISTICS OVERHAUL (Transonic Drag, Obstacle Penetration, Ricochet)
        // =========================================================================
        [HarmonyPatch]
        private static class Patch_Ballistics_Step
        {
            private static MethodBase TargetMethod() => AccessTools.Method(typeof(Ballistics), "Step");

            private static void Prefix(object r)
            {
                if (!ModConfig.EnableBallisticsOverhaul.Value || r == null) return;
                bool useFast = TacticalReflectionCache.RoundRefsReady;
                if (!useFast && (TacticalReflectionCache.fiRoundDrag == null || TacticalReflectionCache.fiRoundVel == null)) return;

                RoundExtra ex = roundExtras.GetOrCreateValue(r);
                float curDrag = useFast ? TacticalReflectionCache.RoundDragRef(r) : (float)TacticalReflectionCache.fiRoundDrag.GetValue(r);
                if (ex.BaseDrag < 0f) ex.BaseDrag = curDrag;

                Vector3 vel = useFast ? TacticalReflectionCache.RoundVelRef(r) : (Vector3)TacticalReflectionCache.fiRoundVel.GetValue(r);
                float effDrag = BallisticsModel.EffectiveDrag(ex.BaseDrag, vel.magnitude);
                if (useFast) TacticalReflectionCache.RoundDragRef(r) = effDrag;
                else TacticalReflectionCache.fiRoundDrag.SetValue(r, effDrag);
            }
        }

        [HarmonyPatch]
        private static class Patch_Ballistics_Segment
        {
            private static MethodBase TargetMethod() => AccessTools.Method(typeof(Ballistics), "Segment");

            private static void Postfix(object r, Vector3 a, Vector3 b, ref Vector3 velocity, ref bool __result)
            {
                if (!ModConfig.EnableBallisticsOverhaul.Value || !__result || r == null) return;
                bool useFast = TacticalReflectionCache.RoundRefsReady;
                if (!useFast && (TacticalReflectionCache.fiRoundDone == null || TacticalReflectionCache.fiRoundEnd == null)) return;

                bool done = useFast ? TacticalReflectionCache.RoundDoneRef(r) : (bool)TacticalReflectionCache.fiRoundDone.GetValue(r);
                if (!done) return;
                string end = useFast ? TacticalReflectionCache.RoundEndRef(r) : TacticalReflectionCache.fiRoundEnd.GetValue(r) as string;
                if (string.IsNullOrEmpty(end) || !end.StartsWith("on ")) return;

                RoundExtra ex = roundExtras.GetOrCreateValue(r);
                if (ex.Penetrations >= 2) return;

                Vector3 seg = b - a;
                float segLen = seg.magnitude;
                if (segLen < 1e-4f) return;
                Vector3 dir = seg / segLen;
                float speed = velocity.magnitude;
                if (speed < 140f) return;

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
                    thickness = Mathf.Max(0.015f, Vector3.Distance(hit.point, backHit.point));
                    exitPoint = backHit.point;
                    exitNormal = backHit.normal;
                }

                int colId = col.GetInstanceID();
                if (!obstacleMatCache.TryGetValue(colId, out ObstacleMaterial mat))
                {
                    if (obstacleMatCache.Count >= 2048) obstacleMatCache.Clear();
                    Renderer rend = col.GetComponent<Renderer>();
                    string matName = (rend != null && rend.sharedMaterial != null) ? rend.sharedMaterial.name : "";
                    mat = BallisticsModel.ClassifyMaterial(matName, col.name);
                    obstacleMatCache[colId] = mat;
                }
                float mass = useFast ? TacticalReflectionCache.RoundMassRef(r) : (float)TacticalReflectionCache.fiRoundMass.GetValue(r);
                bool frag = useFast ? TacticalReflectionCache.RoundFragRef(r) : (bool)TacticalReflectionCache.fiRoundFrag.GetValue(r);

                Vector3 rnd = UnityEngine.Random.insideUnitSphere;
                var pen = BallisticsModel.EvaluateObstacleImpact(
                    new SimVec3(dir.x, dir.y, dir.z),
                    new SimVec3(hit.normal.x, hit.normal.y, hit.normal.z),
                    speed,
                    mass,
                    thickness,
                    mat,
                    frag,
                    UnityEngine.Random.value,
                    new SimVec3(rnd.x, rnd.y, rnd.z));

                if (pen.Penetrated)
                {
                    ex.Penetrations++;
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
                    ex.Penetrations++;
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
                }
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
                if (lenSq < 1f) return;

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
        }

        // Explosion suppression & morale shockwave
        [HarmonyPatch(typeof(ReconstructionDemo), nameof(ReconstructionDemo.Detonate))]
        private static class Patch_ReconstructionDemo_Detonate
        {
            private static void Postfix(Vector3 centre, float power)
            {
                CivilianManager.Instance?.BroadcastDanger(centre, power * 1.4f);
                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                if (mgr == null) return;
                if (!ModConfig.EnableSuppressionOverhaul.Value && !ModConfig.EnableMoraleSystem.Value) return;

                float radius = 26f * Mathf.Clamp(power, 0.6f, 2.5f);
                mgr.SoldierGrid.QueryRadius(centre.x, centre.z, radius, scratchBrains);
                for (int i = 0; i < scratchBrains.Count; i++)
                {
                    CombatBrain b = scratchBrains[i];
                    if (b == null || !b.Alive) continue;
                    Vector3 p = TacticalCombatManager.SafePos(b);
                    float d = Vector3.Distance(centre, p);
                    if (d > radius) continue;

                    SoldierTacticalState st = mgr.GetState(b);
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

                if (ModConfig.EnableSuppressionOverhaul.Value)
                    extra += st.LastSuppression.AccuracyPenaltyDeg * 0.45f;
                if (ModConfig.EnableMoraleSystem.Value && st.LastMorale.AccuracyMult > 1.01f)
                    extra += (st.LastMorale.AccuracyMult - 1f) * 2.2f;
                if (ModConfig.EnableMedicalOverhaul.Value)
                    extra += st.LastMedical.AimPenaltyDeg * 0.5f;
            }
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
                if (!st.LastMorale.ShouldRetreat) return;

                // Direct panicked soldiers toward friendly rear base instead of running randomly into open!
                Vector3 here = TacticalCombatManager.SafePos(__instance);
                Vector3 fallbackGoal = __instance.HasHome ? __instance.HomeBase : here;
                if ((fallbackGoal - here).sqrMagnitude < 36f && BattleDirector.Instance != null)
                {
                    fallbackGoal = BattleDirector.Instance.BasePoint(Mathf.Clamp(__instance.Team, 0, 1));
                }

                if ((fallbackGoal - here).sqrMagnitude > 25f && TacticalReflectionCache.BrainSteer != null)
                {
                    TacticalReflectionCache.BrainSteer(__instance, fallbackGoal, ref orders);
                    orders.Crouch = Mathf.Max(orders.Crouch, 0.35f);
                    orders.Hunch = 1f;
                }
            }
        }

        // =========================================================================
        //  3. MEDICAL & CASEVAC OVERHAUL
        // =========================================================================
        [HarmonyPatch(typeof(ReconstructionDemo), nameof(ReconstructionDemo.ApplyShot),
            new[] { typeof(HitZone), typeof(Vector3), typeof(Vector3), typeof(Vector3), typeof(float), typeof(bool) })]
        private static class Patch_ReconstructionDemo_ApplyShot
        {
            private static void Postfix(HitZone zone, Vector3 point, float energy)
            {
                if (zone == null || zone.Owner == null) return;
                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                if (mgr == null) return;

                ArenaTarget target = zone.Owner.GetComponent<ArenaTarget>();
                if (target == null || target.Brain == null) return;

                // Only count shooting a prisoner as a POW execution if they did NOT betray via fake surrender
                // AND were NOT shot by a friendly commissar executing a deserter!
                SoldierTacticalState stCheck = mgr.GetState(target.Brain);
                bool friendlyDeserterHit = stCheck != null && stCheck.TargetedByFriendlyCommissar
                    && target.LastAttacker != null && target.LastAttacker.Brain != null
                    && target.LastAttacker.Brain.Team == target.Brain.Team;
                if (!friendlyDeserterHit && PrisonerModel.CountsAsPowExecution(target.Brain.Captive != CombatBrain.Captivity.None, stCheck != null ? stCheck.Perfidy : PerfidyState.None))
                {
                    mgr.NotifyPowExecuted(target.Brain, point);
                }

                if (!ModConfig.EnableMedicalOverhaul.Value) return;
                if (PlayerSandboxController.IsProtectedPlayer(target)) return;

                SoldierTacticalState st = mgr.GetState(target.Brain);
                WoundZoneKind kind = MapRegion(zone.Region);
                bool arterial = (target.LastOrgans & Organ.Artery) != 0;
                bool venous = (target.LastOrgans & Organ.Vein) != 0;
                st.Medical.InflictWound(kind, energy, arterial, venous);
                st.Suppression.AddCombatShock(0.45f);
                if (ModConfig.EnableMoraleSystem.Value)
                {
                    st.Morale.OnWounded(Mathf.Clamp(energy * 0.45f, 0.15f, 0.8f));
                }
            }

            private static WoundZoneKind MapRegion(BodyRegion region)
            {
                switch (region)
                {
                    case BodyRegion.Head:
                        return WoundZoneKind.Head;
                    case BodyRegion.Chest:
                        return WoundZoneKind.Chest;
                    case BodyRegion.Pelvis:
                        return WoundZoneKind.Abdomen;
                    case BodyRegion.UpperArm:
                    case BodyRegion.Forearm:
                    case BodyRegion.Hand:
                        return WoundZoneKind.Arm;
                    default:
                        return WoundZoneKind.Leg;
                }
            }
        }

        // Enhanced CASEVAC triage rescue finder when vanilla is overly conservative
        [HarmonyPatch(typeof(CombatBrain), "FindCasualty")]
        private static class Patch_CombatBrain_FindCasualty
        {
            private static void Postfix(CombatBrain __instance, ref CombatBrain __result)
            {
                if (__result != null || !ModConfig.EnableMedicalOverhaul.Value || __instance == null) return;
                if (!__instance.RescueWounded || __instance.PlayerControlled || __instance.Severity > 0.35f) return;
                if (__instance.Suppression > 0.72f) return;

                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                if (mgr == null) return;

                Vector3 here = TacticalCombatManager.SafePos(__instance);
                float radius = Mathf.Max(__instance.RescueRadius, 32f);
                mgr.SoldierGrid.QueryRadius(here.x, here.z, radius, scratchBrains);

                CombatBrain best = null;
                float bestScore = 0f;
                for (int i = 0; i < scratchBrains.Count; i++)
                {
                    CombatBrain c = scratchBrains[i];
                    if (c == null || c == __instance || c.Team != __instance.Team || !c.Alive) continue;
                    if (!c.NeedsRescue && mgr.GetState(c).LastMedical.Status != EvacStatus.NeedsCasevacDrag) continue;
                    CombatBrain existingRescuer = TacticalReflectionCache.BrainRescuerRef != null ? TacticalReflectionCache.BrainRescuerRef(c) : null;
                    if (existingRescuer != null && existingRescuer != __instance && existingRescuer.Alive) continue;

                    float d = Flat(TacticalCombatManager.SafePos(c) - here).magnitude;
                    if (d > radius) continue;

                    // Check if casualty is already in cover
                    if (TacticalReflectionCache.BrainInCoverFrom != null && TacticalReflectionCache.BrainGetDanger != null)
                    {
                        try
                        {
                            Vector3 danger = TacticalReflectionCache.BrainGetDanger(c);
                            bool inCov = TacticalReflectionCache.BrainInCoverFrom(c, danger);
                            if (inCov) continue;
                        }
                        catch (Exception ex)
                        {
                            ModDiagnostics.LogCaught("TacticalPatches.InCoverFrom", ex);
                        }
                    }

                    float triage = Mathf.Max(20f, mgr.GetState(c).LastMedical.TriagePriority);
                    float score = triage - d * 1.1f;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        best = c;
                    }
                }
                if (best != null) __result = best;
            }
        }

        [HarmonyPatch(typeof(CombatBrain), "StartDrag")]
        private static class Patch_CombatBrain_StartDrag
        {
            private static void Postfix()
            {
                TacticalTelemetry.RescueDragCount++;
                TacticalTelemetry.OrdersIssued++;
            }
        }

        [HarmonyPatch(typeof(CombatBrain), nameof(CombatBrain.MedBandage))]
        private static class Patch_CombatBrain_MedBandage
        {
            private static void Postfix(CombatBrain p, bool __result)
            {
                if (!__result || p == null) return;
                SoldierTacticalState st = TacticalCombatManager.Instance?.GetState(p);
                if (st != null)
                {
                    st.Medical.ApplyBandage();
                    st.NeckWound.Stabilize();
                    st.WoundAnim.Stabilize();
                }
                TacticalTelemetry.WoundedTreatedCount++;
                TacticalTelemetry.OrdersCompleted++;
            }
        }

        [HarmonyPatch(typeof(CombatBrain), nameof(CombatBrain.MedTourniquet))]
        private static class Patch_CombatBrain_MedTourniquet
        {
            private static void Postfix(CombatBrain p, bool __result)
            {
                if (!__result || p == null) return;
                SoldierTacticalState st = TacticalCombatManager.Instance?.GetState(p);
                if (st != null)
                {
                    st.Medical.ApplyTourniquet();
                    st.NeckWound.Stabilize();
                    st.WoundAnim.Stabilize();
                }
                TacticalTelemetry.WoundedTreatedCount++;
                TacticalTelemetry.OrdersCompleted++;
            }
        }

        [HarmonyPatch(typeof(CombatBrain), nameof(CombatBrain.MedTransfusion))]
        private static class Patch_CombatBrain_MedTransfusion
        {
            private static void Postfix(CombatBrain p, bool __result)
            {
                if (!__result || p == null) return;
                TacticalCombatManager.Instance?.GetState(p)?.Medical.ApplyMedicTreatment(750f);
                TacticalTelemetry.WoundedTreatedCount++;
                TacticalTelemetry.OrdersCompleted++;
            }
        }

        [HarmonyPatch(typeof(CombatBrain), nameof(CombatBrain.MedSeal))]
        private static class Patch_CombatBrain_MedSeal
        {
            private static void Postfix(CombatBrain p, bool __result)
            {
                if (!__result || p == null) return;
                SoldierTacticalState st = TacticalCombatManager.Instance?.GetState(p);
                if (st != null) { st.Medical.ApplyBandage(); st.WoundAnim.Stabilize(); }
                TacticalTelemetry.WoundedTreatedCount++;
                TacticalTelemetry.OrdersCompleted++;
            }
        }

        [HarmonyPatch(typeof(CombatBrain), nameof(CombatBrain.MedNeedle))]
        private static class Patch_CombatBrain_MedNeedle
        {
            private static void Postfix(CombatBrain p, bool __result)
            {
                if (!__result || p == null) return;
                SoldierTacticalState st = TacticalCombatManager.Instance?.GetState(p);
                if (st != null) { st.Medical.ApplyMedicTreatment(250f); st.WoundAnim.Stabilize(); }
                TacticalTelemetry.WoundedTreatedCount++;
                TacticalTelemetry.OrdersCompleted++;
            }
        }

        [HarmonyPatch(typeof(CombatBrain), nameof(CombatBrain.MedSplint))]
        private static class Patch_CombatBrain_MedSplint
        {
            private static void Postfix(CombatBrain p, bool __result)
            {
                if (!__result || p == null) return;
                SoldierTacticalState st = TacticalCombatManager.Instance?.GetState(p);
                if (st != null) { st.WoundAnim.Stabilize(); }
                TacticalTelemetry.WoundedTreatedCount++;
                TacticalTelemetry.OrdersCompleted++;
            }
        }

        [HarmonyPatch(typeof(CombatBrain), nameof(CombatBrain.MedInject))]
        private static class Patch_CombatBrain_MedInject
        {
            private static void Postfix(CombatBrain p, bool __result)
            {
                if (!__result || p == null) return;
                TacticalTelemetry.WoundedTreatedCount++;
                TacticalTelemetry.OrdersCompleted++;
            }
        }

        // Track completed Self-Aid (bandage / tourniquet / painkiller in cover or on ground) and stabilize active wound clutch!
        [HarmonyPatch(typeof(CombatBrain), "AidStep")]
        private static class Patch_CombatBrain_AidStep
        {
            private static void Prefix(CombatBrain __instance, float dt, out bool __state)
            {
                __state = false;
                if (__instance == null || TacticalReflectionCache.fiBrainAid == null
                    || TacticalReflectionCache.BrainAidTimeRef == null || TacticalReflectionCache.BrainAidDurRef == null) return;
                try
                {
                    int curAid = Convert.ToInt32(TacticalReflectionCache.fiBrainAid.GetValue(__instance));
                    if (curAid == 0) return;
                    float t = TacticalReflectionCache.BrainAidTimeRef(__instance);
                    float dur = TacticalReflectionCache.BrainAidDurRef(__instance);
                    if (t < dur && t + dt >= dur) __state = true;
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught("TacticalPatches.AidStepPrefix", ex);
                }
            }

            private static void Postfix(CombatBrain __instance, bool __state)
            {
                if (!__state || __instance == null) return;
                SoldierTacticalState st = TacticalCombatManager.Instance?.GetState(__instance);
                if (st != null)
                {
                    st.Medical.ApplyBandage();
                    st.NeckWound.Stabilize();
                    st.WoundAnim.Stabilize();
                }
                TacticalTelemetry.WoundedTreatedCount++;
                TacticalTelemetry.OrdersCompleted++;
            }
        }

        // =========================================================================
        //  4. PRISONERS / SURRENDER & GRENADE DISCIPLINE OVERHAUL
        // =========================================================================
        [HarmonyPatch(typeof(CombatBrain), "TryGrenade")]
        private static class Patch_CombatBrain_TryGrenade
        {
            private static bool Prefix(CombatBrain __instance, ref bool __result)
            {
                if (!ModConfig.EnableTacticalCoordination.Value || __instance == null || __instance.PlayerControlled)
                    return true;
                if (__instance.Grenades <= 0 || __instance.Body == null || __instance.Body.Throwing || __instance.Reloading)
                    return true;
                TacticalCombatManager mgrPre = TacticalCombatManager.Instance;
                if (mgrPre != null)
                {
                    SoldierTacticalState stPre = mgrPre.GetState(__instance);
                    if (stPre != null && (stPre.Anatomy.RightArmBroken || stPre.Anatomy.ArmsParalyzed))
                    {
                        __result = false;
                        return false;
                    }
                }
                if (TacticalReflectionCache.BrainNextGrenadeLookRef != null && Time.time < TacticalReflectionCache.BrainNextGrenadeLookRef(__instance))
                {
                    __result = false;
                    return false;
                }

                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                if (mgr == null) return true;

                // Evaluate grenade discipline BEFORE vanilla spawns opening-second grenade volleys!
                Vector3 targetPos = (__instance.Enemy != null && __instance.Enemy.Alive)
                    ? TacticalCombatManager.SafePos(__instance.Enemy)
                    : TacticalCombatManager.SafePos(__instance) + __instance.transform.forward * 16f;

                int cluster = 0;
                mgr.SoldierGrid.QueryRadius(targetPos.x, targetPos.z, 6.5f, scratchBrains);
                for (int i = 0; i < scratchBrains.Count; i++)
                {
                    CombatBrain o = scratchBrains[i];
                    if (o != null && o.Alive && o.Team != __instance.Team && o.Captive == CombatBrain.Captivity.None)
                        cluster++;
                }

                bool targetInCover = __instance.Enemy != null && TacticalCombatManager.GetVanillaCover(__instance.Enemy) != null;
                if (!mgr.CanThrowTacticalGrenade(__instance, targetPos, cluster, targetInCover, out float nextDelay))
                {
                    if (TacticalReflectionCache.BrainNextGrenadeLookRef != null)
                    {
                        TacticalReflectionCache.BrainNextGrenadeLookRef(__instance) = Time.time + Mathf.Max(1.5f, nextDelay);
                    }
                    __result = false;
                    return false;
                }
                return true;
            }
        }

        [HarmonyPatch(typeof(CombatBrain), nameof(CombatBrain.ThrowGrenade))]
        private static class Patch_CombatBrain_ThrowGrenade
        {
            private static void Postfix(CombatBrain __instance, Vector3 aim)
            {
                if (__instance == null) return;
                TacticalCombatManager.Instance?.RecordGrenadeThrown(__instance, aim);
            }
        }

        [HarmonyPatch(typeof(CombatBrain), "ConsiderSurrender")]
        private static class Patch_CombatBrain_ConsiderSurrender
        {
            private static bool Prefix(CombatBrain __instance)
            {
                if (!ModConfig.EnablePrisonerOverhaul.Value || __instance == null) return true;
                // Prisoner liberation / return-to-combat is handled by PrisonerModel.EvaluatePrisonerLiberation in StepTacticalStates
                // (prevents vanilla ConsiderTakingUpArms from overriding Released mercy POWs or ignoring archetypes!)
                if (__instance.Captive != CombatBrain.Captivity.None || __instance.PlayerControlled || !__instance.Alive) return false;

                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                if (mgr == null) return true;
                SoldierTacticalState st = mgr.GetState(__instance);
                if (Time.time < st.NextSurrenderCheck) return false;
                st.NextSurrenderCheck = Time.time + 1.45f;

                // Witnessed POW execution or active commissar deterrence -> NEVER surrenders!
                if (st.Memory.NeverSurrender || st.IsCommissarDeterred) return false;

                // Quick exit for healthy armed soldiers with decent morale
                bool outOfAmmo = __instance.Body != null && __instance.Body.Rifle != null && __instance.Body.Rifle.Empty;
                bool unarmed = __instance.Body == null || !__instance.Body.Armed;
                if (st.Morale.Morale > 30f && !outOfAmmo && !unarmed) return false;

                Vector3 pos = TacticalCombatManager.SafePos(__instance);
                Vector3 headPos = (__instance.Body != null && __instance.Body.Body != null && __instance.Body.Body.Head != null)
                    ? __instance.Body.Body.Head.Body.position
                    : pos + Vector3.up * 1.45f;

                mgr.SoldierGrid.QueryRadius(pos.x, pos.z, 30f, scratchBrains);
                int armedAllies = 0;
                int visibleEnemies = 0;
                float nearestEnemy = 999f;
                bool aimedAt = false;
                bool ruthlessAllyWatching = false;
                bool deterrableByWatch = st.Traits.Archetype == BotArchetype.Disciplined
                    || st.Traits.Archetype == BotArchetype.Stoic
                    || st.Traits.Archetype == BotArchetype.Aggressive;

                for (int i = 0; i < scratchBrains.Count; i++)
                {
                    CombatBrain o = scratchBrains[i];
                    if (o == null || o == __instance || !o.Alive || o.Captive != CombatBrain.Captivity.None) continue;
                    Vector3 oPos = TacticalCombatManager.SafePos(o);
                    float d = Flat(oPos - pos).magnitude;
                    if (o.Team == __instance.Team)
                    {
                        if (d < 24f && o.Body != null && o.Body.Armed && o.Severity < 0.6f)
                        {
                            armedAllies++;
                            if (deterrableByWatch && !ruthlessAllyWatching && ModConfig.EnableFriendlyDeserterResponse.Value
                                && !o.PlayerControlled && d <= 14f && o.Body.Rifle != null && !o.Body.Rifle.Empty)
                            {
                                SoldierTacticalState ost = mgr.GetState(o);
                                if (ost != null && (ost.Traits.Archetype == BotArchetype.Fanatic || ost.Memory.WitnessedPowExecution))
                                {
                                    Vector3 oEye = (o.Body.Body != null && o.Body.Body.Head != null && o.Body.Body.Head.Body != null)
                                        ? o.Body.Body.Head.Body.position : (oPos + Vector3.up * 1.45f);
                                    if (TacticalCombatManager.HasClearThreatLineOfSight(oEye, headPos))
                                        ruthlessAllyWatching = true;
                                }
                            }
                        }
                    }
                    else if (d < 28f)
                    {
                        // CRITICAL FIX: Require REAL Line-of-Sight so bots NEVER surrender to enemies behind concrete walls!
                        bool canSee = false;
                        if (TacticalReflectionCache.BrainCanSee != null)
                        {
                            try { canSee = TacticalReflectionCache.BrainCanSee(__instance, headPos, o); }
                            catch (Exception ex)
                            {
                                ModDiagnostics.LogCaught("TacticalPatches.CanSee", ex);
                                canSee = false;
                            }
                        }
                        if (!canSee) continue;

                        visibleEnemies++;
                        if (d < nearestEnemy) nearestEnemy = d;
                        if (d < 15f && o.Body != null && o.Body.Rifle != null)
                        {
                            Vector3 toMe = pos - oPos;
                            if (toMe.sqrMagnitude > 0.01f && Vector3.Angle(o.Body.Rifle.transform.forward, toMe) < 18f)
                                aimedAt = true;
                        }
                    }
                }

                var decision = PrisonerModel.EvaluateSurrender(new SurrenderInput
                {
                    Morale = st.Morale.Morale,
                    Suppression = Mathf.Max(__instance.Suppression, st.LastSuppression.Level),
                    InjurySeverity = __instance.Severity,
                    OutOfAmmo = outOfAmmo,
                    Unarmed = unarmed,
                    NearbyArmedAllies = armedAllies,
                    NearbyVisibleEnemies = visibleEnemies,
                    NearestEnemyDist = nearestEnemy,
                    DirectDemandShouted = false,
                    AimedAtByEnemy = aimedAt,
                    WitnessedPowExecution = st.Memory.WitnessedPowExecution,
                    DistrustPenalty = st.Memory.ComputeSurrenderDistrust(),
                    MercyTrustBonus = st.Memory.ComputeMercyTrustBonus(),
                    MatchElapsedSec = mgr.MatchElapsedSeconds,
                    CommanderRallyActive = st.IsRallySteeled,
                    CommissarDeterrenceActive = st.IsCommissarDeterred || ruthlessAllyWatching,
                    Archetype = st.Traits.Archetype
                });

                if (decision.ShouldSurrender)
                {
                    __instance.Surrender();
                }
                // Skip vanilla's duplicate surrender roll so surrender is evaluated ONCE with realistic criteria!
                return false;
            }
        }

        [HarmonyPatch(typeof(CombatBrain), nameof(CombatBrain.Surrender))]
        private static class Patch_CombatBrain_Surrender
        {
            private static bool Prefix(CombatBrain __instance)
            {
                if (__instance == null) return true;
                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                if (mgr == null) return true;
                SoldierTacticalState st = mgr.GetState(__instance);
                // Witnessed POW execution or active commissar deterrence -> NEVER surrenders!
                if (st != null && (st.Memory.NeverSurrender || st.IsCommissarDeterred))
                {
                    return false;
                }
                return true;
            }

            private static void Postfix(CombatBrain __instance)
            {
                if (__instance != null && __instance.Captive == CombatBrain.Captivity.Surrendered)
                {
                    TacticalTelemetry.SurrenderEvents++;
                    TacticalCombatManager mgr = TacticalCombatManager.Instance;
                    if (mgr != null)
                    {
                        mgr.EvaluatePerfidyOnSurrender(__instance);
                        mgr.HandleAllyWitnessedSurrender(__instance);
                    }
                    VoiceSoundManager.Instance?.TryPlaySoldierVoice(__instance, VoiceCategory.PleadMercy);
                }
            }
        }

        [HarmonyPatch(typeof(BattleDirector), "DecideSurrender")]
        private static class Patch_BattleDirector_DecideSurrender
        {
            private static void Prefix(BattleDirector __instance)
            {
                if (ModConfig.EnablePrisonerOverhaul.Value && ModConfig.HumanePrisonerEscort.Value && __instance != null)
                {
                    if (__instance.CaptureChance < 0.92f) __instance.CaptureChance = 0.95f;
                }
            }

            private static void Postfix(CombatBrain p)
            {
                if (p == null) return;
                if (p.Captor != null && TacticalCombatManager.Instance != null)
                {
                    SoldierTacticalState st = TacticalCombatManager.Instance.GetState(p);
                    if (st != null)
                    {
                        st.OriginalCaptor = p.Captor;
                        st.CaptorWasAlive = p.Captor.Alive;
                        st.CaptorNeutralizedAt = -100f;
                    }
                }
                if (p.Captive == CombatBrain.Captivity.Escorted)
                {
                    TacticalTelemetry.EscortEvents++;
                    TacticalTelemetry.OrdersIssued++;
                }
            }
        }

        [HarmonyPatch(typeof(CombatBrain), "Captured")]
        private static class Patch_CombatBrain_Captured
        {
            private static void Postfix(CombatBrain __instance, ref CombatOrders orders)
            {
                if (!ModConfig.EnablePrisonerOverhaul.Value || __instance == null) return;
                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                if (mgr == null) return;
                SoldierTacticalState st = mgr.GetState(__instance);
                ArenaTarget body = __instance.Body;

                if (st.PowCommand == PrisonerCommand.FollowEscort && st.PlayerCaptor != null && st.PlayerCaptor.Alive)
                {
                    if (body != null && body.KneelingHeld) body.HoldKneel(false, default(Vector3));
                    Vector3 capPos = TacticalCombatManager.SafePos(st.PlayerCaptor);
                    Vector3 here = TacticalCombatManager.SafePos(__instance);
                    float d = Flat(capPos - here).magnitude;
                    orders.HandsBehindHead = true;
                    orders.HandsUp = false;
                    orders.Prone = false;
                    orders.StayDown = false;
                    orders.Crouch = 0f;
                    orders.Carry = RifleCarry.Loose;
                    if (d > 2.4f && d < 40f && TacticalReflectionCache.BrainSteer != null)
                    {
                        Vector3 followSpot = capPos - Flat(capPos - here).normalized * 2.0f;
                        orders.Speed = body != null ? body.WalkSpeed * 1.18f : 1.5f;
                        TacticalReflectionCache.BrainSteer(__instance, followSpot, ref orders);
                    }
                    else
                    {
                        orders.Move = false;
                        orders.Face = true;
                        orders.FaceTo = capPos;
                    }
                }
                else if (st.PowCommand == PrisonerCommand.KneelDown)
                {
                    Vector3 lookAt = (st.PlayerCaptor != null && st.PlayerCaptor.Alive)
                        ? TacticalCombatManager.SafePos(st.PlayerCaptor)
                        : (TacticalCombatManager.SafePos(__instance) + Vector3.forward * 3f);
                    orders.HandsBehindHead = true;
                    orders.HandsUp = false;
                    orders.Move = false;
                    orders.Prone = false;
                    orders.StayDown = false;
                    orders.Crouch = 1f;
                    orders.Hunch = 0.25f;
                    orders.Face = true;
                    orders.FaceTo = lookAt;
                    if (body != null && body.Phase == ActiveRagdollPhase.Walking && !body.KneelingHeld)
                    {
                        body.HoldKneel(true, lookAt, ArenaTarget.KneelWork.Press, -1);
                    }
                }
                else if (st.PowCommand == PrisonerCommand.LieProne)
                {
                    if (body != null && body.KneelingHeld) body.HoldKneel(false, default(Vector3));
                    orders.HandsBehindHead = true;
                    orders.HandsUp = false;
                    orders.Move = false;
                    orders.Prone = true;
                    orders.StayDown = true;
                    orders.Crouch = 1f;
                    if (body != null && !body.Prone && body.Phase == ActiveRagdollPhase.Walking)
                    {
                        body.GoProne();
                    }
                }
                else if (st.PowCommand == PrisonerCommand.HoldHere)
                {
                    if (body != null && body.KneelingHeld) body.HoldKneel(false, default(Vector3));
                    orders.HandsUp = true;
                    orders.HandsBehindHead = false;
                    orders.Prone = false;
                    orders.StayDown = false;
                    orders.Move = false;
                    orders.Crouch = 0f;
                    if (st.PlayerCaptor != null && st.PlayerCaptor.Alive)
                    {
                        orders.Face = true;
                        orders.FaceTo = TacticalCombatManager.SafePos(st.PlayerCaptor);
                    }
                }
                else if (st.PowCommand == PrisonerCommand.Released)
                {
                    if (body != null && body.KneelingHeld) body.HoldKneel(false, default(Vector3));
                    orders.HandsUp = false;
                    orders.HandsBehindHead = false;
                    orders.Prone = false;
                    orders.StayDown = false;
                    orders.Hunch = 0.65f;
                    Vector3 home = BattleDirector.Instance != null ? BattleDirector.Instance.BasePoint(__instance.Team) : __instance.PrisonPoint;
                    if (Flat(home - TacticalCombatManager.SafePos(__instance)).magnitude > 3f && TacticalReflectionCache.BrainSteer != null)
                    {
                        orders.Speed = body != null ? body.RunSpeed * 0.85f : 2.8f;
                        TacticalReflectionCache.BrainSteer(__instance, home, ref orders);
                    }
                    else
                    {
                        orders.Move = false;
                    }
                }

                // Subtle behavioral tell for observant players: a faking prisoner lowers one hand nervously toward holster/hip!
                if (st.Perfidy == PerfidyState.FakingSurrender && body != null && body.Body != null && body.Body.Pelvis != null)
                {
                    orders.HandsBehindHead = false;
                    orders.HandsUp = true;
                    orders.Hunch = Mathf.Max(orders.Hunch, 0.22f);
                    if (body.Body.Hands != null && body.Body.Hands.Length >= 2 && body.Body.Hands[1] != null && body.Body.Hands[1].Body != null && !body.Body.Hands[1].Body.isKinematic)
                    {
                        Vector3 holsterPos = body.Body.Pelvis.Body.position + body.Body.Pelvis.transform.right * 0.20f + Vector3.up * 0.08f;
                        Vector3 pull = Vector3.ClampMagnitude((holsterPos - body.Body.Hands[1].Body.position) * 18f, 10f);
                        body.Body.Hands[1].Body.AddForce(pull, ForceMode.Acceleration);
                    }
                }

                // Respect fractured arms on prisoners: a broken arm hangs limp and NEVER yanks behind the head!
                if (st.LastPose.LeftArmForceLimp || st.LastPose.RightArmForceLimp)
                {
                    orders.HandsBehindHead = false;
                    orders.HandsUp = st.LastPose.UseLeftArm || st.LastPose.UseRightArm;
                }
            }
        }

        // =========================================================================
        //  5. NAVIGATION, PATHFINDING, SPATIAL-GRID AVOIDANCE / CROWDED / HEARSHOT
        // =========================================================================
        [HarmonyPatch(typeof(CombatBrain), "NextCorner")]
        private static class Patch_CombatBrain_NextCorner
        {
            private static bool Prefix(CombatBrain __instance, Vector3 goal, ref Vector3 __result)
            {
                if (!ModConfig.EnableAntiStuckAndNavFixes.Value || __instance == null) return true;

                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                SoldierTacticalState st = mgr != null ? mgr.GetState(__instance) : null;

                // Apply temporary anti-stuck detour if active
                if (st != null && Time.time < st.DetourUntil)
                {
                    goal = st.ActiveDetourTarget;
                }

                if (TacticalReflectionCache.BrainHasDestRef == null || TacticalReflectionCache.BrainDestRef == null
                    || TacticalReflectionCache.BrainNextPathRef == null || TacticalReflectionCache.BrainLastPathAtRef == null
                    || TacticalReflectionCache.BrainCornerCountRef == null || TacticalReflectionCache.BrainCornerRef == null
                    || TacticalReflectionCache.BrainCornersRef == null || TacticalReflectionCache.BrainPathStepFrameStaticRef == null
                    || TacticalReflectionCache.BrainPathsThisStepStaticRef == null || TacticalReflectionCache.BrainPathRef == null)
                {
                    return true;
                }

                Vector3 here = TacticalCombatManager.SafePos(__instance);
                bool hasDest = TacticalReflectionCache.BrainHasDestRef(__instance);
                Vector3 dest = TacticalReflectionCache.BrainDestRef(__instance);
                float nextPath = TacticalReflectionCache.BrainNextPathRef(__instance);
                float lastPathAt = TacticalReflectionCache.BrainLastPathAtRef(__instance);
                int cornerCount = TacticalReflectionCache.BrainCornerCountRef(__instance);
                int corner = TacticalReflectionCache.BrainCornerRef(__instance);
                Vector3[] corners = TacticalReflectionCache.BrainCornersRef(__instance);

                // Track order completion cleanly for telemetry
                if (st != null)
                {
                    if (!st.HasTrackedOrder || (goal - st.TrackedOrderGoal).sqrMagnitude > 25f)
                    {
                        st.TrackedOrderGoal = goal;
                        st.HasTrackedOrder = true;
                        TacticalTelemetry.OrdersIssued++;
                    }
                    else if (Flat(goal - here).magnitude < 2.4f)
                    {
                        st.HasTrackedOrder = false;
                        TacticalTelemetry.OrdersCompleted++;
                    }
                }

                float goalDeltaSq = hasDest ? (goal - dest).sqrMagnitude : float.MaxValue;
                float flatDist = Flat(goal - here).magnitude;
                float refreshMax = flatDist < 15f ? 1.1f : (flatDist < 50f ? 2.2f : 4.0f);
                float refreshMin = flatDist < 15f ? 0.35f : (flatDist < 50f ? 1.1f : 2.6f);
                bool needReplan = !hasDest || goalDeltaSq > 25f || Time.time >= nextPath
                    || (goalDeltaSq > 0.25f && Time.time >= lastPathAt + refreshMin);

                ref int pFrame = ref TacticalReflectionCache.BrainPathStepFrameStaticRef();
                ref int pCount = ref TacticalReflectionCache.BrainPathsThisStepStaticRef();
                if (Time.frameCount != pFrame)
                {
                    pFrame = Time.frameCount;
                    pCount = 0;
                }

                // Dynamic pathfinding budget scaled by soldier count (fixes vanilla 2/frame bottleneck!)
                int maxPerFrame = OptimizationManager.Instance != null
                    ? OptimizationManager.Instance.CurrentBudget.MaxPathsPerFrame
                    : Mathf.Clamp(CombatBrain.All.Count / 10 + 4, 4, 16);

                if (needReplan && hasDest && cornerCount > 0 && pCount >= maxPerFrame)
                {
                    needReplan = false;
                }

                if (needReplan)
                {
                    long pathStartTicks = Stopwatch.GetTimestamp();
                    TacticalReflectionCache.BrainLastPathAtRef(__instance) = Time.time;
                    TacticalReflectionCache.BrainHasDestRef(__instance) = true;
                    TacticalReflectionCache.BrainDestRef(__instance) = goal;
                    TacticalReflectionCache.BrainNextPathRef(__instance) = Time.time + refreshMax * UnityEngine.Random.Range(0.85f, 1.15f);
                    cornerCount = 0;
                    corner = 0;

                    // Expanded NavMesh sampling (5.0m / 5.5m vs vanilla 1.5m / 2.0m!) fixes trenches, slopes & rubble!
                    bool gotStart = NavMesh.SamplePosition(here, out NavMeshHit hitStart, 5.0f, -1);
                    bool gotGoal = NavMesh.SamplePosition(goal, out NavMeshHit hitGoal, 5.5f, -1);
                    if (gotStart && gotGoal)
                    {
                        if (flatDist < 22f && !NavMesh.Raycast(hitStart.position, hitGoal.position, out NavMeshHit _, -1))
                        {
                            corners[0] = hitStart.position;
                            corners[1] = hitGoal.position;
                            cornerCount = 2;
                            corner = 1;
                        }
                        else
                        {
                            pCount++;
                            ref NavMeshPath navPath = ref TacticalReflectionCache.BrainPathRef(__instance);
                            if (navPath == null)
                            {
                                navPath = new NavMeshPath();
                            }
                            if (NavMesh.CalculatePath(hitStart.position, hitGoal.position, -1, navPath)
                                && navPath.status != NavMeshPathStatus.PathInvalid)
                            {
                                cornerCount = navPath.GetCornersNonAlloc(corners);
                                corner = cornerCount > 1 ? 1 : 0;
                            }
                        }
                    }

                    TacticalTelemetry.RecordPath((Stopwatch.GetTimestamp() - pathStartTicks) * MsPerStopwatchTick);
                    TacticalReflectionCache.BrainCornerCountRef(__instance) = cornerCount;
                    TacticalReflectionCache.BrainCornerRef(__instance) = corner;
                }

                if (cornerCount == 0)
                {
                    __result = goal;
                    return false;
                }

                // Wider 0.78m arrival radius (vs vanilla 0.45m) eliminates active-ragdoll corner orbiting!
                while (corner < cornerCount - 1 && Flat(corners[corner] - here).magnitude < 0.78f)
                {
                    corner++;
                }
                TacticalReflectionCache.BrainCornerRef(__instance) = corner;
                __result = corners[corner];
                return false;
            }
        }

        // O(1) SpatialGrid Avoidance (replaces O(N^2) loop over CombatBrain.All!) + Medical/Suppression speed scaling
        [HarmonyPatch(typeof(CombatBrain), "Avoid")]
        private static class Patch_CombatBrain_Avoid
        {
            private static bool Prefix(CombatBrain __instance, ref CombatOrders orders)
            {
                if (!ModConfig.EnableAntiStuckAndNavFixes.Value || __instance == null) return true;
                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                if (mgr == null) return true;

                ArenaTarget target = TacticalReflectionCache.BrainTargetRef != null ? TacticalReflectionCache.BrainTargetRef(__instance) : null;
                if (target == null || target.Body == null || target.Body.Pelvis == null || target.Body.Pelvis.Body == null)
                    return true;
                if (TacticalReflectionCache.BrainNextVaultRef == null || TacticalReflectionCache.BrainNextAvoidRef == null
                    || TacticalReflectionCache.BrainAvoidPushRef == null || TacticalReflectionCache.BrainGiveWayRef == null)
                    return true;

                SoldierTacticalState st = mgr.GetState(__instance);
                // Apply medical & skeletal bone-fracture mobility penalty + sprint prohibition on shattered knee/lung!
                if (ModConfig.EnableMedicalOverhaul.Value && st.LastMedical.MobilityMultiplier > 0.01f && st.LastMedical.MobilityMultiplier < 0.99f)
                {
                    orders.Speed *= st.LastMedical.MobilityMultiplier;
                }
                if (ModConfig.EnableDeepAnatomy.Value && st.LastAnatomy.MoveSpeedMult > 0f && st.LastAnatomy.MoveSpeedMult < 0.99f)
                {
                    orders.Speed *= Mathf.Max(0.22f, st.LastAnatomy.MoveSpeedMult);
                    if (!st.LastAnatomy.CanSprint)
                    {
                        orders.Speed = Mathf.Min(orders.Speed, target.WalkSpeed * 0.92f);
                    }
                }
                if (ModConfig.EnableSuppressionOverhaul.Value && st.LastSuppression.SpeedMultiplier < 0.99f)
                {
                    orders.Speed *= st.LastSuppression.SpeedMultiplier;
                }

                Vector3 here = TacticalCombatManager.SafePos(__instance);
                Vector3 toGoal = Flat(orders.MoveTo - here);
                float dist = toGoal.magnitude;
                if (dist < 0.05f) return false;
                Vector3 dir = toGoal / dist;

                // Proactive vault/climb check over curbs, rubble & trench lips
                ref float nextVault = ref TacticalReflectionCache.BrainNextVaultRef(__instance);
                if (Time.time >= nextVault && orders.Speed > 0.45f && dist > 1.4f
                    && target.Phase == ActiveRagdollPhase.Walking && target.Moving == ArenaTarget.MoveKind.None)
                {
                    nextVault = Time.time + 0.32f;
                    ArenaTarget.MoveKind mk = target.Probe(dir, out Vector3 near, out Vector3 top, out Vector3 _, out Collider _);
                    bool ahead = Flat(near - here).magnitude < dist - 0.5f;
                    if (ahead && (mk == ArenaTarget.MoveKind.Vault || (mk == ArenaTarget.MoveKind.Climb && (st.StuckTimer > 0.9f || orders.MoveTo.y > top.y - 0.45f)))
                        && target.TryMove(dir, jumpIfNothing: false))
                    {
                        return false;
                    }
                }

                ref float nextAvoid = ref TacticalReflectionCache.BrainNextAvoidRef(__instance);
                ref Vector3 avoidPush = ref TacticalReflectionCache.BrainAvoidPushRef(__instance);
                ref float giveWay = ref TacticalReflectionCache.BrainGiveWayRef(__instance);

                if (Time.time >= nextAvoid)
                {
                    nextAvoid = Time.time + 0.12f;
                    giveWay = 1f;
                    Vector3 steer = Vector3.zero;
                    Vector3 myVel = Flat(target.Body.Pelvis.Body.velocity);
                    if (myVel.sqrMagnitude < 0.04f) myVel = dir * orders.Speed * 0.5f;

                    CombatBrain cas = TacticalReflectionCache.BrainCasualtyRef != null ? TacticalReflectionCache.BrainCasualtyRef(__instance) : null;
                    CombatBrain drag = TacticalReflectionCache.BrainDraggingRef != null ? TacticalReflectionCache.BrainDraggingRef(__instance) : null;

                    // O(1) spatial query within 5.5m instead of scanning all 200 soldiers!
                    mgr.SoldierGrid.QueryRadius(here.x, here.z, 5.5f, scratchBrains);
                    for (int i = 0; i < scratchBrains.Count; i++)
                    {
                        CombatBrain other = scratchBrains[i];
                        if (other == null || other == __instance || other == cas || other == drag) continue;
                        if (other.Body == null || other.Body.Body == null) continue;

                        Vector3 diff = Flat(here - TacticalCombatManager.SafePos(other));
                        float d = diff.magnitude;
                        if (d < 0.01f) continue;

                        bool lowBody = !other.Alive || other.Body.PelvisHeight < 0.6f;
                        if (!lowBody && d < 4.5f)
                        {
                            Vector3 relV = myVel - Flat(other.Body.Body.Pelvis.Body.velocity);
                            float relSq = relV.sqrMagnitude;
                            if (relSq > 0.04f)
                            {
                                float tc = Mathf.Clamp(Vector3.Dot(-diff, relV) / relSq, 0f, 1.4f);
                                Vector3 cpa = diff + relV * tc;
                                float cpaM = cpa.magnitude;
                                if (tc > 0f && cpaM < 0.9f)
                                {
                                    Vector3 away = cpaM > 0.05f ? (cpa / cpaM) : Vector3.Cross(Vector3.up, dir);
                                    steer += away * (1f - cpaM / 0.9f) * (1.5f - tc) * 1.1f;
                                }
                            }
                        }

                        if (!lowBody && d < 1.8f && Vector3.Dot(-diff / d, dir) > 0.75f)
                        {
                            giveWay = Mathf.Min(giveWay, Mathf.Clamp01((d - 0.7f) / 1.1f));
                        }

                        float space = __instance.PersonalSpace * (lowBody ? 1.35f : 1f);
                        if (d <= space && Vector3.Dot(-diff / d, dir) >= -0.3f)
                        {
                            float w = (space - d) / space * (lowBody ? 1.5f : 1f);
                            Vector3 away = diff / d;
                            Vector3 side = Vector3.Cross(Vector3.up, dir);
                            if (Vector3.Dot(side, away) < 0f) side = -side;
                            steer += (away * 0.45f + side * 0.9f) * w;
                        }
                    }

                    // Obstacle feelers (skip for ultra-far LOD soldiers to save PhysX raycasts!)
                    if (st.Lod.Tier < PhysicsLodTier.UltraFarMinimal && target.Body.Feet != null && target.Body.Feet.Length > 0 && target.Body.Feet[0] != null)
                    {
                        Vector3 rayOrig = here;
                        rayOrig.y = target.Body.Feet[0].Body.position.y + 0.32f;
                        float look = __instance.LookAhead;
                        for (int k = -1; k <= 1; k++)
                        {
                            Vector3 fDir = k == 0 ? dir : (Quaternion.Euler(0f, k * 35f, 0f) * dir);
                            if (Physics.SphereCastNonAlloc(rayOrig, 0.2f, fDir, scratchFeel, look, -261, QueryTriggerInteraction.Ignore) > 0)
                            {
                                RaycastHit h = scratchFeel[0];
                                if (h.normal.y <= 0.6f && h.distance > 0f)
                                {
                                    float w = (look - h.distance) / look * (k == 0 ? 1.3f : 0.8f);
                                    Vector3 normF = Flat(h.normal).normalized;
                                    Vector3 tang = Vector3.Cross(Vector3.up, normF);
                                    // Anti-oscillation hysteresis: lock tangent side when perpendicular to cover/walls!
                                    int tangSgn = st.SquadIntel.StabilizeAvoidTangentSign(Vector3.Dot(tang, dir), Time.time, st.InstanceId);
                                    tang *= tangSgn;
                                    steer += (normF * 0.7f + tang * 0.85f) * w;
                                }
                            }
                        }
                    }

                    avoidPush = Vector3.Lerp(avoidPush, Vector3.ClampMagnitude(steer, 1.15f), 0.30f);
                }

                if (giveWay < 1f)
                {
                    orders.Speed *= Mathf.Lerp(0.35f, 1f, giveWay);
                }
                // Deadband prevents micro side-to-side puppet waddling when already close to cover/goal!
                if (avoidPush.sqrMagnitude >= 0.014f && dist > 0.85f)
                {
                    Vector3 newDir = Vector3.RotateTowards(dir, (dir + avoidPush).normalized, 0.65f, 0f);
                    orders.MoveTo = here + newDir * Mathf.Clamp(dist, 0.75f, 2.0f);
                }
                if (orders.Face && !__instance.EnemyVisible)
                {
                    SimVec3 filt = st.SquadIntel.FilterFacingDirection(TacticalCombatManager.ToSim(orders.FaceTo - here), 0.05f);
                    if (filt.SqrMagnitude > 0.1f)
                    {
                        orders.FaceTo = here + TacticalCombatManager.ToUnity(filt) * 8f;
                    }
                }
                return false;
            }
        }

        // O(1) SpatialGrid Cover Crowding check (eliminates O(C * N^2) CPU stall!)
        [HarmonyPatch(typeof(CombatBrain), "Crowded")]
        private static class Patch_CombatBrain_Crowded
        {
            private static bool Prefix(CombatBrain __instance, CoverPoint c, ref bool __result)
            {
                if (!ModConfig.EnableAntiStuckAndNavFixes.Value || c == null) return true;
                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                if (mgr == null || mgr.SoldierGrid.Count == 0) return true;

                Vector3 cp = c.Position;
                __result = mgr.SoldierGrid.AnyWithin(cp.x, cp.z, 1.45f, __instance, crowdedFilter);
                return false;
            }
        }

        // SpatialGrid HearShot (prevents 200-soldier O(N) loop per bullet fired!)
        [HarmonyPatch(typeof(CombatBrain), nameof(CombatBrain.HearShot))]
        private static class Patch_CombatBrain_HearShot
        {
            private static float lastFullHearAt = -10f;

            private static bool Prefix(Vector3 at, ArenaTarget shooter)
            {
                CivilianManager.Instance?.BroadcastDanger(at, 1.0f);
                if (!ModConfig.EnableAntiStuckAndNavFixes.Value) return true;
                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                if (mgr == null || mgr.SoldierGrid.Count == 0) return true;

                // In large battles, rate-limit shot-hearing broadcasts slightly while keeping close reaction instant
                bool suppressed = shooter != null && shooter.Rifle != null && shooter.Rifle.Def != null && shooter.Rifle.Def.Suppressed;
                float radius = suppressed ? 45f : (Time.time - lastFullHearAt < 0.08f ? 42f : 140f);
                if (radius > 100f) lastFullHearAt = Time.time;

                CombatBrain shooterBrain = shooter != null ? shooter.Brain : null;
                mgr.SoldierGrid.QueryRadius(at.x, at.z, radius, scratchBrains);
                for (int i = 0; i < scratchBrains.Count; i++)
                {
                    CombatBrain item = scratchBrains[i];
                    if (item == null || !item.Alive) continue;
                    if (shooterBrain != null && (shooterBrain == item || shooterBrain.Team == item.Team)) continue;

                    float d = Vector3.Distance(at, TacticalCombatManager.SafePos(item));
                    if (d > item.HearingRange * (suppressed ? 0.2f : 1f)) continue;

                    Vector3 heard = at + UnityEngine.Random.insideUnitSphere * (d * 0.08f);
                    heard.y = at.y;
                    if (TacticalReflectionCache.BrainHeardAtRef != null) TacticalReflectionCache.BrainHeardAtRef(item) = heard;
                    if (TacticalReflectionCache.BrainHeardTimeRef != null) TacticalReflectionCache.BrainHeardTimeRef(item) = Time.time;

                    if (shooterBrain != null && d < 35f && TacticalReflectionCache.BrainEnemyRef != null)
                    {
                        CombatBrain curEnemy = TacticalReflectionCache.BrainEnemyRef(item);
                        float seenAt = TacticalReflectionCache.BrainEnemySeenAtRef != null ? TacticalReflectionCache.BrainEnemySeenAtRef(item) : -100f;
                        if (curEnemy == null || !curEnemy.Alive || (shooterBrain != curEnemy && d < 25f && Time.time - seenAt > 2.4f))
                        {
                            TacticalReflectionCache.BrainEnemyRef(item) = shooterBrain;
                            if (TacticalReflectionCache.BrainEnemySeenAtRef != null) TacticalReflectionCache.BrainEnemySeenAtRef(item) = Time.time - 3f;
                            if (TacticalReflectionCache.BrainEnemyLastSeenRef != null) TacticalReflectionCache.BrainEnemyLastSeenRef(item) = heard;
                            if (TacticalReflectionCache.BrainEnemyAcqAtRef != null) TacticalReflectionCache.BrainEnemyAcqAtRef(item) = Time.time;
                        }
                    }
                }
                return false;
            }
        }

        // Far-LOD Simplified Vision (1 raycast instead of 3 bone raycasts for distant bots!)
        [HarmonyPatch(typeof(CombatBrain), "CanSee")]
        private static class Patch_CombatBrain_CanSee
        {
            private static bool Prefix(CombatBrain __instance, Vector3 eye, CombatBrain other, ref bool __result)
            {
                if (!ModConfig.EnablePhysicsAiLod.Value || __instance == null || other == null) return true;
                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                if (mgr == null || TacticalReflectionCache.BrainClear == null) return true;

                SoldierTacticalState st = mgr.GetState(__instance);
                if (!st.Lod.SimplifiedVision) return true;

                if (other.Body == null || other.Body.Body == null || other.Body.Body.Chest == null)
                {
                    __result = false;
                    return false;
                }
                bool clear = TacticalReflectionCache.BrainClear(__instance, eye, other.Body.Body.Chest.Body.position, other.Body.Body);
                if (clear && TacticalReflectionCache.BrainSeenPartRef != null) TacticalReflectionCache.BrainSeenPartRef(__instance) = 1;
                __result = clear;
                return false;
            }
        }

        // Wire personality-driven SituationalDecision (Intent, SpeedMult, AggressionBoost) directly into CombatBrain.Fight!
        [HarmonyPatch(typeof(CombatBrain), "Fight")]
        private static class Patch_CombatBrain_Fight
        {
            private static void Postfix(CombatBrain __instance, ref CombatOrders orders)
            {
                if (!ModConfig.EnableMoraleSystem.Value && !ModConfig.EnableTacticalCoordination.Value) return;
                if (__instance == null || __instance.PlayerControlled || !__instance.Alive || __instance.Captive != CombatBrain.Captivity.None) return;
                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                if (mgr == null) return;
                SoldierTacticalState st = mgr.GetState(__instance);
                if (st == null || st.LastMorale.State == MoraleState.Panicked) return;
                if (Time.time < st.HitReactionUntil || Time.time < st.DetourUntil) return;

                ArenaTarget body = __instance.Body;
                if (body == null) return;

                var dec = st.LastDecision;
                float speedMult = dec.SpeedMult > 0.05f ? Mathf.Clamp(dec.SpeedMult, 0.78f, 1.25f) : 1.0f;
                Vector3 here = TacticalCombatManager.SafePos(__instance);
                Vector3 threatPos = (__instance.Enemy != null && __instance.Enemy.Alive)
                    ? TacticalCombatManager.SafePos(__instance.Enemy)
                    : (TacticalReflectionCache.BrainEnemyLastSeenRef != null ? TacticalReflectionCache.BrainEnemyLastSeenRef(__instance) : orders.FaceTo);
                float enemyDist = Flat(threatPos - here).magnitude;

                CoverPoint cp = TacticalCombatManager.GetVanillaCover(__instance);
                bool atCover = __instance.AtCover || (cp != null && Flat(cp.Position - here).sqrMagnitude < 2.2f * 2.2f);
                bool pinnedProne = st.LastSuppression.Posture == SuppressionPosture.PinnedProne;

                switch (dec.Intent)
                {
                    case TacticalIntent.AggressivePush:
                    case TacticalIntent.FightToTheDeath:
                    {
                        bool enemyWeak = __instance.Enemy != null && (__instance.Enemy.Suppression > 0.50f || __instance.Enemy.Reloading || __instance.Enemy.Severity > 0.40f);
                        if (orders.Move)
                        {
                            orders.Speed = Mathf.Min(body.RunSpeed * 1.24f, orders.Speed * speedMult);
                        }
                        if (!pinnedProne && (enemyWeak || dec.Intent == TacticalIntent.FightToTheDeath || dec.AggressionBoost >= 0.25f))
                        {
                            // Lower crouch hesitation when aggressively pushing suppressed/reloading foes!
                            orders.Crouch = Mathf.Min(orders.Crouch, 0.22f);
                            orders.Prone = false;
                            if (!orders.Move && body.Armed && !__instance.Reloading && st.LastSuppression.Level < 0.55f
                                && enemyDist > 5.5f && enemyDist < 22f && TacticalReflectionCache.BrainSteer != null)
                            {
                                orders.Speed = body.RunSpeed * Mathf.Clamp(speedMult, 1.05f, 1.22f);
                                orders.Strafe = true;
                                orders.Face = true;
                                orders.FaceTo = threatPos;
                                orders.Carry = RifleCarry.Aim;
                                TacticalReflectionCache.BrainSteer(__instance, threatPos, ref orders);
                            }
                        }
                        break;
                    }

                    case TacticalIntent.AmbushCorner:
                    {
                        // Cautious / Deceiver holds cover tightly & faces threat corner instead of blindly leaving cover!
                        if (atCover && enemyDist > 3.5f && (cp == null || cp.Protects(threatPos) || !__instance.EnemyVisible))
                        {
                            orders.Move = false;
                            orders.Crouch = Mathf.Max(orders.Crouch, 0.58f);
                            orders.Hunch = Mathf.Max(orders.Hunch, 0.32f);
                            orders.Face = true;
                            orders.FaceTo = threatPos;
                            if (body.Armed) orders.Carry = RifleCarry.Aim;
                        }
                        else if (orders.Move)
                        {
                            orders.Speed *= speedMult;
                        }
                        break;
                    }

                    case TacticalIntent.TacticalWithdraw:
                    {
                        // Controlled fighting withdrawal toward rear cover/allies while keeping weapon facing threat!
                        if (st.HasWithdrawGoal && Time.time < st.WithdrawGoalUntil && TacticalReflectionCache.BrainSteer != null)
                        {
                            if (Flat(st.WithdrawGoal - here).magnitude > 2.0f)
                            {
                                orders.Speed = body.RunSpeed * Mathf.Clamp(speedMult, 0.95f, 1.15f);
                                TacticalReflectionCache.BrainSteer(__instance, st.WithdrawGoal, ref orders);
                                orders.Strafe = true;
                                orders.Face = true;
                                orders.FaceTo = threatPos;
                                orders.Carry = body.Armed ? RifleCarry.Aim : RifleCarry.LowReady;
                                orders.Crouch = Mathf.Max(orders.Crouch, 0.30f);
                                orders.Hunch = Mathf.Max(orders.Hunch, 0.45f);
                                orders.Panic = false;
                            }
                            else
                            {
                                st.HasWithdrawGoal = false;
                            }
                        }
                        break;
                    }

                    case TacticalIntent.SuppressForSquad:
                    {
                        // Steady crouch in cover laying down overwatch while flankers maneuver
                        if (atCover && !pinnedProne)
                        {
                            orders.Move = false;
                            orders.Crouch = Mathf.Max(orders.Crouch, 0.62f);
                            orders.Hunch = Mathf.Max(orders.Hunch, 0.25f);
                            orders.Face = true;
                            orders.FaceTo = threatPos;
                            if (body.Armed) orders.Carry = RifleCarry.Aim;
                        }
                        break;
                    }

                    default:
                    {
                        if (orders.Move && Mathf.Abs(speedMult - 1.0f) > 0.02f)
                        {
                            orders.Speed = Mathf.Min(body.RunSpeed * 1.18f, orders.Speed * speedMult);
                        }
                        break;
                    }
                }
            }
        }

        // Inject coordinated CQB/outdoor flanking waypoint + personality intents during Advance
        [HarmonyPatch(typeof(CombatBrain), "Advance")]
        private static class Patch_CombatBrain_Advance
        {
            private static void Postfix(CombatBrain __instance, ref CombatOrders orders)
            {
                if (!ModConfig.EnableTacticalCoordination.Value || __instance == null || __instance.PlayerControlled) return;
                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                if (mgr == null) return;
                SoldierTacticalState st = mgr.GetState(__instance);
                if (st == null || st.LastMorale.State == MoraleState.Panicked) return;
                if (Time.time < st.HitReactionUntil || Time.time < st.DetourUntil) return;

                ArenaTarget body = __instance.Body;
                Vector3 here = TacticalCombatManager.SafePos(__instance);
                var dec = st.LastDecision;
                float speedMult = dec.SpeedMult > 0.05f ? Mathf.Clamp(dec.SpeedMult, 0.80f, 1.24f) : 1.0f;

                // 1. Controlled fighting withdrawal takes precedence over advancing forward
                if (dec.Intent == TacticalIntent.TacticalWithdraw && st.HasWithdrawGoal && Time.time < st.WithdrawGoalUntil
                    && TacticalReflectionCache.BrainSteer != null)
                {
                    if (Flat(st.WithdrawGoal - here).magnitude > 2.0f)
                    {
                        Vector3 threatPos = (__instance.Enemy != null && __instance.Enemy.Alive)
                            ? TacticalCombatManager.SafePos(__instance.Enemy)
                            : (TacticalReflectionCache.BrainEnemyLastSeenRef != null ? TacticalReflectionCache.BrainEnemyLastSeenRef(__instance) : orders.FaceTo);
                        if (body != null) orders.Speed = body.RunSpeed * Mathf.Clamp(speedMult, 0.95f, 1.15f);
                        TacticalReflectionCache.BrainSteer(__instance, st.WithdrawGoal, ref orders);
                        orders.Strafe = true;
                        orders.Face = true;
                        orders.FaceTo = threatPos;
                        orders.Carry = (body != null && body.Armed) ? RifleCarry.Aim : RifleCarry.LowReady;
                        orders.Crouch = Mathf.Max(orders.Crouch, 0.30f);
                        orders.Panic = false;
                        return;
                    }
                    st.HasWithdrawGoal = false;
                }

                // 2. Cautious / Deceiver AmbushCorner holds CQB cover tightly when enemy is close & known (unless storming objective)
                CoverPoint cp = TacticalCombatManager.GetVanillaCover(__instance);
                bool atCover = __instance.AtCover || (cp != null && Flat(cp.Position - here).sqrMagnitude < 2.2f * 2.2f);
                bool enemyKnown = __instance.EnemyVisible
                    || (__instance.Enemy != null && __instance.Enemy.Alive)
                    || (TacticalReflectionCache.BrainEnemySeenAtRef != null && Time.time - TacticalReflectionCache.BrainEnemySeenAtRef(__instance) < 8f);
                if (dec.Intent == TacticalIntent.AmbushCorner && atCover && enemyKnown && !__instance.Storming)
                {
                    Vector3 threatPos = (__instance.Enemy != null && __instance.Enemy.Alive)
                        ? TacticalCombatManager.SafePos(__instance.Enemy)
                        : (TacticalReflectionCache.BrainEnemyLastSeenRef != null ? TacticalReflectionCache.BrainEnemyLastSeenRef(__instance) : orders.FaceTo);
                    float dThreat = Flat(threatPos - here).magnitude;
                    if (dThreat > 3.5f && dThreat < 22f)
                    {
                        orders.Move = false;
                        orders.Crouch = Mathf.Max(orders.Crouch, 0.58f);
                        orders.Hunch = Mathf.Max(orders.Hunch, 0.32f);
                        orders.Face = true;
                        orders.FaceTo = threatPos;
                        if (body != null && body.Armed) orders.Carry = RifleCarry.Aim;
                        return;
                    }
                }

                // 3. SuppressForSquad steadies crouch in cover while flankers move
                if (dec.Intent == TacticalIntent.SuppressForSquad && atCover
                    && (st.Role == FireteamRole.BaseOfFire || (__instance.Enemy != null && __instance.Enemy.Alive))
                    && !__instance.Storming)
                {
                    orders.Crouch = Mathf.Max(orders.Crouch, 0.62f);
                    if (orders.Move) orders.Speed *= 0.85f;
                }

                // 4. Coordinated FlankLeft / FlankRight waypoints (works both outdoors & inside CQB rooms >= 9m!)
                if (st.HasFlankWaypoint && (st.Role == FireteamRole.FlankLeft || st.Role == FireteamRole.FlankRight)
                    && __instance.Suppression < 0.65f
                    && !(__instance.EnemyVisible && __instance.Enemy != null && Flat(TacticalCombatManager.SafePos(__instance.Enemy) - here).magnitude < 9.5f)
                    && TacticalReflectionCache.BrainSteer != null)
                {
                    float wpDist = Flat(st.FlankWaypoint - here).magnitude;
                    float arriveDist = wpDist < 16f ? 2.8f : 5.0f;
                    if (wpDist > arriveDist)
                    {
                        TacticalReflectionCache.BrainSteer(__instance, st.FlankWaypoint, ref orders);
                    }
                    else
                    {
                        st.HasFlankWaypoint = false;
                        TacticalTelemetry.OrdersCompleted++;
                    }
                }

                // 5. Apply archetype speed & aggression boost during advance
                if (orders.Move && body != null)
                {
                    orders.Speed = Mathf.Min(body.RunSpeed * 1.22f, orders.Speed * speedMult);
                    if ((dec.Intent == TacticalIntent.AggressivePush || dec.Intent == TacticalIntent.FightToTheDeath)
                        && st.LastSuppression.Posture != SuppressionPosture.PinnedProne)
                    {
                        orders.Crouch = Mathf.Min(orders.Crouch, 0.22f);
                    }
                }
            }
        }

        // =========================================================================
        //  6. CAPTURE MODE FIXES (Push Inside Radius + Break Stalemates + Morale Boost)
        // =========================================================================
        [HarmonyPatch(typeof(CaptureMode), "Send")]
        private static class Patch_CaptureMode_Send
        {
            private static void Postfix(CombatBrain b, CapturePoint p, bool defend)
            {
                if (!ModConfig.EnableTacticalCoordination.Value || b == null || p == null) return;
                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                if (mgr == null) return;

                SoldierTacticalState st = mgr.GetState(b);
                Vector3 pt = p.transform.position;

                // Push attackers strictly INSIDE capture zone using golden-angle interior slots (fixes stalling outside ring!)
                if (!defend && p.Owner != b.Team)
                {
                    Vector3 here = TacticalCombatManager.SafePos(b);
                    float d = Flat(pt - here).magnitude;
                    if (d < p.Radius * 2.4f && d > p.Radius * 0.5f)
                    {
                        SimVec3 slot = TacticalCoordinatorModel.ComputeCaptureInteriorSlot(
                            new SimVec3(pt.x, pt.y, pt.z), p.Radius, st.SquadSlot);
                        Vector3 dest = new Vector3(slot.X, pt.y, slot.Z);
                        if (NavMesh.SamplePosition(dest, out NavMeshHit hit, 3.5f, -1))
                        {
                            b.Objective = hit.position;
                            b.HasObjective = true;
                            b.Storming = true;
                        }
                    }
                }
            }
        }

        [HarmonyPatch(typeof(CaptureMode), "Think")]
        private static class Patch_CaptureMode_Think
        {
            private static void Prefix(CaptureMode __instance, int team)
            {
                if (!ModConfig.EnableTacticalCoordination.Value || __instance == null || TacticalReflectionCache.CaptureStuckRef == null) return;
                // Accelerate stalemate breaker: vanilla waits 120s before penalizing a stuck point; boost stuck counter 2.5x!
                var stuckArr = TacticalReflectionCache.CaptureStuckRef(__instance);
                if (stuckArr == null || team < 0 || team >= stuckArr.Length) return;
                var dict = stuckArr[team];
                if (dict == null) return;

                scratchCaptureKeys.Clear();
                foreach (CapturePoint key in dict.Keys)
                {
                    scratchCaptureKeys.Add(key);
                }
                for (int i = 0; i < scratchCaptureKeys.Count; i++)
                {
                    CapturePoint cp = scratchCaptureKeys[i];
                    if (cp != null && cp.Owner != team && dict[cp] > 28f && dict[cp] < 135f)
                    {
                        dict[cp] += 8f;
                    }
                }
            }
        }

        [HarmonyPatch(typeof(CapturePoint), nameof(CapturePoint.Push))]
        private static class Patch_CapturePoint_Push
        {
            private static void Postfix(CapturePoint __instance, int __result)
            {
                if (__result == 2 && __instance != null && __instance.Owner >= 0)
                {
                    TacticalTelemetry.CaptureFlips++;
                    TacticalTelemetry.OrdersCompleted++;
                    TacticalCombatManager.Instance?.NotifyTeamObjectiveCaptured(__instance.Owner);
                }
            }
        }

        // =========================================================================
        //  6. REALISTIC LETHALITY (FIX SVD 4-5 BODY HITS) + SMART ANTI-OPEN-FIELD BANDAGE
        //     + UNIFIED WOUND ANIMATIONS + GOD MODE SHIELDS
        // =========================================================================
        [HarmonyPatch(typeof(ArenaTarget), nameof(ArenaTarget.Stops))]
        private static class Patch_ArenaTarget_Stops
        {
            private static bool Prefix(ArenaTarget __instance, HitZone zone, Vector3 point, Vector3 direction, float energy, ref ArenaTarget.Protection __result)
            {
                if (!ModConfig.EnableRealisticLethality.Value || __instance == null || __instance.Body == null || zone == null)
                    return true;
                if (PlayerSandboxController.IsProtectedPlayer(__instance))
                    return true;

                // Refresh vanilla armour flags once
                TacticalReflectionCache.TargetLookArmour?.Invoke(__instance);
                bool hasPlate = TacticalReflectionCache.TargetPlateRef != null && TacticalReflectionCache.TargetPlateRef(__instance);
                bool hasHelmet = TacticalReflectionCache.TargetHelmetRef != null && TacticalReflectionCache.TargetHelmetRef(__instance);

                bool isChest = zone == __instance.Body.Chest;
                bool isHead = zone == __instance.Body.Head;
                if (!isChest && !isHead)
                {
                    __result = ArenaTarget.Protection.None;
                    return false;
                }

                // Geometry coverage check matching DummyWar's real plate & helmet bounds
                int plateSide = 0;
                float incidenceDot = 1f;
                if (isChest)
                {
                    if (!hasPlate) { __result = ArenaTarget.Protection.None; return false; }
                    Transform cTf = __instance.Body.Chest.transform;
                    Vector3 lp = cTf.InverseTransformPoint(point);
                    Vector3 ld = cTf.InverseTransformDirection(direction.normalized);
                    if (Mathf.Abs(lp.x) > 0.14f || lp.y < -0.19f || lp.y > 0.15f || Mathf.Abs(ld.z) < 0.55f)
                    {
                        __result = ArenaTarget.Protection.None;
                        return false;
                    }
                    plateSide = lp.z > 0f ? 0 : 1;
                    incidenceDot = Mathf.Abs(ld.z);
                }
                else if (isHead)
                {
                    if (!hasHelmet) { __result = ArenaTarget.Protection.None; return false; }
                    Transform hTf = __instance.Body.Head.transform;
                    Vector3 lp = hTf.InverseTransformPoint(point);
                    if (!(lp.y > 0.025f) && (!(lp.y > -0.03f) || !(lp.z < -0.03f)))
                    {
                        __result = ArenaTarget.Protection.None;
                        return false;
                    }
                    Vector3 outNorm = (point - hTf.TransformPoint(new Vector3(0f, -0.02f, 0f))).normalized;
                    incidenceDot = Mathf.Clamp01(Vector3.Dot(-direction.normalized, outNorm));
                }

                SoldierTacticalState st = (__instance.Brain != null && TacticalCombatManager.Instance != null)
                    ? TacticalCombatManager.Instance.GetState(__instance.Brain) : null;
                int priorHits = st != null ? st.PlateDamage[plateSide] : 0;

                var eval = LethalityModel.EvaluateArmor(isChest, isHead, hasPlate, hasHelmet, priorHits, energy, incidenceDot, UnityEngine.Random.value);
                if (st != null && isChest && eval.PlateDamageAdded > 0)
                {
                    st.PlateDamage[plateSide] += eval.PlateDamageAdded;
                }

                if (eval.Outcome == ArmorOutcome.StoppedByPlate)
                {
                    // Localized armor plate dent deformation + realistic backface trauma & knockdown!
                    BodyDeformationSystem.Instance?.DeformAtImpact(__instance, zone, point, direction, energy, isBluntArmorDent: true, boneFractured: false);
                    if (TacticalReflectionCache.TargetTraumaRef != null && eval.BackfaceTrauma > 0f)
                    {
                        TacticalReflectionCache.TargetTraumaRef(__instance) += eval.BackfaceTrauma;
                    }
                    if (eval.KnockdownForce && __instance.Phase == ActiveRagdollPhase.Walking && TacticalReflectionCache.TargetEnterPhase != null)
                    {
                        TacticalReflectionCache.TargetEnterPhase(__instance, ActiveRagdollPhase.Falling);
                    }
                    if (__instance.Brain != null && energy >= 2.2f)
                    {
                        VoiceSoundManager.Instance?.TryPlaySoldierVoice(__instance.Brain, VoiceCategory.PainHit);
                    }
                    __result = ArenaTarget.Protection.Plate;
                    return false;
                }

                if (eval.Outcome == ArmorOutcome.DeflectedByHelmet)
                {
                    BodyDeformationSystem.Instance?.DeformAtImpact(__instance, zone, point, direction, energy, isBluntArmorDent: true, boneFractured: false);
                    if (eval.HelmetConcussion)
                    {
                        TacticalCombatManager.Instance?.TriggerWoundAnimation(__instance, zone, point, -direction.normalized, direction, energy, helmetStopped: true);
                        if (__instance.Brain != null)
                            VoiceSoundManager.Instance?.TryPlaySoldierVoice(__instance.Brain, VoiceCategory.PainHit);
                    }
                    __result = ArenaTarget.Protection.Helmet;
                    return false;
                }

                __result = ArenaTarget.Protection.None;
                return false;
            }
        }

        private static float ReadOpenBleeding(CombatBrain brain)
        {
            if (brain != null && brain.Body != null && TacticalReflectionCache.TargetBleedingRef != null)
            {
                WoundBleeding wb = TacticalReflectionCache.TargetBleedingRef(brain.Body);
                if (wb != null) return wb.OpenBleeding;
            }
            return 0f;
        }

        private static bool EvaluateOpenFieldSelfAidBlock(CombatBrain brain, SoldierTacticalState st, float underFireWindowSec, float openBleed)
        {
            Vector3 pos = TacticalCombatManager.SafePos(brain);
            CoverPoint cp = TacticalCombatManager.GetVanillaCover(brain);
            bool inCover = cp != null && (cp.Position - pos).sqrMagnitude < 2.6f * 2.6f;
            bool underFire = brain.Suppression > 0.14f || (brain.Body != null && Time.time - brain.Body.LastAttackTime < underFireWindowSec);
            bool onGround = brain.Body != null && brain.Body.Phase == ActiveRagdollPhase.OnGround;
            float enemyDist = brain.Enemy != null ? Vector3.Distance(pos, TacticalCombatManager.SafePos(brain.Enemy)) : 999f;

            return !BotPersonalityModel.CanSafelySelfBandage(
                inCover,
                underFire,
                Mathf.Max(brain.Suppression, st.LastSuppression.Level),
                brain.EnemyVisible,
                enemyDist,
                onGround,
                openBleed,
                in st.Traits);
        }

        // Prevent bots from foolishly kneeling to bandage in the middle of an open field under fire!
        [HarmonyPatch(typeof(CombatBrain), "WantsSelfAid")]
        private static class Patch_CombatBrain_WantsSelfAid
        {
            private static bool Prefix(CombatBrain __instance, ref bool __result)
            {
                if (!ModConfig.EnableHitReactionsAndSmartBandage.Value || __instance == null || __instance.PlayerControlled)
                    return true;
                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                if (mgr == null) return true;

                SoldierTacticalState st = mgr.GetState(__instance);
                if (Time.time < st.NextOpenFieldAidBlockUntil)
                {
                    __result = false;
                    return false;
                }

                float openBleed = ReadOpenBleeding(__instance);
                // Early exit for healthy / uninjured soldiers (zero wasted work & accurate telemetry!)
                bool needsPainkiller = __instance.Body != null && __instance.Body.FeltPain > 0.48f && __instance.Injectors > 0 && __instance.Body.Analgesia < 0.2f;
                if (openBleed <= 0.10f && !needsPainkiller)
                {
                    return true;
                }

                // Block bandaging during acute bone-shatter collapse scream (first 3.0s) or while cowering under enemy gun barrel!
                if (st.LastPose.WinningState == ExclusivePoseState.DefensiveHandShield
                    || (st.LastPose.WinningState == ExclusivePoseState.BoneFractureAgony && st.LastPose.BonePhase == BoneAgonyPhase.CollapseAndScream))
                {
                    try { TacticalReflectionCache.BrainEndAid?.Invoke(__instance); }
                    catch (Exception ex) { ModDiagnostics.LogCaught("TacticalPatches.EndAidPoseGate", ex); }
                    st.NextOpenFieldAidBlockUntil = Time.time + 0.45f;
                    __result = false;
                    return false;
                }
                if (EvaluateOpenFieldSelfAidBlock(__instance, st, 5.0f, openBleed))
                {
                    TacticalTelemetry.OpenFieldBandagesBlocked++;
                    st.NextOpenFieldAidBlockUntil = Time.time + 0.45f;
                    __result = false;
                    return false;
                }
                return true;
            }
        }

        [HarmonyPatch(typeof(CombatBrain), "SelfAid")]
        private static class Patch_CombatBrain_SelfAid
        {
            private static bool Prefix(CombatBrain __instance, ref CombatOrders orders)
            {
                if (!ModConfig.EnableHitReactionsAndSmartBandage.Value || __instance == null || __instance.PlayerControlled)
                    return true;
                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                if (mgr == null) return true;

                SoldierTacticalState st = mgr.GetState(__instance);
                // Block bandaging during acute bone-shatter collapse scream (first 3.0s) or while cowering under enemy gun barrel!
                if (st.LastPose.WinningState == ExclusivePoseState.DefensiveHandShield
                    || (st.LastPose.WinningState == ExclusivePoseState.BoneFractureAgony && st.LastPose.BonePhase == BoneAgonyPhase.CollapseAndScream))
                {
                    try { TacticalReflectionCache.BrainEndAid?.Invoke(__instance); }
                    catch (Exception ex) { ModDiagnostics.LogCaught("TacticalPatches.EndAidPoseGate", ex); }
                    return false;
                }
                if (EvaluateOpenFieldSelfAidBlock(__instance, st, 4.5f, ReadOpenBleeding(__instance)))
                {
                    TacticalTelemetry.OpenFieldBandagesBlocked++;
                    st.NextOpenFieldAidBlockUntil = Time.time + 0.45f;
                    try { TacticalReflectionCache.BrainEndAid?.Invoke(__instance); }
                    catch (Exception ex) { ModDiagnostics.LogCaught("TacticalPatches.EndAidOpenField", ex); }
                    try { TacticalReflectionCache.BrainEnterMode?.Invoke(__instance, CombatBrain.Mode.Alert); }
                    catch (Exception ex) { ModDiagnostics.LogCaught("TacticalPatches.EnterAlertOpenField", ex); }
                    return false;
                }
                return true;
            }
        }

        [HarmonyPatch(typeof(ArenaTarget), nameof(ArenaTarget.Hit))]
        private static class Patch_ArenaTarget_Hit
        {
            private static bool Prefix(ArenaTarget __instance, HitZone zone, Vector3 point, Vector3 direction, Vector3 normal, ref float energy, out bool __state)
            {
                __state = false;
                if (PlayerSandboxController.IsProtectedPlayer(__instance))
                {
                    return false;
                }
                if (!ModConfig.EnableMedicalOverhaul.Value || __instance == null || __instance.Body == null || __instance.Body.Dead || zone == null)
                    return true;

                bool isHead = zone.Region == BodyRegion.Head && __instance.Body.Head != null;
                bool isChest = zone.Region == BodyRegion.Chest && __instance.Body.Chest != null;
                Vector3 localHead = isHead ? __instance.Body.Head.transform.InverseTransformPoint(point) : Vector3.zero;
                float headY = localHead.y;
                float chestY = isChest ? __instance.Body.Chest.transform.InverseTransformPoint(point).y : 0f;

                // Anterior mouth / mandible hits (z >= 0.046, y > -0.085) are Jaw/Mouth wounds, NOT throat/neck wounds!
                bool isAnteriorMouthJaw = isHead && localHead.z >= 0.046f && headY > -0.085f;
                if (!isAnteriorMouthJaw && NeckWoundModel.IsNeckHit(isHead, headY, isChest, chestY))
                {
                    __state = true;
                    if (isHead && energy >= 2.4f)
                    {
                        energy = 1.85f;
                    }
                }
                return true;
            }

            private static void Postfix(ArenaTarget __instance, HitZone zone, Vector3 point, Vector3 direction, Vector3 normal, float energy, bool __state)
            {
                if (__instance == null || __instance.Body == null) return;
                if (PlayerSandboxController.IsProtectedPlayer(__instance)) return;

                // 1. Realistic torso lethality (fixes SVD 7.62x54R taking 4-5 shots!)
                if (ModConfig.EnableRealisticLethality.Value && !__instance.Body.Dead && zone != null
                    && (zone.Region == BodyRegion.Chest || zone.Region == BodyRegion.Pelvis))
                {
                    float curTrauma = TacticalReflectionCache.TargetTraumaRef != null ? TacticalReflectionCache.TargetTraumaRef(__instance) : 0f;
                    bool vital = (__instance.LastOrgans & (Organ.Heart | Organ.Aorta | Organ.LeftLung | Organ.RightLung | Organ.Liver | Organ.ThoracicSpine | Organ.LumbarSpine)) != 0;
                    bool isCiv = __instance.Brain == null;
                    var lethal = LethalityModel.EvaluatePenetratingTorsoHit(
                        zone.Region == BodyRegion.Chest,
                        zone.Region == BodyRegion.Pelvis,
                        energy,
                        curTrauma,
                        vital,
                        isCiv);

                    if (lethal.ExtraTrauma > 0f && TacticalReflectionCache.TargetTraumaRef != null)
                    {
                        TacticalReflectionCache.TargetTraumaRef(__instance) = curTrauma + lethal.ExtraTrauma;
                    }
                    if (lethal.ExtraBloodLossMl > 0f && __instance.Vitals != null)
                    {
                        __instance.Vitals.Bleed(lethal.ExtraBloodLossMl);
                    }
                    if (lethal.InstantLethal && TacticalReflectionCache.TargetDie != null)
                    {
                        TacticalReflectionCache.TargetDie(__instance, DeathCause.Trauma);
                    }
                    else if (lethal.ForceCollapse && !__instance.Body.Dead && __instance.Phase == ActiveRagdollPhase.Walking && TacticalReflectionCache.TargetEnterPhase != null)
                    {
                        TacticalReflectionCache.TargetEnterPhase(__instance, ActiveRagdollPhase.Collapsing);
                    }
                }

                if (__instance.Body.Dead)
                {
                    // Still deform mesh even on lethal finishing shot, and immediately cut off voice!
                    BodyDeformationSystem.Instance?.DeformAtImpact(__instance, zone, point, direction, energy, isBluntArmorDent: false, boneFractured: false);
                    if (__instance.Brain != null) VoiceSoundManager.Instance?.InterruptSpeaker(__instance.Brain.GetInstanceID());
                    return;
                }

                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                if (mgr == null) return;

                // 2. Deep 20-organ Anatomy + Localized Body Mesh Deformation + Neck/Spinal/Organ Wound Animations + Voices!
                if (__state)
                {
                    BodyDeformationSystem.Instance?.DeformAtImpact(__instance, zone, point, direction, energy, isBluntArmorDent: false, boneFractured: false);
                    if (__instance.Brain != null) VoiceSoundManager.Instance?.InterruptSpeaker(__instance.Brain.GetInstanceID());
                    mgr.TriggerNeckWound(__instance, zone, point, normal, direction, energy);
                    if (__instance.Brain != null) VoiceSoundManager.Instance?.TryPlaySoldierVoice(__instance.Brain, VoiceCategory.ThroatChoke);
                }
                else
                {
                    mgr.ProcessAnatomicalHit(__instance, zone, point, normal, direction, energy, helmetStopped: false);
                }

                // 3. Individual personality-driven hit reaction (or notify CivilianAgent if civilian!)
                if (__instance.Brain != null)
                {
                    mgr.TriggerHitReaction(__instance.Brain, __instance, zone, energy, direction);
                }
                else
                {
                    CivilianAgent civ = __instance.GetComponent<CivilianAgent>();
                    if (civ != null) civ.OnBulletHit(zone, point, direction, energy);
                }
            }
        }

        // Unified posture & movement orders for Neck/Femoral/Gut/Chest/Arm/Concussion wounds,
        // active Hit Reactions (sprint/crawl to cover!), and Ambush Weapon Scramble!
        [HarmonyPatch(typeof(CombatBrain), "Tick")]
        private static class Patch_CombatBrain_Tick_NeckClutch
        {
            private static void Postfix(CombatBrain __instance)
            {
                if (__instance == null || !__instance.Alive || __instance.PlayerControlled || __instance.Body == null) return;
                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                if (mgr == null) return;
                SoldierTacticalState st = mgr.GetState(__instance);
                if (st == null) return;

                ArenaTarget body = __instance.Body;
                if (body.Body == null || body.Body.Chest == null) return;

                var pose = st.LastPose;

                // Exclusive Arbiter State: Self-Aid Bandaging -> never stack wound-clutch or movement overrides on top!
                if (pose.WinningState == ExclusivePoseState.SelfAidBandaging)
                {
                    return;
                }

                // Priority 1: Instinctive Defensive Hand-Shielding ("инстинктивно прикрывался руками если руки не перебиты")!
                // OnGround: Reach=false & Dragged=false lets ArenaTarget.DriveGround -> DriveCower (line 3489) run native 2-bone IK cower!
                // Kneeling/Crouching/Standing: Reach=true drives native 2-bone IK SolveArm right in front of face using ONLY intact arm(s)!
                if (pose.WinningState == ExclusivePoseState.DefensiveHandShield)
                {
                    CombatOrders o = body.Orders;
                    o.Active = true;
                    o.Move = false;
                    bool onGround = body.Phase == ActiveRagdollPhase.OnGround || body.Phase == ActiveRagdollPhase.Falling || body.Phase == ActiveRagdollPhase.Collapsing;
                    if (!onGround && (pose.UseLeftArm || pose.UseRightArm) && body.Body.Head != null)
                    {
                        Vector3 hPos = body.Body.Head.Body != null ? body.Body.Head.Body.position : body.Body.Head.transform.position;
                        Vector3 toThr = st.ThreatAimSourceWorld - hPos;
                        if (toThr.sqrMagnitude < 0.01f) toThr = body.Body.Head.transform.forward;
                        toThr.Normalize();
                        o.Reach = true;
                        o.TwoHands = pose.ForceTwoHands;
                        o.ReachTo = hPos + toThr * 0.22f + Vector3.up * 0.03f;
                    }
                    else
                    {
                        o.Reach = false;
                        o.TwoHands = false;
                    }
                    o.HandsUp = false;
                    o.HandsBehindHead = false;
                    if (__instance.DraggedBy == null)
                    {
                        o.Dragged = false;
                        o.StayDown = onGround;
                    }
                    o.Carry = RifleCarry.Loose;
                    o.Crouch = 0.68f;
                    o.Hunch = 0.26f;
                    o.Panic = true;
                    o.Face = true;
                    o.FaceTo = st.ThreatAimSourceWorld;
                    body.Orders = o;
                    return;
                }

                // Priority 2: Phased Bone Fracture Agony (e.g. shattered knee: falls -> clutches knee screaming -> writhes/drags -> bandages!)
                if (pose.WinningState == ExclusivePoseState.BoneFractureAgony)
                {
                    CombatOrders o = body.Orders;
                    o.Active = true;
                    o.HandsUp = false;
                    o.HandsBehindHead = false;
                    if (__instance.DraggedBy == null)
                    {
                        o.Dragged = false;
                        o.StayDown = true;
                    }
                    o.Carry = RifleCarry.Loose;
                    o.Crouch = 1f;
                    o.Hunch = 0.92f;
                    if (pose.BonePhase == BoneAgonyPhase.CollapseAndScream)
                    {
                        o.Move = false;
                        bool anyArm = pose.UseLeftArm || pose.UseRightArm;
                        if (anyArm && st.BoneFractureZone != null)
                        {
                            o.Reach = true;
                            o.TwoHands = pose.ForceTwoHands;
                            o.ReachTo = st.BoneFractureZone.transform.TransformPoint(st.BoneFractureLocalPoint);
                        }
                    }
                    else
                    {
                        o.Prone = st.PoseArbiter.BoneFractureIsLeg;
                        if (st.HasHitReactionGoal && (pose.UseLeftArm || pose.UseRightArm))
                        {
                            o.Crawl = true;
                            o.CrawlTo = st.HitReactionGoal;
                            o.Speed = body.WalkSpeed * 0.45f;
                        }
                        else
                        {
                            o.Move = false;
                        }
                    }
                    body.Orders = o;
                    return;
                }

                // Priority 3: Carotid Neck Wound clutch (respecting intact arms!)
                if (pose.WinningState == ExclusivePoseState.NeckArteryClutch && st.NeckWound.Active && st.LastNeck.ClutchingNeck)
                {
                    Vector3 neckWorld = body.Body.Chest.transform.TransformPoint(st.NeckLocalPoint);
                    CombatOrders o = body.Orders;
                    o.Active = true;
                    o.Move = false;
                    o.Reach = pose.UseLeftArm || pose.UseRightArm;
                    o.TwoHands = pose.ForceTwoHands;
                    o.ReachTo = neckWorld;
                    o.HandsUp = false;
                    o.HandsBehindHead = false;
                    o.Crouch = st.LastNeck.CollapsedToKnees ? 1f : 0.45f;
                    o.Hunch = 0.85f;
                    o.Carry = RifleCarry.Loose;
                    body.Orders = o;
                    return;
                }

                // Priority 4: Detailed Organ Wound Animations (exclusive via PoseArbiter!)
                if ((pose.WinningState == ExclusivePoseState.SevereOrganClutch || pose.WinningState == ExclusivePoseState.SpinalParalysisSprawl)
                    && st.WoundAnim.Active && st.LastWoundAnim.Active)
                {
                    var wa = st.LastWoundAnim;
                    CombatOrders o = body.Orders;
                    o.Active = true;
                    o.HandsUp = false;
                    o.HandsBehindHead = false;
                    o.Hunch = Mathf.Max(o.Hunch, wa.TargetHunch);
                    o.Speed *= Mathf.Min(wa.SpeedMultiplier, Mathf.Max(0f, st.LastAnatomy.MoveSpeedMult > 0f ? st.LastAnatomy.MoveSpeedMult : wa.SpeedMultiplier));

                    if (wa.Kind == WoundAnimKind.SpinalParalysis || st.Anatomy.LegsParalyzed)
                    {
                        o.Move = false;
                        o.Prone = true;
                        o.StayDown = true;
                        o.Crouch = 1f;
                        o.Carry = RifleCarry.Loose;
                        o.Panic = true;
                        body.Orders = o;
                        return;
                    }

                    if (wa.Kind == WoundAnimKind.EyesFaceBlind)
                    {
                        o.Move = wa.AgeSec < 3.5f;
                        o.Carry = RifleCarry.Loose;
                        o.Panic = true;
                        o.Reach = pose.UseLeftArm || pose.UseRightArm;
                        o.TwoHands = pose.ForceTwoHands;
                        if (body.Body.Head != null) o.ReachTo = body.Body.Head.transform.position + body.Body.Head.transform.forward * 0.08f;
                        body.Orders = o;
                        return;
                    }

                    if (wa.Kind == WoundAnimKind.FemoralLegArtery)
                    {
                        HitZone tz = st.WoundTargetZone != null ? st.WoundTargetZone : body.Body.Pelvis;
                        Vector3 thighPt = tz != null ? tz.transform.TransformPoint(st.WoundLocalPoint) : body.Body.Pelvis.Body.position;
                        o.Move = false;
                        o.Reach = pose.UseLeftArm || pose.UseRightArm;
                        o.TwoHands = pose.ForceTwoHands;
                        o.ReachTo = thighPt;
                        o.Crouch = 1f;
                        o.Prone = wa.ForceProne;
                        o.Carry = RifleCarry.Loose;
                        body.Orders = o;
                        return;
                    }

                    if (wa.DisorientedStagger)
                    {
                        o.Crouch = Mathf.Max(o.Crouch, 0.72f);
                        o.Carry = RifleCarry.Loose;
                        o.Panic = true;
                        body.Orders = o;
                        return;
                    }

                    if (wa.ClutchWithBothHands && st.WoundTargetZone != null && (pose.UseLeftArm || pose.UseRightArm))
                    {
                        o.Reach = true;
                        o.TwoHands = pose.ForceTwoHands;
                        o.ReachTo = st.WoundTargetZone.transform.TransformPoint(st.WoundLocalPoint);
                        if (wa.ForceKneelOrSit) { o.Move = false; o.Crouch = 1f; }
                        body.Orders = o;
                        return;
                    }

                    body.Orders = o;
                    return;
                }

                // Priority 5: Friendly Commissar / Fanatic executing a surrendering deserter in LOS!
                if (st.DeserterExecutionTarget != null)
                {
                    CombatBrain deserter = st.DeserterExecutionTarget;
                    bool validExec = ModConfig.EnableFriendlyDeserterResponse.Value
                        && Time.time < st.DeserterExecUntil
                        && deserter != null && deserter.Alive
                        && deserter.Captive != CombatBrain.Captivity.None
                        && deserter.Team == __instance.Team
                        && __instance.Captive == CombatBrain.Captivity.None
                        && body.Armed && body.Rifle != null && !body.Rifle.Empty && !body.Rifle.Launcher
                        && !st.Anatomy.RightArmBroken && !st.Anatomy.ArmsParalyzed
                        && body.Phase == ActiveRagdollPhase.Walking;

                    if (!validExec)
                    {
                        st.DeserterExecutionTarget = null;
                        st.DeserterExecUntil = -100f;
                    }
                    else
                    {
                        Vector3 aimPt = (deserter.Body != null && deserter.Body.Body != null && deserter.Body.Body.Chest != null && deserter.Body.Body.Chest.Body != null)
                            ? deserter.Body.Body.Chest.Body.position
                            : TacticalCombatManager.SafePos(deserter) + Vector3.up * 0.95f;
                        Vector3 myEye = (body.Body.Head != null && body.Body.Head.Body != null)
                            ? body.Body.Head.Body.position
                            : TacticalCombatManager.SafePos(__instance) + Vector3.up * 1.45f;
                        float dDes = Vector3.Distance(myEye, aimPt);

                        if (dDes <= 22f && TacticalCombatManager.HasClearThreatLineOfSight(myEye, aimPt))
                        {
                            CombatOrders o = body.Orders;
                            o.Active = true;
                            o.Move = false;
                            o.Face = true;
                            o.FaceTo = aimPt;
                            o.Carry = RifleCarry.Aim;
                            o.Crouch = 0f;
                            o.Hunch = 0.15f;
                            o.HandsUp = false;
                            o.HandsBehindHead = false;
                            body.Orders = o;

                            if (TacticalReflectionCache.BrainShoot != null)
                            {
                                activeDeserterShotTarget = deserter;
                                try
                                {
                                    TacticalReflectionCache.BrainShoot(__instance, aimPt, 4.0f);
                                }
                                catch (Exception ex)
                                {
                                    ModDiagnostics.LogCaught("TacticalPatches.DeserterShoot", ex);
                                }
                                finally
                                {
                                    activeDeserterShotTarget = null;
                                }
                            }
                            return;
                        }
                    }
                }

                // Priority 3: Fake-surrender / disarmed bot rushing to snatch a dropped weapon off the floor!
                if (st.AmbushScrambleWeapon != null && !body.Armed && __instance.Captive == CombatBrain.Captivity.None
                    && !st.AmbushScrambleWeapon.Held && !st.AmbushScrambleWeapon.Stowed && TacticalReflectionCache.BrainSteer != null)
                {
                    CombatOrders o = body.Orders;
                    o.Active = true;
                    o.Speed = body.RunSpeed * 1.15f;
                    o.Hunch = 0.55f;
                    o.HandsUp = false;
                    o.HandsBehindHead = false;
                    TacticalReflectionCache.BrainSteer(__instance, st.AmbushScrambleWeapon.transform.position, ref o);
                    body.Orders = o;
                    return;
                }

                // Priority 4: Active Tactical Hit Reaction (SprintToCover / DiveProneAndCrawl / PanicFlee!)
                if (Time.time < st.HitReactionUntil && st.HasHitReactionGoal && __instance.Captive == CombatBrain.Captivity.None && TacticalReflectionCache.BrainSteer != null)
                {
                    Vector3 here = TacticalCombatManager.SafePos(__instance);
                    float distToGoal = Flat(st.HitReactionGoal - here).magnitude;
                    if (distToGoal > 1.3f)
                    {
                        CombatOrders o = body.Orders;
                        o.Active = true;
                        if (st.ActiveHitReaction == HitReactionKind.DiveProneAndCrawl)
                        {
                            o.Prone = true;
                            o.Crawl = true;
                            o.CrawlTo = st.HitReactionGoal;
                            o.Crouch = 1f;
                            o.Hunch = 0.9f;
                            o.Speed = body.WalkSpeed * 0.75f;
                        }
                        else if (st.ActiveHitReaction == HitReactionKind.PanicFlee)
                        {
                            o.Panic = true;
                            o.Crouch = 0.25f;
                            o.Hunch = 0.85f;
                            o.Speed = body.RunSpeed * 1.18f;
                        }
                        else if (st.ActiveHitReaction == HitReactionKind.SprintToCover)
                        {
                            o.Crouch = 0.30f;
                            o.Hunch = 0.72f;
                            o.Speed = body.RunSpeed * 1.12f;
                        }
                        TacticalReflectionCache.BrainSteer(__instance, st.HitReactionGoal, ref o);
                        body.Orders = o;
                    }
                    else
                    {
                        st.HasHitReactionGoal = false;
                    }
                }
            }
        }

        // Allow a friendly commissar's BrainShoot call to fire at their specific deserter target
        // without vanilla ClearOfFriends aborting the shot (still protects all other innocent teammates!).
        [HarmonyPatch(typeof(CombatBrain), "ClearOfFriends")]
        private static class Patch_CombatBrain_ClearOfFriends
        {
            private static bool Prefix(CombatBrain __instance, Vector3 muzzle, Vector3 direction, float distance, ref bool __result)
            {
                if (activeDeserterShotTarget == null || __instance == null) return true;

                int n = Physics.SphereCastNonAlloc(muzzle, 0.3f, direction, deserterClearHits, distance, 256, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < n; i++)
                {
                    Collider col = deserterClearHits[i].collider;
                    if (col == null) continue;
                    CombatBrain other = col.GetComponentInParent<CombatBrain>();
                    if (other == null || other == __instance || other == activeDeserterShotTarget) continue;
                    if (other.Team == __instance.Team && other.Alive && deserterClearHits[i].distance < distance - 0.5f)
                    {
                        __result = false;
                        return false;
                    }
                }
                __result = true;
                return false;
            }
        }

        // God Mode damage/death shields (only active when player enables Invincibility in 'Л' menu!)
        [HarmonyPatch(typeof(ArenaTarget), nameof(ArenaTarget.Blunt))]
        private static class Patch_GodMode_Blunt
        {
            private static bool Prefix(ArenaTarget __instance) => !PlayerSandboxController.IsProtectedPlayer(__instance);
        }

        [HarmonyPatch(typeof(ArenaTarget), nameof(ArenaTarget.Blast))]
        private static class Patch_GodMode_Blast
        {
            private static bool Prefix(ArenaTarget __instance) => !PlayerSandboxController.IsProtectedPlayer(__instance);
        }

        [HarmonyPatch(typeof(ArenaTarget), nameof(ArenaTarget.BreakBone))]
        private static class Patch_GodMode_BreakBone
        {
            private static bool Prefix(ArenaTarget __instance) => !PlayerSandboxController.IsProtectedPlayer(__instance);

            private static void Postfix(ArenaTarget __instance, HitZone part, Vector3 point, float severity)
            {
                if (__instance == null || part == null || __instance.Body == null || __instance.Body.Dead) return;
                if (!part.Fractured) return;

                WeaponAudioManager.PlayBoneFractureSnap(point, severity);

                if (__instance.Brain != null && TacticalCombatManager.Instance != null)
                {
                    SoldierTacticalState st = TacticalCombatManager.Instance.GetState(__instance.Brain);
                    if (st != null)
                    {
                        int side = Mathf.Max(0, TacticalCombatManager.GetLimbSide(__instance.Body, part));

                        Vector3 lp = part.transform.InverseTransformPoint(point);
                        bool nearKnee = (part.Region == BodyRegion.Thigh && lp.y < -0.12f) || (part.Region == BodyRegion.Shin && lp.y > 0.11f);
                        st.Anatomy.RecordExternalLimbFracture(BodyDeformationSystem.MapRegion(part.Region), side, nearKnee);
                        st.LastAnatomy = st.Anatomy.GetSnapshot();
                        if (!st.PoseArbiter.IsBoneAgonyActive(Time.time))
                        {
                            st.BoneFractureZone = part;
                            st.BoneFractureLocalPoint = lp;
                            st.PoseArbiter.NotifyBoneShattered(Time.time, side, part.IsLeg || part.Region == BodyRegion.Pelvis);
                            VoiceSoundManager.Instance?.TryPlaySoldierVoice(__instance.Brain, VoiceCategory.BoneShatterScream);
                        }
                    }
                }
            }
        }

        [HarmonyPatch(typeof(ArenaTarget), nameof(ArenaTarget.LoseLimb))]
        private static class Patch_GodMode_LoseLimb
        {
            private static bool Prefix(ArenaTarget __instance) => !PlayerSandboxController.IsProtectedPlayer(__instance);
        }

        [HarmonyPatch(typeof(ArenaTarget), nameof(ArenaTarget.Mangle))]
        private static class Patch_GodMode_Mangle
        {
            private static bool Prefix(ArenaTarget __instance) => !PlayerSandboxController.IsProtectedPlayer(__instance);
        }

        [HarmonyPatch(typeof(ArenaTarget), nameof(ArenaTarget.ApplyBloodLoss))]
        private static class Patch_GodMode_ApplyBloodLoss
        {
            private static bool Prefix(ArenaTarget __instance) => !PlayerSandboxController.IsProtectedPlayer(__instance);
        }

        [HarmonyPatch(typeof(ArenaTarget), "Die")]
        private static class Patch_GodMode_Die
        {
            private static bool Prefix(ArenaTarget __instance) => !PlayerSandboxController.IsProtectedPlayer(__instance);
        }

        [HarmonyPatch(typeof(Physiology), nameof(Physiology.Wound))]
        private static class Patch_GodMode_PhysWound
        {
            private static bool Prefix(Physiology __instance) => !PlayerSandboxController.IsProtectedPlayer(__instance);
        }

        [HarmonyPatch(typeof(Physiology), nameof(Physiology.Bleed))]
        private static class Patch_GodMode_PhysBleed
        {
            private static bool Prefix(Physiology __instance) => !PlayerSandboxController.IsProtectedPlayer(__instance);
        }

        // Enforce true gravity-driven limp ragdoll arms AFTER ArenaTarget.FixedUpdate (overrides vanilla 260f else-branch arm drive on broken arms!)
        [HarmonyPatch(typeof(ArenaTarget), "FixedUpdate")]
        private static class Patch_ArenaTarget_FixedUpdate_BrokenArmLimp
        {
            private static void Postfix(ArenaTarget __instance)
            {
                if (TacticalCombatManager.ActiveBrokenArmCount == 0) return;
                if (__instance == null || __instance.Brain == null || __instance.Body == null || __instance.Body.Dead) return;
                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                if (mgr == null) return;
                SoldierTacticalState st = mgr.GetState(__instance.Brain);
                if (st == null || (!st.LastPose.LeftArmForceLimp && !st.LastPose.RightArmForceLimp)) return;

                RagdollBody rag = __instance.Body;
                if (st.LastPose.LeftArmForceLimp)
                {
                    if (rag.UpperArms != null && rag.UpperArms.Length > 0 && rag.UpperArms[0] != null)
                        JointMotor.Apply(rag.UpperArms[0], rag.UpperArms[0].RestRelative, 0f, 1.2f, 1.5f, 0f, forceWrite: true);
                    if (rag.Forearms != null && rag.Forearms.Length > 0 && rag.Forearms[0] != null)
                        JointMotor.Apply(rag.Forearms[0], rag.Forearms[0].RestRelative, 0f, 1.0f, 1.5f, 0f, forceWrite: true);
                }
                if (st.LastPose.RightArmForceLimp)
                {
                    if (rag.UpperArms != null && rag.UpperArms.Length > 1 && rag.UpperArms[1] != null)
                        JointMotor.Apply(rag.UpperArms[1], rag.UpperArms[1].RestRelative, 0f, 1.2f, 1.5f, 0f, forceWrite: true);
                    if (rag.Forearms != null && rag.Forearms.Length > 1 && rag.Forearms[1] != null)
                        JointMotor.Apply(rag.Forearms[1], rag.Forearms[1].RestRelative, 0f, 1.0f, 1.5f, 0f, forceWrite: true);
                }
            }
        }

        // Suppress vanilla 1..6 weapon/med hotkeys while the compact Y POW command HUD is open so 1..6 cleanly order the prisoner!
        [HarmonyPatch(typeof(Keys), nameof(Keys.Down))]
        private static class Patch_Keys_Down_PowMenu
        {
            private static bool Prefix(Keys.Act a, ref bool __result)
            {
                if (TacticalCombatManager.Instance != null && TacticalCombatManager.Instance.IsPowMenuOpen)
                {
                    if (a == Keys.Act.Weapon1 || a == Keys.Act.Weapon2 || a == Keys.Act.Weapon3
                        || a == Keys.Act.Bandage || a == Keys.Act.Inject || a == Keys.Act.CallMedic)
                    {
                        __result = false;
                        return false;
                    }
                }
                return true;
            }
        }
    }
}
