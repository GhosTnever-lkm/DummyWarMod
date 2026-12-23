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
                BlockedHits = state.BlockedHits < 0 ? 1 : (state.BlockedHits < int.MaxValue ? state.BlockedHits + 1 : int.MaxValue),
                CrackTier = tier
            };
        }

        public static bool EvaluateStrobePulseOn(float timeSec, bool strobeActive)
        {
            if (!strobeActive || float.IsNaN(timeSec) || float.IsInfinity(timeSec)) return false;
            double phase = ((double)timeSec * StrobeFrequencyHz) % 1.0;
            if (phase < 0.0) phase += 1.0;
            return phase < 0.45;
        }

        public static float ComputeShieldHoldFatigueRate(float shieldWeightKg, bool isSprinting, bool isStrobeActive)
        {
            float w = (float.IsNaN(shieldWeightKg) || float.IsInfinity(shieldWeightKg) || shieldWeightKg <= 0f) ? 24f : shieldWeightKg;
            float rate = 0.012f * (w / 24f);
            if (isSprinting) rate *= 1.85f;
            if (isStrobeActive) rate += 0.002f;
            return SimMath.Clamp(rate, 0.005f, 0.08f);
        }

        public static float EvaluateEffectiveMoveSpeed(float baseSpeedMultiplier, float holdDurationSec, float fatigue01)
        {
            float baseMult = (float.IsNaN(baseSpeedMultiplier) || float.IsInfinity(baseSpeedMultiplier)) ? ShieldMoveSpeedMultiplier : SimMath.Clamp(baseSpeedMultiplier, 0.35f, 1.0f);
            float hold = (float.IsNaN(holdDurationSec) || float.IsInfinity(holdDurationSec)) ? 0f : Math.Max(0f, holdDurationSec);
            float fat = (float.IsNaN(fatigue01) || float.IsInfinity(fatigue01)) ? 0f : SimMath.Clamp01(fatigue01);
            float holdPenalty = Math.Min(0.16f, hold * 0.0022f);
            float fatPenalty = fat * 0.22f;
            return SimMath.Clamp(baseMult - holdPenalty - fatPenalty, 0.42f, 1.0f);
        }
    }
}
