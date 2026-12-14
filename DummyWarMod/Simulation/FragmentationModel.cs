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

        public static BlastTraumaSummary ComputeTargetTrauma(
            float fragDamage, float overpressure01, bool hasBodyArmor)
        {
            fragDamage = SimMath.Sanitize(fragDamage); overpressure01 = SimMath.Sanitize(overpressure01);
            float effectiveFrag = hasBodyArmor ? fragDamage * 0.58f : fragDamage;
            float bleed = effectiveFrag > 6f ? SimMath.Clamp(effectiveFrag * 0.42f, 2f, 38f) : 0f;
            bool pneumo = overpressure01 >= 0.72f;
            bool knockdown = overpressure01 >= 0.42f || effectiveFrag >= 28f;

            return new BlastTraumaSummary
            {
                FragDamage = effectiveFrag,
                Overpressure01 = SimMath.Clamp(overpressure01, 0f, 1f),
                BleedMlPerSec = bleed,
                TriggersPneumothorax = pneumo,
                CausesKnockdown = knockdown
            };
        }
    }
}
