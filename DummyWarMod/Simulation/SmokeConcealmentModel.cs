using System;

namespace DummyWarMod.Simulation
{
    public struct SmokeCloudVolume
    {
        public SimVec3 Center;
        public float RadiusM;
        public float Density01; // 0..1 optical opacity
    }

    /// <summary>
    /// Pure 3D optical smoke concealment model so bots and AI vehicles cannot see or snipe
    /// through dense smoke screens while allowing close-range (&lt;3.2 m) or thermal optics penetration.
    /// </summary>
    public static class SmokeConcealmentModel
    {
        public const float DefaultBlockThreshold = 0.55f;

        public static float ComputeLifecycleDensity(float ageSec, float totalDurationSec)
        {
            if (float.IsNaN(ageSec) || float.IsInfinity(ageSec)) ageSec = 0f;
            if (float.IsNaN(totalDurationSec) || float.IsInfinity(totalDurationSec)) totalDurationSec = 0f;
            ageSec = SimMath.Sanitize(ageSec); totalDurationSec = SimMath.Sanitize(totalDurationSec);
            if (totalDurationSec <= 0.1f || ageSec < 0f || ageSec >= totalDurationSec) return 0f;
            // Bloom to full opacity over 1.6s, stay dense, fade out over final 3.5s
            if (ageSec < 1.6f) return SimMath.Clamp(ageSec / 1.6f, 0f, 1f);
            float remaining = totalDurationSec - ageSec;
            if (remaining < 3.5f) return SimMath.Clamp(remaining / 3.5f, 0f, 1f);
            return 1.0f;
        }

        public static float EvaluateCloudOpticalDepth(SimVec3 from, SimVec3 to, in SmokeCloudVolume cloud)
        {
            if (cloud.RadiusM <= 0.1f || cloud.Density01 <= 0.02f) return 0f;
            SimVec3 d = to - from;
            float segLen = d.Magnitude;
            if (segLen < 0.05f) return 0f;

            SimVec3 dir = d * (1f / segLen);
            SimVec3 m = from - cloud.Center;
            float b = SimVec3.Dot(m, dir);
            float c = SimVec3.Dot(m, m) - cloud.RadiusM * cloud.RadiusM;

            float disc = b * b - c;
            if (disc <= 0f) return 0f;

            float sqrtD = (float)Math.Sqrt(disc);
            float t0 = SimMath.Clamp(-b - sqrtD, 0f, segLen);
            float t1 = SimMath.Clamp(-b + sqrtD, 0f, segLen);
            float chord = t1 - t0;
            if (chord <= 0.05f) return 0f;

            // Normalized chord fraction across sphere diameter * density
            float pathFrac = SimMath.Clamp(chord / (cloud.RadiusM * 1.15f), 0f, 1.4f);
            return pathFrac * cloud.Density01;
        }

        public static bool IsLineOfSightBlocked(
            SimVec3 from,
            SimVec3 to,
            SmokeCloudVolume[] clouds,
            int cloudCount,
            bool viewerHasThermal = false)
        {
            if (clouds == null || cloudCount <= 0) return false;
            float dist = SimVec3.Distance(from, to);
            // Point-blank silhouette still visible inside smoke (< 3.2 m)
            if (dist < 3.2f) return false;

            float totalOpacity = 0f;
            int n = Math.Min(cloudCount, clouds.Length);
            for (int i = 0; i < n; i++)
            {
                totalOpacity += EvaluateCloudOpticalDepth(from, to, in clouds[i]);
                if (totalOpacity >= 1.5f) break;
            }

            // Thermal optics can pierce thin/medium smoke but heavy multi-layered smoke still attenuates
            float threshold = viewerHasThermal ? 1.35f : DefaultBlockThreshold;
            return totalOpacity >= threshold;
        }
    }
}
