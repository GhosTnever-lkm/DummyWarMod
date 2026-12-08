using System;

namespace DummyWarMod.Simulation
{
    /// <summary>
    /// Lightweight 3D vector independent of UnityEngine so pure simulation logic
    /// can be unit-tested and benchmarked headlessly in milliseconds.
    /// </summary>
    public struct SimVec3
    {
        public float X;
        public float Y;
        public float Z;

        public SimVec3(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public static readonly SimVec3 Zero = new SimVec3(0f, 0f, 0f);
        public static readonly SimVec3 Up = new SimVec3(0f, 1f, 0f);
        public static readonly SimVec3 Forward = new SimVec3(0f, 0f, 1f);

        public float SqrMagnitude => X * X + Y * Y + Z * Z;
        public float Magnitude => (float)Math.Sqrt(SqrMagnitude);
        public float FlatSqrMagnitude => X * X + Z * Z;
        public float FlatMagnitude => (float)Math.Sqrt(X * X + Z * Z);

        public SimVec3 Flat() => new SimVec3(X, 0f, Z);

        public SimVec3 Normalized()
        {
            float m = Magnitude;
            return m > 1e-6f ? new SimVec3(X / m, Y / m, Z / m) : Zero;
        }

        public SimVec3 FlatNormalized()
        {
            float m = FlatMagnitude;
            return m > 1e-6f ? new SimVec3(X / m, 0f, Z / m) : Forward;
        }

        public static float Dot(SimVec3 a, SimVec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

        public static SimVec3 Cross(SimVec3 a, SimVec3 b) => new SimVec3(
            a.Y * b.Z - a.Z * b.Y,
            a.Z * b.X - a.X * b.Z,
            a.X * b.Y - a.Y * b.X);

        public static float Distance(SimVec3 a, SimVec3 b) => (a - b).Magnitude;
        public static float FlatDistance(SimVec3 a, SimVec3 b) => (a - b).FlatMagnitude;

        public static float FlatAngleDeg(SimVec3 a, SimVec3 b)
        {
            SimVec3 fa = a.FlatNormalized();
            SimVec3 fb = b.FlatNormalized();
            float dot = SimMath.Clamp(Dot(fa, fb), -1f, 1f);
            return (float)(Math.Acos(dot) * (180.0 / Math.PI));
        }

        public static float AngleDeg(SimVec3 a, SimVec3 b)
        {
            float ma = a.Magnitude;
            float mb = b.Magnitude;
            if (ma < 1e-6f || mb < 1e-6f) return 0f;
            float dot = SimMath.Clamp(Dot(a, b) / (ma * mb), -1f, 1f);
            return (float)(Math.Acos(dot) * (180.0 / Math.PI));
        }

        public static SimVec3 Reflect(SimVec3 dir, SimVec3 normal)
        {
            float d = 2f * Dot(dir, normal);
            return new SimVec3(dir.X - d * normal.X, dir.Y - d * normal.Y, dir.Z - d * normal.Z);
        }

        public static SimVec3 Lerp(SimVec3 a, SimVec3 b, float t) => a + (b - a) * SimMath.Clamp01(t);

        public static SimVec3 operator +(SimVec3 a, SimVec3 b) => new SimVec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static SimVec3 operator -(SimVec3 a, SimVec3 b) => new SimVec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static SimVec3 operator -(SimVec3 a) => new SimVec3(-a.X, -a.Y, -a.Z);
        public static SimVec3 operator *(SimVec3 a, float s) => new SimVec3(a.X * s, a.Y * s, a.Z * s);
        public static SimVec3 operator *(float s, SimVec3 a) => new SimVec3(a.X * s, a.Y * s, a.Z * s);
        public static SimVec3 operator /(SimVec3 a, float s) => new SimVec3(a.X / s, a.Y / s, a.Z / s);
    }

    public static class SimMath
    {
        public const float Deg2Rad = 0.0174532925f;
        public const float Rad2Deg = 57.2957795f;

        public static float Clamp(float v, float min, float max) => v < min ? min : (v > max ? max : v);
        public static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
        public static float Min(float a, float b) => a < b ? a : b;
        public static float Max(float a, float b) => a > b ? a : b;
        public static int Min(int a, int b) => a < b ? a : b;
        public static int Max(int a, int b) => a > b ? a : b;
        public static int Clamp(int v, int min, int max) => v < min ? min : (v > max ? max : v);
        public static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
        public static float MoveTowards(float current, float target, float maxDelta)
        {
            if (Math.Abs(target - current) <= maxDelta) return target;
            return current + Math.Sign(target - current) * maxDelta;
        }
        public static float Exp(float x) => (float)Math.Exp(x);
        public static float Pow(float a, float b) => (float)Math.Pow(a, b);
        public static float Sqrt(float x) => (float)Math.Sqrt(x > 0f ? x : 0f);
    }

    /// <summary>
    /// Fast deterministic PRNG (xorshift32) for repeatable seeded simulations and tests.
    /// </summary>
    public sealed class SimRng
    {
        private uint state;

        public SimRng(int seed)
        {
            state = (uint)(seed == 0 ? 0x6D2B79F5 : seed);
            if (state == 0) state = 1u;
        }

        public uint NextUInt()
        {
            uint x = state;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            state = x;
            return x;
        }

        public float NextFloat() => (NextUInt() & 0x00FFFFFFu) / 16777216f;

        public float Range(float min, float max) => min + (max - min) * NextFloat();

        public int RangeInt(int minInclusive, int maxExclusive)
        {
            if (maxExclusive <= minInclusive) return minInclusive;
            return minInclusive + (int)(NextUInt() % (uint)(maxExclusive - minInclusive));
        }

        public SimVec3 InsideUnitSphere()
        {
            for (int i = 0; i < 8; i++)
            {
                float x = Range(-1f, 1f);
                float y = Range(-1f, 1f);
                float z = Range(-1f, 1f);
                if (x * x + y * y + z * z <= 1f) return new SimVec3(x, y, z);
            }
            return new SimVec3(0.1f, 0f, 0.1f);
        }
    }
}
