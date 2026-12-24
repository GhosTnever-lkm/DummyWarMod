namespace DummyWarMod.Simulation
{
    public enum LoosePropKind
    {
        Box = 0,
        Canister = 1,
        Barrel = 2
    }

    public struct LoosePropSpec
    {
        public LoosePropKind Kind;
        public float Width;
        public float Height;
        public float Depth;
        public float MassKg;
        public bool Round;
    }

    /// <summary>Sizes, masses and pushes for loose arena props. No UnityEngine references.</summary>
    public static class LoosePropModel
    {
        public const int MaxProps = 20;
        public const float BlastRadiusM = 9.0f;
        public const float MaxBlastDeltaV = 9.0f;

        public static LoosePropSpec Pick(float roll01)
        {
            float r = SimMath.Clamp(SimMath.Sanitize(roll01), 0f, 1f);
            if (r < 0.55f)
                return new LoosePropSpec { Kind = LoosePropKind.Box, Width = 0.46f, Height = 0.38f, Depth = 0.40f, MassKg = 2.5f };
            if (r < 0.82f)
                return new LoosePropSpec { Kind = LoosePropKind.Canister, Width = 0.26f, Height = 0.40f, Depth = 0.26f, MassKg = 4.0f, Round = true };
            return new LoosePropSpec { Kind = LoosePropKind.Barrel, Width = 0.50f, Height = 0.82f, Depth = 0.50f, MassKg = 10.0f, Round = true };
        }

        /// <summary>Rifle-scale momentum, capped so light props never fly off like rockets.</summary>
        public static float BulletImpulse(float massKg)
        {
            float m = SimMath.Clamp(SimMath.Sanitize(massKg, 2.5f), 0.5f, 60f);
            float byMass = m * 2.6f;
            return byMass < 7.0f ? byMass : 7.0f;
        }

        /// <summary>Speed gained from an explosion: full at the centre, zero at the edge of the radius.</summary>
        public static float BlastDeltaV(float distanceM, float power)
        {
            float d = SimMath.Sanitize(distanceM, BlastRadiusM);
            float p = SimMath.Clamp(SimMath.Sanitize(power), 0f, 4f);
            if (d < 0f) d = 0f;
            if (d >= BlastRadiusM || p <= 0f) return 0f;
            float k = 1f - d / BlastRadiusM;
            float dv = MaxBlastDeltaV * k * k * (0.5f + 0.5f * p);
            return dv < MaxBlastDeltaV ? dv : MaxBlastDeltaV;
        }
    }
}
