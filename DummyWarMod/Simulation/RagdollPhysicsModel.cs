using System;

namespace DummyWarMod.Simulation
{
    public enum RagdollSegmentKind
    {
        Head = 0,
        Chest = 1,
        Pelvis = 2,
        UpperArm = 3,
        Forearm = 4,
        Hand = 5,
        Thigh = 6,
        Shin = 7,
        Foot = 8
    }

    public struct SegmentPhysicsSpec
    {
        public float MassKg;
        public float LivingLinearDrag;
        public float LivingAngularDrag;
        public float BaseDeadLinearDrag;
        public float BaseDeadAngularDrag;
        public float MaxAngularVelocity;
        public float MaxDepenetrationVelocity;
        public float LimitSpring;
        public float LimitDamper;
        public float ProjectionDistance;
        public float ProjectionAngle;
        public float BaseSleepThreshold;
    }

    public struct LivingAntiSwayOutput
    {
        public bool Active;
        public float ChestAngularDampFactor;   // 0..1 fraction of relative angular wobble to damp per step
        public float TorsoHorizDampFactor;     // 0..1 fraction of excess horizontal chest-vs-pelvis sway to damp
        public float PelvisTiltDampFactor;     // 0..1 gentle pitch/roll wobble damping on pelvis
    }

    public struct CorpseSettlingOutput
    {
        public float PassiveJointDamper;       // Applied with positionSpring=0 so pose is NEVER pulled to T-pose
        public float LinearDrag;
        public float AngularDrag;
        public float SleepThreshold;
        public bool AllowSleep;
    }

    public struct ImpulseTransferSpec
    {
        public float DirectFraction;           // Fraction applied to struck bone
        public float ParentTransferFraction;   // Fraction transmitted to parent/core for realistic follow-through
        public float MaxSegmentDeltaV;         // Cap to avoid supersonic ragdoll launching
    }

    /// <summary>
    /// Pure-logic physical model for Block 4 (Ragdoll & Character Physics Stabilization Overhaul).
    /// Eliminates top-heavy inverted-pendulum swaying ("wind effect"), extreme PhysX mass-ratio jitter
    /// (vanilla Chest 22kg / Hand 0.8kg = 27.5:1 -> balanced <= 11.6:1), hard limit-bounce oscillation,
    /// and endless corpse micro-twitching while keeping impacts snappy, responsive, and natural.
    /// </summary>
    public static class RagdollPhysicsModel
    {
        public const float HitYieldWindowSec = 0.65f;
        public const float CorpseFreeFallWindowSec = 1.35f;
        public const float CorpseFullSettleWindowSec = 5.5f;
        public const int MinLivingSolverIterations = 20;
        public const int MinLivingSolverVelocityIterations = 5;

        public static SegmentPhysicsSpec GetSegmentSpec(RagdollSegmentKind kind)
        {
            switch (kind)
            {
                case RagdollSegmentKind.Pelvis:
                    return new SegmentPhysicsSpec
                    {
                        MassKg = 15.0f,
                        LivingLinearDrag = 0.06f,
                        LivingAngularDrag = 0.45f,
                        BaseDeadLinearDrag = 0.08f,
                        BaseDeadAngularDrag = 0.75f,
                        MaxAngularVelocity = 12.0f,
                        MaxDepenetrationVelocity = 2.2f,
                        LimitSpring = 220f,
                        LimitDamper = 34f,
                        ProjectionDistance = 0.008f,
                        ProjectionAngle = 5.0f,
                        BaseSleepThreshold = 0.006f
                    };

                case RagdollSegmentKind.Chest:
                    return new SegmentPhysicsSpec
                    {
                        MassKg = 18.5f,
                        LivingLinearDrag = 0.05f,
                        LivingAngularDrag = 0.42f,
                        BaseDeadLinearDrag = 0.08f,
                        BaseDeadAngularDrag = 0.72f,
                        MaxAngularVelocity = 12.5f,
                        MaxDepenetrationVelocity = 2.2f,
                        LimitSpring = 240f,
                        LimitDamper = 38f,
                        ProjectionDistance = 0.008f,
                        ProjectionAngle = 5.0f,
                        BaseSleepThreshold = 0.006f
                    };

                case RagdollSegmentKind.Head:
                    return new SegmentPhysicsSpec
                    {
                        MassKg = 4.6f,
                        LivingLinearDrag = 0.04f,
                        LivingAngularDrag = 0.38f,
                        BaseDeadLinearDrag = 0.10f,
                        BaseDeadAngularDrag = 0.85f,
                        MaxAngularVelocity = 15.0f,
                        MaxDepenetrationVelocity = 2.4f,
                        LimitSpring = 110f,
                        LimitDamper = 18f,
                        ProjectionDistance = 0.007f,
                        ProjectionAngle = 5.5f,
                        BaseSleepThreshold = 0.008f
                    };

                case RagdollSegmentKind.Thigh:
                    return new SegmentPhysicsSpec
                    {
                        MassKg = 7.8f,
                        LivingLinearDrag = 0.05f,
                        LivingAngularDrag = 0.35f,
                        BaseDeadLinearDrag = 0.09f,
                        BaseDeadAngularDrag = 0.75f,
                        MaxAngularVelocity = 13.5f,
                        MaxDepenetrationVelocity = 2.3f,
                        LimitSpring = 165f,
                        LimitDamper = 26f,
                        ProjectionDistance = 0.008f,
                        ProjectionAngle = 5.0f,
                        BaseSleepThreshold = 0.007f
                    };

                case RagdollSegmentKind.Shin:
                    return new SegmentPhysicsSpec
                    {
                        MassKg = 4.2f,
                        LivingLinearDrag = 0.05f,
                        LivingAngularDrag = 0.35f,
                        BaseDeadLinearDrag = 0.10f,
                        BaseDeadAngularDrag = 0.82f,
                        MaxAngularVelocity = 14.5f,
                        MaxDepenetrationVelocity = 2.4f,
                        LimitSpring = 130f,
                        LimitDamper = 22f,
                        ProjectionDistance = 0.008f,
                        ProjectionAngle = 5.0f,
                        BaseSleepThreshold = 0.008f
                    };

                case RagdollSegmentKind.Foot:
                    return new SegmentPhysicsSpec
                    {
                        MassKg = 2.4f,
                        LivingLinearDrag = 0.08f,
                        LivingAngularDrag = 0.50f,
                        BaseDeadLinearDrag = 0.14f,
                        BaseDeadAngularDrag = 0.95f,
                        MaxAngularVelocity = 14.0f,
                        MaxDepenetrationVelocity = 2.0f,
                        LimitSpring = 95f,
                        LimitDamper = 16f,
                        ProjectionDistance = 0.007f,
                        ProjectionAngle = 5.5f,
                        BaseSleepThreshold = 0.010f
                    };

                case RagdollSegmentKind.UpperArm:
                    return new SegmentPhysicsSpec
                    {
                        MassKg = 3.2f,
                        LivingLinearDrag = 0.04f,
                        LivingAngularDrag = 0.32f,
                        BaseDeadLinearDrag = 0.10f,
                        BaseDeadAngularDrag = 0.82f,
                        MaxAngularVelocity = 15.0f,
                        MaxDepenetrationVelocity = 2.4f,
                        LimitSpring = 105f,
                        LimitDamper = 18f,
                        ProjectionDistance = 0.008f,
                        ProjectionAngle = 6.0f,
                        BaseSleepThreshold = 0.008f
                    };

                case RagdollSegmentKind.Forearm:
                    return new SegmentPhysicsSpec
                    {
                        MassKg = 2.3f,
                        LivingLinearDrag = 0.04f,
                        LivingAngularDrag = 0.34f,
                        BaseDeadLinearDrag = 0.12f,
                        BaseDeadAngularDrag = 0.90f,
                        MaxAngularVelocity = 15.5f,
                        MaxDepenetrationVelocity = 2.4f,
                        LimitSpring = 85f,
                        LimitDamper = 15f,
                        ProjectionDistance = 0.007f,
                        ProjectionAngle = 6.0f,
                        BaseSleepThreshold = 0.009f
                    };

                case RagdollSegmentKind.Hand:
                default:
                    return new SegmentPhysicsSpec
                    {
                        MassKg = 1.6f,
                        LivingLinearDrag = 0.06f,
                        LivingAngularDrag = 0.45f,
                        BaseDeadLinearDrag = 0.15f,
                        BaseDeadAngularDrag = 1.05f,
                        MaxAngularVelocity = 16.0f,
                        MaxDepenetrationVelocity = 2.2f,
                        LimitSpring = 65f,
                        LimitDamper = 12f,
                        ProjectionDistance = 0.006f,
                        ProjectionAngle = 6.0f,
                        BaseSleepThreshold = 0.012f
                    };
            }
        }

        public static float ComputeTotalBalancedMassKg()
        {
            return GetSegmentSpec(RagdollSegmentKind.Pelvis).MassKg
                 + GetSegmentSpec(RagdollSegmentKind.Chest).MassKg
                 + GetSegmentSpec(RagdollSegmentKind.Head).MassKg
                 + 2f * (GetSegmentSpec(RagdollSegmentKind.UpperArm).MassKg
                       + GetSegmentSpec(RagdollSegmentKind.Forearm).MassKg
                       + GetSegmentSpec(RagdollSegmentKind.Hand).MassKg
                       + GetSegmentSpec(RagdollSegmentKind.Thigh).MassKg
                       + GetSegmentSpec(RagdollSegmentKind.Shin).MassKg
                       + GetSegmentSpec(RagdollSegmentKind.Foot).MassKg);
        }

        /// <summary>
        /// Computes subtle anti-sway stabilization for a living, standing, grounded character.
        /// Immediately yields (Active=false) on hits, stagger, falling, prone, or low foot support
        /// so ballistic impacts and tumbles feel 100% crisp and un-damped.
        /// </summary>
        public static LivingAntiSwayOutput EvaluateLivingAntiSway(
            bool isDead,
            bool isGrounded,
            bool canStand,
            bool isProne,
            float supportStrength,
            float requestedHorizSpeed,
            float secondsSinceImpact,
            float staggerMagnitude,
            float balanceError)
        {
            if (float.IsNaN(supportStrength) || float.IsInfinity(supportStrength)) supportStrength = 0f;
            if (float.IsNaN(requestedHorizSpeed) || float.IsInfinity(requestedHorizSpeed)) requestedHorizSpeed = 0f;
            if (float.IsNaN(secondsSinceImpact) || float.IsInfinity(secondsSinceImpact)) secondsSinceImpact = 0f;
            if (float.IsNaN(staggerMagnitude) || float.IsInfinity(staggerMagnitude)) staggerMagnitude = 0f;
            if (float.IsNaN(balanceError) || float.IsInfinity(balanceError)) balanceError = 0f;
            supportStrength = SimMath.Sanitize(supportStrength); requestedHorizSpeed = SimMath.Sanitize(requestedHorizSpeed); secondsSinceImpact = SimMath.Sanitize(secondsSinceImpact); staggerMagnitude = SimMath.Sanitize(staggerMagnitude); balanceError = SimMath.Sanitize(balanceError);
            if (isDead || !isGrounded || !canStand || isProne)
                return default;

            if (float.IsNaN(supportStrength) || float.IsInfinity(supportStrength) || supportStrength < 0.55f)
                return default;

            if (float.IsNaN(secondsSinceImpact) || secondsSinceImpact < HitYieldWindowSec)
                return default;

            if (!float.IsNaN(staggerMagnitude) && staggerMagnitude > 0.35f)
                return default;

            if (!float.IsNaN(balanceError) && balanceError > 0.62f)
                return default;

            float safeSpeed = (float.IsNaN(requestedHorizSpeed) || requestedHorizSpeed < 0f) ? 0f : requestedHorizSpeed;
            // Stronger stabilization when standing still/aiming (eliminating idle wind-sway), lighter while sprinting
            float idleFactor = 1f - Clamp01(safeSpeed / 3.8f);
            float supportFactor = Clamp01((supportStrength - 0.55f) / 0.45f);
            float errRollOff = balanceError <= 0.38f ? 1f : (1f - Clamp01((balanceError - 0.38f) / 0.24f));
            float weight = (0.48f + 0.52f * idleFactor) * supportFactor * (0.35f + 0.65f * errRollOff);

            return new LivingAntiSwayOutput
            {
                Active = weight > 0.05f,
                ChestAngularDampFactor = 0.22f * weight,
                TorsoHorizDampFactor = 0.18f * weight,
                PelvisTiltDampFactor = 0.16f * weight
            };
        }

        /// <summary>
        /// Progressive passive ligament damping for dead bodies.
        /// Keeps the initial drop (0..1.35s) fast and realistic, then smoothly damps residual
        /// micro-oscillation as kinetic energy drops so corpses settle into natural resting poses
        /// without ever locking limbs rigid or pulling them toward a rest pose.
        /// </summary>
        public static CorpseSettlingOutput EvaluateCorpseSettling(
            float deadForSeconds,
            float linearSpeed,
            float angularSpeed,
            float segmentMassKg,
            bool recentlyDisturbed)
        {
            float safeMass = (float.IsNaN(segmentMassKg) || float.IsInfinity(segmentMassKg) || segmentMassKg <= 0.1f) ? 2.0f : segmentMassKg;
            float safeDeadFor = (float.IsNaN(deadForSeconds) || float.IsInfinity(deadForSeconds) || deadForSeconds < 0f) ? 0f : deadForSeconds;
            float safeLin = (float.IsNaN(linearSpeed) || float.IsInfinity(linearSpeed) || linearSpeed < 0f) ? 0f : linearSpeed;
            float safeAng = (float.IsNaN(angularSpeed) || float.IsInfinity(angularSpeed) || angularSpeed < 0f) ? 0f : angularSpeed;

            if (recentlyDisturbed || safeDeadFor < CorpseFreeFallWindowSec)
            {
                return new CorpseSettlingOutput
                {
                    PassiveJointDamper = safeMass * 0.18f,
                    LinearDrag = 0.08f,
                    AngularDrag = 0.70f,
                    SleepThreshold = 0.005f,
                    AllowSleep = false
                };
            }

            // Progress 0..1 after initial drop completes
            float timeProgress = Clamp01((safeDeadFor - CorpseFreeFallWindowSec) / (CorpseFullSettleWindowSec - CorpseFreeFallWindowSec));
            // Only engage stronger settling damping when the body is actually slowing down (not tumbling down stairs!)
            float calmLinear = 1f - Clamp01((safeLin - 0.18f) / 0.65f);
            float calmAngular = 1f - Clamp01((safeAng - 0.35f) / 1.40f);
            float calm = calmLinear * calmAngular;

            float settle = timeProgress * calm;

            float passiveDamper = safeMass * (0.20f + 0.58f * settle);
            float linDrag = 0.08f + 0.34f * settle;
            float angDrag = 0.72f + 1.35f * settle;
            float sleepThresh = 0.006f + 0.022f * settle;

            bool allowSleep = safeDeadFor >= 2.6f && safeLin < 0.12f && safeAng < 0.25f;

            return new CorpseSettlingOutput
            {
                PassiveJointDamper = passiveDamper,
                LinearDrag = linDrag,
                AngularDrag = angDrag,
                SleepThreshold = sleepThresh,
                AllowSleep = allowSleep
            };
        }

        public static ImpulseTransferSpec EvaluateImpulseTransfer(float energy, float hitMassKg, float parentMassKg, bool isDead)
        {
            float safeHit = (float.IsNaN(hitMassKg) || float.IsInfinity(hitMassKg) || hitMassKg < 0.5f) ? 1.6f : hitMassKg;
            float safeParent = (float.IsNaN(parentMassKg) || float.IsInfinity(parentMassKg) || parentMassKg < 1.0f) ? 15.0f : parentMassKg;
            float ratio = Clamp01(safeHit / (safeHit + safeParent));

            // Lighter limbs pass more follow-through into their parent segment so they don't whip unnaturally
            float direct = 0.52f + 0.36f * ratio;
            float parent = (1f - direct) * (isDead ? 0.75f : 0.60f);
            float safeEnergy = (float.IsNaN(energy) || float.IsInfinity(energy) || energy < 0f) ? 0.5f : energy;
            float maxDv = isDead ? (3.2f + Clamp01(safeEnergy / 6.0f) * 3.8f) : (2.2f + Clamp01(safeEnergy / 6.0f) * 2.4f);

            return new ImpulseTransferSpec
            {
                DirectFraction = direct,
                ParentTransferFraction = parent,
                MaxSegmentDeltaV = maxDv
            };
        }

        private static float Clamp01(float v)
        {
            if (float.IsNaN(v) || v <= 0f) return 0f;
            if (v >= 1f) return 1f;
            return v;
        }
    }
}
