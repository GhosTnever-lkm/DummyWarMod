using System;

namespace DummyWarMod.Simulation
{
    public struct BlastDismembermentResult
    {
        public bool ShouldSever;
        public float SeverChance;
        public float EffectiveMaxRangeMeters;
        public float ThrowSpeed;
        public float UpwardLift;
        public float AngularTumble;
        public float ArterialBleedRate;
        public float TraumaShock;
    }

    public struct BallisticDismembermentResult
    {
        public bool ShouldSever;
        public float SeverChance;
        public float ThrowSpeed;
        public float UpwardLift;
        public float AngularTumble;
        public float ArterialBleedRate;
        public float TraumaShock;
    }

    /// <summary>
    /// Pure simulation model for realistic close-range explosion dismemberment.
    /// Respects anatomical limb thickness (Hand/Foot -> Forearm/Shin -> UpperArm/Thigh -> point-blank Head),
    /// inverse blast attenuation with distance, and wall/cover Line-of-Sight protection (75% power reduction).
    /// </summary>
    public static class DismembermentModel
    {
        public static bool CanRegionDismember(AnatomicalRegion region)
        {
            return region != AnatomicalRegion.Chest && region != AnatomicalRegion.Pelvis;
        }

        public static float GetBaseRangeMeters(AnatomicalRegion region)
        {
            switch (region)
            {
                case AnatomicalRegion.Hand:
                case AnatomicalRegion.Foot:
                    return 2.80f;
                case AnatomicalRegion.Forearm:
                case AnatomicalRegion.Shin:
                    return 2.45f;
                case AnatomicalRegion.UpperArm:
                case AnatomicalRegion.Thigh:
                    return 1.85f;
                case AnatomicalRegion.Head:
                    return 1.10f;
                default:
                    return 0f;
            }
        }

        public static float GetMaxRangeMeters(AnatomicalRegion region, float blastPower, bool hasLineOfSight)
        {
            blastPower = SimMath.Sanitize(blastPower);
            float baseRange = GetBaseRangeMeters(region);
            if (baseRange <= 0f) return 0f;

            float safePower = (float.IsNaN(blastPower) || float.IsInfinity(blastPower)) ? 1.0f : blastPower;
            float clampedPower = SimMath.Clamp(safePower, 0.5f, 3.0f);
            float effectivePower = hasLineOfSight ? clampedPower : (clampedPower * 0.25f);
            return baseRange * (float)Math.Sqrt(effectivePower);
        }

        public static BlastDismembermentResult EvaluateBlastDismemberment(
            AnatomicalRegion region,
            float distMeters,
            float blastPower,
            bool hasLineOfSight,
            bool alreadyDead,
            float rng01)
        {
            if (!CanRegionDismember(region) || float.IsNaN(distMeters) || float.IsInfinity(distMeters))
            {
                return default;
            }

            float baseRange = GetBaseRangeMeters(region);
            float safePower = (float.IsNaN(blastPower) || float.IsInfinity(blastPower)) ? 1.0f : blastPower;
            float clampedPower = SimMath.Clamp(safePower, 0.5f, 3.0f);
            // Solid walls/cover cut effective blast overpressure & shrapnel power by 75%
            float effectivePower = hasLineOfSight ? clampedPower : (clampedPower * 0.25f);
            float powerScale = (float)Math.Sqrt(effectivePower);
            float maxRange = baseRange * powerScale;

            float d = SimMath.Max(0f, distMeters);
            if (d > maxRange || maxRange <= 0.01f)
            {
                return new BlastDismembermentResult
                {
                    ShouldSever = false,
                    SeverChance = 0f,
                    EffectiveMaxRangeMeters = maxRange
                };
            }

            float prox = SimMath.Clamp01(1f - d / maxRange);

            float regionBias;
            float massFactor;
            float baseBleed;
            float baseShock;
            switch (region)
            {
                case AnatomicalRegion.Hand:
                case AnatomicalRegion.Foot:
                    regionBias = 0.96f;
                    massFactor = 1.18f;
                    baseBleed = 18f;
                    baseShock = 22f;
                    break;
                case AnatomicalRegion.Forearm:
                case AnatomicalRegion.Shin:
                    regionBias = 0.88f;
                    massFactor = 1.00f;
                    baseBleed = 34f;
                    baseShock = 32f;
                    break;
                case AnatomicalRegion.UpperArm:
                case AnatomicalRegion.Thigh:
                    regionBias = 0.78f;
                    massFactor = 0.82f;
                    baseBleed = 56f;
                    baseShock = 46f;
                    break;
                case AnatomicalRegion.Head:
                    regionBias = 0.68f;
                    massFactor = 0.76f;
                    baseBleed = 85f;
                    baseShock = 100f;
                    break;
                default:
                    return default;
            }

            // Steep proximity falloff: point-blank (<0.8m) stays devastating while outer 1.5..2.8m edge is rare (prevents CQB meatgrinder)
            float chance = (0.06f + 0.78f * SimMath.Pow(prox, 1.55f)) * regionBias;
            if (!hasLineOfSight)
            {
                chance *= 0.22f;
            }
            if (alreadyDead)
            {
                chance *= 0.45f;
            }
            chance = SimMath.Clamp(chance, 0f, 0.88f);

            float safeRng = (float.IsNaN(rng01) || float.IsInfinity(rng01)) ? 1f : rng01;
            float roll = SimMath.Clamp01(safeRng);
            bool sever = roll < chance;
            if (!sever)
            {
                return new BlastDismembermentResult
                {
                    ShouldSever = false,
                    SeverChance = chance,
                    EffectiveMaxRangeMeters = maxRange
                };
            }

            float throwSpeed = SimMath.Clamp((3.2f + prox * 6.4f) * powerScale * massFactor, 2.2f, 13.5f);
            float upwardLift = SimMath.Clamp((1.2f + prox * 2.7f) * powerScale, 0.8f, 4.8f);
            float angularTumble = SimMath.Clamp((6.0f + prox * 11.5f) * massFactor, 4.0f, 22.0f);
            float bleedRate = (baseBleed + prox * 12f) * (alreadyDead ? 0.20f : 1.0f);
            float shock = alreadyDead ? 0f : baseShock;

            return new BlastDismembermentResult
            {
                ShouldSever = true,
                SeverChance = chance,
                EffectiveMaxRangeMeters = maxRange,
                ThrowSpeed = throwSpeed,
                UpwardLift = upwardLift,
                AngularTumble = angularTumble,
                ArterialBleedRate = bleedRate,
                TraumaShock = shock
            };
        }

        /// <summary>
        /// Evaluates ballistic limb amputation from heavy calibers (.50 BMG, .338 Magnum, 4-gauge KS-23M),
        /// or repeated concentrated rifle/MG hits tearing off a lower leg ("half leg"), forearm, hand, or foot.
        /// </summary>
        public static BallisticDismembermentResult EvaluateBallisticDismemberment(
            AnatomicalRegion region,
            float impactEnergy,
            int cumulativeHitsOnLimb,
            bool boneShattered,
            bool alreadyDead,
            float rng01)
        {
            if (!CanRegionDismember(region) || float.IsNaN(impactEnergy) || float.IsInfinity(impactEnergy) || impactEnergy <= 0f)
                return default;

            int hits = cumulativeHitsOnLimb < 1 ? 1 : cumulativeHitsOnLimb;
            float minSingleEnergy;
            float multiHitEnergy;
            int minMultiHits;
            float baseBleed;
            float baseShock;
            float massFactor;

            switch (region)
            {
                case AnatomicalRegion.Hand:
                case AnatomicalRegion.Foot:
                    minSingleEnergy = 3.8f;   // 4ga point-blank, .338, .50 BMG
                    multiHitEnergy = 1.45f;
                    minMultiHits = 5;
                    baseBleed = 20f;
                    baseShock = 24f;
                    massFactor = 1.15f;
                    break;
                case AnatomicalRegion.Forearm:
                case AnatomicalRegion.Shin: // "Half arm" / "Half leg" below elbow or knee — never tears off from 2-3 rifle rounds!
                    minSingleEnergy = 5.2f;   // .50 BMG / point-blank 4ga KS-23M
                    multiHitEnergy = 1.65f;
                    minMultiHits = 7;
                    baseBleed = 38f;
                    baseShock = 36f;
                    massFactor = 0.95f;
                    break;
                case AnatomicalRegion.UpperArm:
                case AnatomicalRegion.Thigh:
                    minSingleEnergy = 7.5f;   // .50 BMG / heavy anti-materiel only
                    multiHitEnergy = 2.20f;
                    minMultiHits = 9;
                    baseBleed = 58f;
                    baseShock = 52f;
                    massFactor = 0.78f;
                    break;
                case AnatomicalRegion.Head:
                    minSingleEnergy = 8.2f;   // .50 BMG / point-blank 4-gauge catastrophic head destruction
                    multiHitEnergy = 2.90f;
                    minMultiHits = 8;
                    baseBleed = 88f;
                    baseShock = 100f;
                    massFactor = 0.72f;
                    break;
                default:
                    return default;
            }

            float chance = 0f;
            if (impactEnergy >= minSingleEnergy)
            {
                float excess = SimMath.Clamp01((impactEnergy - minSingleEnergy) / SimMath.Max(1.8f, minSingleEnergy * 0.75f));
                chance = 0.42f + 0.46f * excess;
                if (boneShattered) chance += 0.10f;
            }
            else if (hits >= minMultiHits && impactEnergy >= multiHitEnergy && boneShattered)
            {
                float overHits = SimMath.Clamp01((hits - minMultiHits) * 0.20f);
                chance = 0.24f + 0.36f * overHits;
            }
            else
            {
                return default;
            }

            if (alreadyDead) chance *= 0.65f;
            chance = SimMath.Clamp(chance, 0f, 0.95f);

            float roll = (float.IsNaN(rng01) || float.IsInfinity(rng01)) ? 1f : SimMath.Clamp01(rng01);
            if (roll >= chance)
            {
                return new BallisticDismembermentResult { ShouldSever = false, SeverChance = chance };
            }

            float eScale = SimMath.Clamp((float)Math.Sqrt(SimMath.Clamp(impactEnergy, 0.8f, 14f)) * 0.55f, 0.7f, 2.2f);
            return new BallisticDismembermentResult
            {
                ShouldSever = true,
                SeverChance = chance,
                ThrowSpeed = SimMath.Clamp(2.8f * eScale * massFactor, 2.0f, 9.5f),
                UpwardLift = SimMath.Clamp(1.1f * eScale, 0.7f, 3.2f),
                AngularTumble = SimMath.Clamp(6.5f * eScale * massFactor, 4.0f, 18.0f),
                ArterialBleedRate = baseBleed * (alreadyDead ? 0.15f : 1.0f),
                TraumaShock = alreadyDead ? 0f : baseShock
            };
        }

        /// <summary>
        /// Evaluates systolic arterial pulse jet intensity [0..1] from an amputated limb stump.
        /// Stops cleanly (0) once the victim dies, bleeds out, or has a tourniquet applied!
        /// </summary>
        public static float EvaluateStumpArterialPulse(float timeSec, float remainingBlood01, bool tourniquetApplied, bool isDead)
        {
            timeSec = SimMath.Sanitize(timeSec); remainingBlood01 = SimMath.Sanitize(remainingBlood01);
            if (isDead || tourniquetApplied) return 0f;
            if (float.IsNaN(timeSec) || float.IsInfinity(timeSec)) return 0f;
            if (float.IsNaN(remainingBlood01) || float.IsInfinity(remainingBlood01) || remainingBlood01 <= 0.12f) return 0f;

            // Tachycardic ~115 BPM shock heart rate (~1.92 Hz) with sharp systolic jet peaks
            float cycle = (timeSec * 1.92f) % 1.0f;
            if (cycle < 0f) cycle += 1.0f;
            float systolic = cycle < 0.28f ? (float)Math.Sin(cycle / 0.28f * Math.PI) : 0.10f;
            float pressure = SimMath.Clamp01((remainingBlood01 - 0.10f) / 0.90f);
            return SimMath.Clamp01(systolic * (0.30f + 0.70f * pressure));
        }
    }
}
