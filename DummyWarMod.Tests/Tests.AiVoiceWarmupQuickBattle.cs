using System;
using System.Collections.Generic;
using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
        private static void TestUtilityAiSoftmaxAndVetoes()
        {
            var disc = new BotTraits
            {
                Archetype = BotArchetype.Disciplined,
                Courage = 0.66f,
                Aggression = 0.60f,
                Caution = 0.60f,
                SelfPreservation = 0.58f,
                Discipline = 0.78f,
                Deception = 0.16f,
                PainTolerance = 0.64f,
                Empathy = 0.62f,
                Initiative = 0.72f,
                BaseTrust = 0.65f
            };
            var skills = BotPersonalityModel.GenerateSkillProfile(42, in disc);
            var mem = new WitnessMemory();
            var sit = new SituationInput
            {
                Morale = 78f,
                Suppression = 0.14f,
                NearbyAllies = 2,
                NearbyEnemies = 2,
                NearestEnemyDist = 14f,
                HasCover = true,
                HasGrenades = true,
                InCloseQuarters = true
            };

            // 1. Two Disciplined soldiers with different seeds in the exact same situation should show natural softmax variety
            var distinctIntents = new HashSet<TacticalIntent>();
            for (int seed = 100; seed < 140; seed++)
            {
                IntentCommitmentState c = default;
                var dec = BotPersonalityModel.EvaluateSituationWithCommitment(in disc, mem, in skills, ref c, in sit, nowSec: 12f, stableSeed: seed, useSoftmax: true);
                distinctIntents.Add(dec.Intent);
                // Hard vetoes must hold on every sample
                Assert(dec.Intent != TacticalIntent.ConsiderSurrender, "Healthy supported soldier must NEVER pick ConsiderSurrender via softmax");
                Assert(dec.Intent != TacticalIntent.FightToTheDeath, "Normal healthy soldier must NEVER pick FightToTheDeath");
            }
            Assert(distinctIntents.Count >= 2, $"Utility AI softmax should produce >=2 valid varied intents across seeds (got {distinctIntents.Count})");

            // 2. Hard veto: witness of POW execution / Fanatic NEVER picks ConsiderSurrender even when cornered at 10 morale
            mem.RecordPowExecutionWitnessed(directSight: true, currentTime: 5f);
            var cornered = new SituationInput
            {
                Morale = 10f,
                Suppression = 0.75f,
                NearbyAllies = 0,
                NearbyEnemies = 3,
                NearestEnemyDist = 8f,
                HasCover = false,
                InCloseQuarters = true
            };
            for (int seed = 1; seed <= 25; seed++)
            {
                IntentCommitmentState c = default;
                var dec = BotPersonalityModel.EvaluateSituationWithCommitment(in disc, mem, in skills, ref c, in cornered, nowSec: 20f, stableSeed: seed, useSoftmax: true);
                Assert(dec.Intent != TacticalIntent.ConsiderSurrender, "POW execution witness veto must block ConsiderSurrender 100%");
                Assert(dec.RefuseSurrender, "POW execution witness must set RefuseSurrender");
            }

            // 3. Hard veto: unarmed soldier NEVER picks AggressivePush or FlankAndEnvelope
            var memClean = new WitnessMemory();
            var unarmed = sit;
            unarmed.Unarmed = true;
            for (int seed = 1; seed <= 25; seed++)
            {
                IntentCommitmentState c = default;
                var dec = BotPersonalityModel.EvaluateSituationWithCommitment(in disc, memClean, in skills, ref c, in unarmed, nowSec: 20f, stableSeed: seed, useSoftmax: true);
                Assert(dec.Intent != TacticalIntent.AggressivePush && dec.Intent != TacticalIntent.FlankAndEnvelope,
                    $"Unarmed soldier must never push/flank (got {dec.Intent})");
            }
        }

        private static void TestIntentCommitmentHysteresis()
        {
            var stoic = BotPersonalityModel.GenerateTraits(77, isCommander: true, isMedic: false);
            var skills = BotPersonalityModel.GenerateSkillProfile(77, in stoic);
            var mem = new WitnessMemory();
            var sit = new SituationInput
            {
                Morale = 80f,
                Suppression = 0.10f,
                NearbyAllies = 3,
                NearbyEnemies = 2,
                NearestEnemyDist = 28f,
                HasCover = true,
                InCloseQuarters = false
            };

            IntentCommitmentState commit = default;
            var d0 = BotPersonalityModel.EvaluateSituationWithCommitment(in stoic, mem, in skills, ref commit, in sit, nowSec: 10.0f, stableSeed: 77, useSoftmax: true);
            Assert(commit.HasCommitted, "First evaluation must initialize commitment");
            float holdSpan = commit.MinHoldUntilSec - commit.CommittedAtSec;
            Assert(holdSpan >= 3.0f && holdSpan <= 6.05f, $"Hold duration must be in 3..6s range (got {holdSpan:F2}s)");

            // Small tactical perturbation within hold window must keep committed intent (no jitter!)
            var sitMinor = sit;
            sitMinor.Suppression = 0.18f;
            sitMinor.NearestEnemyDist = 25f;
            var d1 = BotPersonalityModel.EvaluateSituationWithCommitment(in stoic, mem, in skills, ref commit, in sitMinor, nowSec: 11.2f, stableSeed: 99991, useSoftmax: true);
            Assert(d1.Intent == d0.Intent, $"Minor perturbation during hold window should retain {d0.Intent} (got {d1.Intent})");

            // Emergency (unarmed / breaking morale) MUST immediately override commitment even inside hold window!
            var sitEmergency = sit;
            sitEmergency.Unarmed = true;
            sitEmergency.NearbyAllies = 0;
            sitEmergency.NearestEnemyDist = 10f;
            sitEmergency.Morale = 18f;
            var dEmerg = BotPersonalityModel.EvaluateSituationWithCommitment(in stoic, mem, in skills, ref commit, in sitEmergency, nowSec: 11.5f, stableSeed: 77, useSoftmax: false);
            Assert(dEmerg.Intent == TacticalIntent.ConsiderSurrender || dEmerg.Intent == TacticalIntent.TacticalWithdraw || dEmerg.Intent == TacticalIntent.FightToTheDeath,
                $"Emergency must immediately break commitment (got {dEmerg.Intent})");
        }

        private static void TestDynamicCharacterEvolutionAndIndividualSkills()
        {
            // 1. Courage drops after 3+ consecutive ally deaths, recovers & grows on confirmed kills
            var rookieBase = new BotTraits
            {
                Archetype = BotArchetype.Rookie,
                Courage = 0.38f,
                Aggression = 0.36f,
                Caution = 0.65f,
                SelfPreservation = 0.85f,
                Discipline = 0.44f,
                PainTolerance = 0.36f,
                Empathy = 0.55f,
                Initiative = 0.35f,
                BaseTrust = 0.85f
            };
            var mem = new WitnessMemory();
            mem.RecordAllyDeath();
            mem.RecordAllyDeath();
            mem.RecordAllyDeath();
            var afterLoss = mem.ResolveEffectiveTraits(in rookieBase);
            Assert(mem.ConsecutiveAllyDeaths == 3, "Should track 3 consecutive ally deaths");
            Assert(afterLoss.Courage < rookieBase.Courage - 0.05f,
                $"3 consecutive ally deaths must drop courage (base={rookieBase.Courage:F2}, eff={afterLoss.Courage:F2})");

            // Confirmed kills & victory harden Rookie into Disciplined!
            mem.RecordConfirmedKill();
            mem.RecordConfirmedKill();
            mem.RecordObjectiveVictory();
            var hardened = mem.ResolveEffectiveTraits(in rookieBase);
            Assert(mem.ConsecutiveAllyDeaths == 0, "Confirmed kill should reset consecutive death streak");
            Assert(hardened.Archetype == BotArchetype.Disciplined, $"Battle-hardened Rookie should evolve into Disciplined (got {hardened.Archetype})");
            Assert(hardened.Courage > afterLoss.Courage, "Kills/victory should raise courage above traumatized state");

            // 2. Stoic veteran cracks into Cautious when surrounded for prolonged duration
            var stoicBase = new BotTraits
            {
                Archetype = BotArchetype.Stoic,
                Courage = 0.90f,
                Aggression = 0.66f,
                Caution = 0.68f,
                SelfPreservation = 0.48f,
                Discipline = 0.90f,
                PainTolerance = 0.88f,
                Empathy = 0.60f,
                Initiative = 0.82f,
                BaseTrust = 0.42f
            };
            var stoicMem = new WitnessMemory();
            for (int t = 0; t < 12; t++) stoicMem.StepSurrounded(1.0f, true);
            var cracked = stoicMem.ResolveEffectiveTraits(in stoicBase);
            Assert(cracked.Archetype == BotArchetype.Cautious, $"Prolonged encirclement should break Stoic into Cautious (got {cracked.Archetype})");

            // 3. Individual SoldierSkillProfile differentiation (Rookie vs Stoic + peek sides)
            var rookieSkills = BotPersonalityModel.GenerateSkillProfile(101, in rookieBase);
            var stoicSkills = BotPersonalityModel.GenerateSkillProfile(202, in stoicBase);
            Assert(rookieSkills.ReactionDelaySec > stoicSkills.ReactionDelaySec + 0.20f,
                $"Rookie reaction ({rookieSkills.ReactionDelaySec:F2}s) should be noticeably slower than Stoic ({stoicSkills.ReactionDelaySec:F2}s)");
            Assert(rookieSkills.AimErrorMultiplier > stoicSkills.AimErrorMultiplier + 0.15f,
                "Rookie aim error should be higher than Stoic veteran");

            bool sawLeft = false, sawRight = false;
            for (int s = 1; s <= 30; s++)
            {
                var sk = BotPersonalityModel.GenerateSkillProfile(s, in stoicBase);
                if (sk.PreferredPeekSide < 0) sawLeft = true;
                if (sk.PreferredPeekSide > 0) sawRight = true;
            }
            Assert(sawLeft && sawRight, "Soldiers must exhibit both left (-1) and right (+1) preferred peek sides");
        }

        private static void TestSquadPlansRoleReassignmentBoundingAndDelay()
        {
            SquadPlanState plan = default;
            var p1 = TacticalCoordinatorModel.SelectSquadPlan(ref plan, friendlyAlive: 6, knownEnemies: 4, avgMorale: 76f, casualtyRatio01: 0.15f, isCloseQuarters: true, nowSec: 5f, teamSeed: 42);
            Assert(plan.Initialized, "Plan must initialize");

            // Hysteresis: plan should stay stable during hold window under normal conditions
            var pHold = TacticalCoordinatorModel.SelectSquadPlan(ref plan, friendlyAlive: 6, knownEnemies: 5, avgMorale: 70f, casualtyRatio01: 0.20f, isCloseQuarters: false, nowSec: 12f, teamSeed: 999);
            Assert(pHold == p1, $"Squad plan should hold steady inside hysteresis window (was {p1}, got {pHold})");

            // Severe collapse overrides hold immediately -> PhasedWithdrawal
            var pCollapse = TacticalCoordinatorModel.SelectSquadPlan(ref plan, friendlyAlive: 3, knownEnemies: 7, avgMorale: 28f, casualtyRatio01: 0.65f, isCloseQuarters: false, nowSec: 13f, teamSeed: 42);
            Assert(pCollapse == SquadPlanKind.PhasedWithdrawal, $"Severe collapse must trigger PhasedWithdrawal (got {pCollapse})");

            // Dynamic role reassignment when BOTH nominal commander and nominal medic are dead!
            var members = new List<SquadMemberBrief>
            {
                new SquadMemberBrief { MemberId = 10, Discipline = 0.92f, Courage = 0.85f, Empathy = 0.50f, PreferredPeekSide = -1 },
                new SquadMemberBrief { MemberId = 11, Discipline = 0.60f, Courage = 0.55f, Empathy = 0.95f, PreferredPeekSide = 1 },
                new SquadMemberBrief { MemberId = 12, Discipline = 0.70f, Courage = 0.70f, Empathy = 0.40f, PreferredPeekSide = -1, IsHeavyOrSniper = true },
                new SquadMemberBrief { MemberId = 13, Discipline = 0.65f, Courage = 0.65f, Empathy = 0.45f, PreferredPeekSide = 1 },
                new SquadMemberBrief { MemberId = 14, Discipline = 0.62f, Courage = 0.60f, Empathy = 0.35f, PreferredPeekSide = -1 }
            };
            var roles = new List<FireteamRole>(5);
            plan.Plan = SquadPlanKind.FlankEnvelopment;
            TacticalCoordinatorModel.AssignDynamicSquadRoles(members, ref plan, roles);
            Assert(plan.ActingCommanderId == 10, $"Highest Discipline+Courage soldier (10) should be promoted to Acting Commander (got {plan.ActingCommanderId})");
            Assert(plan.ActingMedicId == 11, $"Highest Empathy non-heavy soldier (11) should be promoted to Acting Medic (got {plan.ActingMedicId})");
            Assert(roles[1] == FireteamRole.SupportMedic, "Promoted acting medic must receive SupportMedic role");
            Assert(roles[2] == FireteamRole.BaseOfFire, "Heavy/Sniper must receive BaseOfFire role");

            // Bounding Overwatch ("перекаты") alternates cover & movement every 5.5s
            plan.BoundCycleStartSec = 0f;
            plan.OverwatchMovesFirst = false;
            var bof0 = TacticalCoordinatorModel.EvaluateBoundingOverwatch(FireteamRole.BaseOfFire, in plan, 1.0f);
            var ass0 = TacticalCoordinatorModel.EvaluateBoundingOverwatch(FireteamRole.AssaultCap, in plan, 1.0f);
            Assert(bof0 == BoundingOverwatchPhase.HoldAndCover && ass0 == BoundingOverwatchPhase.MoveBound,
                $"Phase 0: BaseOfFire should cover while Assault bounds (got {bof0} / {ass0})");
            var bof1 = TacticalCoordinatorModel.EvaluateBoundingOverwatch(FireteamRole.BaseOfFire, in plan, 6.2f);
            var ass1 = TacticalCoordinatorModel.EvaluateBoundingOverwatch(FireteamRole.AssaultCap, in plan, 6.2f);
            Assert(bof1 == BoundingOverwatchPhase.MoveBound && ass1 == BoundingOverwatchPhase.HoldAndCover,
                $"Phase 1 (6.2s): Elements must swap bounding roles (got {bof1} / {ass1})");

            // Order propagation delay scales realistically with distance (never 0ms!)
            float dNear = TacticalCoordinatorModel.ComputeOrderPropagationDelaySec(3f, 0.90f, 10);
            float dFar = TacticalCoordinatorModel.ComputeOrderPropagationDelaySec(45f, 0.45f, 10);
            Assert(dNear >= 0.22f && dFar > dNear + 0.40f && dFar <= 1.25f,
                $"Order propagation delay should scale smoothly with distance/discipline (near={dNear:F2}s, far={dFar:F2}s)");
        }

        private static void TestFriendFoeRadioAcousticsAndActionCallouts()
        {
            // 1. Friendly tactical callout at 18m gets crisp radio comms + PTT squelch + brighter pitch
            var allyRadio = VoiceDirectorModel.ComputeTeamAcousticProfile(VoiceCategory.ReloadingCoverMe, VoiceTeamRelation.Friendly, 18f, isPlayerSelfVoice: false);
            Assert(allyRadio.UseRadioComms && allyRadio.PlayRadioSquelch, "Friendly tactical callout at 18m must use radio comms + squelch");
            Assert(allyRadio.RadioLowPassHz > 2000f && allyRadio.RadioLowPassHz <= 3500f, "Radio narrowband cutoff should be ~2950Hz");
            Assert(allyRadio.RadioMinGain >= 0.15f && allyRadio.SpatialBlend < 0.5f, "Friendly radio should retain clear comms floor & partial headset blend");
            Assert(allyRadio.TeamPitchMultiplier > 1.0f, "Friendly timbre pitch should be slightly brighter");

            // 2. Enemy tactical shout stays strictly raw 3D (NO radio, NO squelch, deeper timbre)
            var enemyRaw = VoiceDirectorModel.ComputeTeamAcousticProfile(VoiceCategory.ReloadingCoverMe, VoiceTeamRelation.Enemy, 18f, isPlayerSelfVoice: false);
            Assert(!enemyRaw.UseRadioComms && !enemyRaw.PlayRadioSquelch, "Enemy must NEVER transmit over friendly radio");
            Assert(enemyRaw.SpatialBlend >= 0.99f && enemyRaw.TeamPitchMultiplier < 0.96f, "Enemy must stay pure 3D with distinct deeper timbre");

            // 3. Physiological wounds NEVER go over radio even for friendlies
            var allyWound = VoiceDirectorModel.ComputeTeamAcousticProfile(VoiceCategory.ThroatChoke, VoiceTeamRelation.Friendly, 18f, isPlayerSelfVoice: false);
            Assert(!allyWound.UseRadioComms && !allyWound.PlayRadioSquelch, "Physiological choke/pain sounds must never use radio filter");

            // 4. All 5 new combat action categories pass VoiceDirectorModel & obey physiology + extended friendly radio range
            var dir = new VoiceDirectorModel();
            VoiceCategory[] actionCats =
            {
                VoiceCategory.ReloadingCoverMe,
                VoiceCategory.MagEmpty,
                VoiceCategory.WeaponJammed,
                VoiceCategory.MedicEvacDrag,
                VoiceCategory.MedicTreating
            };
            for (int i = 0; i < actionCats.Length; i++)
            {
                var dec = dir.TryRequest(new VoiceRequest
                {
                    SpeakerId = 500 + i,
                    Category = actionCats[i],
                    SpeakerKind = SpeakerGenderAge.AdultMale,
                    DistanceToListener = 58f, // beyond raw 46m, allowed via friendly radio!
                    NowSec = 10f + i * 5f,
                    TeamRelation = VoiceTeamRelation.Friendly,
                    VariantCount = 3,
                    Seed = 1000 + i
                });
                Assert(dec.Approved && dec.EffectiveCategory == actionCats[i],
                    $"Friendly radio action callout {actionCats[i]} at 58m must be approved (reason={dec.RejectReason})");

                // Same callout from an ENEMY at 58m must be rejected as too_far!
                var enemyFar = dir.TryRequest(new VoiceRequest
                {
                    SpeakerId = 700 + i,
                    Category = actionCats[i],
                    SpeakerKind = SpeakerGenderAge.AdultMale,
                    DistanceToListener = 58f,
                    NowSec = 10f + i * 5f,
                    TeamRelation = VoiceTeamRelation.Enemy,
                    VariantCount = 3,
                    Seed = 2000 + i
                });
                Assert(!enemyFar.Approved && enemyFar.RejectReason == "too_far",
                    $"Enemy action callout {actionCats[i]} at 58m must reject as too_far (got {enemyFar.RejectReason})");
            }

            // Throat injury must still block articulate action callouts (ReloadingCoverMe)
            var choked = dir.TryRequest(new VoiceRequest
            {
                SpeakerId = 888,
                Category = VoiceCategory.ReloadingCoverMe,
                DistanceToListener = 6f,
                NowSec = 90f,
                ThroatDamaged = true,
                TeamRelation = VoiceTeamRelation.Friendly,
                VariantCount = 3,
                Seed = 888
            });
            Assert(!choked.Approved && choked.RejectReason == "throat_damaged_cannot_speak",
                "Throat-damaged soldier must not speak tactical reload callouts");
        }

        private static void TestFrameWarmupModelBudgets()
        {
            var normal = FrameWarmupModel.ComputePlan(ragdollSolverPreset: 1, expectedSoldiers: 20, isHeadless: false);
            Assert(normal.PrewarmDecals >= 48 && normal.DecalsPerFrame > 0 && normal.DecalsPerFrame <= 16,
                "Normal warmup should prewarm decals in small <=16/frame batches");
            Assert(normal.SoldierSpawnBatchPerFrame >= 3 && normal.SoldierSpawnBatchPerFrame <= 6,
                $"Soldier spawn batch should stagger across frames (got {normal.SoldierSpawnBatchPerFrame})");
            Assert(normal.EstimatedWarmupFrames >= 4 && normal.EstimatedWarmupFrames <= 10,
                $"Warmup should span multiple smooth frames (got {normal.EstimatedWarmupFrames})");

            var lowEnd = FrameWarmupModel.ComputePlan(ragdollSolverPreset: 3, expectedSoldiers: 80, isHeadless: false);
            Assert(lowEnd.PrewarmDecals < normal.PrewarmDecals && lowEnd.SoldierSpawnBatchPerFrame <= normal.SoldierSpawnBatchPerFrame,
                "Low-end / 8GB massive-battle preset must use lighter warmup & spawn batch budgets");

            var headless = FrameWarmupModel.ComputePlan(ragdollSolverPreset: 1, expectedSoldiers: 20, isHeadless: true);
            Assert(headless.PrewarmDecals == 0 && headless.EstimatedWarmupFrames == 0,
                "Headless mode must skip visual decal/texture prewarming");
        }

        private static void TestQuickBattleCatalogPresetsAndJsonRoundTrip()
        {
            Assert(QuickBattleCatalog.AllMaps.Length == 10, "Quick Battle must expose all 10 maps (7 custom + 3 vanilla)");
            Assert(QuickBattleCatalog.BuiltInPresets.Length == 4, "Quick Battle must provide 4 curated presets");
            Assert(QuickBattleCatalog.IsCustomArena(QuickBattleMapId.CqbRoom) && !QuickBattleCatalog.IsCustomArena(QuickBattleMapId.CombatZone),
                "Custom vs vanilla map classification must be exact");

            // Sanitize clamping on extreme invalid inputs
            var dirty = new QuickBattleConfig
            {
                PresetName = "   ",
                Map = (QuickBattleMapId)99,
                LightingMode = -5,
                WeatherMode = 17,
                AlphaCount = 999,
                BravoCount = 0,
                EnableCivilians = true,
                CivilianCount = 0
            };
            dirty.Sanitize();
            Assert(dirty.AlphaCount == 50 && dirty.BravoCount == 2, "Force counts must clamp to 2..50");
            Assert(dirty.LightingMode == 0 && dirty.WeatherMode == 3, "Lighting/weather must clamp to valid bounds");
            Assert(dirty.CivilianCount == 6, "Enabled civilians with 0 count should default to 6");
            Assert(!string.IsNullOrWhiteSpace(dirty.PresetName), "Empty preset name must receive clean fallback");

            // Lossless UTF-8 JSON round-trip with Cyrillic names & quotes
            var saved = new List<QuickBattleConfig>
            {
                new QuickBattleConfig
                {
                    PresetName = "Ночной \"Блокпост\" 14v18",
                    Map = QuickBattleMapId.HighwayCheckpoint,
                    LightingMode = 2,
                    WeatherMode = 2,
                    AlphaCount = 14,
                    BravoCount = 18,
                    EnableCivilians = true,
                    CivilianCount = 10,
                    EnableVehicles = true,
                    EnableFpvDrones = true,
                    EnableSurrenderPerfidy = false,
                    EnableDeepAnatomy = true,
                    JoinAsPlayer = false
                }
            };
            string json = QuickBattleCatalog.SerializePresetsJson(saved);
            var loaded = QuickBattleCatalog.DeserializePresetsJson(json);
            Assert(loaded.Count == 1, $"Expected 1 deserialized preset (got {loaded.Count})");
            var r = loaded[0];
            Assert(r.PresetName == "Ночной \"Блокпост\" 14v18", $"Preset name round-trip mismatch: '{r.PresetName}'");
            Assert(r.Map == QuickBattleMapId.HighwayCheckpoint && r.LightingMode == 2 && r.WeatherMode == 2, "Map/light/weather round-trip mismatch");
            Assert(r.AlphaCount == 14 && r.BravoCount == 18 && r.EnableCivilians && r.CivilianCount == 10, "Counts round-trip mismatch");
            Assert(r.EnableVehicles && r.EnableFpvDrones && !r.EnableSurrenderPerfidy && r.EnableDeepAnatomy && !r.JoinAsPlayer, "Toggles round-trip mismatch");
            Assert(QuickBattleCatalog.BuildSummaryRu(in r).Contains("14 vs Браво 18"), "Summary text must reflect scenario config");
        }
    }
}
