using System;

namespace DummyWarMod.Simulation
{
    // A transverse section of a triangle soup. Coordinates are metres in RifleKit space.
    public struct WeaponForeendModel
    {
        public readonly float Z;
        private readonly float boreX;
        private readonly float boreY;
        private float bottom;

        public WeaponForeendModel(string id, float minZ, float length, float x, float y, float supportZ)
        {
            boreX = x;
            boreY = y;
            bottom = float.MaxValue;
            // Use the furniture rather than the magazine, bipod or bare barrel.
            float station;
            switch (id)
            {
                case "aks74u": station = 0.77f; break;
                case "vityaz": station = 0.74f; break;
                case "awm": case "dvl10": station = 0.54f; break;
                case "m82": station = 0.47f; break;
                case "mp7": station = 0.82f; break;
                case "vector": station = 0.54f; break;
                default:
                    station = Math.Max(0.42f, Math.Min(0.68f, (supportZ - minZ) / length));
                    break;
            }
            Z = minZ + length * station;
        }

        // Long flat panels frequently have no vertices near the hand. Intersect edges
        // rather than sampling the nearest vertex, and ignore outboard bipod legs.
        public void Edge(float ax, float ay, float az, float bx, float by, float bz)
        {
            if ((az < Z) == (bz < Z)) return;
            float t = (Z - az) / (bz - az);
            if (Math.Abs(ax + (bx - ax) * t - boreX) > 0.026f) return;
            bottom = Math.Min(bottom, ay + (by - ay) * t);
        }

        public float SupportY(float fallback)
        {
            // Preserve the authored grip for open spaces, vertical grips and deep frames.
            float depth = boreY - bottom;
            return depth >= 0.012f && depth <= 0.070f ? bottom + 0.004f : fallback;
        }
    }
}
