using System;
using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using HarmonyLib;
using UnityEngine;

namespace DummyWarMod.Tactics
{
    /// <summary>
    /// Block 4 — Ragdoll & Character Physics Stabilization Overhaul.
    /// Tunes RagdollBody mass distribution & CoM, compliant SoftJointLimitSpring, joint projection,
    /// living standing anti-sway damping (eliminating wind-like pendulum oscillation without dulling hits),
    /// and progressive passive-ligament corpse settling (natural resting poses without concrete over-damping).
    /// Zero per-frame GC allocations; respects Intel UHD / 8 GB RAM solver budgets.
    /// </summary>
    public static class RagdollPhysicsOverhaul
    {
        private const int MaxTrackedImpactIds = 320;
        private static readonly Dictionary<int, float> lastImpactTimes = new Dictionary<int, float>(MaxTrackedImpactIds);
        private static readonly List<int> pruneKeys = new List<int>(64);

        private static readonly System.Reflection.FieldInfo fiRequestedVelocity =
            AccessTools.Field(typeof(ArenaTarget), "requestedVelocity");
        private static readonly System.Reflection.FieldInfo fiStagger =
            AccessTools.Field(typeof(ArenaTarget), "stagger");
        private static readonly System.Reflection.FieldInfo fiPassive =
            AccessTools.Field(typeof(ArenaTarget), "passive");

        private static readonly AccessTools.FieldRef<ArenaTarget, Vector3> reqVelRef =
            fiRequestedVelocity != null && fiRequestedVelocity.FieldType == typeof(Vector3)
                ? AccessTools.FieldRefAccess<ArenaTarget, Vector3>(fiRequestedVelocity)
                : null;
        private static readonly AccessTools.FieldRef<ArenaTarget, Vector3> staggerRef =
            fiStagger != null && fiStagger.FieldType == typeof(Vector3)
                ? AccessTools.FieldRefAccess<ArenaTarget, Vector3>(fiStagger)
                : null;
        private static readonly AccessTools.FieldRef<ArenaTarget, bool> passiveRef =
            fiPassive != null && fiPassive.FieldType == typeof(bool)
                ? AccessTools.FieldRefAccess<ArenaTarget, bool>(fiPassive)
                : null;

        private static readonly System.Reflection.PropertyInfo piTotalMass =
            AccessTools.Property(typeof(RagdollBody), nameof(RagdollBody.TotalMass));
        private static readonly System.Reflection.MethodInfo miSetTotalMass =
            piTotalMass != null ? piTotalMass.GetSetMethod(true) : null;

        private static readonly System.Reflection.FieldInfo fiBodyContact = AccessTools.Field(typeof(RagdollBody), "bodyContactMaterial");
        private static int fixedStepCounter;
        private static float lastFixedTime = -1f;

        public static void ResetSceneState()
        {
            lastImpactTimes.Clear();
            pruneKeys.Clear();
            fixedStepCounter = 0;
            lastFixedTime = -1f;
        }

        public static void RecordDisturbance(ArenaTarget target)
        {
            if (target == null) return;
            float now = Time.time;
            if (lastImpactTimes.Count >= MaxTrackedImpactIds)
            {
                pruneKeys.Clear();
                float cutoff = now - 30f;
                foreach (var kv in lastImpactTimes)
                {
                    if (kv.Value < cutoff) pruneKeys.Add(kv.Key);
                }
                for (int i = 0; i < pruneKeys.Count; i++)
                {
                    lastImpactTimes.Remove(pruneKeys[i]);
                }
                if (lastImpactTimes.Count >= MaxTrackedImpactIds)
                {
                    lastImpactTimes.Clear();
                }
            }
            lastImpactTimes[target.GetInstanceID()] = now;
        }

        public static float GetSecondsSinceImpact(ArenaTarget target, float now)
        {
            return target != null ? GetSecondsSinceImpact(target.GetInstanceID(), now) : 999f;
        }

        private static float GetSecondsSinceImpact(int targetId, float now)
        {
            if (lastImpactTimes.TryGetValue(targetId, out float t))
            {
                float dt = now - t;
                return dt >= 0f ? dt : 0f;
            }
            return 999f;
        }

        private static RagdollSegmentKind MapKind(BodyRegion region)
        {
            switch (region)
            {
                case BodyRegion.Head: return RagdollSegmentKind.Head;
                case BodyRegion.Chest: return RagdollSegmentKind.Chest;
                case BodyRegion.Pelvis: return RagdollSegmentKind.Pelvis;
                case BodyRegion.UpperArm: return RagdollSegmentKind.UpperArm;
                case BodyRegion.Forearm: return RagdollSegmentKind.Forearm;
                case BodyRegion.Hand: return RagdollSegmentKind.Hand;
                case BodyRegion.Thigh: return RagdollSegmentKind.Thigh;
                case BodyRegion.Shin: return RagdollSegmentKind.Shin;
                case BodyRegion.Foot: return RagdollSegmentKind.Foot;
                default: return RagdollSegmentKind.Chest;
            }
        }

        public static void ApplyToRagdoll(RagdollBody rag)
        {
            if (rag == null || rag.Parts == null || rag.Parts.Count == 0) return;

            // Cloth and kit on dirt or concrete: a body stays where it fell instead of gliding.
            if (fiBodyContact != null && fiBodyContact.GetValue(null) is PhysicMaterial cloth)
            {
                cloth.staticFriction = 0.62f;
                cloth.dynamicFriction = 0.52f;
            }

            float totalMass = 0f;
            var parts = rag.Parts;
            for (int i = 0; i < parts.Count; i++)
            {
                HitZone hz = parts[i];
                if (hz == null) continue;
                SegmentPhysicsSpec spec = RagdollPhysicsModel.GetSegmentSpec(MapKind(hz.Region));

                Rigidbody rb = hz.Body;
                if (rb != null)
                {
                    rb.mass = spec.MassKg;
                    rb.drag = spec.LivingLinearDrag;
                    rb.angularDrag = spec.LivingAngularDrag;
                    rb.maxAngularVelocity = spec.MaxAngularVelocity;
                    rb.maxDepenetrationVelocity = spec.MaxDepenetrationVelocity;
                    rb.sleepThreshold = spec.BaseSleepThreshold;
                    rb.solverIterations = RagdollPhysicsModel.MinLivingSolverIterations;
                    rb.solverVelocityIterations = RagdollPhysicsModel.MinLivingSolverVelocityIterations;
                    totalMass += spec.MassKg;
                }

                ConfigurableJoint j = hz.Joint;
                if (j != null)
                {
                    j.projectionMode = JointProjectionMode.PositionAndRotation;
                    j.projectionDistance = spec.ProjectionDistance;
                    j.projectionAngle = spec.ProjectionAngle;
                }
            }

            if (totalMass > 10f && miSetTotalMass != null)
            {
                try
                {
                    miSetTotalMass.Invoke(rag, new object[] { totalMass });
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught("RagdollPhysicsOverhaul.SetTotalMass", ex);
                }
            }
        }

        [HarmonyPatch(typeof(RagdollBody), nameof(RagdollBody.Create), new[] { typeof(Vector3), typeof(Quaternion), typeof(PhysicMaterial) })]
        private static class Patch_RagdollBody_Create
        {
            private static void Postfix(RagdollBody __result)
            {
                if (ModConfig.EnableRagdollPhysicsOverhaul == null || !ModConfig.EnableRagdollPhysicsOverhaul.Value)
                    return;
                if (__result == null) return;
                try
                {
                    ApplyToRagdoll(__result);
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught("RagdollPhysicsOverhaul.Create", ex);
                }
            }
        }

        [HarmonyPatch(typeof(ArenaTarget), nameof(ArenaTarget.Hit))]
        private static class Patch_ArenaTarget_Hit_Disturb
        {
            private static void Prefix(ArenaTarget __instance)
            {
                if (ModConfig.EnableRagdollPhysicsOverhaul == null || !ModConfig.EnableRagdollPhysicsOverhaul.Value)
                    return;
                RecordDisturbance(__instance);
            }
        }

        [HarmonyPatch(typeof(ArenaTarget), nameof(ArenaTarget.Blast))]
        private static class Patch_ArenaTarget_Blast_Disturb
        {
            private static void Prefix(ArenaTarget __instance)
            {
                if (ModConfig.EnableRagdollPhysicsOverhaul == null || !ModConfig.EnableRagdollPhysicsOverhaul.Value)
                    return;
                RecordDisturbance(__instance);
            }
        }

        [HarmonyPatch(typeof(ArenaTarget), "FixedUpdate", new Type[0])]
        private static class Patch_ArenaTarget_FixedUpdate_Stabilize
        {
            private static void Postfix(ArenaTarget __instance)
            {
                if (ModConfig.EnableRagdollPhysicsOverhaul == null || !ModConfig.EnableRagdollPhysicsOverhaul.Value)
                    return;
                if (__instance == null || __instance.Body == null) return;

                float ft = Time.fixedTime;
                if (ft != lastFixedTime)
                {
                    lastFixedTime = ft;
                    fixedStepCounter++;
                }

                RagdollBody rag = __instance.Body;
                float now = Time.time;
                int id = __instance.GetInstanceID();
                float sinceImpact = GetSecondsSinceImpact(id, now);

                if (!rag.Dead)
                {
                    StepLivingAntiSway(__instance, rag, sinceImpact);
                }
                else
                {
                    // Stagger corpse settling across 4 physics ticks (~12-15 Hz per corpse) for near-zero CPU cost
                    if (((fixedStepCounter + (id & 0xFF)) & 3) != 0) return;
                    StepCorpseSettling(__instance, rag, sinceImpact);
                }
            }

            private static void StepLivingAntiSway(ArenaTarget target, RagdollBody rag, float sinceImpact)
            {
                HitZone chest = rag.Chest;
                HitZone pelvis = rag.Pelvis;
                if (chest == null || pelvis == null || chest.Body == null || pelvis.Body == null) return;
                if (chest.Body.isKinematic || pelvis.Body.isKinematic) return;

                Vector3 reqVel = reqVelRef != null ? reqVelRef(target) : Vector3.zero;
                float reqHorizSpeed = Mathf.Sqrt(reqVel.x * reqVel.x + reqVel.z * reqVel.z);
                Vector3 stag = staggerRef != null ? staggerRef(target) : Vector3.zero;

                LivingAntiSwayOutput antiSway = RagdollPhysicsModel.EvaluateLivingAntiSway(
                    isDead: false,
                    isGrounded: target.IsGrounded,
                    canStand: target.IsBalanced && string.IsNullOrEmpty(target.FallReason),
                    isProne: target.Prone,
                    supportStrength: target.SupportStrength,
                    requestedHorizSpeed: reqHorizSpeed,
                    secondsSinceImpact: sinceImpact,
                    staggerMagnitude: stag.magnitude,
                    balanceError: target.BalanceError);

                if (!antiSway.Active)
                {
                    // Procedural wounded ground agony / labored breathing torque for heavily wounded living soldiers on the ground
                    if (target.Phase == ActiveRagdollPhase.OnGround && target.Health > 0f && target.Health < 58f && !PlayerSandboxController.FreezeAllExceptPlayer)
                    {
                        float seed = (target.GetInstanceID() & 255) * 0.091f;
                        float severity = Mathf.Clamp01((58f - target.Health) / 58f);
                        float breathWave = Mathf.Sin(Time.time * (2.6f + severity * 2.2f) + seed);
                        float twitch = Mathf.Sin(Time.time * 7.3f + seed * 2.1f) > 0.92f ? 1f : 0f;
                        Rigidbody cRb = chest.Body;
                        if (cRb != null && !cRb.isKinematic)
                        {
                            Vector3 torque = chest.transform.right * (breathWave * 1.6f * severity)
                                + chest.transform.forward * (twitch * (seed % 2f > 1f ? 2.4f : -2.4f) * severity);
                            cRb.AddTorque(torque, ForceMode.Acceleration);
                        }
                    }
                    return;
                }

                Rigidbody chestRb = chest.Body;
                Rigidbody pelvisRb = pelvis.Body;

                float leanDampScale = (ModConfig.EnableEnhancedLean == null || ModConfig.EnableEnhancedLean.Value)
                    ? TacticalLeanModel.ComputeAntiSwayDampScale(target.Leaning, target.Orders.Active ? target.Orders.Lean : 0f)
                    : 1f;

                // 1. Damp excess pitch/roll angular wobble of chest relative to pelvis (preserve yaw turning!)
                Vector3 relAng = chestRb.angularVelocity - pelvisRb.angularVelocity;
                relAng.y *= 0.25f;
                if (relAng.sqrMagnitude > 0.002f)
                {
                    chestRb.angularVelocity -= relAng * (antiSway.ChestAngularDampFactor * leanDampScale);
                }

                // 2. Damp horizontal pendulum lag between chest and pelvis
                Vector3 relVel = chestRb.velocity - pelvisRb.velocity;
                relVel.y = 0f;
                if (relVel.sqrMagnitude > 0.002f)
                {
                    chestRb.velocity -= relVel * (antiSway.TorsoHorizDampFactor * leanDampScale);
                }

                // 3. Gentle pitch/roll wobble damping on pelvis (never resists yaw or vertical movement)
                Vector3 pelAng = pelvisRb.angularVelocity;
                pelAng.y = 0f;
                if (pelAng.sqrMagnitude > 0.002f)
                {
                    pelvisRb.angularVelocity -= pelAng * antiSway.PelvisTiltDampFactor;
                }
            }

            private static void StepCorpseSettling(ArenaTarget target, RagdollBody rag, float sinceImpact)
            {
                var parts = rag.Parts;
                if (parts == null || parts.Count == 0) return;

                bool isPassive = passiveRef == null || passiveRef(target);
                if (!isPassive && target.DeadFor < 2.0f) return; // Let vanilla spasm/deathFade play first

                bool recentlyDisturbed = sinceImpact < 1.25f;
                float deadFor = target.DeadFor;

                // Measure core speed from Pelvis + Chest so falling/rolling corpses stay lively
                float coreLinSpeed = 0f;
                float coreAngSpeed = 0f;
                if (rag.Pelvis != null && rag.Pelvis.Body != null && !rag.Pelvis.Body.isKinematic)
                {
                    coreLinSpeed = rag.Pelvis.Body.velocity.magnitude;
                    coreAngSpeed = rag.Pelvis.Body.angularVelocity.magnitude;
                }
                if (rag.Chest != null && rag.Chest.Body != null && !rag.Chest.Body.isKinematic)
                {
                    float cl = rag.Chest.Body.velocity.magnitude;
                    float ca = rag.Chest.Body.angularVelocity.magnitude;
                    if (cl > coreLinSpeed) coreLinSpeed = cl;
                    if (ca > coreAngSpeed) coreAngSpeed = ca;
                }

                for (int i = 0; i < parts.Count; i++)
                {
                    HitZone hz = parts[i];
                    if (hz == null || hz.Body == null || hz.Body.isKinematic) continue;
                    Rigidbody rb = hz.Body;
                    if (rb.IsSleeping() && !recentlyDisturbed) continue;

                    float linSpd = Mathf.Max(coreLinSpeed, rb.velocity.magnitude);
                    float angSpd = Mathf.Max(coreAngSpeed, rb.angularVelocity.magnitude);

                    CorpseSettlingOutput settle = RagdollPhysicsModel.EvaluateCorpseSettling(
                        deadForSeconds: deadFor,
                        linearSpeed: linSpd,
                        angularSpeed: angSpd,
                        segmentMassKg: rb.mass,
                        recentlyDisturbed: recentlyDisturbed);

                    rb.drag = settle.LinearDrag;
                    rb.angularDrag = settle.AngularDrag;
                    rb.sleepThreshold = settle.SleepThreshold;

                    // Pure passive ligament damper (positionSpring = 0 -> NEVER forces any pose!)
                    ConfigurableJoint j = hz.Joint;
                    if (j != null && j.connectedBody != null)
                    {
                        JointDrive sd = new JointDrive
                        {
                            positionSpring = 0f,
                            positionDamper = settle.PassiveJointDamper,
                            maximumForce = 200f
                        };
                        j.slerpDrive = sd;
                    }

                    if (settle.AllowSleep && rb.velocity.sqrMagnitude < 0.010f && rb.angularVelocity.sqrMagnitude < 0.04f)
                    {
                        rb.Sleep();
                    }
                }
            }
        }
    }
}
