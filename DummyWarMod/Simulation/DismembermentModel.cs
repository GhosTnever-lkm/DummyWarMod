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
    }
}
