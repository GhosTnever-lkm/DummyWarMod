using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
        // ---------------- REGRESSION SHIELD TESTS (REG-001+) ----------------

        private static void TestRegressionMidRangeRifleLethalityThresholds()
        {
            // Phase-A bug (611df58): 5.45x39 AK-74 at 120-200m (energy ~1.35..1.55) previously fell below 1.65/1.45/1.55
            // and dropped into pistol tier earlier than 5.56x45, skewing Alpha vs Bravo firefights!
            const float midRange545 = 1.35f;
            const float pistol9mm = 1.00f;

            // 1. Plate: mid-range 5.45 (>=1.32) penetrates on 3rd hit (priorPlateHits == 2); 9mm (<1.32) still stopped!
            var akHit1 = LethalityModel.EvaluateArmor(true, false, true, false, priorPlateHits: 0, midRange545, 0.92f, 0.50f);
            var akHit2 = LethalityModel.EvaluateArmor(true, false, true, false, priorPlateHits: 1, midRange545, 0.92f, 0.50f);
            var akHit3 = LethalityModel.EvaluateArmor(true, false, true, false, priorPlateHits: 2, midRange545, 0.92f, 0.50f);
            var pHit3 = LethalityModel.EvaluateArmor(true, false, true, false, priorPlateHits: 2, pistol9mm, 0.92f, 0.50f);
            Assert(akHit1.Outcome == ArmorOutcome.StoppedByPlate && akHit2.Outcome == ArmorOutcome.StoppedByPlate && akHit3.Outcome == ArmorOutcome.PenetratedPlate,
                $"Mid-range 5.45 (E={midRange545}) must stop 2 plate hits and pierce on 3rd (got {akHit1.Outcome}, {akHit2.Outcome}, {akHit3.Outcome})");
            Assert(pHit3.Outcome == ArmorOutcome.StoppedByPlate,
                $"9mm pistol (E={pistol9mm}) must remain stopped by plate on 3rd hit (got {pHit3.Outcome})");

            // 2. Helmet: direct mid-range 5.45 (>=1.28) penetrates combat helmet; 9mm (<1.28) deflects with concussion!
            var akHelm = LethalityModel.EvaluateArmor(false, true, false, true, 0, midRange545, incidenceDot: 0.90f, rng01: 0.50f);
            var pHelm = LethalityModel.EvaluateArmor(false, true, false, true, 0, pistol9mm, incidenceDot: 0.90f, rng01: 0.50f);
            Assert(akHelm.Outcome == ArmorOutcome.PenetratedHelmet,
                $"Direct mid-range 5.45 (E={midRange545}) must penetrate helmet (got {akHelm.Outcome})");
            Assert(pHelm.Outcome == ArmorOutcome.DeflectedByHelmet && pHelm.HelmetConcussion,
                $"9mm pistol (E={pistol9mm}) must deflect off helmet with concussion (got {pHelm.Outcome})");

            // 3. Penetrating torso: mid-range 5.45 (>=1.28) uses intermediate rifle tier (much higher trauma & bleed than pistol)
            var akTorso = LethalityModel.EvaluatePenetratingTorsoHit(true, false, midRange545, 0f, false, false);
            var pTorso = LethalityModel.EvaluatePenetratingTorsoHit(true, false, pistol9mm, 0f, false, false);
            Assert(akTorso.ExtraTrauma >= 28f && akTorso.ExtraBloodLossMl >= 130f && akTorso.ExtraTrauma > pTorso.ExtraTrauma * 1.8f,
                $"Mid-range 5.45 torso hit must stay in intermediate rifle tier (5.45={akTorso.ExtraTrauma:0.0}/{akTorso.ExtraBloodLossMl:0}ml vs 9mm={pTorso.ExtraTrauma:0.0}/{pTorso.ExtraBloodLossMl:0}ml)");
        }

        private static void TestRegressionSpatialGridAnyWithinStatefulAndClear()
        {
            // Phase-B (0a2c9ad) introduced zero-alloc SpatialGrid.AnyWithin<TState> for Patch_CombatBrain_Crowded.
            var rng = new SimRng(20261209);
            var grid = new SpatialGrid<int>(14f);

            // Empty grid & invalid radii must return false safely
            Assert(!grid.AnyWithin(0f, 0f, 10f, 0, (item, st) => true), "Empty grid must return false");

            const int N = 200;
            var pts = new (float x, float z, int team)[N];
            for (int i = 0; i < N; i++)
            {
                pts[i] = (rng.Range(-150f, 150f), rng.Range(-150f, 150f), i & 1);
                grid.Insert(i, pts[i].x, pts[i].z);
            }
            Assert(grid.Count == N, $"Expected Count={N}, got {grid.Count}");
            Assert(!grid.AnyWithin(pts[0].x, pts[0].z, 0f, 0, (item, st) => true), "radius=0 must return false");
            Assert(!grid.AnyWithin(pts[0].x, pts[0].z, -5f, 0, (item, st) => true), "negative radius must return false");

            // Exact match vs brute force for stateful filter (excluding self & matching same team, like Crowded!)
            for (int q = 0; q < 60; q++)
            {
                float radius = (q % 3 == 0) ? 3.5f : ((q % 3 == 1) ? 14.0f : 32.0f);
                int selfIdx = q;
                int selfTeam = pts[q].team;
                bool got = grid.AnyWithin(pts[q].x, pts[q].z, radius, (selfIdx, selfTeam),
                    (item, state) => item != state.selfIdx && pts[item].team == state.selfTeam);

                bool expected = false;
                float r2 = radius * radius;
                for (int j = 0; j < N; j++)
                {
                    if (j == selfIdx || pts[j].team != selfTeam) continue;
                    float dx = pts[j].x - pts[q].x;
                    float dz = pts[j].z - pts[q].z;
                    if (dx * dx + dz * dz <= r2) { expected = true; break; }
                }
                Assert(got == expected, $"AnyWithin<TState> mismatch at q={q}, r={radius}: got={got}, expected={expected}");
            }

            // Null filter matches any item within radius, including exact negative-coord boundary
            grid.Clear();
            Assert(grid.Count == 0, "Clear must reset Count to 0");
            Assert(!grid.AnyWithin(pts[0].x, pts[0].z, 200f, 0, (item, st) => true), "Clear must leave zero ghost items");

            grid.Insert(77, -14.0f, -28.0f);
            Assert(grid.AnyWithin(-14.0f, -23.0f, 5.0f, 0, null), "Null filter must match item at exact radius boundary in negative coords");
            Assert(!grid.AnyWithin(-14.0f, -22.9f, 5.0f, 0, null), "Item outside exact radius must not match");
        }

        private static void TestRegressionOpenBleedingSelfBandageSensitivity()
        {
            // Phase-A bug (611df58): Patch_CombatBrain_SelfAid passed hardcoded openBleed=0.25f instead of real OpenBleeding.
            var disciplined = new BotTraits { Archetype = BotArchetype.Disciplined, Aggression = 0.55f, Caution = 0.6f, Courage = 0.65f };
            var fanatic = new BotTraits { Archetype = BotArchetype.Fanatic, Aggression = 0.92f, Caution = 0.2f, Courage = 0.95f };

            // 1. Collapsed crippled on ground in open under fire (no visible enemy):
            //    0.25f bleed stays BLOCKED (must not bandage minor bleed), while real arterial 0.60f (>0.45) IS ALLOWED!
            bool crippledMinor = BotPersonalityModel.CanSafelySelfBandage(
                inCover: false, underFire: true, suppression: 0.35f, enemyVisible: false, enemyDist: 50f,
                isOnGroundCrippled: true, openBleedingRate: 0.25f, in disciplined);
            bool crippledFatal = BotPersonalityModel.CanSafelySelfBandage(
                inCover: false, underFire: true, suppression: 0.35f, enemyVisible: false, enemyDist: 50f,
                isOnGroundCrippled: true, openBleedingRate: 0.60f, in disciplined);
            Assert(!crippledMinor && crippledFatal,
                $"Crippled open-field self-aid must distinguish real openBleedingRate (0.25=>{crippledMinor}, 0.60=>{crippledFatal})");

            // 2. Behind cover under heavy pinning suppression (0.90 > 0.82):
            //    0.25f stays BLOCKED, while fatal 0.65f (>=0.55) IS ALLOWED!
            bool pinnedMinor = BotPersonalityModel.CanSafelySelfBandage(
                inCover: true, underFire: true, suppression: 0.90f, enemyVisible: false, enemyDist: 40f,
                isOnGroundCrippled: false, openBleedingRate: 0.25f, in disciplined);
            bool pinnedFatal = BotPersonalityModel.CanSafelySelfBandage(
                inCover: true, underFire: true, suppression: 0.90f, enemyVisible: false, enemyDist: 40f,
                isOnGroundCrippled: false, openBleedingRate: 0.65f, in disciplined);
            Assert(!pinnedMinor && pinnedFatal,
                $"Pinned cover self-aid must distinguish real openBleedingRate (0.25=>{pinnedMinor}, 0.65=>{pinnedFatal})");

            // 3. Fanatic in cover with visible enemy at 40m delays minor scratch (0.12 < 0.20) but treats serious bleed (0.30)
            bool fanScratch = BotPersonalityModel.CanSafelySelfBandage(
                inCover: true, underFire: false, suppression: 0.15f, enemyVisible: true, enemyDist: 40f,
                isOnGroundCrippled: false, openBleedingRate: 0.12f, in fanatic);
            bool fanSerious = BotPersonalityModel.CanSafelySelfBandage(
                inCover: true, underFire: false, suppression: 0.15f, enemyVisible: true, enemyDist: 40f,
                isOnGroundCrippled: false, openBleedingRate: 0.30f, in fanatic);
            Assert(!fanScratch && fanSerious,
                $"Fanatic in cover must skip minor scratch (0.12=>{fanScratch}) but treat real bleeding (0.30=>{fanSerious})");
        }

        private static void TestRegressionYKeyTraitsAndSmallGroupSurrender()
        {
            // 1. Phase-A bug (611df58): Y-key demand previously omitted Archetype, MatchElapsedSec, CommanderRallyActive.
            // Borderline direct demand (base score ~1.14): Coward & Disciplined surrender, while Stoic/Vengeful/Fanatic refuse!
            var baseY = new SurrenderInput
            {
                Morale = 29f,
                Suppression = 0.10f,
                InjurySeverity = 0.10f,
                OutOfAmmo = false,
                Unarmed = false,
                NearbyArmedAllies = 0,
                NearbyVisibleEnemies = 1,
                NearestEnemyDist = 14f,
                DirectDemandShouted = true,
                AimedAtByEnemy = true,
                MatchElapsedSec = 45f
            };

            var yCoward = baseY; yCoward.Archetype = BotArchetype.Coward;
            var yDisc = baseY; yDisc.Archetype = BotArchetype.Disciplined;
            var yStoic = baseY; yStoic.Archetype = BotArchetype.Stoic;
            var yVenge = baseY; yVenge.Archetype = BotArchetype.Vengeful;
            var yFan = baseY; yFan.Archetype = BotArchetype.Fanatic;

            var rCow = PrisonerModel.EvaluateSurrender(in yCoward);
            var rDisc = PrisonerModel.EvaluateSurrender(in yDisc);
            var rSto = PrisonerModel.EvaluateSurrender(in yStoic);
            var rVen = PrisonerModel.EvaluateSurrender(in yVenge);
            var rFan = PrisonerModel.EvaluateSurrender(in yFan);

            Assert(rCow.ShouldSurrender && rDisc.ShouldSurrender,
                $"Borderline Y demand must break Coward ({rCow.SurrenderScore:0.00}) & Disciplined ({rDisc.SurrenderScore:0.00})");
            Assert(!rSto.ShouldSurrender && !rVen.ShouldSurrender && !rFan.ShouldSurrender,
                $"Borderline Y demand must NOT break Stoic ({rSto.SurrenderScore:0.00}), Vengeful ({rVen.SurrenderScore:0.00}) or Fanatic ({rFan.SurrenderScore:0.00})");
            Assert(rCow.SurrenderScore > rDisc.SurrenderScore && rDisc.SurrenderScore > rSto.SurrenderScore && rSto.SurrenderScore > rFan.SurrenderScore,
                "Y-demand surrender score must strictly rank Coward > Disciplined > Stoic > Fanatic");

            // 2. Small-group deadlock prevention (5v5/6v6): armed soldier with 1+ buddy refuses passive surrender,
            //    and Fanatic/Vengeful with ammo refuse passive surrender even when isolated!
            var smallSquadBuddy = new SurrenderInput
            {
                Morale = 19f,
                Suppression = 0.95f,
                NearbyArmedAllies = 1,
                NearbyVisibleEnemies = 3,
                NearestEnemyDist = 8f,
                AimedAtByEnemy = true,
                MatchElapsedSec = 60f,
                Archetype = BotArchetype.Coward
            };
            var rBuddy = PrisonerModel.EvaluateSurrender(in smallSquadBuddy);
            Assert(!rBuddy.ShouldSurrender && rBuddy.Reason == "buddy_still_fighting",
                $"Armed soldier with 1 fighting buddy (Morale=19) must not passively surrender (got {rBuddy.ShouldSurrender}/{rBuddy.Reason})");

            var twoAllies = smallSquadBuddy;
            twoAllies.NearbyArmedAllies = 2;
            twoAllies.Morale = 12f;
            twoAllies.DirectDemandShouted = true;
            var rTwo = PrisonerModel.EvaluateSurrender(in twoAllies);
            Assert(!rTwo.ShouldSurrender && rTwo.Reason == "allies_present",
                $"Armed soldier with 2 allies (Morale=12) must resist surrender (got {rTwo.ShouldSurrender}/{rTwo.Reason})");

            var isolatedFanatic = smallSquadBuddy;
            isolatedFanatic.NearbyArmedAllies = 0;
            isolatedFanatic.Morale = 5f;
            isolatedFanatic.Archetype = BotArchetype.Fanatic;
            var rIsoFan = PrisonerModel.EvaluateSurrender(in isolatedFanatic);
            Assert(!rIsoFan.ShouldSurrender && rIsoFan.Reason == "fanatic_refusal",
                $"Armed Fanatic with ammo must refuse passive surrender (got {rIsoFan.ShouldSurrender}/{rIsoFan.Reason})");
        }

        private static void TestRegressionPrisonerLiberationAndCommissarEdgeCases()
        {
            // 1. Alive captor wandered > 18m away -> unguarded liberation for Stoic & Deceiver
            var stoicFarCaptor = PrisonerModel.EvaluatePrisonerLiberation(new PrisonerLiberationInput
            {
                Archetype = BotArchetype.Stoic,
                CaptorAlive = true,
                CaptorIncapacitated = false,
                CaptorDist = 19.5f,
                ActiveGuardsWithin10mWithLos = 0,
                CloseEnemiesWithin16m = 1,
                UnguardedSeconds = 1.40f,
                HasLooseWeaponWithin10m = true
            });
            var deceiverFarCaptor = PrisonerModel.EvaluatePrisonerLiberation(new PrisonerLiberationInput
            {
                Archetype = BotArchetype.Deceiver,
                CaptorAlive = true,
                CaptorDist = 19.5f,
                UnguardedSeconds = 1.10f,
                HasLooseWeaponWithin10m = true
            });
            Assert(stoicFarCaptor.ShouldLiberate && stoicFarCaptor.Reason == "unguarded_bold_breakout",
                $"Stoic with captor at 19.5m (>18m) must break free (got {stoicFarCaptor.ShouldLiberate}/{stoicFarCaptor.Reason})");
            Assert(deceiverFarCaptor.ShouldLiberate && deceiverFarCaptor.ScrambleForWeapon,
                "Deceiver with captor >18m and loose rifle must break free");

            // 2. MedicHeart & Rookie timings + WitnessedPowExecution overriding Coward into Vengeful breakout
            var medBlocked = PrisonerModel.EvaluatePrisonerLiberation(new PrisonerLiberationInput
            {
                Archetype = BotArchetype.MedicHeart,
                CaptorAlive = false,
                CloseEnemiesWithin16m = 1,
                NearestEnemyDist = 11.0f,
                NearbyArmedAlliesWithin24m = 0,
                UnguardedSeconds = 3.0f
            });
            var medSafeDist = PrisonerModel.EvaluatePrisonerLiberation(new PrisonerLiberationInput
            {
                Archetype = BotArchetype.MedicHeart,
                CaptorAlive = false,
                CloseEnemiesWithin16m = 1,
                NearestEnemyDist = 15.5f,
                NearbyArmedAlliesWithin24m = 0,
                UnguardedSeconds = 2.20f,
                HasLooseWeaponWithin10m = true
            });
            Assert(!medBlocked.ShouldLiberate && medSafeDist.ShouldLiberate,
                $"MedicHeart must hold at 11m w/o allies ({medBlocked.ShouldLiberate}) and rejoin when enemy >14m ({medSafeDist.ShouldLiberate})");

            var rookieEarly = PrisonerModel.EvaluatePrisonerLiberation(new PrisonerLiberationInput
            {
                Archetype = BotArchetype.Rookie,
                CaptorAlive = false,
                CloseEnemiesWithin16m = 1,
                NearbyArmedAlliesWithin24m = 1,
                UnguardedSeconds = 2.20f
            });
            var rookieReady = PrisonerModel.EvaluatePrisonerLiberation(new PrisonerLiberationInput
            {
                Archetype = BotArchetype.Rookie,
                CaptorAlive = false,
                CloseEnemiesWithin16m = 1,
                NearbyArmedAlliesWithin24m = 1,
                UnguardedSeconds = 2.60f
            });
            Assert(!rookieEarly.ShouldLiberate && rookieReady.ShouldLiberate,
                "Rookie must hesitate at 2.2s and rejoin at 2.6s when allies >= close enemies");

            var cowardVengeful = PrisonerModel.EvaluatePrisonerLiberation(new PrisonerLiberationInput
            {
                Archetype = BotArchetype.Coward,
                CaptorAlive = false,
                CloseEnemiesWithin16m = 2,
                UnguardedSeconds = 0.80f,
                HasLooseWeaponWithin10m = true,
                WitnessedPowExecution = true
            });
            Assert(cowardVengeful.ShouldLiberate && cowardVengeful.RestoredMorale >= 79f,
                "POW execution witness must turn even Coward into rapid Vengeful breakout");

            // 3. EvaluateAllySurrenderReaction edge cases: unarmed, >24m, 16m Fanatic vs 18m Vengeful, ruthless Aggressive
            var unarmedFan = PrisonerModel.EvaluateAllySurrenderReaction(new AllySurrenderReactionInput
            {
                WitnessTraits = new BotTraits { Archetype = BotArchetype.Fanatic, Aggression = 0.95f, Empathy = 0.1f },
                WitnessArmedWithAmmo = false,
                WitnessHasLineOfSight = true,
                DistanceMeters = 8f,
                SquadAliveCount = 5,
                TimeSinceTeamDeserterExecSec = 40f,
                Rng01 = 0.01f
            });
            Assert(unarmedFan.Kind == AllySurrenderReactionKind.ShoutStop,
                $"Unarmed Fanatic must ShoutStop instead of ExecuteDeserter (got {unarmedFan.Kind})");

            var tooFar = PrisonerModel.EvaluateAllySurrenderReaction(new AllySurrenderReactionInput
            {
                WitnessTraits = new BotTraits { Archetype = BotArchetype.Vengeful, Aggression = 0.95f, Empathy = 0.1f },
                WitnessArmedWithAmmo = true,
                WitnessHasLineOfSight = true,
                DistanceMeters = 25f,
                SquadAliveCount = 5,
                TimeSinceTeamDeserterExecSec = 40f,
                Rng01 = 0.01f
            });
            Assert(tooFar.Kind == AllySurrenderReactionKind.None, "Witness >24m away must return None");

            var fan17m = PrisonerModel.EvaluateAllySurrenderReaction(new AllySurrenderReactionInput
            {
                WitnessTraits = new BotTraits { Archetype = BotArchetype.Fanatic, Aggression = 0.90f, Empathy = 0.2f },
                WitnessArmedWithAmmo = true,
                WitnessHasLineOfSight = true,
                DistanceMeters = 17.0f,
                SquadAliveCount = 5,
                TimeSinceTeamDeserterExecSec = 40f,
                Rng01 = 0.05f
            });
            var ven17m = PrisonerModel.EvaluateAllySurrenderReaction(new AllySurrenderReactionInput
            {
                WitnessTraits = new BotTraits { Archetype = BotArchetype.Vengeful, Aggression = 0.90f, Empathy = 0.2f },
                WitnessArmedWithAmmo = true,
                WitnessHasLineOfSight = true,
                DistanceMeters = 17.0f,
                SquadAliveCount = 5,
                TimeSinceTeamDeserterExecSec = 40f,
                Rng01 = 0.05f
            });
            Assert(fan17m.Kind == AllySurrenderReactionKind.ShoutStop && ven17m.Kind == AllySurrenderReactionKind.ExecuteDeserter,
                $"At 17m, Fanatic (>16m) must ShoutStop ({fan17m.Kind}) while Vengeful (<=18m) executes ({ven17m.Kind})");

            var ruthlessAggr = PrisonerModel.EvaluateAllySurrenderReaction(new AllySurrenderReactionInput
            {
                WitnessTraits = new BotTraits { Archetype = BotArchetype.Aggressive, Aggression = 0.80f, Empathy = 0.30f },
                WitnessArmedWithAmmo = true,
                WitnessHasLineOfSight = true,
                DistanceMeters = 15f,
                SquadAliveCount = 4,
                TimeSinceTeamDeserterExecSec = 30f,
                Rng01 = 0.10f
            });
            var empatheticAggr = PrisonerModel.EvaluateAllySurrenderReaction(new AllySurrenderReactionInput
            {
                WitnessTraits = new BotTraits { Archetype = BotArchetype.Aggressive, Aggression = 0.80f, Empathy = 0.60f },
                WitnessArmedWithAmmo = true,
                WitnessHasLineOfSight = true,
                DistanceMeters = 15f,
                SquadAliveCount = 4,
                TimeSinceTeamDeserterExecSec = 30f,
                Rng01 = 0.01f
            });
            Assert(ruthlessAggr.Kind == AllySurrenderReactionKind.ExecuteDeserter && empatheticAggr.Kind == AllySurrenderReactionKind.None,
                $"Ruthless Aggressive (Empathy<0.45, Aggr>=0.74) executes ({ruthlessAggr.Kind}), empathetic does not ({empatheticAggr.Kind})");
        }

        private static void TestRegressionGrenadeDisciplineAllSafetyGates()
        {
            var valid = new GrenadeThrowInput
            {
                MatchElapsedSec = 40f,
                SoldierInitialHoldSec = 20f,
                TimeSinceOwnThrowSec = 30f,
                TimeSinceTeamThrowSec = 15f,
                TimeSinceSectorThrowSec = 25f,
                FriendlyGrenadeInFlightNearTarget = false,
                TargetDist = 18f,
                EnemyCountAtTarget = 2,
                TargetInCoverOrBuilding = true,
                NearestFriendlyToTargetDist = 25f,
                NearestCivilianToTargetDist = 30f,
                Archetype = BotArchetype.Disciplined,
                Rng01 = 0.10f
            };
            var baseline = GrenadeDisciplineModel.EvaluateThrow(in valid);
            Assert(baseline.AllowThrow && baseline.Reason == "tactical_throw_approved",
                $"Baseline valid grenade throw must approve (got {baseline.AllowThrow}/{baseline.Reason})");

            // 1. Personal cooldown (<18s)
            var ownCd = valid; ownCd.TimeSinceOwnThrowSec = 10f;
            var rOwn = GrenadeDisciplineModel.EvaluateThrow(in ownCd);
            Assert(!rOwn.AllowThrow && rOwn.Reason == "personal_cooldown", $"Expected personal_cooldown, got {rOwn.Reason}");

            // 2. Friendly grenade already in flight near target
            var inFlight = valid; inFlight.FriendlyGrenadeInFlightNearTarget = true;
            var rFlight = GrenadeDisciplineModel.EvaluateThrow(in inFlight);
            Assert(!rFlight.AllowThrow && rFlight.Reason == "grenade_already_in_flight", $"Expected grenade_already_in_flight, got {rFlight.Reason}");

            // 3. Sector cooldown (<14s)
            var secCd = valid; secCd.TimeSinceSectorThrowSec = 8f;
            var rSec = GrenadeDisciplineModel.EvaluateThrow(in secCd);
            Assert(!rSec.AllowThrow && rSec.Reason == "sector_grenade_cooldown", $"Expected sector_grenade_cooldown, got {rSec.Reason}");

            // 4. Range bounds (<10.5m or >29m)
            var tooClose = valid; tooClose.TargetDist = 9.0f;
            var tooFar = valid; tooFar.TargetDist = 32.0f;
            Assert(!GrenadeDisciplineModel.EvaluateThrow(in tooClose).AllowThrow && GrenadeDisciplineModel.EvaluateThrow(in tooClose).Reason == "bad_range", "Too-close throw must be blocked");
            Assert(!GrenadeDisciplineModel.EvaluateThrow(in tooFar).AllowThrow && GrenadeDisciplineModel.EvaluateThrow(in tooFar).Reason == "bad_range", "Too-far throw must be blocked");

            // 5. Friendly blast safety (<12m)
            var friendlyClose = valid; friendlyClose.NearestFriendlyToTargetDist = 9.5f;
            var rFriend = GrenadeDisciplineModel.EvaluateThrow(in friendlyClose);
            Assert(!rFriend.AllowThrow && rFriend.Reason == "friendly_danger_close", $"Expected friendly_danger_close, got {rFriend.Reason}");

            // 6. Civilian blast safety (<14m) blocks Disciplined, ignored by Fanatic
            var civClose = valid; civClose.NearestCivilianToTargetDist = 10.0f;
            var rCiv = GrenadeDisciplineModel.EvaluateThrow(in civClose);
            Assert(!rCiv.AllowThrow && rCiv.Reason == "civilian_danger_close", $"Expected civilian_danger_close, got {rCiv.Reason}");
            var civFanatic = civClose; civFanatic.Archetype = BotArchetype.Fanatic;
            Assert(GrenadeDisciplineModel.EvaluateThrow(in civFanatic).AllowThrow, "Fanatic ignores civilian blast safety");

            // 7. Tactical justification: single exposed enemy in open -> blocked
            var singleOpen = valid; singleOpen.EnemyCountAtTarget = 1; singleOpen.TargetInCoverOrBuilding = false;
            var rJust = GrenadeDisciplineModel.EvaluateThrow(in singleOpen);
            Assert(!rJust.AllowThrow && rJust.Reason == "no_cluster_or_cover_target", $"Expected no_cluster_or_cover_target, got {rJust.Reason}");
        }

        private static void TestRegressionDismembermentAllRegionsAndWallAttenuation()
        {
            // All 7 limb/head regions can dismember; Chest & Pelvis never can
            var limbRegions = new[]
            {
                AnatomicalRegion.Hand, AnatomicalRegion.Foot,
                AnatomicalRegion.Forearm, AnatomicalRegion.Shin,
                AnatomicalRegion.UpperArm, AnatomicalRegion.Thigh,
                AnatomicalRegion.Head
            };
            for (int i = 0; i < limbRegions.Length; i++)
            {
                var reg = limbRegions[i];
                Assert(DismembermentModel.CanRegionDismember(reg), $"{reg} must be dismemberable");
                var res = DismembermentModel.EvaluateBlastDismemberment(reg, distMeters: 0.4f, blastPower: 1.0f, hasLineOfSight: true, alreadyDead: false, rng01: 0.05f);
                Assert(res.ShouldSever && res.ArterialBleedRate > 0f && res.TraumaShock > 0f,
                    $"Point-blank open blast must sever {reg} (got ShouldSever={res.ShouldSever})");
            }
            Assert(!DismembermentModel.EvaluateBlastDismemberment(AnatomicalRegion.Pelvis, 0.1f, 3.0f, true, false, 0.01f).ShouldSever,
                "Pelvis must never dismember");

            // BlastPower scaling: 2.25x blastPower increases EffectiveMaxRangeMeters by sqrt(2.25) = 1.5x
            float r1 = DismembermentModel.GetMaxRangeMeters(AnatomicalRegion.Shin, 1.0f, true);
            float r2 = DismembermentModel.GetMaxRangeMeters(AnatomicalRegion.Shin, 2.25f, true);
            Assert(Math.Abs(r2 - r1 * 1.5f) < 0.02f, $"Expected 2.25x blastPower to scale range by 1.5x (r1={r1:0.00}, r2={r2:0.00})");

            // Wall LOS protection cuts chance by >=75% and max range by 50% (AG-005 calibrated open~0.44 vs wall~0.04 at 1.0m)
            var openChance = DismembermentModel.EvaluateBlastDismemberment(AnatomicalRegion.Hand, 1.0f, 1.0f, hasLineOfSight: true, alreadyDead: false, rng01: 0.35f);
            var wallChance = DismembermentModel.EvaluateBlastDismemberment(AnatomicalRegion.Hand, 1.0f, 1.0f, hasLineOfSight: false, alreadyDead: false, rng01: 0.35f);
            Assert(openChance.ShouldSever && !wallChance.ShouldSever && wallChance.SeverChance <= openChance.SeverChance * 0.25f + 0.01f,
                $"Solid wall must heavily suppress sever chance (open={openChance.SeverChance:0.00} vs wall={wallChance.SeverChance:0.00})");
        }

        private static void TestRegressionDeformationHeadCapArmorAndClusterSplit()
        {
            // 1. Multi-hit head crater stays compact (multiEntryCapR=2.6cm, multiEntryCapD=1.8cm) — never half-face pit!
            var tracker = new WoundClusterTracker();
            SimVec3 headSpot = new SimVec3(0.01f, 0.02f, 0.08f);
            SimVec3 dir = new SimVec3(0f, 0f, -1f);
            ClusterPerforationState lastHead = default;
            for (int i = 0; i < 4; i++)
                lastHead = tracker.RecordImpact(AnatomicalRegion.Head, 0, headSpot, dir, 2.2f, stoppedByArmor: false);
            var multiHead = DeformationModel.ComputeImpactDeformation(AnatomicalRegion.Head, 2.2f, isExitWound: false, isBluntArmorDent: false, boneFractured: false, in lastHead);
            Assert(multiHead.CraterRadiusMeters <= 0.0265f && multiHead.CraterDepthMeters <= 0.0185f,
                $"Multi-hit head entry crater must stay bounded <=2.6cm (r={multiHead.CraterRadiusMeters:0.000}, d={multiHead.CraterDepthMeters:0.000})");

            // 2. Blunt armor dent on Chest/Head never punches through-hole, never kinks limb bone, never ejects bone shards
            var armorDent = DeformationModel.ComputeImpactDeformation(AnatomicalRegion.Chest, 5.0f, isExitWound: false, isBluntArmorDent: true, boneFractured: false, in lastHead);
            Assert(!armorDent.PunchThroughHole && !armorDent.ShouldKinkBone && !armorDent.EjectRibOrBoneShards,
                "Armor dent must never punch through-hole, kink bone, or eject bone shards");

            // 3. Impacts > 7.2cm apart on Chest form separate clusters instead of falsely triggering ThroughPerforation
            var chestTracker = new WoundClusterTracker();
            var c1 = chestTracker.RecordImpact(AnatomicalRegion.Chest, 0, new SimVec3(-0.10f, 0.05f, 0.10f), dir, 1.3f, false);
            var c2 = chestTracker.RecordImpact(AnatomicalRegion.Chest, 0, new SimVec3(0.10f, 0.05f, 0.10f), dir, 1.3f, false);
            var c3 = chestTracker.RecordImpact(AnatomicalRegion.Chest, 0, new SimVec3(0.00f, -0.10f, 0.10f), dir, 1.3f, false);
            Assert(chestTracker.Clusters.Count == 3 && c1.HitCount == 1 && c2.HitCount == 1 && c3.HitCount == 1 && c3.Stage != PerforationStage.ThroughPerforation,
                $"Spread-out chest hits (>7.2cm apart) must remain 3 distinct clusters without false perforation (count={chestTracker.Clusters.Count}, stage={c3.Stage})");
        }

        private static void TestRegressionWoundAnimAndPoseArbiterSeparation()
        {
            // 1. ArmShoulder & ChestLung: single-arm clutch (!ClutchWithBothHands) with Active=true
            var armWa = new WoundAnimationModel();
            armWa.Trigger(WoundAnimKind.ArmShoulder, 1.5f, limbSide: 1);
            var armSnap = armWa.Step(0.2f, 0.5f, 0.9f, 0.9f, isDead: false);
            Assert(armSnap.Active && armSnap.Kind == WoundAnimKind.ArmShoulder && armSnap.ClutchWithOffHand && !armSnap.ClutchWithBothHands && armSnap.DropTwoHandWeapon,
                "ArmShoulder must be active with off-hand clutch and weapon drop at 0.2s");

            var lungWa = new WoundAnimationModel();
            lungWa.Trigger(WoundAnimKind.ChestLung, 1.9f, limbSide: -1);
            var lungSnap = lungWa.Step(0.3f, 0.5f, 0.9f, 0.9f, isDead: false);
            Assert(lungSnap.Active && lungSnap.Kind == WoundAnimKind.ChestLung && lungSnap.ClutchWithOffHand && !lungSnap.ClutchWithBothHands && lungSnap.ExtraBleedMlPerSec > 10f,
                "ChestLung must be active with off-hand clutch and internal bleed");

            // 2. PoseArbiter: SevereOrganClutch (ChestLung at t=0.3s) cleanly suppresses overlapping HitReactionRetreat & SelfAidBandaging!
            var arb = new PoseArbiterModel();
            var pose = arb.Evaluate(10.0f, new PoseArbiterInput
            {
                ActiveWoundKind = WoundAnimKind.ChestLung,
                ActiveWoundAgeSec = 0.3f,
                ActiveHitReactionMove = true,
                IsPerformingSelfAid = true,
                InjurySeverity = 0.45f,
                NearestEnemyDist = 35f
            });
            Assert(pose.WinningState == ExclusivePoseState.SevereOrganClutch && pose.CancelActiveSelfAid && pose.ClearSurrenderHands,
                $"Active ChestLung clutch must win exclusively over HitReactionRetreat & SelfAid (got {pose.WinningState})");

            // 3. After acute organ clutch window (t=3.0s >= 2.6s), HitReactionRetreat takes over without overlap
            var afterClutch = arb.Evaluate(12.7f, new PoseArbiterInput
            {
                ActiveWoundKind = WoundAnimKind.ChestLung,
                ActiveWoundAgeSec = 3.0f,
                ActiveHitReactionMove = true,
                InjurySeverity = 0.45f,
                NearestEnemyDist = 35f
            });
            Assert(afterClutch.WinningState == ExclusivePoseState.HitReactionRetreat,
                $"After 2.6s ChestLung acute phase, HitReactionRetreat must resume cleanly (got {afterClutch.WinningState})");
        }

        private static void TestRegressionMed001HemostasisAndSafety()
        {
            // 1. Tourniquet must NOT occlude torso/chest/head arterial bleeding!
            var torsoBleed = new MedicalModel();
            torsoBleed.InflictWound(WoundZoneKind.Chest, 1.2f, arterial: true, venous: false);
            float beforeTq = torsoBleed.TorsoArterialRate;
            torsoBleed.ApplyTourniquet();
            Assert(!torsoBleed.TourniquetApplied && torsoBleed.TorsoArterialRate == beforeTq && torsoBleed.HasUncontrolledArterialBleed,
                $"Tourniquet must NOT stop chest arterial bleed (tq={torsoBleed.TourniquetApplied}, rate={torsoBleed.TorsoArterialRate:0.0})");

            // 2. Second extremity arterial wound MUST reset TourniquetApplied (cannot be masked by old tourniquet!)
            var reWounded = new MedicalModel();
            reWounded.InflictWound(WoundZoneKind.Leg, 1.0f, arterial: true, venous: false);
            reWounded.ApplyTourniquet();
            Assert(reWounded.TourniquetApplied && !reWounded.HasUncontrolledArterialBleed,
                "First leg arterial bleed must be controlled by tourniquet");
            reWounded.InflictWound(WoundZoneKind.Arm, 1.0f, arterial: true, venous: false);
            Assert(!reWounded.TourniquetApplied && reWounded.HasUncontrolledArterialBleed,
                "New extremity arterial wound MUST clear TourniquetApplied and mark uncontrolled arterial bleed!");

            // 3. Commutativity: Tourniquet+Bandage vs Bandage+Tourniquet produce identical full extremity arterial hemostasis
            var tqThenBand = new MedicalModel();
            tqThenBand.InflictWound(WoundZoneKind.Leg, 1.2f, arterial: true, venous: false);
            tqThenBand.ApplyTourniquet();
            tqThenBand.ApplyBandage();

            var bandThenTq = new MedicalModel();
            bandThenTq.InflictWound(WoundZoneKind.Leg, 1.2f, arterial: true, venous: false);
            bandThenTq.ApplyBandage();
            bandThenTq.ApplyTourniquet();

            Assert(tqThenBand.ExtremityArterialRate == 0f && bandThenTq.ExtremityArterialRate == 0f
                && !tqThenBand.HasUncontrolledArterialBleed && !bandThenTq.HasUncontrolledArterialBleed,
                $"Tourniquet+Bandage must be commutative (A={tqThenBand.ExtremityArterialRate:0.0}, B={bandThenTq.ExtremityArterialRate:0.0})");

            // 4. NaN/Inf/negative input sanitization + zero bleed rate on death tick + corpse treatment blocked
            var safety = new MedicalModel();
            safety.InflictWound(WoundZoneKind.Leg, float.NaN, arterial: false, venous: true);
            safety.SyncExternalBloodLoss(float.NegativeInfinity, dead: false);
            safety.ApplyMedicTreatment(float.NaN);
            var safeSnap = safety.Step(float.NaN, false, true);
            Assert(!float.IsNaN(safeSnap.BloodLostMl) && !float.IsNaN(safeSnap.BleedRateMlPerSec) && !float.IsNaN(safeSnap.Shock),
                "NaN/Inf inputs must never poison MedicalModel state");

            var lethal = new MedicalModel();
            lethal.InflictWound(WoundZoneKind.Chest, 1.5f, arterial: true, venous: false);
            lethal.SyncExternalBloodLoss(MedicalModel.FatalBloodLossMl + 100f, dead: false);
            var deadSnap = lethal.Step(0.1f, false, true);
            Assert(lethal.IsDead && deadSnap.Status == EvacStatus.Deceased && deadSnap.BleedRateMlPerSec == 0f,
                $"Dead soldier must report BleedRateMlPerSec == 0 (got {deadSnap.BleedRateMlPerSec:0.00})");
            float lostAtDeath = deadSnap.BloodLostMl;
            lethal.ApplyMedicTreatment(1000f);
            Assert(lethal.IsDead && lethal.BloodLostMl == lostAtDeath && !lethal.Stabilized,
                "Dead corpse must reject ApplyMedicTreatment");
        }

        private static void TestRegressionBal001To003LethalityCurvesAndSafety()
        {
            // 1. BAL-001: Anti-materiel / magnum tier (.338 Lapua AWM E=5.69..6.74, .50 BMG Barrett M82 E=9.47..11.14)
            //    Always pierces chest plate & helmet on Hit 1 even at grazing angle, and chest hit is InstantLethal!
            var awmPlate = LethalityModel.EvaluateArmor(true, false, true, false, 0, 6.2f, incidenceDot: 0.25f, rng01: 0.99f);
            var bmgHelm = LethalityModel.EvaluateArmor(false, true, false, true, 0, 10.2f, incidenceDot: 0.20f, rng01: 0.99f);
            Assert(awmPlate.Outcome == ArmorOutcome.PenetratedPlate && awmPlate.KnockdownForce && awmPlate.PlateDamageAdded == 3,
                $"AWM .338 (E=6.2) must pierce plate on Hit 1 regardless of angle/rng (got {awmPlate.Outcome})");
            Assert(bmgHelm.Outcome == ArmorOutcome.PenetratedHelmet && bmgHelm.KnockdownForce,
                $".50 BMG (E=10.2) must pierce helmet on Hit 1 regardless of grazing angle (got {bmgHelm.Outcome})");

            var awmChest = LethalityModel.EvaluatePenetratingTorsoHit(true, false, awmPlate.ResidualEnergy, 0f, hitVitalOrgan: false, isCivilian: false);
            var bmgPelvis = LethalityModel.EvaluatePenetratingTorsoHit(false, true, 9.0f, 0f, hitVitalOrgan: false, isCivilian: false);
            Assert(awmChest.InstantLethal && awmChest.ForceCollapse, "AWM .338 (E=6.2) penetrating plate+chest hit must be 1-shot InstantLethal");
            Assert(bmgPelvis.InstantLethal && bmgPelvis.ForceCollapse, ".50 BMG penetrating pelvis hit must be 1-shot InstantLethal");

            // 2. BAL-002: 12ga 00 buckshot pellets (E < 0.80f) must NOT consume plate durability (PlateDamageAdded == 0)
            //    so a 9-pellet shotgun volley never shatters a Level IV rifle plate!
            int plateHits = 0;
            for (int pellet = 0; pellet < 9; pellet++)
            {
                var buck = LethalityModel.EvaluateArmor(true, false, true, false, plateHits, impactEnergy: 0.65f, incidenceDot: 0.95f, rng01: 0.50f);
                Assert(buck.Outcome == ArmorOutcome.StoppedByPlate && buck.PlateDamageAdded == 0,
                    $"Buckshot pellet #{pellet} (E=0.65) must stop on intact plate with PlateDamageAdded=0 (got {buck.Outcome}, dmg={buck.PlateDamageAdded})");
                plateHits += buck.PlateDamageAdded;
            }
            // Low-energy torso scaling (< 1.28f): spent buckshot at 150m (E=0.15) deals much less trauma than 9mm (E=1.00)
            var spentPellet = LethalityModel.EvaluatePenetratingTorsoHit(true, false, 0.15f, 0f, false, false);
            var close9mm = LethalityModel.EvaluatePenetratingTorsoHit(true, false, 1.00f, 0f, false, false);
            Assert(spentPellet.ExtraTrauma < close9mm.ExtraTrauma * 0.35f && spentPellet.ExtraBloodLossMl < close9mm.ExtraBloodLossMl * 0.35f,
                $"Spent pellet (E=0.15: {spentPellet.ExtraTrauma:0.0}) must scale well below 9mm (E=1.00: {close9mm.ExtraTrauma:0.0})");

            // 3. BAL-003: Smooth SVD 1-shot AP probability curve (45% at E=3.50 -> 68% at E>=3.85), while .50 AE (3.29) stays 0%
            var deagle = LethalityModel.EvaluateArmor(true, false, true, false, 0, 3.29f, 0.95f, rng01: 0.01f);
            var svd200mHit = LethalityModel.EvaluateArmor(true, false, true, false, 0, 3.50f, 0.90f, rng01: 0.40f);
            var svd200mStop = LethalityModel.EvaluateArmor(true, false, true, false, 0, 3.50f, 0.90f, rng01: 0.50f);
            Assert(deagle.Outcome == ArmorOutcome.StoppedByPlate, ".50 AE (E=3.29 < 3.50) must NOT get 1-shot AP plate pierce");
            Assert(svd200mHit.Outcome == ArmorOutcome.PenetratedPlate && svd200mStop.Outcome == ArmorOutcome.StoppedByPlate,
                $"SVD at 200m (E=3.50) must have ~45% 1-shot AP chance (0.40=>{svd200mHit.Outcome}, 0.50=>{svd200mStop.Outcome})");
            Assert(svd200mStop.BackfaceTrauma <= 68f, $"SVD backface trauma must stay capped <=68 (got {svd200mStop.BackfaceTrauma:0.0})");

            // 4. NaN / Infinity / negative guards
            var nanArmor = LethalityModel.EvaluateArmor(true, false, true, true, -3, float.NaN, float.NaN, float.NaN);
            var negArmor = LethalityModel.EvaluateArmor(true, false, true, true, -1, -2.5f, 1f, 0.5f);
            var nanTorso = LethalityModel.EvaluatePenetratingTorsoHit(true, false, float.PositiveInfinity, float.NaN, true, false);
            Assert(nanArmor.Outcome == ArmorOutcome.NoArmor && nanArmor.ResidualEnergy == 0f
                && negArmor.Outcome == ArmorOutcome.NoArmor && negArmor.ResidualEnergy == 0f
                && nanTorso.ExtraTrauma == 0f && !nanTorso.InstantLethal,
                "NaN/Inf/negative energy inputs must degrade safely to zero effect");
        }

        private static void TestRegressionMed002And003InterventionsAndCasevac()
        {
            // 1. ApplyChestSeal clears early HasChestTrauma and stops tension pneumothorax progression;
            //    unsealed chest trauma progresses to HasTensionPneumothorax -> resolved by ApplyNeedleDecompression
            var sealedChest = new MedicalModel();
            sealedChest.InflictWound(WoundZoneKind.Chest, 0.9f, arterial: false, venous: false);
            Assert(sealedChest.HasChestTrauma && !sealedChest.HasTensionPneumothorax, "Initial chest hit should cause open chest trauma");
            sealedChest.ApplyChestSeal();
            var sealedSnap = sealedChest.Step(70f, false, true);
            Assert(!sealedSnap.HasChestTrauma && !sealedSnap.HasTensionPneumothorax && sealedSnap.ChestSealApplied,
                "Chest seal applied before tension pneumothorax must clear chest trauma and prevent progression");

            var unsealedChest = new MedicalModel();
            unsealedChest.InflictWound(WoundZoneKind.Chest, 0.9f, arterial: false, venous: false);
            MedicalSnapshot tpSnap = default;
            for (int i = 0; i < 80; i++) tpSnap = unsealedChest.Step(1.0f, false, true);
            Assert(tpSnap.HasTensionPneumothorax && tpSnap.HasChestTrauma,
                $"Unsealed chest trauma must progress to tension pneumothorax (sev={unsealedChest.ChestTraumaSeverity:0.00})");
            unsealedChest.ApplyNeedleDecompression();
            var needleSnap = unsealedChest.Step(0.1f, false, true);
            Assert(!needleSnap.HasTensionPneumothorax && !needleSnap.HasChestTrauma,
                "Needle decompression must relieve tension pneumothorax and chest trauma");

            // 2. ApplySplint clears HasLegFracture while preserving realistic post-splint limp (LegDamage > 0, Mobility < 1)
            var legMed = new MedicalModel();
            legMed.InflictWound(WoundZoneKind.Leg, 1.30f, arterial: false, venous: false); // LegDamage = 0.624 >= 0.60
            var beforeSplint = legMed.Step(0.1f, exposedToEnemy: true, inCover: false);
            Assert(beforeSplint.HasLegFracture && beforeSplint.NeedsCasevacDrag && beforeSplint.Status == EvacStatus.NeedsCasevacDrag,
                $"LegDamage >= 0.60 ({beforeSplint.LegDamage:0.00}) must set HasLegFracture and NeedsCasevacDrag when exposed");
            legMed.ApplySplint();
            var afterSplint = legMed.Step(0.1f, exposedToEnemy: false, inCover: true);
            Assert(!afterSplint.HasLegFracture && afterSplint.SplintApplied && afterSplint.LegDamage > 0.2f && afterSplint.MobilityMultiplier < 0.92f,
                $"Splint must clear fracture while preserving realistic limp (legDmg={afterSplint.LegDamage:0.00}, mob={afterSplint.MobilityMultiplier:0.00})");

            // 3. ApplyAnalgesic reduces EffectivePain & AimPenaltyDeg without stopping bleeding
            var painMed = new MedicalModel();
            painMed.InflictWound(WoundZoneKind.Arm, 1.0f, arterial: false, venous: true);
            var prePain = painMed.Step(0.1f, false, true);
            painMed.ApplyAnalgesic(0.80f);
            var postPain = painMed.Step(0.1f, false, true);
            Assert(postPain.EffectivePain < prePain.EffectivePain * 0.5f && postPain.AimPenaltyDeg < prePain.AimPenaltyDeg && postPain.BleedRateMlPerSec > 5f,
                "Analgesic must lower EffectivePain & AimPenaltyDeg while leaving active bleeding untouched");

            // 4. ApplyFluidResuscitation restores blood volume & lowers shock without healing pneumothorax or leg fracture
            unsealedChest.InflictWound(WoundZoneKind.Chest, 0.9f, arterial: false, venous: false);
            unsealedChest.InflictWound(WoundZoneKind.Leg, 1.30f, arterial: false, venous: false);
            unsealedChest.SyncExternalBloodLoss(1400f, dead: false);
            unsealedChest.ApplyFluidResuscitation(750f);
            var fluidSnap = unsealedChest.Step(0.1f, false, true);
            Assert(fluidSnap.BloodLostMl < 700f && fluidSnap.HasChestTrauma && fluidSnap.HasLegFracture,
                "Fluid resuscitation must restore volume without magically healing chest trauma or leg fracture");

            // 5. CriticalUnconscious in open has NeedsCasevacDrag=true & MobilityMultiplier=0; Stabilized triage stays <= 18
            var unc = new MedicalModel();
            unc.SyncExternalBloodLoss(1850f, dead: false);
            var uncSnap = unc.Step(0.1f, exposedToEnemy: true, inCover: false);
            Assert(uncSnap.Status == EvacStatus.CriticalUnconscious && uncSnap.NeedsCasevacDrag && uncSnap.MobilityMultiplier == 0f,
                $"Exposed CriticalUnconscious must have NeedsCasevacDrag=true & Mobility=0 (got {uncSnap.Status}, drag={uncSnap.NeedsCasevacDrag}, mob={uncSnap.MobilityMultiplier:0.00})");

            var stableMinor = new MedicalModel();
            stableMinor.InflictWound(WoundZoneKind.Arm, 0.9f, arterial: false, venous: false);
            stableMinor.ApplyMedicTreatment(500f);
            var stableSnap = stableMinor.Step(0.1f, false, true);
            var activeBleeder = new MedicalModel();
            activeBleeder.InflictWound(WoundZoneKind.Leg, 1.0f, arterial: true, venous: false);
            var bleedSnap = activeBleeder.Step(0.1f, true, false);
            Assert(stableSnap.TriagePriority <= 18f && bleedSnap.TriagePriority > stableSnap.TriagePriority + 40f,
                $"Stabilized casualty ({stableSnap.TriagePriority:0.0}) must never outrank active arterial bleeder ({bleedSnap.TriagePriority:0.0})");

            // 6. EvaluateCasevacScore: rejects captive / inCover / alreadyDragged / deceased; medic beats rifleman range & suppression
            var baseCasevac = new CasevacEvalInput
            {
                CasualtyMedical = uncSnap,
                VanillaNeedsRescue = true,
                CasualtyInCover = false,
                CasualtyIsCaptive = false,
                CasualtyAlreadyDragged = false,
                DistanceM = 34f,
                BaseRescueRadiusM = 18f,
                RescuerIsMedic = true,
                RescuerSuppression = 0.25f,
                RescuerSeverity = 0.1f
            };
            float medicScore34m = MedicalModel.EvaluateCasevacScore(in baseCasevac);
            var rifleman34m = baseCasevac; rifleman34m.RescuerIsMedic = false;
            var captive = baseCasevac; captive.CasualtyIsCaptive = true;
            var covered = baseCasevac; covered.CasualtyInCover = true;
            var dragged = baseCasevac; dragged.CasualtyAlreadyDragged = true;
            var highSupp = baseCasevac; highSupp.RescuerSuppression = 0.92f;
            Assert(medicScore34m > 0f && MedicalModel.EvaluateCasevacScore(in rifleman34m) == 0f,
                $"Medic must rescue at 34m ({medicScore34m:0.0}) while rifleman stops at 30m ({MedicalModel.EvaluateCasevacScore(in rifleman34m):0.0})");
            Assert(MedicalModel.EvaluateCasevacScore(in captive) == 0f
                && MedicalModel.EvaluateCasevacScore(in covered) == 0f
                && MedicalModel.EvaluateCasevacScore(in dragged) == 0f
                && MedicalModel.EvaluateCasevacScore(in highSupp) == 0f,
                "EvaluateCasevacScore must strictly reject captive, in-cover, already-dragged, and heavily suppressed rescuers");
        }

        private static void TestWeaponReliabilityHeatAndJamming()
        {
            // 1. Clean weapon up through 1 full 30-rd magazine (native Heat ~0.84 <= 0.90) MUST have 0% jam probability!
            float coldClean = WeaponReliabilityModel.ComputeJamChance(0.50f, 0.0f, WeaponJamMode.Rare, false, false, false, false);
            float oneMagClean = WeaponReliabilityModel.ComputeJamChance(0.88f, 0.0f, WeaponJamMode.Realism, false, false, false, false);
            Assert(coldClean == 0f && oneMagClean == 0f,
                $"Clean rifle through 1 full mag must have 0% jam chance (cold={coldClean:0.000}, oneMag={oneMagClean:0.000})");

            // 2. Thermal dispersion bloom stays 1.0x below 0.45 and rises smoothly above 0.45
            float coolDisp = WeaponReliabilityModel.ComputeHeatDispersionMultiplier(0.30f, WeaponJamMode.Rare, false);
            float hotDisp = WeaponReliabilityModel.ComputeHeatDispersionMultiplier(0.95f, WeaponJamMode.Rare, false);
            float mgHotDisp = WeaponReliabilityModel.ComputeHeatDispersionMultiplier(0.95f, WeaponJamMode.Rare, true);
            Assert(coolDisp == 1f && hotDisp > 1.25f && mgHotDisp < hotDisp,
                $"Expected heat dispersion bloom (cool={coolDisp:0.00}, hot={hotDisp:0.00}, mg={mgHotDisp:0.00})");

            // 3. Red-hot / ground-dropped rifle can rarely jam; AI auto-clears within 1.4..2.2s and gets post-clear grace!
            var st = new WeaponReliabilityState();
            WeaponReliabilityModel.OnDroppedToGround(ref st, 0.25f);
            Assert(st.Dirtiness01 >= 0.24f && st.Dirtiness01 <= 0.65f, "Dropped weapon must accumulate bounded dirtiness");

            var jamInp = new WeaponShotReliabilityInput
            {
                Mode = WeaponJamMode.Rare,
                ExternalHeat01 = 0.96f,
                NowSec = 10f,
                Rpm = 700f,
                IsPlayerControlled = false,
                InfiniteAmmo = false,
                Rng01 = 0.0001f,
                AiClearRng01 = 0.5f
            };
            var rJam = WeaponReliabilityModel.EvaluateShot(ref st, in jamInp);
            Assert(rJam.ShotBlockedByJam && rJam.NewlyJammed && st.IsJammed, "Red-hot dirty rifle must jam on rare low roll");
            Assert(rJam.JamChance <= 0.015f, $"Rare mode jam chance must stay rare (<=1.5%), got {rJam.JamChance:0.0000}");

            jamInp.NowSec = 11.0f; // 1.0s < 1.8s AI clear time -> still jammed
            var rStill = WeaponReliabilityModel.EvaluateShot(ref st, in jamInp);
            Assert(rStill.ShotBlockedByJam && !rStill.AutoCleared, "AI must still be clearing jam at +1.0s");

            jamInp.NowSec = 12.1f; // > 1.8s -> auto-clears cleanly, wipes 75% grit & grants 22s post-clear grace!
            var rClear = WeaponReliabilityModel.EvaluateShot(ref st, in jamInp);
            Assert(!rClear.ShotBlockedByJam && rClear.AutoCleared && !st.IsJammed, "AI must auto-clear jam cleanly after window");
            Assert(st.Dirtiness01 < WeaponReliabilityModel.CleanDirtThreshold,
                $"Clearing jam should clean single-drop grit below threshold ({st.Dirtiness01:0.000})");

            // Repeat shot 5s later while still red-hot MUST NOT re-jam during 22s grace period!
            jamInp.NowSec = 17.0f;
            jamInp.ExternalHeat01 = 0.99f;
            jamInp.Rng01 = 0.00001f;
            var rGrace = WeaponReliabilityModel.EvaluateShot(ref st, in jamInp);
            Assert(!rGrace.ShotBlockedByJam && rGrace.JamChance == 0f,
                $"Post-clear grace window must prevent repeat-jam spam (got blocked={rGrace.ShotBlockedByJam}, chance={rGrace.JamChance:0.000})");

            // 4. OnPickedUp clears leftover dead-owner jam & grants 8s pickup grace
            st.IsJammed = true;
            WeaponReliabilityModel.OnPickedUp(ref st, nowSec: 50f);
            Assert(!st.IsJammed && st.JamGraceUntilSec >= 58f, "OnPickedUp must clear leftover jam and grant pickup grace");

            // 5. InfiniteAmmo & Off bypass + NaN safety
            var infInp = jamInp; infInp.InfiniteAmmo = true; infInp.ExternalHeat01 = float.NaN;
            var rInf = WeaponReliabilityModel.EvaluateShot(ref st, in infInp);
            Assert(!rInf.ShotBlockedByJam && rInf.DispersionMultiplier == 1f && !float.IsNaN(rInf.EffectiveHeat01),
                "InfiniteAmmo/NaN must bypass jams safely");
        }

        private static string FindModSourceDirectory()
        {
            string[] startDirs = { AppContext.BaseDirectory, Directory.GetCurrentDirectory() };
            for (int s = 0; s < startDirs.Length; s++)
            {
                string cur = startDirs[s];
                for (int depth = 0; depth < 8 && !string.IsNullOrEmpty(cur); depth++)
                {
                    string candidate = Path.Combine(cur, "DummyWarMod");
                    if (Directory.Exists(candidate) && File.Exists(Path.Combine(candidate, "DummyWarMod.csproj")))
                        return candidate;
                    cur = Directory.GetParent(cur)?.FullName;
                }
            }
            throw new Exception("Could not locate DummyWarMod source directory for source-invariant checks");
        }

        private static string ReadCombinedMatchingFiles(string dir, string pattern)
        {
            string[] files = Directory.GetFiles(dir, pattern, SearchOption.TopDirectoryOnly);
            Assert(files.Length > 0, $"No source files matched {pattern} in {dir}");
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            return string.Join("\n", Array.ConvertAll(files, File.ReadAllText));
        }

        private static void TestRegressionRuntimeSourceInvariantsAndApiGuard()
        {
            string modDir = FindModSourceDirectory();
            string tacticsDir = Path.Combine(modDir, "Tactics");
            string testLabDir = Path.Combine(modDir, "TestLab");

            // Read across partial-split patterns so @refactor-core decompositions stay seamlessly covered
            string patchesSrc = ReadCombinedMatchingFiles(tacticsDir, "TacticalPatches*.cs");
            string tcmSrc = ReadCombinedMatchingFiles(tacticsDir, "TacticalCombatManager*.cs");
            string testLabSrc = ReadCombinedMatchingFiles(testLabDir, "TestLab*.cs");

            // 1. ConsiderSurrender: must default canSee = false (never true!) before reflection call
            int csIdx = patchesSrc.IndexOf("Patch_CombatBrain_ConsiderSurrender", StringComparison.Ordinal);
            Assert(csIdx >= 0, "Missing Patch_CombatBrain_ConsiderSurrender");
            string csWindow = patchesSrc.Substring(csIdx, Math.Min(6000, patchesSrc.Length - csIdx));
            Assert(csWindow.Contains("bool canSee = false;") && !csWindow.Contains("bool canSee = true;"),
                "ConsiderSurrender must initialize canSee = false (reflection failure must never grant wallhack vision!)");

            // 2. HearShot: must apply suppressed 0.2f range even in small battles (no CombatBrain.All.Count < 24 bypass!)
            int hsIdx = patchesSrc.IndexOf("Patch_CombatBrain_HearShot", StringComparison.Ordinal);
            Assert(hsIdx >= 0, "Missing Patch_CombatBrain_HearShot");
            string hsWindow = patchesSrc.Substring(hsIdx, Math.Min(2500, patchesSrc.Length - hsIdx));
            Assert(hsWindow.Contains("suppressed ? 0.2f : 1f") && !hsWindow.Contains("All.Count < 24"),
                "HearShot must enforce suppressed 0.2f hearing range in small battles without < 24 bypass");

            // 3. WantsSelfAid / SelfAid: must pass real ReadOpenBleeding + NextOpenFieldAidBlockUntil cooldown (never 0.25f hardcode)
            int saIdx = patchesSrc.IndexOf("Patch_CombatBrain_SelfAid", StringComparison.Ordinal);
            Assert(saIdx >= 0, "Missing Patch_CombatBrain_SelfAid");
            string saWindow = patchesSrc.Substring(saIdx, Math.Min(1600, patchesSrc.Length - saIdx));
            Assert(saWindow.Contains("ReadOpenBleeding(__instance)") && saWindow.Contains("NextOpenFieldAidBlockUntil"),
                "SelfAid must use real ReadOpenBleeding(__instance) and NextOpenFieldAidBlockUntil cooldown");

            // 4. SevereOrganClutch in Patch_CombatBrain_Tick_NeckClutch: must end with `return;` so HitReaction never overwrites body.Orders
            int orgIdx = patchesSrc.IndexOf("ExclusivePoseState.SevereOrganClutch", StringComparison.Ordinal);
            Assert(orgIdx >= 0, "Missing SevereOrganClutch block in TacticalPatches");
            int prio5Idx = patchesSrc.IndexOf("// Priority 5:", orgIdx, StringComparison.Ordinal);
            Assert(prio5Idx > orgIdx, "Missing Priority 5 boundary after SevereOrganClutch");
            string orgBlock = patchesSrc.Substring(orgIdx, prio5Idx - orgIdx);
            Assert(Regex.IsMatch(orgBlock, @"body\.Orders\s*=\s*o;\s*return;"),
                "SevereOrganClutch block must end with `body.Orders = o; return;` to prevent HitReaction overwrite");

            // 5. TacticalCombatManager: single BreakBone call, no raw target.Rifle.Drop, no Time.frameCount, parity alternation & full Y-key input
            int breakBoneCount = Regex.Matches(tcmSrc, @"\btarget\.BreakBone\(").Count;
            Assert(breakBoneCount == 1, $"Expected exactly 1 target.BreakBone call in TacticalCombatManager, found {breakBoneCount}");
            Assert(!tcmSrc.Contains("target.Rifle.Drop("), "TacticalCombatManager must route weapon drops through WeaponDropPickupSystem.DropWeaponToWorld");
            Assert(!Regex.IsMatch(tcmSrc, @"\bTime\.frameCount\b"), "TacticalCombatManager must not use Time.frameCount (breaks --seed determinism)");
            Assert(tcmSrc.Contains("tacticalStepParity") && tcmSrc.Contains("coordStepParity"),
                "TacticalCombatManager must alternate team traversal order via tacticalStepParity & coordStepParity");

            int yIdx = tcmSrc.IndexOf("void HandlePlayerPrisonerInput(", StringComparison.Ordinal);
            Assert(yIdx >= 0, "Missing void HandlePlayerPrisonerInput(");
            string yWindow = tcmSrc.Substring(yIdx, Math.Min(14000, tcmSrc.Length - yIdx));
            Assert(yWindow.Contains("Archetype =") && yWindow.Contains("MatchElapsedSec =")
                && yWindow.Contains("CommanderRallyActive =") && yWindow.Contains("CommissarDeterrenceActive ="),
                "Y-key HandlePlayerPrisonerInput must pass Archetype, MatchElapsedSec, CommanderRallyActive & CommissarDeterrenceActive");

            // 6. TestLab invariants: symmetric spawner, medic at count >= 4, 14400s duration cap, loose rifle & civilian cleanup
            Assert(testLabSrc.Contains("SpawnOpposingFormations") && testLabSrc.Contains("Vector3 rightB = -right"),
                "TestLab must spawn opposing formations symmetrically with mirrored rightB = -right");
            Assert(testLabSrc.Contains("count >= 4 && count < 7") || testLabSrc.Contains("totalCount >= 4 && totalCount < 7"),
                "TestLab spawner must include a Medic in small 4..6 squads (fixes civilians Drag=0)");
            Assert(testLabSrc.Contains("14400f"),
                "TestLabConfig must allow --duration up to 14400s (4h)");
            Assert(testLabSrc.Contains("CarriedRifle") && testLabSrc.Contains("ClearAllCivilians"),
                "TestLab cleanup must destroy loose CarriedRifle and clear CivilianManager between runs");

            // 7. Stripped Unity API guard across all DummyWarMod .cs files (strips single-line // comments first)
            string[] allCs = Directory.GetFiles(modDir, "*.cs", SearchOption.AllDirectories);
            var strippedRegex = new Regex(
                @"\b(Mathf\.PI|Mathf\.Deg2Rad|Mathf\.Rad2Deg|NavMesh\.AllAreas|WaitForFixedUpdate|Resources\.UnloadUnusedAssets|AudioSource\.PlayDelayed)\b|\.transform\.root\b|\.Transform\.root\b",
                RegexOptions.Compiled);
            for (int i = 0; i < allCs.Length; i++)
            {
                string[] lines = File.ReadAllLines(allCs[i]);
                for (int ln = 0; ln < lines.Length; ln++)
                {
                    string codeOnly = Regex.Replace(lines[ln], @"//.*$", string.Empty);
                    var m = strippedRegex.Match(codeOnly);
                    Assert(!m.Success, $"Forbidden stripped Unity API `{m.Value}` at {Path.GetFileName(allCs[i])}:{ln + 1}");
                }
            }
        }

        private static void TestRegressionHotkeysAndSlungRifleRecovery()
        {
            string modDir = FindModSourceDirectory();
            string configSrc = File.ReadAllText(Path.Combine(modDir, "ModConfig.cs"));
            string uiSrc = File.ReadAllText(Path.Combine(modDir, "UI", "ModUI.cs"));
            string pluginSrc = File.ReadAllText(Path.Combine(modDir, "Plugin.cs"));
            string autopilotSrc = File.ReadAllText(Path.Combine(modDir, "Autopilot", "AutopilotManager.cs"));
            string testRoomSrc = File.ReadAllText(Path.Combine(modDir, "Maps", "TestRoomBuilder.cs"));
            string dropSrc = File.ReadAllText(Path.Combine(modDir, "Weapons", "WeaponDropPickupSystem.cs"));
            string tcmSrc = File.ReadAllText(Path.Combine(modDir, "Tactics", "TacticalCombatManager.cs"));

            // 1. Parse every default KeyCode bound under [Hotkeys] in ModConfig.cs and verify:
            //    - zero duplicate mod hotkeys
            //    - zero overlap with all vanilla CombatSandbox.Demo.Keys.Defaults (including T = SlowMotion!)
            var vanillaOccupied = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "W", "S", "A", "D", "LeftShift", "LeftControl", "Z", "Space",
                "R", "E", "H", "G", "B", "C",
                "Alpha1", "Alpha2", "Alpha3", "Alpha4", "Alpha5", "Alpha6",
                "Q", "X", "N", "V", "F", "T", "Tab",
                "Mouse0", "Mouse1", "Mouse2"
            };

            var matches = Regex.Matches(configSrc, @"cfg\.Bind\(\s*""Hotkeys""\s*,\s*""([^""]+)""\s*,\s*KeyCode\.([A-Za-z0-9_]+)");
            Assert(matches.Count == 9, $"Expected 9 KeyCode bindings in [Hotkeys], found {matches.Count}");

            var seenModKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < matches.Count; i++)
            {
                string entryName = matches[i].Groups[1].Value;
                string keyName = matches[i].Groups[2].Value;
                Assert(seenModKeys.Add(keyName), $"Duplicate mod hotkey KeyCode.{keyName} on {entryName}");
                Assert(!vanillaOccupied.Contains(keyName), $"Mod hotkey {entryName}=KeyCode.{keyName} collides with vanilla Keys.Defaults!");
                Assert(!Regex.IsMatch(keyName, @"^F\d+$"), $"Mod hotkey {entryName}=KeyCode.{keyName} must not use F-keys (user requested letter keys only)");
            }

            Assert(configSrc.Contains("KeybindLayoutVersion.Value < 3") && configSrc.Contains("KeybindLayoutVersion.Value = 3;"),
                "ModConfig must include one-time KeybindLayoutVersion v3 migration");

            // 2. Zero Cyrillic hotkey labels or hidden K->U alias anywhere in UI / notices / startup log
            string[] forbiddenLabels = { "F8 Л", "Л (K)", "(Л)", "Л / K", "K(Л)" };
            string[] checkedFiles = { configSrc, uiSrc, pluginSrc, autopilotSrc, testRoomSrc };
            for (int f = 0; f < checkedFiles.Length; f++)
            {
                for (int k = 0; k < forbiddenLabels.Length; k++)
                {
                    Assert(!checkedFiles[f].Contains(forbiddenLabels[k]),
                        $"Found forbidden legacy Cyrillic/mixed hotkey label '{forbiddenLabels[k]}'");
                }
            }
            Assert(!uiSrc.Contains("Input.GetKeyDown(KeyCode.U)"),
                "ModUI must not keep hidden KeyCode.U alias for Workbench");

            // 3. Slung-rifle recovery & living-owner slung exclusion invariants
            Assert(dropSrc.Contains("public static bool IsSlungOnLivingOwner("),
                "WeaponDropPickupSystem must expose IsSlungOnLivingOwner guard");
            Assert(Regex.Matches(dropSrc, @"IsSlungOnLivingOwner\(").Count >= 6,
                "WeaponDropPickupSystem must guard RegisterDropped, PruneDroppedList, UpdateHoveredWeapon, PickupWorldWeapon, FindNearestLooseWeapon & Patch_CarriedRifle_Drop");
            Assert(dropSrc.Contains("bool wasSlung = rifle.Slung;") && dropSrc.Contains("else if (wasSlung) rifle.Restore(smooth: false);"),
                "DropWeaponToWorld must detach sling joint cleanly before dropping a slung rifle");
            Assert(tcmSrc.Contains("RecoverStuckSlungOrStowedWeapon(b, st, dt)") && tcmSrc.Contains("FindOwnRecoverableWeapon("),
                "TacticalCombatManager must run RecoverStuckSlungOrStowedWeapon every tactical step");
        }

        private static void TestRegressionAud002Wpn001002AndMapOptWords()
        {
            // 1. AUD-002 (VoiceDirectorModel): physiology cutoff, combined trauma attenuation, PowCmd switch, channels/LRU, NaN safety
            Assert(VoiceDirectorModel.ShouldInterruptForPhysiology(VoiceCategory.BoneShatterScream, false, false, true, false, false, false),
                "Throat injury must interrupt active BoneShatterScream");
            Assert(VoiceDirectorModel.ShouldInterruptForPhysiology(VoiceCategory.WoundAgonyGroan, false, false, false, true, false, false),
                "Mouth/Jaw injury must interrupt active WoundAgonyGroan");
            Assert(VoiceDirectorModel.ShouldInterruptForPhysiology(VoiceCategory.BoneShatterScream, false, false, false, false, true, false),
                "Lung injury must interrupt loud BoneShatterScream");
            Assert(!VoiceDirectorModel.ShouldInterruptForPhysiology(VoiceCategory.ThroatChoke, false, false, true, false, false, false),
                "ThroatChoke itself must NOT be interrupted by throat injury while alive");
            Assert(VoiceDirectorModel.ShouldInterruptForPhysiology(VoiceCategory.ThroatChoke, true, false, true, false, false, false),
                "Death must interrupt even ThroatChoke");

            var vd = new VoiceDirectorModel();
            var throatOnly = vd.TryRequest(new VoiceRequest
            {
                SpeakerId = 1, Category = VoiceCategory.PainHit, DistanceToListener = 5f, NowSec = 10f,
                ThroatDamaged = true, VariantCount = 4, Seed = 1
            });
            var throatPlusLung = vd.TryRequest(new VoiceRequest
            {
                SpeakerId = 2, Category = VoiceCategory.PainHit, DistanceToListener = 5f, NowSec = 12f,
                ThroatDamaged = true, LungDamaged = true, VariantCount = 4, Seed = 2
            });
            Assert(throatOnly.Approved && throatPlusLung.Approved && throatPlusLung.VolumeMultiplier < throatOnly.VolumeMultiplier,
                $"Combined throat+lung trauma must attenuate further ({throatPlusLung.VolumeMultiplier:0.00} < {throatOnly.VolumeMultiplier:0.00})");

            // Immediate PowCmd switching + AssignedChannelIndex / UpdateChannelEndTime / ReleaseChannel
            var cmd1 = vd.TryRequest(new VoiceRequest { SpeakerId = 99, Category = VoiceCategory.PowCmdFollow, DistanceToListener = 1f, NowSec = 20f, VariantCount = 2, Seed = 10 });
            var cmd2 = vd.TryRequest(new VoiceRequest { SpeakerId = 99, Category = VoiceCategory.PowCmdKneel, DistanceToListener = 1f, NowSec = 20.5f, VariantCount = 2, Seed = 11 });
            Assert(cmd1.Approved && cmd2.Approved && cmd2.AssignedChannelIndex == cmd1.AssignedChannelIndex && cmd2.AssignedChannelIndex >= 0,
                "Player switching between distinct PowCmd* must reuse slot immediately");
            vd.UpdateChannelEndTime(cmd2.AssignedChannelIndex, 99, 25.0f);
            var blockedSame = vd.TryRequest(new VoiceRequest { SpeakerId = 99, Category = VoiceCategory.PainHit, DistanceToListener = 1f, NowSec = 23.0f, VariantCount = 3, Seed = 12 });
            Assert(!blockedSame.Approved, "Extended UpdateChannelEndTime must hold channel busy until 25s");
            vd.ReleaseChannel(cmd2.AssignedChannelIndex, 99);
            var afterRelease = vd.TryRequest(new VoiceRequest { SpeakerId = 99, Category = VoiceCategory.PainHit, DistanceToListener = 1f, NowSec = 23.1f, VariantCount = 3, Seed = 13 });
            Assert(afterRelease.Approved, "ReleaseChannel must free slot immediately");

            // 3-variant LRU never repeats back-to-back across speakers
            int prev3 = -1;
            for (int i = 0; i < 6; i++)
            {
                var p = vd.TryRequest(new VoiceRequest { SpeakerId = 500 + i, Category = VoiceCategory.PainHit, DistanceToListener = 6f, NowSec = 40f + i * 2f, VariantCount = 3, Seed = 77 + i });
                Assert(p.Approved && p.VariantIndex != prev3, $"3-variant LRU repeated clip {p.VariantIndex} at step {i}");
                prev3 = p.VariantIndex;
            }
            Assert(!vd.TryRequest(new VoiceRequest { SpeakerId = 600, Category = VoiceCategory.PainHit, DistanceToListener = float.NaN, NowSec = 60f, VariantCount = 3 }).Approved
                && !vd.TryRequest(new VoiceRequest { SpeakerId = 601, Category = VoiceCategory.PainHit, DistanceToListener = 5f, NowSec = float.NaN, VariantCount = 3 }).Approved,
                "NaN distance/time must be rejected cleanly");

            // 2. WPN-001 (BallisticsModel): token-safe material classifier + inverted normal ricochet + NaN safety
            Assert(BallisticsModel.ClassifyMaterial("Panel_Concrete_01", "Wall") == ObstacleMaterial.Concrete, "Panel must NOT misclassify as Glass");
            Assert(BallisticsModel.ClassifyMaterial("Street_Asphalt", "Road") == ObstacleMaterial.Concrete, "Street must NOT misclassify as Wood");
            Assert(BallisticsModel.ClassifyMaterial("Environment_Ground", "Env") == ObstacleMaterial.EarthSandbag, "Environment/Ground must NOT misclassify as SteelArmor");
            Assert(BallisticsModel.ClassifyMaterial("WindowSill_01", "Frame") == ObstacleMaterial.Concrete, "WindowSill must NOT misclassify as Glass");
            Assert(BallisticsModel.ClassifyMaterial("MetalDoor_Mat", "MetalDoor") == ObstacleMaterial.SheetMetal, "MetalDoor must classify as SheetMetal, not Wood");

            // Inverted backface normal (same hemisphere as dir): must flip normal and ricochet AWAY from surface, not into wall!
            SimVec3 gDir = new SimVec3(0.9945f, -0.1045f, 0f).Normalized();
            var invRic = BallisticsModel.EvaluateObstacleImpact(gDir, -SimVec3.Up, 820f, 0.004f, 0.5f, ObstacleMaterial.Concrete, false, 0.05f, SimVec3.Zero);
            Assert(invRic.Ricocheted && invRic.ExitDirection.Y > 0f, $"Inverted normal must still ricochet upward (y={invRic.ExitDirection.Y:0.00})");
            var nanImp = BallisticsModel.EvaluateObstacleImpact(gDir, SimVec3.Up, float.NaN, 0.004f, 0.5f, ObstacleMaterial.Concrete, false, float.NaN, SimVec3.Zero);
            Assert(!nanImp.Penetrated && !nanImp.Ricocheted && nanImp.ExitSpeed == 0f, "NaN impact speed must safely abort");

            // 3. WPN-002 (GrenadeDisciplineModel): empty cover blocked ("no_enemies_at_target") + NaN failsafe
            var emptyCover = new GrenadeThrowInput
            {
                MatchElapsedSec = 40f, SoldierInitialHoldSec = 20f, TimeSinceOwnThrowSec = 30f,
                TimeSinceTeamThrowSec = 15f, TimeSinceSectorThrowSec = 25f, TargetDist = 18f,
                EnemyCountAtTarget = 0, TargetInCoverOrBuilding = true,
                NearestFriendlyToTargetDist = 25f, NearestCivilianToTargetDist = 30f, Rng01 = 0.05f
            };
            var rEmpty = GrenadeDisciplineModel.EvaluateThrow(in emptyCover);
            Assert(!rEmpty.AllowThrow && rEmpty.Reason == "no_enemies_at_target", $"Empty cover must block grenade (got {rEmpty.Reason})");
            var nanDist = emptyCover; nanDist.EnemyCountAtTarget = 3; nanDist.NearestFriendlyToTargetDist = float.NaN;
            Assert(!GrenadeDisciplineModel.EvaluateThrow(in nanDist).AllowThrow, "NaN friendly distance must fail closed");

            // 4. PERF-003 (MapOptModel): word-boundary particle classification ("flash"/"splash"/"crash"/"farm" NOT culled as "ash"/"far")
            Assert(MapOptModel.ClassifyParticleSystem("MuzzleFlash", "Flash", false, false) == MapOptCategory.KeepTactical, "MuzzleFlash must NOT match 'ash'");
            Assert(MapOptModel.ClassifyParticleSystem("WaterSplash", "CrashFarm", false, false) == MapOptCategory.KeepTactical, "Splash/Crash/Farm must NOT match 'ash'/'far'");
            Assert(MapOptModel.ClassifyParticleSystem("Far Ash Cloud", "Atmosphere", false, false) == MapOptCategory.CullDistantSmoke, "Real 'Far Ash' must still cull");
        }

        private static void TestRegressionTac001To005AndPlayerSquadOrders()
        {
            // 1. TAC-001 (SquadIntelModel): 180-deg facing turn, Schmitt avoid + lease, finite target lock, CQB wall memory
            var intel = new SquadIntelModel();
            SimVec3 f0 = intel.FilterFacingDirection(new SimVec3(0f, 0f, 1f), 0.05f);
            SimVec3 f1 = intel.FilterFacingDirection(new SimVec3(0f, 0f, -1f), 0.05f);
            Assert(f0.Z > 0.99f && f1.Z < 0.99f, $"180-deg opposite facing must rotate smoothly instead of deadlocking (f1=({f1.X:0.00},{f1.Z:0.00}))");

            int side0 = intel.StabilizeAvoidTangentSign(0.25f, nowSec: 1.0f, fallbackInstanceId: 3);
            int sideMildFlip = intel.StabilizeAvoidTangentSign(-0.25f, nowSec: 1.8f, fallbackInstanceId: 3);
            int sideRenewed = intel.StabilizeAvoidTangentSign(0.10f, nowSec: 2.3f, fallbackInstanceId: 3);
            int sideStrongFlip = intel.StabilizeAvoidTangentSign(-0.45f, nowSec: 2.5f, fallbackInstanceId: 3);
            Assert(side0 == 1 && sideMildFlip == 1 && sideRenewed == 1 && sideStrongFlip == -1,
                $"Avoid tangent must hold +1 on mild -0.25/lease, flip to -1 on -0.45 (got {side0},{sideMildFlip},{sideRenewed},{sideStrongFlip})");

            Assert(intel.ShouldAcceptNewTarget(101, 24f, 999f, false, 10.0f), "Initial lock");
            Assert(intel.ShouldAcceptNewTarget(101, 24f, 24f, true, 11.1f), "Re-evaluating locked target valid");
            Assert(intel.ShouldAcceptNewTarget(102, 23f, 24f, true, 11.35f),
                "Re-evaluating same target must NOT extend targetLockedUntil forever past 1.25s");

            intel.ReceiveSquadCallout(1, SimVec3.Zero, new SimVec3(5f, 0f, 0f), 2, 0.2f, 0.8f, 20.0f, 77);
            intel.ReceiveSquadCallout(2, SimVec3.Zero, new SimVec3(55f, 0f, 0f), 1, 0.2f, 0.8f, 21.0f, 88);
            Assert(intel.CurrentReport.ReporterId == 1, "Closer active report (<3.5s) must not be overwritten by distant callout");
            for (int i = 0; i < 6; i++)
                intel.StepMemory(0.5f, 21.5f + i * 0.5f, SimVec3.Zero, false, false, false, hasClearLineOfSightToReportedSpot: false);
            Assert(intel.CurrentReport.Active, "CQB report 5m behind wall (>3.5m) without LOS must NOT be forgotten");

            // 2. TAC-002 (BotPersonalityModel): Unarmed/OutOfAmmo & NearbyEnemies==0 & Breaking & CivilianHarm
            var aggro = new BotTraits { Archetype = BotArchetype.Aggressive, Aggression = 0.9f, Caution = 0.25f, Courage = 0.75f, SelfPreservation = 0.4f, Initiative = 0.9f };
            var mem = new WitnessMemory();
            var unarmedSit = BotPersonalityModel.EvaluateSituation(in aggro, mem, new SituationInput
            {
                Morale = 80f, NearbyAllies = 2, NearbyEnemies = 1, NearestEnemyDist = 12f, HasCover = true, Unarmed = true, InCloseQuarters = true
            });
            Assert(unarmedSit.Intent == TacticalIntent.TacticalWithdraw, $"Unarmed aggressive bot must withdraw, not push (got {unarmedSit.Intent})");

            var noEnemiesFan = BotPersonalityModel.EvaluateSituation(new BotTraits { Archetype = BotArchetype.Fanatic, Courage = 0.95f }, mem,
                new SituationInput { Morale = 10f, NearbyEnemies = 0, OutOfAmmo = true, InCloseQuarters = true });
            Assert(noEnemiesFan.Intent != TacticalIntent.FightToTheDeath, "Fanatic with 0 nearby enemies must not enter FightToTheDeath");

            var breaking = BotPersonalityModel.EvaluateSituation(new BotTraits { Archetype = BotArchetype.Disciplined, Courage = 0.6f, Aggression = 0.5f }, mem,
                new SituationInput { Morale = 28f, NearbyAllies = 2, NearbyEnemies = 2, NearestEnemyDist = 20f, HasCover = true });
            Assert(breaking.Intent == TacticalIntent.TacticalWithdraw, $"Breaking morale (<34) must trigger TacticalWithdraw (got {breaking.Intent})");

            mem.RecordEnemyMercy();
            mem.RecordCivilianHarm();
            Assert(mem.ComputeSurrenderDistrust() > 0.15f && mem.ComputeMercyTrustBonus() < 0.10f,
                "WitnessedCivilianHarmCount must raise distrust and reduce mercy trust");

            // 3. TAC-003 + IDEA-001A (TacticalCoordinatorModel): signed flanks, 3D Y flank, small capture slot, PlayerSquadOrder
            var covers = new List<CoverCandidate>
            {
                new CoverCandidate { Index = 0, Position = new SimVec3(-10f, 0f, 15f), Facing = SimVec3.Forward, ArcDeg = 75f },
                new CoverCandidate { Index = 1, Position = new SimVec3(10f, 0f, 15f), Facing = SimVec3.Forward, ArcDeg = 75f }
            };
            int pickL = TacticalCoordinatorModel.ChooseBestCover(SimVec3.Zero, new SimVec3(0f, 0f, 40f), new SimVec3(0f, 0f, 40f), FireteamRole.FlankLeft, 30f, covers, null, 10f);
            int pickR = TacticalCoordinatorModel.ChooseBestCover(SimVec3.Zero, new SimVec3(0f, 0f, 40f), new SimVec3(0f, 0f, 40f), FireteamRole.FlankRight, 30f, covers, null, 10f);
            Assert(pickL == 0 && pickR == 1, $"FlankLeft ({pickL}) & FlankRight ({pickR}) must diverge to opposite covers");

            SimVec3 cqbWp = TacticalCoordinatorModel.ComputeFlankWaypoint(new SimVec3(0f, 0f, 0f), new SimVec3(0f, 10f, 8f), FireteamRole.FlankRight, 12f);
            Assert(cqbWp.Y > 4f && Math.Abs(cqbWp.X) > 2f, $"ComputeFlankWaypoint must support 8m CQB & interpolate Y (got ({cqbWp.X:0.0},{cqbWp.Y:0.0},{cqbWp.Z:0.0}))");

            SimVec3 tinySlot = TacticalCoordinatorModel.ComputeCaptureInteriorSlot(SimVec3.Zero, radius: 1.0f, soldierSlotIndex: -1);
            Assert(SimVec3.FlatDistance(tinySlot, SimVec3.Zero) < 0.95f, "Small capture slot must stay strictly inside 1.0m radius");
            Assert(TacticalCoordinatorModel.ChooseCapturePriority(0, SimVec3.Zero, null) == -1, "Null capture list must return -1");

            var freeOrder = TacticalCoordinatorModel.CreatePlayerSquadOrder(PlayerSquadOrderKind.FreeRoam, SimVec3.Zero, SimVec3.Zero, 10f);
            var flankOrder = TacticalCoordinatorModel.CreatePlayerSquadOrder(PlayerSquadOrderKind.FlankPoint, SimVec3.Zero, new SimVec3(0f, 0f, 30f), 10f);
            Assert(!freeOrder.IsActive(10f) && flankOrder.IsActive(15f) && !flankOrder.IsActive(33f),
                "FreeRoam must be inactive; FlankPoint must be active for 22s TTL");

            var squadCands = new List<SquadOrderCandidate>
            {
                new SquadOrderCandidate { UnitId = 1, Position = new SimVec3(2f, 0f, 0f), Alive = true, IsBusyMedic = true, Armed = true },
                new SquadOrderCandidate { UnitId = 2, Position = new SimVec3(3f, 0f, 0f), Alive = true, IsCaptive = true, Armed = true },
                new SquadOrderCandidate { UnitId = 3, Position = new SimVec3(4f, 0f, 0f), Alive = true, Armed = false }, // unarmed blocked for FlankPoint
                new SquadOrderCandidate { UnitId = 4, Position = new SimVec3(8f, 0f, 0f), Alive = true, Armed = true },
                new SquadOrderCandidate { UnitId = 5, Position = new SimVec3(6f, 0f, 0f), Alive = true, Armed = true },
                new SquadOrderCandidate { UnitId = 6, Position = new SimVec3(10f, 0f, 0f), Alive = true, Armed = true },
                new SquadOrderCandidate { UnitId = 7, Position = new SimVec3(35f, 0f, 0f), Alive = true, Armed = true } // >24m out of range
            };
            var assigned = new List<SquadOrderAssignment>(6);
            int nAssigned = TacticalCoordinatorModel.SelectAlliesForPlayerOrder(in flankOrder, 12f, squadCands, assigned);
            Assert(nAssigned == 3 && assigned[0].UnitId == 5 && assigned[1].UnitId == 4 && assigned[2].UnitId == 6
                && assigned[0].AssignedRole == FireteamRole.FlankLeft && assigned[1].AssignedRole == FireteamRole.FlankRight && assigned[2].AssignedRole == FireteamRole.AssaultCap,
                $"PlayerSquadOrder must filter medic/captive/unarmed/far and sort 3 eligible allies into FlankL/FlankR/Assault (n={nAssigned})");

            // 4. TAC-004 (MoraleModel) & TAC-005 (SuppressionModel)
            var mor = new MoraleModel(14f, 0.5f);
            mor.Step(0.1f, new MoraleContext()); // sets PanicCooldown = 5.5f
            mor.OnObjectiveCaptured(); // 14 + 14 = 28 >= 26 -> clears PanicCooldown!
            var morPost = mor.Step(0.1f, new MoraleContext { InCover = true, NearbyAliveAllies = 2 });
            Assert(mor.PanicCooldown == 0f && morPost.State != MoraleState.Panicked,
                $"Rally past 26 morale must clear PanicCooldown (cd={mor.PanicCooldown:0.00}, state={morPost.State})");

            var isoNoPull = new MoraleModel(40f, 0.5f);
            var isoHighSquad = new MoraleModel(40f, 0.5f);
            isoNoPull.Step(2.0f, new MoraleContext { NearbyAliveAllies = 0, CommanderAliveNearby = false, SquadAverageMorale = 40f });
            isoHighSquad.Step(2.0f, new MoraleContext { NearbyAliveAllies = 0, CommanderAliveNearby = false, SquadAverageMorale = 95f });
            Assert(Math.Abs(isoHighSquad.Morale - isoNoPull.Morale) < 0.01f,
                $"Isolated soldier must not get telepathic morale boost from distant squad (40=>{isoNoPull.Morale:0.00} vs 95=>{isoHighSquad.Morale:0.00})");

            var sup = new SuppressionModel();
            float edgeGain = sup.AddExplosion(25.99f, 1.0f, false);
            Assert(edgeGain < 0.02f && sup.FlinchTimer == 0f, $"Blast edge at 25.99m must taper smoothly without flinch jump (gain={edgeGain:0.000})");
            sup.AddCombatShock(5.0f);
            Assert(sup.FlinchTimer <= 1.6f, $"AddCombatShock FlinchTimer must cap <=1.6s (got {sup.FlinchTimer:0.00})");
            Assert(sup.AddNearMiss(1.0f, 0.004f, 5f, false, 0.8f) == 0f, "Slow non-bullet (5 m/s) must add 0 near-miss suppression");
            sup.Reset();
            sup.SyncExternalLevel(0.60f);
            sup.Step(0.5f, false, false, 0.8f);
            sup.SyncExternalLevel(0.50f); // decaying external value must NOT reset TimeSinceLastIncoming
            Assert(sup.TimeSinceLastIncoming >= 0.49f, $"Decaying SyncExternalLevel must not reset TimeSinceLastIncoming ({sup.TimeSinceLastIncoming:0.00})");
        }

        private static void TestRegressionCiv001005Ag003006AndReliability()
        {
            // 1. CIV-001 (CivilianModel): 24s shock cooldown (bypassed only on close heavy blast <12m, >=1.4), ChildExposedNearby, wounded cover hold
            var frozenProf = CivilianModel.GenerateProfile(10, CivilianKind.Elderly);
            frozenProf.Personality = CivilianPersonality.FrozenInShock;
            var civShock = new CivilianModel(frozenProf);
            civShock.OnGunshotOrBlast(25f, 1.2f);
            Assert(civShock.ShockTimer > 0f && civShock.ShockCooldown >= 23f, "Initial distant shot should trigger FrozenInShock + 24s cooldown");
            for (int i = 0; i < 65; i++) civShock.Step(new CivilianStepInput { Dt = 0.1f, NearestGunshotDist = 25f, TimeSinceGunshot = 5f, NearestSoldierDist = 30f });
            Assert(civShock.ShockTimer == 0f && civShock.ShockCooldown > 10f, "Shock timer must expire while 24s cooldown remains");
            civShock.OnGunshotOrBlast(25f, 1.2f);
            Assert(civShock.ShockTimer == 0f, "24s ShockCooldown must prevent infinite re-freezing on distant shots");
            civShock.OnGunshotOrBlast(8f, 1.5f);
            Assert(civShock.ShockTimer > 0f, "Close heavy blast (<12m, >=1.4) must bypass ShockCooldown");

            var parentProf = CivilianModel.GenerateProfile(11, CivilianKind.Woman);
            parentProf.Personality = CivilianPersonality.ProtectiveParent;
            var parent = new CivilianModel(parentProf);
            parent.OnGunshotOrBlast(15f, 1.0f);
            var leaveCover = parent.Step(new CivilianStepInput { Dt = 0.2f, InCover = true, HasChildNearby = true, ChildExposedNearby = true, NearestSoldierDist = 20f });
            Assert(leaveCover.State == CivilianAiState.ProtectChild && leaveCover.MoveSpeed > 0f,
                "ProtectiveParent in cover must still go protect exposed child");

            var wounded = new CivilianModel(CivilianModel.GenerateProfile(12, CivilianKind.Man));
            var wCover = wounded.Step(new CivilianStepInput { Dt = 0.2f, InjurySeverity = 0.55f, InCover = true, NearestSoldierDist = 25f });
            Assert(wCover.State == CivilianAiState.WoundedCrawl && wCover.MoveSpeed == 0f,
                "Wounded civilian inside cover must stay hunkered (MoveSpeed == 0) instead of crawling back into fire");

            // 2. CIV-005 (PrisonerModel): anti-suicide ambush, RecentlyLiberated, Perfidy waiting, unarmed breakout block, Coward/MedicHeart no-exec
            bool suicide2Guards = PrisonerModel.ShouldTriggerFakeSurrenderAmbush(new PerfidyAmbushInput
            {
                FakeDurationSec = 4.0f, CaptorAlive = false, OtherArmedCaptorAlliesWithin12m = 2,
                HasConcealedWeapon = true, DroppedWeaponWithin5m = true
            });
            Assert(!suicide2Guards, "Fake POW must NOT suicide-ambush when captor is dead but >=2 armed guards are within 12m");

            var postLib = PrisonerModel.EvaluateSurrender(new SurrenderInput
            {
                Morale = 5f, Suppression = 0.9f, Unarmed = true, NearbyVisibleEnemies = 2, NearestEnemyDist = 8f,
                RecentlyLiberated = true, DirectDemandShouted = false
            });
            Assert(!postLib.ShouldSurrender && postLib.Reason == "post_liberation_resolve",
                $"RecentlyLiberated POW must resist immediate passive re-surrender ({postLib.Reason})");

            var perfidyWait = PrisonerModel.EvaluatePrisonerLiberation(new PrisonerLiberationInput
            {
                Archetype = BotArchetype.Deceiver, Perfidy = PerfidyState.FakingSurrender,
                CaptorAlive = true, CaptorDist = 20f, UnguardedSeconds = 5f, HasLooseWeaponWithin10m = true
            });
            Assert(!perfidyWait.ShouldLiberate && perfidyWait.Reason == "perfidy_waiting_ambush",
                "FakingSurrender POW with living captor <=22m must wait for ambush window");

            var unarmedBlocked = PrisonerModel.EvaluatePrisonerLiberation(new PrisonerLiberationInput
            {
                Archetype = BotArchetype.Aggressive, CaptorAlive = false, CloseEnemiesWithin16m = 2,
                NearbyArmedAlliesWithin24m = 0, HasLooseWeaponWithin10m = false, HasConcealedWeapon = false, UnguardedSeconds = 5f
            });
            Assert(!unarmedBlocked.ShouldLiberate && unarmedBlocked.Reason == "unarmed_enemies_too_close",
                "Empty-handed POW with 0 allies & close enemies must not break out into surrender loop");

            var medicExec = PrisonerModel.EvaluateAllySurrenderReaction(new AllySurrenderReactionInput
            {
                WitnessTraits = new BotTraits { Archetype = BotArchetype.MedicHeart, Aggression = 0.9f, Empathy = 0.1f },
                WitnessWitnessedPowExecution = true, WitnessArmedWithAmmo = true, WitnessHasLineOfSight = true,
                DistanceMeters = 8f, SquadAliveCount = 5, TimeSinceTeamDeserterExecSec = 40f, Rng01 = 0.01f
            });
            Assert(medicExec.Kind != AllySurrenderReactionKind.ExecuteDeserter,
                $"MedicHeart must NEVER execute a deserter even after WitnessWitnessedPowExecution (got {medicExec.Kind})");

            // 3. AG-003..006 (PoseArbiter, Dismemberment, NeckWound): IsBeingDragged, Femoral >3.2s, tetraplegia, AG-005 curve, deadAgeSec
            var arb = new PoseArbiterModel();
            var dragged = arb.Evaluate(10f, new PoseArbiterInput
            {
                IsBeingDragged = true, IsSurrenderedOrCaptive = true, IsPerformingSelfAid = true,
                ActiveHitReactionMove = true, InjurySeverity = 0.6f
            });
            Assert(dragged.WinningState != ExclusivePoseState.SurrenderCaptive
                && dragged.WinningState != ExclusivePoseState.SelfAidBandaging
                && dragged.WinningState != ExclusivePoseState.HitReactionRetreat,
                $"Being dragged must suppress conflicting surrender/self-aid/retreat (got {dragged.WinningState})");

            var femSelfAid = arb.Evaluate(20f, new PoseArbiterInput
            {
                ActiveWoundKind = WoundAnimKind.FemoralLegArtery, ActiveWoundAgeSec = 4.0f,
                IsPerformingSelfAid = true, InjurySeverity = 0.6f, NearestEnemyDist = 40f
            });
            Assert(femSelfAid.WinningState == ExclusivePoseState.SelfAidBandaging && !femSelfAid.CancelActiveSelfAid,
                $"Femoral artery after acute 3.2s window must yield to SelfAidBandaging (got {femSelfAid.WinningState})");

            var tetra = arb.Evaluate(25f, new PoseArbiterInput
            {
                LegsParalyzed = true, ArmsParalyzed = true, EnemyAimingDirectlyAtMe = true, NearestEnemyDist = 5f
            });
            Assert(tetra.WinningState == ExclusivePoseState.SpinalParalysisSprawl,
                $"Tetraplegic without working arms must stay in SpinalParalysisSprawl (got {tetra.WinningState})");

            var corpseDis = DismembermentModel.EvaluateBlastDismemberment(AnatomicalRegion.Shin, 0.5f, 1.0f, true, alreadyDead: true, rng01: 0.90f);
            Assert(!corpseDis.ShouldSever && corpseDis.SeverChance < 0.45f,
                $"AG-005 corpse dismemberment chance must be attenuated 0.45x (got {corpseDis.SeverChance:0.00})");

            var neck = new NeckWoundModel();
            neck.Inflict(1.0f);
            for (int i = 0; i < 15; i++) neck.Step(1.0f, 0.25f, 0.9f, 0.9f, isDead: false); // AgeSec = 15s while alive
            var justDied = neck.Step(0.5f, 0.25f, 0.9f, 0f, isDead: true); // deadAgeSec = 0.5s < 1.0s -> full pressure!
            var diedLongAgo = neck.Step(8.0f, 0.25f, 0.9f, 0f, isDead: true); // deadAgeSec = 8.5s -> decayed!
            Assert(justDied.Pressure01 > 0.85f && diedLongAgo.Pressure01 < 0.25f,
                $"Post-mortem neck bleed decay must count from death (justDied={justDied.Pressure01:0.00}, later={diedLongAgo.Pressure01:0.00})");

            // 4. d96126a (WeaponReliabilityModel): 0.90 threshold, 22s post-clear grace, NaN guards
            Assert(WeaponReliabilityModel.ComputeJamChance(0.84f, 0.10f, WeaponJamMode.Rare, false, false, false, false) == 0f,
                "1-mag clean heat (0.84 <= 0.90) must have strictly 0% jam chance");
            Assert(WeaponReliabilityModel.ComputeJamChance(0.96f, 0.10f, WeaponJamMode.Rare, false, false, false, false) > 0f,
                "Red-hot barrel (0.96 > 0.90) must allow rare jam");
            var wState = new WeaponReliabilityState { IsJammed = true, Dirtiness01 = 0.25f };
            WeaponReliabilityModel.ClearJam(ref wState, reduceDirt: true, nowSec: 50f, graceSec: WeaponReliabilityModel.PostClearGraceRareSec);
            Assert(!wState.IsJammed && wState.JamGraceUntilSec >= 71.9f && wState.Dirtiness01 < WeaponReliabilityModel.CleanDirtThreshold,
                "ClearJam must grant 22s grace window and shake dirt below CleanDirtThreshold");
        }

        private static void TestRegressionLightingPowConvoyAutopilotAndIrLaser()
        {
            // 1. IDEA-002C (MapOptModel): Day / Dusk / Night profiles, clamped bounds, MinPixelLightCount & visibility multipliers
            var day = MapOptModel.GetLightingProfile(0);
            var dusk = MapOptModel.GetLightingProfile(1);
            var night = MapOptModel.GetLightingProfile(2);
            var clampedNeg = MapOptModel.GetLightingProfile(-5);
            var clampedHigh = MapOptModel.GetLightingProfile(99);
            Assert(day.Mode == BattlefieldLightingMode.Day && day.AiSightRangeMult == 1.0f && day.MinPixelLightCount == 0,
                "Mode 0 must be full-brightness Day");
            Assert(dusk.Mode == BattlefieldLightingMode.Dusk && dusk.MinPixelLightCount >= 2 && dusk.AiSightRangeMult < 1.0f && dusk.AiSightRangeMult > night.AiSightRangeMult,
                $"Dusk sight ({dusk.AiSightRangeMult:0.00}) must lie between Day and Night ({night.AiSightRangeMult:0.00})");
            Assert(night.Mode == BattlefieldLightingMode.Night && night.MinPixelLightCount >= 2 && night.SunIntensityMult < 0.25f,
                "Night mode must dim sun and require >=2 pixel lights for flashlights");
            Assert(clampedNeg.Mode == BattlefieldLightingMode.Day && clampedHigh.Mode == BattlefieldLightingMode.Night,
                "GetLightingProfile must clamp out-of-range modes cleanly");

            float nightDark = MapOptModel.EvaluateLightingVisibilityMultiplier(2, false, false, false);
            float nightFlashlight = MapOptModel.EvaluateLightingVisibilityMultiplier(2, true, false, false);
            float nightMuzzle = MapOptModel.EvaluateLightingVisibilityMultiplier(2, false, true, false);
            float nightNvg = MapOptModel.EvaluateLightingVisibilityMultiplier(2, false, false, true);
            Assert(nightDark < 0.45f && nightFlashlight == 1.0f && nightMuzzle >= 0.80f && nightNvg >= 0.85f,
                $"Night visibility mults invalid: dark={nightDark:0.00}, flash={nightFlashlight:0.00}, muzzle={nightMuzzle:0.00}, nvg={nightNvg:0.00}");

            // 2. Source-invariant checks for WPN-007 (IR laser PiP), REF-013 (POW carousel/escort), TAC-006 (Autopilot) & stripped RenderSettings
            string modDir = FindModSourceDirectory();
            string modulesSrc = File.ReadAllText(Path.Combine(modDir, "Weapons", "TacticalModules.cs"));
            string prisonersTcmSrc = File.ReadAllText(Path.Combine(modDir, "Tactics", "TacticalCombatManager.Prisoners.cs"));
            string prisonersPatchesSrc = File.ReadAllText(Path.Combine(modDir, "Tactics", "TacticalPatches.Prisoners.cs"));
            string autopilotSrc = File.ReadAllText(Path.Combine(modDir, "Autopilot", "AutopilotManager.cs"));

            Assert(modulesSrc.Contains("ThermalScopeEffect.IsNvgOrThermalRendering") && modulesSrc.Contains("ShouldUpdateLaserRaycast("),
                "WPN-007: IR laser must gate visibility strictly on ThermalScopeEffect.IsNvgOrThermalRendering");
            Assert(!modulesSrc.Contains("ThermalScopeEffect.IsNvgOrThermalArmed"),
                "WPN-007: IR laser must NOT be visible to naked eye via IsNvgOrThermalArmed");

            Assert(prisonersTcmSrc.Contains("NextSurrenderCheck = Time.time + 28f")
                && prisonersTcmSrc.Contains("RecentlyLiberated")
                && prisonersPatchesSrc.Contains("RecentlyLiberated")
                && prisonersPatchesSrc.Contains("TacticalCombatManager.DisarmCompletely"),
                "REF-013: Prisoner system must enforce 28s post-liberation resolve & auto-disarm on DecideSurrender");

            Assert(autopilotSrc.Contains("ModDiagnostics.LogCaught(\"Autopilot.BindFieldRef.")
                && autopilotSrc.Contains("SceneManager.sceneLoaded +=")
                && autopilotSrc.Contains("CivilianAgent")
                && autopilotSrc.Contains("Time.deltaTime"),
                "TAC-006: AutopilotManager must guard reflection bindings, subscribe to sceneLoaded, protect civilians, and use Time.deltaTime");

            string[] allCs = Directory.GetFiles(modDir, "*.cs", SearchOption.AllDirectories);
            var fogStripped = new Regex(@"\bRenderSettings\.(fogDensity|fogStartDistance|fogEndDistance|fogMode)\b", RegexOptions.Compiled);
            for (int i = 0; i < allCs.Length; i++)
            {
                string[] lines = File.ReadAllLines(allCs[i]);
                for (int ln = 0; ln < lines.Length; ln++)
                {
                    string codeOnly = Regex.Replace(lines[ln], @"//.*$", string.Empty);
                    var m = fogStripped.Match(codeOnly);
                    Assert(!m.Success, $"Forbidden stripped RenderSettings API `{m.Value}` at {Path.GetFileName(allCs[i])}:{ln + 1}");
                }
            }
        }

        private static void TestVoicePerceptionAndRealismGates()
        {
            // 1. Grenade warning perception: NEVER instant at throw-time, NEVER behind back or behind walls!
            var baseGren = new GrenadePerceptionInput
            {
                ObserverAlive = true,
                ObserverConscious = true,
                ObserverCaptive = false,
                ObserverBlinded = false,
                ObserverIsPlayer = false,
                IsSameTeamGrenade = false,
                IsOwnThrownGrenade = false,
                GrenadeAgeSec = 0.55f,
                DistanceMeters = 8.5f,
                GrenadeSpeedMps = 9.0f,
                ViewAngleDeg = 32f,
                HasClearLineOfSight = true
            };
            Assert(VoicePerceptionModel.CanPerceiveGrenadeWarning(in baseGren),
                "NPC seeing live enemy grenade in front (32 deg, 8.5m, LOS, age 0.55s) must react");

            var instant = baseGren; instant.GrenadeAgeSec = 0.05f;
            Assert(!VoicePerceptionModel.CanPerceiveGrenadeWarning(in instant),
                "GrenadeWarning must NEVER fire instantaneously on throw (age 0.05s)");

            var behindNpc = baseGren; behindNpc.ViewAngleDeg = 145f;
            Assert(!VoicePerceptionModel.CanPerceiveGrenadeWarning(in behindNpc),
                "NPC facing away (145 deg) at 8.5m must NOT telepathically see grenade behind back");

            var behindWall = baseGren; behindWall.HasClearLineOfSight = false; behindWall.DistanceMeters = 3.0f; behindWall.GrenadeSpeedMps = 1.0f;
            Assert(!VoicePerceptionModel.CanPerceiveGrenadeWarning(in behindWall),
                "NPC behind solid wall (LOS=false) must NOT shout grenade warning through wall");

            var blindedNpc = baseGren; blindedNpc.ObserverBlinded = true;
            Assert(!VoicePerceptionModel.CanPerceiveGrenadeWarning(in blindedNpc),
                "Flash-blinded NPC must NOT visually spot incoming grenade");

            var ownThrow = baseGren; ownThrow.IsOwnThrownGrenade = true;
            Assert(!VoicePerceptionModel.CanPerceiveGrenadeWarning(in ownThrow),
                "Thrower must NEVER panic-warn about their own grenade");

            var clinkAtBoots = baseGren; clinkAtBoots.ViewAngleDeg = 155f; clinkAtBoots.DistanceMeters = 3.1f; clinkAtBoots.GrenadeAgeSec = 0.80f; clinkAtBoots.GrenadeSpeedMps = 2.0f;
            Assert(VoicePerceptionModel.CanPerceiveGrenadeWarning(in clinkAtBoots),
                "NPC with clear LOS should hear metallic bounce right at boots (3.1m, 2 m/s, age 0.8s)");

            var flyingBehindBoots = clinkAtBoots; flyingBehindBoots.GrenadeSpeedMps = 12.0f;
            Assert(!VoicePerceptionModel.CanPerceiveGrenadeWarning(in flyingBehindBoots),
                "High-speed grenade silently flying overhead behind NPC must NOT trigger boot-clink warning");

            // Player grenade warning: strictly central forward view only, NEVER behind back or own team!
            var playerBehind = baseGren; playerBehind.ObserverIsPlayer = true; playerBehind.ViewAngleDeg = 120f; playerBehind.DistanceMeters = 3.0f; playerBehind.GrenadeSpeedMps = 1.5f; playerBehind.GrenadeAgeSec = 0.9f;
            Assert(!VoicePerceptionModel.CanPerceiveGrenadeWarning(in playerBehind),
                "Player avatar must NEVER shout GrenadeWarning for unseen grenade behind back");

            var playerPeripheral = baseGren; playerPeripheral.ObserverIsPlayer = true; playerPeripheral.ViewAngleDeg = 68f; playerPeripheral.DistanceMeters = 6.0f;
            Assert(!VoicePerceptionModel.CanPerceiveGrenadeWarning(in playerPeripheral),
                "Player avatar must NOT shout for grenade outside central forward FOV (68 deg > 48 deg)");

            var playerDirect = baseGren; playerDirect.ObserverIsPlayer = true; playerDirect.ViewAngleDeg = 22f; playerDirect.DistanceMeters = 6.5f; playerDirect.GrenadeAgeSec = 0.55f;
            Assert(VoicePerceptionModel.CanPerceiveGrenadeWarning(in playerDirect),
                "Player looking directly at live enemy grenade (22 deg, 6.5m, LOS) may react");

            var playerFriendly = playerDirect; playerFriendly.IsSameTeamGrenade = true;
            Assert(!VoicePerceptionModel.CanPerceiveGrenadeWarning(in playerFriendly),
                "Player avatar must NOT shout enemy grenade warning for own team's grenade");

            // 2. Visual spotting gate (SquadContactCallout / Wounded Cower / Witness / Captor Demand)
            Assert(!VoicePerceptionModel.CanVisuallySpotTarget(true, true, false, 135f, 14f, 72f, 100f, true),
                "Spotter must NOT spot enemy 135 deg behind back");
            Assert(!VoicePerceptionModel.CanVisuallySpotTarget(true, true, false, 20f, 14f, 72f, 100f, false),
                "Spotter must NOT spot enemy through solid wall");
            Assert(!VoicePerceptionModel.CanVisuallySpotTarget(true, true, true, 10f, 5f, 72f, 100f, true, 3.2f),
                "Blinded soldier must NOT visually spot threat");
            Assert(VoicePerceptionModel.CanVisuallySpotTarget(true, true, false, 150f, 2.8f, 95f, 19f, true, 3.2f),
                "Close footsteps (<3.2m) in clear space should allow close proximity awareness");

            // 3. Player BypassGlobalCooldown & natural call-and-response delay
            var vd = new VoiceDirectorModel();
            var npcGren = vd.TryRequest(new VoiceRequest
            {
                SpeakerId = 801, Category = VoiceCategory.GrenadeThrow, DistanceToListener = 12f, NowSec = 10f, VariantCount = 5, Seed = 1
            });
            Assert(npcGren.Approved, "NPC grenade throw shout should be approved");

            var playerGrenBlockedIfNoBypass = vd.TryRequest(new VoiceRequest
            {
                SpeakerId = 802, Category = VoiceCategory.GrenadeThrow, DistanceToListener = 1f, NowSec = 10.5f, VariantCount = 5, Seed = 2, BypassGlobalCooldown = false
            });
            Assert(!playerGrenBlockedIfNoBypass.Approved, "Non-bypass second grenade shout within global cooldown must throttle");

            var playerGrenBypass = vd.TryRequest(new VoiceRequest
            {
                SpeakerId = 802, Category = VoiceCategory.GrenadeThrow, DistanceToListener = 1f, NowSec = 10.5f, VariantCount = 5, Seed = 2, BypassGlobalCooldown = true
            });
            Assert(playerGrenBypass.Approved, "Player real grenade throw must bypass unrelated NPC global cooldown");

            var playerSpamSelf = vd.TryRequest(new VoiceRequest
            {
                SpeakerId = 802, Category = VoiceCategory.GrenadeThrow, DistanceToListener = 1f, NowSec = 11.2f, VariantCount = 5, Seed = 3, BypassGlobalCooldown = true
            });
            Assert(!playerSpamSelf.Approved, "Player self-voice must STILL obey per-speaker cooldown (no spam!)");

            var playerThroatBlocked = vd.TryRequest(new VoiceRequest
            {
                SpeakerId = 803, Category = VoiceCategory.GrenadeThrow, DistanceToListener = 1f, NowSec = 12f, ThroatDamaged = true, VariantCount = 5, Seed = 4, BypassGlobalCooldown = true
            });
            Assert(!playerThroatBlocked.Approved, "BypassGlobalCooldown must NEVER bypass throat-wound physiology gate");

            float replyDelay = VoicePerceptionModel.ComputeResponseDelaySec(0.72f, 0.5f);
            Assert(replyDelay >= 0.55f && replyDelay <= 0.90f,
                $"Call-and-response delay must sit in natural 0.55..0.90s window (got {replyDelay:0.00})");

            // 4. Source-invariant shield: ThrowGrenade MUST verify actual throw started (no fake G-key shouts at 0 grenades!)
            string modDir = FindModSourceDirectory();
            string prPatch = File.ReadAllText(Path.Combine(modDir, "Tactics", "TacticalPatches.Prisoners.cs"));
            string sqCoord = File.ReadAllText(Path.Combine(modDir, "Tactics", "TacticalCombatManager.SquadCoord.cs"));
            string prMgr = File.ReadAllText(Path.Combine(modDir, "Tactics", "TacticalCombatManager.Prisoners.cs"));
            Assert(prPatch.Contains("PreGrenades") && prPatch.Contains("PreThrowing") && prPatch.Contains("Patch_HandGrenade_Throw"),
                "Patch_CombatBrain_ThrowGrenade must verify real grenade consumption/throw start and track live HandGrenade.Throw");
            Assert(sqCoord.Contains("StepLiveGrenadeWarnings") && sqCoord.Contains("CanPerceiveGrenadeWarning") && sqCoord.Contains("if (recipients > 0)"),
                "SquadCoord must drive grenade warnings from live perception and gate SquadContactCallout on FOV/LOS + recipients > 0");
            Assert(prMgr.Contains("HasClearThreatLineOfSight(camPos, cPos") && prMgr.Contains("ComputeResponseDelaySec"),
                "Prisoners must require LOS for Y-key targeting and natural call-and-response delay for POW pleas");
        }

    }
}
