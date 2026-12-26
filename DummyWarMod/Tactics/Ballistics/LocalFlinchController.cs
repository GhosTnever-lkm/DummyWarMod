using System;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Simulation;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Tactics.TerminalBallistics
{
    /// <summary>
    /// Zero-GC kinetic hit-reaction &amp; bounded local-segment flinch controller:
    /// - Applies AddForceAtPosition to the parent ragdoll segment Rigidbody strictly proportional to lost energy
    ///   (100% impulse ONLY when bullet stops inside the body; exits carry remaining momentum away).
    /// - While the target remains alive, drives a localized spring-damped angular flinch on the struck segment
    ///   with strict per-region angle caps (10°..24°) and elastic return — never collapsing the whole ragdoll.
    /// </summary>
    public sealed class LocalFlinchController : MonoBehaviour
    {
        public static LocalFlinchController Instance { get; private set; }

        private const int MaxActiveSlots = 48;
        private const int MaxPendingArmorSlots = 32;
        private const float PendingArmorWindowSec = 0.25f;
        private const float Deg2Rad = 0.0174532925f;

        private struct PendingArmorHit
        {
            public ArenaTarget Target;
            public ArmorOutcome Outcome;
            public float BackfaceTrauma;
            public float Timestamp;
        }

        private static readonly PendingArmorHit[] pendingArmorHits = new PendingArmorHit[MaxPendingArmorSlots];

        private struct FlinchSlot
        {
            public bool Active;
            public ArenaTarget Target;
            public HitZone Zone;
            public Rigidbody Body;
            public Transform ParentTf;
            public Quaternion RestLocalRotation;
            public Vector3 WorldTorqueAxis;
            public float MaxAngleDeg;
            public float TargetAngleDeg;
            public float Elapsed;
            public float Duration;
            public float ReturnStiffness;
            public float ReturnDamping;
        }

        private readonly FlinchSlot[] slots = new FlinchSlot[MaxActiveSlots];
        private int activeCount;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            ClearAll();
            if (Instance == this) Instance = null;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single) ClearAll();
        }

        public void ClearAll()
        {
            for (int i = 0; i < MaxActiveSlots; i++)
            {
                slots[i] = default;
            }
            for (int i = 0; i < MaxPendingArmorSlots; i++)
            {
                pendingArmorHits[i] = default;
            }
            activeCount = 0;
        }

        /// <summary>
        /// Records the latest armor plate/helmet evaluation for a target so the immediately following
        /// impact reaction uses the armor- and caliber-consistent flinch model (T9).
        /// Zero-GC fixed-size buffer with automatic time-window expiry.
        /// </summary>
        public static void NotifyArmorOutcome(ArenaTarget target, ArmorOutcome outcome, float backfaceTrauma)
        {
            if (target == null || outcome == ArmorOutcome.NoArmor) return;
            float safeBackface = (float.IsNaN(backfaceTrauma) || float.IsInfinity(backfaceTrauma))
                ? 0f : Mathf.Clamp(backfaceTrauma, 0f, 80f);
            float now = Time.time;

            int freeIdx = -1;
            int oldestIdx = 0;
            float oldestTime = float.MaxValue;

            for (int i = 0; i < MaxPendingArmorSlots; i++)
            {
                ArenaTarget existing = pendingArmorHits[i].Target;
                if (existing == target)
                {
                    pendingArmorHits[i].Outcome = outcome;
                    pendingArmorHits[i].BackfaceTrauma = safeBackface;
                    pendingArmorHits[i].Timestamp = now;
                    return;
                }
                if (existing == null || now - pendingArmorHits[i].Timestamp > PendingArmorWindowSec)
                {
                    if (freeIdx < 0) freeIdx = i;
                }
                else if (pendingArmorHits[i].Timestamp < oldestTime)
                {
                    oldestTime = pendingArmorHits[i].Timestamp;
                    oldestIdx = i;
                }
            }

            int idx = freeIdx >= 0 ? freeIdx : oldestIdx;
            pendingArmorHits[idx] = new PendingArmorHit
            {
                Target = target,
                Outcome = outcome,
                BackfaceTrauma = safeBackface,
                Timestamp = now
            };
        }

        private static bool TryConsumePendingArmorOutcome(ArenaTarget target, out ArmorOutcome outcome, out float backfaceTrauma)
        {
            outcome = ArmorOutcome.NoArmor;
            backfaceTrauma = 0f;
            if (target == null) return false;
            float now = Time.time;

            for (int i = 0; i < MaxPendingArmorSlots; i++)
            {
                if (pendingArmorHits[i].Target == target)
                {
                    bool fresh = (now - pendingArmorHits[i].Timestamp) <= PendingArmorWindowSec;
                    if (fresh)
                    {
                        outcome = pendingArmorHits[i].Outcome;
                        backfaceTrauma = pendingArmorHits[i].BackfaceTrauma;
                    }
                    pendingArmorHits[i] = default;
                    return fresh && outcome != ArmorOutcome.NoArmor;
                }
            }
            return false;
        }

        /// <summary>
        /// Exact bullet momentum including the transverse component of an exit/ricochet.
        /// Called by the existing penetration pipeline; damage/penetration stay untouched.
        /// </summary>
        public static void ApplyMomentumImpactAndFlinch(
            ArenaTarget target, HitZone zone, Vector3 hitPoint, Vector3 incomingDirection,
            float massKg, float incomingSpeed, Vector3 outgoingVelocity,
            float incomingEnergy, float energyLost, float tissueImpulseMult, bool bulletStopped)
        {
            float outSpeed = outgoingVelocity.magnitude;
            Vector3 outDir = outSpeed > 1e-6f ? outgoingVelocity / outSpeed : Vector3.zero;
            SimVec3 p = BulletSpecModel.DeliveredMomentumVectorNs(massKg, incomingSpeed,
                new SimVec3(incomingDirection.x, incomingDirection.y, incomingDirection.z),
                bulletStopped ? 0f : outSpeed, new SimVec3(outDir.x, outDir.y, outDir.z));
            Vector3 delivered = new Vector3(p.X, p.Y, p.Z);
            ApplyImpactAndFlinch(target, zone, hitPoint, delivered, incomingEnergy, energyLost,
                tissueImpulseMult, bulletStopped, p.Magnitude);
        }

        /// <summary>
        /// Applies energy-lost proportional impulse via AddForceAtPosition on parent ragdoll Rigidbody
        /// and registers a bounded local-segment flinch if the target stays alive.
        /// </summary>
        public static void ApplyImpactAndFlinch(
            ArenaTarget target,
            HitZone zone,
            Vector3 hitPoint,
            Vector3 shotDirection,
            float incomingEnergy,
            float energyLost,
            float tissueImpulseMult,
            bool bulletStopped,
            float momentumNs = -1f)
        {
            if (target == null || target.Body == null || zone == null) return;
            if (PlayerSandboxController.IsProtectedPlayer(target)) return;

            Rigidbody rb = zone.Body;
            if (rb == null || rb.isKinematic) return;

            bool targetAlive = !target.Body.Dead;
            AnatomicalRegion region = BodyDeformationSystem.MapRegion(zone.Region);
            BallisticImpulseOutput imp = TryConsumePendingArmorOutcome(target, out ArmorOutcome armorOutcome, out float backfaceTrauma)
                ? BallisticHitReactionModel.EvaluateImpactAndFlinch(
                    region, incomingEnergy, energyLost, tissueImpulseMult, bulletStopped, targetAlive, armorOutcome, backfaceTrauma)
                : BallisticHitReactionModel.EvaluateImpactAndFlinch(
                    region, incomingEnergy, energyLost, tissueImpulseMult, bulletStopped, targetAlive);

            if (momentumNs >= 0f)
            {
                // The bullet pushes with the momentum it lost and nothing more. The visible jerk of a living man is
                // his own reflex, driven by the bounded flinch below.
                imp = BallisticHitReactionModel.WithDeliveredMomentum(imp, momentumNs);
            }
            ApplyImpulseOutput(target, zone, rb, region, hitPoint, shotDirection, targetAlive, in imp);
        }

        /// <summary>
        /// Armor-aware overload aligning kinetic impulse and bounded local flinch with
        /// armor plate/helmet outcomes and backface blunt trauma (T9).
        /// </summary>
        public static void ApplyImpactAndFlinch(
            ArenaTarget target,
            HitZone zone,
            Vector3 hitPoint,
            Vector3 shotDirection,
            float incomingEnergy,
            float energyLost,
            float tissueImpulseMult,
            bool bulletStopped,
            ArmorOutcome armorOutcome,
            float backfaceTrauma)
        {
            if (target == null || target.Body == null || zone == null) return;
            if (PlayerSandboxController.IsProtectedPlayer(target)) return;

            Rigidbody rb = zone.Body;
            if (rb == null || rb.isKinematic) return;

            bool targetAlive = !target.Body.Dead;
            AnatomicalRegion region = BodyDeformationSystem.MapRegion(zone.Region);
            BallisticImpulseOutput imp = BallisticHitReactionModel.EvaluateImpactAndFlinch(
                region, incomingEnergy, energyLost, tissueImpulseMult, bulletStopped, targetAlive, armorOutcome, backfaceTrauma);

            ApplyImpulseOutput(target, zone, rb, region, hitPoint, shotDirection, targetAlive, in imp);
        }

        private static void ApplyImpulseOutput(
            ArenaTarget target,
            HitZone zone,
            Rigidbody rb,
            AnatomicalRegion region,
            Vector3 hitPoint,
            Vector3 shotDirection,
            bool targetAlive,
            in BallisticImpulseOutput imp)
        {
            Vector3 dir = shotDirection.sqrMagnitude > 1e-6f ? shotDirection.normalized : zone.transform.forward;
            Vector3 linImpulse = dir * imp.LinearImpulseNs;
            if (!float.IsNaN(linImpulse.x) && !float.IsNaN(linImpulse.y) && !float.IsNaN(linImpulse.z))
            {
                rb.AddForceAtPosition(linImpulse, hitPoint, ForceMode.Impulse);
            }

            Vector3 lever = hitPoint - rb.worldCenterOfMass;
            Vector3 torqueAxis = region == AnatomicalRegion.Head
                ? (Vector3.Cross(Vector3.up, dir) + Vector3.Cross(lever, dir) * 3.5f)
                : Vector3.Cross(lever, dir);
            if (torqueAxis.sqrMagnitude < 1e-4f)
            {
                torqueAxis = Vector3.Cross(Vector3.up, dir);
            }
            if (torqueAxis.sqrMagnitude < 1e-5f)
            {
                torqueAxis = zone.transform.right;
            }
            torqueAxis.Normalize();

            // Apply initial angular snap proportional to lost energy (scaled conservatively on live soldiers so body stays upright)
            float initTorqueScale = targetAlive ? 0.55f : 1.0f;
            Vector3 torqueVec = torqueAxis * (imp.TorqueImpulseNm * initTorqueScale);
            if (!float.IsNaN(torqueVec.x) && !float.IsNaN(torqueVec.y) && !float.IsNaN(torqueVec.z))
            {
                rb.AddTorque(torqueVec, ForceMode.Impulse);
            }

            // While target stays alive, engage localized bounded flinch with spring-damped return
            if (imp.ApplyLocalFlinch && Instance != null)
            {
                Instance.StartOrUpdateFlinch(target, zone, rb, torqueAxis, in imp);
            }
        }

        private void StartOrUpdateFlinch(ArenaTarget target, HitZone zone, Rigidbody rb, Vector3 torqueAxis, in BallisticImpulseOutput imp)
        {
            if (target.Vitals != null && target.Vitals.Consciousness < 0.25f) return;

            int freeIdx = -1;
            int oldestIdx = 0;
            float oldestRatio = -1f;

            for (int i = 0; i < MaxActiveSlots; i++)
            {
                if (slots[i].Active)
                {
                    if (slots[i].Zone == zone)
                    {
                        // Refresh existing segment flinch without drifting rest orientation!
                        slots[i].WorldTorqueAxis = torqueAxis;
                        slots[i].MaxAngleDeg = imp.FlinchMaxAngleDeg;
                        slots[i].TargetAngleDeg = Mathf.Min(imp.FlinchMaxAngleDeg, Mathf.Max(slots[i].TargetAngleDeg, imp.FlinchTargetAngleDeg));
                        slots[i].ReturnStiffness = imp.ReturnStiffness;
                        slots[i].ReturnDamping = imp.ReturnDamping;
                        slots[i].Elapsed = 0f;
                        slots[i].Duration = imp.FlinchDurationSec;
                        return;
                    }
                    float ratio = slots[i].Duration > 0.01f ? (slots[i].Elapsed / slots[i].Duration) : 1f;
                    if (ratio > oldestRatio)
                    {
                        oldestRatio = ratio;
                        oldestIdx = i;
                    }
                }
                else if (freeIdx < 0)
                {
                    freeIdx = i;
                }
            }

            int idx = freeIdx >= 0 ? freeIdx : oldestIdx;
            if (!slots[idx].Active) activeCount++;

            Transform tf = zone.transform;
            slots[idx] = new FlinchSlot
            {
                Active = true,
                Target = target,
                Zone = zone,
                Body = rb,
                ParentTf = tf.parent,
                RestLocalRotation = tf.localRotation,
                WorldTorqueAxis = torqueAxis,
                MaxAngleDeg = imp.FlinchMaxAngleDeg,
                TargetAngleDeg = imp.FlinchTargetAngleDeg,
                Elapsed = 0f,
                Duration = imp.FlinchDurationSec,
                ReturnStiffness = imp.ReturnStiffness,
                ReturnDamping = imp.ReturnDamping
            };
        }

        private void FixedUpdate()
        {
            if (activeCount <= 0) return;
            float dt = Time.fixedDeltaTime;
            if (dt <= 0f) return;

            int remaining = 0;
            for (int i = 0; i < MaxActiveSlots; i++)
            {
                if (!slots[i].Active) continue;

                ref FlinchSlot s = ref slots[i];
                if (s.Target == null || s.Target.Body == null || s.Target.Body.Dead
                    || s.Zone == null || s.Body == null || s.Body.isKinematic || s.Zone.Lost || s.Zone.Severed)
                {
                    s.Active = false;
                    continue;
                }

                s.Elapsed += dt;
                if (s.Elapsed >= s.Duration)
                {
                    s.Active = false;
                    continue;
                }

                remaining++;
                float t = s.Elapsed / s.Duration;

                // Measure current local angular excursion relative to rest posture (strictly capped!)
                Quaternion curLocal = s.Zone.transform.localRotation;
                float currentAngleDeg = Quaternion.Angle(s.RestLocalRotation, curLocal);

                // Phase 1 (0..26%): brief local flinch kick ONLY while below angle cap
                if (t < 0.26f)
                {
                    if (currentAngleDeg < s.TargetAngleDeg)
                    {
                        float kickStrength = (1f - currentAngleDeg / Mathf.Max(1f, s.MaxAngleDeg)) * 18f;
                        Vector3 kick = s.WorldTorqueAxis * kickStrength;
                        if (!float.IsNaN(kick.x))
                        {
                            s.Body.AddTorque(kick, ForceMode.Acceleration);
                        }
                    }
                    else
                    {
                        // Hard angle cap brake: damp overshoot immediately so head/torso/limb never flips unnaturally
                        s.Body.angularVelocity *= 0.72f;
                    }
                }
                else
                {
                    // Phase 2 (26..100%): smooth spring-damped return toward rest local orientation (no full-body limpness!)
                    Quaternion restWorld = s.ParentTf != null ? (s.ParentTf.rotation * s.RestLocalRotation) : s.RestLocalRotation;
                    Quaternion delta = restWorld * Quaternion.Inverse(s.Body.rotation);
                    delta.ToAngleAxis(out float angleDeg, out Vector3 axis);
                    if (angleDeg > 180f) angleDeg -= 360f;
                    if (Mathf.Abs(angleDeg) > 0.35f && axis.sqrMagnitude > 1e-4f && !float.IsNaN(axis.x))
                    {
                        float clampedDeg = Mathf.Clamp(angleDeg, -s.MaxAngleDeg, s.MaxAngleDeg);
                        Vector3 springTorque = axis.normalized * (clampedDeg * Deg2Rad * s.ReturnStiffness)
                            - s.Body.angularVelocity * s.ReturnDamping;
                        springTorque = Vector3.ClampMagnitude(springTorque, 48f);
                        if (!float.IsNaN(springTorque.x))
                        {
                            s.Body.AddTorque(springTorque, ForceMode.Acceleration);
                        }
                    }
                }
            }
            activeCount = remaining;
        }
    }
}
