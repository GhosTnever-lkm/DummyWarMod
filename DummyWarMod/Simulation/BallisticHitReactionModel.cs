using System;

namespace DummyWarMod.Simulation
{
    public struct BallisticImpulseOutput
    {
        public float LinearImpulseNs;
        public float TorqueImpulseNm;
        public float EnergyTransferRatio;
        public bool ApplyLocalFlinch;
        public float FlinchMaxAngleDeg;
        public float FlinchTargetAngleDeg;
        public float FlinchDurationSec;
        public float ReturnStiffness;
        public float ReturnDamping;
    }

    /// <summary>
    /// Pure kinetic hit-reaction &amp; bounded local-segment flinch model:
    /// - Impulse transferred to parent ragdoll Rigidbody is strictly proportional to lost energy
    ///   (100% full impulse ONLY when bullet stops inside the target; exits carry remaining momentum away).
    /// - While target stays alive, triggers a local angular flinch strictly clamped to safe anatomical
    ///   angle limits with spring-damped return, never collapsing or going limp across the whole ragdoll.
    /// </summary>
    public static class BallisticHitReactionModel
    {
        /// <summary>Keep reflex animation separate from conserved bullet momentum.
        /// AddForceAtPosition already supplies the entire physical angular impulse.</summary>
        public static BallisticImpulseOutput WithDeliveredMomentum(BallisticImpulseOutput result, float momentumNs)
        {
            float p = SimMath.Clamp(SimMath.Sanitize(momentumNs), 0f, 4000f);
            result.LinearImpulseNs = p;
            result.TorqueImpulseNm = 0f;
            float reflex = SimMath.Clamp((float)Math.Sqrt(p / 6f), 0f, 1f);
            result.FlinchTargetAngleDeg *= reflex;
            result.ApplyLocalFlinch &= result.FlinchTargetAngleDeg >= 0.5f;
            return result;
        }

        public static float GetFlinchAngleLimitDeg(AnatomicalRegion region)
        {
            switch (region)
            {
                case AnatomicalRegion.Head: return 18.0f;
                case AnatomicalRegion.Chest: return 14.0f;
                case AnatomicalRegion.Pelvis: return 10.0f;
                case AnatomicalRegion.UpperArm:
                case AnatomicalRegion.Forearm:
                case AnatomicalRegion.Hand: return 24.0f;
                default: return 20.0f; // Thigh, Shin, Foot
            }
        }

        public static BallisticImpulseOutput EvaluateImpactAndFlinch(
            AnatomicalRegion region,
            float incomingEnergy,
            float energyLost,
            float tissueImpulseMultiplier,
            bool bulletStopped,
            bool targetAlive)
        {
            float safeIn = (float.IsNaN(incomingEnergy) || float.IsInfinity(incomingEnergy) || incomingEnergy < 0f)
                ? 0.5f : incomingEnergy;
            float safeLost = (float.IsNaN(energyLost) || float.IsInfinity(energyLost) || energyLost < 0f)
                ? safeIn : SimMath.Min(safeIn, energyLost);
            float mult = (float.IsNaN(tissueImpulseMultiplier) || float.IsInfinity(tissueImpulseMultiplier))
                ? 1.0f : SimMath.Clamp(tissueImpulseMultiplier, 0.45f, 1.85f);

            // Full kinetic transfer ONLY when projectile stops inside target; exits impart only lost fraction!
            float transferRatio = bulletStopped
                ? 1.0f
                : (safeIn > 1e-4f ? SimMath.Clamp(safeLost / safeIn, 0.16f, 0.88f) : 0.40f);

            float effectiveEnergy = (bulletStopped ? safeIn : safeLost) * mult;
            float baseLin;
            float baseTorque;
            switch (region)
            {
                case AnatomicalRegion.Head:
                    baseLin = 6.2f;
                    baseTorque = 2.6f;
                    break;
                case AnatomicalRegion.Chest:
                    baseLin = 14.5f;
                    baseTorque = 5.4f;
                    break;
                case AnatomicalRegion.Pelvis:
                    baseLin = 13.0f;
                    baseTorque = 4.6f;
                    break;
                case AnatomicalRegion.Thigh:
                    baseLin = 10.5f;
                    baseTorque = 3.8f;
                    break;
                default:
                    baseLin = 6.8f;
                    baseTorque = 2.4f;
                    break;
            }

            // Smooth square-root scaling prevents ragdoll launches even on .50 BMG while keeping punch crisp
            float energyScale = (float)Math.Sqrt(SimMath.Clamp(effectiveEnergy, 0.05f, 12.0f));
            float liveScale = targetAlive ? 0.68f : 1.05f;

            float linImpulse = SimMath.Clamp(baseLin * energyScale * liveScale, 1.2f, targetAlive ? 28.0f : 44.0f);
            float torqueImpulse = SimMath.Clamp(baseTorque * energyScale * liveScale, 0.4f, targetAlive ? 10.5f : 17.0f);

            float maxAngle = GetFlinchAngleLimitDeg(region);
            float targetAngle = targetAlive
                ? SimMath.Clamp(maxAngle * SimMath.Clamp(0.32f + 0.50f * (energyScale * 0.55f), 0.25f, 1.0f), 4.0f, maxAngle)
                : 0f;
            float duration = targetAlive
                ? SimMath.Clamp(0.16f + 0.14f * SimMath.Clamp01(effectiveEnergy / 2.2f), 0.16f, 0.36f)
                : 0f;

            return new BallisticImpulseOutput
            {
                LinearImpulseNs = linImpulse,
                TorqueImpulseNm = torqueImpulse,
                EnergyTransferRatio = transferRatio,
                ApplyLocalFlinch = targetAlive && targetAngle >= 4.0f,
                FlinchMaxAngleDeg = maxAngle,
                FlinchTargetAngleDeg = targetAngle,
                FlinchDurationSec = duration,
                ReturnStiffness = region == AnatomicalRegion.Head ? 42f : (region == AnatomicalRegion.Chest ? 34f : 28f),
                ReturnDamping = region == AnatomicalRegion.Head ? 7.5f : 6.2f
            };
        }

        /// <summary>
        /// Armor-aware overload aligning kinetic impulse and bounded local flinch with
        /// armor plate/helmet outcomes and backface blunt trauma (preserving BAL-001..003).
        /// </summary>
        public static BallisticImpulseOutput EvaluateImpactAndFlinch(
            AnatomicalRegion region,
            float incomingEnergy,
            float energyLost,
            float tissueImpulseMultiplier,
            bool bulletStopped,
            bool targetAlive,
            ArmorOutcome armorOutcome,
            float backfaceTrauma)
        {
            float safeBackface = (float.IsNaN(backfaceTrauma) || float.IsInfinity(backfaceTrauma))
                ? 0f : SimMath.Clamp(backfaceTrauma, 0f, 80f);

            bool stoppedByArmor = armorOutcome == ArmorOutcome.StoppedByPlate
                || armorOutcome == ArmorOutcome.DeflectedByHelmet;
            bool effectiveStopped = bulletStopped || stoppedByArmor;

            BallisticImpulseOutput result = EvaluateImpactAndFlinch(
                region,
                incomingEnergy,
                effectiveStopped ? incomingEnergy : energyLost,
                tissueImpulseMultiplier,
                effectiveStopped,
                targetAlive);

            float staggerScale = LethalityModel.GetExpectedFlinchScaleForArmor(
                armorOutcome, incomingEnergy, safeBackface);

            if (stoppedByArmor)
            {
                float bluntBoost = 0.85f + 0.45f * staggerScale;
                result.LinearImpulseNs = SimMath.Clamp(result.LinearImpulseNs * bluntBoost, 1.2f, targetAlive ? 28.0f : 44.0f);
                result.TorqueImpulseNm = SimMath.Clamp(result.TorqueImpulseNm * (0.85f + 0.35f * staggerScale), 0.4f, targetAlive ? 10.5f : 17.0f);
                if (targetAlive)
                {
                    result.FlinchTargetAngleDeg = SimMath.Clamp(
                        result.FlinchTargetAngleDeg * (0.78f + 0.42f * staggerScale),
                        4.0f,
                        result.FlinchMaxAngleDeg);
                    result.FlinchDurationSec = SimMath.Clamp(
                        result.FlinchDurationSec + 0.06f * staggerScale,
                        0.16f,
                        0.38f);
                    result.ApplyLocalFlinch = true;
                }
            }
            else if (armorOutcome == ArmorOutcome.PenetratedPlate || armorOutcome == ArmorOutcome.PenetratedHelmet)
            {
                float breachBoost = 1.0f + 0.18f * staggerScale;
                result.LinearImpulseNs = SimMath.Clamp(result.LinearImpulseNs * breachBoost, 1.2f, targetAlive ? 28.0f : 44.0f);
                if (targetAlive)
                {
                    result.FlinchTargetAngleDeg = SimMath.Clamp(
                        result.FlinchTargetAngleDeg * (1.0f + 0.15f * staggerScale),
                        4.0f,
                        result.FlinchMaxAngleDeg);
                }
            }

            return result;
        }
    }
}
