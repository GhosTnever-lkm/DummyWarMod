using System;

namespace DummyWarMod.Simulation
{
    public enum ShieldViewportCrackTier
    {
        Intact = 0,
        LightCracks = 1,
        Spiderweb = 2,
        Shattered = 3
    }

    public struct BallisticShieldState
    {
        public bool Deployed;
        public bool StrobeActive;
        public float Durability01;
        public int BlockedHits;
        public ShieldViewportCrackTier CrackTier;

        public static BallisticShieldState CreateFresh()
        {
            return new BallisticShieldState
            {
                Deployed = false,
                StrobeActive = false,
                Durability01 = 1f,
                BlockedHits = 0,
                CrackTier = ShieldViewportCrackTier.Intact
            };
        }
    }

    /// <summary>
    /// Pure simulation model for CQB Ballistic Assault Shield "Vant-VM" (BR-5):
    /// - Kinetic-energy durability degradation (stops 9mm/5.45/7.62; heavy .50 BMG/blasts rapidly degrade plate)
    /// - Progressive polycarbonate viewport cracking tiers &amp; 14 Hz tactical strobe pulse
    /// </summary>
    public static class BallisticShieldModel
    {
        public const float StrobeFrequencyHz = 14f;
        public const float ShieldMoveSpeedMultiplier = 0.78f;

        public static BallisticShieldState ApplyImpact(BallisticShieldState state, float impactEnergyKj, bool isExplosive)
        {
            if (float.IsNaN(impactEnergyKj) || float.IsInfinity(impactEnergyKj) || impactEnergyKj <= 0f) impactEnergyKj = 0.5f;
            float baseDur = float.IsNaN(state.Durability01) || float.IsInfinity(state.Durability01) ? 1f : Math.Max(0f, Math.Min(1f, state.Durability01));

            float wear = isExplosive
                ? 0.28f + impactEnergyKj * 0.04f
                : (impactEnergyKj < 1.0f ? 0.025f : (impactEnergyKj < 4.0f ? 0.065f : 0.34f));

            float nextDur = baseDur - wear;
            if (nextDur < 0f) nextDur = 0f;

            ShieldViewportCrackTier tier;
            if (nextDur > 0.72f) tier = ShieldViewportCrackTier.Intact;
            else if (nextDur > 0.42f) tier = ShieldViewportCrackTier.LightCracks;
            else if (nextDur > 0.14f) tier = ShieldViewportCrackTier.Spiderweb;
            else tier = ShieldViewportCrackTier.Shattered;

            return new BallisticShieldState
            {
                Deployed = state.Deployed && nextDur > 0.01f,
                StrobeActive = state.StrobeActive && nextDur > 0.01f,
                Durability01 = nextDur,
                BlockedHits = state.BlockedHits + 1,
                CrackTier = tier
            };
        }

        public static bool EvaluateStrobePulseOn(float timeSec, bool strobeActive)
        {
            if (!strobeActive || float.IsNaN(timeSec) || float.IsInfinity(timeSec)) return false;
            float phase = (timeSec * StrobeFrequencyHz) % 1f;
            if (phase < 0f) phase += 1f;
            return phase < 0.45f;
        }
    }
}
