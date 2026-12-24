using System;

namespace DummyWarMod.Simulation
{
    /// <summary>Screen angle and fade of the "hit from" marker. No UnityEngine references.</summary>
    public static class HitDirectionModel
    {
        public const float ShowSeconds = 1.8f;

        /// <summary>
        /// Clockwise angle in degrees from the top of the screen to the source of the hit.
        /// travelX / travelZ is where the bullet was flying, so the source is the opposite way.
        /// </summary>
        public static float ScreenAngleDeg(float travelX, float travelZ, float cameraYawDeg)
        {
            float x = SimMath.Sanitize(-travelX), z = SimMath.Sanitize(-travelZ);
            if (x * x + z * z < 1e-8f) return 0f;
            float yaw = (float)(Math.Atan2(x, z) * 57.29577951);
            float a = (yaw - SimMath.Sanitize(cameraYawDeg)) % 360f;
            if (a > 180f) a -= 360f;
            else if (a < -180f) a += 360f;
            return a;
        }

        public static float Alpha(float ageSec)
        {
            float t = SimMath.Sanitize(ageSec, ShowSeconds);
            if (t < 0f || t >= ShowSeconds) return 0f;
            float k = 1f - t / ShowSeconds;
            return k > 0.5f ? 1f : k * 2f;
        }
    }
}
