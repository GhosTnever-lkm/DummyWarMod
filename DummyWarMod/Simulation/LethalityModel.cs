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
    /// - 9mm pistol (~360m/s, 7.5g): energy ~ 1.00
    /// - 5.45x39 / 5.56x45 (~880m/s, 3.4-4.0g): energy ~ 1.85 - 2.15
    /// - 7.62x54R / 7.62x51 (SVD / PKM / M60 / UAR-10, 830m/s, 9.6-9.8g * 1.35 heavy mult): energy ~ 3.8 - 4.35
    /// - Shotgun slug/pellets: energy ~ 0.65 per pellet (many pellets)
    /// </summary>
    public static class LethalityModel
    {
        /// <summary>
        /// Evaluates realistic plate & helmet ballistic protection vs caliber energy.
        /// Replaces vanilla's absurd 3-SVD / 6-AK full plate absorption.
        /// </summary>
        public static ArmorEvalResult EvaluateArmor(
            bool isChest,
            bool isHead,
            bool hasPlate,
            bool hasHelmet,
            int priorPlateHits,
            float impactEnergy,
            float incidenceDot, // 1.0 = perpendicular direct hit, 0.0 = parallel graze
            float rng01)
        {
            if (isChest && hasPlate)
            {
                // Heavy rifle / sniper rounds (7.62x54R SVD / PKM / UAR-10: energy >= 3.1)
                if (impactEnergy >= 3.1f)
                {
                    // Direct center-mass SVD/heavy hit: 65% instant AP penetration on Hit 1 (close/mid),
                    // GUARANTEED penetration on Hit 2 (never absorbs 3 SVD rounds!).
                    bool penetrates = priorPlateHits >= 1 || (impactEnergy >= 3.85f && incidenceDot >= 0.72f && rng01 < 0.68f);
                    if (penetrates)
                    {
                        float retained = priorPlateHits >= 1 ? 0.88f : 0.76f;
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
                        BackfaceTrauma = 38f + (impactEnergy - 3.1f) * 10f,
                        KnockdownForce = true,
                        PlateDamageAdded = 2
                    };
                }

                // Intermediate rifle rounds (5.45x39 / 5.56x45: energy 1.32..3.09 even at 120-200m range)
                if (impactEnergy >= 1.32f)
                {
                    // Plate reliably stops 1-2 rifle hits (2 durability points), 3rd hit shatters plate and penetrates!
                    if (priorPlateHits >= 2)
                    {
                        return new ArmorEvalResult
                        {
                            Outcome = ArmorOutcome.PenetratedPlate,
                            ResidualEnergy = impactEnergy * 0.85f,
                            BackfaceTrauma = 10f,
                            KnockdownForce = false,
                            PlateDamageAdded = 1
                        };
                    }

                    return new ArmorEvalResult
                    {
                        Outcome = ArmorOutcome.StoppedByPlate,
                        ResidualEnergy = 0f,
                        BackfaceTrauma = 14f + impactEnergy * 4.5f,
                        KnockdownForce = priorPlateHits >= 1 && rng01 < 0.35f,
                        PlateDamageAdded = 1
                    };
                }

                // Pistol / SMG / low-energy fragment (energy < 1.32): plate stops up to 4 hits cleanly
                if (priorPlateHits < 4)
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
                // Heavy rifle (SVD/PKM) penetrates combat helmet unless extreme grazing angle (< 0.38 dot)
                if (impactEnergy >= 2.8f)
                {
                    bool glance = incidenceDot < 0.38f && rng01 < 0.45f;
                    if (!glance)
                    {
                        return new ArmorEvalResult
                        {
                            Outcome = ArmorOutcome.PenetratedHelmet,
                            ResidualEnergy = impactEnergy * 0.90f,
                            KnockdownForce = true
                        };
                    }
                    return new ArmorEvalResult
                    {
                        Outcome = ArmorOutcome.DeflectedByHelmet,
                        ResidualEnergy = 0f,
                        BackfaceTrauma = 32f,
                        KnockdownForce = true,
                        HelmetConcussion = true
                    };
                }

                // Intermediate rifle: penetrates direct hits, glances off steep angles with concussion
                if (impactEnergy >= 1.28f)
                {
                    bool glance = incidenceDot < 0.55f && rng01 < 0.65f;
                    if (glance)
                    {
                        return new ArmorEvalResult
                        {
                            Outcome = ArmorOutcome.DeflectedByHelmet,
                            ResidualEnergy = 0f,
                            BackfaceTrauma = 20f,
                            KnockdownForce = rng01 < 0.45f,
                            HelmetConcussion = true
                        };
                    }
                    return new ArmorEvalResult
                    {
                        Outcome = ArmorOutcome.PenetratedHelmet,
                        ResidualEnergy = impactEnergy * 0.82f,
                        KnockdownForce = true
                    };
                }

                // Pistol / shrapnel stopped by modern helmet with ringing concussion
                return new ArmorEvalResult
                {
                    Outcome = ArmorOutcome.DeflectedByHelmet,
                    ResidualEnergy = 0f,
                    BackfaceTrauma = 12f + impactEnergy * 5f,
                    KnockdownForce = impactEnergy > 1.0f && rng01 < 0.35f,
                    HelmetConcussion = true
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
            if (!isChest && !isPelvis)
            {
                return default;
            }

            // Civilians have slightly lower physical shock endurance than adrenaline-trained armored soldiers
            float civMult = isCivilian ? 1.25f : 1.0f;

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
                float projected = currentTrauma + extraTrauma + 28f; // +28 approximate vanilla trauma
                return new TorsoLethalityResult
                {
                    ExtraTrauma = extraTrauma,
                    ExtraBloodLossMl = extraBleed,
                    ForceCollapse = true,
                    InstantLethal = projected >= 165f || (isChest && hitVitalOrgan && energy >= 2.75f)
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
                float projected = currentTrauma + extraTrauma + 16f;
                return new TorsoLethalityResult
                {
                    ExtraTrauma = extraTrauma,
                    ExtraBloodLossMl = extraBleed,
                    ForceCollapse = projected >= 92f || hitVitalOrgan,
                    InstantLethal = projected >= 172f
                };
            }

            // Pistol / SMG / fragment
            float pTrauma = (isChest ? 14f : 10f) * civMult;
            float pBleed = (isChest ? 55f : 40f) * civMult;
            return new TorsoLethalityResult
            {
                ExtraTrauma = pTrauma,
                ExtraBloodLossMl = pBleed,
                ForceCollapse = currentTrauma + pTrauma >= 105f,
                InstantLethal = currentTrauma + pTrauma >= 175f
            };
        }
    }
}
