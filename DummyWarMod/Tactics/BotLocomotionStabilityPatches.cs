using System;
using System.Runtime.CompilerServices;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Simulation;
using HarmonyLib;
using UnityEngine;

namespace DummyWarMod.Tactics
{
    /// <summary>
    /// Active-ragdoll locomotion stability patches driven by BotLocomotionStabilityModel:
    ///   1. Transient single-leg grace support in ArenaTarget.Balance (stops instant collapse when stance foot flickers airborne)
    ///   2. Near-critical balanceJoint damping & gentle CoM overshoot damping (eliminates "неваляшка" pendulum sway)
    ///   3. Biomechanical yaw rate limits & sharp-turn slowdown in ArenaTarget.Walk (stops 540 deg/s pelvis whip)
    ///   4. Healthy-bot missed-step catch in ArenaTarget.StepFeet (stops false falling on turns while keeping bullet knockdowns crisp)
    ///   5. Universal AI facing hysteresis/deadzone in CombatBrain.Tick (stops left-right head/body twitching in all states)
    /// Zero per-frame GC allocations; yields immediately to hits, stagger, leg injuries, and player control.
    /// </summary>
    public static class BotLocomotionStabilityPatches
    {
        private const float Rad2Deg = 57.2957795f;
        private const float Deg2Rad = 0.0174532925f;

        private sealed class LocomotionRuntime
        {
            public float LastGroundedFixedTime = -10f;
            public Quaternion PrevHeading = Quaternion.identity;
            public bool HasPrevHeading;
        }

        private sealed class FacingRuntime
        {
            public float FilteredYawDeg;
            public bool Initialized;
            public float LastTime = -10f;
        }

        private static readonly ConditionalWeakTable<ArenaTarget, LocomotionRuntime> locoTable =
            new ConditionalWeakTable<ArenaTarget, LocomotionRuntime>();
        private static readonly ConditionalWeakTable<CombatBrain, FacingRuntime> facingTable =
            new ConditionalWeakTable<CombatBrain, FacingRuntime>();

        private static bool Enabled => ModConfig.EnableRagdollPhysicsOverhaul == null || ModConfig.EnableRagdollPhysicsOverhaul.Value;

        private static float SafeLegStrength(ArenaTarget t, int side)
        {
            if (t == null || t.Body == null || side < 0 || side > 1) return 0f;
            HitZone th = t.Body.Thighs != null && t.Body.Thighs.Length > side ? t.Body.Thighs[side] : null;
            HitZone sh = t.Body.Shins != null && t.Body.Shins.Length > side ? t.Body.Shins[side] : null;
            HitZone ft = t.Body.Feet != null && t.Body.Feet.Length > side ? t.Body.Feet[side] : null;
            if (th == null || sh == null || ft == null || th.Severed || sh.Severed || ft.Severed) return 0f;
            return Mathf.Clamp01(Mathf.Min(th.Strength, sh.Strength));
        }

        // 1. Biomechanical yaw rate clamping & sharp-turn velocity slowdown
        [HarmonyPatch(typeof(ArenaTarget), "Walk")]
        private static class Patch_ArenaTarget_Walk_YawLimit
        {
            private static void Prefix(ArenaTarget __instance)
            {
                if (!Enabled || __instance == null || __instance.Played) return;
                if (TacticalReflectionCache.TargetHeadingRef == null) return;
                LocomotionRuntime rt = locoTable.GetOrCreateValue(__instance);
                rt.PrevHeading = TacticalReflectionCache.TargetHeadingRef(__instance);
                rt.HasPrevHeading = true;
            }

            private static void Postfix(ArenaTarget __instance)
            {
                if (!Enabled || __instance == null || __instance.Played) return;
                if (__instance.Phase != ActiveRagdollPhase.Walking) return;
                if (TacticalReflectionCache.TargetHeadingRef == null) return;

                LocomotionRuntime rt = locoTable.GetOrCreateValue(__instance);
                if (!rt.HasPrevHeading) return;

                ref Quaternion heading = ref TacticalReflectionCache.TargetHeadingRef(__instance);
                float prevYaw = rt.PrevHeading.eulerAngles.y;
                float newYaw = heading.eulerAngles.y;
                float deltaYaw = BotLocomotionStabilityModel.DeltaAngleDeg(prevYaw, newYaw);

                bool isStrafing = __instance.Orders.Active && __instance.Orders.Strafe && __instance.Orders.Face;
                bool isMoving = __instance.Orders.Active && __instance.Orders.Move;
                bool isFleeing = __instance.Fleeing;

                float targetAngleError = 0f;
                if (isMoving && __instance.Body != null && __instance.Body.Pelvis != null && __instance.Body.Pelvis.Body != null)
                {
                    Vector3 toMove = __instance.Orders.MoveTo - __instance.Body.Pelvis.Body.position;
                    toMove.y = 0f;
                    if (toMove.sqrMagnitude > 0.04f)
                    {
                        float moveYaw = Mathf.Atan2(toMove.x, toMove.z) * Rad2Deg;
                        targetAngleError = BotLocomotionStabilityModel.DeltaAngleDeg(newYaw, moveYaw);
                    }
                }

                HeadingTurnSpec spec = BotLocomotionStabilityModel.EvaluateHeadingTurnLimit(
                    isStrafing, isMoving, isFleeing, __instance.Played, targetAngleError);

                float maxStep = spec.MaxYawDegPerSec * Mathf.Clamp(Time.fixedDeltaTime, 0.005f, 0.05f);
                if (Mathf.Abs(deltaYaw) > maxStep)
                {
                    float clampedYaw = prevYaw + Mathf.Sign(deltaYaw) * maxStep;
                    heading = Quaternion.Euler(0f, clampedYaw, 0f);
                }

                if (spec.TurnSpeedSlowdown01 < 0.99f && TacticalReflectionCache.TargetRequestedVelRef != null)
                {
                    ref Vector3 req = ref TacticalReflectionCache.TargetRequestedVelRef(__instance);
                    req.x *= spec.TurnSpeedSlowdown01;
                    req.z *= spec.TurnSpeedSlowdown01;
                }
            }
        }

        // 2. Single-leg transient ungrounding grace support + near-critical balanceJoint damping
        [HarmonyPatch(typeof(ArenaTarget), "Balance")]
        private static class Patch_ArenaTarget_Balance_Stability
        {
            private static void Prefix(ArenaTarget __instance, float height, Quaternion orientation, float authority, bool recovering)
            {
                if (!Enabled || __instance == null || __instance.Body == null || __instance.Body.Pelvis == null || __instance.Body.Pelvis.Body == null)
                    return;
                if (TacticalReflectionCache.TargetFootContactRef == null) return;

                bool[] fc = TacticalReflectionCache.TargetFootContactRef(__instance);
                if (fc == null || fc.Length < 2) return;

                LocomotionRuntime rt = locoTable.GetOrCreateValue(__instance);
                float nowFixed = Time.fixedTime;
                if (fc[0] || fc[1])
                {
                    rt.LastGroundedFixedTime = nowFixed;
                    return;
                }

                // Vanilla Balance() immediately returns when !recovering && !footContact[0] && !footContact[1],
                // which drops a stepping bot onto one leg during a 1-3 tick contact flicker!
                if (recovering || TacticalReflectionCache.TargetBalanceJointRef == null || TacticalReflectionCache.TargetBalanceRestRef == null)
                    return;

                bool fallingOrProne = __instance.Prone
                    || __instance.Phase == ActiveRagdollPhase.Falling
                    || __instance.Phase == ActiveRagdollPhase.OnGround
                    || __instance.Phase == ActiveRagdollPhase.Collapsing;
                float sinceGrounded = nowFixed - rt.LastGroundedFixedTime;
                float sinceImpact = RagdollPhysicsOverhaul.GetSecondsSinceImpact(__instance, Time.time);
                float pelvisUpY = __instance.Body.Pelvis.transform.up.y;
                float pelvisHeight = __instance.PelvisHeight;
                float standH = Mathf.Max(0.5f, __instance.StandHeight);

                TransientSupportSpec tr = BotLocomotionStabilityModel.EvaluateTransientSupport(
                    fc[0], fc[1], recovering, fallingOrProne, sinceGrounded, sinceImpact, pelvisUpY, pelvisHeight, standH);
                if (!tr.Active) return;

                ConfigurableJoint bj = TacticalReflectionCache.TargetBalanceJointRef(__instance);
                if (bj == null) return;

                Rigidbody pelRb = __instance.Body.Pelvis.Body;
                float gH = TacticalReflectionCache.TargetGroundHeightRef != null ? TacticalReflectionCache.TargetGroundHeightRef(__instance) : 0f;
                Vector3 comVel = __instance.Body.CenterVelocity();
                float hErr = gH + height - pelRb.position.y;
                float upAccel = Mathf.Clamp(8.338501f + hErr * 64f - comVel.y * 14f, 0f, 22f) * tr.SupportScale01;
                pelRb.AddForce(Vector3.up * (upAccel * __instance.Body.TotalMass * authority), ForceMode.Force);

                Quaternion bRest = TacticalReflectionCache.TargetBalanceRestRef(__instance);
                bj.targetRotation = bRest * Quaternion.Inverse(orientation);
                float driveAuth = authority * Mathf.Lerp(0.55f, 1f, __instance.SupportStrength) * tr.SupportScale01;
                bj.slerpDrive = JointMotor.Build(
                    1800f * 4f,
                    180f * 4f * tr.UprightDamperScale,
                    500f * 4f,
                    driveAuth);
            }

            private static void Postfix(ArenaTarget __instance, float authority, bool recovering)
            {
                if (!Enabled || __instance == null || recovering || __instance.Body == null || __instance.Body.Pelvis == null || __instance.Body.Pelvis.Body == null)
                    return;
                if (TacticalReflectionCache.TargetBalanceJointRef == null || TacticalReflectionCache.TargetFootContactRef == null)
                    return;

                bool[] fc = TacticalReflectionCache.TargetFootContactRef(__instance);
                if (fc == null || fc.Length < 2 || (!fc[0] && !fc[1])) return;

                ConfigurableJoint bj = TacticalReflectionCache.TargetBalanceJointRef(__instance);
                if (bj == null) return;

                Vector3 comVel = __instance.Body.CenterVelocity();
                float horizSpd = Mathf.Sqrt(comVel.x * comVel.x + comVel.z * comVel.z);
                float sinceImpact = RagdollPhysicsOverhaul.GetSecondsSinceImpact(__instance, Time.time);

                BalanceDampingSpec bd = BotLocomotionStabilityModel.EvaluateBalanceDamping(
                    __instance.Played, recovering, authority, sinceImpact, horizSpd, __instance.BalanceError);
                if (!bd.Active) return;

                // ConfigurableJoint.slerpDrive has no getter in this stripped Unity build;
                // rebuild the exact vanilla Balance() drive with boosted near-critical positionDamper.
                Vector3 reqVel = TacticalReflectionCache.TargetRequestedVelRef != null
                    ? TacticalReflectionCache.TargetRequestedVelRef(__instance)
                    : Vector3.zero;
                float reqSpd = Mathf.Sqrt(reqVel.x * reqVel.x + reqVel.z * reqVel.z);
                float spd01 = Mathf.Clamp01(reqSpd / Mathf.Max(1f, __instance.RunSpeed));
                float boost = (__instance.Played ? 1.15f : 1f) * (1f + 0.4f * spd01);
                float runMult = 1f + spd01;
                float driveAuth = authority * Mathf.Lerp(0.55f, 1f, __instance.SupportStrength);
                float spring = 1800f * boost * runMult * 4f;
                float damper = Mathf.Clamp(180f * boost * runMult * 4f * bd.SlerpDamperMult, 0f, 3800f);
                float maxF = 500f * boost * runMult * runMult * 4f;
                bj.slerpDrive = JointMotor.Build(spring, damper, maxF, driveAuth);

                // Gentle horizontal CoM overshoot damping relative to desired velocity (prevents roly-poly back-forth rocking!)
                if (bd.ComOvershootDampGain > 0.05f && TacticalReflectionCache.TargetRequestedVelRef != null)
                {
                    float dvx = reqVel.x - comVel.x;
                    float dvz = reqVel.z - comVel.z;
                    float dSq = dvx * dvx + dvz * dvz;
                    if (dSq > 0.02f && dSq < 9.0f)
                    {
                        float mass = __instance.Body.TotalMass;
                        Vector3 dampForce = Vector3.ClampMagnitude(new Vector3(dvx, 0f, dvz) * bd.ComOvershootDampGain, 4.5f) * mass;
                        __instance.Body.Pelvis.Body.AddForce(dampForce, ForceMode.Force);
                    }
                }
            }
        }

        // 3. Rescue healthy turning bots from false "missed step" collapse onto one leg
        [HarmonyPatch(typeof(ArenaTarget), "StepFeet")]
        private static class Patch_ArenaTarget_StepFeet_Catch
        {
            private static void Prefix(ArenaTarget __instance)
            {
                if (!Enabled || __instance == null || __instance.Played || __instance.Body == null || __instance.Body.Pelvis == null || __instance.Body.Feet == null)
                    return;
                if (TacticalReflectionCache.TargetSwingFootRef == null
                    || TacticalReflectionCache.TargetStepTimeRef == null
                    || TacticalReflectionCache.TargetStepDurationRef == null
                    || TacticalReflectionCache.TargetPlantedRef == null
                    || TacticalReflectionCache.TargetFootGoalsRef == null
                    || TacticalReflectionCache.TargetNextFootRef == null
                    || TacticalReflectionCache.TargetNextStepRef == null
                    || TacticalReflectionCache.TargetAgeRef == null
                    || TacticalReflectionCache.TargetLastCatchRef == null)
                    return;

                ref int swing = ref TacticalReflectionCache.TargetSwingFootRef(__instance);
                if (swing < 0 || swing > 1) return;

                float stepT = TacticalReflectionCache.TargetStepTimeRef(__instance);
                float stepDur = TacticalReflectionCache.TargetStepDurationRef(__instance);
                // Intercept right before vanilla's (stepTime > stepDuration + 0.35f) fall check
                if (stepT <= stepDur + 0.28f) return;

                float sinceImpact = RagdollPhysicsOverhaul.GetSecondsSinceImpact(__instance, Time.time);
                float age = TacticalReflectionCache.TargetAgeRef(__instance);
                float lastCatch = TacticalReflectionCache.TargetLastCatchRef(__instance);
                float upY = __instance.Body.Pelvis.transform.up.y;

                if (!BotLocomotionStabilityModel.ShouldCatchMissedStep(
                        __instance.Played,
                        sinceImpact,
                        SafeLegStrength(__instance, 0),
                        SafeLegStrength(__instance, 1),
                        upY,
                        __instance.BalanceError,
                        age - lastCatch))
                {
                    return;
                }

                HitZone swingHz = __instance.Body.Feet[swing];
                if (swingHz == null || swingHz.Body == null || swingHz.Severed) return;

                Vector3 footPos = swingHz.Body.position;
                float gY = TacticalReflectionCache.TargetGroundAt != null
                    ? TacticalReflectionCache.TargetGroundAt(__instance, footPos)
                    : (TacticalReflectionCache.TargetGroundHeightRef != null ? TacticalReflectionCache.TargetGroundHeightRef(__instance) : footPos.y - 0.07f);
                footPos.y = gY + 0.07f;

                Vector3[] planted = TacticalReflectionCache.TargetPlantedRef(__instance);
                Vector3[] goals = TacticalReflectionCache.TargetFootGoalsRef(__instance);
                if (planted != null && planted.Length > swing) planted[swing] = footPos;
                if (goals != null && goals.Length > swing) goals[swing] = footPos;

                TacticalReflectionCache.TargetFootSlip?.Invoke(__instance, swing, false);
                TacticalReflectionCache.TargetLastCatchRef(__instance) = age;
                TacticalReflectionCache.TargetNextFootRef(__instance) = 1 - swing;
                TacticalReflectionCache.TargetNextStepRef(__instance) = age + 0.02f;
                swing = -1;
            }
        }

        // 4. Universal AI facing deadzone & smooth slew rate across ALL modes (standing, patrol, cover, combat)
        [HarmonyPatch(typeof(CombatBrain), "Tick")]
        private static class Patch_CombatBrain_Tick_SmoothFacing
        {
            private static void Postfix(CombatBrain __instance)
            {
                if (!Enabled || __instance == null || __instance.PlayerControlled || !__instance.Alive) return;
                ArenaTarget target = __instance.Body;
                if (target == null || !target.Orders.Active || !target.Orders.Face || target.Played) return;
                if (target.Body == null || target.Body.Pelvis == null || target.Body.Pelvis.Body == null) return;

                Vector3 here = target.Body.Pelvis.Body.position;
                Vector3 toFace = target.Orders.FaceTo - here;
                toFace.y = 0f;
                float distSq = toFace.x * toFace.x + toFace.z * toFace.z;
                if (distSq < 0.04f) return;

                float desiredYaw = Mathf.Atan2(toFace.x, toFace.z) * Rad2Deg;
                FacingRuntime fr = facingTable.GetOrCreateValue(__instance);
                float now = Time.time;
                if (!fr.Initialized || now - fr.LastTime > 0.75f)
                {
                    fr.FilteredYawDeg = desiredYaw;
                    fr.Initialized = true;
                    fr.LastTime = now;
                    return;
                }

                float dt = Mathf.Clamp(now - fr.LastTime, 0.005f, 0.25f);
                fr.LastTime = now;

                float enemyDist = 999f;
                if (__instance.EnemyVisible && __instance.Enemy != null && __instance.Enemy.Body != null && __instance.Enemy.Body.Body != null && __instance.Enemy.Body.Body.Pelvis != null)
                {
                    Vector3 ep = __instance.Enemy.Body.Body.Pelvis.transform.position - here;
                    enemyDist = Mathf.Sqrt(ep.x * ep.x + ep.z * ep.z);
                }

                float nextYaw = BotLocomotionStabilityModel.EvaluateFacingHysteresis(
                    fr.FilteredYawDeg, desiredYaw, dt, __instance.EnemyVisible, enemyDist, target.Orders.Move);
                fr.FilteredYawDeg = nextYaw;

                float rad = nextYaw * Deg2Rad;
                float len = Mathf.Max(4f, Mathf.Sqrt(distSq));
                CombatOrders o = target.Orders;
                o.FaceTo = new Vector3(here.x + Mathf.Sin(rad) * len, target.Orders.FaceTo.y, here.z + Mathf.Cos(rad) * len);
                target.Orders = o;
            }
        }
    }
}
