using System;

namespace DummyWarMod.Simulation
{
    public enum WeaponMechanismKind
    {
        GasPiston = 0,          // AK-74M, AKM, PKM, RPK, SCAR
        DirectImpingement = 1,  // M4A1, MK18, M16
        RollerDelayed = 2,      // MP5, G3
        Blowback = 3,           // PP-19, UMP, Mac-10, PM
        ShortRecoil = 4,        // Glock, M9, Desert Eagle
        BoltAction = 5,         // Mosin, AWM, M24, Barrett M99
        PumpAction = 6,         // Mossberg, KS-23M, MP-133
        SemiAutoGas = 7         // SVD, VSS, AS Val, Saiga
    }

    public enum AmmoVariantKind
    {
        FMJ = 0,       // Standard Full Metal Jacket (balanced)
        AP = 1,        // Armor-Piercing (+penetration, +velocity, +recoil, less flesh expansion)
        HP = 2,        // Hollow-Point / Soft-Point (+flesh trauma/bleed, -armor penetration)
        Subsonic = 3,  // Subsonic (-velocity <= 315 m/s, -loudness, -recoil, steeper drop)
        Tracer = 4     // Tracer (every round traced, slight heat/flash increase)
    }

    public struct CaliberBallisticSpec
    {
        public string CaliberKey;
        public string DisplayName;
        public float BulletMassKg;
        public float MuzzleVelocityMs;
        public float DragCoeff;
        public float BaseArmorPen;     // 0.15 (9mm) .. 2.40 (.50 BMG)
        public float BaseTissueTrauma; // 0.40 .. 3.20
        public float BaseRecoilFactor;
        public float BaseLoudness;
        public bool IsShotgun;
        public int Pellets;
    }

    public struct EffectiveAmmoBallistics
    {
        public string CaliberKey;
        public AmmoVariantKind Variant;
        public string VariantTagRu;
        public float BulletMassKg;
        public float MuzzleVelocityMs;
        public float MuzzleEnergyJoules;
        public float DragCoeff;
        public float ArmorPenetration;
        public float TissueTrauma;
        public float RecoilMultiplier;
        public float LoudnessMultiplier;
        public float DropAt200mMeters;
        public int TracerEvery;
    }

    /// <summary>
    /// Centralized Weapon & Ammunition Ballistics Database (Block 7).
    /// Provides physically coherent caliber specs, kinetic energy (0.5*m*v^2),
    /// mechanism-aware recoil impulse, ballistic drop estimation, and per-caliber
    /// ammunition variant modifiers (FMJ / AP / HP / Subsonic / Tracer).
    /// Zero UnityEngine dependencies.
    /// </summary>
    public static class WeaponBallisticsDatabase
    {
        public static string VariantNameRu(AmmoVariantKind v)
        {
            switch (v)
            {
                case AmmoVariantKind.FMJ: return "FMJ (Обычный)";
                case AmmoVariantKind.AP: return "AP (Бронебойный)";
                case AmmoVariantKind.HP: return "HP (Экспансивный)";
                case AmmoVariantKind.Subsonic: return "УС (Дозвуковой)";
                case AmmoVariantKind.Tracer: return "Т (Трассирующий)";
                default: return "FMJ";
            }
        }

        public static string MechanismNameRu(WeaponMechanismKind m)
        {
            switch (m)
            {
                case WeaponMechanismKind.GasPiston: return "Газоотвод (поршень)";
                case WeaponMechanismKind.DirectImpingement: return "Прямой газоотвод";
                case WeaponMechanismKind.RollerDelayed: return "Полусвободный затвор";
                case WeaponMechanismKind.Blowback: return "Свободный затвор";
                case WeaponMechanismKind.ShortRecoil: return "Короткий ход ствола";
                case WeaponMechanismKind.BoltAction: return "Продольно-скользящий";
                case WeaponMechanismKind.PumpAction: return "Помповый";
                case WeaponMechanismKind.SemiAutoGas: return "Самозарядный газоотвод";
                default: return "Автоматика";
            }
        }

        public static CaliberBallisticSpec ResolveCaliber(string caliberText, float fallbackMassKg = 0.004f, float fallbackVelMs = 820f)
        {
            if (float.IsNaN(fallbackMassKg) || float.IsInfinity(fallbackMassKg)) fallbackMassKg = 0f;
            if (float.IsNaN(fallbackVelMs) || float.IsInfinity(fallbackVelMs)) fallbackVelMs = 0f;
            fallbackMassKg = SimMath.Sanitize(fallbackMassKg); fallbackVelMs = SimMath.Sanitize(fallbackVelMs);
            string s = (caliberText ?? "").ToLowerInvariant().Replace("×", "x").Replace(" ", "");

            if (s.Contains("50bmg") || s.Contains("12.7"))
                return Spec("12.7x99", ".50 BMG (12.7×99)", 0.0430f, 890f, 0.00024f, 2.45f, 3.20f, 2.60f, 1.45f, false, 1);
            if (s.Contains("338") || s.Contains("8.6"))
                return Spec("8.6x70", ".338 Lapua Magnum", 0.0162f, 915f, 0.00027f, 1.95f, 2.35f, 1.85f, 1.30f, false, 1);
            if (s.Contains("7.62x54"))
                return Spec("7.62x54R", "7.62×54R", 0.0096f, 830f, 0.00038f, 1.48f, 1.68f, 1.42f, 1.18f, false, 1);
            if (s.Contains("7.62x51") || s.Contains("308"))
                return Spec("7.62x51", "7.62×51 NATO", 0.0095f, 840f, 0.00036f, 1.45f, 1.62f, 1.38f, 1.16f, false, 1);
            if (s.Contains("7.62x39"))
                return Spec("7.62x39", "7.62×39 мм", 0.0079f, 715f, 0.00052f, 1.08f, 1.25f, 1.14f, 1.04f, false, 1);
            if (s.Contains("5.56"))
                return Spec("5.56x45", "5.56×45 NATO", 0.0040f, 910f, 0.00044f, 1.15f, 1.05f, 0.86f, 1.00f, false, 1);
            if (s.Contains("5.45"))
                return Spec("5.45x39", "5.45×39 мм", 0.0034f, 890f, 0.00045f, 1.12f, 1.02f, 0.78f, 0.98f, false, 1);
            if (s.Contains("9x39"))
                return Spec("9x39", "9×39 мм СП-6", 0.0162f, 295f, 0.00068f, 1.26f, 1.38f, 0.72f, 0.32f, false, 1);
            if (s.Contains("45acp") || s.Contains(".45"))
                return Spec("45acp", ".45 ACP", 0.0149f, 260f, 0.00110f, 0.34f, 0.88f, 0.76f, 0.78f, false, 1);
            if (s.Contains("9x18") || s.Contains("пм"))
                return Spec("9x18", "9×18 ПМ", 0.0061f, 315f, 0.00125f, 0.28f, 0.62f, 0.52f, 0.72f, false, 1);
            if (s.Contains("9x19") || s.Contains("9mm") || s.Contains("9мм"))
                return Spec("9x19", "9×19 Parabellum", 0.0075f, 375f, 0.00105f, 0.36f, 0.72f, 0.58f, 0.78f, false, 1);
            if (s.Contains("23x75") || s.Contains("4кал") || s.Contains("4-"))
                return Spec("23x75", "23×75 мм (4 калибр)", 0.0450f, 380f, 0.00220f, 0.62f, 2.85f, 2.15f, 1.28f, true, 12);
            if (s.Contains("12") || s.Contains("buck") || s.Contains("дроб") || s.Contains("gauge"))
                return Spec("12ga", "12 калибр (12/70)", 0.0320f, 410f, 0.00240f, 0.42f, 1.95f, 1.65f, 1.15f, true, 8);

            return Spec("generic", string.IsNullOrEmpty(caliberText) ? "Универсальный" : caliberText,
                SimMath.Clamp(fallbackMassKg, 0.002f, 0.06f),
                SimMath.Clamp(fallbackVelMs, 200f, 1100f),
                0.00055f, 0.90f, 1.00f, 1.00f, 1.00f, false, 1);
        }

        private static CaliberBallisticSpec Spec(string key, string name, float mass, float vel, float drag,
            float pen, float trauma, float recoil, float loud, bool shotgun, int pellets)
        {
            return new CaliberBallisticSpec
            {
                CaliberKey = key,
                DisplayName = name,
                BulletMassKg = mass,
                MuzzleVelocityMs = vel,
                DragCoeff = drag,
                BaseArmorPen = pen,
                BaseTissueTrauma = trauma,
                BaseRecoilFactor = recoil,
                BaseLoudness = loud,
                IsShotgun = shotgun,
                Pellets = pellets
            };
        }

        public static float ComputeMuzzleEnergyJoules(float bulletMassKg, float velocityMs)
        {
            if (float.IsNaN(bulletMassKg) || float.IsInfinity(bulletMassKg)) bulletMassKg = 0f;
            if (float.IsNaN(velocityMs) || float.IsInfinity(velocityMs)) velocityMs = 0f;
            bulletMassKg = SimMath.Sanitize(bulletMassKg); velocityMs = SimMath.Sanitize(velocityMs);
            if (bulletMassKg <= 0f || velocityMs <= 0f) return 0f;
            return 0.5f * bulletMassKg * velocityMs * velocityMs;
        }

        /// <summary>
        /// Computes realistic recoil impulse factor from momentum conservation (m_bullet * v / m_weapon)
        /// modulated by the firearm's operating mechanism.
        /// </summary>
        public static float ComputeRecoilFactor(float bulletMassKg, float velocityMs, float weaponMassKg, WeaponMechanismKind mech)
        {
            bulletMassKg = SimMath.Sanitize(bulletMassKg); velocityMs = SimMath.Sanitize(velocityMs); weaponMassKg = SimMath.Sanitize(weaponMassKg);
            float wMass = SimMath.Clamp(weaponMassKg, 0.55f, 18.0f);
            float momentum = bulletMassKg * velocityMs; // kg*m/s
            float raw = momentum / wMass;

            float mechMult;
            switch (mech)
            {
                case WeaponMechanismKind.DirectImpingement: mechMult = 0.88f; break;
                case WeaponMechanismKind.RollerDelayed: mechMult = 0.84f; break;
                case WeaponMechanismKind.GasPiston: mechMult = 1.00f; break;
                case WeaponMechanismKind.SemiAutoGas: mechMult = 0.96f; break;
                case WeaponMechanismKind.Blowback: mechMult = 1.12f; break;
                case WeaponMechanismKind.ShortRecoil: mechMult = 1.05f; break;
                case WeaponMechanismKind.BoltAction: mechMult = 1.18f; break;
                case WeaponMechanismKind.PumpAction: mechMult = 1.22f; break;
                default: mechMult = 1.00f; break;
            }
            return SimMath.Clamp(raw * mechMult * 1.15f, 0.25f, 3.80f);
        }

        /// <summary>
        /// Analytical gravity drop estimate (meters) at rangeM accounting for aerodynamic velocity loss.
        /// </summary>
        public static float ComputeDropMetersAtRange(float rangeM, float velocityMs, float dragCoeff)
        {
            rangeM = SimMath.Sanitize(rangeM); velocityMs = SimMath.Sanitize(velocityMs); dragCoeff = SimMath.Sanitize(dragCoeff);
            if (rangeM <= 0f || velocityMs <= 10f) return 0f;
            float avgVel = velocityMs * (float)Math.Exp(-SimMath.Clamp(dragCoeff, 0.0001f, 0.01f) * rangeM * 0.5f);
            float t = rangeM / Math.Max(40f, avgVel);
            return 0.5f * 9.81f * t * t;
        }

        public static EffectiveAmmoBallistics ApplyAmmoVariant(in CaliberBallisticSpec baseSpec, AmmoVariantKind variant)
        {
            float vel = baseSpec.MuzzleVelocityMs;
            float mass = baseSpec.BulletMassKg;
            float drag = baseSpec.DragCoeff;
            float pen = baseSpec.BaseArmorPen;
            float trauma = baseSpec.BaseTissueTrauma;
            float recoilMult = 1.0f;
            float loudMult = 1.0f;
            int tracerEvery = 4;

            switch (variant)
            {
                case AmmoVariantKind.AP:
                    vel *= 1.06f;
                    mass *= 0.94f;
                    drag *= 0.92f;
                    pen *= 1.38f;
                    trauma *= 0.86f;
                    recoilMult = 1.08f;
                    loudMult = 1.05f;
                    tracerEvery = 0;
                    break;

                case AmmoVariantKind.HP:
                    vel *= 0.96f;
                    mass *= 1.05f;
                    drag *= 1.12f;
                    pen *= 0.62f;
                    trauma *= 1.36f;
                    recoilMult = 0.98f;
                    loudMult = 0.98f;
                    tracerEvery = 0;
                    break;

                case AmmoVariantKind.Subsonic:
                    vel = Math.Min(vel, 310f);
                    mass *= 1.18f;
                    drag *= 1.08f;
                    pen *= 0.78f;
                    trauma *= 1.04f;
                    recoilMult = 0.76f;
                    loudMult = 0.58f;
                    tracerEvery = 0;
                    break;

                case AmmoVariantKind.Tracer:
                    vel *= 1.01f;
                    drag *= 1.04f;
                    pen *= 0.95f;
                    trauma *= 1.02f;
                    recoilMult = 1.02f;
                    loudMult = 1.02f;
                    tracerEvery = 1;
                    break;

                case AmmoVariantKind.FMJ:
                default:
                    tracerEvery = 4;
                    break;
            }

            return new EffectiveAmmoBallistics
            {
                CaliberKey = baseSpec.CaliberKey,
                Variant = variant,
                VariantTagRu = VariantNameRu(variant),
                BulletMassKg = mass,
                MuzzleVelocityMs = vel,
                MuzzleEnergyJoules = ComputeMuzzleEnergyJoules(mass, vel),
                DragCoeff = drag,
                ArmorPenetration = pen,
                TissueTrauma = trauma,
                RecoilMultiplier = recoilMult,
                LoudnessMultiplier = loudMult,
                DropAt200mMeters = ComputeDropMetersAtRange(200f, vel, drag),
                TracerEvery = tracerEvery
            };
        }
    }
}
