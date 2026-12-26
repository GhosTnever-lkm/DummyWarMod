using System;

namespace DummyWarMod.Simulation
{
    /// <summary>
    /// Pure maths for how vehicle models move and show wear: wheel spin, suspension travel of
    /// road wheels between physics stations, track texture scroll, damage stages and LOD bands.
    /// Visual only: nothing here feeds back into driving, damage or AI.
    /// </summary>
    public static class VehicleRunningGearModel
    {
        private const float RadToDeg = 57.29578f;

        /// <summary>Degrees a wheel of the given radius turns when the hull rolls `distance` metres (signed).</summary>
        public static float SpinDegrees(float distance, float radius)
        {
            if (radius < 0.05f) radius = 0.05f;
            return distance / radius * RadToDeg;
        }

        /// <summary>Keeps an accumulated angle inside [0, 360) so it never loses float precision.</summary>
        public static float WrapDegrees(float deg)
        {
            deg %= 360f;
            return deg < 0f ? deg + 360f : deg;
        }

        /// <summary>
        /// Vertical offset of a road wheel at longitudinal position z, interpolated between the
        /// physics stations (sorted or not) and clamped to +-maxTravel.
        /// </summary>
        public static float StationOffset(float z, float[] stationZ, float[] stationOffset, int count, float maxTravel)
        {
            if (stationZ == null || count <= 0) return 0f;
            if (count == 1) return Clamp(stationOffset[0], maxTravel);
            // nearest station on each side
            int lo = -1, hi = -1;
            float loZ = float.MinValue, hiZ = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                float s = stationZ[i];
                if (s <= z && s > loZ) { loZ = s; lo = i; }
                if (s >= z && s < hiZ) { hiZ = s; hi = i; }
            }
            if (lo < 0) return Clamp(stationOffset[hi], maxTravel);
            if (hi < 0 || hi == lo) return Clamp(stationOffset[lo], maxTravel);
            float t = (z - loZ) / (hiZ - loZ);
            return Clamp(stationOffset[lo] + (stationOffset[hi] - stationOffset[lo]) * t, maxTravel);
        }

        private static float Clamp(float v, float max)
        {
            if (max <= 0f) return 0f;
            return v > max ? max : (v < -max ? -max : v);
        }

        /// <summary>Critically damped approach of the drawn wheel offset to the physics one (no overshoot, frame-rate independent).</summary>
        public static float Smooth(float current, float target, float dt, float halfLife = 0.04f)
        {
            if (dt <= 0f) return current;
            float k = 1f - (float)Math.Pow(0.5, dt / Math.Max(1e-4f, halfLife));
            return current + (target - current) * k;
        }

        /// <summary>Texture offset (0..1) of a track belt after the hull moved `distance` metres; uvPerMetre is how far the texture repeats per metre of track.</summary>
        public static float TrackScroll(float current, float distance, float uvPerMetre)
        {
            float v = current + distance * uvPerMetre;
            v -= (float)Math.Floor(v);
            return v;
        }

        /// <summary>Damage look stage from vehicle condition (1 = new, 0 = dead): 0 clean, 1 scorched, 2 burnt, 3 nearly destroyed.</summary>
        public static int DamageStage(float condition)
        {
            if (condition > 0.75f) return 0;
            if (condition > 0.45f) return 1;
            if (condition > 0.20f) return 2;
            return 3;
        }

        /// <summary>Hysteresis so a stage never flickers back while hovering on a threshold; damage only gets worse unless repaired well above it.</summary>
        public static int NextDamageStage(int current, float condition)
        {
            int s = DamageStage(condition);
            if (s >= current) return s;
            return DamageStage(condition - 0.08f) < current ? s : current;
        }

        /// <summary>
        /// Soot/scorch detail map value (0..1, 0.5 = neutral for a multiply-x2 detail texture) at texel (x, y)
        /// of a size x size tile for a damage stage. Blotches are tileable value noise; coverage and darkness
        /// grow with the stage, stage 0 is fully neutral.
        /// </summary>
        public static float SootValue(int stage, int x, int y, int size)
        {
            if (stage <= 0 || size <= 0) return 0.5f;
            float n = TileNoise(x, y, size, 8) * 0.6f + TileNoise(x, y, size, 16) * 0.3f + TileNoise(x, y, size, 32) * 0.1f;
            float edge = stage == 1 ? 0.60f : (stage == 2 ? 0.53f : 0.46f); // noise above edge is scorched
            if (n <= edge - 0.06f) return 0.5f;
            float t = n >= edge + 0.06f ? 1f : (n - (edge - 0.06f)) / 0.12f;
            float dark = stage == 1 ? 0.30f : (stage == 2 ? 0.20f : 0.12f);
            return 0.5f + (dark - 0.5f) * t;
        }

        // Tileable bilinear value noise with `cells` lattice cells across the tile, 0..1.
        private static float TileNoise(int x, int y, int size, int cells)
        {
            float fx = (float)x * cells / size, fy = (float)y * cells / size;
            int x0 = (int)fx, y0 = (int)fy;
            float tx = fx - x0, ty = fy - y0;
            tx = tx * tx * (3f - 2f * tx); ty = ty * ty * (3f - 2f * ty);
            float a = Hash(x0 % cells, y0 % cells, cells), b = Hash((x0 + 1) % cells, y0 % cells, cells);
            float c = Hash(x0 % cells, (y0 + 1) % cells, cells), d = Hash((x0 + 1) % cells, (y0 + 1) % cells, cells);
            return (a + (b - a) * tx) * (1f - ty) + (c + (d - c) * tx) * ty;
        }

        private static float Hash(int x, int y, int salt)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + salt * 2246822519u);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFFFF) / 16777215f;
            }
        }

        /// <summary>Paint multiplier for a stage (soot darkening).</summary>
        public static float DamageTint(int stage)
        {
            switch (stage)
            {
                case 0: return 1f;
                case 1: return 0.88f;
                case 2: return 0.74f;
                default: return 0.58f;
            }
        }

        /// <summary>Gloss multiplier for a stage (burnt paint is dull).</summary>
        public static float DamageGloss(int stage) => stage <= 0 ? 1f : (stage == 1 ? 0.7f : (stage == 2 ? 0.45f : 0.3f));

        /// <summary>
        /// LODGroup screen-relative transition heights for a vehicle part of the given triangle count:
        /// [LOD0->LOD1, LOD1->LOD2, LOD2->culled]. Heavy parts drop detail sooner; nothing is culled
        /// before it is a few pixels tall.
        /// </summary>
        public static float[] LodTransitions(int lod0Triangles)
        {
            float first = lod0Triangles > 40000 ? 0.24f : (lod0Triangles > 12000 ? 0.18f : 0.12f);
            return new[] { first, first * 0.30f, 0.012f };
        }

        /// <summary>
        /// LOD level (0..2) for a vehicle part from camera distance. Uses the screen height the part would
        /// cover (so a zoomed scope keeps full detail), the game's lodBias, and 10% hysteresis around each
        /// switch so the model does not pop back and forth at the boundary.
        /// </summary>
        public static int LodLevel(float distance, float objectSize, float fovDeg, float lodBias, int lod0Triangles, int current)
        {
            if (distance <= 0.01f || objectSize <= 0f) return 0;
            if (fovDeg < 1f) fovDeg = 1f;
            if (lodBias <= 0.01f) lodBias = 1f;
            float[] band = LodTransitions(lod0Triangles);
            double half = Math.Tan(fovDeg * 0.5 / RadToDeg);
            float screen = (float)(objectSize / (2.0 * half * distance)) * lodBias;
            int level = screen >= band[0] ? 0 : (screen >= band[1] ? 1 : 2);
            if (level == current) return level;
            // hysteresis: only change when clearly past the boundary that separates the two levels
            float edge = level > current ? band[Math.Min(level, 2) - 1] : band[Math.Max(current, 1) - 1];
            if (level > current && screen > edge * 0.9f) return current;
            if (level < current && screen < edge * 1.1f) return current;
            return level;
        }

        /// <summary>Extracts wheel steering angle (deg, clamped to +-55) from the wheel's local +X right axis in hull space.
        /// Invariant to rolling spin about local X.</summary>
        public static float ExtractSteerDegrees(float localRightX, float localRightZ)
        {
            if (float.IsNaN(localRightX) || float.IsNaN(localRightZ) || float.IsInfinity(localRightX) || float.IsInfinity(localRightZ))
                return 0f;
            float sq = localRightX * localRightX + localRightZ * localRightZ;
            if (sq < 1e-6f) return 0f;
            float deg = (float)Math.Atan2(-localRightZ, localRightX) * RadToDeg;
            return Clamp(deg, 55f);
        }

        /// <summary>Computes subtle visual hull pitch/roll kick (deg) when struck by heavy fire or explosions.</summary>
        public static void ComputeImpactHullKick(float localDirX, float localDirZ, float damage, float massTons,
            out float pitchKickDeg, out float rollKickDeg)
        {
            pitchKickDeg = 0f;
            rollKickDeg = 0f;
            if (float.IsNaN(localDirX) || float.IsNaN(localDirZ) || float.IsNaN(damage) || float.IsNaN(massTons)) return;
            if (float.IsInfinity(localDirX) || float.IsInfinity(localDirZ) || float.IsInfinity(damage) || float.IsInfinity(massTons)) return;
            if (damage < 15f) return;
            float lenSq = localDirX * localDirX + localDirZ * localDirZ;
            if (lenSq < 1e-6f) return;
            float invLen = 1f / (float)Math.Sqrt(lenSq);
            float nx = localDirX * invLen;
            float nz = localDirZ * invLen;
            float mass = Math.Max(4f, massTons);
            float mag = Clamp((damage * 0.14f) / (mass * 0.35f), 2.4f);
            // A hit pushing along +Z pitches nose down (+pitch in Unity left-handed X rotation); +X rolls right (-Z rotation).
            pitchKickDeg = Clamp(nz * mag, 2.4f);
            rollKickDeg = Clamp(-nx * mag * 1.15f, 2.6f);
        }

        /// <summary>Approximate camera distance (m) at which an object of the given size reaches screen-relative height h for a vertical FOV in degrees.</summary>
        public static float DistanceForScreenHeight(float objectSize, float screenHeight, float fovDeg)
        {
            double half = Math.Tan(fovDeg * 0.5 / RadToDeg);
            return (float)(objectSize / (2.0 * half * screenHeight));
        }
    }
}
