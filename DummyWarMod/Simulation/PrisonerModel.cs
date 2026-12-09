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

    public enum PerfidyState
    {
        None = 0,             // Genuine compliant prisoner
        FakingSurrender = 1,  // Hands up, secretly waiting for captor to turn away / reload!
        AmbushTriggered = 2,  // Snapped out of surrender, drawing concealed sidearm / rushing dropped rifle!
        FoiledByDisarm = 3    // Captor confiscated all concealed weapons via [4] Disarm!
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
        public static SurrenderDecision EvaluateSurrender(in SurrenderInput input)
        {
            // HARD RULE: If this soldier saw or learned that enemies execute surrendered prisoners,
            // they will NEVER surrender — they fight to the bitter end!
            if (input.WitnessedPowExecution || input.DistrustPenalty >= 0.95f)
            {
                return new SurrenderDecision
                {
                    ShouldSurrender = false,
                    SurrenderScore = 0f,
                    Reason = "witnessed_pow_execution"
                };
            }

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

            // Opening-phase combat discipline: armed soldiers don't throw hands up in the first 18s of a battle
            // unless directly demanded by the player or completely unarmed!
            if (matchElapsed > 0f && matchElapsed < 18f && !input.DirectDemandShouted && !input.Unarmed)
            {
                return new SurrenderDecision { ShouldSurrender = false, SurrenderScore = 0.05f, Reason = "early_battle_resolve" };
            }

            // Commander rally shout ("Не сдаваться!") keeps armed soldiers fighting!
            if (input.CommanderRallyActive && !input.Unarmed && !input.DirectDemandShouted && morale > 8f)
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
            if (input.NearbyArmedAllies >= 3 && !input.Unarmed && !input.OutOfAmmo && !input.DirectDemandShouted)
            {
                return new SurrenderDecision { ShouldSurrender = false, SurrenderScore = 0.08f, Reason = "squad_still_intact" };
            }
            if (input.NearbyArmedAllies >= 2 && morale > 10f && !input.Unarmed)
            {
                return new SurrenderDecision { ShouldSurrender = false, SurrenderScore = 0.10f, Reason = "allies_present" };
            }
            if (input.NearbyArmedAllies >= 1 && !input.Unarmed && !input.OutOfAmmo && !input.DirectDemandShouted && morale > 18f)
            {
                return new SurrenderDecision { ShouldSurrender = false, SurrenderScore = 0.18f, Reason = "buddy_still_fighting" };
            }

            float score = 0f;
            if (morale < 30f)
            {
                score += SimMath.Clamp01((30f - morale) / 28f) * 0.72f;
            }
            score += supp * 0.28f;
            if (input.Unarmed) score += 0.68f;
            else if (input.OutOfAmmo) score += 0.45f;

            if (inj > 0.35f && inj < 0.85f)
            {
                score += 0.22f;
            }

            if (input.NearbyArmedAllies == 0) score += 0.32f;
            else if (!input.DirectDemandShouted && !input.Unarmed) score -= Math.Min(2, input.NearbyArmedAllies) * 0.22f;
            if (input.NearestEnemyDist < 12f) score += 0.22f;
            if (input.NearbyVisibleEnemies >= 2) score += 0.20f;
            if (input.NearbyVisibleEnemies >= 4 && input.NearbyArmedAllies == 0) score += 0.18f;
            if (input.AimedAtByEnemy) score += 0.22f;
            if (input.DirectDemandShouted) score += 0.55f;

            // Personality modifier
            switch (input.Archetype)
            {
                case BotArchetype.Coward: score += 0.16f; break;
                case BotArchetype.Rookie: score += 0.08f; break;
                case BotArchetype.Stoic: score -= 0.22f; break;
                case BotArchetype.Aggressive: score -= 0.18f; break;
                case BotArchetype.Fanatic: score -= 0.45f; break;
                case BotArchetype.Vengeful: score -= 0.35f; break;
            }

            if (!float.IsNaN(input.MercyTrustBonus) && !float.IsInfinity(input.MercyTrustBonus) && input.MercyTrustBonus > 0f)
            {
                score += SimMath.Clamp(input.MercyTrustBonus, 0f, 0.35f);
            }
            if (!float.IsNaN(input.DistrustPenalty) && !float.IsInfinity(input.DistrustPenalty) && input.DistrustPenalty > 0f)
            {
                score *= (1f - SimMath.Clamp01(input.DistrustPenalty));
            }

            if (morale > 45f && !input.Unarmed && !input.OutOfAmmo && !input.DirectDemandShouted)
            {
                score *= 0.20f;
            }

            // Armed soldiers with ammo need truly hopeless conditions (>= 1.38) to surrender passively,
            // while unarmed/dry/directly-demanded soldiers surrender at >= 1.00!
            float threshold = (!input.Unarmed && !input.OutOfAmmo && !input.DirectDemandShouted) ? 1.38f : 1.0f;
            bool surrender = score >= threshold;
            string reason = !surrender ? "score_below_threshold"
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
        /// Evaluates whether a faking prisoner sees their opening to betray the captor and grab a weapon!
        /// </summary>
        public static bool ShouldTriggerFakeSurrenderAmbush(in PerfidyAmbushInput input)
        {
            if (float.IsNaN(input.FakeDurationSec) || float.IsInfinity(input.FakeDurationSec) || input.FakeDurationSec < 1.8f)
                return false; // Wait at least 1.8s so captor relaxes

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

            // Prime opening: captor turned their back / looked away (> 52 deg) OR is reloading/bandaging!
            if (aimAway >= 52f && input.CaptorDist <= 16f)
                return true;
            if (input.CaptorReloadingOrBandaging && input.CaptorDist <= 14f)
                return true;
            // Or captor walked right up close (< 3.5m) without disarming and looked slightly aside (> 28 deg)
            if (input.CaptorDist <= 3.5f && aimAway >= 28f && input.FakeDurationSec >= 3.0f)
                return true;

            return false;
        }

        /// <summary>
        /// Shooting a prisoner ONLY counts as a POW execution war-crime if they were genuinely surrendered
        /// (NOT after they initiated a perfidious fake-surrender ambush!).
        /// </summary>
        public static bool CountsAsPowExecution(bool isCaptive, PerfidyState perfidy)
        {
            if (perfidy == PerfidyState.AmbushTriggered) return false;
            return isCaptive;
        }

        public static bool ShouldRejoinFriendlies(bool captorAlive, float captorDist, int nearbyEnemiesWithin30m, int nearbyArmedAlliesWithin15m, float unguardedSeconds)
        {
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
            // Player mercy release NEVER turns hostile!
            if (input.PowCommand == PrisonerCommand.Released)
            {
                return new PrisonerLiberationDecision
                {
                    ShouldLiberate = false,
                    Reason = "mercy_released"
                };
            }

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

            if (input.RecentlySurrenderedWithoutCaptor)
            {
                return new PrisonerLiberationDecision
                {
                    ShouldLiberate = false,
                    Reason = "awaiting_captor_window"
                };
            }

            float captorDist = (float.IsNaN(input.CaptorDist) || float.IsInfinity(input.CaptorDist) || input.CaptorDist < 0f)
                ? 0f : input.CaptorDist;

            // Let a faking prisoner wait for their perfidy ambush opening instead of cancelling FakingSurrender early!
            if (input.Perfidy == PerfidyState.FakingSurrender && input.CaptorAlive && !input.CaptorIncapacitated && captorDist <= 22f)
            {
                return new PrisonerLiberationDecision
                {
                    ShouldLiberate = false,
                    Reason = "perfidy_waiting_ambush"
                };
            }

            bool captorGuarding = input.CaptorAlive && !input.CaptorIncapacitated && captorDist <= 18f;
            if (captorGuarding)
            {
                return new PrisonerLiberationDecision
                {
                    ShouldLiberate = false,
                    Reason = "captor_guarding"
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

            BotArchetype arch = input.WitnessedPowExecution ? BotArchetype.Vengeful : input.Archetype;
            bool captorNeutralized = !input.CaptorAlive || input.CaptorIncapacitated;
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
                    if (input.UnguardedSeconds < reqSec)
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

                    if (input.UnguardedSeconds < reqSec)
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

                    if (input.UnguardedSeconds < reqSec)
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
                && input.TimeSinceTeamDeserterExecSec >= 20f
                && !float.IsNaN(input.Rng01);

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
