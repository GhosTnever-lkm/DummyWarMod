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
    /// - 12ga 00 buckshot pellet (~400m/s, 3.5g): energy ~ 0.40 - 0.72 per pellet (9 pellets)
    /// - 9mm pistol (~360m/s, 7.5-8.0g): energy ~ 0.86 - 1.04
    /// - 5.45x39 / 5.56x45 (~880m/s, 3.4-4.0g): energy ~ 1.54 - 2.20
    /// - 7.62x54R / 7.62x51 (SVD / PKM / M60 / UAR-10, 830m/s, 9.6-11.3g * 1.35 heavy mult): energy ~ 3.5 - 4.77
    /// - .338 Lapua (AWM) / .50 BMG (Barrett M82): energy ~ 5.69 - 11.14 (anti-materiel / magnum sniper tier)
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
            if (float.IsNaN(impactEnergy) || float.IsInfinity(impactEnergy) || impactEnergy <= 0f)
            {
                return new ArmorEvalResult
                {
                    Outcome = ArmorOutcome.NoArmor,
                    ResidualEnergy = 0f
                };
            }

            int plateHits = priorPlateHits < 0 ? 0 : priorPlateHits;
            float dot = float.IsNaN(incidenceDot) ? 1f : SimMath.Clamp01(incidenceDot);
            float u = float.IsNaN(rng01) ? 0.5f : SimMath.Clamp01(rng01);

            if (isChest && hasPlate)
            {
                // Anti-materiel & magnum sniper rounds (.338 Lapua AWM: 5.69..6.74, .50 BMG Barrett M82: 9.47..11.14)
                // Guaranteed 1st-shot penetration through any infantry chest plate regardless of angle.
                if (impactEnergy >= 5.2f)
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
                if (impactEnergy >= 3.1f)
                {
                    // Direct center-mass SVD/heavy hit: smooth AP probability from 45% at E=3.50 (SVD ~200m)
                    // up to 68% at E>=3.85 (close/mid), GUARANTEED penetration on Hit 2 (never absorbs 3 SVD rounds!).
                    float apChance = impactEnergy >= 3.50f
                        ? SimMath.Lerp(0.45f, 0.68f, SimMath.Clamp01((impactEnergy - 3.50f) / 0.35f))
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
                if (impactEnergy >= 1.32f)
                {
                    // Plate reliably stops 1-2 rifle hits (2 durability points), 3rd hit shatters plate and penetrates!
                    if (plateHits >= 2)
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
                        KnockdownForce = plateHits >= 1 && u < 0.35f,
                        PlateDamageAdded = 1
                    };
                }

                // Sub-pistol lead buckshot pellets & light shrapnel (energy < 0.80, e.g. 12ga 00 buckshot E=0.40..0.72):
                // Cannot degrade an intact rifle plate (PlateDamageAdded = 0) so a single 9-pellet shotgun blast
                // never shatters a Level IV plate, while still transferring blunt backface shock.
                if (impactEnergy < 0.80f)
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

                // Pistol / SMG / heavy 4-gauge buckshot (energy 0.80..1.31): plate stops up to 4 hits cleanly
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
                // Anti-materiel & magnum sniper rounds (.338 Lapua / .50 BMG) punch straight through any combat helmet
                if (impactEnergy >= 5.2f)
                {
                    return new ArmorEvalResult
                    {
                        Outcome = ArmorOutcome.PenetratedHelmet,
                        ResidualEnergy = impactEnergy * 0.94f,
                        KnockdownForce = true
                    };
                }

                // Heavy rifle (SVD/PKM) penetrates combat helmet unless extreme grazing angle (< 0.38 dot)
                if (impactEnergy >= 2.8f)
                {
                    bool glance = dot < 0.38f && u < 0.45f;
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
                    bool glance = dot < 0.55f && u < 0.65f;
                    if (glance)
                    {
                        return new ArmorEvalResult
                        {
                            Outcome = ArmorOutcome.DeflectedByHelmet,
                            ResidualEnergy = 0f,
                            BackfaceTrauma = 20f,
                            KnockdownForce = u < 0.45f,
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
                    KnockdownForce = impactEnergy > 1.0f && u < 0.35f,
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
            if ((!isChest && !isPelvis) || float.IsNaN(energy) || float.IsInfinity(energy) || energy <= 0f)
            {
                return default;
            }

            float safeTrauma = float.IsNaN(currentTrauma) || currentTrauma < 0f ? 0f : currentTrauma;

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
                float projected = safeTrauma + extraTrauma + 16f;
                return new TorsoLethalityResult
                {
                    ExtraTrauma = extraTrauma,
                    ExtraBloodLossMl = extraBleed,
                    ForceCollapse = projected >= 92f || hitVitalOrgan,
                    InstantLethal = projected >= 172f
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
                InstantLethal = safeTrauma + pTrauma >= 175f
            };
        }
    }
}
