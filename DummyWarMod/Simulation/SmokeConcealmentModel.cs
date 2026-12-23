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
            if (float.IsNaN(cloud.RadiusM) || float.IsInfinity(cloud.RadiusM) || float.IsNaN(cloud.Density01) || float.IsInfinity(cloud.Density01) || cloud.RadiusM <= 0.1f || cloud.Density01 <= 0.02f) return 0f;
            SimVec3 d = to - from;
            float segLen = d.Magnitude;
            if (float.IsNaN(segLen) || float.IsInfinity(segLen) || segLen < 0.05f) return 0f;

            SimVec3 dir = d * (1f / segLen);
            SimVec3 m = from - cloud.Center;
            float b = SimVec3.Dot(m, dir);
            float c = SimVec3.Dot(m, m) - cloud.RadiusM * cloud.RadiusM;

            float disc = b * b - c;
            if (float.IsNaN(b) || float.IsInfinity(b) || float.IsNaN(c) || float.IsInfinity(c) || float.IsNaN(disc) || float.IsInfinity(disc) || disc <= 0f) return 0f;

            float sqrtD = (float)Math.Sqrt(disc);
            float t0 = SimMath.Clamp(-b - sqrtD, 0f, segLen);
            float t1 = SimMath.Clamp(-b + sqrtD, 0f, segLen);
            float chord = t1 - t0;
            if (chord <= 0.05f) return 0f;

            // Normalized chord fraction across sphere diameter * density
            float pathFrac = SimMath.Clamp(chord / (cloud.RadiusM * 1.15f), 0f, 1.4f);
            float result = pathFrac * cloud.Density01;
            return (float.IsNaN(result) || float.IsInfinity(result)) ? 0f : result;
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
            if (float.IsNaN(dist) || float.IsInfinity(dist) || dist < 3.2f) return false;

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

        public static float ComputeWindAdjustedDensity(float baseDensity01, float windSpeedMs, float ageSec)
        {
            float d = (float.IsNaN(baseDensity01) || float.IsInfinity(baseDensity01)) ? 0f : SimMath.Clamp01(baseDensity01);
            float w = (float.IsNaN(windSpeedMs) || float.IsInfinity(windSpeedMs)) ? 0f : Math.Max(0f, windSpeedMs);
            float age = (float.IsNaN(ageSec) || float.IsInfinity(ageSec)) ? 0f : Math.Max(0f, ageSec);
            float dispersion = 1f + Math.Min(1.5f, w * 0.065f) * Math.Min(1f, age / 12f);
            return SimMath.Clamp01(d / dispersion);
        }

        public static bool IsConcealedFromOptics(
            SimVec3 from, SimVec3 to, SmokeCloudVolume[] clouds, int cloudCount,
            float windSpeedMs, bool hasNvg, bool hasFlirThermal)
        {
            if (clouds == null || cloudCount <= 0) return false;
            float dist = SimVec3.Distance(from, to);
            if (float.IsNaN(dist) || float.IsInfinity(dist) || dist < 3.2f) return false;

            float totalOpacity = 0f;
            int n = Math.Min(cloudCount, clouds.Length);
            for (int i = 0; i < n; i++)
            {
                SmokeCloudVolume adj = clouds[i];
                adj.Density01 = ComputeWindAdjustedDensity(adj.Density01, windSpeedMs, 6f);
                totalOpacity += EvaluateCloudOpticalDepth(from, to, in adj);
                if (totalOpacity >= 1.6f) break;
            }

            float threshold = hasFlirThermal ? 1.35f : (hasNvg ? 0.42f : DefaultBlockThreshold);
            return totalOpacity >= threshold;
        }
    }
}
