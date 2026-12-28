using System;
using System.Collections.Generic;
using System.Diagnostics;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Civilians;
using DummyWarMod.Diagnostics;
using DummyWarMod.Optimization;
using DummyWarMod.Simulation;
using DummyWarMod.Weapons;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace DummyWarMod.Tactics
{
    public static partial class TacticalPatches
    {
        // =========================================================================
        //  5. NAVIGATION, PATHFINDING, SPATIAL-GRID AVOIDANCE / CROWDED / HEARSHOT
        // =========================================================================
        [HarmonyPatch(typeof(CombatBrain), "NextCorner")]
        private static class Patch_CombatBrain_NextCorner
        {
            private static bool TryResolveNavigationGoalOverride(CombatBrain brain, SoldierTacticalState st, Vector3 here, out Vector3 overrideGoal)
            {
                overrideGoal = default;
                if (st == null) return false;

                // Priority 1: temporary anti-stuck detour always wins
                if (Time.time < st.DetourUntil)
                {
                    overrideGoal = st.ActiveDetourTarget;
                    return true;
                }

                if (brain.PlayerControlled || !brain.Alive || brain.Captive != CombatBrain.Captivity.None)
                    return false;
                if (brain.Current == CombatBrain.Mode.Panic)
                    return TryGetPanicGoal(brain, st, here, out overrideGoal);
                if (st.LastMorale.State == MoraleState.Panicked)
                    return false;

                // Never hijack medic/CASEVAC, escort, down or surrender movement
                CombatBrain.Mode mode = brain.Current;
                if (mode != CombatBrain.Mode.Advance && mode != CombatBrain.Mode.Fight && mode != CombatBrain.Mode.Alert)
                    return false;
                if (brain.EscortOf != null)
                    return false;
                if (TacticalReflectionCache.BrainDraggingRef != null && TacticalReflectionCache.BrainDraggingRef(brain) != null)
                    return false;

                // Priority 2: active hit reaction cover sprint/crawl
                if (Time.time < st.HitReactionUntil && st.HasHitReactionGoal)
                {
                    if (Flat(st.HitReactionGoal - here).sqrMagnitude > 2.25f)
                    {
                        overrideGoal = st.HitReactionGoal;
                        return true;
                    }
                    return false;
                }

                // Priority 3: controlled fighting withdrawal (prevents Objective <-> WithdrawGoal ping-pong)
                if (st.LastDecision.Intent == TacticalIntent.TacticalWithdraw
                    && st.HasWithdrawGoal && Time.time < st.WithdrawGoalUntil)
                {
                    if (Flat(st.WithdrawGoal - here).sqrMagnitude > 4.0f)
                    {
                        overrideGoal = st.WithdrawGoal;
                        return true;
                    }
                    return false;
                }

                // Priority 3.5: active player tactical squad order (FollowMe / HoldSector / FlankPoint)
                if (st.HasActivePlayerOrder && st.ActivePlayerOrderKind != PlayerSquadOrderKind.SuppressPoint)
                {
                    float stopSq = st.ActivePlayerOrderKind == PlayerSquadOrderKind.HoldSector ? 9.0f : 4.84f;
                    if (Flat(st.PlayerOrderGoal - here).sqrMagnitude > stopSq)
                    {
                        overrideGoal = st.PlayerOrderGoal;
                        return true;
                    }
                    return false;
                }

                // Priority 4: coordinated squad flank waypoint during Advance, Alert, or mid-range Fight (prevents static standoffs!)
                if (ModConfig.EnableTacticalCoordination.Value
                    && (mode == CombatBrain.Mode.Advance || mode == CombatBrain.Mode.Alert || (mode == CombatBrain.Mode.Fight && brain.Suppression < 0.45f))
                    && st.HasFlankWaypoint
                    && (st.Role == FireteamRole.FlankLeft || st.Role == FireteamRole.FlankRight)
                    && brain.Suppression < 0.65f)
                {
                    bool closeVisibleEnemy = brain.EnemyVisible && brain.Enemy != null
                        && Flat(TacticalCombatManager.PerceivedEnemyPos(brain) - here).sqrMagnitude < (mode == CombatBrain.Mode.Fight ? 144f : 90.25f);
                    if (!closeVisibleEnemy)
                    {
                        float wpDist = Flat(st.FlankWaypoint - here).magnitude;
                        float arriveDist = wpDist < 16f ? 2.6f : 4.5f;
                        if (wpDist > arriveDist)
                        {
                            overrideGoal = st.FlankWaypoint;
                            return true;
                        }
                    }
                }

                return false;
            }

            private static bool Prefix(CombatBrain __instance, Vector3 goal, ref Vector3 __result)
            {
                if (!ModConfig.EnableAntiStuckAndNavFixes.Value || __instance == null) return true;

                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                SoldierTacticalState st = mgr != null ? mgr.GetState(__instance) : null;
                Vector3 here = TacticalCombatManager.SafePos(__instance);

                // Resolve tactical navigation overrides BEFORE path diffing so vanilla Advance/Fight
                // and our Postfix hooks never ping-pong goal <-> dest and trigger double NavMesh.CalculatePath!
                if (TryResolveNavigationGoalOverride(__instance, st, here, out Vector3 overriddenGoal))
                {
                    goal = overriddenGoal;
                }
                if (float.IsNaN(goal.x)||float.IsNaN(goal.y)||float.IsNaN(goal.z)||float.IsInfinity(goal.x)||float.IsInfinity(goal.y)||float.IsInfinity(goal.z)) { __result = here; return false; }

                if (TacticalReflectionCache.BrainHasDestRef == null || TacticalReflectionCache.BrainDestRef == null
                    || TacticalReflectionCache.BrainNextPathRef == null || TacticalReflectionCache.BrainLastPathAtRef == null
                    || TacticalReflectionCache.BrainCornerCountRef == null || TacticalReflectionCache.BrainCornerRef == null
                    || TacticalReflectionCache.BrainCornersRef == null || TacticalReflectionCache.BrainPathStepFrameStaticRef == null
                    || TacticalReflectionCache.BrainPathsThisStepStaticRef == null || TacticalReflectionCache.BrainPathRef == null)
                {
                    return true;
                }

                // He already found out there is no way there: hold instead of running on the spot, and drop such orders.
                if (st != null && st.Nav != null && !__instance.PlayerControlled && st.Nav.IsUnreachable(goal))
                {
                    if (st.HasFlankWaypoint && Flat(st.FlankWaypoint - goal).sqrMagnitude < 4f) st.HasFlankWaypoint = false;
                    if (st.HasWithdrawGoal && Flat(st.WithdrawGoal - goal).sqrMagnitude < 4f) st.HasWithdrawGoal = false;
                    if (Flat(st.PanicGoal - goal).sqrMagnitude < 4f) st.PanicGoalUntil = -100f;
                    __result = here;
                    return false;
                }

                bool hasDest = TacticalReflectionCache.BrainHasDestRef(__instance);
                Vector3 dest = TacticalReflectionCache.BrainDestRef(__instance);
                float nextPath = TacticalReflectionCache.BrainNextPathRef(__instance);
                float lastPathAt = TacticalReflectionCache.BrainLastPathAtRef(__instance);
                int cornerCount = TacticalReflectionCache.BrainCornerCountRef(__instance);
                int corner = TacticalReflectionCache.BrainCornerRef(__instance);
                Vector3[] corners = TacticalReflectionCache.BrainCornersRef(__instance);

                // Track order completion cleanly for telemetry (anti-ping-pong 0.35s hysteresis)
                if (st != null)
                {
                    if (!st.HasTrackedOrder || ((goal - st.TrackedOrderGoal).sqrMagnitude > 25f && Time.time >= lastPathAt + 0.35f))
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
                BotTerrainNavigator nav = st != null && !__instance.PlayerControlled ? st.Nav : null;
                nav?.LookAround(__instance, here);
                // End of the known leg: look again and choose the next one.
                bool legDone = nav != null && nav.Partial && corners != null && cornerCount > 1
                    && (corner >= cornerCount - 1 || (corner == cornerCount - 2 && Flat(corners[corner] - here).magnitude < 1.4f));
                float refreshMax = flatDist < 15f ? 1.1f : (flatDist < 50f ? 2.2f : 4.0f);
                float refreshMin = flatDist < 15f ? 0.35f : (flatDist < 50f ? 1.1f : 2.6f);
                bool needReplan = !hasDest
                    || (legDone && Time.time >= lastPathAt + 0.2f)
                    || (goalDeltaSq > 25f && Time.time >= lastPathAt + 0.28f)
                    || Time.time >= nextPath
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

                if (needReplan && hasDest && cornerCount > 1 && nav != null && BotTerrainNavigator.FrameBusy) needReplan = false;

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
                    if (nav != null)
                    {
                        pCount++;
                        cornerCount = nav.NextLeg(here, goal, corners, st.StuckEscalation >= 2);
                        corner = cornerCount > 1 ? 1 : 0;
                    }
                    bool gotStart = nav == null & NavMesh.SamplePosition(here, out NavMeshHit hitStart, 5.0f, -1);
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

                if (cornerCount == 0 || corners == null)
                {
                    __result = nav != null && flatDist > 6f && !hasDest ? here : goal;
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

        // Standing on the goal is arrival, not running on the spot.
        [HarmonyPatch(typeof(CombatBrain), "Steer")]
        private static class Patch_CombatBrain_Steer
        {
            private static void Postfix(CombatBrain __instance, ref CombatOrders orders)
            {
                if (!ModConfig.EnableAntiStuckAndNavFixes.Value || __instance == null || __instance.PlayerControlled || !orders.Move) return;
                if (Flat(orders.MoveTo - TacticalCombatManager.SafePos(__instance)).sqrMagnitude < 0.3f * 0.3f) orders.Move = false;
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
                if (st == null) return true;
                // Apply medical & skeletal bone-fracture mobility penalty + sprint prohibition on shattered knee/lung!
                if (ModConfig.EnableMedicalOverhaul.Value && st.LastMedical.MobilityMultiplier < 0.99f)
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
                if (dist < 0.05f || float.IsNaN(dist) || float.IsInfinity(dist)) return false;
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
                    try
                    {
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
                            if (other.Body.Body.Pelvis == null || other.Body.Body.Pelvis.Body == null) continue;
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
                            float desiredSign = Vector3.Dot(side, away) < 0f ? -1f : 1f;
                            float commitRem = st.AvoidCommitUntil - Time.time;
                            float chosenSign = BotLocomotionStabilityModel.EvaluateAvoidSideCommit(desiredSign, st.AvoidCommitSide, commitRem);
                            if (commitRem <= 0f && Mathf.Abs(chosenSign) > 0.5f)
                            {
                                st.AvoidCommitSide = chosenSign;
                                st.AvoidCommitUntil = Time.time + BotLocomotionStabilityModel.AvoidSideCommitDurationSec;
                            }
                            side *= chosenSign >= 0f ? 1f : -1f;
                            steer += (away * 0.45f + side * 0.9f) * w;
                        }
                        }
                    }
                    finally
                    {
                        scratchBrains.Clear();
                    }

                    // Obstacle feelers (skip for ultra-far LOD soldiers to save PhysX raycasts!)
                    if (st.Lod.Tier < PhysicsLodTier.UltraFarMinimal && target.Body.Feet != null && target.Body.Feet.Length > 0 && target.Body.Feet[0] != null && target.Body.Feet[0].Body != null)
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

        // Cover posts are measured on the plan, so a man told to hold an upper floor could pick a post on another one.
        [HarmonyPatch(typeof(CombatBrain), "FindPost")]
        private static class Patch_CombatBrain_FindPost
        {
            private static void Postfix(CombatBrain __instance, ref CoverPoint __result)
            {
                if (__result != null && __instance.HoldRadius > 0f && Mathf.Abs(__result.Position.y - __instance.HomeBase.y) > 1.8f) __result = null;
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

                // Cover he has never seen does not exist for him.
                if (!__instance.PlayerControlled)
                {
                    SoldierTacticalState own = mgr.GetState(__instance);
                    if (own != null && own.Nav != null && (own.Nav.IsUnreachable(c.Position) || !own.Nav.Knows(__instance, c.Position))) { __result = true; return false; }
                }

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
                if (float.IsNaN(at.x)||float.IsNaN(at.y)||float.IsNaN(at.z)||float.IsInfinity(at.x)||float.IsInfinity(at.y)||float.IsInfinity(at.z)) return false;
                CivilianManager.Instance?.BroadcastDanger(at, 1.0f);
                if (!ModConfig.EnableAntiStuckAndNavFixes.Value) return true;
                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                if (mgr == null || mgr.SoldierGrid.Count == 0) return true;

                // In large battles, rate-limit shot-hearing broadcasts slightly while keeping close reaction instant
                bool suppressed = shooter != null && shooter.Rifle != null && shooter.Rifle.Def != null && shooter.Rifle.Def.Suppressed;
                float radius = suppressed ? 45f : (Time.time - lastFullHearAt < 0.08f ? 42f : 140f);
                if (radius > 100f) lastFullHearAt = Time.time;

                CombatBrain shooterBrain = shooter != null ? shooter.Brain : null;
                if (shooterBrain != null)
                {
                    SoldierTacticalState shooterSt = mgr.GetState(shooterBrain);
                    if (shooterSt != null)
                    {
                        shooterSt.MuzzleFlashUntil = Time.time + (suppressed ? 0.50f : 1.75f);
                    }
                }
                mgr.SoldierGrid.QueryRadius(at.x, at.z, radius, scratchBrains);
                try
                {
                    for (int i = 0; i < scratchBrains.Count; i++)
                {
                    CombatBrain item = scratchBrains[i];
                    if (item == null || !item.Alive) continue;
                    if (shooterBrain != null && (shooterBrain == item || shooterBrain.Team == item.Team)) continue;

                    float d = Vector3.Distance(at, TacticalCombatManager.SafePos(item));
                    SoldierTacticalState itemSt = mgr.GetState(item);
                    float hearMult = (itemSt != null && itemSt.Skills.HearingRadiusMult > 0.1f) ? itemSt.Skills.HearingRadiusMult : 1.0f;
                    if (d > item.HearingRange * hearMult * (suppressed ? 0.2f : 1f)) continue;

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
                }
                finally
                {
                    scratchBrains.Clear();
                }
                return false;
            }
        }

        // Low-light Dusk/Night visibility (IDEA-002G) + Far-LOD Simplified Vision (1 raycast instead of 3!)
        [HarmonyPatch(typeof(CombatBrain), "CanSee")]
        private static class Patch_CombatBrain_CanSee
        {
            private const float BaseDaySightRangeM = 110f;

            private static bool Prefix(CombatBrain __instance, Vector3 eye, CombatBrain other, ref bool __result)
            {
                if (__instance == null || other == null) return true;
                TacticalCombatManager mgr = TacticalCombatManager.Instance;

                // Flashbang ("Zarya-2") temporary blindness cutoff beyond point-blank 2.6m
                if (mgr != null && !__instance.PlayerControlled)
                {
                    SoldierTacticalState viewerSt = mgr.GetState(__instance);
                    if (viewerSt != null && Time.time < viewerSt.BlindedUntil)
                    {
                        if ((TacticalCombatManager.SafePos(other) - eye).sqrMagnitude > 2.6f * 2.6f)
                        {
                            __result = false;
                            return false;
                        }
                    }
                }

                // Tactical smoke concealment: bots cannot see or snipe through dense smoke clouds
                if (!__instance.PlayerControlled && SmokeConcealmentSystem.Instance != null && SmokeConcealmentSystem.Instance.ActiveSmokeCount > 0)
                {
                    Vector3 targetPos = TacticalCombatManager.SafePos(other) + Vector3.up * 0.9f;
                    if (SmokeConcealmentSystem.Instance.IsSightBlockedBySmoke(eye, targetPos, viewerHasThermal: false))
                    {
                        __result = false;
                        return false;
                    }
                }

                int lightingMode = ModConfig.LightingMode.Value;
                if (other.Body != null && !__instance.PlayerControlled)
                {
                    SoldierTacticalState viewerSightSt = mgr != null ? mgr.GetState(__instance) : null;
                    float sightMult = (viewerSightSt != null && viewerSightSt.Skills.SightRangeMult > 0.1f) ? viewerSightSt.Skills.SightRangeMult : 1.0f;
                    float visMult = 1.0f;
                    if (lightingMode > 0)
                    {
                        bool targetFlashlight = TacticalModules.HasAnyActiveFlashlight && TacticalModules.IsFlashlightOn(other.Body);
                        SoldierTacticalState otherSt = mgr != null ? mgr.GetState(other) : null;
                        bool targetMuzzleFlash = otherSt != null && Time.time < otherSt.MuzzleFlashUntil;
                        visMult = MapOptModel.EvaluateLightingVisibilityMultiplier(
                            lightingMode, targetFlashlight, targetMuzzleFlash, viewerHasNvgOrThermal: false);
                    }
                    float maxRange = BaseDaySightRangeM * visMult * sightMult;
                    if ((TacticalCombatManager.SafePos(other) - eye).sqrMagnitude > maxRange * maxRange)
                    {
                        __result = false;
                        return false;
                    }
                }

                if (!ModConfig.EnablePhysicsAiLod.Value || mgr == null || TacticalReflectionCache.BrainClear == null) return true;

                SoldierTacticalState st = mgr.GetState(__instance);
                if (st == null || !st.Lod.SimplifiedVision) return true;

                if (other.Body == null || other.Body.Body == null || other.Body.Body.Chest == null || other.Body.Body.Chest.Body == null)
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
                    ? TacticalCombatManager.PerceivedEnemyPos(__instance)
                    : (TacticalReflectionCache.BrainEnemyLastSeenRef != null ? TacticalReflectionCache.BrainEnemyLastSeenRef(__instance) : orders.FaceTo);
                float enemyDist = Flat(threatPos - here).magnitude;

                CoverPoint cp = TacticalCombatManager.GetVanillaCover(__instance);
                bool atCover = __instance.AtCover || (cp != null && Flat(cp.Position - here).sqrMagnitude < 2.2f * 2.2f);
                bool pinnedProne = st.LastSuppression.Posture == SuppressionPosture.PinnedProne;

                // Player squad tactical order enforcement during Fight
                if (st.HasActivePlayerOrder)
                {
                    if (st.ActivePlayerOrderKind == PlayerSquadOrderKind.SuppressPoint)
                    {
                        if (!pinnedProne) orders.Crouch = Mathf.Max(orders.Crouch, 0.58f);
                        if (atCover) orders.Move = false;
                        orders.Face = true;
                        orders.FaceTo = (__instance.EnemyVisible && __instance.Enemy != null) ? threatPos : st.PlayerOrderAimPoint;
                        if (body.Armed) orders.Carry = RifleCarry.Aim;
                        return;
                    }
                    if (st.ActivePlayerOrderKind == PlayerSquadOrderKind.HoldSector)
                    {
                        if (Flat(st.PlayerOrderGoal - here).sqrMagnitude <= 10.24f)
                        {
                            orders.Move = false;
                            if (!pinnedProne) orders.Crouch = Mathf.Max(orders.Crouch, 0.52f);
                            orders.Face = true;
                            orders.FaceTo = (__instance.EnemyVisible && __instance.Enemy != null) ? threatPos : st.PlayerOrderAimPoint;
                            if (body.Armed) orders.Carry = RifleCarry.Aim;
                            return;
                        }
                    }
                }

                switch (dec.Intent)
                {
                    case TacticalIntent.AggressivePush:
                    case TacticalIntent.FightToTheDeath:
                    {
                        bool enemyWeak = __instance.Enemy != null && __instance.EnemyVisible && (__instance.Enemy.Suppression > 0.50f || __instance.Enemy.Reloading || __instance.Enemy.Severity > 0.40f);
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
                                bool alreadySteeredToGoal = orders.Move
                                    && TacticalReflectionCache.BrainHasDestRef != null
                                    && TacticalReflectionCache.BrainDestRef != null
                                    && TacticalReflectionCache.BrainHasDestRef(__instance)
                                    && (TacticalReflectionCache.BrainDestRef(__instance) - st.WithdrawGoal).sqrMagnitude < 1.0f;
                                if (!alreadySteeredToGoal)
                                {
                                    TacticalReflectionCache.BrainSteer(__instance, st.WithdrawGoal, ref orders);
                                }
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
                            ? TacticalCombatManager.PerceivedEnemyPos(__instance)
                            : (TacticalReflectionCache.BrainEnemyLastSeenRef != null ? TacticalReflectionCache.BrainEnemyLastSeenRef(__instance) : orders.FaceTo);
                        if (body != null) orders.Speed = body.RunSpeed * Mathf.Clamp(speedMult, 0.95f, 1.15f);
                        bool alreadySteeredToGoal = orders.Move
                            && TacticalReflectionCache.BrainHasDestRef != null
                            && TacticalReflectionCache.BrainDestRef != null
                            && TacticalReflectionCache.BrainHasDestRef(__instance)
                            && (TacticalReflectionCache.BrainDestRef(__instance) - st.WithdrawGoal).sqrMagnitude < 1.0f;
                        if (!alreadySteeredToGoal)
                        {
                            TacticalReflectionCache.BrainSteer(__instance, st.WithdrawGoal, ref orders);
                        }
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

                // 1.5 Player squad tactical order enforcement during Advance (IDEA-001)
                if (st.HasActivePlayerOrder)
                {
                    if (st.ActivePlayerOrderKind == PlayerSquadOrderKind.SuppressPoint)
                    {
                        orders.Move = false;
                        orders.Crouch = Mathf.Max(orders.Crouch, 0.58f);
                        orders.Face = true;
                        orders.FaceTo = st.PlayerOrderAimPoint;
                        if (body != null && body.Armed) orders.Carry = RifleCarry.Aim;
                        return;
                    }
                    float orderDistSq = Flat(st.PlayerOrderGoal - here).sqrMagnitude;
                    if (st.ActivePlayerOrderKind == PlayerSquadOrderKind.HoldSector && orderDistSq <= 10.24f)
                    {
                        orders.Move = false;
                        orders.Crouch = Mathf.Max(orders.Crouch, 0.52f);
                        orders.Face = true;
                        orders.FaceTo = st.PlayerOrderAimPoint;
                        if (body != null && body.Armed) orders.Carry = RifleCarry.Aim;
                        return;
                    }
                    if (orderDistSq > 5.76f && TacticalReflectionCache.BrainSteer != null)
                    {
                        bool alreadySteered = orders.Move
                            && TacticalReflectionCache.BrainHasDestRef != null
                            && TacticalReflectionCache.BrainDestRef != null
                            && TacticalReflectionCache.BrainHasDestRef(__instance)
                            && (TacticalReflectionCache.BrainDestRef(__instance) - st.PlayerOrderGoal).sqrMagnitude < 1.0f;
                        if (!alreadySteered)
                        {
                            TacticalReflectionCache.BrainSteer(__instance, st.PlayerOrderGoal, ref orders);
                        }
                        return;
                    }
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
                        ? TacticalCombatManager.PerceivedEnemyPos(__instance)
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

                // 3. SuppressForSquad & Bounding Overwatch ("перекаты"): covering element steadies in cover while bounding element moves!
                bool holdingOverwatchBound = st.BoundingPhase == BoundingOverwatchPhase.HoldAndCover
                    && atCover && enemyKnown && !__instance.Storming && !st.HasActivePlayerOrder
                    && dec.Intent != TacticalIntent.AggressivePush && dec.Intent != TacticalIntent.FightToTheDeath;
                if (holdingOverwatchBound)
                {
                    Vector3 threatPos = (__instance.Enemy != null && __instance.Enemy.Alive)
                        ? TacticalCombatManager.PerceivedEnemyPos(__instance)
                        : (TacticalReflectionCache.BrainEnemyLastSeenRef != null ? TacticalReflectionCache.BrainEnemyLastSeenRef(__instance) : orders.FaceTo);
                    orders.Move = false;
                    orders.Crouch = Mathf.Max(orders.Crouch, 0.56f);
                    orders.Face = true;
                    orders.FaceTo = threatPos;
                    if (body != null && body.Armed) orders.Carry = RifleCarry.Aim;
                    return;
                }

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
                    && !(__instance.EnemyVisible && __instance.Enemy != null && Flat(TacticalCombatManager.PerceivedEnemyPos(__instance) - here).magnitude < 9.5f)
                    && TacticalReflectionCache.BrainSteer != null)
                {
                    float wpDist = Flat(st.FlankWaypoint - here).magnitude;
                    float arriveDist = wpDist < 16f ? 2.8f : 5.0f;
                    if (wpDist > arriveDist)
                    {
                        bool alreadySteeredToWp = orders.Move
                            && TacticalReflectionCache.BrainHasDestRef != null
                            && TacticalReflectionCache.BrainDestRef != null
                            && TacticalReflectionCache.BrainHasDestRef(__instance)
                            && (TacticalReflectionCache.BrainDestRef(__instance) - st.FlankWaypoint).sqrMagnitude < 1.0f;
                        if (!alreadySteeredToWp)
                        {
                            TacticalReflectionCache.BrainSteer(__instance, st.FlankWaypoint, ref orders);
                        }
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
                if (st == null) return;
                Vector3 pt = p.transform.position;

                // Push attackers strictly INSIDE capture zone using golden-angle interior slots (fixes stalling outside ring!)
                if (!defend && p.Owner != b.Team)
                {
                    Vector3 here = TacticalCombatManager.SafePos(b);
                    float d = Flat(pt - here).magnitude;
                    if (!float.IsNaN(d) && !float.IsInfinity(d) && d < p.Radius * 2.4f && d > p.Radius * 0.5f)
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
                try
                {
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
                finally
                {
                    scratchCaptureKeys.Clear();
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
    }
}
