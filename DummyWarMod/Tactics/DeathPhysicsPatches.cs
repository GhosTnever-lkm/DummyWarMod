using System;
using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics.TerminalBallistics;
using HarmonyLib;
using UnityEngine;

namespace DummyWarMod.Tactics
{
    /// <summary>
    /// Runtime integration of weight-calibrated ballistic bone impulse/torque and anatomically grounded
    /// death physics profiles (Instant CNS collapse, cerebral fencing spasm + residual twitches,
    /// progressive thoracic crumple, exsanguination slump, and blast trauma collapse).
    /// </summary>
    public static class DeathPhysicsPatches
    {
        private struct LastHitContext
        {
            public AnatomicalRegion Region;
            public bool HitBrainstemOrUpperNeck;
            public bool HitHeartOrAorta;
            public bool FromBlastOrDismember;
            public bool FromDismemberment;
            public float Energy;
            public float RecordedAt;
        }

        private const int MaxTrackedTargets = 256;
        private static readonly Dictionary<int, LastHitContext> lastHits = new Dictionary<int, LastHitContext>(MaxTrackedTargets);
        private static readonly List<int> pruneKeysScratch = new List<int>(64);

        public static void ResetSceneState()
        {
            lastHits.Clear();
            pruneKeysScratch.Clear();
        }

        public static void RecordBlastOrDismemberContext(ArenaTarget target, AnatomicalRegion region, bool isDismemberment = true)
        {
            if (target == null) return;
            PruneIfNeeded();
            int id = target.GetInstanceID();
            lastHits[id] = new LastHitContext
            {
                Region = region,
                HitBrainstemOrUpperNeck = region == AnatomicalRegion.Head,
                HitHeartOrAorta = false,
                FromBlastOrDismember = true,
                FromDismemberment = isDismemberment,
                Energy = 4.0f,
                RecordedAt = Time.time
            };
        }

        private static void PruneIfNeeded()
        {
            if (lastHits.Count < MaxTrackedTargets) return;
            float cutoff = Time.time - 45f;
            pruneKeysScratch.Clear();
            foreach (var kv in lastHits)
            {
                if (kv.Value.RecordedAt < cutoff)
                {
                    pruneKeysScratch.Add(kv.Key);
                }
            }
            if (pruneKeysScratch.Count > 0)
            {
                for (int i = 0; i < pruneKeysScratch.Count; i++)
                {
                    lastHits.Remove(pruneKeysScratch[i]);
                }
            }
            else
            {
                // Fallback cap if >256 targets hit within 45s
                lastHits.Clear();
            }
        }

        private static bool IsBrainstemOrUpperNeckHit(HitZone zone, Vector3 worldPoint, float energy)
        {
            if (zone == null) return false;
            Vector3 lp = zone.transform.InverseTransformPoint(worldPoint);
            if (zone.Region == BodyRegion.Head)
            {
                // Lower posterior cranium / brainstem / C1-C2 spinal junction, or massive high-energy central brain destruction
                if (lp.y <= -0.025f && lp.z <= 0.038f) return true;
                if (energy >= 2.2f && Mathf.Abs(lp.x) <= 0.065f && lp.y >= -0.025f && lp.y <= 0.070f) return true;
                return false;
            }
            if (zone.Region == BodyRegion.Chest)
            {
                // Upper neck / cervical spinal cord entry at top posterior chest collar
                return lp.y >= 0.165f && lp.z <= 0.015f;
            }
            return false;
        }

        private static bool IsApproxHeartOrAortaHit(HitZone zone, Vector3 worldPoint)
        {
            if (zone == null || zone.Region != BodyRegion.Chest) return false;
            Vector3 lp = zone.transform.InverseTransformPoint(worldPoint);
            return lp.x >= -0.095f && lp.x <= 0.045f && lp.y >= -0.075f && lp.y <= 0.115f;
        }

        [HarmonyPatch(typeof(ArenaTarget), nameof(ArenaTarget.Blast))]
        private static class Patch_ArenaTarget_Blast_DeathContext
        {
            private static void Prefix(ArenaTarget __instance, float strength)
            {
                if (!ModConfig.EnableEnhancedDeathPhysics.Value || __instance == null || __instance.Body == null || __instance.Body.Dead)
                    return;
                if (float.IsNaN(strength) || float.IsInfinity(strength) || strength < 0.35f)
                    return;
                if (PlayerSandboxController.IsProtectedPlayer(__instance)) return;
                RecordBlastOrDismemberContext(__instance, AnatomicalRegion.Chest, isDismemberment: false);
            }
        }

        [HarmonyPatch(typeof(ArenaTarget), nameof(ArenaTarget.Hit))]
        private static class Patch_ArenaTarget_Hit_Physics
        {
            private static void Prefix(ArenaTarget __instance, HitZone zone, Vector3 point, Vector3 direction, float energy, out bool __state)
            {
                __state = __instance != null && __instance.Body != null && !__instance.Body.Dead;
                if (!__state || !ModConfig.EnableEnhancedDeathPhysics.Value || zone == null)
                    return;
                if (PlayerSandboxController.IsProtectedPlayer(__instance))
                    return;

                float safeEnergy = (float.IsNaN(energy) || float.IsInfinity(energy) || energy < 0f) ? 0.5f : energy;
                PruneIfNeeded();
                int id = __instance.GetInstanceID();
                AnatomicalRegion reg = BodyDeformationSystem.MapRegion(zone.Region);
                bool brainstem = IsBrainstemOrUpperNeckHit(zone, point, safeEnergy);
                bool heartApprox = IsApproxHeartOrAortaHit(zone, point);

                lastHits[id] = new LastHitContext
                {
                    Region = reg,
                    HitBrainstemOrUpperNeck = brainstem,
                    HitHeartOrAorta = heartApprox,
                    FromBlastOrDismember = false,
                    FromDismemberment = false,
                    Energy = safeEnergy,
                    RecordedAt = Time.time
                };
            }

            private static void Postfix(ArenaTarget __instance, HitZone zone, Vector3 point, Vector3 direction, float energy, bool __state)
            {
                if (!ModConfig.EnableEnhancedDeathPhysics.Value || __instance == null || __instance.Body == null || zone == null)
                    return;
                if (PlayerSandboxController.IsProtectedPlayer(__instance))
                    return;

                float safeEnergy = (float.IsNaN(energy) || float.IsInfinity(energy) || energy < 0f) ? 0.5f : energy;
                int id = __instance.GetInstanceID();
                AnatomicalRegion reg = BodyDeformationSystem.MapRegion(zone.Region);
                Organ organs = __instance.LastOrgans;

                // Refresh context with exact post-Hit traced organs for delayed deaths (e.g. heartFailsAt or bleedout)
                if (__state && lastHits.TryGetValue(id, out LastHitContext ctx))
                {
                    if ((organs & Organ.CervicalSpine) != 0) ctx.HitBrainstemOrUpperNeck = true;
                    if ((organs & (Organ.Heart | Organ.Aorta)) != 0) ctx.HitHeartOrAorta = true;
                    ctx.RecordedAt = Time.time;
                    lastHits[id] = ctx;
                }

                // When physical anatomy ballistics pipeline is active, exact energy-lost proportional impulse
                // and bounded live-segment flinch are applied by LocalFlinchController in BallisticPenetrationPipeline.
                if (BallisticPenetrationPipeline.IsActive)
                {
                    return;
                }

                // Fallback impulse when physical anatomy ballistics toggle is disabled
                Rigidbody rb = zone.Body;
                if (rb == null || rb.isKinematic) return;

                bool lethalNow = __state && __instance.Body.Dead;
                HitImpulseSpec imp = DeathPhysicsModel.EvaluateHitImpulse(reg, safeEnergy, lethalNow);

                Vector3 dir = direction.sqrMagnitude > 1e-6f ? direction.normalized : zone.transform.forward;
                Vector3 impulseDir = dir + Vector3.up * (imp.UpwardBias - imp.DownwardBuckle);
                if (impulseDir.sqrMagnitude < 1e-6f) impulseDir = dir;
                impulseDir.Normalize();

                Vector3 linImpulse = impulseDir * imp.LinearImpulseNs;
                if (!float.IsNaN(linImpulse.x) && !float.IsNaN(linImpulse.y) && !float.IsNaN(linImpulse.z))
                {
                    rb.AddForceAtPosition(linImpulse, point, ForceMode.Impulse);
                }

                // Anatomical rotational snap / stagger twist torque
                Vector3 lever = point - rb.worldCenterOfMass;
                Vector3 torqueAxis;
                if (reg == AnatomicalRegion.Head)
                {
                    // Combine natural chin/skull backward pitch snap with off-center yaw spin
                    Vector3 pitchSnap = Vector3.Cross(Vector3.up, dir);
                    Vector3 leverSpin = Vector3.Cross(lever, dir) * 4.0f;
                    torqueAxis = pitchSnap + leverSpin;
                }
                else
                {
                    torqueAxis = Vector3.Cross(lever, dir);
                    if (torqueAxis.sqrMagnitude < 1e-4f)
                    {
                        torqueAxis = Vector3.Cross(Vector3.up, dir);
                    }
                }

                if (torqueAxis.sqrMagnitude > 1e-6f)
                {
                    Vector3 torqueVec = torqueAxis.normalized * imp.TorqueImpulseNm;
                    if (!float.IsNaN(torqueVec.x) && !float.IsNaN(torqueVec.y) && !float.IsNaN(torqueVec.z))
                    {
                        rb.AddTorque(torqueVec, ForceMode.Impulse);
                    }
                }
            }
        }

        [HarmonyPatch(typeof(ArenaTarget), "Die", new[] { typeof(DeathCause) })]
        private static class Patch_ArenaTarget_Die_Physics
        {
            private static void Postfix(ArenaTarget __instance, DeathCause cause)
            {
                if (!ModConfig.EnableEnhancedDeathPhysics.Value || __instance == null || __instance.Body == null)
                    return;
                if (!__instance.Body.Dead) // God Mode Prefix blocked Die
                    return;
                if (PlayerSandboxController.IsProtectedPlayer(__instance))
                    return;

                int id = __instance.GetInstanceID();
                bool hasCtx = lastHits.TryGetValue(id, out LastHitContext ctx);
                float ctxAge = hasCtx ? Mathf.Max(0f, Time.time - ctx.RecordedAt) : 999f;
                if (hasCtx && ctxAge > 30f)
                {
                    hasCtx = false;
                }
                if (hasCtx)
                {
                    lastHits.Remove(id);
                }

                AnatomicalRegion lastRegion = hasCtx
                    ? ctx.Region
                    : (cause == DeathCause.Brain ? AnatomicalRegion.Head : AnatomicalRegion.Chest);
                bool hitBrainstem = (hasCtx && ctx.HitBrainstemOrUpperNeck)
                    || (__instance.LastOrgans & Organ.CervicalSpine) != 0;
                bool hitHeart = (hasCtx && ctx.HitHeartOrAorta)
                    || (__instance.LastOrgans & (Organ.Heart | Organ.Aorta)) != 0;
                bool bledOut = cause == DeathCause.BloodLoss || cause == DeathCause.Hypoxia;
                // Only classify as BlastTraumaCollapse if blast/dismemberment is acute/fresh (late bleed-out after surviving a blast -> ExsanguinationSlump!)
                bool fromBlast = hasCtx && ctx.FromBlastOrDismember
                    && (!bledOut || ctxAge <= 3.5f)
                    && (ctx.FromDismemberment || ctxAge <= 4.0f);

                DeathPhysicsSpec spec = DeathPhysicsModel.EvaluateDeathProfile(
                    lastRegion, hitBrainstem, hitHeart, bledOut, fromBlast, UnityEngine.Random.value);

                // Strictly guard deathFade >= 0.03f because ArenaTarget.DriveDeath divides by deathFade!
                float safeFade = float.IsNaN(spec.DeathFadeSeconds) ? 0.5f : Mathf.Max(0.03f, spec.DeathFadeSeconds);
                float safeSpasm = float.IsNaN(spec.SpasmSeconds) ? 0f : Mathf.Max(0f, spec.SpasmSeconds);
                float safeFirstTwitch = float.IsNaN(spec.FirstTwitchDelaySeconds) ? 0.25f : Mathf.Max(0.05f, spec.FirstTwitchDelaySeconds);
                float safeResidual = float.IsNaN(spec.ResidualReflexWindowSeconds) ? 0f : Mathf.Max(0f, spec.ResidualReflexWindowSeconds);

                if (TacticalReflectionCache.TargetDeathFadeRef != null)
                    TacticalReflectionCache.TargetDeathFadeRef(__instance) = safeFade;
                if (TacticalReflectionCache.TargetSpasmRef != null)
                    TacticalReflectionCache.TargetSpasmRef(__instance) = safeSpasm;
                if (TacticalReflectionCache.TargetFencingRef != null)
                    TacticalReflectionCache.TargetFencingRef(__instance) = spec.FencingPosture;
                if (TacticalReflectionCache.TargetTwitchesRef != null)
                    TacticalReflectionCache.TargetTwitchesRef(__instance) = Math.Max(0, spec.ResidualTwitchCount);
                if (TacticalReflectionCache.TargetNextTwitchRef != null)
                    TacticalReflectionCache.TargetNextTwitchRef(__instance) = safeFirstTwitch;
                if (TacticalReflectionCache.TargetResidualRef != null)
                    TacticalReflectionCache.TargetResidualRef(__instance) = safeResidual;

                // Instant CNS collapse / fatal blast: drop held weapon immediately out of limp fingers
                if (spec.DropWeaponImmediately && __instance.Armed && __instance.Rifle != null)
                {
                    try
                    {
                        __instance.Rifle.Drop(Vector3.down * 0.35f, false);
                    }
                    catch (Exception ex)
                    {
                        ModDiagnostics.LogCaught("DeathPhysics.DropWeapon", ex);
                    }
                }

                // Instant CNS collapse: immediately release joint motor stiffness so body drops straight down like strings cut!
                if (spec.Kind == DeathProfileKind.InstantCnsCollapse)
                {
                    RagdollBody rag = __instance.Body;
                    if (rag.Parts != null)
                    {
                        for (int i = 0; i < rag.Parts.Count; i++)
                        {
                            HitZone part = rag.Parts[i];
                            if (part == null || part.Lost || part.Joint == null) continue;
                            float damp = part.Body != null ? (part.Body.mass * 0.12f) : 0f;
                            JointMotor.Apply(part, part.RestRelative, 0f, damp, 1000f, 1f, forceWrite: true);
                        }
                    }

                    if (spec.CollapseDownwardBias > 0f && rag.Pelvis != null && rag.Pelvis.Body != null && !rag.Pelvis.Body.isKinematic)
                    {
                        rag.Pelvis.Body.AddForce(Vector3.down * spec.CollapseDownwardBias, ForceMode.VelocityChange);
                    }
                }

                TacticalTelemetry.DeathPhysicsApplied++;
            }
        }
    }
}
