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

    /// <summary>
    /// Individual combat skills &amp; behavioral habits seeded per soldier (stableSeed + archetype).
    /// </summary>
    public struct SoldierSkillProfile
    {
        public float ReactionDelaySec;          // 0.12s (veteran) .. 0.55s (rookie)
        public float AimErrorMultiplier;        // 0.78x (marksman/stoic) .. 1.32x (rookie/coward)
        public float HearingRadiusMult;         // 0.84x .. 1.24x
        public float SightRangeMult;            // 0.86x .. 1.20x
        public int PreferredPeekSide;           // -1 (left-handed/left peek) or +1 (right peek)
        public float RoomEntryGrenadePropensity;// 0.10 .. 0.85 (tendency to prep CQB room with grenade)
        public float TacticalReloadThreshold01; // 0.00 (shoots dry) .. 0.34 (tactical reload in cover <= 34% mag)
    }

    /// <summary>
    /// Per-soldier commitment &amp; hysteresis memory preventing intent oscillation between ticks.
    /// </summary>
    public struct IntentCommitmentState
    {
        public bool HasCommitted;
        public TacticalIntent CommittedIntent;
        public float CommittedAtSec;
        public float MinHoldUntilSec;
        public float CommittedScore;
        public float CommittedPeakScore;

        public void Reset()
        {
            HasCommitted = false;
            CommittedIntent = TacticalIntent.HoldAndEngage;
            CommittedAtSec = -100f;
            MinHoldUntilSec = -100f;
            CommittedScore = 0f;
            CommittedPeakScore = 0f;
        }
    }

    public struct UtilityScoreBreakdown
    {
        public float HoldAndEngage;
        public float AggressivePush;
        public float FlankAndEnvelope;
        public float TacticalWithdraw;
        public float AmbushCorner;
        public float SuppressForSquad;
        public float FightToTheDeath;
        public float ConsiderSurrender;

        public float Get(TacticalIntent intent)
        {
            switch (intent)
            {
                case TacticalIntent.HoldAndEngage: return HoldAndEngage;
                case TacticalIntent.AggressivePush: return AggressivePush;
                case TacticalIntent.FlankAndEnvelope: return FlankAndEnvelope;
                case TacticalIntent.TacticalWithdraw: return TacticalWithdraw;
                case TacticalIntent.AmbushCorner: return AmbushCorner;
                case TacticalIntent.SuppressForSquad: return SuppressForSquad;
                case TacticalIntent.FightToTheDeath: return FightToTheDeath;
                case TacticalIntent.ConsiderSurrender: return ConsiderSurrender;
                default: return -999f;
            }
        }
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
        public int ConsecutiveAllyDeaths { get; private set; }
        public int ConfirmedKills { get; private set; }
        public int ObjectivesCaptured { get; private set; }
        public float SurroundedSeconds { get; private set; }
        public float DynamicCourageDelta { get; private set; }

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
            ConsecutiveAllyDeaths++;
            if (ConsecutiveAllyDeaths >= 3)
            {
                float drop = ConsecutiveAllyDeaths == 3 ? 0.14f : 0.05f;
                DynamicCourageDelta = SimMath.Clamp(DynamicCourageDelta - drop, -0.35f, 0.30f);
            }
            if (WitnessedPowExecution)
            {
                VengeanceRage = SimMath.Clamp01(VengeanceRage + 0.15f);
            }
        }

        public void RecordConfirmedKill()
        {
            ConfirmedKills++;
            ConsecutiveAllyDeaths = 0;
            DynamicCourageDelta = SimMath.Clamp(DynamicCourageDelta + 0.09f, -0.35f, 0.30f);
        }

        public void RecordObjectiveVictory()
        {
            ObjectivesCaptured++;
            ConsecutiveAllyDeaths = 0;
            DynamicCourageDelta = SimMath.Clamp(DynamicCourageDelta + 0.11f, -0.35f, 0.30f);
        }

        public void StepSurrounded(float dt, bool isSurrounded)
        {
            dt = SimMath.SafeDt(dt);
            if (dt <= 0f) return;
            if (isSurrounded)
            {
                SurroundedSeconds = Math.Min(60f, SurroundedSeconds + dt);
                if (SurroundedSeconds > 6f)
                {
                    DynamicCourageDelta = SimMath.Clamp(DynamicCourageDelta - dt * 0.015f, -0.35f, 0.30f);
                }
            }
            else if (SurroundedSeconds > 0f)
            {
                SurroundedSeconds = Math.Max(0f, SurroundedSeconds - dt * 0.5f);
            }
        }

        /// <summary>
        /// Computes dynamic battlefield character evolution:
        /// - 3+ consecutive ally deaths erode Courage &amp; raise SelfPreservation
        /// - Kills / victories build Courage &amp; break death-streak dread
        /// - Rookie battle-hardens into Disciplined after kills; Stoic cracks into Cautious when prolonged surrounded!
        /// </summary>
        public BotTraits ResolveEffectiveTraits(in BotTraits baseTraits)
        {
            BotTraits eff = baseTraits;
            eff.Courage = SimMath.Clamp(eff.Courage + DynamicCourageDelta, 0.10f, 1.0f);
            eff.SelfPreservation = SimMath.Clamp(eff.SelfPreservation - DynamicCourageDelta * 0.45f, 0.10f, 1.0f);

            if (WitnessedPowExecution && VengeanceRage >= 0.72f)
            {
                eff.Archetype = BotArchetype.Vengeful;
                eff.Courage = Math.Max(eff.Courage, 0.84f);
                eff.Aggression = SimMath.Clamp(eff.Aggression + 0.14f, 0.20f, 1.0f);
                return eff;
            }

            if (baseTraits.Archetype == BotArchetype.Rookie && (ConfirmedKills >= 2 || (ConfirmedKills >= 1 && ObjectivesCaptured >= 1)))
            {
                eff.Archetype = BotArchetype.Disciplined;
                eff.Courage = SimMath.Clamp(eff.Courage + 0.14f, 0.48f, 0.90f);
                eff.Discipline = SimMath.Clamp(eff.Discipline + 0.18f, 0.58f, 0.92f);
                eff.Initiative = SimMath.Clamp(eff.Initiative + 0.12f, 0.45f, 0.88f);
            }
            else if (baseTraits.Archetype == BotArchetype.Stoic && !WitnessedPowExecution && (SurroundedSeconds >= 9.0f || ConsecutiveAllyDeaths >= 4))
            {
                eff.Archetype = BotArchetype.Cautious;
                eff.Courage = SimMath.Clamp(eff.Courage - 0.22f, 0.30f, 0.78f);
                eff.Caution = SimMath.Clamp(eff.Caution + 0.16f, 0.60f, 0.98f);
                eff.SelfPreservation = SimMath.Clamp(eff.SelfPreservation + 0.20f, 0.55f, 0.96f);
            }

            return eff;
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
            ConsecutiveAllyDeaths = 0;
            ConfirmedKills = 0;
            ObjectivesCaptured = 0;
            SurroundedSeconds = 0f;
            DynamicCourageDelta = 0f;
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

        public static SoldierSkillProfile GenerateSkillProfile(int stableSeed, in BotTraits traits)
        {
            float u1 = (Hash(stableSeed, 0x1A2B3C4Du) & 0xFFFFu) / 65535f;
            float u2 = (Hash(stableSeed, 0x5E6F7A8Bu) & 0xFFFFu) / 65535f;
            float u3 = (Hash(stableSeed, 0x9C0D1E2Fu) & 0xFFFFu) / 65535f;
            float u4 = (Hash(stableSeed, 0x33445566u) & 0xFFFFu) / 65535f;
            float u5 = (Hash(stableSeed, 0x778899AAu) & 0xFFFFu) / 65535f;

            float baseReaction;
            float baseAimErr;
            float baseGrenHabit;
            float baseReloadThresh;

            switch (traits.Archetype)
            {
                case BotArchetype.Stoic:
                    baseReaction = 0.15f; baseAimErr = 0.82f; baseGrenHabit = 0.46f; baseReloadThresh = 0.28f; break;
                case BotArchetype.Disciplined:
                    baseReaction = 0.22f; baseAimErr = 0.90f; baseGrenHabit = 0.52f; baseReloadThresh = 0.30f; break;
                case BotArchetype.Aggressive:
                    baseReaction = 0.20f; baseAimErr = 0.98f; baseGrenHabit = 0.72f; baseReloadThresh = 0.14f; break;
                case BotArchetype.Fanatic:
                    baseReaction = 0.24f; baseAimErr = 1.06f; baseGrenHabit = 0.78f; baseReloadThresh = 0.04f; break;
                case BotArchetype.Deceiver:
                    baseReaction = 0.21f; baseAimErr = 0.92f; baseGrenHabit = 0.58f; baseReloadThresh = 0.25f; break;
                case BotArchetype.Cautious:
                    baseReaction = 0.27f; baseAimErr = 0.94f; baseGrenHabit = 0.42f; baseReloadThresh = 0.32f; break;
                case BotArchetype.MedicHeart:
                    baseReaction = 0.28f; baseAimErr = 1.02f; baseGrenHabit = 0.26f; baseReloadThresh = 0.26f; break;
                case BotArchetype.Rookie:
                    baseReaction = 0.52f; baseAimErr = 1.24f; baseGrenHabit = 0.22f; baseReloadThresh = 0.06f; break;
                case BotArchetype.Coward:
                    baseReaction = 0.46f; baseAimErr = 1.26f; baseGrenHabit = 0.16f; baseReloadThresh = 0.12f; break;
                default:
                    baseReaction = 0.26f; baseAimErr = 1.00f; baseGrenHabit = 0.45f; baseReloadThresh = 0.20f; break;
            }

            // Habit: some disciplined soldiers reload early in cover (~25-34%), others shoot mags dry (0%)
            float reloadHabit = (u5 < 0.32f && traits.Discipline < 0.72f)
                ? 0f
                : SimMath.Clamp(baseReloadThresh + (u5 - 0.5f) * 0.12f, 0f, 0.35f);

            return new SoldierSkillProfile
            {
                ReactionDelaySec = SimMath.Clamp(baseReaction + (u1 - 0.5f) * 0.12f, 0.10f, 0.62f),
                AimErrorMultiplier = SimMath.Clamp(baseAimErr + (u2 - 0.5f) * 0.16f, 0.76f, 1.36f),
                HearingRadiusMult = SimMath.Clamp(0.92f + traits.Discipline * 0.14f + (u3 - 0.5f) * 0.24f, 0.82f, 1.25f),
                SightRangeMult = SimMath.Clamp(0.92f + traits.Initiative * 0.12f + (u4 - 0.5f) * 0.22f, 0.85f, 1.22f),
                PreferredPeekSide = (Hash(stableSeed, 0xAABBCCDDu) & 1u) == 0u ? -1 : 1,
                RoomEntryGrenadePropensity = SimMath.Clamp(baseGrenHabit + (u3 - 0.5f) * 0.24f, 0.08f, 0.88f),
                TacticalReloadThreshold01 = reloadHabit
            };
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

        /// <summary>
        /// Backwards-compatible deterministic Utility AI evaluation (uses Utility scores + hard vetoes without stochastic softmax).
        /// </summary>
        public static SituationalDecision EvaluateSituation(in BotTraits traits, WitnessMemory memory, in SituationInput sit)
        {
            SoldierSkillProfile neutralSkills = new SoldierSkillProfile
            {
                ReactionDelaySec = 0.25f,
                AimErrorMultiplier = 1.0f,
                HearingRadiusMult = 1.0f,
                SightRangeMult = 1.0f,
                PreferredPeekSide = 1,
                RoomEntryGrenadePropensity = 0.45f,
                TacticalReloadThreshold01 = 0.20f
            };
            IntentCommitmentState none = default;
            return EvaluateSituationWithCommitment(in traits, memory, in neutralSkills, ref none, in sit, nowSec: 0f, stableSeed: 1, useSoftmax: false);
        }

        /// <summary>
        /// Computes Utility AI scores across all 8 tactical intents with explicit hard vetoes on top.
        /// Zero heap allocations.
        /// </summary>
        public static void ScoreIntents(
            in BotTraits effTraits,
            WitnessMemory memory,
            in SituationInput sit,
            in SoldierSkillProfile skills,
            out UtilityScoreBreakdown scores,
            out bool emergencyOverride)
        {
            const float Veto = -999f;
            emergencyOverride = false;

            float sitSup = (!float.IsNaN(sit.Suppression) && !float.IsInfinity(sit.Suppression)) ? SimMath.Clamp01(sit.Suppression) : 0f;
            float sitMorale = (!float.IsNaN(sit.Morale) && !float.IsInfinity(sit.Morale)) ? SimMath.Clamp(sit.Morale, 0f, 100f) : 50f;
            float sitInjury = (!float.IsNaN(sit.InjurySeverity) && !float.IsInfinity(sit.InjurySeverity)) ? SimMath.Clamp01(sit.InjurySeverity) : 0f;
            float sitDist = (!float.IsNaN(sit.NearestEnemyDist) && !float.IsInfinity(sit.NearestEnemyDist)) ? Math.Max(0f, sit.NearestEnemyDist) : 1000f;
            int sitAllies = Math.Max(0, sit.NearbyAllies);
            int sitEnemies = Math.Max(0, sit.NearbyEnemies);

            float tAggro = (!float.IsNaN(effTraits.Aggression) && !float.IsInfinity(effTraits.Aggression)) ? SimMath.Clamp01(effTraits.Aggression) : 0.5f;
            float tCourage = (!float.IsNaN(effTraits.Courage) && !float.IsInfinity(effTraits.Courage)) ? SimMath.Clamp01(effTraits.Courage) : 0.5f;
            float tCaution = (!float.IsNaN(effTraits.Caution) && !float.IsInfinity(effTraits.Caution)) ? SimMath.Clamp01(effTraits.Caution) : 0.5f;
            float tDisc = (!float.IsNaN(effTraits.Discipline) && !float.IsInfinity(effTraits.Discipline)) ? SimMath.Clamp01(effTraits.Discipline) : 0.5f;
            float tSelfPres = (!float.IsNaN(effTraits.SelfPreservation) && !float.IsInfinity(effTraits.SelfPreservation)) ? SimMath.Clamp01(effTraits.SelfPreservation) : 0.5f;
            float tInit = (!float.IsNaN(effTraits.Initiative) && !float.IsInfinity(effTraits.Initiative)) ? SimMath.Clamp01(effTraits.Initiative) : 0.5f;
            float tEmpathy = (!float.IsNaN(effTraits.Empathy) && !float.IsInfinity(effTraits.Empathy)) ? SimMath.Clamp01(effTraits.Empathy) : 0.5f;

            bool neverSurrender = (memory != null && memory.NeverSurrender)
                || effTraits.Archetype == BotArchetype.Fanatic
                || (memory != null && memory.WitnessedPowExecution && memory.VengeanceRage >= 0.72f);
            float rage = (memory != null && !float.IsNaN(memory.VengeanceRage) && !float.IsInfinity(memory.VengeanceRage)) ? SimMath.Clamp01(memory.VengeanceRage) : 0f;
            BotArchetype effArch = effTraits.Archetype;

            float forceRatio = (sitAllies + 1f) / Math.Max(1f, sitEnemies);
            bool heavilyOutnumbered = sitEnemies >= 2 && forceRatio < 0.45f;
            bool hasAdvantage = sitEnemies > 0 && forceRatio >= 1.35f;
            bool canFight = !sit.Unarmed && !sit.OutOfAmmo;
            float maxPushSup = (effArch == BotArchetype.Stoic || effArch == BotArchetype.Fanatic || effArch == BotArchetype.Vengeful) ? 0.60f : 0.45f;

            // 1. HoldAndEngage (disciplined baseline anchor, tuned to avoid passive Hold bias in CQB)
            float sHold = 0.64f
                + (sit.HasCover ? 0.16f : -0.06f)
                + (sitEnemies == 0 ? 0.30f : 0f)
                - (sit.Unarmed ? 0.45f : 0f)
                + (tDisc - 0.5f) * 0.18f
                - (tAggro - 0.5f) * 0.26f
                + sitSup * 0.20f;

            // 2. FightToTheDeath (hard-vetoed unless Fanatic/Vengeful cornered with active enemies!)
            float sFightDeath = Veto;
            bool corneredOutOfAmmo = sit.OutOfAmmo && (sitAllies == 0 || sitDist < 22f);
            if (neverSurrender && sitEnemies > 0
                && (sitMorale < 38f || corneredOutOfAmmo || sit.Unarmed || heavilyOutnumbered))
            {
                sFightDeath = 2.45f + rage * 0.45f + (effArch == BotArchetype.Fanatic ? 0.25f : 0f);
                emergencyOverride = true;
            }

            // 3. ConsiderSurrender (hard-vetoed for Fanatic/Vengeful, distant enemies, or healthy supported troops!)
            float sSurrender = Veto;
            bool isolatedOrBrokenUnarmed = sit.Unarmed && tSelfPres > 0.52f && (sitAllies == 0 || sitMorale < 42f);
            bool brokenCornered = sitMorale < (20f + (1f - tCourage) * 18f) && sitAllies == 0;
            if (!neverSurrender && sitEnemies > 0 && sitDist < 28f && (brokenCornered || isolatedOrBrokenUnarmed))
            {
                float despair = SimMath.Clamp01((42f - sitMorale) / 42f);
                sSurrender = 1.95f + despair * 0.50f + tSelfPres * 0.30f + (effTraits.Deception >= 0.70f ? 0.20f : 0f);
                emergencyOverride = true;
            }

            // 4. TacticalWithdraw (hard-vetoed for Fanatic/Vengeful or no enemies)
            float sWithdraw = Veto;
            bool breakingMorale = sitMorale < 34f && sitEnemies > 0 && tCourage < 0.82f;
            bool unarmedFallback = sit.Unarmed && sitEnemies > 0;
            bool exposedReloadFallback = sit.OutOfAmmo && !sit.HasCover && sitEnemies > 0 && sitDist < 22f;
            if (!neverSurrender && sitEnemies > 0)
            {
                float w = 0.25f;
                if (unarmedFallback) { w += 1.65f; emergencyOverride = true; }
                if (exposedReloadFallback) { w += 1.35f; emergencyOverride = true; }
                if (breakingMorale) { w += 1.45f; emergencyOverride = true; }
                if (heavilyOutnumbered) w += 0.62f + (1f - tAggro) * 0.48f + (sit.HasCover ? 0f : 0.28f);
                if (sitInjury > 0.42f && (tCaution > 0.65f || tSelfPres > 0.78f)) w += 0.58f + sitInjury * 0.40f;
                if (sitMorale < 58f) w += ((58f - sitMorale) / 58f) * (0.45f + tSelfPres * 0.35f);
                w -= tAggro * 0.32f + tCourage * 0.18f;
                if (w > 0.35f) sWithdraw = w;
            }

            // 5. AggressivePush (CQB push / close assault; requires loaded weapon & acceptable suppression)
            float sPush = Veto;
            bool deceiverHoldsAmbush = effArch == BotArchetype.Deceiver && sit.InCloseQuarters && sit.HasCover && !sit.EnemySuppressedOrReloading;
            if (canFight && !deceiverHoldsAmbush && sitEnemies > 0 && sitSup < maxPushSup)
            {
                float p = 0.20f
                    + tAggro * 0.85f
                    + tInit * 0.26f
                    + (sit.InCloseQuarters ? 0.38f : -0.20f)
                    + (sit.EnemySuppressedOrReloading ? 0.42f : 0f)
                    + (hasAdvantage ? 0.18f : 0f)
                    + (sitDist <= 18f ? 0.16f : -0.25f)
                    + rage * 0.34f
                    - sitSup * 0.55f
                    - tCaution * 0.62f
                    - (sit.HasCover && !sit.EnemySuppressedOrReloading ? 0.12f : 0f)
                    - sitInjury * 0.35f;
                if (sitMorale < 42f) p -= 0.45f;
                if (p > 0.38f) sPush = p;
            }

            // 6. FlankAndEnvelope (outdoor / medium-range maneuver around enemy; balanced against Hold/Suppress/Push)
            float sFlank = Veto;
            if (canFight && !deceiverHoldsAmbush && sitEnemies > 0 && sitSup < maxPushSup)
            {
                float f = 0.12f
                    + tInit * 0.36f
                    + tAggro * 0.30f
                    + tDisc * 0.14f
                    + (!sit.InCloseQuarters ? 0.18f : -0.34f)
                    + (sit.EnemySuppressedOrReloading ? 0.24f : 0f)
                    + (hasAdvantage ? 0.18f : 0f)
                    + (sitAllies >= 1 ? 0.10f : -0.14f)
                    - sitSup * 0.52f
                    - sitInjury * 0.30f;
                if (sitMorale < 42f) f -= 0.40f;
                if (f > 0.42f) sFlank = f;
            }

            // 7. AmbushCorner (CQB cover hold; Cautious / Deceiver excel here!)
            float sAmbush = Veto;
            if (canFight && sitEnemies > 0 && sit.InCloseQuarters && sit.HasCover && sitDist < 24f)
            {
                float a = 0.42f
                    + tCaution * 0.88f
                    + tDisc * 0.26f
                    + (effArch == BotArchetype.Deceiver ? 0.44f : 0f)
                    + (effArch == BotArchetype.Cautious ? 0.22f : 0f)
                    + (!sit.EnemySuppressedOrReloading ? 0.22f : -0.28f)
                    - tAggro * 0.42f;
                if (a > 0.40f) sAmbush = a;
            }

            // 8. SuppressForSquad (disciplined overwatch while >=2 allies maneuver)
            float sSuppress = Veto;
            if (canFight && sitAllies >= 2 && sitEnemies > 0 && sit.HasCover && sitSup < 0.55f)
            {
                float sup = 0.34f
                    + tDisc * 0.66f
                    + tEmpathy * 0.24f
                    + (sitAllies >= 3 ? 0.14f : 0f)
                    + (!sit.InCloseQuarters ? 0.16f : -0.06f)
                    - tAggro * 0.22f;
                if (sup > 0.42f) sSuppress = sup;
            }

            scores = new UtilityScoreBreakdown
            {
                HoldAndEngage = sHold,
                AggressivePush = sPush,
                FlankAndEnvelope = sFlank,
                TacticalWithdraw = sWithdraw,
                AmbushCorner = sAmbush,
                SuppressForSquad = sSuppress,
                FightToTheDeath = sFightDeath,
                ConsiderSurrender = sSurrender
            };
        }

        /// <summary>
        /// Selects a tactical intent via numerically stable Softmax sampling with deterministic seeded noise.
        /// Guarantees vetoed intents (score &lt;= -500) have strictly 0 probability.
        /// </summary>
        public static TacticalIntent SelectIntentSoftmax(in UtilityScoreBreakdown scores, float temperature, int seed, out float chosenScore)
        {
            float temp = SimMath.Clamp(SimMath.Sanitize(temperature), 0.08f, 1.5f);
            float maxScore = -1000f;
            TacticalIntent bestIntent = TacticalIntent.HoldAndEngage;

            for (int i = 0; i < 8; i++)
            {
                TacticalIntent it = (TacticalIntent)i;
                float s = scores.Get(it);
                if (!float.IsNaN(s) && !float.IsInfinity(s) && s > maxScore)
                {
                    maxScore = s;
                    bestIntent = it;
                }
            }

            if (temp <= 0.09f)
            {
                chosenScore = maxScore;
                return bestIntent;
            }

            float sumW = 0f;
            float w0 = 0f, w1 = 0f, w2 = 0f, w3 = 0f, w4 = 0f, w5 = 0f, w6 = 0f, w7 = 0f;
            for (int i = 0; i < 8; i++)
            {
                float s = scores.Get((TacticalIntent)i);
                if (float.IsNaN(s) || float.IsInfinity(s) || s <= -500f || (maxScore - s) > 0.95f) continue; // Ignore vetoed & far-inferior options
                float w = (float)Math.Exp((s - maxScore) / temp);
                if (float.IsNaN(w) || float.IsInfinity(w) || w <= 0f) continue;
                sumW += w;
                switch (i)
                {
                    case 0: w0 = w; break;
                    case 1: w1 = w; break;
                    case 2: w2 = w; break;
                    case 3: w3 = w; break;
                    case 4: w4 = w; break;
                    case 5: w5 = w; break;
                    case 6: w6 = w; break;
                    case 7: w7 = w; break;
                }
            }

            if (float.IsNaN(sumW) || float.IsInfinity(sumW) || sumW <= 1e-6f)
            {
                chosenScore = maxScore;
                return bestIntent;
            }

            float u = (Hash(seed, 0x51F7D239u) & 0xFFFFu) / 65536f;
            float target = u * sumW;
            float acc = 0f;
            for (int i = 0; i < 8; i++)
            {
                float w = i == 0 ? w0 : (i == 1 ? w1 : (i == 2 ? w2 : (i == 3 ? w3 : (i == 4 ? w4 : (i == 5 ? w5 : (i == 6 ? w6 : w7))))));
                if (w <= 0f) continue;
                acc += w;
                if (target <= acc)
                {
                    TacticalIntent picked = (TacticalIntent)i;
                    chosenScore = scores.Get(picked);
                    return picked;
                }
            }

            chosenScore = maxScore;
            return bestIntent;
        }

        /// <summary>
        /// Full Utility AI evaluation with dynamic character evolution, softmax diversity, and commitment hysteresis (3-6s hold).
        /// </summary>
        public static SituationalDecision EvaluateSituationWithCommitment(
            in BotTraits baseTraits,
            WitnessMemory memory,
            in SoldierSkillProfile skills,
            ref IntentCommitmentState commitment,
            in SituationInput sit,
            float nowSec,
            int stableSeed,
            bool useSoftmax = true)
        {
            nowSec = SimMath.Sanitize(nowSec);
            BotTraits effTraits = memory != null ? memory.ResolveEffectiveTraits(in baseTraits) : baseTraits;
            BotArchetype effArch = effTraits.Archetype;
            bool neverSurrender = (memory != null && memory.NeverSurrender)
                || effArch == BotArchetype.Fanatic
                || (memory != null && memory.WitnessedPowExecution && memory.VengeanceRage >= 0.72f);
            float rage = memory != null ? memory.VengeanceRage : 0f;

            ScoreIntents(in effTraits, memory, in sit, in skills, out UtilityScoreBreakdown scores, out bool emergency);

            // Softmax temperature: disciplined veterans are sharper (0.18), rookies/impulsives show wider variance (0.32)
            float temp = useSoftmax ? SimMath.Lerp(0.32f, 0.18f, effTraits.Discipline) : 0.05f;
            int timeBucket = (int)Math.Min(1e7f, Math.Max(0f, nowSec) * 0.15f);
            TacticalIntent candidate = SelectIntentSoftmax(in scores, temp, stableSeed ^ unchecked(timeBucket * 265443576), out float candScore);

            // Intent Commitment & Strong Hysteresis (3.5-6.0s commitment hold prevents oscillation & raises order completion!)
            float peakScore = SimMath.Sanitize(scores.Get(TacticalIntent.HoldAndEngage), -999f);
            for (int i = 1; i < 8; i++)
            {
                float sc = scores.Get((TacticalIntent)i);
                if (!float.IsNaN(sc) && !float.IsInfinity(sc) && sc > peakScore) peakScore = sc;
            }

            TacticalIntent chosen = candidate;
            float chosenScore = candScore;
            float holdDuration = SimMath.Lerp(3.5f, 6.0f, effTraits.Discipline);

            if (commitment.HasCommitted && !emergency)
            {
                float curScore = scores.Get(commitment.CommittedIntent);
                bool curStillValid = curScore > -500f;
                if (curStillValid)
                {
                    bool inHoldWindow = nowSec < commitment.MinHoldUntilSec;
                    float switchMargin = inHoldWindow
                        ? SimMath.Lerp(0.62f, 0.92f, effTraits.Discipline)
                        : SimMath.Lerp(0.24f, 0.34f, effTraits.Discipline);
                    float baselineToBeat = inHoldWindow
                        ? Math.Max(curScore, commitment.CommittedPeakScore)
                        : curScore;

                    if (candidate == commitment.CommittedIntent || candScore < baselineToBeat + switchMargin)
                    {
                        chosen = commitment.CommittedIntent;
                        chosenScore = curScore;
                    }
                    else
                    {
                        commitment.CommittedIntent = chosen;
                        commitment.CommittedAtSec = nowSec;
                        commitment.MinHoldUntilSec = nowSec + holdDuration;
                        commitment.CommittedScore = chosenScore;
                        commitment.CommittedPeakScore = peakScore;
                    }
                }
                else
                {
                    commitment.CommittedIntent = chosen;
                    commitment.CommittedAtSec = nowSec;
                    commitment.MinHoldUntilSec = nowSec + holdDuration;
                    commitment.CommittedScore = chosenScore;
                    commitment.CommittedPeakScore = peakScore;
                }
            }
            else
            {
                commitment.HasCommitted = true;
                commitment.CommittedIntent = chosen;
                commitment.CommittedAtSec = nowSec;
                commitment.MinHoldUntilSec = nowSec + holdDuration;
                commitment.CommittedScore = chosenScore;
                commitment.CommittedPeakScore = peakScore;
            }

            return BuildDecisionFromIntent(chosen, in effTraits, in skills, in sit, neverSurrender, rage);
        }

        private static SituationalDecision BuildDecisionFromIntent(
            TacticalIntent intent,
            in BotTraits effTraits,
            in SoldierSkillProfile skills,
            in SituationInput sit,
            bool neverSurrender,
            float rage)
        {
            BotArchetype effArch = effTraits.Archetype;
            bool roomGrenadeHabit = sit.HasGrenades && sit.NearestEnemyDist >= 6f && sit.NearestEnemyDist <= 24f
                && (sit.InCloseQuarters ? (skills.RoomEntryGrenadePropensity >= 0.35f || effTraits.Aggression > 0.70f) : effTraits.Aggression > 0.72f);

            switch (intent)
            {
                case TacticalIntent.FightToTheDeath:
                    return new SituationalDecision
                    {
                        Intent = TacticalIntent.FightToTheDeath,
                        EffectiveArchetype = effArch,
                        Emotion = BotEmotion.Rage,
                        RefuseSurrender = true,
                        WantThrowGrenade = sit.HasGrenades && sit.NearestEnemyDist >= 5f && sit.NearestEnemyDist <= 28f,
                        SpeedMult = 1.14f,
                        AggressionBoost = 0.45f + rage * 0.35f,
                        Reason = effArch == BotArchetype.Fanatic ? "fanatic_last_stand" : "vengeful_last_stand"
                    };

                case TacticalIntent.ConsiderSurrender:
                    return new SituationalDecision
                    {
                        Intent = TacticalIntent.ConsiderSurrender,
                        EffectiveArchetype = effArch,
                        Emotion = effTraits.Deception >= 0.70f ? BotEmotion.DeceptiveCalm : BotEmotion.Despair,
                        RefuseSurrender = false,
                        WantThrowGrenade = false,
                        SpeedMult = 0.85f,
                        AggressionBoost = -0.35f,
                        Reason = effTraits.Deception >= 0.70f ? "deceptive_surrender_setup" : "cornered_low_morale"
                    };

                case TacticalIntent.TacticalWithdraw:
                    return new SituationalDecision
                    {
                        Intent = TacticalIntent.TacticalWithdraw,
                        EffectiveArchetype = effArch,
                        Emotion = effTraits.Courage < 0.40f ? BotEmotion.Panic : BotEmotion.Fear,
                        RefuseSurrender = false,
                        WantThrowGrenade = sit.HasGrenades && sit.NearestEnemyDist < 20f && effTraits.Discipline > 0.55f,
                        SpeedMult = 1.15f,
                        AggressionBoost = -0.22f,
                        Reason = sit.Unarmed ? "unarmed_withdraw" : (sit.OutOfAmmo ? "reload_withdraw" : "tactical_withdraw")
                    };

                case TacticalIntent.AggressivePush:
                case TacticalIntent.FlankAndEnvelope:
                {
                    float pushSpeed = (effArch == BotArchetype.Fanatic || effArch == BotArchetype.Vengeful) ? 1.18f : 1.12f;
                    return new SituationalDecision
                    {
                        Intent = intent,
                        EffectiveArchetype = effArch,
                        Emotion = (effArch == BotArchetype.Vengeful || effArch == BotArchetype.Fanatic) ? BotEmotion.Rage : BotEmotion.Adrenaline,
                        RefuseSurrender = neverSurrender,
                        WantThrowGrenade = roomGrenadeHabit,
                        SpeedMult = pushSpeed,
                        AggressionBoost = 0.28f + rage * 0.22f + (effArch == BotArchetype.Fanatic ? 0.12f : 0f),
                        Reason = intent == TacticalIntent.AggressivePush ? "utility_cqb_push" : "utility_flank"
                    };
                }

                case TacticalIntent.AmbushCorner:
                    return new SituationalDecision
                    {
                        Intent = TacticalIntent.AmbushCorner,
                        EffectiveArchetype = effArch,
                        Emotion = BotEmotion.Focused,
                        RefuseSurrender = neverSurrender,
                        WantThrowGrenade = sit.HasGrenades && sit.NearestEnemyDist >= 7f && sit.NearestEnemyDist <= 16f && sit.NearbyEnemies >= 2,
                        SpeedMult = 0.85f,
                        AggressionBoost = 0.08f,
                        Reason = "utility_ambush_corner"
                    };

                case TacticalIntent.SuppressForSquad:
                    return new SituationalDecision
                    {
                        Intent = TacticalIntent.SuppressForSquad,
                        EffectiveArchetype = effArch,
                        Emotion = BotEmotion.Focused,
                        RefuseSurrender = neverSurrender,
                        WantThrowGrenade = false,
                        SpeedMult = 0.95f,
                        AggressionBoost = 0.12f,
                        Reason = "utility_suppress_squad"
                    };

                default:
                {
                    BotEmotion fallbackEmotion = sit.Suppression > 0.55f
                        ? (effTraits.Courage < 0.45f ? BotEmotion.Fear : BotEmotion.Adrenaline)
                        : (sit.NearbyEnemies > 0 ? BotEmotion.Focused : BotEmotion.Calm);
                    float fallbackSpeed = (effArch == BotArchetype.Aggressive || effArch == BotArchetype.Fanatic) ? 1.07f
                        : ((effArch == BotArchetype.Cautious || effArch == BotArchetype.Coward) && sit.Suppression > 0.25f ? 0.92f : 1.0f);
                    float fallbackAggro = rage * 0.25f + (effTraits.Aggression - 0.55f) * 0.22f;
                    return new SituationalDecision
                    {
                        Intent = TacticalIntent.HoldAndEngage,
                        EffectiveArchetype = effArch,
                        Emotion = fallbackEmotion,
                        RefuseSurrender = neverSurrender,
                        WantThrowGrenade = false,
                        SpeedMult = fallbackSpeed,
                        AggressionBoost = fallbackAggro,
                        Reason = "utility_hold_engage"
                    };
                }
            }
        }

        private static bool CautionThresholdCheck(this SituationInput sit, in BotTraits traits)
        {
            return traits.Caution > 0.65f || traits.SelfPreservation > 0.78f;
        }

        private static readonly string[] IntentShortLabels =
        {
            "Hold", "Push", "Flank", "Withdraw", "Ambush", "Supp", "LastStand", "Yield"
        };

        /// <summary>
        /// Computes normalized Shannon diversity [0..1], intent switches/min/bot, and top-4 intent shares
        /// for AI_TEST_LAB reporting and unit verification of Utility AI variety.
        /// </summary>
        public static void ComputeIntentDiversityMetrics(
            int[] intentCounts,
            int totalSwitches,
            int activeSoldiers,
            float simDurationSec,
            out float shannonDiversity01,
            out float switchesPerMinPerBot,
            out string topDistributionSummary)
        {
            shannonDiversity01 = 0f;
            switchesPerMinPerBot = 0f;
            topDistributionSummary = "none";
            if (intentCounts == null || intentCounts.Length == 0) return;

            long total = 0;
            int countLen = Math.Min(8, intentCounts.Length);
            for (int i = 0; i < countLen; i++)
            {
                if (intentCounts[i] > 0) total += intentCounts[i];
            }
            if (total <= 0) return;

            double entropy = 0.0;
            for (int i = 0; i < countLen; i++)
            {
                int c = intentCounts[i];
                if (c <= 0) continue;
                double p = c / (double)total;
                entropy -= p * Math.Log(p);
            }
            double maxEntropy = Math.Log(8.0);
            shannonDiversity01 = SimMath.Clamp01((float)(entropy / maxEntropy));

            float bots = Math.Max(1, activeSoldiers);
            float mins = Math.Max(0.05f, SimMath.Sanitize(simDurationSec) / 60f);
            switchesPerMinPerBot = Math.Max(0f, totalSwitches) / (bots * mins);

            // Rank top 4 non-zero intents without LINQ allocations
            int[] order = { 0, 1, 2, 3, 4, 5, 6, 7 };
            for (int i = 0; i < countLen - 1; i++)
            {
                for (int j = i + 1; j < countLen; j++)
                {
                    if (intentCounts[order[j]] > intentCounts[order[i]])
                    {
                        int tmp = order[i];
                        order[i] = order[j];
                        order[j] = tmp;
                    }
                }
            }

            var sb = new System.Text.StringBuilder(64);
            int shown = 0;
            for (int i = 0; i < countLen && shown < 4; i++)
            {
                int idx = order[i];
                int c = intentCounts[idx];
                if (c <= 0) break;
                int pct = (int)Math.Round(100.0 * c / total);
                if (shown > 0) sb.Append(' ');
                sb.Append(IntentShortLabels[idx]).Append(':').Append(pct).Append('%');
                shown++;
            }
            topDistributionSummary = sb.Length > 0 ? sb.ToString() : "none";
        }
    }
}
