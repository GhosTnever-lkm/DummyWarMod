using System;

namespace DummyWarMod.Simulation
{
    public struct CombatStaminaState
    {
        public float Stamina01;
        public float BreathHold01;
        public bool IsHoldingBreath;
        public bool IsExhausted;
        public float AdrenalineSec;
        public float SwayMultiplier;
        public float HeavyBreathing01;

        public static CombatStaminaState CreateFresh()
        {
            return new CombatStaminaState
            {
                Stamina01 = 1f,
                BreathHold01 = 1f,
                IsHoldingBreath = false,
                IsExhausted = false,
                AdrenalineSec = 0f,
                SwayMultiplier = 1f,
                HeavyBreathing01 = 0f
            };
        }
    }

    /// <summary>
    /// Pure simulation model for tactical combat stamina, weapon encumbrance,
    /// aim breath-holding stabilization (Hold Breath), ATLS blood-loss fatigue,
    /// and combat adrenaline surges.
    /// </summary>
    public static class CombatStaminaModel
    {
        public const float MaxBreathHoldSec = 4.5f;
        public const float BreathRecoveryPerSec = 0.34f;
        public const float HoldBreathSwayMult = 0.22f;
        public const float ExhaustedThreshold01 = 0.22f;
        public const float ExhaustedRecover01 = 0.36f;

        public static float EstimateWeaponWeightKg(string weaponName)
        {
            if (string.IsNullOrEmpty(weaponName)) return 3.4f;
            string s = weaponName.ToLowerInvariant();
            if (s.Contains("m82") || s.Contains("barrett") || s.Contains(".50")) return 13.5f;
            if (s.Contains("пкм") || s.Contains("pkm") || s.Contains("печенег") || s.Contains("pkp") || s.Contains("m249")) return 8.8f;
            if (s.Contains("awm") || s.Contains("dvl") || s.Contains("свд") || s.Contains("svd") || s.Contains("рпк") || s.Contains("rpk")) return 5.8f;
            if (s.Contains("пист") || s.Contains("glock") || s.Contains("пм") || s.Contains("апс") || s.Contains("deagle") || s.Contains("desert")) return 1.15f;
            if (s.Contains("mp5") || s.Contains("mp7") || s.Contains("p90") || s.Contains("vector") || s.Contains("витязь") || s.Contains("акс-74у")) return 2.65f;
            return 3.7f;
        }

        public static CombatStaminaState Step(
            CombatStaminaState state,
            float moveSpeedMps,
            bool isSprinting,
            bool isAiming,
            bool holdBreathInput,
            float weaponWeightKg,
            float bloodLossFraction01,
            float dt)
        {
            if (float.IsNaN(dt) || float.IsInfinity(dt) || dt <= 0f) return state;
            if (dt > 0.1f) dt = 0.1f;

            float stamina = Clamp01(state.Stamina01);
            float breath = Clamp01(state.BreathHold01);
            float safeAdr = (float.IsNaN(state.AdrenalineSec) || float.IsInfinity(state.AdrenalineSec) || state.AdrenalineSec < 0f)
                ? 0f
                : state.AdrenalineSec;
            float adrenaline = safeAdr > 0f ? Math.Max(0f, safeAdr - dt) : 0f;
            float bloodLoss = Clamp01(bloodLossFraction01);
            float safeWeight = (float.IsNaN(weaponWeightKg) || float.IsInfinity(weaponWeightKg) || weaponWeightKg < 0f)
                ? 3.7f
                : weaponWeightKg;
            float weightFactor = 0.78f + Clamp01(safeWeight / 14f) * 0.62f;

            // Stamina drain vs recovery
            float speed = (float.IsNaN(moveSpeedMps) || float.IsInfinity(moveSpeedMps) || moveSpeedMps < 0f) ? 0f : moveSpeedMps;
            if (isSprinting && speed > 2.2f)
            {
                float drain = (0.145f * weightFactor) * (1f + bloodLoss * 0.85f);
                if (adrenaline > 0f) drain *= 0.72f;
                stamina = Clamp01(stamina - drain * dt);
            }
            else if (speed > 1.2f)
            {
                float slowRec = (0.045f / weightFactor) * (1f - bloodLoss * 0.55f);
                if (adrenaline > 0f) slowRec *= 1.35f;
                stamina = Clamp01(stamina + slowRec * dt);
            }
            else
            {
                float restRec = (0.135f / weightFactor) * (1f - bloodLoss * 0.50f);
                if (adrenaline > 0f) restRec *= 1.35f;
                stamina = Clamp01(stamina + restRec * dt);
            }

            // Hysteresis for exhaustion
            bool exhausted = state.IsExhausted
                ? stamina < ExhaustedRecover01
                : stamina < ExhaustedThreshold01;

            // Hold breath logic while aiming
            bool holdingBreath = false;
            if (isAiming && holdBreathInput && !exhausted && breath > 0.04f)
            {
                holdingBreath = true;
                breath = Clamp01(breath - dt / MaxBreathHoldSec);
                stamina = Clamp01(stamina - 0.032f * dt);
            }
            else
            {
                float breathRec = BreathRecoveryPerSec * (exhausted ? 0.55f : 1f);
                breath = Clamp01(breath + breathRec * dt);
            }

            // Compute resulting aim sway multiplier
            float sway;
            if (holdingBreath)
            {
                sway = HoldBreathSwayMult;
            }
            else
            {
                float fatiguePenalty = (1f - stamina) * (exhausted ? 0.85f : 0.42f);
                float bloodPenalty = bloodLoss * 0.55f;
                sway = 1f + fatiguePenalty + bloodPenalty;
                if (adrenaline > 0f) sway *= 0.86f;
            }

            float heavyBreathing = stamina < 0.35f
                ? Clamp01((0.35f - stamina) / 0.35f)
                : 0f;

            return new CombatStaminaState
            {
                Stamina01 = stamina,
                BreathHold01 = breath,
                IsHoldingBreath = holdingBreath,
                IsExhausted = exhausted,
                AdrenalineSec = adrenaline,
                SwayMultiplier = sway,
                HeavyBreathing01 = heavyBreathing
            };
        }

        /// <summary>
        /// Computes stamina drain per second while dragging a wounded casualty (scales with mass, blood loss, and adrenaline).
        /// </summary>
        public static float ComputeDragStaminaDrainPerSec(float casualtyMassKg, float carrierBloodLoss01, bool hasAdrenaline)
        {
            float mass = (float.IsNaN(casualtyMassKg) || float.IsInfinity(casualtyMassKg) || casualtyMassKg <= 1f)
                ? 78f
                : SimMath.Clamp(casualtyMassKg, 35f, 130f);
            float blood = Clamp01(carrierBloodLoss01);
            float massFactor = 0.70f + ((mass - 35f) / 95f) * 0.75f;
            float drain = 0.085f * massFactor * (1f + blood * 0.75f);
            if (hasAdrenaline) drain *= 0.68f;
            return SimMath.Clamp(drain, 0.03f, 0.28f);
        }

        private static float Clamp01(float v)
        {
            if (float.IsNaN(v) || float.IsInfinity(v) || v < 0f) return 0f;
            return v > 1f ? 1f : v;
        }
    }
}
