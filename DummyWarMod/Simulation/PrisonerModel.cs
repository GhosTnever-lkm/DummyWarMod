using System;

namespace DummyWarMod.Simulation
{
    public enum PrisonerCommand
    {
        None = 0,
        FollowEscort = 1,
        KneelDown = 2,
        LieProne = 3,
        HoldHere = 4,
        MarchToRearPowPoint = 5,
        Released = 6
    }

    public enum PowAction
    {
        None = 0,
        Follow = 1,
        Kneel = 2,
        Prone = 3,
        Disarm = 4,
        ToRear = 5,
        Release = 6,
        Interrogate = 7,
        BindHands = 8,
        BandagePrisoner = 9,
        GroupAllKneel = 10,
        GroupAllFollow = 11
    }

    public enum SurrenderDemandKind
    {
        Standard = 0,     // "Сдавайся!" (pressure +1)
        DropWeapon = 1,   // "Брось оружие!" (faster vs aiming armed enemy, carries snap-fire risk)
        WarningShot = 2,  // Warning shot in air (high pressure + suppression, loud 52m noise)
        PromiseMercy = 3  // "Обещаю не стрелять" (raises mercy trust, cuts perfidy risk)
    }

    public enum SurrenderFeedbackKind
    {
        None = 0,
        Refused = 1,
        Hesitating = 2,
        RaisingHands = 3
    }

    public struct SurrenderDemandEffect
    {
        public float DemandWeight;
        public float SuppressionShock;
        public float ScoreBonus;
        public float SnapFireRisk01;
        public float MercyTrustBonus;
        public float PerfidyChanceReduction01;
        public float NoiseAlertRadiusM;
        public int EscalationLevel; // 1 = Soft, 2 = Firm, 3 = Harsh
    }

    public struct InterrogationResult
    {
        public bool Succeeded;
        public int MaxEnemiesRevealed;
        public float RevealDurationSec;
        public string Reason;
    }

    public enum PerfidyState
    {
        None = 0,             // Genuine compliant prisoner
        FakingSurrender = 1,  // Hands up, secretly waiting for captor to turn away / reload!
        AmbushTriggered = 2,  // Snapped out of surrender, drawing concealed sidearm / rushing dropped rifle!
        FoiledByDisarm = 3    // Captor confiscated all concealed weapons via [4] Disarm!
    }

    public enum FakePowWindowStatus
    {
        Locked = 0,   // Bound, disarmed without nearby weapon, or overwhelmed by armed guards
        Waiting = 1,  // Inside window, waiting for captor to drop guard / turn away
        Ready = 2,    // Valid opening inside active ambush window
        Expired = 3   // Faked past FakePowMaxWindowSec without opening -> convert to genuine compliance
    }

    public enum SurrenderPhase
    {
        None = 0,
        Hesitating = 1,        // Weapon lowered under aim/demand, shaking & deciding whether to drop or snap-fire
        DroppingWeapon = 2,    // Actively tossing rifle aside & raising empty hands
        HandsUpCompliant = 3,  // Standing with hands raised facing captor
        KneelingCompliant = 4, // On knees, hands behind head
        DuckingCrossfire = 5,  // Flinching/kneeling/prone under bullets or blasts instead of standing stiffly
        EscortMoving = 6       // Walking/jogging under escort or to rear POW point
    }

    public enum HesitationAction
    {
        KeepHesitating = 0,
        ComplySurrender = 1,
        DesperateSnapFire = 2
    }

    public struct HesitationDecision
    {
        public HesitationAction Action;
        public string Reason;
    }

    public struct PrisonerPosturePlan
    {
        public SurrenderPhase Phase;
        public bool HandsUp;
        public bool HandsBehindHead;
        public bool Kneel;
        public bool Prone;
        public float Crouch01;
        public float Hunch01;
        public float SpeedMult;
        public bool FaceCaptor;
        public bool WantsPleadVoice;
    }

    public struct PerfidyPlanInput
    {
        public BotTraits Traits;
        public bool WitnessedPowExecution;
        public bool HasConcealedSidearmOrGrenade;
        public bool NearbyDroppedWeapon;
        public float InjurySeverity;
        public float Rng01;
    }

    public struct PerfidyAmbushInput
    {
        public float FakeDurationSec;
        public float CaptorDist;
        public float CaptorAimAngleAwayDeg; // 0 = captor aiming right at POW, 180 = captor has back turned!
        public bool CaptorReloadingOrBandaging;
        public bool CaptorAlive;
        public int OtherArmedCaptorAlliesWithin12m;
        public bool HasConcealedWeapon;
        public bool DroppedWeaponWithin5m;
        public bool CompletelyDisarmed;
        public PrisonerCommand CurrentPosture; // Kneeling/prone makes sudden draw significantly harder!
        public bool HandsBound;
        public bool TreatedByCaptor;
    }

    public struct SurrenderInput
    {
        public float Morale;             // 0..100
        public float Suppression;        // 0..1
        public float InjurySeverity;     // 0..1
        public bool OutOfAmmo;
        public bool Unarmed;
        public int NearbyArmedAllies;    // Within 25m
        public int NearbyVisibleEnemies; // Within 30m
        public float NearestEnemyDist;
        public bool DirectDemandShouted; // Player or AI demanded surrender
        public bool AimedAtByEnemy;
        public bool WitnessedPowExecution; // Saw/heard enemy kill a surrendered/captive ally -> NEVER surrenders!
        public float DistrustPenalty;      // 0..1 extra hesitation to surrender
        public float MercyTrustBonus;      // 0..0.4 bonus when enemy spared/released POWs
        public float MatchElapsedSec;      // Seconds since battle started (prevents premature opening-second surrenders)
        public bool CommanderRallyActive;  // Nearby commander shouted "Не сдаваться!" -> steels resolve
        public bool CommissarDeterrenceActive; // Ruthless ally / commissar watching or recently shot deserter -> blocks surrender!
        public bool RecentlyLiberated;     // Just broke out of captivity -> resists immediate passive re-surrender carousel!
        public BotArchetype Archetype;     // Soldier's character heavily influences willingness to surrender
        public bool IsFlashedOrConcussed;  // Blinded by Zarya-2 flashbang or blast concussed -> sharp surrender boost
        public int NearbySurrenderedAllies;// Domino collapse: teammates nearby already dropped weapons
        public int DirectDemandCount;      // Escalating psychological pressure on repeated Y shouts (1, 2, 3+)
        public bool Surrounded;            // Enemies closing from multiple angles / point-blank encirclement
        public bool InActiveFirefight;     // Actively exchanging fire / just hit (<2.5s) -> blocks sudden mid-burst surrender!
        public float PersonalSurrenderChance; // Optional per-soldier willingness [0.15..1.35] from BotTraits (0 = use archetype default)
    }

    public struct PrisonerLiberationInput
    {
        public BotArchetype Archetype;
        public PrisonerCommand PowCommand;
        public PerfidyState Perfidy;              // FakingSurrender waits for ambush while captor alive & within 22m
        public bool RecentlySurrenderedWithoutCaptor; // Just surrendered (<4.5s) and no captor neutralized -> allow escort window
        public bool CaptorAlive;
        public bool CaptorIncapacitated;          // Captor downed / unconscious / collapsing
        public float CaptorDist;                  // Distance to captor (> 18m = unguarded)
        public int ActiveGuardsWithin10mWithLos;  // Other active armed enemies within 10m with clear LOS
        public int CloseEnemiesWithin16m;         // Active armed enemies within 16m
        public int NearbyArmedAlliesWithin24m;    // Active armed friendlies within 24m
        public float NearestEnemyDist;            // Optional distance to closest armed enemy (0 = infer from CloseEnemiesWithin16m)
        public float UnguardedSeconds;            // Seconds since captor neutralized or left unguarded
        public bool HasLooseWeaponWithin10m;      // Dropped weapon nearby to scramble for
        public bool HasConcealedWeapon;           // Unconfiscated sidearm or grenade
        public float InjurySeverity;              // 0..1 (>= 0.85 prevents active breakout)
        public bool WitnessedPowExecution;        // Witnessed POW execution -> Vengeful breakout resolve
        public bool HandsBound;                   // Bound wrists -> CANNOT break free or grab weapons!
        public bool TreatedByCaptor;              // Bandaged by captor -> lower urge to flee/break out
    }

    public struct PrisonerLiberationDecision
    {
        public bool ShouldLiberate;
        public bool ScrambleForWeapon;
        public float RestoredMorale;
        public bool ShoutCombatCry;
        public string Reason;
    }

    public enum AllySurrenderReactionKind
    {
        None = 0,
        ShoutStop = 1,
        ExecuteDeserter = 2
    }

    public struct AllySurrenderReactionInput
    {
        public BotTraits WitnessTraits;
        public bool WitnessIsCommander;
        public bool WitnessWitnessedPowExecution; // Witness acts as Vengeful
        public bool WitnessArmedWithAmmo;
        public bool WitnessHasLineOfSight;
        public bool WitnessIsPlayerControlled;
        public float DistanceMeters;
        public int SquadAliveCount;
        public float TimeSinceTeamDeserterExecSec;
        public float Rng01;
    }

    public struct AllySurrenderReactionDecision
    {
        public AllySurrenderReactionKind Kind;
        public float ExecutionChanceUsed;
        public bool BoostNearbyResolve;
        public string Reason;
    }

    public struct SurrenderDecision
    {
        public bool ShouldSurrender;
        public float SurrenderScore; // >= 1.0 triggers surrender
        public string Reason;
    }

    /// <summary>
    /// Pure simulation model for realistic battlefield surrender, POW execution deterrence,
    /// prisoner capture, escort compliance, kneeling/prone postures, full disarmament,
    /// AND deceptive FAKE SURRENDER / PERFIDY ambushes with clear counterplay!
    /// </summary>
    public static class PrisonerModel
    {
        public const float PostLiberationSurrenderCooldownSec = 14.0f;
        public const float EscortHeavyCombatLeashM = 28.0f;
        public const float EscortHeavyCombatGraceSec = 4.5f;
        public const float FakePowMaxWindowSec = 28.0f;

        /// <summary>Anti-carousel check: prevents a recently liberated soldier from immediately passively re-surrendering.</summary>
        public static bool IsInResurrenderCooldown(float secondsSinceLiberation, bool directDemandShouted, bool unarmedOrDry, float morale)
        {
            if (float.IsNaN(secondsSinceLiberation) || float.IsInfinity(secondsSinceLiberation)) return false;
            if (secondsSinceLiberation < 0f || secondsSinceLiberation >= PostLiberationSurrenderCooldownSec) return false;
            float mor = (float.IsNaN(morale) || float.IsInfinity(morale)) ? 50f : SimMath.Clamp(morale, 0f, 100f);
            if (directDemandShouted && unarmedOrDry && secondsSinceLiberation >= 6.0f) return false;
            if (unarmedOrDry && mor < 10f && secondsSinceLiberation >= 9.0f) return false;
            return true;
        }

        /// <summary>Prioritizes active escort compliance over premature liberation during dense crossfire.</summary>
        public static bool ShouldHoldEscortInHeavyCombat(PrisonerCommand cmd, bool captorAlive, bool captorIncapacitated, float captorDist, int closeEnemiesWithin16m, bool handsBound, PerfidyState perfidy, float unguardedSeconds)
        {
            if (cmd != PrisonerCommand.FollowEscort && cmd != PrisonerCommand.MarchToRearPowPoint) return false;
            if (!captorAlive || captorIncapacitated) return false;
            if (handsBound) return true;
            float dist = (float.IsNaN(captorDist) || float.IsInfinity(captorDist) || captorDist < 0f) ? EscortHeavyCombatLeashM + 1f : captorDist;
            float unguarded = (float.IsNaN(unguardedSeconds) || float.IsInfinity(unguardedSeconds) || unguardedSeconds < 0f) ? 0f : unguardedSeconds;
            if (perfidy == PerfidyState.FakingSurrender && dist <= 22f) return true;
            return closeEnemiesWithin16m >= 2 && dist <= EscortHeavyCombatLeashM && unguarded < EscortHeavyCombatGraceSec;
        }

        /// <summary>Returns a bounded deterministic status for a FakePOW perfidy ambush window.</summary>
        public static FakePowWindowStatus EvaluateFakePowAmbushWindow(in PerfidyAmbushInput input)
        {
            if (input.HandsBound) return FakePowWindowStatus.Locked;
            bool hasMeans = (!input.CompletelyDisarmed && input.HasConcealedWeapon) || input.DroppedWeaponWithin5m;
            if (!hasMeans || input.OtherArmedCaptorAlliesWithin12m >= 3) return FakePowWindowStatus.Locked;
            if (float.IsNaN(input.FakeDurationSec) || float.IsInfinity(input.FakeDurationSec) || input.FakeDurationSec < 0f) return FakePowWindowStatus.Waiting;
            if (input.FakeDurationSec > FakePowMaxWindowSec) return FakePowWindowStatus.Expired;
            float minWait = input.CurrentPosture == PrisonerCommand.LieProne ? 4.4f : (input.CurrentPosture == PrisonerCommand.KneelDown ? 3.0f : 1.8f);
            if (input.TreatedByCaptor) minWait += 4.0f;
            if (input.FakeDurationSec < minWait) return FakePowWindowStatus.Waiting;
            return ShouldTriggerFakeSurrenderAmbush(in input) ? FakePowWindowStatus.Ready : FakePowWindowStatus.Waiting;
        }

        /// <summary>
        /// Computes each individual soldier's personal surrender willingness factor [0.22 .. 1.30]
        /// from their unique BotTraits (Archetype, Courage, SelfPreservation, BaseTrust).
        /// </summary>
        public static float ComputePersonalSurrenderChance(in BotTraits traits)
        {
            float baseWillingness;
            switch (traits.Archetype)
            {
                case BotArchetype.Coward: baseWillingness = 1.12f; break;
                case BotArchetype.Rookie: baseWillingness = 0.98f; break;
                case BotArchetype.Cautious: baseWillingness = 0.88f; break;
                case BotArchetype.MedicHeart: baseWillingness = 0.92f; break;
                case BotArchetype.Deceiver: baseWillingness = 0.82f; break;
                case BotArchetype.Disciplined: baseWillingness = 0.68f; break;
                case BotArchetype.Stoic: baseWillingness = 0.50f; break;
                case BotArchetype.Aggressive: baseWillingness = 0.46f; break;
                case BotArchetype.Vengeful: baseWillingness = 0.34f; break;
                case BotArchetype.Fanatic: baseWillingness = 0.26f; break;
                default: baseWillingness = 0.72f; break;
            }

            float selfPres = SimMath.Clamp(traits.SelfPreservation, 0.15f, 1.0f);
            float courage = SimMath.Clamp(traits.Courage, 0.15f, 1.0f);
            float trust = SimMath.Clamp(traits.BaseTrust, 0.20f, 1.0f);
            float traitDelta = (selfPres - 0.5f) * 0.28f + (trust - 0.5f) * 0.22f - (courage - 0.5f) * 0.28f;
            return SimMath.Clamp(baseWillingness + traitDelta, 0.22f, 1.30f);
        }

        /// <summary>
        /// Computes personality-specific surrender multiplier after witnessing a POW death:
        /// reduces surrender chance proportionally instead of a 100% permanent hard lock!
        /// </summary>
        public static float ComputeWitnessExecutionMultiplier(BotArchetype archetype)
        {
            switch (archetype)
            {
                case BotArchetype.Fanatic:
                case BotArchetype.Vengeful:
                    return 0.28f; // -72% surrender willingness
                case BotArchetype.Stoic:
                case BotArchetype.Aggressive:
                    return 0.44f; // -56% surrender willingness
                case BotArchetype.Disciplined:
                case BotArchetype.Deceiver:
                    return 0.56f; // -44% surrender willingness
                case BotArchetype.Cautious:
                case BotArchetype.MedicHeart:
                    return 0.66f; // -34% surrender willingness
                case BotArchetype.Rookie:
                case BotArchetype.Coward:
                default:
                    return 0.72f; // -28% surrender willingness (still can break if hopeless!)
            }
        }

        public static SurrenderDecision EvaluateSurrender(in SurrenderInput input)
        {
            // Ruthless ally / commissar deterrence actively blocks surrender!
            if (input.CommissarDeterrenceActive)
            {
                return new SurrenderDecision
                {
                    ShouldSurrender = false,
                    SurrenderScore = 0.05f,
                    Reason = "commissar_deterrence"
                };
            }

            // Soldier who just broke free from captivity won't immediately passively surrender in a loop
            if (input.RecentlyLiberated && !input.DirectDemandShouted)
            {
                return new SurrenderDecision
                {
                    ShouldSurrender = false,
                    SurrenderScore = 0.05f,
                    Reason = "post_liberation_resolve"
                };
            }

            // NEVER suddenly throw hands up mid-firefight while bullets are actively flying in a gunfight!
            if (input.InActiveFirefight && !input.DirectDemandShouted && !input.IsFlashedOrConcussed && !input.Unarmed)
            {
                return new SurrenderDecision
                {
                    ShouldSurrender = false,
                    SurrenderScore = 0.08f,
                    Reason = "active_firefight_no_instant_surrender"
                };
            }

            if (input.NearbyVisibleEnemies <= 0
                || float.IsNaN(input.NearestEnemyDist) || float.IsInfinity(input.NearestEnemyDist)
                || input.NearestEnemyDist < 0f || input.NearestEnemyDist > 30f)
            {
                return new SurrenderDecision { ShouldSurrender = false, SurrenderScore = 0f, Reason = "no_close_enemy" };
            }

            float morale = (float.IsNaN(input.Morale) || float.IsInfinity(input.Morale)) ? 50f : input.Morale;
            float supp = (float.IsNaN(input.Suppression) || float.IsInfinity(input.Suppression)) ? 0f : SimMath.Clamp01(input.Suppression);
            float inj = (float.IsNaN(input.InjurySeverity) || float.IsInfinity(input.InjurySeverity)) ? 0f : SimMath.Clamp01(input.InjurySeverity);
            float matchElapsed = (float.IsNaN(input.MatchElapsedSec) || float.IsInfinity(input.MatchElapsedSec)) ? 0f : input.MatchElapsedSec;

            // Opening-phase combat discipline: armed soldiers don't throw hands up in the first 22s of a battle
            // unless directly demanded by the player, flashed/concussed, or completely unarmed!
            if (matchElapsed > 0f && matchElapsed < 22f && !input.DirectDemandShouted && !input.Unarmed && !input.IsFlashedOrConcussed)
            {
                return new SurrenderDecision { ShouldSurrender = false, SurrenderScore = 0.05f, Reason = "early_battle_resolve" };
            }

            // Commander rally shout ("Не сдаваться!") keeps armed soldiers fighting!
            if (input.CommanderRallyActive && !input.Unarmed && !input.DirectDemandShouted && !input.IsFlashedOrConcussed && morale > 8f)
            {
                return new SurrenderDecision { ShouldSurrender = false, SurrenderScore = 0.12f, Reason = "commander_rally_active" };
            }

            // Fanatics & vengeful veterans refuse passive surrender while armed and conscious
            if ((input.Archetype == BotArchetype.Fanatic || input.Archetype == BotArchetype.Vengeful)
                && !input.Unarmed && !input.OutOfAmmo && !input.DirectDemandShouted)
            {
                return new SurrenderDecision { ShouldSurrender = false, SurrenderScore = 0.05f, Reason = "fanatic_refusal" };
            }

            // Strong squad presence prevents premature mass surrender: an armed soldier with ammo inside an active
            // fireteam of 3+ armed buddies retreats/cowers instead of throwing hands up mid-firefight!
            bool dominoCollapse = input.NearbySurrenderedAllies >= 2
                && (input.Archetype == BotArchetype.Coward || input.Archetype == BotArchetype.Rookie || input.Archetype == BotArchetype.Cautious);
            if (input.NearbyArmedAllies >= 3 && !input.Unarmed && !input.OutOfAmmo && !input.DirectDemandShouted && !dominoCollapse)
            {
                return new SurrenderDecision { ShouldSurrender = false, SurrenderScore = 0.08f, Reason = "squad_still_intact" };
            }
            if (input.NearbyArmedAllies >= 2 && morale > 10f && !input.Unarmed && !input.IsFlashedOrConcussed && !dominoCollapse)
            {
                return new SurrenderDecision { ShouldSurrender = false, SurrenderScore = 0.10f, Reason = "allies_present" };
            }
            if (input.NearbyArmedAllies >= 1 && !input.Unarmed && !input.OutOfAmmo && !input.DirectDemandShouted && !input.IsFlashedOrConcussed && !dominoCollapse && morale > 18f)
            {
                return new SurrenderDecision { ShouldSurrender = false, SurrenderScore = 0.18f, Reason = "buddy_still_fighting" };
            }

            float score = 0f;
            if (morale < 28f)
            {
                score += SimMath.Clamp01((28f - morale) / 26f) * 0.68f;
            }
            score += supp * 0.24f;
            if (input.Unarmed) score += 0.66f;
            else if (input.OutOfAmmo) score += 0.44f;

            if (inj > 0.35f && inj < 0.85f)
            {
                score += 0.20f;
            }

            if (input.IsFlashedOrConcussed)
            {
                score += 0.42f;
            }
            if (input.NearbySurrenderedAllies > 0)
            {
                score += Math.Min(2, input.NearbySurrenderedAllies) * 0.18f;
            }
            if (input.Surrounded)
            {
                score += 0.24f;
            }

            if (input.NearbyArmedAllies == 0) score += 0.26f;
            else if (!input.DirectDemandShouted && !input.Unarmed) score -= Math.Min(2, input.NearbyArmedAllies) * 0.26f;
            if (input.NearestEnemyDist < 12f) score += 0.20f;
            if (input.NearbyVisibleEnemies >= 2) score += 0.18f;
            if (input.NearbyVisibleEnemies >= 4 && input.NearbyArmedAllies == 0) score += 0.18f;
            if (input.AimedAtByEnemy) score += 0.22f;
            if (input.DirectDemandShouted)
            {
                score += 0.56f;
                if (input.DirectDemandCount >= 2)
                {
                    score += Math.Min(2, input.DirectDemandCount - 1) * 0.20f;
                }
            }

            // Personality modifier
            switch (input.Archetype)
            {
                case BotArchetype.Coward: score += 0.14f; break;
                case BotArchetype.Rookie: score += 0.06f; break;
                case BotArchetype.Stoic: score -= 0.24f; break;
                case BotArchetype.Aggressive: score -= 0.20f; break;
                case BotArchetype.Fanatic: score -= 0.45f; break;
                case BotArchetype.Vengeful: score -= 0.35f; break;
            }

            if (!float.IsNaN(input.MercyTrustBonus) && !float.IsInfinity(input.MercyTrustBonus) && input.MercyTrustBonus > 0f)
            {
                score += SimMath.Clamp(input.MercyTrustBonus, 0f, 0.35f);
            }

            // Individual personal willingness multiplier (gives every soldier a unique surrender percentage!)
            if (!float.IsNaN(input.PersonalSurrenderChance) && !float.IsInfinity(input.PersonalSurrenderChance) && input.PersonalSurrenderChance > 0f)
            {
                float personalMult = SimMath.Clamp(input.PersonalSurrenderChance, 0.22f, 1.30f);
                score *= (0.45f + 0.65f * personalMult);
            }

            // Witnessing a POW execution reduces surrender probability proportionally by personality (NOT 100% hard-locked!)
            if (input.WitnessedPowExecution)
            {
                score *= ComputeWitnessExecutionMultiplier(input.Archetype);
            }
            else if (!float.IsNaN(input.DistrustPenalty) && !float.IsInfinity(input.DistrustPenalty) && input.DistrustPenalty > 0f)
            {
                score *= (1f - SimMath.Clamp(input.DistrustPenalty, 0f, 0.80f));
            }

            if (morale > 45f && !input.Unarmed && !input.OutOfAmmo && !input.DirectDemandShouted)
            {
                score *= 0.18f;
            }

            // High threshold (1.72) for passive armed surrender so bots surrender RARELY on their own,
            // while unarmed / dry / directly-demanded soldiers surrender at >= 1.00!
            float threshold = (!input.Unarmed && !input.OutOfAmmo && !input.DirectDemandShouted) ? 1.72f : 1.0f;
            bool surrender = score >= threshold;
            string reason = !surrender
                ? (input.WitnessedPowExecution ? "witnessed_pow_execution_reduced" : "score_below_threshold")
                : (input.DirectDemandShouted ? "demanded_surrender"
                    : (input.Unarmed || input.OutOfAmmo ? "disarmed_isolated" : "morale_broken"));

            return new SurrenderDecision
            {
                ShouldSurrender = surrender,
                SurrenderScore = score,
                Reason = reason
            };
        }

        /// <summary>
        /// Decides at the moment of surrender whether a cunning/fanatic bot is secretly FAKING surrender
        /// to conceal a pistol/grenade or grab a nearby rifle when the captor lowers their guard!
        /// </summary>
        public static bool ShouldPlanFakeSurrender(in PerfidyPlanInput input)
        {
            if (input.InjurySeverity >= 0.72f) return false; // Too badly wounded to pull off an ambush
            if (!input.HasConcealedSidearmOrGrenade && !input.NearbyDroppedWeapon) return false;
            if (input.Traits.Archetype == BotArchetype.Coward
                || input.Traits.Archetype == BotArchetype.Rookie
                || input.Traits.Archetype == BotArchetype.MedicHeart)
                return false;

            float prob = 0f;
            if (input.Traits.Archetype == BotArchetype.Deceiver)
                prob = 0.68f;
            else if (input.Traits.Archetype == BotArchetype.Fanatic)
                prob = 0.45f;
            else if (input.Traits.Deception >= 0.45f)
                prob = (input.Traits.Deception - 0.35f) * 0.45f;
            else
                prob = input.Traits.Deception * 0.14f; // Rare surprise (~2-5%) from standard soldiers

            if (input.HasConcealedSidearmOrGrenade && prob > 0.15f) prob += 0.08f;
            if (input.WitnessedPowExecution) prob += 0.18f;
            prob = SimMath.Clamp(prob, 0f, 0.85f);

            return input.Rng01 < prob;
        }

        /// <summary>
        /// Evaluates tactical surrender dialogue options on Y:
        /// Standard ("Сдавайся!"), DropWeapon ("Брось оружие!"), WarningShot, and PromiseMercy ("Обещаю не стрелять").
        /// </summary>
        public static SurrenderDemandEffect EvaluateDemandDialogue(
            SurrenderDemandKind kind,
            bool targetArmed,
            bool targetAimingAtPlayer,
            in BotTraits traits,
            int nextDemandCount)
        {
            int count = Math.Max(1, nextDemandCount);
            int esc = count <= 1 ? 1 : (count == 2 ? 2 : 3);

            switch (kind)
            {
                case SurrenderDemandKind.DropWeapon:
                {
                    bool armedRisk = targetArmed && targetAimingAtPlayer;
                    float snapRisk = 0f;
                    if (armedRisk)
                    {
                        switch (traits.Archetype)
                        {
                            case BotArchetype.Fanatic:
                            case BotArchetype.Vengeful: snapRisk = 0.36f; break;
                            case BotArchetype.Aggressive:
                            case BotArchetype.Stoic: snapRisk = 0.24f; break;
                            case BotArchetype.Disciplined:
                            case BotArchetype.Deceiver: snapRisk = 0.14f; break;
                            default: snapRisk = 0.06f; break;
                        }
                    }
                    return new SurrenderDemandEffect
                    {
                        DemandWeight = targetArmed ? 1.65f : 1.15f,
                        SuppressionShock = targetArmed ? 0.36f : 0.20f,
                        ScoreBonus = targetArmed ? 0.24f : 0.08f,
                        SnapFireRisk01 = snapRisk,
                        MercyTrustBonus = 0f,
                        PerfidyChanceReduction01 = 0f,
                        NoiseAlertRadiusM = 20f,
                        EscalationLevel = Math.Max(esc, 2)
                    };
                }

                case SurrenderDemandKind.WarningShot:
                    return new SurrenderDemandEffect
                    {
                        DemandWeight = 2.05f,
                        SuppressionShock = 0.58f,
                        ScoreBonus = 0.36f,
                        SnapFireRisk01 = traits.Archetype == BotArchetype.Fanatic ? 0.16f : 0.05f,
                        MercyTrustBonus = 0f,
                        PerfidyChanceReduction01 = 0.10f,
                        NoiseAlertRadiusM = 54f,
                        EscalationLevel = 3
                    };

                case SurrenderDemandKind.PromiseMercy:
                {
                    float archBonus = (traits.Archetype == BotArchetype.Cautious || traits.Archetype == BotArchetype.Rookie
                        || traits.Archetype == BotArchetype.Coward || traits.Archetype == BotArchetype.MedicHeart)
                        ? 0.22f
                        : (traits.Archetype == BotArchetype.Fanatic ? 0.04f : 0.14f);
                    return new SurrenderDemandEffect
                    {
                        DemandWeight = 1.05f,
                        SuppressionShock = 0.14f,
                        ScoreBonus = archBonus,
                        SnapFireRisk01 = 0f,
                        MercyTrustBonus = 0.18f,
                        PerfidyChanceReduction01 = 0.45f,
                        NoiseAlertRadiusM = 14f,
                        EscalationLevel = 1
                    };
                }

                default: // Standard
                    return new SurrenderDemandEffect
                    {
                        DemandWeight = 1.35f,
                        SuppressionShock = 0.30f,
                        ScoreBonus = 0f,
                        SnapFireRisk01 = 0f,
                        MercyTrustBonus = 0f,
                        PerfidyChanceReduction01 = 0f,
                        NoiseAlertRadiusM = 18f,
                        EscalationLevel = esc
                    };
            }
        }

        /// <summary>
        /// Evaluates prisoner interrogation value:
        /// - Bound / disarmed / bandaged prisoners give much higher quality enemy intel for ATAK minimap &amp; SquadIntel!
        /// - Unbound fanatics can refuse to talk until restrained or treated.
        /// </summary>
        public static InterrogationResult EvaluateInterrogation(
            bool targetWounded,
            bool treatedByCaptor,
            bool handsBound,
            bool completelyDisarmed,
            BotArchetype archetype,
            float mercyTrustBonus)
        {
            float trust = SimMath.Clamp(SimMath.Sanitize(mercyTrustBonus), 0f, 0.45f);
            bool hostileRefusal = (archetype == BotArchetype.Fanatic || archetype == BotArchetype.Vengeful)
                && !handsBound && !treatedByCaptor && trust < 0.15f;
            if (hostileRefusal)
            {
                return new InterrogationResult
                {
                    Succeeded = false,
                    MaxEnemiesRevealed = 0,
                    RevealDurationSec = 0f,
                    Reason = "fanatic_refuses_unbind"
                };
            }

            int revealed = 3;
            float dur = 24f;
            if (treatedByCaptor) { revealed += 3; dur += 14f; }
            else if (targetWounded) { revealed += 1; dur += 4f; }
            if (handsBound) { revealed += 1; dur += 5f; }
            if (completelyDisarmed) { dur += 3f; }
            if (trust >= 0.15f) { revealed += 1; dur += 4f; }
            if (archetype == BotArchetype.Rookie || archetype == BotArchetype.Coward) { revealed += 1; }
            else if (archetype == BotArchetype.Stoic || archetype == BotArchetype.Fanatic) { revealed = Math.Max(2, revealed - 1); }

            return new InterrogationResult
            {
                Succeeded = true,
                MaxEnemiesRevealed = SimMath.Clamp(revealed, 2, 8),
                RevealDurationSec = SimMath.Clamp(dur, 18f, 45f),
                Reason = treatedByCaptor ? "grateful_full_intel" : (handsBound ? "restrained_intel" : "basic_intel")
            };
        }

        /// <summary>
        /// Evaluates whether a faking prisoner sees their opening to betray the captor and grab a weapon!
        /// </summary>
        public static bool ShouldTriggerFakeSurrenderAmbush(in PerfidyAmbushInput input)
        {
            if (input.HandsBound) return false; // Bound wrists completely prevent fake-surrender ambush!

            float minWait = input.CurrentPosture == PrisonerCommand.LieProne
                ? 4.4f
                : (input.CurrentPosture == PrisonerCommand.KneelDown ? 3.0f : 1.8f);
            if (input.TreatedByCaptor) minWait += 4.0f;
            if (float.IsNaN(input.FakeDurationSec) || float.IsInfinity(input.FakeDurationSec) || input.FakeDurationSec < minWait)
                return false; // Wait until captor relaxes (kneeling/prone makes pulling a weapon much slower!)

            // Cannot ambush without a weapon to grab or concealed pistol/grenade!
            bool hasMeans = (!input.CompletelyDisarmed && input.HasConcealedWeapon) || input.DroppedWeaponWithin5m;
            if (!hasMeans) return false;

            float aimAway = (float.IsNaN(input.CaptorAimAngleAwayDeg) || float.IsInfinity(input.CaptorAimAngleAwayDeg))
                ? 0f : input.CaptorAimAngleAwayDeg;

            // Never suicide into 3+ armed guards within 12m, or 2+ guards if captor is dead / still watching
            if (input.OtherArmedCaptorAlliesWithin12m >= 3)
                return false;
            if (input.OtherArmedCaptorAlliesWithin12m >= 2 && (!input.CaptorAlive || aimAway < 45f))
                return false;

            if (!input.CaptorAlive) return true;
            if (float.IsNaN(input.CaptorDist) || float.IsInfinity(input.CaptorDist) || input.CaptorDist < 0f || input.CaptorDist > 22f)
                return false;

            float reqAngle = input.CurrentPosture == PrisonerCommand.LieProne
                ? 85f
                : (input.CurrentPosture == PrisonerCommand.KneelDown ? 68f : 52f);

            // Prime opening: captor turned their back / looked away OR is reloading/bandaging!
            if (aimAway >= reqAngle && input.CaptorDist <= 16f)
                return true;
            if (input.CaptorReloadingOrBandaging && input.CaptorDist <= 14f && input.CurrentPosture != PrisonerCommand.LieProne)
                return true;
            // Or captor walked right up close (< 3.5m) without disarming and looked slightly aside
            if (input.CurrentPosture != PrisonerCommand.LieProne && input.CurrentPosture != PrisonerCommand.KneelDown
                && input.CaptorDist <= 3.5f && aimAway >= 28f && input.FakeDurationSec >= 3.0f)
                return true;

            return false;
        }

        /// <summary>
        /// Shooting a prisoner ONLY counts as a POW execution war-crime if they were genuinely surrendered
        /// (NOT after a perfidious fake-surrender ambush, and NOT within the 2.8s combat-momentum grace window
        /// while bullets from an active gunfight are still landing!).
        /// </summary>
        public static bool CountsAsPowExecution(bool isCaptive, PerfidyState perfidy)
        {
            if (perfidy == PerfidyState.AmbushTriggered) return false;
            return isCaptive;
        }

        public static bool CountsAsPowExecution(bool isCaptive, PerfidyState perfidy, float secondsSinceSurrender, bool wasInActiveFirefight)
        {
            secondsSinceSurrender = SimMath.Sanitize(secondsSinceSurrender);
            if (!isCaptive || perfidy == PerfidyState.AmbushTriggered) return false;
            if (float.IsNaN(secondsSinceSurrender) || float.IsInfinity(secondsSinceSurrender)) return false;
            // Realistic combat-reaction inertia: shots fired while a target just threw hands up mid-fight are NOT executions!
            float graceSec = wasInActiveFirefight ? 3.8f : 2.6f;
            return secondsSinceSurrender >= graceSec;
        }

        public static bool ShouldRejoinFriendlies(bool captorAlive, float captorDist, int nearbyEnemiesWithin30m, int nearbyArmedAlliesWithin15m, float unguardedSeconds)
        {
            if (float.IsNaN(captorDist) || float.IsInfinity(captorDist)) captorDist = 0f;
            if (float.IsNaN(unguardedSeconds) || float.IsInfinity(unguardedSeconds)) unguardedSeconds = 0f;
            captorDist = SimMath.Sanitize(captorDist); unguardedSeconds = SimMath.Sanitize(unguardedSeconds);
            if (captorAlive && captorDist < 22f) return false;
            if (nearbyEnemiesWithin30m > 0) return false;
            return nearbyArmedAlliesWithin15m > 0 && unguardedSeconds >= 8f;
        }

        /// <summary>
        /// Realistic archetype-driven prisoner liberation / return-to-combat model:
        /// Evaluates captor neutralization or abandonment (> 18m) with no active armed guard within 10m LOS,
        /// allowing bold archetypes to rapidly break free & scramble for weapons while respecting mercy release.
        /// </summary>
        public static PrisonerLiberationDecision EvaluatePrisonerLiberation(in PrisonerLiberationInput input)
        {
            // Bound wrists strictly prevent self-liberation or grabbing weapons!
            if (input.HandsBound)
            {
                return new PrisonerLiberationDecision
                {
                    ShouldLiberate = false,
                    Reason = "hands_bound"
                };
            }

            // Player mercy release NEVER turns hostile!
            if (input.PowCommand == PrisonerCommand.Released)
            {
                return new PrisonerLiberationDecision
                {
                    ShouldLiberate = false,
                    Reason = "mercy_released"
                };
            }

            // Treated by captor slows escape urge significantly (requires longer unguarded window)
            float effectiveUnguarded = input.TreatedByCaptor ? (input.UnguardedSeconds * 0.45f) : input.UnguardedSeconds;

            if (float.IsNaN(input.InjurySeverity) || float.IsInfinity(input.InjurySeverity) || input.InjurySeverity >= 0.85f)
            {
                return new PrisonerLiberationDecision
                {
                    ShouldLiberate = false,
                    Reason = "severely_injured"
                };
            }

            if (float.IsNaN(input.UnguardedSeconds) || float.IsInfinity(input.UnguardedSeconds) || input.UnguardedSeconds < 0f)
            {
                return new PrisonerLiberationDecision { ShouldLiberate = false, Reason = "invalid_timer" };
            }

            float captorDist = (float.IsNaN(input.CaptorDist) || float.IsInfinity(input.CaptorDist) || input.CaptorDist < 0f)
                ? 0f : input.CaptorDist;

            bool captorGuarding = input.CaptorAlive && !input.CaptorIncapacitated && captorDist <= 18f;

            // FAST FRIENDLY RESCUE / SECTOR WON: if armed friendlies are right here and NO enemy guard is holding them
            // (captor dead/gone and 0 close enemies), ANY captive (even Coward/Rookie!) immediately drops hands and rejoins!
            if (input.NearbyArmedAlliesWithin24m >= 1 && !captorGuarding && input.ActiveGuardsWithin10mWithLos == 0 && input.CloseEnemiesWithin16m == 0)
            {
                if (effectiveUnguarded >= 0.35f)
                {
                    return new PrisonerLiberationDecision
                    {
                        ShouldLiberate = true,
                        ScrambleForWeapon = input.HasLooseWeaponWithin10m,
                        RestoredMorale = 64f,
                        ShoutCombatCry = false,
                        Reason = "allies_won_sector_liberation"
                    };
                }
            }

            if (input.RecentlySurrenderedWithoutCaptor)
            {
                return new PrisonerLiberationDecision
                {
                    ShouldLiberate = false,
                    Reason = "awaiting_captor_window"
                };
            }

            // Let a faking prisoner wait for their perfidy ambush opening instead of cancelling FakingSurrender early!
            if (input.Perfidy == PerfidyState.FakingSurrender && input.CaptorAlive && !input.CaptorIncapacitated && captorDist <= 22f)
            {
                return new PrisonerLiberationDecision
                {
                    ShouldLiberate = false,
                    Reason = "perfidy_waiting_ambush"
                };
            }

            if (captorGuarding)
            {
                return new PrisonerLiberationDecision
                {
                    ShouldLiberate = false,
                    Reason = "captor_guarding"
                };
            }

            if (ShouldHoldEscortInHeavyCombat(input.PowCommand, input.CaptorAlive, input.CaptorIncapacitated, captorDist, input.CloseEnemiesWithin16m, input.HandsBound, input.Perfidy, input.UnguardedSeconds))
            {
                return new PrisonerLiberationDecision
                {
                    ShouldLiberate = false,
                    Reason = "escort_priority_heavy_combat"
                };
            }

            if (input.ActiveGuardsWithin10mWithLos > 0)
            {
                return new PrisonerLiberationDecision
                {
                    ShouldLiberate = false,
                    Reason = "other_guard_watching"
                };
            }

            // Captor neutralized when armed friendlies strongly dominate the area (2+ more allies than remaining close enemies; Coward still waits for 0 close enemies)
            bool captorNeutralized = !input.CaptorAlive || input.CaptorIncapacitated;
            if (captorNeutralized && input.Archetype != BotArchetype.Coward
                && input.NearbyArmedAlliesWithin24m >= input.CloseEnemiesWithin16m + 2
                && input.UnguardedSeconds >= 0.85f)
            {
                return new PrisonerLiberationDecision
                {
                    ShouldLiberate = true,
                    ScrambleForWeapon = input.HasLooseWeaponWithin10m,
                    RestoredMorale = 62f,
                    ShoutCombatCry = true,
                    Reason = "captor_killed_allies_dominate"
                };
            }

            BotArchetype arch = input.WitnessedPowExecution ? BotArchetype.Vengeful : input.Archetype;
            bool weaponReady = input.HasLooseWeaponWithin10m || input.HasConcealedWeapon;

            switch (arch)
            {
                case BotArchetype.Fanatic:
                case BotArchetype.Vengeful:
                case BotArchetype.Aggressive:
                case BotArchetype.Stoic:
                case BotArchetype.Deceiver:
                {
                    // Prevent empty-handed breakout directly into close enemies with zero allies (breaks surrender->liberate loop!)
                    if (!weaponReady && input.NearbyArmedAlliesWithin24m == 0 && input.CloseEnemiesWithin16m > 0)
                    {
                        return new PrisonerLiberationDecision { ShouldLiberate = false, Reason = "unarmed_enemies_too_close" };
                    }

                    float reqSec;
                    float morale;
                    if (arch == BotArchetype.Fanatic || arch == BotArchetype.Vengeful)
                    {
                        reqSec = 0.75f;
                        morale = 80f;
                    }
                    else if (arch == BotArchetype.Aggressive)
                    {
                        reqSec = 0.95f;
                        morale = 74f;
                    }
                    else if (arch == BotArchetype.Deceiver)
                    {
                        reqSec = 1.05f;
                        morale = 68f;
                    }
                    else // Stoic
                    {
                        reqSec = 1.35f;
                        morale = 66f;
                    }

                    if (weaponReady) reqSec = Math.Max(0.70f, reqSec - 0.12f);
                    if (effectiveUnguarded < reqSec)
                    {
                        return new PrisonerLiberationDecision { ShouldLiberate = false, Reason = "waiting_breakout_window" };
                    }

                    return new PrisonerLiberationDecision
                    {
                        ShouldLiberate = true,
                        ScrambleForWeapon = input.HasLooseWeaponWithin10m,
                        RestoredMorale = SimMath.Clamp(morale, 62f, 80f),
                        ShoutCombatCry = true,
                        Reason = captorNeutralized ? "captor_neutralized_bold_breakout" : "unguarded_bold_breakout"
                    };
                }

                case BotArchetype.Disciplined:
                case BotArchetype.MedicHeart:
                {
                    if (!weaponReady && input.NearbyArmedAlliesWithin24m == 0 && input.CloseEnemiesWithin16m > 0)
                    {
                        return new PrisonerLiberationDecision { ShouldLiberate = false, Reason = "unarmed_enemies_too_close" };
                    }

                    bool nearestValid = !float.IsNaN(input.NearestEnemyDist) && !float.IsInfinity(input.NearestEnemyDist) && input.NearestEnemyDist > 0f;
                    bool noEnemyWithin14m = nearestValid
                        ? (input.NearestEnemyDist > 14f)
                        : (input.CloseEnemiesWithin16m == 0);

                    if (input.NearbyArmedAlliesWithin24m < 1 && !noEnemyWithin14m)
                    {
                        return new PrisonerLiberationDecision { ShouldLiberate = false, Reason = "enemies_too_close_no_allies" };
                    }

                    float reqSec = arch == BotArchetype.Disciplined
                        ? (input.NearbyArmedAlliesWithin24m >= 1 ? 1.35f : 1.75f)
                        : (input.NearbyArmedAlliesWithin24m >= 1 ? 1.65f : 2.15f);

                    if (effectiveUnguarded < reqSec)
                    {
                        return new PrisonerLiberationDecision { ShouldLiberate = false, Reason = "assessing_rejoin" };
                    }

                    return new PrisonerLiberationDecision
                    {
                        ShouldLiberate = true,
                        ScrambleForWeapon = input.HasLooseWeaponWithin10m,
                        RestoredMorale = arch == BotArchetype.Disciplined ? 64f : 62f,
                        ShoutCombatCry = true,
                        Reason = captorNeutralized ? "captor_neutralized_disciplined_rejoin" : "unguarded_disciplined_rejoin"
                    };
                }

                case BotArchetype.Cautious:
                case BotArchetype.Rookie:
                {
                    if (input.NearbyArmedAlliesWithin24m < input.CloseEnemiesWithin16m)
                    {
                        return new PrisonerLiberationDecision { ShouldLiberate = false, Reason = "outnumbered_staying_down" };
                    }

                    float reqSec = arch == BotArchetype.Cautious
                        ? (input.NearbyArmedAlliesWithin24m > 0 ? 2.10f : 2.80f)
                        : (input.NearbyArmedAlliesWithin24m > 0 ? 2.50f : 3.30f);

                    if (effectiveUnguarded < reqSec)
                    {
                        return new PrisonerLiberationDecision { ShouldLiberate = false, Reason = "hesitating_cautious_rejoin" };
                    }

                    return new PrisonerLiberationDecision
                    {
                        ShouldLiberate = true,
                        ScrambleForWeapon = input.HasLooseWeaponWithin10m,
                        RestoredMorale = arch == BotArchetype.Cautious ? 58f : 54f,
                        ShoutCombatCry = input.NearbyArmedAlliesWithin24m > 0,
                        Reason = "cautious_rejoin"
                    };
                }

                case BotArchetype.Coward:
                default:
                {
                    if (input.CloseEnemiesWithin16m > 0 || input.NearbyArmedAlliesWithin24m < 1)
                    {
                        return new PrisonerLiberationDecision { ShouldLiberate = false, Reason = "coward_waiting_all_clear" };
                    }
                    if (input.UnguardedSeconds < 2.5f)
                    {
                        return new PrisonerLiberationDecision { ShouldLiberate = false, Reason = "coward_hesitating" };
                    }

                    return new PrisonerLiberationDecision
                    {
                        ShouldLiberate = true,
                        ScrambleForWeapon = input.HasLooseWeaponWithin10m,
                        RestoredMorale = 50f,
                        ShoutCombatCry = false,
                        Reason = "coward_safe_rejoin"
                    };
                }
            }
        }

        /// <summary>
        /// Evaluates how an armed teammate responds when witnessing a comrade surrender in LOS:
        /// Fanatics, Vengeful soldiers, or ruthless low-empathy Commanders/Aggressive troops may execute the deserter;
        /// Commanders, Stoic veterans, and Disciplined soldiers shout "Не сдаваться!" to rally the squad.
        /// </summary>
        public static AllySurrenderReactionDecision EvaluateAllySurrenderReaction(in AllySurrenderReactionInput input)
        {
            if (input.WitnessIsPlayerControlled || !input.WitnessHasLineOfSight
                || float.IsNaN(input.DistanceMeters) || float.IsInfinity(input.DistanceMeters)
                || input.DistanceMeters < 0f || input.DistanceMeters > 24f)
            {
                return new AllySurrenderReactionDecision
                {
                    Kind = AllySurrenderReactionKind.None,
                    Reason = "no_valid_witness"
                };
            }

            BotArchetype baseArch = input.WitnessTraits.Archetype;
            BotArchetype effArch = input.WitnessWitnessedPowExecution ? BotArchetype.Vengeful : baseArch;
            bool execForbiddenByBaseArch = baseArch == BotArchetype.Coward || baseArch == BotArchetype.MedicHeart;

            // 1. Ruthless commissar / fanatic deserter execution check
            bool canExecute = !execForbiddenByBaseArch
                && input.WitnessArmedWithAmmo
                && input.SquadAliveCount >= 3
                && !float.IsNaN(input.TimeSinceTeamDeserterExecSec)
                && !float.IsInfinity(input.TimeSinceTeamDeserterExecSec)
                && input.TimeSinceTeamDeserterExecSec >= 20f
                && !float.IsNaN(input.Rng01)
                && !float.IsInfinity(input.Rng01);

            if (canExecute)
            {
                float execProb = 0f;
                string execReason = null;

                if (effArch == BotArchetype.Vengeful && input.DistanceMeters <= 18f)
                {
                    execProb = 0.52f;
                    execReason = "vengeful_execute_deserter";
                }
                else if (effArch == BotArchetype.Fanatic && input.DistanceMeters <= 16f)
                {
                    execProb = 0.45f;
                    execReason = "fanatic_execute_deserter";
                }
                else if ((input.WitnessIsCommander || effArch == BotArchetype.Aggressive)
                    && input.WitnessTraits.Empathy < 0.45f
                    && input.WitnessTraits.Aggression >= 0.74f
                    && input.DistanceMeters <= 18f)
                {
                    execProb = 0.22f;
                    execReason = "ruthless_commissar_execute_deserter";
                }

                if (execProb > 0f && input.Rng01 < execProb)
                {
                    return new AllySurrenderReactionDecision
                    {
                        Kind = AllySurrenderReactionKind.ExecuteDeserter,
                        ExecutionChanceUsed = execProb,
                        BoostNearbyResolve = false,
                        Reason = execReason
                    };
                }
            }

            // 2. Non-lethal rally shout ("Не сдаваться!") from leaders / steady veterans
            if (input.WitnessIsCommander
                || effArch == BotArchetype.Stoic
                || effArch == BotArchetype.Disciplined
                || effArch == BotArchetype.Fanatic
                || effArch == BotArchetype.Vengeful)
            {
                return new AllySurrenderReactionDecision
                {
                    Kind = AllySurrenderReactionKind.ShoutStop,
                    ExecutionChanceUsed = 0f,
                    BoostNearbyResolve = true,
                    Reason = input.WitnessIsCommander ? "commander_shout_stop" : "veteran_shout_stop"
                };
            }

            return new AllySurrenderReactionDecision
            {
                Kind = AllySurrenderReactionKind.None,
                Reason = "passive_witness"
            };
        }

        /// <summary>
        /// Evaluates whether a pressured soldier enters a realistic human "hesitation" standoff
        /// (weapon lowered, shaking, backing up) before either complying with surrender or snapping back into fire.
        /// </summary>
        public static bool ShouldEnterSurrenderHesitation(in SurrenderInput input, in SurrenderDecision eval)
        {
            if (eval.ShouldSurrender) return false;
            if (input.CommissarDeterrenceActive)
                return false;
            if (input.InActiveFirefight && !input.DirectDemandShouted && !input.IsFlashedOrConcussed)
                return false;
            if (input.Archetype == BotArchetype.Fanatic || input.Archetype == BotArchetype.Vengeful)
                return false;
            if (input.NearbyVisibleEnemies <= 0 || float.IsNaN(input.NearestEnemyDist) || float.IsInfinity(input.NearestEnemyDist) || input.NearestEnemyDist < 0f || input.NearestEnemyDist > 18f)
                return false;

            float threshold = (!input.Unarmed && !input.OutOfAmmo && !input.DirectDemandShouted) ? 1.72f : 1.0f;
            float margin = input.DirectDemandShouted ? 0.42f : 0.20f;
            return eval.SurrenderScore >= (threshold - margin);
        }

        /// <summary>
        /// Resolves an active hesitation standoff: repeated Y demands, close aim, flashbangs, or low morale
        /// break the soldier into genuine surrender; stalling or bold archetypes may snap back into desperate fire!
        /// </summary>
        public static HesitationDecision EvaluateHesitationOutcome(
            BotArchetype archetype,
            float hesitationElapsedSec,
            float morale,
            float suppression,
            int demandCount,
            bool aimedAtClose,
            bool isFlashed,
            bool unarmedOrDry,
            float rng01)
        {
            float elapsed = (float.IsNaN(hesitationElapsedSec) || float.IsInfinity(hesitationElapsedSec)) ? 0f : SimMath.Max(0f, hesitationElapsedSec);
            float mor = (float.IsNaN(morale) || float.IsInfinity(morale)) ? 50f : SimMath.Clamp(morale, 0f, 100f);
            float sup = (float.IsNaN(suppression) || float.IsInfinity(suppression)) ? 0f : SimMath.Clamp01(suppression);
            float u = (float.IsNaN(rng01) || float.IsInfinity(rng01)) ? 0.5f : SimMath.Clamp01(rng01);

            // Immediate compliance on overwhelming pressure (flashed, 2nd+ demand shout, or dry gun under aim)
            if ((isFlashed && elapsed >= 0.30f) || (demandCount >= 2 && elapsed >= 0.35f) || (unarmedOrDry && aimedAtClose && elapsed >= 0.40f))
            {
                return new HesitationDecision { Action = HesitationAction.ComplySurrender, Reason = "overwhelming_pressure_comply" };
            }

            // Natural human freeze/hesitation window (~0.95..1.95s) so surrender NEVER feels like a robotic instant toggle!
            float minDecisionTime = (archetype == BotArchetype.Coward || archetype == BotArchetype.Rookie) ? 0.85f : 1.20f;
            if (elapsed < minDecisionTime)
            {
                return new HesitationDecision { Action = HesitationAction.KeepHesitating, Reason = "hesitating_under_aim" };
            }

            // Compute compliance likelihood based on character + sustained threat
            float complyChance = 0.52f;
            if (aimedAtClose) complyChance += 0.22f;
            if (mor < 28f) complyChance += 0.18f;
            if (sup > 0.45f) complyChance += 0.14f;
            if (unarmedOrDry) complyChance += 0.25f;

            switch (archetype)
            {
                case BotArchetype.Coward: complyChance += 0.30f; break;
                case BotArchetype.Rookie: complyChance += 0.20f; break;
                case BotArchetype.Cautious: complyChance += 0.14f; break;
                case BotArchetype.MedicHeart: complyChance += 0.18f; break;
                case BotArchetype.Aggressive: complyChance -= 0.28f; break;
                case BotArchetype.Stoic: complyChance -= 0.24f; break;
                case BotArchetype.Deceiver: complyChance += 0.16f; break; // Deceiver gladly pretends to comply!
            }
            if (!aimedAtClose && elapsed >= 1.5f) complyChance -= 0.30f;
            complyChance = SimMath.Clamp(complyChance, 0.08f, 0.96f);

            if (u < complyChance)
            {
                return new HesitationDecision { Action = HesitationAction.ComplySurrender, Reason = "broke_under_standoff" };
            }

            if (elapsed >= 2.15f || (!aimedAtClose && elapsed >= 1.45f))
            {
                return new HesitationDecision { Action = HesitationAction.DesperateSnapFire, Reason = "snapped_back_to_fight" };
            }

            return new HesitationDecision { Action = HesitationAction.KeepHesitating, Reason = "wavering" };
        }

        /// <summary>
        /// Computes realistic, responsive posture &amp; movement for a captive soldier:
        /// drops weapon first, ducks/kneels/goes prone under crossfire or blasts (never stands stiffly in bullet fire!),
        /// kneels with hands behind head when captor approaches, limps when leg-wounded, and hides subtle perfidy tells.
        /// </summary>
        public static PrisonerPosturePlan EvaluatePrisonerPosture(
            PrisonerCommand cmd,
            float suppression,
            bool blastOrCrossfireNearby,
            float timeSinceSurrender,
            float captorDist,
            bool legInjured,
            bool armBroken,
            PerfidyState perfidy)
        {
            float sup = (float.IsNaN(suppression) || float.IsInfinity(suppression)) ? 0f : SimMath.Clamp01(suppression);
            float age = (float.IsNaN(timeSinceSurrender) || float.IsInfinity(timeSinceSurrender)) ? 10f : SimMath.Max(0f, timeSinceSurrender);
            float cDist = (float.IsNaN(captorDist) || float.IsInfinity(captorDist) || captorDist < 0f) ? 20f : captorDist;
            bool faking = perfidy == PerfidyState.FakingSurrender;
            float legMult = legInjured ? 0.56f : 1.0f;

            // 1. Mercy release: unarmed hurried retreat toward home, hunkered down
            if (cmd == PrisonerCommand.Released)
            {
                return new PrisonerPosturePlan
                {
                    Phase = SurrenderPhase.EscortMoving,
                    HandsUp = false,
                    HandsBehindHead = false,
                    Kneel = false,
                    Prone = false,
                    Crouch01 = 0f,
                    Hunch01 = sup > 0.30f ? 0.85f : 0.60f,
                    SpeedMult = (sup > 0.30f ? 1.10f : 0.88f) * legMult,
                    FaceCaptor = false,
                    WantsPleadVoice = false
                };
            }

            // 2. Initial weapon-drop transition (first 0.65s after throwing gun down): hands shooting straight up!
            if (age < 0.65f && cmd != PrisonerCommand.LieProne && cmd != PrisonerCommand.FollowEscort)
            {
                return new PrisonerPosturePlan
                {
                    Phase = SurrenderPhase.DroppingWeapon,
                    HandsUp = true,
                    HandsBehindHead = false,
                    Kneel = false,
                    Prone = false,
                    Crouch01 = 0.15f,
                    Hunch01 = 0.25f,
                    SpeedMult = 0f,
                    FaceCaptor = true,
                    WantsPleadVoice = true
                };
            }

            // 3. Explicit Lie Prone command
            if (cmd == PrisonerCommand.LieProne)
            {
                return new PrisonerPosturePlan
                {
                    Phase = SurrenderPhase.DuckingCrossfire,
                    HandsUp = false,
                    HandsBehindHead = !armBroken && !faking,
                    Kneel = false,
                    Prone = true,
                    Crouch01 = 1f,
                    Hunch01 = 0.5f,
                    SpeedMult = 0f,
                    FaceCaptor = false,
                    WantsPleadVoice = sup > 0.35f
                };
            }

            // 4. Escort / March to rear: adaptive speed, ducking under fire, limping if leg injured!
            if (cmd == PrisonerCommand.FollowEscort || cmd == PrisonerCommand.MarchToRearPowPoint)
            {
                bool underHeavyBlast = blastOrCrossfireNearby && sup >= 0.72f;
                if (underHeavyBlast)
                {
                    return new PrisonerPosturePlan
                    {
                        Phase = SurrenderPhase.DuckingCrossfire,
                        HandsUp = armBroken,
                        HandsBehindHead = !armBroken && !faking,
                        Kneel = true,
                        Prone = false,
                        Crouch01 = 1f,
                        Hunch01 = 0.70f,
                        SpeedMult = 0f,
                        FaceCaptor = false,
                        WantsPleadVoice = true
                    };
                }

                float pace = (cmd == PrisonerCommand.FollowEscort && cDist > 5.5f) ? 1.38f : 1.05f;
                return new PrisonerPosturePlan
                {
                    Phase = SurrenderPhase.EscortMoving,
                    HandsUp = armBroken || faking,
                    HandsBehindHead = !armBroken && !faking,
                    Kneel = false,
                    Prone = false,
                    Crouch01 = sup > 0.35f ? 0.35f : 0f,
                    Hunch01 = sup > 0.35f ? 0.55f : 0.18f,
                    SpeedMult = pace * legMult,
                    FaceCaptor = cDist <= 2.6f,
                    WantsPleadVoice = sup > 0.45f
                };
            }

            // 5. Instinctive crossfire/explosion ducking: NEVER stand stiffly like a mannequin while bullets fly!
            if (blastOrCrossfireNearby || sup >= 0.42f)
            {
                bool dropProne = blastOrCrossfireNearby || sup >= 0.70f || legInjured;
                return new PrisonerPosturePlan
                {
                    Phase = SurrenderPhase.DuckingCrossfire,
                    HandsUp = false,
                    HandsBehindHead = !armBroken && !faking,
                    Kneel = !dropProne,
                    Prone = dropProne,
                    Crouch01 = 1f,
                    Hunch01 = 0.62f,
                    SpeedMult = 0f,
                    FaceCaptor = !dropProne && cDist < 12f,
                    WantsPleadVoice = true
                };
            }

            // 6. Explicit Kneel OR natural transition to kneeling once captor is close (< 8m) or after 2.6s of waiting!
            bool autoKneel = cmd == PrisonerCommand.KneelDown
                || (!faking && (legInjured || age >= 2.6f || cDist <= 7.5f));
            if (autoKneel)
            {
                return new PrisonerPosturePlan
                {
                    Phase = SurrenderPhase.KneelingCompliant,
                    HandsUp = armBroken || faking,
                    HandsBehindHead = !armBroken && !faking,
                    Kneel = true,
                    Prone = false,
                    Crouch01 = 1f,
                    Hunch01 = 0.30f,
                    SpeedMult = 0f,
                    FaceCaptor = true,
                    WantsPleadVoice = cDist < 6.5f
                };
            }

            // 7. Initial compliant hands-up facing captor
            return new PrisonerPosturePlan
            {
                Phase = SurrenderPhase.HandsUpCompliant,
                HandsUp = true,
                HandsBehindHead = false,
                Kneel = false,
                Prone = false,
                Crouch01 = 0.10f,
                Hunch01 = faking ? 0.24f : 0.14f,
                SpeedMult = 0f,
                FaceCaptor = true,
                WantsPleadVoice = cDist < 8.5f
            };
        }

        public static string PhaseLabelRu(SurrenderPhase phase)
        {
            switch (phase)
            {
                case SurrenderPhase.Hesitating: return "Колеблется (опустил ствол)";
                case SurrenderPhase.DroppingWeapon: return "Бросает оружие";
                case SurrenderPhase.HandsUpCompliant: return "Руки вверх";
                case SurrenderPhase.KneelingCompliant: return "На коленях (руки за голову)";
                case SurrenderPhase.DuckingCrossfire: return "Прижался к земле под огнём!";
                case SurrenderPhase.EscortMoving: return "Движется под конвоем";
                default: return "Сдался";
            }
        }

        public static PrisonerCommand NextPlayerCommand(PrisonerCommand current)
        {
            switch (current)
            {
                case PrisonerCommand.None:
                case PrisonerCommand.MarchToRearPowPoint:
                case PrisonerCommand.Released:
                    return PrisonerCommand.FollowEscort;
                case PrisonerCommand.FollowEscort:
                    return PrisonerCommand.KneelDown;
                case PrisonerCommand.KneelDown:
                    return PrisonerCommand.LieProne;
                case PrisonerCommand.LieProne:
                    return PrisonerCommand.HoldHere;
                case PrisonerCommand.HoldHere:
                    return PrisonerCommand.MarchToRearPowPoint;
                default:
                    return PrisonerCommand.FollowEscort;
            }
        }

        public static string CommandLabelRu(PrisonerCommand cmd)
        {
            switch (cmd)
            {
                case PrisonerCommand.FollowEscort: return "Конвой (идёт за вами)";
                case PrisonerCommand.KneelDown: return "На коленях";
                case PrisonerCommand.LieProne: return "Лёжа на земле";
                case PrisonerCommand.HoldHere: return "Стоит на месте";
                case PrisonerCommand.MarchToRearPowPoint: return "Идёт в тыл";
                case PrisonerCommand.Released: return "Отпущен";
                default: return "Сдался";
            }
        }
    }
}
