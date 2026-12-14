using System;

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
            if (float.IsNaN(distanceM) || distanceM < 0f) return false;
            if (reconOrRadarActive) return true;
            if (hasLineOfSight) return true;
            return distanceM <= CloseAcousticSenseMeters;
        }
    }
}
