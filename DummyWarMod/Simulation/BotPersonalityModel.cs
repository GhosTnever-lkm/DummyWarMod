using System;

namespace DummyWarMod.Simulation
{
    public enum BotArchetype
    {
        Disciplined = 0, // Balanced tactical soldier
        Cautious = 1,    // Values cover, holds corners, withdraws when outnumbered
        Aggressive = 2,  // Pushes suppressed enemies, throws grenades, closes distance
        Stoic = 3,       // Veteran: resists suppression/panic, cool under fire
        Rookie = 4,      // Easily suppressed, more likely to retreat or surrender unless angered
        Vengeful = 5,    // Activated when witnessing POW execution: fights to the death!
        Coward = 6,      // Panics fast, flees open terrain, surrenders early
        Fanatic = 7,     // Almost immune to fear, charges/throws grenades, prefers death over capture
        Deceiver = 8,    // Cunning & deceptive: high chance to FAKE surrender and ambush captor!
        MedicHeart = 9   // Empathetic protector: drags wounded buddies, rallies shaken squadmates
    }

    public enum BotEmotion
    {
        Calm = 0,
        Focused = 1,
        Adrenaline = 2,
        Fear = 3,
        Panic = 4,
        Shock = 5,
        Rage = 6,
        Agony = 7,
        DeceptiveCalm = 8,
        Despair = 9
    }

    public enum HitReactionKind
    {
        None = 0,
        SprintToCover = 1,         // Immediately break contact & run/hunch to cover BEFORE bandaging
        DiveProneAndCrawl = 2,     // Drop flat / roll / crawl out of line of fire
        AdrenalineReturnFire = 3,  // Grit teeth, scream, fire suppressive burst back while moving to cover
        PanicFlee = 4,             // Cowardly / rookie frantic flee away from fire
        ShockFlinchClutch = 5,     // Brief pain-shock stagger clutching wound, then scramble to cover
        CollapseClutchWound = 6,   // Severe arterial/gut/neck/femoral hit: drop down clutching wound
        DesperateSurrender = 7     // Isolated, wounded, broken coward drops gun & yields
    }

    public enum TacticalIntent
    {
        HoldAndEngage = 0,
        AggressivePush = 1,
        FlankAndEnvelope = 2,
        TacticalWithdraw = 3,
        AmbushCorner = 4,
        SuppressForSquad = 5,
        FightToTheDeath = 6,
        ConsiderSurrender = 7
    }

    public struct BotTraits
    {
        public BotArchetype Archetype;
        public float Courage;          // 0.15 .. 1.0 (resistance to panic & fear)
        public float Aggression;       // 0.15 .. 1.0
        public float Caution;          // 0.15 .. 1.0
        public float SelfPreservation; // 0.15 .. 1.0
        public float Discipline;       // 0.20 .. 1.0 (follows tactics vs impulsive)
        public float Deception;        // 0.00 .. 1.0 (tendency to fake surrender & ambush!)
        public float PainTolerance;    // 0.20 .. 1.0 (fights through minor pain vs shock freeze)
        public float Empathy;          // 0.15 .. 1.0 (priority to help wounded comrades)
        public float Initiative;       // 0.20 .. 1.0
        public float BaseTrust;        // 0.20 .. 1.0 (baseline willingness to believe surrender is safe)
    }

    public struct HitReactionInput
    {
        public float InjurySeverity;       // 0..1
        public float HitEnergy;            // normalized bullet energy
        public bool IsArterialOrNeck;      // neck / femoral artery -> forces collapse clutch
        public bool IsLegHit;
        public bool IsArmHit;
        public bool IsGutOrChestHit;
        public bool InCover;
        public bool UnderFire;
        public bool EnemyVisible;
        public float NearestEnemyDist;
        public int NearbyAllies;
        public float Morale;
        public float Suppression;
        public bool WitnessedPowExecution;
        public float Rng01;
    }

    public struct HitReactionResult
    {
        public HitReactionKind Kind;
        public BotEmotion Emotion;
        public float DurationSec;
        public bool ForbidImmediateBandage;
        public bool DropWeapon;
        public bool ShoutReaction;
        public string ReactionRu;
    }

    public sealed class WitnessMemory
    {
        /// <summary>True forever once this soldier saw or heard about a surrendered/captive ally being executed.</summary>
        public bool WitnessedPowExecution { get; private set; }
        public int WitnessedExecutionCount { get; private set; }
        public float LastExecutionWitnessedAt { get; private set; } = -999f;
        public float VengeanceRage { get; private set; } // 0..1
        public int WitnessedEnemyMercyCount { get; private set; }
        public int WitnessedAllyDeathsCount { get; private set; }
        public int WitnessedCivilianHarmCount { get; private set; }

        /// <summary>Legacy flag kept false: witnessing a POW death reduces personal surrender chance by archetype instead of a 100% hard lock.</summary>
        public bool NeverSurrender => false;

        public void RecordPowExecutionWitnessed(bool directSight, float currentTime)
        {
            currentTime = SimMath.Sanitize(currentTime);
            WitnessedPowExecution = true;
            WitnessedExecutionCount++;
            LastExecutionWitnessedAt = currentTime;
            VengeanceRage = SimMath.Clamp01(Math.Max(VengeanceRage, directSight ? 1.0f : 0.78f));
        }

        public void RecordEnemyMercy()
        {
            WitnessedEnemyMercyCount++;
        }

        public void RecordCivilianHarm()
        {
            WitnessedCivilianHarmCount++;
        }

        public void RecordAllyDeath()
        {
            WitnessedAllyDeathsCount++;
            if (WitnessedPowExecution)
            {
                VengeanceRage = SimMath.Clamp01(VengeanceRage + 0.15f);
            }
        }

        public void Step(float dt)
        {
            dt = SimMath.SafeDt(dt);
            if (dt <= 0f) return;
            float floor = WitnessedPowExecution ? 0.45f : 0f;
            if (VengeanceRage > floor)
            {
                VengeanceRage = Math.Max(floor, VengeanceRage - dt * 0.012f);
            }
        }

        public float ComputeSurrenderDistrust()
        {
            float powPenalty = WitnessedPowExecution
                ? Math.Min(0.68f, 0.36f + Math.Max(0, WitnessedExecutionCount - 1) * 0.14f)
                : 0f;
            float civPenalty = Math.Min(0.40f, WitnessedCivilianHarmCount * 0.16f);
            return Math.Min(0.78f, powPenalty + civPenalty);
        }

        public float ComputeMercyTrustBonus()
        {
            float baseBonus = Math.Min(0.32f, WitnessedEnemyMercyCount * 0.16f);
            float civPenalty = WitnessedCivilianHarmCount * 0.12f;
            float powDamp = WitnessedPowExecution ? 0.35f : 1.0f;
            return Math.Max(0f, (baseBonus - civPenalty) * powDamp);
        }

        public void Reset()
        {
            WitnessedPowExecution = false;
            WitnessedExecutionCount = 0;
            LastExecutionWitnessedAt = -999f;
            VengeanceRage = 0f;
            WitnessedEnemyMercyCount = 0;
            WitnessedAllyDeathsCount = 0;
            WitnessedCivilianHarmCount = 0;
        }
    }

    public struct SituationInput
    {
        public float Morale;                // 0..100
        public float Suppression;           // 0..1
        public float InjurySeverity;        // 0..1
        public int NearbyAllies;
        public int NearbyEnemies;
        public float NearestEnemyDist;
        public bool HasCover;
        public bool HasGrenades;
        public bool OutOfAmmo;
        public bool Unarmed;
        public bool EnemySuppressedOrReloading;
        public bool InCloseQuarters;        // Indoors / CQB room (< 18m sightlines)
    }

    public struct SituationalDecision
    {
        public TacticalIntent Intent;
        public BotArchetype EffectiveArchetype;
        public BotEmotion Emotion;
        public bool RefuseSurrender;
        public bool WantThrowGrenade;
        public float SpeedMult;
        public float AggressionBoost;
        public string Reason;
    }

    /// <summary>
    /// Pure simulation model for rich, individualized soldier character/personality (10 archetypes + 10 continuous traits),
    /// dynamic emotional states, context-aware hit reactions (preventing stupid open-field bandaging under fire!),
    /// episodic combat memory (including POW execution witnessing), and tactical decision making.
    /// </summary>
    public static class BotPersonalityModel
    {
        private static uint Hash(int seed, uint salt)
        {
            uint h = (uint)(seed * 1664525 + 1013904223) ^ salt;
            h ^= h >> 13;
            h *= 0x5bd1e995u;
            h ^= h >> 15;
            return h;
        }

        private static float Jitter(int seed, uint salt, float amp = 0.10f)
        {
            return ((Hash(seed, salt) & 0xFFu) / 255f * 2f - 1f) * amp;
        }

        public static BotTraits GenerateTraits(int stableSeed, bool isCommander, bool isMedic)
        {
            uint h = Hash(stableSeed, 0x9E3779B9u);
            int bucket = (int)(h % 100u);

            BotArchetype arch;
            if (isCommander)
                arch = bucket < 50 ? BotArchetype.Disciplined : (bucket < 82 ? BotArchetype.Stoic : BotArchetype.Aggressive);
            else if (isMedic)
                arch = bucket < 55 ? BotArchetype.MedicHeart : (bucket < 85 ? BotArchetype.Cautious : BotArchetype.Disciplined);
            else if (bucket < 16)
                arch = BotArchetype.Disciplined;
            else if (bucket < 30)
                arch = BotArchetype.Cautious;
            else if (bucket < 44)
                arch = BotArchetype.Aggressive;
            else if (bucket < 56)
                arch = BotArchetype.Stoic;
            else if (bucket < 68)
                arch = BotArchetype.Rookie;
            else if (bucket < 77)
                arch = BotArchetype.Coward;
            else if (bucket < 85)
                arch = BotArchetype.Fanatic;
            else if (bucket < 94)
                arch = BotArchetype.Deceiver;
            else
                arch = BotArchetype.MedicHeart;

            float j1 = Jitter(stableSeed, 11u, 0.09f);
            float j2 = Jitter(stableSeed, 23u, 0.09f);
            float j3 = Jitter(stableSeed, 37u, 0.09f);
            float j4 = Jitter(stableSeed, 53u, 0.09f);
            float j5 = Jitter(stableSeed, 71u, 0.09f);

            switch (arch)
            {
                case BotArchetype.Aggressive:
                    return new BotTraits
                    {
                        Archetype = arch,
                        Courage = SimMath.Clamp(0.80f + j1, 0.62f, 0.98f),
                        Aggression = SimMath.Clamp(0.86f + j2, 0.70f, 1.0f),
                        Caution = SimMath.Clamp(0.30f + j3, 0.16f, 0.50f),
                        SelfPreservation = SimMath.Clamp(0.36f + j4, 0.20f, 0.55f),
                        Discipline = SimMath.Clamp(0.58f + j5, 0.35f, 0.80f),
                        Deception = SimMath.Clamp(0.22f + j1, 0.05f, 0.42f),
                        PainTolerance = SimMath.Clamp(0.76f + j2, 0.55f, 0.96f),
                        Empathy = SimMath.Clamp(0.40f + j3, 0.20f, 0.65f),
                        Initiative = SimMath.Clamp(0.85f + j4, 0.65f, 1.0f),
                        BaseTrust = 0.50f
                    };

                case BotArchetype.Cautious:
                    return new BotTraits
                    {
                        Archetype = arch,
                        Courage = SimMath.Clamp(0.55f + j1, 0.38f, 0.72f),
                        Aggression = SimMath.Clamp(0.36f + j2, 0.20f, 0.54f),
                        Caution = SimMath.Clamp(0.85f + j3, 0.68f, 1.0f),
                        SelfPreservation = SimMath.Clamp(0.82f + j4, 0.65f, 0.98f),
                        Discipline = SimMath.Clamp(0.76f + j5, 0.58f, 0.95f),
                        Deception = SimMath.Clamp(0.15f + j1, 0.02f, 0.32f),
                        PainTolerance = SimMath.Clamp(0.52f + j2, 0.35f, 0.70f),
                        Empathy = SimMath.Clamp(0.62f + j3, 0.40f, 0.85f),
                        Initiative = SimMath.Clamp(0.54f + j4, 0.35f, 0.76f),
                        BaseTrust = 0.74f
                    };

                case BotArchetype.Stoic:
                    return new BotTraits
                    {
                        Archetype = arch,
                        Courage = SimMath.Clamp(0.90f + j1, 0.76f, 1.0f),
                        Aggression = SimMath.Clamp(0.66f + j2, 0.50f, 0.84f),
                        Caution = SimMath.Clamp(0.68f + j3, 0.50f, 0.86f),
                        SelfPreservation = SimMath.Clamp(0.48f + j4, 0.32f, 0.68f),
                        Discipline = SimMath.Clamp(0.90f + j5, 0.75f, 1.0f),
                        Deception = SimMath.Clamp(0.18f + j1, 0.04f, 0.36f),
                        PainTolerance = SimMath.Clamp(0.88f + j2, 0.72f, 1.0f),
                        Empathy = SimMath.Clamp(0.60f + j3, 0.42f, 0.82f),
                        Initiative = SimMath.Clamp(0.82f + j4, 0.66f, 0.98f),
                        BaseTrust = 0.42f
                    };

                case BotArchetype.Rookie:
                    return new BotTraits
                    {
                        Archetype = arch,
                        Courage = SimMath.Clamp(0.36f + j1, 0.20f, 0.54f),
                        Aggression = SimMath.Clamp(0.34f + j2, 0.18f, 0.52f),
                        Caution = SimMath.Clamp(0.64f + j3, 0.46f, 0.84f),
                        SelfPreservation = SimMath.Clamp(0.86f + j4, 0.70f, 1.0f),
                        Discipline = SimMath.Clamp(0.42f + j5, 0.22f, 0.62f),
                        Deception = SimMath.Clamp(0.08f + j1, 0.0f, 0.22f),
                        PainTolerance = SimMath.Clamp(0.35f + j2, 0.20f, 0.52f),
                        Empathy = SimMath.Clamp(0.55f + j3, 0.35f, 0.78f),
                        Initiative = SimMath.Clamp(0.32f + j4, 0.20f, 0.50f),
                        BaseTrust = 0.86f
                    };

                case BotArchetype.Coward:
                    return new BotTraits
                    {
                        Archetype = arch,
                        Courage = SimMath.Clamp(0.20f + j1, 0.12f, 0.34f),
                        Aggression = SimMath.Clamp(0.22f + j2, 0.14f, 0.38f),
                        Caution = SimMath.Clamp(0.90f + j3, 0.76f, 1.0f),
                        SelfPreservation = SimMath.Clamp(0.95f + j4, 0.84f, 1.0f),
                        Discipline = SimMath.Clamp(0.30f + j5, 0.18f, 0.48f),
                        Deception = SimMath.Clamp(0.12f + j1, 0.0f, 0.28f),
                        PainTolerance = SimMath.Clamp(0.24f + j2, 0.15f, 0.40f),
                        Empathy = SimMath.Clamp(0.30f + j3, 0.15f, 0.52f),
                        Initiative = SimMath.Clamp(0.24f + j4, 0.15f, 0.42f),
                        BaseTrust = 0.92f
                    };

                case BotArchetype.Fanatic:
                    return new BotTraits
                    {
                        Archetype = arch,
                        Courage = SimMath.Clamp(0.96f + j1, 0.85f, 1.0f),
                        Aggression = SimMath.Clamp(0.92f + j2, 0.78f, 1.0f),
                        Caution = SimMath.Clamp(0.20f + j3, 0.12f, 0.36f),
                        SelfPreservation = SimMath.Clamp(0.18f + j4, 0.12f, 0.32f),
                        Discipline = SimMath.Clamp(0.65f + j5, 0.45f, 0.85f),
                        Deception = SimMath.Clamp(0.52f + j1, 0.34f, 0.74f), // Can fake surrender to pull a grenade/pistol!
                        PainTolerance = SimMath.Clamp(0.92f + j2, 0.78f, 1.0f),
                        Empathy = SimMath.Clamp(0.35f + j3, 0.15f, 0.55f),
                        Initiative = SimMath.Clamp(0.88f + j4, 0.72f, 1.0f),
                        BaseTrust = 0.20f
                    };

                case BotArchetype.Deceiver:
                    return new BotTraits
                    {
                        Archetype = arch,
                        Courage = SimMath.Clamp(0.68f + j1, 0.50f, 0.86f),
                        Aggression = SimMath.Clamp(0.62f + j2, 0.44f, 0.82f),
                        Caution = SimMath.Clamp(0.72f + j3, 0.54f, 0.90f),
                        SelfPreservation = SimMath.Clamp(0.70f + j4, 0.52f, 0.88f),
                        Discipline = SimMath.Clamp(0.70f + j5, 0.52f, 0.88f),
                        Deception = SimMath.Clamp(0.88f + j1, 0.75f, 1.0f), // Master of fake surrender & ambush!
                        PainTolerance = SimMath.Clamp(0.66f + j2, 0.48f, 0.84f),
                        Empathy = SimMath.Clamp(0.25f + j3, 0.10f, 0.45f),
                        Initiative = SimMath.Clamp(0.80f + j4, 0.62f, 0.96f),
                        BaseTrust = 0.35f
                    };

                case BotArchetype.MedicHeart:
                    return new BotTraits
                    {
                        Archetype = arch,
                        Courage = SimMath.Clamp(0.70f + j1, 0.52f, 0.88f),
                        Aggression = SimMath.Clamp(0.42f + j2, 0.25f, 0.60f),
                        Caution = SimMath.Clamp(0.70f + j3, 0.52f, 0.88f),
                        SelfPreservation = SimMath.Clamp(0.56f + j4, 0.38f, 0.74f),
                        Discipline = SimMath.Clamp(0.82f + j5, 0.65f, 0.96f),
                        Deception = SimMath.Clamp(0.06f + j1, 0.0f, 0.18f),
                        PainTolerance = SimMath.Clamp(0.68f + j2, 0.50f, 0.85f),
                        Empathy = SimMath.Clamp(0.94f + j3, 0.82f, 1.0f),
                        Initiative = SimMath.Clamp(0.74f + j4, 0.56f, 0.90f),
                        BaseTrust = 0.76f
                    };

                default: // Disciplined
                    return new BotTraits
                    {
                        Archetype = BotArchetype.Disciplined,
                        Courage = SimMath.Clamp(0.66f + j1, 0.50f, 0.84f),
                        Aggression = SimMath.Clamp(0.60f + j2, 0.45f, 0.78f),
                        Caution = SimMath.Clamp(0.60f + j3, 0.45f, 0.78f),
                        SelfPreservation = SimMath.Clamp(0.58f + j4, 0.42f, 0.75f),
                        Discipline = SimMath.Clamp(0.78f + j5, 0.62f, 0.94f),
                        Deception = SimMath.Clamp(0.16f + j1, 0.02f, 0.32f),
                        PainTolerance = SimMath.Clamp(0.64f + j2, 0.48f, 0.82f),
                        Empathy = SimMath.Clamp(0.62f + j3, 0.45f, 0.80f),
                        Initiative = SimMath.Clamp(0.72f + j4, 0.55f, 0.90f),
                        BaseTrust = 0.65f
                    };
            }
        }

        public static string ArchetypeNameRu(BotArchetype arch)
        {
            switch (arch)
            {
                case BotArchetype.Cautious: return "Осторожный";
                case BotArchetype.Aggressive: return "Штурмовик";
                case BotArchetype.Stoic: return "Ветеран";
                case BotArchetype.Rookie: return "Новобранец";
                case BotArchetype.Coward: return "Трусливый";
                case BotArchetype.Fanatic: return "Фанатик";
                case BotArchetype.Deceiver: return "Хитрый";
                case BotArchetype.MedicHeart: return "Спасатель";
                case BotArchetype.Vengeful: return "Ожесточённый (НЕ СДАСТСЯ)";
                default: return "Дисциплинированный";
            }
        }

        public static string EmotionNameRu(BotEmotion emotion)
        {
            switch (emotion)
            {
                case BotEmotion.Focused: return "Собран";
                case BotEmotion.Adrenaline: return "Адреналин";
                case BotEmotion.Fear: return "Страх";
                case BotEmotion.Panic: return "Паника";
                case BotEmotion.Shock: return "Болевой шок";
                case BotEmotion.Rage: return "Ярость";
                case BotEmotion.Agony: return "Агония";
                case BotEmotion.DeceptiveCalm: return "Притворство";
                case BotEmotion.Despair: return "Отчаяние";
                default: return "Спокоен";
            }
        }

        /// <summary>
        /// CRITICAL REALISM RULE: Prevents bots from foolishly kneeling to bandage in the middle of an open field
        /// while bullets are flying! A soldier MUST reach cover first unless physically crippled on the ground
        /// with life-threatening bleeding.
        /// </summary>
        public static bool CanSafelySelfBandage(
            bool inCover,
            bool underFire,
            float suppression,
            bool enemyVisible,
            float enemyDist,
            bool isOnGroundCrippled,
            float openBleedingRate,
            in BotTraits traits)
        {
            if (float.IsNaN(suppression) || float.IsInfinity(suppression)) suppression = 0f;
            if (float.IsNaN(enemyDist) || float.IsInfinity(enemyDist)) enemyDist = 0f;
            if (float.IsNaN(openBleedingRate) || float.IsInfinity(openBleedingRate)) openBleedingRate = 0f;
            suppression = SimMath.Sanitize(suppression); enemyDist = SimMath.Sanitize(enemyDist); openBleedingRate = SimMath.Sanitize(openBleedingRate);
            // Never bandage when an enemy is right in front of you in close combat (< 22m)
            if (enemyVisible && enemyDist < 22f)
                return false;

            // Exposed in open terrain (NOT in cover):
            if (!inCover)
            {
                // Under ANY active fire, visible enemy within 90m, or noticeable suppression -> GET TO COVER FIRST!
                if (underFire || suppression > 0.16f || (enemyVisible && enemyDist < 95f))
                {
                    // Only exception: soldier is ALREADY collapsed on the ground with crippled legs and fatal bleed
                    if (isOnGroundCrippled && openBleedingRate > 0.45f && !enemyVisible)
                        return true;
                    return false;
                }
            }

            // Even in cover: under extreme pinning suppression (> 0.82), hold low unless fatal bleeding
            if (suppression > 0.82f && openBleedingRate < 0.55f)
                return false;

            // Fanatics/Vengeful/Aggressive on high adrenaline delay bandaging minor scratches until threat subsides
            if (openBleedingRate < 0.20f
                && (traits.Archetype == BotArchetype.Fanatic || traits.Archetype == BotArchetype.Vengeful || traits.Aggression > 0.82f)
                && enemyVisible && enemyDist < 55f)
                return false;

            return true;
        }

        /// <summary>
        /// Determines the soldier's authentic, personality-driven physical & emotional reaction the moment they get hit!
        /// Replaces robotic "stop and bandage in the field" with human battlefield reactions.
        /// </summary>
        public static HitReactionResult EvaluateHitReaction(in BotTraits traits, in HitReactionInput hit)
        {
            // 1. Catastrophic neck or femoral arterial wound -> immediately drop & clutch wound
            if (hit.IsArterialOrNeck)
            {
                return new HitReactionResult
                {
                    Kind = HitReactionKind.CollapseClutchWound,
                    Emotion = BotEmotion.Agony,
                    DurationSec = 6.0f,
                    ForbidImmediateBandage = true,
                    DropWeapon = true,
                    ShoutReaction = true,
                    ReactionRu = "кричит от боли и зажимает артерию!"
                };
            }

            // 2. Exposed in the open (taking a bullet in the open IS being under fire, even from an unseen sniper!)
            //    NEVER stand in open field clutching wound "behind cover" — react according to individual character!
            if (!hit.InCover)
            {
                bool isVengefulRage = hit.WitnessedPowExecution || traits.Archetype == BotArchetype.Vengeful;

                // Coward / broken Rookie isolated -> Panic flee or desperate surrender
                if ((traits.Archetype == BotArchetype.Coward || traits.Courage < 0.32f)
                    && !isVengefulRage)
                {
                    if (hit.NearbyAllies == 0 && hit.NearestEnemyDist < 22f && hit.Morale < 36f && hit.Rng01 < 0.55f)
                    {
                        return new HitReactionResult
                        {
                            Kind = HitReactionKind.DesperateSurrender,
                            Emotion = BotEmotion.Despair,
                            DurationSec = 4.0f,
                            ForbidImmediateBandage = true,
                            DropWeapon = true,
                            ShoutReaction = true,
                            ReactionRu = "в ужасе бросает оружие и кричит «Не стреляй!»"
                        };
                    }

                    return new HitReactionResult
                    {
                        Kind = HitReactionKind.PanicFlee,
                        Emotion = BotEmotion.Panic,
                        DurationSec = 3.6f,
                        ForbidImmediateBandage = true,
                        DropWeapon = hit.IsArmHit && hit.Rng01 < 0.45f,
                        ShoutReaction = true,
                        ReactionRu = "в панике бежит с линии огня!"
                    };
                }

                // Leg hit in the open -> drop flat / crawl to cover (cannot cleanly sprint on shattered leg)
                if (hit.IsLegHit && (hit.InjurySeverity > 0.35f || hit.HitEnergy > 1.4f))
                {
                    return new HitReactionResult
                    {
                        Kind = HitReactionKind.DiveProneAndCrawl,
                        Emotion = traits.PainTolerance > 0.65f ? BotEmotion.Adrenaline : BotEmotion.Shock,
                        DurationSec = 3.2f,
                        ForbidImmediateBandage = true,
                        DropWeapon = false,
                        ShoutReaction = true,
                        ReactionRu = "падает на землю и отползает в укрытие!"
                    };
                }

                // Fanatic / Aggressive / Stoic / Vengeful on adrenaline -> snarl & return suppressive fire while backing to cover!
                float minPainTol = isVengefulRage ? 0.20f : 0.58f;
                if ((traits.Archetype == BotArchetype.Fanatic
                    || traits.Archetype == BotArchetype.Aggressive
                    || traits.Archetype == BotArchetype.Stoic
                    || isVengefulRage)
                    && traits.PainTolerance >= minPainTol && hit.InjurySeverity < 0.72f)
                {
                    return new HitReactionResult
                    {
                        Kind = HitReactionKind.AdrenalineReturnFire,
                        Emotion = isVengefulRage ? BotEmotion.Rage : BotEmotion.Adrenaline,
                        DurationSec = 2.6f,
                        ForbidImmediateBandage = true,
                        DropWeapon = false,
                        ShoutReaction = true,
                        ReactionRu = "на адреналине огрызается очередью и уходит к укрытию!"
                    };
                }

                // High suppression or heavy chest/gut hit -> dive prone & crawl toward cover
                if (hit.Suppression > 0.58f || (hit.IsGutOrChestHit && hit.HitEnergy > 1.8f && hit.Rng01 < 0.55f))
                {
                    return new HitReactionResult
                    {
                        Kind = HitReactionKind.DiveProneAndCrawl,
                        Emotion = BotEmotion.Fear,
                        DurationSec = 3.0f,
                        ForbidImmediateBandage = true,
                        DropWeapon = false,
                        ShoutReaction = true,
                        ReactionRu = "прижимается к земле и отползает из-под огня!"
                    };
                }

                // Standard trained / cautious soldier -> immediately SPRINT hunched to nearest cover!
                return new HitReactionResult
                {
                    Kind = HitReactionKind.SprintToCover,
                    Emotion = traits.Courage > 0.6f ? BotEmotion.Adrenaline : BotEmotion.Fear,
                    DurationSec = 3.4f,
                    ForbidImmediateBandage = true,
                    DropWeapon = hit.IsArmHit && hit.HitEnergy > 1.7f && hit.Rng01 < 0.35f,
                    ShoutReaction = true,
                    ReactionRu = "ранен — рывком уходит в укрытие!"
                };
            }

            // 3. Hit while already in cover or ambush -> brief shock flinch clutching wound, then crouch/bandage safely
            float shockDur = SimMath.Lerp(1.6f, 0.65f, traits.PainTolerance);
            return new HitReactionResult
            {
                Kind = HitReactionKind.ShockFlinchClutch,
                Emotion = hit.InjurySeverity > 0.55f ? BotEmotion.Shock : BotEmotion.Adrenaline,
                DurationSec = shockDur,
                ForbidImmediateBandage = !hit.InCover,
                DropWeapon = hit.IsArmHit && hit.HitEnergy > 1.8f && hit.Rng01 < 0.40f,
                ShoutReaction = hit.InjurySeverity > 0.35f,
                ReactionRu = "схватывается за рану за укрытием!"
            };
        }

        public static SituationalDecision EvaluateSituation(in BotTraits traits, WitnessMemory memory, in SituationInput sit)
        {
            bool neverSurrender = (memory != null && memory.NeverSurrender) || traits.Archetype == BotArchetype.Fanatic;
            float rage = memory != null ? memory.VengeanceRage : 0f;
            BotArchetype effArch = (memory != null && memory.NeverSurrender) ? BotArchetype.Vengeful : traits.Archetype;

            float forceRatio = (sit.NearbyAllies + 1f) / Math.Max(1f, sit.NearbyEnemies);
            bool heavilyOutnumbered = sit.NearbyEnemies >= 2 && forceRatio < 0.45f;
            bool hasAdvantage = sit.NearbyEnemies > 0 && forceRatio >= 1.35f;
            bool canFight = !sit.Unarmed && !sit.OutOfAmmo;

            // 1. Witnessed POW execution OR Fanatic -> NEVER surrender; cornered with active enemies triggers FightToTheDeath!
            bool corneredOutOfAmmo = sit.OutOfAmmo && (sit.NearbyAllies == 0 || sit.NearestEnemyDist < 22f);
            if (neverSurrender && sit.NearbyEnemies > 0
                && (sit.Morale < 38f || corneredOutOfAmmo || sit.Unarmed || heavilyOutnumbered))
            {
                return new SituationalDecision
                {
                    Intent = TacticalIntent.FightToTheDeath,
                    EffectiveArchetype = effArch,
                    Emotion = BotEmotion.Rage,
                    RefuseSurrender = true,
                    WantThrowGrenade = sit.HasGrenades && sit.NearestEnemyDist >= 5f && sit.NearestEnemyDist <= 28f,
                    SpeedMult = 1.14f,
                    AggressionBoost = 0.45f + rage * 0.35f,
                    Reason = traits.Archetype == BotArchetype.Fanatic ? "fanatic_last_stand" : "vengeful_last_stand"
                };
            }

            // 2. Coward / Rookie / Broken & isolated -> ConsiderSurrender (unarmed with healthy buddies nearby withdraws instead!)
            bool isolatedOrBrokenUnarmed = sit.Unarmed && traits.SelfPreservation > 0.52f && (sit.NearbyAllies == 0 || sit.Morale < 42f);
            if (!neverSurrender && sit.NearbyEnemies > 0 && sit.NearestEnemyDist < 28f
                && ((sit.Morale < (20f + (1f - traits.Courage) * 18f) && sit.NearbyAllies == 0)
                    || isolatedOrBrokenUnarmed))
            {
                BotEmotion em = traits.Deception >= 0.70f ? BotEmotion.DeceptiveCalm : BotEmotion.Despair;
                return new SituationalDecision
                {
                    Intent = TacticalIntent.ConsiderSurrender,
                    EffectiveArchetype = effArch,
                    Emotion = em,
                    RefuseSurrender = false,
                    WantThrowGrenade = false,
                    SpeedMult = 0.85f,
                    AggressionBoost = -0.35f,
                    Reason = traits.Deception >= 0.70f ? "deceptive_surrender_setup" : "cornered_low_morale"
                };
            }

            // 3. Unarmed, exposed empty-mag, breaking morale (<34), or heavily outnumbered/injured cautious -> Tactical Withdrawal
            bool breakingMorale = sit.Morale < 34f && sit.NearbyEnemies > 0 && traits.Courage < 0.82f;
            bool unarmedFallback = sit.Unarmed && sit.NearbyEnemies > 0;
            bool exposedReloadFallback = sit.OutOfAmmo && !sit.HasCover && sit.NearbyEnemies > 0 && sit.NearestEnemyDist < 22f;
            if (!neverSurrender
                && (unarmedFallback
                    || exposedReloadFallback
                    || breakingMorale
                    || ((heavilyOutnumbered || (sit.InjurySeverity > 0.45f && sit.CautionThresholdCheck(traits)))
                        && sit.Morale < 58f && traits.Aggression < 0.80f)))
            {
                return new SituationalDecision
                {
                    Intent = TacticalIntent.TacticalWithdraw,
                    EffectiveArchetype = effArch,
                    Emotion = traits.Courage < 0.40f ? BotEmotion.Panic : BotEmotion.Fear,
                    RefuseSurrender = false,
                    WantThrowGrenade = sit.HasGrenades && sit.NearestEnemyDist < 20f && traits.Discipline > 0.55f,
                    SpeedMult = 1.15f,
                    AggressionBoost = -0.22f,
                    Reason = unarmedFallback ? "unarmed_withdraw" : (exposedReloadFallback ? "reload_withdraw" : "tactical_withdraw")
                };
            }

            // 4. Close quarters (indoors / CQB) or enemy suppressed/reloading -> Aggressive Push or Flank!
            //    Requires a loaded weapon; Stoic/Fanatic/Vengeful push through higher suppression; Deceiver holds CQB ambush unless enemy weak.
            float maxPushSup = (effArch == BotArchetype.Stoic || effArch == BotArchetype.Fanatic || effArch == BotArchetype.Vengeful) ? 0.60f : 0.45f;
            bool boldCqbCharge = sit.InCloseQuarters && sit.NearestEnemyDist <= 18f && sit.Morale >= 45f && sit.Suppression < maxPushSup
                && (effArch == BotArchetype.Fanatic || effArch == BotArchetype.Vengeful
                    || (effArch == BotArchetype.Aggressive && traits.Aggression >= 0.78f));
            bool deceiverHoldsAmbush = effArch == BotArchetype.Deceiver && sit.InCloseQuarters && sit.HasCover && !sit.EnemySuppressedOrReloading;

            if (canFight && !deceiverHoldsAmbush && sit.NearbyEnemies > 0
                && (sit.EnemySuppressedOrReloading || hasAdvantage || boldCqbCharge) && sit.Suppression < maxPushSup)
            {
                if (traits.Aggression >= 0.62f || traits.Initiative >= 0.76f || effArch == BotArchetype.Vengeful || effArch == BotArchetype.Fanatic)
                {
                    float pushSpeed = (effArch == BotArchetype.Fanatic || effArch == BotArchetype.Vengeful) ? 1.18f : 1.12f;
                    return new SituationalDecision
                    {
                        Intent = sit.InCloseQuarters ? TacticalIntent.AggressivePush : TacticalIntent.FlankAndEnvelope,
                        EffectiveArchetype = effArch,
                        Emotion = (effArch == BotArchetype.Vengeful || effArch == BotArchetype.Fanatic) ? BotEmotion.Rage : BotEmotion.Adrenaline,
                        RefuseSurrender = neverSurrender,
                        WantThrowGrenade = sit.HasGrenades && sit.NearestEnemyDist >= 6f && sit.NearestEnemyDist <= 24f && (sit.InCloseQuarters || traits.Aggression > 0.7f),
                        SpeedMult = pushSpeed,
                        AggressionBoost = 0.28f + rage * 0.22f + (effArch == BotArchetype.Fanatic ? 0.12f : 0f),
                        Reason = sit.InCloseQuarters ? "cqb_push" : "flank_advantage"
                    };
                }
            }

            // 5. Cautious / Deceiver in CQB cover with loaded weapon & active enemy -> hold corner ambush!
            if (canFight && sit.NearbyEnemies > 0 && sit.InCloseQuarters && sit.HasCover
                && (traits.Caution >= 0.68f || traits.Archetype == BotArchetype.Deceiver) && sit.NearestEnemyDist < 22f)
            {
                return new SituationalDecision
                {
                    Intent = TacticalIntent.AmbushCorner,
                    EffectiveArchetype = effArch,
                    Emotion = BotEmotion.Focused,
                    RefuseSurrender = neverSurrender,
                    WantThrowGrenade = sit.HasGrenades && sit.NearestEnemyDist >= 7f && sit.NearestEnemyDist <= 16f && sit.NearbyEnemies >= 2,
                    SpeedMult = 0.85f,
                    AggressionBoost = 0.08f,
                    Reason = "ambush_corner"
                };
            }

            // 6. Suppress for squad when allies are maneuvering (requires loaded weapon!)
            if (canFight && sit.NearbyAllies >= 2 && sit.NearbyEnemies > 0 && sit.HasCover && sit.Suppression < 0.55f && traits.Discipline >= 0.65f)
            {
                return new SituationalDecision
                {
                    Intent = TacticalIntent.SuppressForSquad,
                    EffectiveArchetype = effArch,
                    Emotion = BotEmotion.Focused,
                    RefuseSurrender = neverSurrender,
                    WantThrowGrenade = false,
                    SpeedMult = 0.95f,
                    AggressionBoost = 0.12f,
                    Reason = "suppress_for_squad"
                };
            }

            BotEmotion fallbackEmotion = sit.Suppression > 0.55f
                ? (traits.Courage < 0.45f ? BotEmotion.Fear : BotEmotion.Adrenaline)
                : (sit.NearbyEnemies > 0 ? BotEmotion.Focused : BotEmotion.Calm);

            float fallbackSpeed = (effArch == BotArchetype.Aggressive || effArch == BotArchetype.Fanatic) ? 1.07f
                : ((effArch == BotArchetype.Cautious || effArch == BotArchetype.Coward) && sit.Suppression > 0.25f ? 0.92f : 1.0f);
            float fallbackAggro = rage * 0.25f + (traits.Aggression - 0.55f) * 0.22f;

            return new SituationalDecision
            {
                Intent = TacticalIntent.HoldAndEngage,
                EffectiveArchetype = effArch,
                Emotion = fallbackEmotion,
                RefuseSurrender = neverSurrender,
                WantThrowGrenade = false,
                SpeedMult = fallbackSpeed,
                AggressionBoost = fallbackAggro,
                Reason = "standard_engage"
            };
        }

        private static bool CautionThresholdCheck(this SituationInput sit, in BotTraits traits)
        {
            return traits.Caution > 0.65f || traits.SelfPreservation > 0.78f;
        }
    }
}
