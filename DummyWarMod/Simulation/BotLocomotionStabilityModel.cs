using System;

namespace DummyWarMod.Simulation
{
    public struct TransientSupportSpec
    {
        public bool Active;
        public float SupportScale01;
        public float UprightDamperScale;
    }

    public struct BalanceDampingSpec
    {
        public bool Active;
        public float SlerpDamperMult;
        public float ComOvershootDampGain;
    }

    public struct HeadingTurnSpec
    {
        public float MaxYawDegPerSec;
        public float TurnSpeedSlowdown01;
    }

    /// <summary>
    /// Pure deterministic active-ragdoll stability model for bot locomotion.
    /// Fixes:
    ///   - One-leg transient ungrounding collapses (grace window when foot contact flickers during stepping)
    ///   - Roly-poly ("неваляшка") pendulum sway via near-critical balanceJoint damping & CoM overshoot control
    ///   - Back-and-forth spinning via biomechanical yaw rate limits, facing deadzone/slew hysteresis, and obstacle side commitment
    ///   - False "missed step" falls on sharp turns while preserving full crispness on bullet hits / leg injuries.
    /// Zero UnityEngine dependencies.
    /// </summary>
    public static class BotLocomotionStabilityModel
    {
        public const float SingleLegGraceSec = 0.14f;
        public const float ImpactSupportYieldSec = 0.35f;
        public const float ImpactDampYieldSec = 0.40f;
        public const float ImpactCatchYieldSec = 0.75f;
        public const float AvoidSideCommitDurationSec = 0.35f;
        public const float FacingDeadzoneDeg = 6.0f;

        public static TransientSupportSpec EvaluateTransientSupport(
            bool foot0Contact,
            bool foot1Contact,
            bool recovering,
            bool fallingOrProne,
            float secondsSinceGrounded,
            float secondsSinceImpact,
            float pelvisUpY,
            float pelvisHeight,
            float standHeight)
        {
            if (foot0Contact || foot1Contact || recovering || fallingOrProne)
                return default;

            float sinceGround = SimMath.Sanitize(secondsSinceGrounded, 99f);
            float sinceHit = SimMath.Sanitize(secondsSinceImpact, 0f);
            float upY = SimMath.Sanitize(pelvisUpY, 0f);
            float pH = SimMath.Sanitize(pelvisHeight, 0f);
            float sH = SimMath.Sanitize(standHeight, 0.92f);

            if (sinceGround < 0f || sinceGround > SingleLegGraceSec)
                return default;
            if (sinceHit < ImpactSupportYieldSec)
                return default;
            if (upY < 0.60f)
                return default;
            if (pH > sH + 0.18f || pH < 0.25f)
                return default;

            float t = SimMath.Clamp01(sinceGround / SingleLegGraceSec);
            float scale = 1.0f - 0.75f * t; // smooth decay 1.0 -> 0.25 over 0.14s
            return new TransientSupportSpec
            {
                Active = true,
                SupportScale01 = scale,
                UprightDamperScale = 0.85f + 0.45f * (1f - t)
            };
        }

        public static BalanceDampingSpec EvaluateBalanceDamping(
            bool isPlayer,
            bool recovering,
            float authority,
            float secondsSinceImpact,
            float horizSpeed,
            float balanceError)
        {
            if (recovering)
                return default;

            float auth = SimMath.Clamp01(SimMath.Sanitize(authority, 0f));
            float sinceHit = SimMath.Sanitize(secondsSinceImpact, 0f);
            float spd = Math.Max(0f, SimMath.Sanitize(horizSpeed, 0f));
            float bErr = Math.Max(0f, SimMath.Sanitize(balanceError, 0f));

            if (auth < 0.30f || sinceHit < ImpactDampYieldSec || bErr > 0.75f)
                return default;

            // Player gets a gentler boost to preserve snappy manual feel; AI bots get athletic near-critical damping.
            float speedT = SimMath.Clamp01(spd / 3.2f);
            float errFade = bErr <= 0.45f ? 1.0f : SimMath.Clamp01(1f - (bErr - 0.45f) / 0.30f);
            float baseBoost = isPlayer ? 1.25f : SimMath.Lerp(1.65f, 1.45f, speedT);
            float mult = SimMath.Lerp(1.0f, baseBoost, auth * (0.65f + 0.35f * errFade));
            float comGain = (isPlayer ? 1.2f : 2.8f) * auth * errFade;

            return new BalanceDampingSpec
            {
                Active = mult > 1.01f,
                SlerpDamperMult = mult,
                ComOvershootDampGain = comGain
            };
        }

        public static HeadingTurnSpec EvaluateHeadingTurnLimit(
            bool isStrafing,
            bool isMoving,
            bool isFleeing,
            bool isPlayer,
            float currentTurnAngleDeg)
        {
            if (isPlayer)
            {
                return new HeadingTurnSpec
                {
                    MaxYawDegPerSec = 999f,
                    TurnSpeedSlowdown01 = 1.0f
                };
            }

            float maxYaw = isFleeing ? 220f
                : (isStrafing ? 205f
                : (isMoving ? 165f : 140f));

            float absAng = Math.Abs(SimMath.Sanitize(currentTurnAngleDeg, 0f));
            float slow = 1.0f;
            if (isMoving && absAng > 55f)
            {
                float t = SimMath.Clamp01((absAng - 55f) / 95f);
                slow = SimMath.Lerp(1.0f, 0.55f, t);
            }

            return new HeadingTurnSpec
            {
                MaxYawDegPerSec = maxYaw,
                TurnSpeedSlowdown01 = slow
            };
        }

        public static float WrapAngle180(float angleDeg)
        {
            float a = SimMath.Sanitize(angleDeg, 0f);
            a %= 360f;
            if (a > 180f) a -= 360f;
            if (a <= -180f) a += 360f;
            return a;
        }

        public static float DeltaAngleDeg(float currentDeg, float targetDeg)
        {
            return WrapAngle180(SimMath.Sanitize(targetDeg, 0f) - SimMath.Sanitize(currentDeg, 0f));
        }

        public static float EvaluateFacingHysteresis(
            float currentYawDeg,
            float desiredYawDeg,
            float dtSec,
            bool enemyVisible,
            float enemyDistM,
            bool isMoving)
        {
            float cur = WrapAngle180(currentYawDeg);
            float des = WrapAngle180(desiredYawDeg);
            float dt = SimMath.Clamp(SimMath.Sanitize(dtSec, 0.02f), 0.001f, 0.25f);
            float dist = SimMath.Sanitize(enemyDistM, 999f);
            if (dist < 0f) dist = 999f;

            float delta = DeltaAngleDeg(cur, des);
            bool urgentClose = enemyVisible && dist < 15f;

            // Deadzone prevents micro-jitter / back-and-forth head+pelvis oscillation when standing still.
            if (!isMoving && !urgentClose && Math.Abs(delta) < FacingDeadzoneDeg)
                return cur;

            float maxRate = urgentClose ? 250f : (isMoving ? 175f : 130f);
            float maxStep = maxRate * dt;
            if (Math.Abs(delta) <= maxStep)
                return des;

            return WrapAngle180(cur + Math.Sign(delta) * maxStep);
        }

        public static float EvaluateAvoidSideCommit(
            float desiredSideSign,
            float committedSideSign,
            float commitRemainingSec)
        {
            float desired = SimMath.Sanitize(desiredSideSign, 0f);
            float committed = SimMath.Sanitize(committedSideSign, 0f);
            float rem = SimMath.Sanitize(commitRemainingSec, 0f);

            if (rem > 0f && Math.Abs(committed) > 0.5f)
                return committed >= 0f ? 1f : -1f;

            if (Math.Abs(desired) > 0.05f)
                return desired >= 0f ? 1f : -1f;

            return 0f;
        }

        public static bool ShouldCatchMissedStep(
            bool isPlayer,
            float secondsSinceImpact,
            float leg0Strength,
            float leg1Strength,
            float pelvisUpY,
            float balanceError,
            float timeSinceLastCatch)
        {
            if (isPlayer) return false;

            float sinceHit = SimMath.Sanitize(secondsSinceImpact, 0f);
            float l0 = SimMath.Sanitize(leg0Strength, 0f);
            float l1 = SimMath.Sanitize(leg1Strength, 0f);
            float upY = SimMath.Sanitize(pelvisUpY, 0f);
            float bErr = SimMath.Sanitize(balanceError, 99f);
            float sinceCatch = SimMath.Sanitize(timeSinceLastCatch, 0f);

            return sinceHit >= ImpactCatchYieldSec
                && l0 > 0.45f
                && l1 > 0.45f
                && upY > 0.46f
                && bErr < 0.85f
                && sinceCatch > 0.9f;
        }
    }
}
