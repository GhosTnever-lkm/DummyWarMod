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
            public Vector3 ShotDirection;
            public Vector3 HitPoint;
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
            // Vanilla shoves the struck part by 8 * sqrt(energy) N*s, several times a real bullet's momentum.
            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> code)
            {
                System.Reflection.MethodInfo push = AccessTools.Method(typeof(Rigidbody), nameof(Rigidbody.AddForceAtPosition),
                    new[] { typeof(Vector3), typeof(Vector3), typeof(ForceMode) });
                System.Reflection.MethodInfo ours = AccessTools.Method(typeof(Patch_ArenaTarget_Hit_Physics), nameof(PushFromHit));
                foreach (CodeInstruction c in code)
                {
                    if (push != null && c.Calls(push))
                    {
                        c.opcode = System.Reflection.Emit.OpCodes.Call;
                        c.operand = ours;
                    }
                    yield return c;
                }
            }

            private static void PushFromHit(Rigidbody body, Vector3 force, Vector3 point, ForceMode mode)
            {
                // The penetration pipeline applies the exact momentum of this bullet right after the hit.
                if (RoundSpecs.ActiveSpec != null && BallisticPenetrationPipeline.IsActive) return;
                body.AddForceAtPosition(force, point, mode);
            }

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
                    ShotDirection = direction.sqrMagnitude > 1e-6f ? direction.normalized : Vector3.zero,
                    HitPoint = point,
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

                // Clean physical weapon release on acute deaths so rifles drop naturally beside the fallen body
                bool cleanDropWeapon = spec.DropWeaponImmediately || spec.Kind == DeathProfileKind.ThoracicAgonyCrumple;
                if (cleanDropWeapon && __instance.Armed && __instance.Rifle != null)
                {
                    try
                    {
                        Vector3 bodyVel = (__instance.Body.Chest != null && __instance.Body.Chest.Body != null)
                            ? Vector3.ClampMagnitude(__instance.Body.Chest.Body.velocity, 3.5f)
                            : Vector3.zero;
                        Vector3 sideKick = __instance.Body.Chest != null
                            ? __instance.Body.Chest.transform.right * 0.28f
                            : Vector3.right * 0.25f;
                        __instance.Rifle.Drop(bodyVel * 0.35f + Vector3.down * 0.30f + sideKick, false);
                    }
                    catch (Exception ex)
                    {
                        ModDiagnostics.LogCaught("DeathPhysics.DropWeapon", ex);
                    }
                }

                // Weighted "knee-buckle crouch-fold" collapse kinematics (breaks leg support first so knees fold
                // forward and pelvis drops with realistic body weight before toppling with shot lean & corpse stacking)
                ApplyWeightedKneeBuckleCrumple(__instance.Body, spec, hasCtx ? ctx.ShotDirection : Vector3.zero);

                // Schedule an expanding dark-crimson death blood pool beneath the settled corpse
                WallBloodDecalPool.RegisterDeathBloodPool(
                    __instance,
                    highVolume: fromBlast || hitHeart || lastRegion == AnatomicalRegion.Head || hitBrainstem);

                TacticalTelemetry.DeathPhysicsApplied++;
            }

            private static void ApplyWeightedKneeBuckleCrumple(RagdollBody rag, DeathPhysicsSpec spec, Vector3 shotDir)
            {
                if (rag == null || rag.Pelvis == null || rag.Pelvis.Body == null) return;

                // Measure pelvis height relative to lowest foot/shin (zero raycasts, works accurately on any floor/2nd story!)
                float pelvisY = rag.Pelvis.Body.position.y;
                float minFootY = pelvisY;
                if (rag.Feet != null)
                {
                    for (int i = 0; i < rag.Feet.Length; i++)
                    {
                        HitZone f = rag.Feet[i];
                        if (f != null && !f.Lost && f.Body != null && f.Body.position.y < minFootY)
                            minFootY = f.Body.position.y;
                    }
                }
                if (minFootY >= pelvisY - 0.10f && rag.Shins != null)
                {
                    for (int i = 0; i < rag.Shins.Length; i++)
                    {
                        HitZone s = rag.Shins[i];
                        if (s != null && !s.Lost && s.Body != null && s.Body.position.y < minFootY)
                            minFootY = s.Body.position.y;
                    }
                }
                float pelvisHeightAboveFeet = pelvisY - minFootY;

                Vector3 bodyFwd = rag.Pelvis.transform.forward;
                bodyFwd.y = 0f;
                if (bodyFwd.sqrMagnitude < 1e-4f) bodyFwd = Vector3.forward;
                bodyFwd.Normalize();

                Vector3 shotHoriz = shotDir;
                shotHoriz.y = 0f;
                if (shotHoriz.sqrMagnitude > 1e-4f) shotHoriz.Normalize();
                float fwdDot = shotHoriz.sqrMagnitude > 1e-4f ? Vector3.Dot(shotHoriz, bodyFwd) : 0f;

                KneeBuckleKinematics kb = DeathPhysicsModel.EvaluateKneeBuckleKinematics(spec.Kind, fwdDot, pelvisHeightAboveFeet);

                // 1. Instant CNS collapse releases ALL joint stiffness immediately ("puppet strings cut")
                if (spec.Kind == DeathProfileKind.InstantCnsCollapse)
                {
                    if (rag.Parts != null)
                    {
                        for (int i = 0; i < rag.Parts.Count; i++)
                        {
                            HitZone part = rag.Parts[i];
                            if (part == null || part.Lost || part.Joint == null) continue;
                            float damp = part.Body != null ? (part.Body.mass * 0.14f) : 0f;
                            JointMotor.Apply(part, part.RestRelative, 0f, damp, 1000f, 1f, forceWrite: true);
                        }
                    }
                }
                else if (kb.ApplyBuckle)
                {
                    // 2. Non-CNS deaths break leg/knee support immediately so knees buckle first while upper torso crumples!
                    // One leg gives way first: that, not a script, decides which side the man goes down on.
                    int weak = UnityEngine.Random.value < 0.5f ? 0 : 1;
                    ReleaseLegJointsForBuckle(rag.Thighs, 0.16f, weak);
                    ReleaseLegJointsForBuckle(rag.Shins, 0.14f, weak);
                    ReleaseLegJointsForBuckle(rag.Feet, 0.12f, weak);
                }

                if (!kb.ApplyBuckle)
                {
                    if (spec.Kind == DeathProfileKind.InstantCnsCollapse && spec.CollapseDownwardBias > 0f && !rag.Pelvis.Body.isKinematic)
                    {
                        rag.Pelvis.Body.AddForce(Vector3.down * spec.CollapseDownwardBias, ForceMode.VelocityChange);
                    }
                    return;
                }

                // A body topples where its weight already hangs and keeps the way it was moving. Shot momentum itself was
                // applied by the hit, so only a trace of lean from bracing against it is left here.
                Vector3 feet = Vector3.zero;
                int feetCount = 0;
                if (rag.Feet != null)
                    for (int i = 0; i < rag.Feet.Length; i++)
                        if (rag.Feet[i] != null && !rag.Feet[i].Lost && rag.Feet[i].Body != null) { feet += rag.Feet[i].Body.position; feetCount++; }
                Vector3 hang = Vector3.zero;
                if (feetCount > 0 && rag.Chest != null && rag.Chest.Body != null)
                {
                    hang = (rag.Chest.Body.worldCenterOfMass * 0.55f + rag.Pelvis.Body.worldCenterOfMass * 0.45f) - feet / feetCount;
                    hang.y = 0f;
                    hang = Vector3.ClampMagnitude(hang * 3.2f, 1f);
                }
                Vector3 moving = rag.Pelvis.Body.velocity;
                moving.y = 0f;
                Vector2 stray = UnityEngine.Random.insideUnitCircle * 0.45f;
                Vector3 topple = Vector3.ClampMagnitude(hang + moving * 0.35f + new Vector3(stray.x, 0f, stray.y) + bodyFwd * 0.22f, 1.25f);
                shotHoriz *= 0.3f;

                // 3. Drop pelvis vertically under body weight + subtle shot-lean bias
                if (!rag.Pelvis.Body.isKinematic)
                {
                    Vector3 pelvisDelta = Vector3.down * kb.PelvisDropSpeed + shotHoriz * (kb.ShotLeanFollow * 0.42f) + topple * 0.18f;
                    rag.Pelvis.Body.AddForce(pelvisDelta, ForceMode.VelocityChange);
                }

                // 4. Push knees gently forward so both knees flex forward anatomically into a crouch-fold!
                if (rag.Shins != null)
                {
                    for (int i = 0; i < rag.Shins.Length; i++)
                    {
                        HitZone shin = rag.Shins[i];
                        if (shin == null || shin.Lost || shin.Body == null || shin.Body.isKinematic) continue;
                        // Upper end of shin (patella/knee joint) pops slightly forward relative to body facing
                        Vector3 kneePt = shin.Body.worldCenterOfMass + shin.transform.up * 0.16f;
                        Vector3 kneeImpulse = bodyFwd * (kb.KneeForwardPop * shin.Body.mass * UnityEngine.Random.Range(0.35f, 0.75f));
                        shin.Body.AddForceAtPosition(kneeImpulse, kneePt, ForceMode.Impulse);
                    }
                }

                // 5. Fold chest naturally forward/downward over buckling knees, steered by lean & shot momentum
                if (rag.Chest != null && rag.Chest.Body != null && !rag.Chest.Body.isKinematic)
                {
                    Vector3 chestDelta = (topple * kb.ChestForwardFold
                        + shotHoriz * (kb.ShotLeanFollow * 0.55f)
                        + Vector3.down * (kb.PelvisDropSpeed * 0.32f)) * 0.55f;
                    rag.Chest.Body.AddForce(Vector3.ClampMagnitude(chestDelta, 1.45f), ForceMode.VelocityChange);
                    rag.Chest.Body.AddTorque(Vector3.up * UnityEngine.Random.Range(-0.9f, 0.9f), ForceMode.VelocityChange);
                }
            }

            private static void ReleaseLegJointsForBuckle(HitZone[] zones, float dampScale, int weakSide)
            {
                if (zones == null) return;
                for (int i = 0; i < zones.Length; i++)
                {
                    HitZone z = zones[i];
                    if (z == null || z.Lost || z.Joint == null) continue;
                    float damp = z.Body != null ? (z.Body.mass * dampScale * (i == weakSide ? 0.6f : 2.6f)) : 0f;
                    JointMotor.Apply(z, z.RestRelative, 0f, damp, 1000f, 1f, forceWrite: true);
                }
            }
        }
    }
}
