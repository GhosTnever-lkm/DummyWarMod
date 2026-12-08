using System;

namespace DummyWarMod.Simulation
{
    public enum ObstacleMaterial
    {
        Glass = 0,
        PlasterDrywall = 1,
        Wood = 2,
        SheetMetal = 3,
        EarthSandbag = 4,
        Brick = 5,
        Concrete = 6,
        SteelArmor = 7
    }

    public struct PenetrationResult
    {
        public bool Penetrated;
        public bool Ricocheted;
        public float ExitSpeed;
        public float ResidualEnergy;
        public SimVec3 ExitDirection;
        public float EffectiveThickness;
        public ObstacleMaterial Material;
    }

    /// <summary>
    /// Pure simulation model for realistic distance-dependent ballistics, transonic drag,
    /// obstacle material penetration (wood, drywall, sheet metal, sandbags, brick, concrete, steel),
    /// exit velocity/deflection, and grazing-angle ricochets.
    /// </summary>
    public static class BallisticsModel
    {
        public const float SpeedOfSoundMs = 343f;

        /// <summary>
        /// Classifies surface material from collider/material names (case-insensitive).
        /// </summary>
        public static ObstacleMaterial ClassifyMaterial(string materialName, string colliderName)
        {
            string combined = ((materialName ?? "") + " " + (colliderName ?? "")).ToLowerInvariant();

            if (combined.Contains("glass") || combined.Contains("window") || combined.Contains("pane"))
                return ObstacleMaterial.Glass;
            if (combined.Contains("plaster") || combined.Contains("drywall") || combined.Contains("gypsum") || combined.Contains("cardboard") || combined.Contains("fence_mesh"))
                return ObstacleMaterial.PlasterDrywall;
            if (combined.Contains("wood") || combined.Contains("plank") || combined.Contains("crate") || combined.Contains("door") || combined.Contains("timber") || combined.Contains("tree") || combined.Contains("bark") || combined.Contains("fence") || combined.Contains("pallet"))
                return ObstacleMaterial.Wood;
            if (combined.Contains("sheet") || combined.Contains("corrug") || combined.Contains("tin") || combined.Contains("car") || combined.Contains("hood") || combined.Contains("garage") || combined.Contains("sign") || combined.Contains("barrel"))
                return ObstacleMaterial.SheetMetal;
            if (combined.Contains("sandbag") || combined.Contains("earth") || combined.Contains("dirt") || combined.Contains("mud") || combined.Contains("ground") || combined.Contains("trench") || combined.Contains("terrain") || combined.Contains("soil"))
                return ObstacleMaterial.EarthSandbag;
            if (combined.Contains("brick") || combined.Contains("masonry"))
                return ObstacleMaterial.Brick;
            if (combined.Contains("armor") || combined.Contains("armour") || combined.Contains("btr") || combined.Contains("m113") || combined.Contains("tank") || combined.Contains("plate") || combined.Contains("steel") || combined.Contains("iron") || combined.Contains("metal") || combined.Contains("rust"))
                return ObstacleMaterial.SteelArmor;

            // Default structural wall in ruined urban maps is concrete/masonry
            return ObstacleMaterial.Concrete;
        }

        /// <summary>
        /// Effective drag coefficient including transonic wave-drag spike around Mach 0.85..1.35.
        /// Makes bullets lose speed & energy realistically with distance.
        /// </summary>
        public static float EffectiveDrag(float baseDrag, float speedMs)
        {
            float mach = speedMs / SpeedOfSoundMs;
            float waveMult;
            if (mach < 0.8f)
                waveMult = 0.88f;
            else if (mach <= 1.2f)
                waveMult = SimMath.Lerp(0.88f, 1.38f, (mach - 0.8f) / 0.4f);
            else if (mach <= 2.4f)
                waveMult = SimMath.Lerp(1.38f, 1.05f, (mach - 1.2f) / 1.2f);
            else
                waveMult = 1.02f;
            return baseDrag * waveMult;
        }

        /// <summary>
        /// Advances bullet velocity & position by step h (seconds) with wind, gravity, and transonic drag.
        /// </summary>
        public static void StepFlight(ref SimVec3 pos, ref SimVec3 vel, SimVec3 wind, float baseDrag, float gravityY, float h)
        {
            SimVec3 rel = vel - wind;
            float speed = rel.Magnitude;
            float effDrag = EffectiveDrag(baseDrag, speed);
            SimVec3 nextVel = wind + rel * SimMath.Exp(-effDrag * speed * h) + new SimVec3(0f, gravityY * h, 0f);
            pos = pos + (vel + nextVel) * (0.5f * h);
            vel = nextVel;
        }

        /// <summary>
        /// DummyWar-compatible normalized kinetic energy metric + distance decay check.
        /// </summary>
        public static float EnergyOf(float massKg, float speedMs)
        {
            float ke = 0.5f * Math.Max(0.0001f, massKg) * speedMs * speedMs;
            return SimMath.Pow(ke / 486f, 0.6f);
        }

        /// <summary>
        /// Resistance factor (J / meter equivalent scaled to normalized penetration power) per material.
        /// </summary>
        public static float MaterialResistance(ObstacleMaterial mat)
        {
            switch (mat)
            {
                case ObstacleMaterial.Glass:          return 0.18f;
                case ObstacleMaterial.PlasterDrywall: return 1.1f;
                case ObstacleMaterial.Wood:           return 2.6f;
                case ObstacleMaterial.SheetMetal:     return 5.2f;
                case ObstacleMaterial.EarthSandbag:   return 6.8f;
                case ObstacleMaterial.Brick:          return 8.5f;
                case ObstacleMaterial.Concrete:       return 13.5f;
                case ObstacleMaterial.SteelArmor:     return 42.0f;
                default:                              return 13.5f;
            }
        }

        public static float RicochetHardness(ObstacleMaterial mat)
        {
            switch (mat)
            {
                case ObstacleMaterial.Glass:          return 0.15f;
                case ObstacleMaterial.PlasterDrywall: return 0.12f;
                case ObstacleMaterial.Wood:           return 0.35f;
                case ObstacleMaterial.EarthSandbag:   return 0.25f;
                case ObstacleMaterial.Brick:          return 0.60f;
                case ObstacleMaterial.SheetMetal:     return 0.85f;
                case ObstacleMaterial.Concrete:       return 0.78f;
                case ObstacleMaterial.SteelArmor:     return 0.96f;
                default:                              return 0.65f;
            }
        }

        /// <summary>
        /// Evaluates obstacle impact: ricochet vs penetration vs stop, with thickness,
        /// impact obliquity, caliber mass/speed, exit speed retention, and post-barrier deflection.
        /// </summary>
        public static PenetrationResult EvaluateObstacleImpact(
            SimVec3 direction,
            SimVec3 hitNormal,
            float speedMs,
            float massKg,
            float thicknessMeters,
            ObstacleMaterial material,
            bool isFragment,
            float rng01,
            SimVec3 scatterUnitSphere)
        {
            SimVec3 dir = direction.Normalized();
            SimVec3 n = hitNormal.Normalized();

            // Grazing angle from surface plane (0 deg = parallel grazing, 90 deg = perpendicular hit)
            float incidenceFromNormal = SimVec3.AngleDeg(-dir, n);
            float grazingAngleDeg = Math.Max(0f, 90f - incidenceFromNormal);
            float cosIncidence = Math.Max(0.20f, (float)Math.Cos(incidenceFromNormal * SimMath.Deg2Rad));

            // 1. Check grazing ricochet first
            float hardness = RicochetHardness(material);
            float maxGlanceDeg = SimMath.Lerp(8f, 24f, hardness);
            if (grazingAngleDeg < maxGlanceDeg && speedMs > 120f)
            {
                float ricochetProb = hardness * (1f - grazingAngleDeg / maxGlanceDeg) * (isFragment ? 0.35f : 0.90f);
                if (rng01 < ricochetProb)
                {
                    SimVec3 refl = SimVec3.Reflect(dir, n);
                    SimVec3 outDir = (refl + n * 0.06f + scatterUnitSphere * 0.07f).Normalized();
                    float keep = SimMath.Lerp(0.35f, 0.72f, 1f - grazingAngleDeg / maxGlanceDeg);
                    float exitSpd = speedMs * keep;
                    return new PenetrationResult
                    {
                        Penetrated = false,
                        Ricocheted = true,
                        ExitSpeed = exitSpd,
                        ResidualEnergy = EnergyOf(massKg, exitSpd),
                        ExitDirection = outDir,
                        EffectiveThickness = thicknessMeters,
                        Material = material
                    };
                }
            }

            // 2. Penetration power scales with kinetic energy & sectional density (heavier rifle rounds punch deeper!)
            float effThickness = Math.Max(0.01f, thicknessMeters) / cosIncidence;
            // Calibrate so:
            // - 5.45mm (3.4g @ 890m/s) -> power ~ 1.05: penetrates ~35cm wood, ~15cm brick/sandbag, thin sheet metal, NOT thick concrete/armor
            // - 7.62x54R (9.6g @ 830m/s) -> power ~ 2.15: penetrates ~75cm wood, ~22cm brick, ~15cm concrete, light metal
            // - 9mm pistol (7.5g @ 360m/s) -> power ~ 0.42: penetrates drywall, ~14cm wood, NOT brick/concrete/sandbags
            float ke = 0.5f * Math.Max(0.0005f, massKg) * speedMs * speedMs;
            float sectionalBonus = SimMath.Clamp(SimMath.Pow(massKg / 0.004f, 0.25f), 0.65f, 1.85f);
            float penPower = (ke / 1350f) * sectionalBonus * (isFragment ? 0.35f : 1.0f);

            float barrierCost = effThickness * MaterialResistance(material);
            if (penPower > barrierCost && speedMs > 140f)
            {
                float ratio = SimMath.Clamp01((penPower - barrierCost) / Math.Max(0.05f, penPower));
                float exitSpeed = speedMs * SimMath.Sqrt(ratio) * 0.92f;
                if (exitSpeed >= 105f)
                {
                    // Denser barriers induce slight tumble/deflection on exit
                    float scatterMag = SimMath.Lerp(0.015f, 0.09f, 1f - ratio);
                    SimVec3 exitDir = (dir + scatterUnitSphere * scatterMag).Normalized();
                    return new PenetrationResult
                    {
                        Penetrated = true,
                        Ricocheted = false,
                        ExitSpeed = exitSpeed,
                        ResidualEnergy = EnergyOf(massKg, exitSpeed),
                        ExitDirection = exitDir,
                        EffectiveThickness = effThickness,
                        Material = material
                    };
                }
            }

            return new PenetrationResult
            {
                Penetrated = false,
                Ricocheted = false,
                ExitSpeed = 0f,
                ResidualEnergy = 0f,
                ExitDirection = dir,
                EffectiveThickness = effThickness,
                Material = material
            };
        }
    }
}
