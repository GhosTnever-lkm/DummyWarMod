using System;

namespace DummyWarMod.Simulation
{
    public struct CqbWallClampResult
    {
        public float MaxBackSlideM;
        public float MaxPitchDeg;
    }

    /// <summary>
    /// Pure deterministic model for Close-Quarters Battle (CQB) point-blank firing:
    /// - Smooth stock retraction ("compressed ready") when target is closer than barrel length.
    /// - Relaxing the 35 deg muzzle-to-aim angle block when enemies stand inside barrel length.
    /// - Softening wall push-up rotation (60 deg -> 14 deg) when an enemy is within CQB range.
    /// - Starting the projectile at the chamber when the muzzle touches or clips inside an enemy.
    /// Zero UnityEngine dependencies.
    /// </summary>
    public static class CloseQuartersFireModel
    {
        public const float MaxRifleRetractM = 0.26f;
        public const float MaxPistolRetractM = 0.10f;
        public const float CqbRelaxDistancePlayerM = 2.4f;
        public const float CqbRelaxDistanceAiM = 1.6f;

        public static float ComputeRetractMeters(float targetDistFromShoulderM, float barrelLengthM, bool isPistol, bool isRocket)
        {
            if (isRocket) return 0f;
            float dist = SimMath.Sanitize(targetDistFromShoulderM, 99f);
            float barrel = SimMath.Clamp(SimMath.Sanitize(barrelLengthM, 0.55f), 0.15f, 1.2f);
            float triggerDist = barrel + 0.30f;
            if (dist >= triggerDist) return 0f;
            float t = SimMath.Clamp01((triggerDist - SimMath.Max(0.05f, dist)) / triggerDist);
            float maxRetract = isPistol ? MaxPistolRetractM : MaxRifleRetractM;
            return t * maxRetract;
        }

        public static bool ShouldRelaxShootAngle(bool isPlayer, float distFromShoulderM, float angleDeg, float forwardDot)
        {
            float dist = SimMath.Sanitize(distFromShoulderM, 99f);
            float ang = SimMath.Sanitize(angleDeg, 0f);
            float dot = SimMath.Sanitize(forwardDot, 1f);
            if (isPlayer)
            {
                if (dist <= CqbRelaxDistancePlayerM) return ang > 24f;
                return dot < 0.55f;
            }
            return dist <= CqbRelaxDistanceAiM && (ang > 28f || dot < 0.55f);
        }

        public static CqbWallClampResult EvaluateWallPushClamp(float rawWallPush, bool enemyWithinCqbRange, bool isPistol)
        {
            float wp = SimMath.Sanitize(rawWallPush, 0f);
            if (!enemyWithinCqbRange || wp <= 0.001f)
            {
                return new CqbWallClampResult
                {
                    MaxBackSlideM = isPistol ? 0.05f : 0.10f,
                    MaxPitchDeg = 60f
                };
            }
            return new CqbWallClampResult
            {
                MaxBackSlideM = isPistol ? 0.08f : 0.22f,
                MaxPitchDeg = 14f
            };
        }

        public static bool ShouldStartBulletAtChamber(float hitDistFromChamberM, float chamberToMuzzleM)
        {
            float h = SimMath.Sanitize(hitDistFromChamberM, -1f);
            float len = SimMath.Clamp(SimMath.Sanitize(chamberToMuzzleM, 0.55f), 0.08f, 1.2f);
            return h >= 0.01f && h <= len + 0.08f;
        }
    }
}
