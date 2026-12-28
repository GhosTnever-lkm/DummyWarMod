using System;

namespace DummyWarMod.Simulation
{
    public enum ArmorOutcome
    {
        NoArmor = 0,
        StoppedByPlate = 1,
        PenetratedPlate = 2,
        DeflectedByHelmet = 3,
        PenetratedHelmet = 4
    }

    public struct ArmorEvalResult
    {
        public ArmorOutcome Outcome;
        public float ResidualEnergy;      // Energy passed to flesh penetration if penetrated
        public float BackfaceTrauma;      // Extra blunt trauma if stopped by plate/helmet
        public bool KnockdownForce;       // True if impact knocks soldier down / heavy stagger
        public bool HelmetConcussion;     // True if helmet stopped hit -> concussion animation
        public int PlateDamageAdded;      // How many plate durability points consumed
        public int HelmetDamageAdded;     // How many helmet durability points consumed (BP-005)
    }

    public struct TorsoLethalityResult
    {
        public float ExtraTrauma;         // Added directly to ArenaTarget.trauma
        public float ExtraBloodLossMl;    // Immediate hydrostatic/cavitation internal bleed
        public bool ForceCollapse;        // Drops target into Collapsing/Falling immediately
        public bool InstantLethal;        // Fatal massive torso trauma (e.g. 2nd SVD center-mass hit)
    }

    /// <summary>
    /// Pure simulation model fixing bullet-sponge torso hits (e.g. SVD 7.62x54R requiring 4-5 body shots).
    /// Calibrated to DummyWar's normalized energy scale:
    /// - 12ga 00 buckshot pellet (~400m/s, 3.5g): energy ~ 0.40 - 0.72 per pellet (9 pellets)
    /// - 9mm pistol (~360m/s, 7.5-8.0g): energy ~ 0.86 - 1.04
    /// - 5.45x39 / 5.56x45 (~880m/s, 3.4-4.0g): energy ~ 1.54 - 2.20
    /// - 7.62x54R / 7.62x51 (SVD / PKM / M60 / UAR-10, 830m/s, 9.6-11.3g * 1.35 heavy mult): energy ~ 3.5 - 4.77
    /// - .338 Lapua (AWM) / .50 BMG (Barrett M82): energy ~ 5.69 - 11.14 (anti-materiel / magnum sniper tier)
    /// </summary>
    public static class LethalityModel
    {
        /// <summary>
        /// Identifies heavy blunt pistol/SMG bullets (.45 ACP 14.9g @ ~275 m/s, .50 AE 19.4g @ ~470 m/s)
        /// that receive vanilla's m >= 0.009 -> x1.35 mass multiplier (BP-003), while strictly excluding
        /// hardened steel-core 9x39mm AP rifle rounds (AS Val 16.2g / VSS 16.8g @ ~295 m/s) and supersonic rifles.
        /// </summary>
        public static bool IsHeavyBluntPistolProjectile(float bulletMassKg, float impactSpeedMps)
        {
            if (float.IsNaN(bulletMassKg) || float.IsInfinity(bulletMassKg)
                || float.IsNaN(impactSpeedMps) || float.IsInfinity(impactSpeedMps))
                return false;
            if (bulletMassKg < 0.0135f || bulletMassKg > 0.024f)
                return false;
            if (impactSpeedMps <= 0f || impactSpeedMps >= 505f)
                return false;
            // Exclude 9x39mm subsonic AP rifle cartridges (SP-6 / SP-5)
            if (bulletMassKg >= 0.0158f && bulletMassKg <= 0.0174f && impactSpeedMps <= 335f)
                return false;
            return true;
        }

        /// <summary>
        /// Evaluates realistic plate & helmet ballistic protection vs caliber energy.
        /// Replaces vanilla's absurd 3-SVD / 6-AK full plate absorption, prevents blunt .45/.50 AE pistols
        /// from piercing rifle armor like SVD/5.56 (BP-003), and tracks helmet shell degradation (BP-005).
        /// </summary>
        public static ArmorEvalResult EvaluateArmor(
            bool isChest,
            bool isHead,
            bool hasPlate,
            bool hasHelmet,
            int priorPlateHits,
            float impactEnergy,
            float incidenceDot, // 1.0 = perpendicular direct hit, 0.0 = parallel graze
            float rng01,
            bool isBluntHeavyPistol = false,
            int priorHelmetHits = 0)
        {
            if (float.IsNaN(impactEnergy) || float.IsInfinity(impactEnergy) || impactEnergy <= 0f)
            {
                return new ArmorEvalResult
                {
                    Outcome = ArmorOutcome.NoArmor,
                    ResidualEnergy = 0f
                };
            }

            int plateHits = priorPlateHits < 0 ? 0 : priorPlateHits;
            int helmHits = priorHelmetHits < 0 ? 0 : priorHelmetHits;
            float dot = (float.IsNaN(incidenceDot) || float.IsInfinity(incidenceDot)) ? 1f : SimMath.Clamp01(incidenceDot);
            float u = (float.IsNaN(rng01) || float.IsInfinity(rng01)) ? 0.5f : SimMath.Clamp01(rng01);

            // BP-003: Blunt subsonic/pistol rounds (.45 ACP E~1.35-1.48, .50 AE E~3.29) keep full blunt trauma
            // but cannot pierce rifle plates/helmets as if they were high-velocity pointed rifle bullets.
            float platePenEnergy = isBluntHeavyPistol
                ? (impactEnergy < 2.2f ? SimMath.Min(impactEnergy, 1.24f) : SimMath.Min(impactEnergy, 1.85f))
                : impactEnergy;

            if (isChest && hasPlate)
            {
                // Anti-materiel & magnum sniper rounds (.338 Lapua AWM: 5.69..6.74, .50 BMG Barrett M82: 9.47..11.14)
                // Guaranteed 1st-shot penetration through any infantry chest plate regardless of angle.
                if (platePenEnergy >= 5.2f)
                {
                    float retained = impactEnergy >= 8.0f ? 0.92f : 0.86f;
                    return new ArmorEvalResult
                    {
                        Outcome = ArmorOutcome.PenetratedPlate,
                        ResidualEnergy = impactEnergy * retained,
                        BackfaceTrauma = impactEnergy >= 8.0f ? 32f : 24f,
                        KnockdownForce = true,
                        PlateDamageAdded = 3
                    };
                }

                // Heavy rifle / sniper rounds (7.62x54R SVD / PKM / UAR-10: energy 3.10..5.19)
                if (platePenEnergy >= 3.1f)
                {
                    // Direct center-mass SVD/heavy hit: smooth AP probability from 45% at E=3.50 (SVD ~200m)
                    // up to 68% at E>=3.85 (close/mid), GUARANTEED penetration on Hit 2 (never absorbs 3 SVD rounds!).
                    float apChance = platePenEnergy >= 3.50f
                        ? SimMath.Lerp(0.45f, 0.68f, SimMath.Clamp01((platePenEnergy - 3.50f) / 0.35f))
                        : 0f;
                    bool penetrates = plateHits >= 1 || (apChance > 0f && dot >= 0.72f && u < apChance);
                    if (penetrates)
                    {
                        float retained = plateHits >= 1 ? 0.88f : 0.76f;
                        return new ArmorEvalResult
                        {
                            Outcome = ArmorOutcome.PenetratedPlate,
                            ResidualEnergy = impactEnergy * retained,
                            BackfaceTrauma = 18f,
                            KnockdownForce = true,
                            PlateDamageAdded = 2
                        };
                    }

                    // Even if plate catches 1st SVD round, massive kinetic backface deformation cracks plate & knocks wind out!
                    return new ArmorEvalResult
                    {
                        Outcome = ArmorOutcome.StoppedByPlate,
                        ResidualEnergy = 0f,
                        BackfaceTrauma = SimMath.Clamp(38f + (impactEnergy - 3.1f) * 10f, 38f, 68f),
                        KnockdownForce = true,
                        PlateDamageAdded = 2
                    };
                }

                // Intermediate rifle rounds (5.45x39 / 5.56x45: energy 1.32..3.09 even at 120-200m range)
                // Also handles magnum .50 AE blunt impact (plate stops 1-2 shots with heavy backface shock, shatters on 3rd).
                if (platePenEnergy >= 1.32f)
                {
                    if (plateHits >= 2)
                    {
                        return new ArmorEvalResult
                        {
                            Outcome = ArmorOutcome.PenetratedPlate,
                            ResidualEnergy = impactEnergy * (isBluntHeavyPistol ? 0.68f : 0.85f),
                            BackfaceTrauma = 10f,
                            KnockdownForce = isBluntHeavyPistol,
                            PlateDamageAdded = 1
                        };
                    }

                    return new ArmorEvalResult
                    {
                        Outcome = ArmorOutcome.StoppedByPlate,
                        ResidualEnergy = 0f,
                        BackfaceTrauma = SimMath.Clamp(14f + impactEnergy * 4.5f, 14f, 34f),
                        KnockdownForce = (plateHits >= 1 && u < 0.35f) || (isBluntHeavyPistol && impactEnergy >= 2.5f && u < 0.55f),
                        PlateDamageAdded = 1
                    };
                }

                // Sub-pistol lead buckshot pellets & light shrapnel (energy < 0.80, e.g. 12ga 00 buckshot E=0.40..0.72):
                // Cannot degrade an intact rifle plate (PlateDamageAdded = 0) so a single 9-pellet shotgun blast
                // never shatters a Level IV plate, while still transferring blunt backface shock.
                if (platePenEnergy < 0.80f)
                {
                    if (plateHits < 4)
                    {
                        return new ArmorEvalResult
                        {
                            Outcome = ArmorOutcome.StoppedByPlate,
                            ResidualEnergy = 0f,
                            BackfaceTrauma = 4f + impactEnergy * 4f,
                            KnockdownForce = plateHits >= 2 && impactEnergy >= 0.55f && u < 0.30f,
                            PlateDamageAdded = 0
                        };
                    }

                    return new ArmorEvalResult
                    {
                        Outcome = ArmorOutcome.PenetratedPlate,
                        ResidualEnergy = impactEnergy * 0.65f,
                        BackfaceTrauma = 4f,
                        PlateDamageAdded = 0
                    };
                }

                // Pistol / SMG (.45 ACP, 9x19) / heavy 4-gauge buckshot (platePenEnergy 0.80..1.31): plate stops up to 4 hits cleanly
                if (plateHits < 4)
                {
                    return new ArmorEvalResult
                    {
                        Outcome = ArmorOutcome.StoppedByPlate,
                        ResidualEnergy = 0f,
                        BackfaceTrauma = 5f + impactEnergy * 3f,
                        KnockdownForce = false,
                        PlateDamageAdded = 1
                    };
                }

                return new ArmorEvalResult
                {
                    Outcome = ArmorOutcome.PenetratedPlate,
                    ResidualEnergy = impactEnergy * 0.75f,
                    BackfaceTrauma = 6f,
                    PlateDamageAdded = 1
                };
            }

            if (isHead && hasHelmet)
            {
                float helmPenEnergy = isBluntHeavyPistol
                    ? (impactEnergy >= 2.2f ? (helmHits >= 2 ? 1.85f : 1.24f) : SimMath.Min(impactEnergy, 1.24f))
                    : impactEnergy;

                // Anti-materiel & magnum sniper rounds (.338 Lapua / .50 BMG) punch straight through any combat helmet
                if (helmPenEnergy >= 5.2f)
                {
                    return new ArmorEvalResult
                    {
                        Outcome = ArmorOutcome.PenetratedHelmet,
                        ResidualEnergy = impactEnergy * 0.94f,
                        KnockdownForce = true,
                        HelmetDamageAdded = 3
                    };
                }

                // Heavy rifle (SVD/PKM) penetrates combat helmet unless extreme grazing angle (< 0.38 dot)
                if (helmPenEnergy >= 2.8f)
                {
                    bool glance = helmHits < 2 && dot < 0.38f && u < 0.45f;
                    if (!glance)
                    {
                        return new ArmorEvalResult
                        {
                            Outcome = ArmorOutcome.PenetratedHelmet,
                            ResidualEnergy = impactEnergy * 0.90f,
                            KnockdownForce = true,
                            HelmetDamageAdded = 3
                        };
                    }
                    return new ArmorEvalResult
                    {
                        Outcome = ArmorOutcome.DeflectedByHelmet,
                        ResidualEnergy = 0f,
                        BackfaceTrauma = 32f,
                        KnockdownForce = true,
                        HelmetConcussion = true,
                        HelmetDamageAdded = 2
                    };
                }

                // Intermediate rifle (or 2nd .50 AE hit on a cracked helmet): penetrates direct hits, glances off steep angles
                if (helmPenEnergy >= 1.28f)
                {
                    bool glance = helmHits < 2 && dot < 0.55f && u < 0.65f;
                    if (glance)
                    {
                        return new ArmorEvalResult
                        {
                            Outcome = ArmorOutcome.DeflectedByHelmet,
                            ResidualEnergy = 0f,
                            BackfaceTrauma = 20f,
                            KnockdownForce = u < 0.45f,
                            HelmetConcussion = true,
                            HelmetDamageAdded = 2
                        };
                    }
                    return new ArmorEvalResult
                    {
                        Outcome = ArmorOutcome.PenetratedHelmet,
                        ResidualEnergy = impactEnergy * (isBluntHeavyPistol ? 0.74f : 0.82f),
                        KnockdownForce = true,
                        HelmetDamageAdded = 2
                    };
                }

                // BP-005: Compromised helmet shell (priorHelmetHits >= 3) can no longer stop full-power pistol rounds (>= 0.80f)!
                if (helmHits >= 3 && impactEnergy >= 0.80f)
                {
                    return new ArmorEvalResult
                    {
                        Outcome = ArmorOutcome.PenetratedHelmet,
                        ResidualEnergy = impactEnergy * 0.72f,
                        BackfaceTrauma = 8f,
                        KnockdownForce = true,
                        HelmetDamageAdded = 1
                    };
                }

                // Intact helmet stops 9x19 / .45 ACP / 1st .50 AE / shrapnel with concussion & shell wear
                bool heavyMagnumPistol = isBluntHeavyPistol && impactEnergy >= 2.2f;
                return new ArmorEvalResult
                {
                    Outcome = ArmorOutcome.DeflectedByHelmet,
                    ResidualEnergy = 0f,
                    BackfaceTrauma = heavyMagnumPistol ? 28f : SimMath.Clamp(12f + impactEnergy * 5f, 12f, 24f),
                    KnockdownForce = heavyMagnumPistol || (impactEnergy > 1.0f && u < 0.35f),
                    HelmetConcussion = true,
                    HelmetDamageAdded = heavyMagnumPistol ? 2 : (impactEnergy >= 0.80f ? 1 : 0)
                };
            }

            return new ArmorEvalResult
            {
                Outcome = ArmorOutcome.NoArmor,
                ResidualEnergy = impactEnergy
            };
        }

        /// <summary>
        /// Computes realistic penetrating stopping power for torso/pelvis hits so:
        /// - SVD / 7.62x54R (energy >= 2.9) drops/kills in 1-2 penetrating torso shots (NEVER 4-5!).
        /// - 5.45 / 5.56 rifles (energy ~ 1.8-2.2) drop/kill in 2-3 penetrating torso shots.
        /// - 9mm pistols (energy ~ 0.9-1.1) take 3-5 penetrating torso shots unless hitting heart/aorta.
        /// </summary>
        public static TorsoLethalityResult EvaluatePenetratingTorsoHit(
            bool isChest,
            bool isPelvis,
            float energy,
            float currentTrauma,
            bool hitVitalOrgan,
            bool isCivilian)
        {
            if ((!isChest && !isPelvis) || float.IsNaN(energy) || float.IsInfinity(energy) || energy <= 0f)
            {
                return default;
            }

            float safeTrauma = (float.IsNaN(currentTrauma) || float.IsInfinity(currentTrauma) || currentTrauma < 0f) ? 0f : currentTrauma;

            // Civilians have slightly lower physical shock endurance than adrenaline-trained armored soldiers
            float civMult = isCivilian ? 1.25f : 1.0f;

            // Anti-materiel & magnum sniper rounds (.338 Lapua AWM, .50 BMG Barrett M82)
            // Catastrophic hydrostatic shock: chest hit is always 1-shot lethal (threshold 4.80 covers .338 post-plate ~4.89..5.19 while staying above 7.62x54R max ~4.77);
            // .50 BMG (>= 7.5) or vital pelvis hit is also 1-shot lethal.
            if (energy >= 4.80f)
            {
                float scale = SimMath.Clamp(energy / 6.0f, 0.95f, 1.85f);
                float extraTrauma = (isChest ? 155f : 115f) * scale * civMult;
                float extraBleed = (isChest ? 680f : 500f) * SimMath.Clamp(scale, 1.0f, 1.45f) * civMult;
                if (hitVitalOrgan)
                {
                    extraTrauma += 65f;
                    extraBleed += 350f;
                }
                float projected = safeTrauma + extraTrauma + 32f;
                return new TorsoLethalityResult
                {
                    ExtraTrauma = extraTrauma,
                    ExtraBloodLossMl = extraBleed,
                    ForceCollapse = true,
                    InstantLethal = isChest || energy >= 7.5f || hitVitalOrgan || projected >= 165f
                };
            }

            // High-energy full-power rifle (SVD 7.62x54R, PKM, M60, UAR-10)
            if (energy >= 2.75f)
            {
                float extraTrauma = (isChest ? 92f : 68f) * SimMath.Clamp(energy / 3.2f, 0.88f, 1.45f) * civMult;
                float extraBleed = (isChest ? 380f : 280f) * civMult;
                if (hitVitalOrgan)
                {
                    extraTrauma += 55f;
                    extraBleed += 320f;
                }
                float projected = safeTrauma + extraTrauma + 28f; // +28 approximate vanilla trauma
                return new TorsoLethalityResult
                {
                    ExtraTrauma = extraTrauma,
                    ExtraBloodLossMl = extraBleed,
                    ForceCollapse = true,
                    // Honest lethality: non-vital flesh misses incapacitate via shock/bleed rather than instant HP death.
                    InstantLethal = (isChest && hitVitalOrgan && energy >= 2.75f) || projected >= 185f
                };
            }

            // Standard intermediate rifle (AK-74, HK416, AK-200)
            if (energy >= 1.28f)
            {
                float extraTrauma = (isChest ? 38f : 30f) * SimMath.Clamp(energy / 1.95f, 0.80f, 1.30f) * civMult;
                float extraBleed = (isChest ? 145f : 115f) * civMult;
                if (hitVitalOrgan)
                {
                    extraTrauma += 26f;
                    extraBleed += 160f;
                }
                float projected = safeTrauma + extraTrauma + 16f;
                return new TorsoLethalityResult
                {
                    ExtraTrauma = extraTrauma,
                    ExtraBloodLossMl = extraBleed,
                    ForceCollapse = projected >= 92f || hitVitalOrgan,
                    InstantLethal = hitVitalOrgan && projected >= 172f
                };
            }

            // Pistol / SMG / shotgun pellet / fragment (energy < 1.28): scale smoothly with energy so spent
            // buckshot pellets at 100-200m (E=0.09..0.24) never deal full point-blank 9mm trauma.
            float lowScale = SimMath.Clamp(energy, 0.20f, 1.25f);
            float pTrauma = (isChest ? 14f : 10f) * lowScale * civMult;
            float pBleed = (isChest ? 55f : 40f) * lowScale * civMult;
            return new TorsoLethalityResult
            {
                ExtraTrauma = pTrauma,
                ExtraBloodLossMl = pBleed,
                ForceCollapse = safeTrauma + pTrauma >= 105f,
                InstantLethal = false
            };
        }

        /// <summary>
        /// Computes a normalized [0..1] flinch/stagger scale consistent with armor plate/helmet
        /// outcome, projectile caliber energy, and backface blunt trauma.
        /// </summary>
        public static float GetExpectedFlinchScaleForArmor(
            ArmorOutcome outcome,
            float impactEnergy,
            float backfaceTrauma)
        {
            float safeE = (float.IsNaN(impactEnergy) || float.IsInfinity(impactEnergy))
                ? 0f : SimMath.Max(0f, impactEnergy);
            float safeBt = (float.IsNaN(backfaceTrauma) || float.IsInfinity(backfaceTrauma))
                ? 0f : SimMath.Clamp(backfaceTrauma, 0f, 80f);

            float energyNorm = SimMath.Clamp01(safeE / 6.0f);
            float backfaceNorm = SimMath.Clamp01(safeBt / 45.0f);

            switch (outcome)
            {
                case ArmorOutcome.StoppedByPlate:
                    return SimMath.Clamp01(0.25f + 0.45f * backfaceNorm + 0.30f * energyNorm);
                case ArmorOutcome.DeflectedByHelmet:
                    return SimMath.Clamp01(0.35f + 0.40f * backfaceNorm + 0.25f * energyNorm);
                case ArmorOutcome.PenetratedPlate:
                case ArmorOutcome.PenetratedHelmet:
                    return SimMath.Clamp01(0.45f + 0.55f * energyNorm);
                default:
                    return SimMath.Clamp01(0.20f + 0.80f * energyNorm);
            }
        }
    }
}
