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

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        private static bool IsFinite(SimVec3 v) => IsFinite(v.X) && IsFinite(v.Y) && IsFinite(v.Z);

        /// <summary>
        /// Classifies surface material from collider/material names (case-insensitive, zero-alloc,
        /// boundary-aware to prevent false positives like Panel->Glass, Street->Wood, Environment->SteelArmor).
        /// </summary>
        public static ObstacleMaterial ClassifyMaterial(string materialName, string colliderName)
        {
            bool hasGlass = HasWord(materialName, colliderName, "glass", leftBound: false, rightBound: false)
                || HasWord(materialName, colliderName, "pane", leftBound: true, rightBound: true, allowPluralS: true);
            if (hasGlass)
                return ObstacleMaterial.Glass;

            bool hasStructuralFrame = HasWord(materialName, colliderName, "sill", leftBound: true, rightBound: false)
                || HasWord(materialName, colliderName, "lintel", leftBound: true, rightBound: false)
                || HasWord(materialName, colliderName, "frame", leftBound: true, rightBound: false)
                || HasWord(materialName, colliderName, "concrete", leftBound: false, rightBound: false)
                || HasWord(materialName, colliderName, "brick", leftBound: false, rightBound: false)
                || HasWord(materialName, colliderName, "wood", leftBound: false, rightBound: false)
                || HasWord(materialName, colliderName, "steel", leftBound: false, rightBound: false)
                || HasWord(materialName, colliderName, "metal", leftBound: false, rightBound: false);
            if (!hasStructuralFrame && HasWord(materialName, colliderName, "window", leftBound: true, rightBound: false))
                return ObstacleMaterial.Glass;

            if (HasWord(materialName, colliderName, "plaster", leftBound: false, rightBound: false)
                || HasWord(materialName, colliderName, "drywall", leftBound: false, rightBound: false)
                || HasWord(materialName, colliderName, "gypsum", leftBound: false, rightBound: false)
                || HasWord(materialName, colliderName, "cardboard", leftBound: false, rightBound: false)
                || HasWord(materialName, colliderName, "carton", leftBound: true, rightBound: false)
                || HasWord(materialName, colliderName, "fence_mesh", leftBound: false, rightBound: false)
                || HasWord(materialName, colliderName, "chainlink", leftBound: false, rightBound: false))
                return ObstacleMaterial.PlasterDrywall;

            bool hasHeavyArmor = HasWord(materialName, colliderName, "armor", leftBound: true, rightBound: false)
                || HasWord(materialName, colliderName, "armour", leftBound: true, rightBound: false)
                || HasWord(materialName, colliderName, "btr", leftBound: true, rightBound: true)
                || HasWord(materialName, colliderName, "m113", leftBound: true, rightBound: true)
                || HasWord(materialName, colliderName, "tank", leftBound: true, rightBound: true, allowPluralS: true);
            if (hasHeavyArmor)
                return ObstacleMaterial.SteelArmor;

            bool hasMetalToken = HasWord(materialName, colliderName, "metal", leftBound: false, rightBound: false)
                || HasWord(materialName, colliderName, "steel", leftBound: false, rightBound: false)
                || HasWord(materialName, colliderName, "iron", leftBound: true, rightBound: true);

            if (HasWord(materialName, colliderName, "sheet", leftBound: true, rightBound: false)
                || HasWord(materialName, colliderName, "corrug", leftBound: false, rightBound: false)
                || HasWord(materialName, colliderName, "tin", leftBound: true, rightBound: true)
                || HasWord(materialName, colliderName, "car", leftBound: true, rightBound: true, allowPluralS: true)
                || HasWord(materialName, colliderName, "hood", leftBound: true, rightBound: true, allowPluralS: true)
                || HasWord(materialName, colliderName, "garage", leftBound: true, rightBound: false)
                || HasWord(materialName, colliderName, "sign", leftBound: true, rightBound: false)
                || HasWord(materialName, colliderName, "barrel", leftBound: true, rightBound: false)
                || (hasMetalToken && (HasWord(materialName, colliderName, "door", leftBound: true, rightBound: false)
                    || HasWord(materialName, colliderName, "fence", leftBound: true, rightBound: false))))
                return ObstacleMaterial.SheetMetal;

            if (HasWord(materialName, colliderName, "wood", leftBound: false, rightBound: false)
                || HasWord(materialName, colliderName, "plywood", leftBound: false, rightBound: false)
                || HasWord(materialName, colliderName, "plank", leftBound: true, rightBound: false)
                || HasWord(materialName, colliderName, "crate", leftBound: true, rightBound: false)
                || HasWord(materialName, colliderName, "door", leftBound: true, rightBound: false)
                || HasWord(materialName, colliderName, "timber", leftBound: true, rightBound: false)
                || HasWord(materialName, colliderName, "tree", leftBound: true, rightBound: false)
                || HasWord(materialName, colliderName, "bark", leftBound: true, rightBound: false)
                || HasWord(materialName, colliderName, "fence", leftBound: true, rightBound: false)
                || HasWord(materialName, colliderName, "pallet", leftBound: true, rightBound: false))
                return ObstacleMaterial.Wood;

            if (HasWord(materialName, colliderName, "sandbag", leftBound: false, rightBound: false)
                || HasWord(materialName, colliderName, "earth", leftBound: true, rightBound: false)
                || HasWord(materialName, colliderName, "dirt", leftBound: true, rightBound: false)
                || HasWord(materialName, colliderName, "mud", leftBound: true, rightBound: false)
                || HasWord(materialName, colliderName, "ground", leftBound: true, rightBound: false)
                || HasWord(materialName, colliderName, "trench", leftBound: true, rightBound: false)
                || HasWord(materialName, colliderName, "terrain", leftBound: false, rightBound: false)
                || HasWord(materialName, colliderName, "soil", leftBound: true, rightBound: false)
                || HasWord(materialName, colliderName, "grass", leftBound: true, rightBound: false)
                || HasWord(materialName, colliderName, "gravel", leftBound: true, rightBound: false)
                || HasWord(materialName, colliderName, "sand", leftBound: true, rightBound: false)
                || HasWord(materialName, colliderName, "lawn", leftBound: true, rightBound: true)
                || HasWord(materialName, colliderName, "meadow", leftBound: true, rightBound: false)
                || HasWord(materialName, colliderName, "field", leftBound: true, rightBound: true, allowPluralS: true))
                return ObstacleMaterial.EarthSandbag;

            if (HasWord(materialName, colliderName, "brick", leftBound: false, rightBound: false)
                || HasWord(materialName, colliderName, "masonry", leftBound: false, rightBound: false))
                return ObstacleMaterial.Brick;

            if (hasMetalToken
                || HasWord(materialName, colliderName, "plate", leftBound: true, rightBound: false)
                || HasWord(materialName, colliderName, "rust", leftBound: true, rightBound: false))
                return ObstacleMaterial.SteelArmor;

            // Default structural wall in ruined urban maps is concrete/masonry
            return ObstacleMaterial.Concrete;
        }

        private static bool HasWord(string a, string b, string wordLower, bool leftBound, bool rightBound, bool allowPluralS = false)
        {
            return MatchWordInString(a, wordLower, leftBound, rightBound, allowPluralS)
                || MatchWordInString(b, wordLower, leftBound, rightBound, allowPluralS);
        }

        private static bool MatchWordInString(string text, string wordLower, bool leftBound, bool rightBound, bool allowPluralS)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(wordLower)) return false;
            int wLen = wordLower.Length;
            int maxStart = text.Length - wLen;
            if (maxStart < 0) return false;

            for (int i = 0; i <= maxStart; i++)
            {
                bool matched = true;
                for (int k = 0; k < wLen; k++)
                {
                    char c = text[i + k];
                    if (c >= 'A' && c <= 'Z') c = (char)(c + 32);
                    if (c != wordLower[k])
                    {
                        matched = false;
                        break;
                    }
                }
                if (!matched) continue;

                if (leftBound && i > 0)
                {
                    char prev = text[i - 1];
                    char first = text[i];
                    bool camelStart = (prev >= 'a' && prev <= 'z') && (first >= 'A' && first <= 'Z');
                    if (IsAsciiLetter(prev) && !camelStart) continue;
                }

                if (rightBound)
                {
                    int end = i + wLen;
                    if (end < text.Length)
                    {
                        char next = text[end];
                        if (allowPluralS && (next == 's' || next == 'S'))
                        {
                            int afterS = end + 1;
                            if (afterS == text.Length) return true;
                            char next2 = text[afterS];
                            bool camelAfterS = (next >= 'a' && next <= 'z') && (next2 >= 'A' && next2 <= 'Z');
                            if (!IsAsciiLetter(next2) || camelAfterS) return true;
                        }
                        char last = text[end - 1];
                        bool camelEnd = (last >= 'a' && last <= 'z') && (next >= 'A' && next <= 'Z');
                        if (IsAsciiLetter(next) && !camelEnd) continue;
                    }
                }

                return true;
            }
            return false;
        }

        private static bool IsAsciiLetter(char c)
        {
            return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
        }

        /// <summary>
        /// Effective drag coefficient including transonic wave-drag spike around Mach 0.85..1.35.
        /// Makes bullets lose speed & energy realistically with distance.
        /// </summary>
        public static float EffectiveDrag(float baseDrag, float speedMs)
        {
            baseDrag = SimMath.Sanitize(baseDrag); speedMs = SimMath.Sanitize(speedMs);
            if (!(baseDrag > 0f) || float.IsInfinity(baseDrag)) return 0f;
            float spd = (speedMs > 0f && !float.IsInfinity(speedMs)) ? speedMs : 0f;
            float mach = spd / SpeedOfSoundMs;
            float waveMult;
            if (mach < 0.8f)
                waveMult = 0.88f;
            else if (mach <= 1.2f)
                waveMult = SimMath.Lerp(0.88f, 1.38f, (mach - 0.8f) / 0.4f);
            else if (mach <= 2.4f)
                waveMult = SimMath.Lerp(1.38f, 1.05f, (mach - 1.2f) / 1.2f);
            else
                waveMult = 1.02f;
            float result = baseDrag * waveMult;
            return (IsFinite(result) && result > 0f) ? result : 0f;
        }

        /// <summary>
        /// Advances bullet velocity & position by step h (seconds) with wind, gravity, and transonic drag.
        /// </summary>
        public static void StepFlight(ref SimVec3 pos, ref SimVec3 vel, SimVec3 wind, float baseDrag, float gravityY, float h)
        {
            baseDrag = SimMath.Sanitize(baseDrag); gravityY = SimMath.Sanitize(gravityY); h = SimMath.Sanitize(h);
            if (!IsFinite(pos)) pos = SimVec3.Zero;
            if (!IsFinite(vel)) vel = SimVec3.Zero;
            if (!IsFinite(wind)) wind = SimVec3.Zero;
            if (!(h > 0f) || !IsFinite(h)) return;
            SimVec3 rel = vel - wind;
            float speed = rel.Magnitude;
            if (!IsFinite(speed)) return;
            float effDrag = EffectiveDrag(baseDrag, speed);
            float dragExpArg = effDrag * speed * h;
            float dragFactor = (IsFinite(dragExpArg) && dragExpArg > 0f) ? SimMath.Exp(-dragExpArg) : 1f;
            if (!IsFinite(dragFactor)) dragFactor = 0f;
            SimVec3 nextVel = wind + rel * dragFactor + new SimVec3(0f, gravityY * h, 0f);
            if (!IsFinite(nextVel)) return;
            SimVec3 nextPos = pos + (vel + nextVel) * (0.5f * h);
            if (!IsFinite(nextPos)) return;
            pos = nextPos;
            vel = nextVel;
        }

        /// <summary>
        /// DummyWar-compatible normalized kinetic energy metric + distance decay check.
        /// </summary>
        public static float EnergyOf(float massKg, float speedMs)
        {
            massKg = SimMath.Sanitize(massKg); speedMs = SimMath.Sanitize(speedMs);
            if (!(speedMs > 0f) || !IsFinite(speedMs)) return 0f;
            float m = (massKg > 0.0001f && IsFinite(massKg)) ? massKg : 0.0001f;
            float ke = 0.5f * m * speedMs * speedMs;
            if (!IsFinite(ke) || !(ke > 0f)) return 0f;
            float e = SimMath.Pow(ke / 486f, 0.6f);
            return (IsFinite(e) && e > 0f) ? e : 0f;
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
            speedMs = SimMath.Sanitize(speedMs); massKg = SimMath.Sanitize(massKg); thicknessMeters = SimMath.Sanitize(thicknessMeters); rng01 = SimMath.Sanitize(rng01);
            if (!(speedMs > 0f) || !IsFinite(speedMs)
                || !(massKg > 0f) || !IsFinite(massKg)
                || !IsFinite(direction)
                || !(direction.SqrMagnitude > 1e-10f)
                || !IsFinite(direction.SqrMagnitude))
            {
                return new PenetrationResult
                {
                    Penetrated = false,
                    Ricocheted = false,
                    ExitSpeed = 0f,
                    ResidualEnergy = 0f,
                    ExitDirection = SimVec3.Forward,
                    EffectiveThickness = (thicknessMeters > 0.01f && !float.IsInfinity(thicknessMeters)) ? thicknessMeters : 0.01f,
                    Material = material
                };
            }

            SimVec3 dir = direction.Normalized();
            SimVec3 n = (IsFinite(hitNormal) && IsFinite(hitNormal.SqrMagnitude) && hitNormal.SqrMagnitude > 1e-10f) ? hitNormal.Normalized() : -dir;
            // Ensure hitNormal faces against incoming ray (prevents inverted backface normals reflecting INTO obstacle)
            if (SimVec3.Dot(dir, n) > 0f) n = -n;

            float safeThickness = (thicknessMeters > 0f && !float.IsInfinity(thicknessMeters)) ? thicknessMeters : 10f;
            float safeRng = !IsFinite(rng01) ? 0.5f : SimMath.Clamp01(rng01);
            SimVec3 safeScatter = !IsFinite(scatterUnitSphere)
                ? SimVec3.Zero
                : scatterUnitSphere;

            // The reverse cast already measures the oblique chord, not the wall's normal thickness.
            float incidence = SimMath.Clamp01(-SimVec3.Dot(dir, n));
            float ke = 0.5f * massKg * speedMs * speedMs;

            // 1. Check grazing ricochet first
            float hardness = RicochetHardness(material);
            float glance = SimMath.Clamp01(1f - incidence / SimMath.Lerp(0.14f, 0.41f, hardness));
            if (glance > 0f && speedMs > 120f && IsFinite(ke))
            {
                float energyFactor = SimMath.Clamp01(ke / 300f);
                float ricochetProb = hardness * glance * energyFactor * (isFragment ? 0.35f : 0.90f);
                float keep = SimMath.Lerp(0.30f, 0.74f, glance) * (0.70f + 0.30f * hardness);
                float exitSpd = speedMs * keep;
                if (safeRng < ricochetProb && exitSpd >= BallisticPenetrationModel.MinExitSpeedMps)
                {
                    SimVec3 refl = SimVec3.Reflect(dir, n);
                    SimVec3 tangentScatter = safeScatter - n * SimVec3.Dot(safeScatter, n);
                    SimVec3 outCand = refl + n * 0.06f + tangentScatter * 0.07f;
                    SimVec3 outDir = (IsFinite(outCand) && IsFinite(outCand.SqrMagnitude) && outCand.SqrMagnitude > 1e-10f) ? outCand.Normalized() : refl;
                    return new PenetrationResult
                    {
                        Penetrated = false,
                        Ricocheted = true,
                        ExitSpeed = exitSpd,
                        ResidualEnergy = EnergyOf(massKg, exitSpd),
                        ExitDirection = outDir,
                        EffectiveThickness = safeThickness,
                        Material = material
                    };
                }
            }

            // 2. Penetration power scales with kinetic energy & sectional density (heavier rifle rounds punch deeper!)
            float effThickness = Math.Max(0.01f, safeThickness);
            // Calibrate so:
            // - 5.45mm (3.4g @ 890m/s) -> power ~ 1.05: penetrates ~35cm wood, ~15cm brick/sandbag, thin sheet metal, NOT thick concrete/armor
            // - 7.62x54R (9.6g @ 830m/s) -> power ~ 2.15: penetrates ~75cm wood, ~22cm brick, ~15cm concrete, light metal
            // - 9mm pistol (7.5g @ 360m/s) -> power ~ 0.42: penetrates drywall, ~14cm wood, NOT brick/concrete/sandbags
            float rawSec = SimMath.Pow(massKg / 0.004f, 0.25f);
            float sectionalBonus = IsFinite(rawSec) ? SimMath.Clamp(rawSec, 0.65f, 1.85f) : 1.85f;
            float penPower = IsFinite(ke) ? (ke / 1350f) * sectionalBonus * (isFragment ? 0.35f : 1.0f) : 0f;
            if (!IsFinite(penPower) || penPower < 0f) penPower = 0f;

            float obliquity = 1f - incidence;
            float barrierCost = effThickness * MaterialResistance(material) * (1f + hardness * obliquity * obliquity);
            if (IsFinite(barrierCost) && penPower > barrierCost && speedMs > 140f)
            {
                float ratio = SimMath.Clamp01((penPower - barrierCost) / Math.Max(0.05f, penPower));
                float exitSpeed = IsFinite(ratio) ? (speedMs * SimMath.Sqrt(ratio) * 0.92f) : 0f;
                if (IsFinite(exitSpeed) && exitSpeed >= 105f)
                {
                    // Denser barriers induce slight tumble/deflection on exit
                    float scatterMag = SimMath.Lerp(0.015f, 0.09f, 1f - ratio);
                    SimVec3 exitCand = dir + safeScatter * scatterMag;
                    SimVec3 exitDir = (IsFinite(exitCand) && IsFinite(exitCand.SqrMagnitude) && exitCand.SqrMagnitude > 1e-10f) ? exitCand.Normalized() : dir;
                    if (SimVec3.Dot(exitDir, n) >= 0f) exitDir = dir;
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
