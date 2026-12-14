using System;

namespace DummyWarMod.Simulation
{
    public enum GunshipState
    {
        Orbiting = 0,
        Strafing = 1,
        EvadingFlares = 2,
        Crashing = 3
    }

    public struct GunshipOrbitStep
    {
        public float X;
        public float Y;
        public float Z;
        public float YawDeg;
        public float RollBankDeg;
    }

    public struct ManpadsLockState
    {
        public float LockProgress01;
        public bool IsLocked;
        public float SeekerToneHz;
    }

    /// <summary>
    /// Pure-logic model for Attack Gunship (Mi-24P) CAS with infrared flares (LTC)
    /// and shoulder-fired MANPADS ("Igla-S") IR lock-on &amp; flare decoy physics.
    /// </summary>
    public static class AirSupportModel
    {
        public const int MaxGunships = 2;
        public const int MaxMissiles = 4;
        public const float GunshipMaxHp = 650f;
        public const float GunshipOrbitAlt = 29f;
        public const float GunshipOrbitRadius = 38f;
        public const float ManpadsLockTimeSec = 2.0f;
        public const float ManpadsMaxRange = 180f;
        public const float ManpadsMissileSpeed = 78f;

        public static GunshipOrbitStep ComputeOrbitPose(
            float centerX, float centerZ, float orbitAngleRad, float orbitRadius, float altitude, float angularSpeedRadPerSec)
        {
            centerX = SimMath.Sanitize(centerX); centerZ = SimMath.Sanitize(centerZ); orbitAngleRad = SimMath.Sanitize(orbitAngleRad); orbitRadius = SimMath.Sanitize(orbitRadius); altitude = SimMath.Sanitize(altitude); angularSpeedRadPerSec = SimMath.Sanitize(angularSpeedRadPerSec);
            float r = SimMath.Clamp(orbitRadius, 18f, 80f);
            float x = centerX + (float)Math.Cos(orbitAngleRad) * r;
            float z = centerZ + (float)Math.Sin(orbitAngleRad) * r;

            // Tangent direction along orbit
            float tx = -(float)Math.Sin(orbitAngleRad) * (angularSpeedRadPerSec >= 0f ? 1f : -1f);
            float tz = (float)Math.Cos(orbitAngleRad) * (angularSpeedRadPerSec >= 0f ? 1f : -1f);
            float yaw = (float)(Math.Atan2(tx, tz) * (180.0 / Math.PI));

            return new GunshipOrbitStep
            {
                X = x,
                Y = altitude,
                Z = z,
                YawDeg = yaw,
                RollBankDeg = angularSpeedRadPerSec >= 0f ? -18f : 18f
            };
        }

        public static ManpadsLockState StepManpadsLock(
            float currentProgress01, bool targetInReticle, float targetDistMeters, float dt)
        {
            if (float.IsNaN(currentProgress01) || float.IsInfinity(currentProgress01)) currentProgress01 = 0f;
            if (float.IsNaN(targetDistMeters) || float.IsInfinity(targetDistMeters)) targetDistMeters = 0f;
            if (float.IsNaN(dt) || float.IsInfinity(dt)) dt = 0f;
            currentProgress01 = SimMath.Sanitize(currentProgress01); targetDistMeters = SimMath.Sanitize(targetDistMeters); dt = SimMath.SafeDt(dt);
            float p = currentProgress01;
            if (targetInReticle && targetDistMeters > 8f && targetDistMeters <= ManpadsMaxRange)
            {
                p = SimMath.Clamp(p + SimMath.Clamp(dt, 0f, 0.25f) / ManpadsLockTimeSec, 0f, 1f);
            }
            else
            {
                p = Math.Max(0f, p - SimMath.Clamp(dt, 0f, 0.25f) * 1.4f);
            }

            bool locked = p >= 0.999f;
            float toneHz = locked ? 1680f : (520f + p * 740f);
            return new ManpadsLockState
            {
                LockProgress01 = p,
                IsLocked = locked,
                SeekerToneHz = toneHz
            };
        }

        /// <summary>
        /// Evaluates whether an active flare salvo decoys an incoming IR MANPADS missile.
        /// Higher flare count and closer flare deployment increase decoy probability (capped at 72%).
        /// </summary>
        public static float ComputeFlareDecoyChance(int activeFlaresNearTarget, float missileDistToTarget)
        {
            if (float.IsNaN(missileDistToTarget) || float.IsInfinity(missileDistToTarget)) missileDistToTarget = 0f;
            missileDistToTarget = SimMath.Sanitize(missileDistToTarget);
            if (activeFlaresNearTarget <= 0) return 0f;
            float baseChance = Math.Min(0.72f, activeFlaresNearTarget * 0.22f);
            float distFactor = missileDistToTarget > 12f && missileDistToTarget < 65f ? 1.0f : 0.45f;
            return SimMath.Clamp(baseChance * distFactor, 0f, 0.72f);
        }

        public static bool ShouldGunshipPopFlares(float hpFraction, bool missileIncoming, float flareCooldownSec, int flaresRemaining)
        {
            if (float.IsNaN(hpFraction) || float.IsInfinity(hpFraction)) hpFraction = 0f;
            if (float.IsNaN(flareCooldownSec) || float.IsInfinity(flareCooldownSec)) flareCooldownSec = 0f;
            hpFraction = SimMath.Sanitize(hpFraction); flareCooldownSec = SimMath.Sanitize(flareCooldownSec);
            if (flaresRemaining <= 0 || flareCooldownSec > 0f) return false;
            return missileIncoming || hpFraction < 0.75f;
        }
    }
}
