using System;

namespace DummyWarMod.Simulation
{
    /// <summary>One decorative child eye layer; neutral pose restores the cached renderer exactly.</summary>
    public readonly struct ChildBlinkLayerPose
    {
        public readonly float XMultiplier;
        public readonly float YMultiplier;
        public readonly bool Visible;

        public ChildBlinkLayerPose(float xMultiplier, float yMultiplier, bool visible)
        {
            XMultiplier = xMultiplier;
            YMultiplier = yMultiplier;
            Visible = visible;
        }
    }

    /// <summary>Pure, bounded cosmetic facial parameters. Never feeds back into NPC decisions.</summary>
    public static class CivilianFacialPresentationModel
    {
        public static float ValidDelta(float dt)
        {
            return float.IsNaN(dt) || float.IsInfinity(dt) || dt <= 0f ? 0f : Math.Min(dt, 0.125f);
        }

        private static float Unit(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return 0f;
            return Math.Max(0f, Math.Min(1f, value));
        }

        private static float Smooth01(float value)
        {
            float t = Unit(value);
            return t * t * (3f - 2f * t);
        }

        public static float BrowLift01(float fear01)
        {
            return Smooth01(fear01);
        }

        public static float MouthOpeningMultiplier(float fear01, bool mayOpen)
        {
            if (!mayOpen) return 1f;
            float fear = Unit(fear01);
            return 1f + 1.45f * fear * Smooth01((fear - 0.55f) / 0.25f);
        }

        private static uint Mix(uint seed)
        {
            unchecked
            {
                seed ^= seed >> 16;
                seed *= 0x7feb352du;
                seed ^= seed >> 15;
                seed *= 0x846ca68bu;
                return seed ^ (seed >> 16);
            }
        }

        private static double Fraction(uint bits) => (bits & 0xFFFFFFu) / 16777216.0;

        /// <summary>
        /// Convert the existing blink envelope into a restrained dark crease at full closure.
        /// White/colored layers vanish only when their rendered thickness is almost zero.
        /// The same pure pose is used by the runtime renderer and the staged gallery.
        /// </summary>
        public static ChildBlinkLayerPose ChildBlinkLayer(float blinkScale, bool isPupil)
        {
            if (float.IsNaN(blinkScale) || float.IsInfinity(blinkScale) || blinkScale < 0.06f || blinkScale >= 0.9999f)
                return new ChildBlinkLayerPose(1f, 1f, true);

            // The gallery's existing reopened sample is >= .9999; end continuously at exact rest.
            float s = 0.06f + (blinkScale - 0.06f) * (0.94f / 0.9399f);
            if (isPupil)
            {
                float crease = Smooth01((0.35f - s) / 0.29f);
                return new ChildBlinkLayerPose(1f + 1.45f * crease, s + 0.08f * crease, true);
            }

            float brightHeight = s * Smooth01((s - 0.12f) / 0.23f);
            const float minHeight = 0.004f;
            return new ChildBlinkLayerPose(1f, Math.Max(minHeight, brightHeight), brightHeight > minHeight);
        }

        /// <summary>Child-only decorative eye-layer vertical scale; neutral = exactly 1.</summary>
        public static float ChildBlinkScale(float elapsedSeconds, int cosmeticSeed)
        {
            if (float.IsNaN(elapsedSeconds) || float.IsInfinity(elapsedSeconds) || elapsedSeconds < 0f)
                return 1f;
            uint seed = unchecked((uint)cosmeticSeed);
            double delay = 0.65 + 2.90 * Fraction(Mix(seed ^ 0xA73F19D5u));
            double period = 3.10 + 2.20 * Fraction(Mix(seed ^ 0x698BD27Fu));
            if (elapsedSeconds < delay) return 1f;
            double cycle = (elapsedSeconds - delay) % period;
            const double closeSeconds = 0.08;
            const double openSeconds = 0.14;
            if (cycle >= closeSeconds + openSeconds) return 1f;
            float closed01 = Smooth01((float)(cycle < closeSeconds
                ? cycle / closeSeconds
                : 1.0 - (cycle - closeSeconds) / openSeconds));
            return 1f - 0.94f * closed01;
        }
    }
}
