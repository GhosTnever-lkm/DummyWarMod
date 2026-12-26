using System;

namespace DummyWarMod.Simulation
{
    /// <summary>Presentation only. Does not feed penetration, damage or armour durability.</summary>
    public struct ImpactVisualSpec
    {
        public int DustCount, ChipCount, SparkCount, ClodCount;
        public float SizeScale, LifeScale;
        public SimVec3 DustTint, ChipTint;
        public bool Flare;
        public int ParticleCount => DustCount + ChipCount + SparkCount + ClodCount;
    }

    public static class ImpactPresentationModel
    {
        // All near counts are at or below the old material burst; distance/governor only subtract.
        public static ImpactVisualSpec Evaluate(ObstacleMaterial material, float distanceM, float budgetScale01)
        {
            float distance = SimMath.Max(0f, SimMath.Sanitize(distanceM));
            float quality = SimMath.Clamp01(SimMath.Sanitize(budgetScale01))
                * (distance <= 24f ? 1f : distance <= 55f ? 0.65f : 0.35f);
            var s = new ImpactVisualSpec
            {
                SizeScale = 1f, LifeScale = distance <= 24f ? 1f : 0.65f,
                DustTint = new SimVec3(0.68f, 0.66f, 0.61f),
                ChipTint = new SimVec3(0.55f, 0.53f, 0.49f),
                DustCount = 3, ChipCount = 4
            };
            switch (material)
            {
                case ObstacleMaterial.EarthSandbag:
                    s.DustCount = 3; s.ChipCount = 0; s.ClodCount = 3;
                    s.DustTint = new SimVec3(0.56f, 0.49f, 0.39f); break;
                case ObstacleMaterial.SheetMetal:
                case ObstacleMaterial.SteelArmor:
                    s.DustCount = 1; s.ChipCount = 0;
                    s.SparkCount = material == ObstacleMaterial.SteelArmor ? 7 : 4;
                    s.Flare = material == ObstacleMaterial.SteelArmor && distance <= 24f && quality >= 0.8f;
                    s.SizeScale = 0.6f;
                    s.LifeScale *= 0.67f;
                    s.DustTint = new SimVec3(0.75f, 0.75f, 0.72f); break;
                case ObstacleMaterial.Wood:
                    s.DustCount = 2; s.ChipCount = 5; s.SizeScale = 0.8f; s.LifeScale *= 0.78f;
                    s.DustTint = new SimVec3(0.62f, 0.52f, 0.38f);
                    s.ChipTint = new SimVec3(0.52f, 0.36f, 0.20f); break;
                case ObstacleMaterial.Glass:
                    s.DustCount = 0; s.ChipCount = 5; s.SizeScale = 0.7f; s.LifeScale *= 0.86f;
                    s.ChipTint = new SimVec3(0.84f, 0.92f, 0.96f); break;
                case ObstacleMaterial.Brick:
                    s.DustTint = new SimVec3(0.65f, 0.40f, 0.29f);
                    s.ChipTint = new SimVec3(0.52f, 0.27f, 0.18f); break;
                case ObstacleMaterial.PlasterDrywall:
                    s.DustCount = 3; s.ChipCount = 2;
                    s.DustTint = new SimVec3(0.82f, 0.80f, 0.75f);
                    s.ChipTint = new SimVec3(0.72f, 0.70f, 0.65f); break;
            }
            s.DustCount = ScaleCount(s.DustCount, quality);
            s.ChipCount = ScaleCount(s.ChipCount, quality);
            s.SparkCount = ScaleCount(s.SparkCount, quality);
            s.ClodCount = ScaleCount(s.ClodCount, quality);
            return s;
        }

        private static int ScaleCount(int count, float quality)
        {
            return quality <= 0f || count == 0 ? 0 : Math.Max(1, (int)(count * quality));
        }

        // The vanilla body/blood pipeline owns flesh. Never overlay concrete dust on a person.
        public static bool ShouldEmitSurface(bool isBody) => !isBody;

        // Fallback only: explicit glass/metal/wood materials on a vehicle retain their identity.
        public static ObstacleMaterial ResolveVehicleFallback(ObstacleMaterial material, bool isVehicle)
        {
            return ResolveVehicleFallback(material, isVehicle, false);
        }

        // Heavy armored hulls emit SteelArmor sparks/flare; light vehicles emit SheetMetal sparks.
        public static ObstacleMaterial ResolveVehicleFallback(ObstacleMaterial material, bool isVehicle, bool isHeavyArmor)
        {
            if (!isVehicle || material != ObstacleMaterial.Concrete) return material;
            return isHeavyArmor ? ObstacleMaterial.SteelArmor : ObstacleMaterial.SheetMetal;
        }
    }
}
