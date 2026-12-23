using System;

namespace DummyWarMod.Simulation
{
    public struct BlastTraumaSummary
    {
        public float FragDamage;
        public float Overpressure01;
        public float BleedMlPerSec;
        public bool TriggersPneumothorax;
        public bool CausesKnockdown;
    }

    public struct CqbFragmentResult
    {
        public float AttenuatedDamage;
        public float DistanceFactor01;
        public float CoverFactor01;
        public float AngleFactor01;
        public bool DismembermentAllowed;
    }

    /// <summary>
    /// Pure-logic model for 3D Blast Overpressure, Indoor Barotrauma Amplification,
    /// and Cover-Attenuated Fragmentation (accelerated via Rust v280 dw_batch_fragmentation_eval).
    /// </summary>
    public static class FragmentationModel
    {
        public static float GetIndoorBarotraumaMultiplier(int acousticEnvMode)
        {
            // 0=Outdoor, 1=SemiEnclosed, 2=IndoorCQB
            if (acousticEnvMode == 2) return 1.65f;
            if (acousticEnvMode == 1) return 1.25f;
            return 1.0f;
        }

        public const float PointBlankDismemberRadiusM = 1.85f;
        public const float MaxFragEffectiveRadiusM = 16.0f;
        public const float IndoorCqbFragCap = 92.0f;

        /// <summary>
        /// Evaluates realistic fragment attenuation with distance falloff, cover blocking,
        /// target incidence angle, and bounded indoor CQB spall amplification (preventing
        /// hypertrophied grenade dismemberment inside rooms).
        /// </summary>
        public static CqbFragmentResult EvaluateFragmentAttenuation(
            float rawFragDamage,
            float distanceM,
            float coverFactor01,
            float incidenceCos,
            int acousticEnvMode)
        {
            float safeRaw = (float.IsNaN(rawFragDamage) || float.IsInfinity(rawFragDamage))
                ? 0f : SimMath.Max(0f, rawFragDamage);
            float safeDist = (float.IsNaN(distanceM) || float.IsInfinity(distanceM))
                ? MaxFragEffectiveRadiusM : SimMath.Max(0f, distanceM);
            float safeCover = (float.IsNaN(coverFactor01) || float.IsInfinity(coverFactor01))
                ? 0f : SimMath.Clamp01(coverFactor01);
            float safeCos = (float.IsNaN(incidenceCos) || float.IsInfinity(incidenceCos))
                ? 1f : SimMath.Clamp(Math.Abs(incidenceCos), 0.15f, 1.0f);

            if (safeRaw <= 0.01f || safeDist >= MaxFragEffectiveRadiusM)
            {
                return new CqbFragmentResult
                {
                    AttenuatedDamage = 0f,
                    DistanceFactor01 = 0f,
                    CoverFactor01 = safeCover,
                    AngleFactor01 = safeCos,
                    DismembermentAllowed = false
                };
            }

            float distNorm = safeDist / 4.2f;
            float distFactor = SimMath.Clamp01(1.0f / (1.0f + (float)Math.Pow(distNorm, 1.45)));
            float coverTransmission = SimMath.Lerp(1.0f, 0.10f, safeCover);
            return FinishFragmentHit(safeRaw * distFactor * coverTransmission, safeDist, safeCover, safeCos, acousticEnvMode, distFactor);
        }

        public static float SampleCover(bool pelvisBlocked, bool chestBlocked, bool headBlocked)
            => (pelvisBlocked ? 0.30f : 0f) + (chestBlocked ? 0.50f : 0f) + (headBlocked ? 0.20f : 0f);

        // BatchFragmentationEval already accounts for range, blast radius and cover.
        public static BlastTraumaSummary ResolveBatchHit(float fragments, float pressure, float distance,
            float cover, float incidence, int environment, bool armored, out bool canDismember)
        {
            float safeCos = SimMath.Clamp(Math.Abs(SimMath.Sanitize(incidence)), 0.15f, 1f);
            var hit = FinishFragmentHit(SimMath.Max(0f, SimMath.Sanitize(fragments)), distance, cover, safeCos, environment, 1f);
            var trauma = ComputeTargetTrauma(hit.AttenuatedDamage, pressure, armored);
            canDismember = hit.DismembermentAllowed && (!armored || AllowsDismemberment(trauma.FragDamage, distance, cover, environment));
            return trauma;
        }

        private static CqbFragmentResult FinishFragmentHit(float safeRaw, float safeDist, float safeCover,
            float safeCos, int acousticEnvMode, float distFactor)
        {
            float angleFactor = SimMath.Clamp(0.45f + 0.55f * safeCos, 0.45f, 1.0f);
            float envSpall = acousticEnvMode == 2 ? 1.12f : (acousticEnvMode == 1 ? 1.05f : 1.0f);

            float dmg = safeRaw * angleFactor * envSpall;
            if (float.IsNaN(dmg) || float.IsInfinity(dmg))
                dmg = safeRaw;
            if (acousticEnvMode == 2)
                dmg = SimMath.Min(dmg, IndoorCqbFragCap);

            return new CqbFragmentResult
            {
                AttenuatedDamage = dmg,
                DistanceFactor01 = distFactor,
                CoverFactor01 = safeCover,
                AngleFactor01 = angleFactor,
                DismembermentAllowed = AllowsDismemberment(dmg, safeDist, safeCover, acousticEnvMode)
            };
        }

        public static bool AllowsDismemberment(
            float effectiveFragDamage,
            float distanceM,
            float coverFactor01,
            int acousticEnvMode)
        {
            if (float.IsNaN(effectiveFragDamage) || float.IsInfinity(effectiveFragDamage)) return false;
            if (float.IsNaN(distanceM) || float.IsInfinity(distanceM) || distanceM < 0f) return false;
            float safeCover = (float.IsNaN(coverFactor01) || float.IsInfinity(coverFactor01))
                ? 0f : SimMath.Clamp01(coverFactor01);
            if (safeCover >= 0.50f) return false;
            float maxRadius = acousticEnvMode == 2 ? PointBlankDismemberRadiusM : (PointBlankDismemberRadiusM + 0.45f);
            float minDmg = acousticEnvMode == 2 ? 68.0f : 60.0f;
            return distanceM <= maxRadius && effectiveFragDamage >= minDmg;
        }

        public static BlastTraumaSummary ComputeTargetTraumaCqb(
            float rawFragDamage, float overpressure01, float distanceM,
            float coverFactor01, float incidenceCos, int acousticEnvMode, bool hasBodyArmor)
        {
            CqbFragmentResult atten = EvaluateFragmentAttenuation(
                rawFragDamage, distanceM, coverFactor01, incidenceCos, acousticEnvMode);
            return ComputeTargetTrauma(atten.AttenuatedDamage, overpressure01, hasBodyArmor);
        }

        public static BlastTraumaSummary ComputeTargetTrauma(
            float fragDamage, float overpressure01, bool hasBodyArmor)
        {
            fragDamage = (float.IsNaN(fragDamage) || float.IsInfinity(fragDamage)) ? 0f : SimMath.Max(0f, fragDamage);
            overpressure01 = (float.IsNaN(overpressure01) || float.IsInfinity(overpressure01)) ? 0f : SimMath.Clamp01(overpressure01);
            float effectiveFrag = hasBodyArmor ? fragDamage * 0.58f : fragDamage;
            float bleed = effectiveFrag > 6f ? SimMath.Clamp(effectiveFrag * 0.42f, 2f, 38f) : 0f;
            bool pneumo = overpressure01 >= 0.72f;
            bool knockdown = overpressure01 >= 0.42f || effectiveFrag >= 28f;

            return new BlastTraumaSummary
            {
                FragDamage = effectiveFrag,
                Overpressure01 = overpressure01,
                BleedMlPerSec = bleed,
                TriggersPneumothorax = pneumo,
                CausesKnockdown = knockdown
            };
        }
    }
}
