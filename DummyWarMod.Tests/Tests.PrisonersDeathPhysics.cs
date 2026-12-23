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
        // ---------------- v2.5 PRISONER LIBERATION, COMMISSAR REACTION, DISMEMBERMENT, DEATH PHYSICS & DEFORMATION ----------------

        private static void TestPrisonerLiberationArchetypesAndMercyRule()
        {
            // 1. Active captor guarding within 18m blocks liberation
            var guarded = PrisonerModel.EvaluatePrisonerLiberation(new PrisonerLiberationInput
            {
                Archetype = BotArchetype.Fanatic,
                PowCommand = PrisonerCommand.KneelDown,
                CaptorAlive = true,
                CaptorIncapacitated = false,
                CaptorDist = 8.0f,
                ActiveGuardsWithin10mWithLos = 0,
                CloseEnemiesWithin16m = 1,
                UnguardedSeconds = 12.0f,
                HasLooseWeaponWithin10m = true
            });
            Assert(!guarded.ShouldLiberate && guarded.Reason == "captor_guarding",
                $"Guarded POW must stay compliant (got {guarded.ShouldLiberate}/{guarded.Reason})");

            // 2. Another active armed enemy within 10m with LOS blocks liberation even if captor is dead
            var otherGuard = PrisonerModel.EvaluatePrisonerLiberation(new PrisonerLiberationInput
            {
                Archetype = BotArchetype.Aggressive,
                PowCommand = PrisonerCommand.HoldHere,
                CaptorAlive = false,
                ActiveGuardsWithin10mWithLos = 1,
                CloseEnemiesWithin16m = 1,
                UnguardedSeconds = 6.0f,
                HasLooseWeaponWithin10m = true
            });
            Assert(!otherGuard.ShouldLiberate && otherGuard.Reason == "other_guard_watching",
                $"Another guard in 10m LOS must block breakout (got {otherGuard.ShouldLiberate}/{otherGuard.Reason})");

            // 3. Mercy-released POW NEVER betrays/re-enters hostile breakout even for Fanatic with loose rifle
            var released = PrisonerModel.EvaluatePrisonerLiberation(new PrisonerLiberationInput
            {
                Archetype = BotArchetype.Fanatic,
                PowCommand = PrisonerCommand.Released,
                CaptorAlive = false,
                ActiveGuardsWithin10mWithLos = 0,
                CloseEnemiesWithin16m = 0,
                NearbyArmedAlliesWithin24m = 3,
                UnguardedSeconds = 20.0f,
                HasLooseWeaponWithin10m = true,
                WitnessedPowExecution = true
            });
            Assert(!released.ShouldLiberate && released.Reason == "mercy_released",
                $"Mercy-released POW must NEVER turn hostile (got {released.ShouldLiberate}/{released.Reason})");

            // 4. Severely injured (>= 0.85) cannot break out
            var critical = PrisonerModel.EvaluatePrisonerLiberation(new PrisonerLiberationInput
            {
                Archetype = BotArchetype.Vengeful,
                CaptorAlive = false,
                UnguardedSeconds = 10.0f,
                InjurySeverity = 0.88f
            });
            Assert(!critical.ShouldLiberate && critical.Reason == "severely_injured", "Critically wounded POW cannot break out");

            // 5. Bold archetypes (Fanatic/Aggressive/Vengeful/Stoic/Deceiver) break free fast even with nearby combat
            var aggrEarly = PrisonerModel.EvaluatePrisonerLiberation(new PrisonerLiberationInput
            {
                Archetype = BotArchetype.Aggressive,
                CaptorAlive = false,
                CloseEnemiesWithin16m = 2,
                UnguardedSeconds = 0.50f,
                HasLooseWeaponWithin10m = true
            });
            var aggrReady = PrisonerModel.EvaluatePrisonerLiberation(new PrisonerLiberationInput
            {
                Archetype = BotArchetype.Aggressive,
                CaptorAlive = false,
                CloseEnemiesWithin16m = 2,
                UnguardedSeconds = 1.05f,
                HasLooseWeaponWithin10m = true
            });
            Assert(!aggrEarly.ShouldLiberate, "Aggressive POW should wait for brief breakout window");
            Assert(aggrReady.ShouldLiberate && aggrReady.ScrambleForWeapon && aggrReady.ShoutCombatCry
                && aggrReady.RestoredMorale >= 62f && aggrReady.RestoredMorale <= 80f,
                $"Aggressive POW must break free quickly & scramble for rifle (morale={aggrReady.RestoredMorale:0.0})");

            var fanaticIncap = PrisonerModel.EvaluatePrisonerLiberation(new PrisonerLiberationInput
            {
                Archetype = BotArchetype.Fanatic,
                CaptorAlive = true,
                CaptorIncapacitated = true,
                CaptorDist = 4.0f,
                CloseEnemiesWithin16m = 3,
                UnguardedSeconds = 0.80f,
                HasLooseWeaponWithin10m = true
            });
            Assert(fanaticIncap.ShouldLiberate && fanaticIncap.RestoredMorale >= 75f,
                "Fanatic must break out fast once captor is incapacitated!");

            // 6. Disciplined / MedicHeart require friendlies within 24m OR no enemy within 14m
            var discUnsafe = PrisonerModel.EvaluatePrisonerLiberation(new PrisonerLiberationInput
            {
                Archetype = BotArchetype.Disciplined,
                CaptorAlive = false,
                CloseEnemiesWithin16m = 2,
                NearestEnemyDist = 11.5f,
                NearbyArmedAlliesWithin24m = 0,
                UnguardedSeconds = 3.0f
            });
            var discAllies = PrisonerModel.EvaluatePrisonerLiberation(new PrisonerLiberationInput
            {
                Archetype = BotArchetype.Disciplined,
                CaptorAlive = false,
                CloseEnemiesWithin16m = 1,
                NearestEnemyDist = 12.0f,
                NearbyArmedAlliesWithin24m = 1,
                UnguardedSeconds = 1.50f,
                HasLooseWeaponWithin10m = true
            });
            Assert(!discUnsafe.ShouldLiberate, "Disciplined POW with enemies at 11.5m and no allies should hold down");
            Assert(discAllies.ShouldLiberate && discAllies.ScrambleForWeapon, "Disciplined POW with friendly within 24m must rejoin at 1.5s");

            // 7. Cautious / Rookie require NearbyArmedAlliesWithin24m >= CloseEnemiesWithin16m
            var cautOutnumbered = PrisonerModel.EvaluatePrisonerLiberation(new PrisonerLiberationInput
            {
                Archetype = BotArchetype.Cautious,
                CaptorAlive = false,
                CloseEnemiesWithin16m = 2,
                NearbyArmedAlliesWithin24m = 1,
                UnguardedSeconds = 4.0f
            });
            var cautEven = PrisonerModel.EvaluatePrisonerLiberation(new PrisonerLiberationInput
            {
                Archetype = BotArchetype.Cautious,
                CaptorAlive = false,
                CloseEnemiesWithin16m = 1,
                NearbyArmedAlliesWithin24m = 2,
                UnguardedSeconds = 2.4f
            });
            Assert(!cautOutnumbered.ShouldLiberate, "Cautious POW must not break out while outnumbered");
            Assert(cautEven.ShouldLiberate, "Cautious POW should rejoin once allies >= close enemies");

            // 8. Coward ONLY rejoins when CloseEnemiesWithin16m == 0 && NearbyArmedAlliesWithin24m >= 1 && >= 2.5s
            var cowUnsafe = PrisonerModel.EvaluatePrisonerLiberation(new PrisonerLiberationInput
            {
                Archetype = BotArchetype.Coward,
                CaptorAlive = false,
                CloseEnemiesWithin16m = 1,
                NearbyArmedAlliesWithin24m = 3,
                UnguardedSeconds = 5.0f
            });
            var cowSafe = PrisonerModel.EvaluatePrisonerLiberation(new PrisonerLiberationInput
            {
                Archetype = BotArchetype.Coward,
                CaptorAlive = false,
                CloseEnemiesWithin16m = 0,
                NearbyArmedAlliesWithin24m = 1,
                UnguardedSeconds = 2.6f
            });
            Assert(!cowUnsafe.ShouldLiberate, "Coward must stay down whenever any enemy is within 16m");
            Assert(cowSafe.ShouldLiberate && !cowSafe.ShoutCombatCry, "Coward must rejoin once area is clear and allies are present");
        }

        private static void TestAllySurrenderReactionAndCommissarDeterrence()
        {
            // 1. Player-controlled witness or no LOS or > 24m -> None
            var playerWit = PrisonerModel.EvaluateAllySurrenderReaction(new AllySurrenderReactionInput
            {
                WitnessTraits = new BotTraits { Archetype = BotArchetype.Fanatic, Aggression = 0.95f, Empathy = 0.1f },
                WitnessArmedWithAmmo = true,
                WitnessHasLineOfSight = true,
                WitnessIsPlayerControlled = true,
                DistanceMeters = 6f,
                SquadAliveCount = 5,
                TimeSinceTeamDeserterExecSec = 40f,
                Rng01 = 0.01f
            });
            var noLosWit = PrisonerModel.EvaluateAllySurrenderReaction(new AllySurrenderReactionInput
            {
                WitnessTraits = new BotTraits { Archetype = BotArchetype.Fanatic, Aggression = 0.95f, Empathy = 0.1f },
                WitnessArmedWithAmmo = true,
                WitnessHasLineOfSight = false,
                DistanceMeters = 6f,
                SquadAliveCount = 5,
                TimeSinceTeamDeserterExecSec = 40f,
                Rng01 = 0.01f
            });
            Assert(playerWit.Kind == AllySurrenderReactionKind.None && noLosWit.Kind == AllySurrenderReactionKind.None,
                "Player-controlled or occluded witness must NEVER execute or auto-react");

            // 2. Fanatic within 16m executes on low roll (< 0.45) and shouts stop on high roll (>= 0.45)
            var fanExec = PrisonerModel.EvaluateAllySurrenderReaction(new AllySurrenderReactionInput
            {
                WitnessTraits = new BotTraits { Archetype = BotArchetype.Fanatic, Aggression = 0.85f, Empathy = 0.2f },
                WitnessArmedWithAmmo = true,
                WitnessHasLineOfSight = true,
                DistanceMeters = 12f,
                SquadAliveCount = 4,
                TimeSinceTeamDeserterExecSec = 25f,
                Rng01 = 0.20f
            });
            var fanShout = PrisonerModel.EvaluateAllySurrenderReaction(new AllySurrenderReactionInput
            {
                WitnessTraits = new BotTraits { Archetype = BotArchetype.Fanatic, Aggression = 0.85f, Empathy = 0.2f },
                WitnessArmedWithAmmo = true,
                WitnessHasLineOfSight = true,
                DistanceMeters = 12f,
                SquadAliveCount = 4,
                TimeSinceTeamDeserterExecSec = 25f,
                Rng01 = 0.70f
            });
            Assert(fanExec.Kind == AllySurrenderReactionKind.ExecuteDeserter && fanExec.ExecutionChanceUsed >= 0.40f,
                $"Fanatic witness on rng=0.20 must execute deserter (got {fanExec.Kind})");
            Assert(fanShout.Kind == AllySurrenderReactionKind.ShoutStop && fanShout.BoostNearbyResolve,
                $"Fanatic witness on rng=0.70 must fall back to ShoutStop (got {fanShout.Kind})");

            // 3. Cooldown (< 20s) and small squad (< 3) prevent execution spam
            var onCooldown = PrisonerModel.EvaluateAllySurrenderReaction(new AllySurrenderReactionInput
            {
                WitnessTraits = new BotTraits { Archetype = BotArchetype.Vengeful, Aggression = 0.9f, Empathy = 0.1f },
                WitnessArmedWithAmmo = true,
                WitnessHasLineOfSight = true,
                DistanceMeters = 10f,
                SquadAliveCount = 5,
                TimeSinceTeamDeserterExecSec = 8.0f,
                Rng01 = 0.01f
            });
            var tinySquad = PrisonerModel.EvaluateAllySurrenderReaction(new AllySurrenderReactionInput
            {
                WitnessTraits = new BotTraits { Archetype = BotArchetype.Vengeful, Aggression = 0.9f, Empathy = 0.1f },
                WitnessArmedWithAmmo = true,
                WitnessHasLineOfSight = true,
                DistanceMeters = 10f,
                SquadAliveCount = 2,
                TimeSinceTeamDeserterExecSec = 45f,
                Rng01 = 0.01f
            });
            Assert(onCooldown.Kind == AllySurrenderReactionKind.ShoutStop && tinySquad.Kind == AllySurrenderReactionKind.ShoutStop,
                "Team cooldown (<20s) and small squad (<3) must prevent deserter execution");

            // 4. Ruthless low-empathy high-aggression Commander executes (~22%); empathetic Commander only shouts stop!
            var ruthlessCmd = PrisonerModel.EvaluateAllySurrenderReaction(new AllySurrenderReactionInput
            {
                WitnessTraits = new BotTraits { Archetype = BotArchetype.Disciplined, Aggression = 0.80f, Empathy = 0.30f },
                WitnessIsCommander = true,
                WitnessArmedWithAmmo = true,
                WitnessHasLineOfSight = true,
                DistanceMeters = 14f,
                SquadAliveCount = 4,
                TimeSinceTeamDeserterExecSec = 30f,
                Rng01 = 0.10f
            });
            var kindCmd = PrisonerModel.EvaluateAllySurrenderReaction(new AllySurrenderReactionInput
            {
                WitnessTraits = new BotTraits { Archetype = BotArchetype.Disciplined, Aggression = 0.55f, Empathy = 0.72f },
                WitnessIsCommander = true,
                WitnessArmedWithAmmo = true,
                WitnessHasLineOfSight = true,
                DistanceMeters = 14f,
                SquadAliveCount = 4,
                TimeSinceTeamDeserterExecSec = 30f,
                Rng01 = 0.01f
            });
            Assert(ruthlessCmd.Kind == AllySurrenderReactionKind.ExecuteDeserter, "Ruthless commander should execute on low roll");
            Assert(kindCmd.Kind == AllySurrenderReactionKind.ShoutStop && kindCmd.BoostNearbyResolve, "Empathetic commander must ShoutStop, never execute");

            // 5. Coward witness does nothing (None)
            var cowWit = PrisonerModel.EvaluateAllySurrenderReaction(new AllySurrenderReactionInput
            {
                WitnessTraits = new BotTraits { Archetype = BotArchetype.Coward, Aggression = 0.15f, Empathy = 0.5f },
                WitnessArmedWithAmmo = true,
                WitnessHasLineOfSight = true,
                DistanceMeters = 8f,
                SquadAliveCount = 5,
                TimeSinceTeamDeserterExecSec = 50f,
                Rng01 = 0.01f
            });
            Assert(cowWit.Kind == AllySurrenderReactionKind.None, "Coward witness should not rally or execute");

            // 6. CommissarDeterrenceActive blocks surrender in EvaluateSurrender even under extreme pressure!
            var baseSurrInput = new SurrenderInput
            {
                Morale = 5f,
                Suppression = 0.95f,
                InjurySeverity = 0.55f,
                Unarmed = true,
                NearbyArmedAllies = 0,
                NearbyVisibleEnemies = 4,
                NearestEnemyDist = 5f,
                AimedAtByEnemy = true,
                DirectDemandShouted = true,
                MatchElapsedSec = 60f,
                Archetype = BotArchetype.Disciplined,
                CommissarDeterrenceActive = false
            };
            var withoutDeter = PrisonerModel.EvaluateSurrender(in baseSurrInput);
            baseSurrInput.CommissarDeterrenceActive = true;
            var withDeter = PrisonerModel.EvaluateSurrender(in baseSurrInput);
            Assert(withoutDeter.ShouldSurrender, "Baseline hopeless soldier without deterrence must surrender");
            Assert(!withDeter.ShouldSurrender && withDeter.Reason == "commissar_deterrence",
                $"CommissarDeterrenceActive MUST block surrender (got {withDeter.ShouldSurrender}/{withDeter.Reason})");
        }

        private static void TestBlastDismembermentProximityLosAndHeadPointBlank()
        {
            // 1. Torso/Pelvis can NEVER dismember
            Assert(!DismembermentModel.CanRegionDismember(AnatomicalRegion.Chest) && !DismembermentModel.CanRegionDismember(AnatomicalRegion.Pelvis),
                "Chest and Pelvis must never be dismemberable");
            var chestBlast = DismembermentModel.EvaluateBlastDismemberment(AnatomicalRegion.Chest, 0.1f, 3.0f, hasLineOfSight: true, alreadyDead: false, rng01: 0.01f);
            Assert(!chestBlast.ShouldSever, "Chest must never sever even at 0.1m");

            // 2. Calibrated proximity range hierarchy at standard grenade power (1.0)
            float rHand = DismembermentModel.GetMaxRangeMeters(AnatomicalRegion.Hand, 1.0f, true);
            float rForearm = DismembermentModel.GetMaxRangeMeters(AnatomicalRegion.Forearm, 1.0f, true);
            float rThigh = DismembermentModel.GetMaxRangeMeters(AnatomicalRegion.Thigh, 1.0f, true);
            float rHead = DismembermentModel.GetMaxRangeMeters(AnatomicalRegion.Head, 1.0f, true);
            Assert(rHand > rForearm && rForearm > rThigh && rThigh > rHead && rHead <= 1.15f,
                $"Expected Hand({rHand:0.00}) > Forearm({rForearm:0.00}) > Thigh({rThigh:0.00}) > Head({rHead:0.00}) <= 1.15m");

            // 3. Mid-range (2.1m, power=1.0): Foot/Shin can sever, Thigh (>1.85m) and Head (>1.10m) cannot!
            var footMid = DismembermentModel.EvaluateBlastDismemberment(AnatomicalRegion.Foot, 2.1f, 1.0f, true, false, 0.10f);
            var thighMid = DismembermentModel.EvaluateBlastDismemberment(AnatomicalRegion.Thigh, 2.1f, 1.0f, true, false, 0.01f);
            var headMid = DismembermentModel.EvaluateBlastDismemberment(AnatomicalRegion.Head, 1.35f, 1.0f, true, false, 0.01f);
            Assert(footMid.ShouldSever && footMid.ThrowSpeed >= 2.2f && footMid.ThrowSpeed <= 13.5f && footMid.UpwardLift >= 0.8f && footMid.AngularTumble >= 4.0f,
                "Foot at 2.1m with LOS should sever with bounded launch physics");
            Assert(!thighMid.ShouldSever && !headMid.ShouldSever, "Thigh at 2.1m and Head at 1.35m must NOT sever from standard frag");

            // 4. Point-blank Head (0.55m, power=1.0, LOS=true) DOES sever with lethal trauma shock
            var headPb = DismembermentModel.EvaluateBlastDismemberment(AnatomicalRegion.Head, 0.55f, 1.0f, true, false, 0.15f);
            Assert(headPb.ShouldSever && headPb.TraumaShock >= 95f && headPb.ArterialBleedRate >= 80f,
                "Point-blank head blast (<1.1m) must sever with maximum shock & bleed");

            // 5. Wall LOS protection cuts effective power by 75% (maxRange halves to 0.5x!)
            var forearmOpen = DismembermentModel.EvaluateBlastDismemberment(AnatomicalRegion.Forearm, 1.5f, 1.0f, hasLineOfSight: true, alreadyDead: false, rng01: 0.10f);
            var forearmWall = DismembermentModel.EvaluateBlastDismemberment(AnatomicalRegion.Forearm, 1.5f, 1.0f, hasLineOfSight: false, alreadyDead: false, rng01: 0.01f);
            Assert(forearmOpen.ShouldSever, "Exposed forearm at 1.5m should sever");
            Assert(!forearmWall.ShouldSever && forearmWall.EffectiveMaxRangeMeters < forearmOpen.EffectiveMaxRangeMeters * 0.55f,
                $"Solid wall LOS must cut effective blast range in half (open={forearmOpen.EffectiveMaxRangeMeters:0.00}m vs wall={forearmWall.EffectiveMaxRangeMeters:0.00}m)");

            // 6. Dead corpse dismemberment gives zero trauma shock & reduced bleed
            var aliveShin = DismembermentModel.EvaluateBlastDismemberment(AnatomicalRegion.Shin, 0.7f, 1.2f, true, alreadyDead: false, rng01: 0.05f);
            var deadShin = DismembermentModel.EvaluateBlastDismemberment(AnatomicalRegion.Shin, 0.7f, 1.2f, true, alreadyDead: true, rng01: 0.05f);
            Assert(aliveShin.ShouldSever && deadShin.ShouldSever && deadShin.TraumaShock == 0f && deadShin.ArterialBleedRate < aliveShin.ArterialBleedRate * 0.35f,
                "Already-dead corpse dismemberment must have 0 trauma shock and reduced post-mortem bleed");
        }

        private static void TestDeathPhysicsProfilesAndHitImpulseBounds()
        {
            // 1. Brainstem / upper neck -> InstantCnsCollapse with strictly positive tiny deathFade (> 0)
            var cns = DeathPhysicsModel.EvaluateDeathProfile(AnatomicalRegion.Head, hitBrainstemOrUpperNeck: true, hitHeartOrAorta: false, bledOut: false, fromBlastOrDismember: false, rng01: 0.90f);
            Assert(cns.Kind == DeathProfileKind.InstantCnsCollapse && cns.DeathFadeSeconds > 0.01f && cns.DeathFadeSeconds <= 0.06f
                && !cns.FencingPosture && cns.SpasmSeconds == 0f && cns.DropWeaponImmediately && cns.CollapseDownwardBias >= 0.30f,
                $"Brainstem hit must yield InstantCnsCollapse (got {cns.Kind}, fade={cns.DeathFadeSeconds:0.000})");

            // 2. Cranial headshot splits between InstantCnsCollapse (low rng) and CerebralFencingSpasm (high rng)
            var headInst = DeathPhysicsModel.EvaluateDeathProfile(AnatomicalRegion.Head, false, false, false, false, rng01: 0.25f);
            var headFenc = DeathPhysicsModel.EvaluateDeathProfile(AnatomicalRegion.Head, false, false, false, false, rng01: 0.85f);
            Assert(headInst.Kind == DeathProfileKind.InstantCnsCollapse && !headInst.FencingPosture, "Headshot rng=0.25 -> InstantCnsCollapse");
            Assert(headFenc.Kind == DeathProfileKind.CerebralFencingSpasm && headFenc.FencingPosture && headFenc.SpasmSeconds >= 0.24f
                && headFenc.ResidualTwitchCount >= 2 && headFenc.ResidualReflexWindowSeconds >= 2.0f && headFenc.DropWeaponImmediately,
                $"Headshot rng=0.85 -> CerebralFencingSpasm with twitches (got {headFenc.Kind}, twitches={headFenc.ResidualTwitchCount})");

            // 3. Thoracic / heart lethal trauma -> progressive 0.70..1.15s ThoracicAgonyCrumple
            var chestDeath = DeathPhysicsModel.EvaluateDeathProfile(AnatomicalRegion.Chest, false, hitHeartOrAorta: true, bledOut: false, fromBlastOrDismember: false, rng01: 0.50f);
            Assert(chestDeath.Kind == DeathProfileKind.ThoracicAgonyCrumple && chestDeath.DeathFadeSeconds >= 0.70f && chestDeath.DeathFadeSeconds <= 1.15f && !chestDeath.FencingPosture,
                $"Heart/torso kill must yield ThoracicAgonyCrumple 0.70..1.15s (got {chestDeath.Kind}, fade={chestDeath.DeathFadeSeconds:0.00})");

            // 4. Exsanguination slump & blast collapse
            var bleedDeath = DeathPhysicsModel.EvaluateDeathProfile(AnatomicalRegion.Thigh, false, false, bledOut: true, fromBlastOrDismember: false, rng01: 0.5f);
            var blastDeath = DeathPhysicsModel.EvaluateDeathProfile(AnatomicalRegion.Chest, false, false, bledOut: false, fromBlastOrDismember: true, rng01: 0.2f);
            Assert(bleedDeath.Kind == DeathProfileKind.ExsanguinationSlump && bleedDeath.DeathFadeSeconds >= 1.15f && !bleedDeath.DropWeaponImmediately,
                "Bleed-out must produce slow ExsanguinationSlump");
            Assert(blastDeath.Kind == DeathProfileKind.BlastTraumaCollapse && blastDeath.DeathFadeSeconds >= 0.08f && blastDeath.DeathFadeSeconds <= 0.20f && blastDeath.DropWeaponImmediately,
                "Blast/dismemberment must produce BlastTraumaCollapse");

            // 5. Realistic weight-calibrated hit impulse bounds (even at extreme 12.0 .50 BMG energy — never cartoonish 10m launches!)
            var headImp = DeathPhysicsModel.EvaluateHitImpulse(AnatomicalRegion.Head, 12.0f, lethalHit: true);
            var chestImp = DeathPhysicsModel.EvaluateHitImpulse(AnatomicalRegion.Chest, 12.0f, lethalHit: true);
            var chestNonLethal = DeathPhysicsModel.EvaluateHitImpulse(AnatomicalRegion.Chest, 2.5f, lethalHit: false);
            var shinImp = DeathPhysicsModel.EvaluateHitImpulse(AnatomicalRegion.Shin, 2.5f, lethalHit: false);
            var handImp = DeathPhysicsModel.EvaluateHitImpulse(AnatomicalRegion.Hand, 2.5f, lethalHit: false);

            Assert(headImp.LinearImpulseNs >= 1.2f && headImp.LinearImpulseNs <= 6.8f && headImp.TorqueImpulseNm <= 3.4f && headImp.UpwardBias > 0f,
                $"Head impulse out of realistic bounds: lin={headImp.LinearImpulseNs:0.00}, trq={headImp.TorqueImpulseNm:0.00}");
            Assert(chestImp.LinearImpulseNs <= 16.0f && chestImp.TorqueImpulseNm <= 7.2f && chestImp.LinearImpulseNs > chestNonLethal.LinearImpulseNs,
                $"Chest impulse out of realistic bounds: lin={chestImp.LinearImpulseNs:0.00}");
            Assert(shinImp.LinearImpulseNs <= 8.2f && shinImp.DownwardBuckle >= 0.30f,
                $"Shin hit must apply realistic leg-buckle downward component (buckle={shinImp.DownwardBuckle:0.00})");
            Assert(handImp.LinearImpulseNs >= 0.3f && handImp.LinearImpulseNs <= 1.9f,
                $"Hand impulse out of realistic bounds: lin={handImp.LinearImpulseNs:0.00}");
        }

        private static void TestRecalibratedDeformationTightHeadAndSharpProfile()
        {
            // 1. Tight single-hit Head gunshot crater MUST stay <= 0.016m across pistol, rifle & heavy energies (no half-face pits!)
            float[] energies = { 0.5f, 1.5f, 3.5f, 9.0f };
            for (int i = 0; i < energies.Length; i++)
            {
                var head = DeformationModel.ComputeImpactDeformation(AnatomicalRegion.Head, energies[i], isExitWound: false, isBluntArmorDent: false, boneFractured: false);
                Assert(head.CraterRadiusMeters >= 0.008f && head.CraterRadiusMeters <= 0.016f,
                    $"Head single-hit entry radius at e={energies[i]} must be 0.008..0.016m (got {head.CraterRadiusMeters:0.000}m)");
                Assert(head.CraterDepthMeters >= 0.004f && head.CraterDepthMeters <= 0.0115f,
                    $"Head single-hit entry depth at e={energies[i]} must be 0.004..0.011m (got {head.CraterDepthMeters:0.000}m)");
            }

            // 2. Exit wound wider & sharper everted lip (RimBulgeMeters == 0.45 * depth)
            var headExit = DeformationModel.ComputeImpactDeformation(AnatomicalRegion.Head, 3.0f, isExitWound: true, isBluntArmorDent: false, boneFractured: false);
            Assert(headExit.CraterRadiusMeters >= 0.015f && headExit.CraterRadiusMeters <= 0.028f,
                $"Head exit radius must be 1.5..2.8cm (got {headExit.CraterRadiusMeters:0.000}m)");
            Assert(Math.Abs(headExit.RimBulgeMeters - headExit.CraterDepthMeters * 0.45f) < 0.0005f,
                "Exit wound RimBulgeMeters must equal depth * 0.45");

            // 3. Sharp radial profile: steep (1-t)^2.2 inner puncture & narrow outer lip ending strictly at 1.38*r!
            var chestEntry = DeformationModel.ComputeImpactDeformation(AnatomicalRegion.Chest, 2.5f, false, false, false);
            float c0 = DeformationModel.EvaluateRadialProfile(0f, in chestEntry, 0.5f);
            float cHalf = DeformationModel.EvaluateRadialProfile(chestEntry.CraterRadiusMeters * 0.5f, in chestEntry, 0.5f);
            float cLip = DeformationModel.EvaluateRadialProfile(chestEntry.CraterRadiusMeters * 1.19f, in chestEntry, 0.5f);
            float cOutside = DeformationModel.EvaluateRadialProfile(chestEntry.CraterRadiusMeters * 1.40f, in chestEntry, 0.5f);
            Assert(cHalf / c0 < 0.26f, $"Inner puncture profile must be steep (1-t)^2.2 (~0.217), got ratio {cHalf / c0:0.000}");
            Assert(cLip < 0f && cOutside == 0f,
                $"Outer rim must peak near 1.19*r ({cLip:0.0000}) and vanish cleanly by 1.40*r ({cOutside:0.0000})");

            // 4. Cumulative multi-shot ThroughPerforation still triggers cleanly
            var tracker = new WoundClusterTracker();
            SimVec3 p = new SimVec3(0f, 0.02f, 0.10f);
            SimVec3 d = new SimVec3(0f, 0f, -1f);
            tracker.RecordImpact(AnatomicalRegion.Chest, 0, p, d, 1.3f, false);
            tracker.RecordImpact(AnatomicalRegion.Chest, 0, p, d, 1.3f, false);
            var third = tracker.RecordImpact(AnatomicalRegion.Chest, 0, p, d, 1.3f, false);
            var perfSpec = DeformationModel.ComputeImpactDeformation(AnatomicalRegion.Chest, 1.3f, false, false, true, in third);
            Assert(third.Stage == PerforationStage.ThroughPerforation && perfSpec.PunchThroughHole,
                "3 cumulative rifle hits in chest must still reach ThroughPerforation after recalibration!");
        }

    }
}
