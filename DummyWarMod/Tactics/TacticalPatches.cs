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
        //  CACHED REFLECTION FOR PRIVATE VANILLA FIELDS/METHODS
        // =========================================================================
        private static readonly Type RoundType = AccessTools.Inner(typeof(Ballistics), "Round");
        private static readonly FieldInfo fiRoundPos = AccessTools.Field(RoundType, "Position");
        private static readonly FieldInfo fiRoundVel = AccessTools.Field(RoundType, "Velocity");
        private static readonly FieldInfo fiRoundDrag = AccessTools.Field(RoundType, "Drag");
        private static readonly FieldInfo fiRoundMass = AccessTools.Field(RoundType, "Mass");
        private static readonly FieldInfo fiRoundDone = AccessTools.Field(RoundType, "Done");
        private static readonly FieldInfo fiRoundEnd = AccessTools.Field(RoundType, "End");
        private static readonly FieldInfo fiRoundFrag = AccessTools.Field(RoundType, "Fragment");
        private static readonly FieldInfo fiRoundLast = AccessTools.Field(RoundType, "Last");

        private static readonly FieldInfo fiBrainTarget = AccessTools.Field(typeof(CombatBrain), "target");
        private static readonly FieldInfo fiBrainCover = AccessTools.Field(typeof(CombatBrain), "cover");
        private static readonly FieldInfo fiBrainPath = AccessTools.Field(typeof(CombatBrain), "path");
        private static readonly FieldInfo fiBrainCorners = AccessTools.Field(typeof(CombatBrain), "corners");
        private static readonly FieldInfo fiBrainCornerCount = AccessTools.Field(typeof(CombatBrain), "cornerCount");
        private static readonly FieldInfo fiBrainCorner = AccessTools.Field(typeof(CombatBrain), "corner");
        private static readonly FieldInfo fiBrainDest = AccessTools.Field(typeof(CombatBrain), "destination");
        private static readonly FieldInfo fiBrainHasDest = AccessTools.Field(typeof(CombatBrain), "hasDestination");
        private static readonly FieldInfo fiBrainNextPath = AccessTools.Field(typeof(CombatBrain), "nextPath");
        private static readonly FieldInfo fiBrainLastPathAt = AccessTools.Field(typeof(CombatBrain), "lastPathAt");
        private static readonly FieldInfo fiBrainPathsStep = AccessTools.Field(typeof(CombatBrain), "pathsThisStep");
        private static readonly FieldInfo fiBrainPathStepFrame = AccessTools.Field(typeof(CombatBrain), "pathStep");

        private static readonly FieldInfo fiBrainAvoidPush = AccessTools.Field(typeof(CombatBrain), "avoidPush");
        private static readonly FieldInfo fiBrainNextAvoid = AccessTools.Field(typeof(CombatBrain), "nextAvoid");
        private static readonly FieldInfo fiBrainNextVault = AccessTools.Field(typeof(CombatBrain), "nextVaultLook");
        private static readonly FieldInfo fiBrainGiveWay = AccessTools.Field(typeof(CombatBrain), "giveWay");
        private static readonly FieldInfo fiBrainCasualty = AccessTools.Field(typeof(CombatBrain), "casualty");
        private static readonly FieldInfo fiBrainDragging = AccessTools.Field(typeof(CombatBrain), "dragging");
        private static readonly FieldInfo fiBrainRescuer = AccessTools.Field(typeof(CombatBrain), "rescuer");
        private static readonly FieldInfo fiBrainRescuedAt = AccessTools.Field(typeof(CombatBrain), "rescuedAt");
        private static readonly FieldInfo fiBrainRescueTriedAt = AccessTools.Field(typeof(CombatBrain), "rescueTriedAt");
        private static readonly FieldInfo fiBrainHeardAt = AccessTools.Field(typeof(CombatBrain), "heardAt");
        private static readonly FieldInfo fiBrainHeardTime = AccessTools.Field(typeof(CombatBrain), "heardTime");
        private static readonly FieldInfo fiBrainEnemy = AccessTools.Field(typeof(CombatBrain), "enemy");
        private static readonly FieldInfo fiBrainEnemyLastSeen = AccessTools.Field(typeof(CombatBrain), "enemyLastSeen");
        private static readonly FieldInfo fiBrainEnemySeenAt = AccessTools.Field(typeof(CombatBrain), "enemySeenAt");
        private static readonly FieldInfo fiBrainEnemyAcqAt = AccessTools.Field(typeof(CombatBrain), "enemyAcquiredAt");
        private static readonly FieldInfo fiBrainSeenPart = AccessTools.Field(typeof(CombatBrain), "seenPart");
        private static readonly MethodInfo miBrainClear = AccessTools.Method(typeof(CombatBrain), "Clear", new[] { typeof(Vector3), typeof(Vector3), typeof(RagdollBody) });
        private static readonly MethodInfo miBrainSteer = AccessTools.Method(typeof(CombatBrain), "Steer", new[] { typeof(Vector3), typeof(CombatOrders).MakeByRefType() });
        private static readonly MethodInfo miBrainInCoverFrom = AccessTools.Method(typeof(CombatBrain), "InCoverFrom", new[] { typeof(Vector3) });
        private static readonly PropertyInfo piBrainDanger = AccessTools.Property(typeof(CombatBrain), "Danger");

        private static readonly FieldInfo fiCaptureStuck = AccessTools.Field(typeof(CaptureMode), "stuck");
        private static readonly FieldInfo fiTargetTrauma = AccessTools.Field(typeof(ArenaTarget), "trauma");
        private static readonly FieldInfo fiTargetPlate = AccessTools.Field(typeof(ArenaTarget), "plate");
        private static readonly FieldInfo fiTargetHelmet = AccessTools.Field(typeof(ArenaTarget), "helmet");
        private static readonly MethodInfo miTargetLookArmour = AccessTools.Method(typeof(ArenaTarget), "LookArmour", Type.EmptyTypes);
        private static readonly MethodInfo miTargetEnter = AccessTools.Method(typeof(ArenaTarget), "Enter", new[] { typeof(ActiveRagdollPhase) });
        private static readonly MethodInfo miTargetDie = AccessTools.Method(typeof(ArenaTarget), "Die", new[] { typeof(DeathCause) });
        private static readonly MethodInfo miBrainEndAid = AccessTools.Method(typeof(CombatBrain), "EndAid", Type.EmptyTypes);
        private static readonly MethodInfo miBrainEnter = AccessTools.Method(typeof(CombatBrain), "Enter", new[] { typeof(CombatBrain.Mode) });
        private static readonly FieldInfo fiBrainWounds = AccessTools.Field(typeof(ArenaTarget), "bleeding");
        private static readonly FieldInfo fiBrainAid = AccessTools.Field(typeof(CombatBrain), "aid");
        private static readonly FieldInfo fiBrainAidTime = AccessTools.Field(typeof(CombatBrain), "aidTime");
        private static readonly FieldInfo fiBrainAidDur = AccessTools.Field(typeof(CombatBrain), "aidDuration");

        private static readonly RaycastHit[] scratchFeel = new RaycastHit[1];
        private static readonly List<CombatBrain> scratchBrains = new List<CombatBrain>(64);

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
                if (fiRoundDrag == null || fiRoundVel == null) return;

                RoundExtra ex = roundExtras.GetOrCreateValue(r);
                float curDrag = (float)fiRoundDrag.GetValue(r);
                if (ex.BaseDrag < 0f) ex.BaseDrag = curDrag;

                Vector3 vel = (Vector3)fiRoundVel.GetValue(r);
                float effDrag = BallisticsModel.EffectiveDrag(ex.BaseDrag, vel.magnitude);
                fiRoundDrag.SetValue(r, effDrag);
            }
        }

        [HarmonyPatch]
        private static class Patch_Ballistics_Segment
        {
            private static MethodBase TargetMethod() => AccessTools.Method(typeof(Ballistics), "Segment");

            private static void Postfix(object r, Vector3 a, Vector3 b, ref Vector3 velocity, ref bool __result)
            {
                if (!ModConfig.EnableBallisticsOverhaul.Value || !__result || r == null) return;
                if (fiRoundDone == null || fiRoundEnd == null) return;

                bool done = (bool)fiRoundDone.GetValue(r);
                if (!done) return;
                string end = fiRoundEnd.GetValue(r) as string;
                if (string.IsNullOrEmpty(end) || !end.StartsWith("on ")) return;

                RoundExtra ex = roundExtras.GetOrCreateValue(r);
                if (ex.Penetrations >= 2) return;

                Vector3 seg = b - a;
                float segLen = seg.magnitude;
                if (segLen < 1e-4f) return;
                Vector3 dir = seg / segLen;
                float speed = velocity.magnitude;
                if (speed < 140f) return;

                Vector3 hitPos = (Vector3)fiRoundPos.GetValue(r);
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

                Renderer rend = col.GetComponent<Renderer>();
                string matName = (rend != null && rend.sharedMaterial != null) ? rend.sharedMaterial.name : "";
                ObstacleMaterial mat = BallisticsModel.ClassifyMaterial(matName, col.name);
                float mass = (float)fiRoundMass.GetValue(r);
                bool frag = (bool)fiRoundFrag.GetValue(r);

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
                    fiRoundDone.SetValue(r, false);
                    fiRoundPos.SetValue(r, exitPoint + outDir * 0.025f);
                    fiRoundLast.SetValue(r, null);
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
                    fiRoundDone.SetValue(r, false);
                    fiRoundPos.SetValue(r, hit.point + hit.normal * 0.015f);
                    fiRoundLast.SetValue(r, null);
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

                if ((fallbackGoal - here).sqrMagnitude > 25f && miBrainSteer != null)
                {
                    object[] args = new object[] { fallbackGoal, orders };
                    miBrainSteer.Invoke(__instance, args);
                    orders = (CombatOrders)args[1];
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

                // Only count shooting a prisoner as a POW execution if they did NOT betray via fake surrender!
                SoldierTacticalState stCheck = mgr.GetState(target.Brain);
                if (PrisonerModel.CountsAsPowExecution(target.Brain.Captive != CombatBrain.Captivity.None, stCheck != null ? stCheck.Perfidy : PerfidyState.None))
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
                    CombatBrain existingRescuer = fiBrainRescuer?.GetValue(c) as CombatBrain;
                    if (existingRescuer != null && existingRescuer != __instance && existingRescuer.Alive) continue;

                    float d = Flat(TacticalCombatManager.SafePos(c) - here).magnitude;
                    if (d > radius) continue;

                    // Check if casualty is already in cover
                    if (miBrainInCoverFrom != null && piBrainDanger != null)
                    {
                        try
                        {
                            Vector3 danger = (Vector3)piBrainDanger.GetValue(c, null);
                            bool inCov = (bool)miBrainInCoverFrom.Invoke(c, new object[] { danger });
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
                if (__instance == null || fiBrainAid == null || fiBrainAidTime == null || fiBrainAidDur == null) return;
                try
                {
                    int curAid = Convert.ToInt32(fiBrainAid.GetValue(__instance));
                    if (curAid == 0) return;
                    float t = (float)fiBrainAidTime.GetValue(__instance);
                    float dur = (float)fiBrainAidDur.GetValue(__instance);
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
        private static readonly FieldInfo fiNextGrenadeLook = AccessTools.Field(typeof(CombatBrain), "nextGrenadeLook");
        private static readonly MethodInfo miBrainCanSee = AccessTools.Method(typeof(CombatBrain), "CanSee", new[] { typeof(Vector3), typeof(CombatBrain) });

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
                if (fiNextGrenadeLook != null && Time.time < (float)fiNextGrenadeLook.GetValue(__instance))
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
                    if (fiNextGrenadeLook != null)
                    {
                        fiNextGrenadeLook.SetValue(__instance, Time.time + Mathf.Max(1.5f, nextDelay));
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
                // Keep vanilla ConsiderTakingUpArms() active for already-surrendered prisoners
                if (__instance.Captive == CombatBrain.Captivity.Surrendered) return true;
                if (__instance.Captive != CombatBrain.Captivity.None || __instance.PlayerControlled || !__instance.Alive) return false;

                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                if (mgr == null) return true;
                SoldierTacticalState st = mgr.GetState(__instance);
                if (Time.time < st.NextSurrenderCheck) return false;
                st.NextSurrenderCheck = Time.time + 1.45f;

                // Witnessed POW execution -> NEVER surrenders!
                if (st.Memory.NeverSurrender) return false;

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
                for (int i = 0; i < scratchBrains.Count; i++)
                {
                    CombatBrain o = scratchBrains[i];
                    if (o == null || o == __instance || !o.Alive || o.Captive != CombatBrain.Captivity.None) continue;
                    Vector3 oPos = TacticalCombatManager.SafePos(o);
                    float d = Flat(oPos - pos).magnitude;
                    if (o.Team == __instance.Team)
                    {
                        if (d < 24f && o.Body != null && o.Body.Armed && o.Severity < 0.6f) armedAllies++;
                    }
                    else if (d < 28f)
                    {
                        // CRITICAL FIX: Require REAL Line-of-Sight so bots NEVER surrender to enemies behind concrete walls!
                        bool canSee = true;
                        if (miBrainCanSee != null)
                        {
                            try { canSee = (bool)miBrainCanSee.Invoke(__instance, new object[] { headPos, o }); }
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
                // Witnessed POW execution -> NEVER surrenders (fights to the death!)
                if (st != null && st.Memory.NeverSurrender)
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
                    TacticalCombatManager.Instance?.EvaluatePerfidyOnSurrender(__instance);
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
                if (p != null && p.Captive == CombatBrain.Captivity.Escorted)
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
                    if (d > 2.4f && d < 40f && miBrainSteer != null)
                    {
                        Vector3 followSpot = capPos - Flat(capPos - here).normalized * 2.0f;
                        orders.Speed = body != null ? body.WalkSpeed * 1.18f : 1.5f;
                        object[] args = new object[] { followSpot, orders };
                        miBrainSteer.Invoke(__instance, args);
                        orders = (CombatOrders)args[1];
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
                    if (Flat(home - TacticalCombatManager.SafePos(__instance)).magnitude > 3f && miBrainSteer != null)
                    {
                        orders.Speed = body != null ? body.RunSpeed * 0.85f : 2.8f;
                        object[] args = new object[] { home, orders };
                        miBrainSteer.Invoke(__instance, args);
                        orders = (CombatOrders)args[1];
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

                Vector3 here = TacticalCombatManager.SafePos(__instance);
                bool hasDest = (bool)fiBrainHasDest.GetValue(__instance);
                Vector3 dest = (Vector3)fiBrainDest.GetValue(__instance);
                float nextPath = (float)fiBrainNextPath.GetValue(__instance);
                float lastPathAt = (float)fiBrainLastPathAt.GetValue(__instance);
                int cornerCount = (int)fiBrainCornerCount.GetValue(__instance);
                int corner = (int)fiBrainCorner.GetValue(__instance);
                Vector3[] corners = (Vector3[])fiBrainCorners.GetValue(__instance);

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

                int pFrame = (int)fiBrainPathStepFrame.GetValue(null);
                int pCount = (int)fiBrainPathsStep.GetValue(null);
                if (Time.frameCount != pFrame)
                {
                    pFrame = Time.frameCount;
                    pCount = 0;
                    fiBrainPathStepFrame.SetValue(null, pFrame);
                    fiBrainPathsStep.SetValue(null, 0);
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
                    Stopwatch sw = Stopwatch.StartNew();
                    fiBrainLastPathAt.SetValue(__instance, Time.time);
                    fiBrainHasDest.SetValue(__instance, true);
                    fiBrainDest.SetValue(__instance, goal);
                    fiBrainNextPath.SetValue(__instance, Time.time + refreshMax * UnityEngine.Random.Range(0.85f, 1.15f));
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
                            fiBrainPathsStep.SetValue(null, pCount + 1);
                            NavMeshPath navPath = fiBrainPath.GetValue(__instance) as NavMeshPath;
                            if (navPath == null)
                            {
                                navPath = new NavMeshPath();
                                fiBrainPath.SetValue(__instance, navPath);
                            }
                            if (NavMesh.CalculatePath(hitStart.position, hitGoal.position, -1, navPath)
                                && navPath.status != NavMeshPathStatus.PathInvalid)
                            {
                                cornerCount = navPath.GetCornersNonAlloc(corners);
                                corner = cornerCount > 1 ? 1 : 0;
                            }
                        }
                    }

                    sw.Stop();
                    TacticalTelemetry.RecordPath(sw.Elapsed.TotalMilliseconds);
                    fiBrainCornerCount.SetValue(__instance, cornerCount);
                    fiBrainCorner.SetValue(__instance, corner);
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
                fiBrainCorner.SetValue(__instance, corner);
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

                ArenaTarget target = fiBrainTarget?.GetValue(__instance) as ArenaTarget;
                if (target == null || target.Body == null || target.Body.Pelvis == null || target.Body.Pelvis.Body == null)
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
                float nextVault = (float)fiBrainNextVault.GetValue(__instance);
                if (Time.time >= nextVault && orders.Speed > 0.45f && dist > 1.4f
                    && target.Phase == ActiveRagdollPhase.Walking && target.Moving == ArenaTarget.MoveKind.None)
                {
                    fiBrainNextVault.SetValue(__instance, Time.time + 0.32f);
                    ArenaTarget.MoveKind mk = target.Probe(dir, out Vector3 near, out Vector3 top, out Vector3 _, out Collider _);
                    bool ahead = Flat(near - here).magnitude < dist - 0.5f;
                    if (ahead && (mk == ArenaTarget.MoveKind.Vault || (mk == ArenaTarget.MoveKind.Climb && (st.StuckTimer > 0.9f || orders.MoveTo.y > top.y - 0.45f)))
                        && target.TryMove(dir, jumpIfNothing: false))
                    {
                        return false;
                    }
                }

                float nextAvoid = (float)fiBrainNextAvoid.GetValue(__instance);
                Vector3 avoidPush = (Vector3)fiBrainAvoidPush.GetValue(__instance);
                float giveWay = (float)fiBrainGiveWay.GetValue(__instance);

                if (Time.time >= nextAvoid)
                {
                    fiBrainNextAvoid.SetValue(__instance, Time.time + 0.12f);
                    giveWay = 1f;
                    Vector3 steer = Vector3.zero;
                    Vector3 myVel = Flat(target.Body.Pelvis.Body.velocity);
                    if (myVel.sqrMagnitude < 0.04f) myVel = dir * orders.Speed * 0.5f;

                    CombatBrain cas = fiBrainCasualty?.GetValue(__instance) as CombatBrain;
                    CombatBrain drag = fiBrainDragging?.GetValue(__instance) as CombatBrain;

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
                    fiBrainAvoidPush.SetValue(__instance, avoidPush);
                    fiBrainGiveWay.SetValue(__instance, giveWay);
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
                __result = mgr.SoldierGrid.AnyWithin(cp.x, cp.z, 1.45f, other =>
                    other != null && other != __instance && other.Body != null && other.Body.Body != null
                    && (other.Alive || other.Body.Phase == ActiveRagdollPhase.OnGround));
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
                if (mgr == null || CombatBrain.All.Count < 24 || mgr.SoldierGrid.Count == 0) return true;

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
                    fiBrainHeardAt?.SetValue(item, heard);
                    fiBrainHeardTime?.SetValue(item, Time.time);

                    if (shooterBrain != null && d < 35f)
                    {
                        CombatBrain curEnemy = fiBrainEnemy?.GetValue(item) as CombatBrain;
                        float seenAt = fiBrainEnemySeenAt != null ? (float)fiBrainEnemySeenAt.GetValue(item) : -100f;
                        if (curEnemy == null || (shooterBrain != curEnemy && d < 25f && Time.time - seenAt > 0.3f))
                        {
                            fiBrainEnemy?.SetValue(item, shooterBrain);
                            fiBrainEnemySeenAt?.SetValue(item, Time.time - 3f);
                            fiBrainEnemyLastSeen?.SetValue(item, heard);
                            fiBrainEnemyAcqAt?.SetValue(item, Time.time);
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
                if (mgr == null || miBrainClear == null) return true;

                SoldierTacticalState st = mgr.GetState(__instance);
                if (!st.Lod.SimplifiedVision) return true;

                if (other.Body == null || other.Body.Body == null || other.Body.Body.Chest == null)
                {
                    __result = false;
                    return false;
                }
                bool clear = (bool)miBrainClear.Invoke(__instance, new object[] { eye, other.Body.Body.Chest.Body.position, other.Body.Body });
                if (clear && fiBrainSeenPart != null) fiBrainSeenPart.SetValue(__instance, 1);
                __result = clear;
                return false;
            }
        }

        // Inject coordinated flanking waypoint during Advance
        [HarmonyPatch(typeof(CombatBrain), "Advance")]
        private static class Patch_CombatBrain_Advance
        {
            private static void Postfix(CombatBrain __instance, ref CombatOrders orders)
            {
                if (!ModConfig.EnableTacticalCoordination.Value || __instance == null || __instance.PlayerControlled) return;
                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                if (mgr == null) return;
                SoldierTacticalState st = mgr.GetState(__instance);

                if (st.HasFlankWaypoint && (st.Role == FireteamRole.FlankLeft || st.Role == FireteamRole.FlankRight)
                    && __instance.Suppression < 0.65f
                    && Time.time >= st.HitReactionUntil
                    && !(__instance.EnemyVisible && __instance.Enemy != null && Flat(TacticalCombatManager.SafePos(__instance.Enemy) - TacticalCombatManager.SafePos(__instance)).magnitude < 26f)
                    && miBrainSteer != null)
                {
                    Vector3 here = TacticalCombatManager.SafePos(__instance);
                    if (Flat(st.FlankWaypoint - here).magnitude > 5.5f)
                    {
                        object[] args = new object[] { st.FlankWaypoint, orders };
                        miBrainSteer.Invoke(__instance, args);
                        orders = (CombatOrders)args[1];
                    }
                    else
                    {
                        st.HasFlankWaypoint = false;
                        TacticalTelemetry.OrdersCompleted++;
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
                if (!ModConfig.EnableTacticalCoordination.Value || __instance == null || fiCaptureStuck == null) return;
                // Accelerate stalemate breaker: vanilla waits 120s before penalizing a stuck point; boost stuck counter 2.5x!
                var stuckArr = fiCaptureStuck.GetValue(__instance) as Dictionary<CapturePoint, float>[];
                if (stuckArr == null || team < 0 || team >= stuckArr.Length) return;
                var dict = stuckArr[team];
                if (dict == null) return;

                var keys = new List<CapturePoint>(dict.Keys);
                for (int i = 0; i < keys.Count; i++)
                {
                    CapturePoint cp = keys[i];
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
                miTargetLookArmour?.Invoke(__instance, null);
                bool hasPlate = fiTargetPlate != null && (bool)fiTargetPlate.GetValue(__instance);
                bool hasHelmet = fiTargetHelmet != null && (bool)fiTargetHelmet.GetValue(__instance);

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
                    if (fiTargetTrauma != null && eval.BackfaceTrauma > 0f)
                    {
                        float curTr = (float)fiTargetTrauma.GetValue(__instance);
                        fiTargetTrauma.SetValue(__instance, curTr + eval.BackfaceTrauma);
                    }
                    if (eval.KnockdownForce && __instance.Phase == ActiveRagdollPhase.Walking && miTargetEnter != null)
                    {
                        miTargetEnter.Invoke(__instance, new object[] { ActiveRagdollPhase.Falling });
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

                float openBleed = 0f;
                if (__instance.Body != null && fiBrainWounds != null)
                {
                    WoundBleeding wb = fiBrainWounds.GetValue(__instance.Body) as WoundBleeding;
                    if (wb != null) openBleed = wb.OpenBleeding;
                }
                // Early exit for healthy / uninjured soldiers (zero wasted work & accurate telemetry!)
                bool needsPainkiller = __instance.Body != null && __instance.Body.FeltPain > 0.48f && __instance.Injectors > 0 && __instance.Body.Analgesia < 0.2f;
                if (openBleed <= 0.10f && !needsPainkiller)
                {
                    return true;
                }

                SoldierTacticalState st = mgr.GetState(__instance);
                // Block bandaging during acute bone-shatter collapse scream (first 3.0s) or while cowering under enemy gun barrel!
                if (st.LastPose.WinningState == ExclusivePoseState.DefensiveHandShield
                    || (st.LastPose.WinningState == ExclusivePoseState.BoneFractureAgony && st.LastPose.BonePhase == BoneAgonyPhase.CollapseAndScream))
                {
                    try { miBrainEndAid?.Invoke(__instance, null); }
                    catch (Exception ex) { ModDiagnostics.LogCaught("TacticalPatches.EndAidPoseGate", ex); }
                    return false;
                }
                Vector3 pos = TacticalCombatManager.SafePos(__instance);
                CoverPoint cp = TacticalCombatManager.GetVanillaCover(__instance);
                bool inCover = cp != null && (cp.Position - pos).sqrMagnitude < 2.6f * 2.6f;
                bool underFire = __instance.Suppression > 0.14f || (__instance.Body != null && Time.time - __instance.Body.LastAttackTime < 5.0f);
                bool onGround = __instance.Body != null && __instance.Body.Phase == ActiveRagdollPhase.OnGround;

                float enemyDist = __instance.Enemy != null ? Vector3.Distance(pos, TacticalCombatManager.SafePos(__instance.Enemy)) : 999f;
                bool safe = BotPersonalityModel.CanSafelySelfBandage(
                    inCover,
                    underFire,
                    Mathf.Max(__instance.Suppression, st.LastSuppression.Level),
                    __instance.EnemyVisible,
                    enemyDist,
                    onGround,
                    openBleed,
                    in st.Traits);

                if (!safe)
                {
                    TacticalTelemetry.OpenFieldBandagesBlocked++;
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
                    try { miBrainEndAid?.Invoke(__instance, null); }
                    catch (Exception ex) { ModDiagnostics.LogCaught("TacticalPatches.EndAidPoseGate", ex); }
                    return false;
                }
                Vector3 pos = TacticalCombatManager.SafePos(__instance);
                CoverPoint cp = TacticalCombatManager.GetVanillaCover(__instance);
                bool inCover = cp != null && (cp.Position - pos).sqrMagnitude < 2.6f * 2.6f;
                bool underFire = __instance.Suppression > 0.14f || (__instance.Body != null && Time.time - __instance.Body.LastAttackTime < 4.5f);
                float enemyDist = __instance.Enemy != null ? Vector3.Distance(pos, TacticalCombatManager.SafePos(__instance.Enemy)) : 999f;

                if (!BotPersonalityModel.CanSafelySelfBandage(
                    inCover, underFire, Mathf.Max(__instance.Suppression, st.LastSuppression.Level),
                    __instance.EnemyVisible, enemyDist,
                    __instance.Body != null && __instance.Body.Phase == ActiveRagdollPhase.OnGround,
                    0.25f, in st.Traits))
                {
                    TacticalTelemetry.OpenFieldBandagesBlocked++;
                    try { miBrainEndAid?.Invoke(__instance, null); }
                    catch (Exception ex) { ModDiagnostics.LogCaught("TacticalPatches.EndAidOpenField", ex); }
                    try { miBrainEnter?.Invoke(__instance, new object[] { CombatBrain.Mode.Alert }); }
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
                    float curTrauma = fiTargetTrauma != null ? (float)fiTargetTrauma.GetValue(__instance) : 0f;
                    bool vital = (__instance.LastOrgans & (Organ.Heart | Organ.Aorta | Organ.LeftLung | Organ.RightLung | Organ.Liver | Organ.ThoracicSpine | Organ.LumbarSpine)) != 0;
                    bool isCiv = __instance.Brain == null;
                    var lethal = LethalityModel.EvaluatePenetratingTorsoHit(
                        zone.Region == BodyRegion.Chest,
                        zone.Region == BodyRegion.Pelvis,
                        energy,
                        curTrauma,
                        vital,
                        isCiv);

                    if (lethal.ExtraTrauma > 0f && fiTargetTrauma != null)
                    {
                        fiTargetTrauma.SetValue(__instance, curTrauma + lethal.ExtraTrauma);
                    }
                    if (lethal.ExtraBloodLossMl > 0f && __instance.Vitals != null)
                    {
                        __instance.Vitals.Bleed(lethal.ExtraBloodLossMl);
                    }
                    if (lethal.InstantLethal && miTargetDie != null)
                    {
                        miTargetDie.Invoke(__instance, new object[] { DeathCause.Trauma });
                    }
                    else if (lethal.ForceCollapse && !__instance.Body.Dead && __instance.Phase == ActiveRagdollPhase.Walking && miTargetEnter != null)
                    {
                        miTargetEnter.Invoke(__instance, new object[] { ActiveRagdollPhase.Collapsing });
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
                }

                // Priority 3: Fake-surrender / disarmed bot rushing to snatch a dropped weapon off the floor!
                if (st.AmbushScrambleWeapon != null && !body.Armed && __instance.Captive == CombatBrain.Captivity.None
                    && !st.AmbushScrambleWeapon.Held && !st.AmbushScrambleWeapon.Stowed && miBrainSteer != null)
                {
                    CombatOrders o = body.Orders;
                    o.Active = true;
                    o.Speed = body.RunSpeed * 1.15f;
                    o.Hunch = 0.55f;
                    o.HandsUp = false;
                    o.HandsBehindHead = false;
                    object[] args = new object[] { st.AmbushScrambleWeapon.transform.position, o };
                    miBrainSteer.Invoke(__instance, args);
                    body.Orders = (CombatOrders)args[1];
                    return;
                }

                // Priority 4: Active Tactical Hit Reaction (SprintToCover / DiveProneAndCrawl / PanicFlee!)
                if (Time.time < st.HitReactionUntil && st.HasHitReactionGoal && __instance.Captive == CombatBrain.Captivity.None && miBrainSteer != null)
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
                        object[] args = new object[] { st.HitReactionGoal, o };
                        miBrainSteer.Invoke(__instance, args);
                        body.Orders = (CombatOrders)args[1];
                    }
                    else
                    {
                        st.HasHitReactionGoal = false;
                    }
                }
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
                        RagdollBody rag = __instance.Body;
                        int side = 0;
                        if ((rag.Thighs != null && rag.Thighs.Length > 1 && part == rag.Thighs[1])
                            || (rag.Shins != null && rag.Shins.Length > 1 && part == rag.Shins[1])
                            || (rag.UpperArms != null && rag.UpperArms.Length > 1 && part == rag.UpperArms[1])
                            || (rag.Forearms != null && rag.Forearms.Length > 1 && part == rag.Forearms[1]))
                            side = 1;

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
