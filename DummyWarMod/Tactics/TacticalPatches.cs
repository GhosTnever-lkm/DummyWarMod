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
    public static partial class TacticalPatches
    {
        // =========================================================================
        //  SCRATCH BUFFERS & CACHES (reflection moved to TacticalReflectionCache)
        // =========================================================================
        private static readonly RaycastHit[] scratchFeel = new RaycastHit[1];
        private static readonly RaycastHit[] deserterClearHits = new RaycastHit[16];
        private static CombatBrain activeDeserterShotTarget;
        private static readonly List<CombatBrain> scratchBrains = new List<CombatBrain>(64);
        private static readonly List<CapturePoint> scratchCaptureKeys = new List<CapturePoint>(16);
        private static readonly double MsPerStopwatchTick = 1000.0 / Stopwatch.Frequency;
        private static readonly Func<CombatBrain, CombatBrain, bool> crowdedFilter = (other, self) =>
            other != null && other != self && other.Body != null && other.Body.Body != null
            && (other.Alive || other.Body.Phase == ActiveRagdollPhase.OnGround);


        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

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

                // Priority 2.5: Human Surrender Hesitation Standoff (weapon lowered, shaking, backing off — NOT shooting!)
                if (st.SurrenderStage == SurrenderPhase.Hesitating && __instance.Captive == CombatBrain.Captivity.None)
                {
                    CombatOrders o = body.Orders;
                    o.Active = true;
                    o.Carry = RifleCarry.Loose;
                    o.Crouch = 0.28f;
                    o.Hunch = 0.34f;
                    o.HandsUp = false;
                    o.HandsBehindHead = false;
                    o.Prone = false;
                    Vector3 threatPos = (st.HesitationConfronter != null && st.HesitationConfronter.Alive)
                        ? TacticalCombatManager.SafePos(st.HesitationConfronter)
                        : (__instance.Enemy != null ? TacticalCombatManager.PerceivedEnemyPos(__instance) : TacticalCombatManager.SafePos(__instance) + __instance.transform.forward * 4f);
                    o.Face = true;
                    o.FaceTo = threatPos;
                    Vector3 away = Flat(TacticalCombatManager.SafePos(__instance) - threatPos);
                    if (away.sqrMagnitude > 0.1f && away.sqrMagnitude < 5.5f * 5.5f && TacticalReflectionCache.BrainSteer != null)
                    {
                        o.Speed = body.WalkSpeed * 0.55f;
                        TacticalReflectionCache.BrainSteer(__instance, TacticalCombatManager.SafePos(__instance) + away.normalized * 2.0f, ref o);
                    }
                    else
                    {
                        o.Move = false;
                    }
                    body.Orders = o;
                    return;
                }

                // Cease fire grace window: humane AI soldiers hold fire when target is actively dropping weapon to surrender!
                if (__instance.Enemy != null && __instance.Enemy.Alive && !__instance.PlayerControlled
                    && st.Traits.Archetype != BotArchetype.Fanatic && st.Traits.Archetype != BotArchetype.Vengeful)
                {
                    SoldierTacticalState enemySt = mgr.GetState(__instance.Enemy);
                    if (enemySt != null && enemySt.Perfidy != PerfidyState.AmbushTriggered
                        && (Time.time < enemySt.SurrenderGraceUntil || enemySt.SurrenderStage == SurrenderPhase.DroppingWeapon))
                    {
                        CombatOrders o = body.Orders;
                        o.Active = true;
                        o.Move = false;
                        o.Face = true;
                        o.FaceTo = TacticalCombatManager.PerceivedEnemyPos(__instance);
                        o.Carry = RifleCarry.Aim;
                        body.Orders = o;
                        return;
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

        [HarmonyPatch(typeof(ArenaTarget), "Die", new[] { typeof(DeathCause) })]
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
    }
}
