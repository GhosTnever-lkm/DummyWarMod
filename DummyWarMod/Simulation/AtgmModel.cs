using System;

namespace DummyWarMod.Simulation
{
    public enum AtgmAttackMode
    {
        TopAttack = 0,
        Direct = 1
    }

    public struct AtgmLockState
    {
        public float LockProgress01;
        public bool IsLocked;
        public float TargetRangeM;
        public AtgmAttackMode Mode;
    }

    public enum AtgmGuidanceStatus { Tracking = 0, Degraded = 1, LostLock = 2 }

    public struct AtgmGuidanceQuality
    {
        public AtgmGuidanceStatus Status;
        public float TrackingQuality01;
        public float DriftOffsetMeters;
        public bool AbortToBallistic;
    }

    /// <summary>
    /// Pure simulation model for shoulder-fired Anti-Tank Guided Missile (ATGM Cornet-M / Javelin):
    /// - 1.6s CLU target lock-on with range gating (12..280m)
    /// - Lofted Top-Attack trajectory (+18.5m apex then steep terminal dive onto roof armor) vs Direct attack
    /// - Top-armor penetration multiplier (1.85x) &amp; rear backblast danger cone (6.5m, +/-35 deg)
    /// </summary>
    public static class AtgmModel
    {
        public const float LockDurationSec = 1.6f;
        public const float MinRangeM = 12f;
        public const float MaxRangeM = 280f;
        public const float MissileSpeedMps = 46f;
        public const float TopAttackApexMeters = 18.5f;
        public const float TopAttackDiveHorizontalM = 18f;
        public const float TopAttackDamageMult = 1.85f;
        public const float DirectDamageMult = 1.15f;
        public const float BaseWarheadPower = 9.5f;
        public const float WarheadSplashRadiusM = 6.2f;
        public const float BackblastRangeM = 6.5f;
        public const float BackblastCosHalfAngle = 0.819152f; // cos(35 deg)

        public static AtgmLockState StepLockOn(
            float currentProgress01,
            bool hasTargetInReticle,
            float targetRangeM,
            AtgmAttackMode mode,
            float dt)
        {
            if (float.IsNaN(currentProgress01) || float.IsInfinity(currentProgress01)) currentProgress01 = 0f;
            if (float.IsNaN(dt) || float.IsInfinity(dt) || dt < 0f) dt = 0f;
            if (float.IsNaN(targetRangeM) || float.IsInfinity(targetRangeM)) targetRangeM = 0f;

            bool validRange = hasTargetInReticle && targetRangeM >= MinRangeM && targetRangeM <= MaxRangeM;
            float next = validRange
                ? currentProgress01 + dt / LockDurationSec
                : currentProgress01 - dt * 1.4f;

            if (next < 0f) next = 0f;
            if (next > 1f) next = 1f;

            return new AtgmLockState
            {
                LockProgress01 = next,
                IsLocked = validRange && next >= 0.999f,
                TargetRangeM = validRange ? targetRangeM : 0f,
                Mode = mode
            };
        }

        public static SimVec3 ComputeGuidancePoint(
            SimVec3 missilePos,
            SimVec3 targetPos,
            AtgmAttackMode mode,
            bool climbedApex,
            out bool nowClimbedApex)
        {
            nowClimbedApex = climbedApex;
            missilePos = new SimVec3(SimMath.Sanitize(missilePos.X), SimMath.Sanitize(missilePos.Y), SimMath.Sanitize(missilePos.Z));
            targetPos = new SimVec3(SimMath.Sanitize(targetPos.X), SimMath.Sanitize(targetPos.Y), SimMath.Sanitize(targetPos.Z));
            if (mode == AtgmAttackMode.Direct)
            {
                return new SimVec3(targetPos.X, targetPos.Y + 1.1f, targetPos.Z);
            }

            float dx = targetPos.X - missilePos.X;
            float dz = targetPos.Z - missilePos.Z;
            float horizDist = (float)Math.Sqrt(dx * dx + dz * dz);
            float apexY = targetPos.Y + TopAttackApexMeters;

            if (!climbedApex)
            {
                if (horizDist <= TopAttackDiveHorizontalM || missilePos.Y >= apexY - 2.5f)
                {
                    nowClimbedApex = true;
                }
                else
                {
                    // Loft smoothly toward high cruise corridor ahead of missile
                    float blend = 0.45f;
                    return new SimVec3(
                        missilePos.X + dx * blend,
                        apexY,
                        missilePos.Z + dz * blend);
                }
            }

            // Terminal steep top-attack dive onto turret roof
            return new SimVec3(targetPos.X, targetPos.Y + 1.2f, targetPos.Z);
        }

        public static float ComputeArmorDamagePower(float basePower, AtgmAttackMode mode, bool hitTopRoof)
        {
            if (float.IsNaN(basePower) || float.IsInfinity(basePower) || basePower <= 0f) return 0f;
            if (mode == AtgmAttackMode.TopAttack && hitTopRoof)
                return basePower * TopAttackDamageMult;
            return basePower * DirectDamageMult;
        }

        /// <summary>
        /// Evaluates rear backblast hazard [0..1] for any soldier standing behind the ATGM launcher.
        /// </summary>
        public static float EvaluateBackblastHazard(SimVec3 launcherPos, SimVec3 launcherForward, SimVec3 bystanderPos)
        {
            if (float.IsNaN(launcherPos.X) || float.IsInfinity(launcherPos.X) ||
                float.IsNaN(launcherPos.Y) || float.IsInfinity(launcherPos.Y) ||
                float.IsNaN(launcherPos.Z) || float.IsInfinity(launcherPos.Z) ||
                float.IsNaN(launcherForward.X) || float.IsInfinity(launcherForward.X) ||
                float.IsNaN(launcherForward.Y) || float.IsInfinity(launcherForward.Y) ||
                float.IsNaN(launcherForward.Z) || float.IsInfinity(launcherForward.Z) ||
                float.IsNaN(bystanderPos.X) || float.IsInfinity(bystanderPos.X) ||
                float.IsNaN(bystanderPos.Y) || float.IsInfinity(bystanderPos.Y) ||
                float.IsNaN(bystanderPos.Z) || float.IsInfinity(bystanderPos.Z))
                return 0f;

            SimVec3 toBystander = new SimVec3(
                bystanderPos.X - launcherPos.X,
                bystanderPos.Y - launcherPos.Y,
                bystanderPos.Z - launcherPos.Z);
            float distSq = toBystander.X * toBystander.X + toBystander.Y * toBystander.Y + toBystander.Z * toBystander.Z;
            if (float.IsNaN(distSq) || float.IsInfinity(distSq) || distSq < 0.01f || distSq > BackblastRangeM * BackblastRangeM) return 0f;

            float dist = (float)Math.Sqrt(distSq);
            float fwdLen = (float)Math.Sqrt(
                launcherForward.X * launcherForward.X +
                launcherForward.Y * launcherForward.Y +
                launcherForward.Z * launcherForward.Z);
            if (fwdLen < 1e-4f) return 0f;

            // Rear direction is -launcherForward
            float rearDot = (-(launcherForward.X * toBystander.X + launcherForward.Y * toBystander.Y + launcherForward.Z * toBystander.Z)) / (fwdLen * dist);
            if (rearDot < BackblastCosHalfAngle) return 0f;

            float distFactor = 1f - (dist / BackblastRangeM);
            float angleFactor = (rearDot - BackblastCosHalfAngle) / (1f - BackblastCosHalfAngle);
            float intensity = distFactor * (0.45f + 0.55f * angleFactor);
            if (float.IsNaN(intensity) || float.IsInfinity(intensity)) return 0f;
            return intensity < 0f ? 0f : (intensity > 1f ? 1f : intensity);
        }

        public static AtgmGuidanceQuality EvaluateGuidanceDisruption(float operatorSuppression01, bool smokeObscuringLos, bool hasClearLineOfSight, float secondsWithoutLos, float targetRangeM, float targetSpeedMps = 0f)
        {
            float sup = (float.IsNaN(operatorSuppression01) || float.IsInfinity(operatorSuppression01)) ? 0f : SimMath.Clamp01(operatorSuppression01);
            float noLos = (float.IsNaN(secondsWithoutLos) || float.IsInfinity(secondsWithoutLos) || secondsWithoutLos < 0f) ? 0f : secondsWithoutLos;
            float range = (float.IsNaN(targetRangeM) || float.IsInfinity(targetRangeM) || targetRangeM < 0f) ? MaxRangeM : targetRangeM;
            float speed = (float.IsNaN(targetSpeedMps) || float.IsInfinity(targetSpeedMps) || targetSpeedMps < 0f) ? 0f : targetSpeedMps;
            if (range > MaxRangeM * 1.1f || (!hasClearLineOfSight && noLos >= 1.8f) || (smokeObscuringLos && sup >= 0.80f))
                return new AtgmGuidanceQuality { Status = AtgmGuidanceStatus.LostLock, TrackingQuality01 = 0f, DriftOffsetMeters = 6.5f, AbortToBallistic = true };
            float q = 1f - sup * 0.55f - (smokeObscuringLos ? 0.35f : 0f) - (!hasClearLineOfSight ? SimMath.Clamp01(noLos / 2.0f) * 0.55f : 0f) - SimMath.Clamp01(speed / 30f) * 0.15f;
            q = SimMath.Clamp01(q);
            if (q <= 0.18f)
                return new AtgmGuidanceQuality { Status = AtgmGuidanceStatus.LostLock, TrackingQuality01 = q, DriftOffsetMeters = 6.0f, AbortToBallistic = true };
            float drift = (1f - q) * 4.2f;
            AtgmGuidanceStatus st = (q < 0.72f || smokeObscuringLos || !hasClearLineOfSight || sup >= 0.40f) ? AtgmGuidanceStatus.Degraded : AtgmGuidanceStatus.Tracking;
            return new AtgmGuidanceQuality { Status = st, TrackingQuality01 = q, DriftOffsetMeters = drift, AbortToBallistic = false };
        }

        public static SimVec3 ApplyGuidanceDrift(SimVec3 idealPoint, float driftOffsetMeters, int seed, float timeSec)
        {
            float d = (float.IsNaN(driftOffsetMeters) || float.IsInfinity(driftOffsetMeters) || driftOffsetMeters <= 0f) ? 0f : SimMath.Clamp(driftOffsetMeters, 0f, 10f);
            float t = SimMath.Sanitize(timeSec);
            float phase = (seed & 255) * 0.17f;
            return new SimVec3(SimMath.Sanitize(idealPoint.X) + (float)Math.Sin(t * 3.1f + phase) * d, SimMath.Sanitize(idealPoint.Y) + (float)Math.Cos(t * 2.3f + phase) * d * 0.45f, SimMath.Sanitize(idealPoint.Z) + (float)Math.Cos(t * 2.7f - phase) * d);
        }
    }
}
