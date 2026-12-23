using System;
using System.Collections.Generic;

namespace DummyWarMod.Simulation
{
    public enum MinimapDisplayMode
    {
        Off = 0,
        Compact = 1,
        Expanded = 2
    }

    public struct MinimapProjection
    {
        public float NormX;
        public float NormY;
        public float DistanceM;
        public bool ClampedToEdge;
    }

    public struct MinimapContact
    {
        public int Id;
        public float WorldX;
        public float WorldZ;
        public float LastSeenSec;
        public float Confidence01;
        public bool IsHostile;
        public bool HasLineOfSight;
    }

    /// <summary>
    /// Pure simulation model for the Tactical Minimap / ATAK Commander Tablet:
    /// - North-up and Heading-up world-to-radar projection with rim clamping
    /// - Fog-of-war enemy blip visibility (LOS, close acoustic sense, or Recon/Radar)
    /// </summary>
    public static class TacticalMinimapModel
    {
        private const float DegToRad = 0.0174532925f;
        public const float CompactRangeMeters = 60f;
        public const float ExpandedRangeMeters = 120f;
        public const float CloseAcousticSenseMeters = 18f;
        public const float DefaultStaleContactSec = 10f;
        public const float DefaultDedupRadiusM = 3.5f;

        public static MinimapDisplayMode CycleMode(MinimapDisplayMode current)
        {
            if (current == MinimapDisplayMode.Off) return MinimapDisplayMode.Compact;
            if (current == MinimapDisplayMode.Compact) return MinimapDisplayMode.Expanded;
            return MinimapDisplayMode.Off;
        }

        public static float GetRangeMeters(MinimapDisplayMode mode)
        {
            return mode == MinimapDisplayMode.Expanded ? ExpandedRangeMeters : CompactRangeMeters;
        }

        public static MinimapProjection ProjectWorldToMinimap(
            float playerX,
            float playerZ,
            float playerYawDeg,
            float targetX,
            float targetZ,
            float rangeM,
            bool headingUp)
        {
            if (rangeM < 5f || float.IsNaN(rangeM) || float.IsInfinity(rangeM)) rangeM = CompactRangeMeters;
            if (float.IsNaN(playerX) || float.IsInfinity(playerX) || float.IsNaN(playerZ) || float.IsInfinity(playerZ)
                || float.IsNaN(targetX) || float.IsInfinity(targetX) || float.IsNaN(targetZ) || float.IsInfinity(targetZ)
                || float.IsNaN(playerYawDeg) || float.IsInfinity(playerYawDeg))
            {
                return default;
            }

            float dx = targetX - playerX;
            float dz = targetZ - playerZ;
            float dist = (float)Math.Sqrt(dx * dx + dz * dz);

            float rx = dx;
            float rz = dz;
            if (headingUp)
            {
                float rad = playerYawDeg * DegToRad;
                float c = (float)Math.Cos(rad);
                float s = (float)Math.Sin(rad);
                rx = dx * c - dz * s;
                rz = dx * s + dz * c;
            }

            float nx = rx / rangeM;
            float ny = rz / rangeM;
            float lenSq = nx * nx + ny * ny;
            bool clamped = false;
            if (lenSq > 1f)
            {
                float inv = 1f / (float)Math.Sqrt(lenSq);
                nx *= inv;
                ny *= inv;
                clamped = true;
            }

            return new MinimapProjection
            {
                NormX = nx,
                NormY = ny,
                DistanceM = dist,
                ClampedToEdge = clamped
            };
        }

        public static bool ShouldShowEnemyBlip(float distanceM, bool hasLineOfSight, bool reconOrRadarActive)
        {
            if (float.IsNaN(distanceM) || float.IsInfinity(distanceM) || distanceM < 0f) return false;
            if (reconOrRadarActive) return true;
            if (hasLineOfSight) return true;
            return distanceM <= CloseAcousticSenseMeters;
        }

        public static bool IsContactFresh(float nowSec, float lastSeenSec, float maxAgeSec = DefaultStaleContactSec)
        {
            if (float.IsNaN(nowSec) || float.IsInfinity(nowSec)
                || float.IsNaN(lastSeenSec) || float.IsInfinity(lastSeenSec)
                || float.IsNaN(maxAgeSec) || float.IsInfinity(maxAgeSec) || maxAgeSec <= 0f)
            {
                return false;
            }
            float age = nowSec - lastSeenSec;
            if (age < 0f) return true;
            return age <= maxAgeSec;
        }

        /// <summary>
        /// Filters out stale or invalid (NaN/Inf) contacts and deduplicates nearby same-side markers
        /// (anti-clutter), keeping the contact with higher LOS/confidence/recency.
        /// </summary>
        public static int FilterAndDeduplicateContacts(
            IReadOnlyList<MinimapContact> input,
            float nowSec,
            List<MinimapContact> output,
            float maxAgeSec = DefaultStaleContactSec,
            float dedupRadiusM = DefaultDedupRadiusM)
        {
            if (output == null) return 0;
            output.Clear();
            if (input == null || input.Count == 0) return 0;

            float radius = (float.IsNaN(dedupRadiusM) || float.IsInfinity(dedupRadiusM) || dedupRadiusM < 0f)
                ? DefaultDedupRadiusM : dedupRadiusM;
            float radiusSq = radius * radius;

            for (int i = 0; i < input.Count; i++)
            {
                MinimapContact c = input[i];
                if (float.IsNaN(c.WorldX) || float.IsInfinity(c.WorldX)
                    || float.IsNaN(c.WorldZ) || float.IsInfinity(c.WorldZ))
                {
                    continue;
                }
                if (!IsContactFresh(nowSec, c.LastSeenSec, maxAgeSec))
                {
                    continue;
                }
                c.Confidence01 = SimMath.Clamp01(SimMath.Sanitize(c.Confidence01));

                int mergedIdx = -1;
                if (radiusSq > 0f)
                {
                    for (int j = 0; j < output.Count; j++)
                    {
                        MinimapContact existing = output[j];
                        if (existing.IsHostile != c.IsHostile) continue;
                        float dx = existing.WorldX - c.WorldX;
                        float dz = existing.WorldZ - c.WorldZ;
                        if (dx * dx + dz * dz <= radiusSq)
                        {
                            mergedIdx = j;
                            break;
                        }
                    }
                }

                if (mergedIdx < 0)
                {
                    output.Add(c);
                }
                else
                {
                    MinimapContact existing = output[mergedIdx];
                    bool replace = (c.HasLineOfSight && !existing.HasLineOfSight)
                        || (c.HasLineOfSight == existing.HasLineOfSight && c.Confidence01 > existing.Confidence01 + 0.01f)
                        || (c.HasLineOfSight == existing.HasLineOfSight
                            && Math.Abs(c.Confidence01 - existing.Confidence01) <= 0.01f
                            && c.LastSeenSec > existing.LastSeenSec);
                    if (replace) output[mergedIdx] = c;
                }
            }
            return output.Count;
        }
    }
}
