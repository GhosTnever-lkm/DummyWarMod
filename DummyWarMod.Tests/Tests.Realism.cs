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
        // ---------------- V2.2 REALISM, PERSONALITIES, WOUNDS, PERFIDY, CIVILIANS & MAP OPT ----------------

        private static void TestSvdLethalityKillsInOneToTwoBodyHits()
        {
            // SVD 7.62x54R: mass=0.0098kg, v=830m/s -> Ballistics energy ~ 3.20 * 1.35 = 4.32
            float svdEnergy = BallisticsModel.EnergyOf(0.0098f, 830f) * 1.35f;
            Assert(svdEnergy >= 3.8f, $"Expected SVD normalized energy >=3.8, got {svdEnergy:0.00}");

            // Even worst-case rng=0.95 (plate catches 1st SVD hit): massive backface trauma + knockdown, AND 2nd hit GUARANTEED penetrates & kills!
            var hit1 = LethalityModel.EvaluateArmor(isChest: true, isHead: false, hasPlate: true, hasHelmet: true, priorPlateHits: 0, svdEnergy, 0.95f, rng01: 0.95f);
            Assert(hit1.Outcome == ArmorOutcome.StoppedByPlate && hit1.BackfaceTrauma >= 35f && hit1.KnockdownForce,
                $"Stopped 1st SVD hit must cause heavy backface trauma & knockdown (got trauma={hit1.BackfaceTrauma:0})");

            var hit2 = LethalityModel.EvaluateArmor(isChest: true, isHead: false, hasPlate: true, hasHelmet: true, priorPlateHits: hit1.PlateDamageAdded, svdEnergy, 0.95f, rng01: 0.95f);
            Assert(hit2.Outcome == ArmorOutcome.PenetratedPlate, "2nd SVD chest hit MUST penetrate plate!");

            var torso2 = LethalityModel.EvaluatePenetratingTorsoHit(isChest: true, isPelvis: false, hit2.ResidualEnergy, currentTrauma: hit1.BackfaceTrauma, hitVitalOrgan: false, isCivilian: false);
            Assert(torso2.ForceCollapse && (hit1.BackfaceTrauma + torso2.ExtraTrauma + 28f) >= 135f,
                $"2 SVD chest hits must severely incapacitate/kill (projected trauma={hit1.BackfaceTrauma + torso2.ExtraTrauma + 28f:0})");

            // Direct AP penetration on Hit 1 (rng < 0.68): immediately penetrates & collapses/kills!
            var ap1 = LethalityModel.EvaluateArmor(true, false, true, true, 0, svdEnergy, 0.95f, rng01: 0.25f);
            Assert(ap1.Outcome == ArmorOutcome.PenetratedPlate, "Close direct SVD shot should frequently penetrate plate on Hit 1");
            var torsoVital = LethalityModel.EvaluatePenetratingTorsoHit(true, false, ap1.ResidualEnergy, 0f, hitVitalOrgan: true, isCivilian: false);
            Assert(torsoVital.InstantLethal, "Direct penetrating SVD hit to vital chest organs must be 1-shot lethal!");
        }

        private static void TestRifleVsPistolArmorPlateDurability()
        {
            // 5.45x39 AK-74: energy ~ 1.95 -> stops 2 hits, 3rd penetrates! (Vanilla stopped 6!)
            float akEnergy = BallisticsModel.EnergyOf(0.0034f, 880f);
            int plateDmg = 0;
            var r1 = LethalityModel.EvaluateArmor(true, false, true, false, plateDmg, akEnergy, 0.95f, 0.5f);
            plateDmg += r1.PlateDamageAdded;
            var r2 = LethalityModel.EvaluateArmor(true, false, true, false, plateDmg, akEnergy, 0.95f, 0.5f);
            plateDmg += r2.PlateDamageAdded;
            var r3 = LethalityModel.EvaluateArmor(true, false, true, false, plateDmg, akEnergy, 0.95f, 0.5f);
            Assert(r1.Outcome == ArmorOutcome.StoppedByPlate && r2.Outcome == ArmorOutcome.StoppedByPlate && r3.Outcome == ArmorOutcome.PenetratedPlate,
                $"AK-74 must stop 2 plate hits and penetrate on 3rd (got {r1.Outcome}, {r2.Outcome}, {r3.Outcome})");

            // 9mm pistol (energy ~ 1.0): plate reliably stops 4 hits
            float pistolEnergy = BallisticsModel.EnergyOf(0.0075f, 360f);
            var p3 = LethalityModel.EvaluateArmor(true, false, true, false, priorPlateHits: 2, pistolEnergy, 0.95f, 0.5f);
            Assert(p3.Outcome == ArmorOutcome.StoppedByPlate, "9mm pistol should be stopped by chest plate");
        }

        private static void TestHelmetDeflectionAndPenetration()
        {
            var pistolHit = LethalityModel.EvaluateArmor(false, true, false, true, 0, 1.0f, 0.90f, 0.5f);
            Assert(pistolHit.Outcome == ArmorOutcome.DeflectedByHelmet && pistolHit.HelmetConcussion, "Helmet should stop pistol round with concussion animation");

            var svdDirect = LethalityModel.EvaluateArmor(false, true, false, true, 0, 4.1f, 0.92f, 0.2f);
            Assert(svdDirect.Outcome == ArmorOutcome.PenetratedHelmet, "Direct SVD headshot must penetrate helmet");

            var svdGraze = LethalityModel.EvaluateArmor(false, true, false, true, 0, 4.1f, 0.25f, 0.1f);
            Assert(svdGraze.Outcome == ArmorOutcome.DeflectedByHelmet && svdGraze.HelmetConcussion, "Extreme grazing SVD hit can deflect off helmet with concussion");
        }

        private static void TestTenDistinctBotPersonalities()
        {
            var seen = new HashSet<BotArchetype>();
            for (int seed = 1; seed <= 400; seed++)
            {
                var tr = BotPersonalityModel.GenerateTraits(seed * 73, false, false);
                seen.Add(tr.Archetype);
                Assert(tr.Courage > 0f && tr.Courage <= 1f && tr.PainTolerance > 0f && tr.Deception >= 0f, "Traits must stay bounded");
            }
            // All 9 base archetypes (Vengeful is activated dynamically on POW witness) must appear!
            Assert(seen.Contains(BotArchetype.Coward) && seen.Contains(BotArchetype.Fanatic) && seen.Contains(BotArchetype.Deceiver) && seen.Contains(BotArchetype.MedicHeart),
                $"Expected diverse roster of archetypes (found {seen.Count}: {string.Join(",", seen)})");
            Assert(seen.Count >= 9, $"Expected all 9 spawn archetypes across 400 seeds, got {seen.Count}");
        }

        private static void TestOpenFieldBandagingBlockedUnderFire()
        {
            var traits = BotPersonalityModel.GenerateTraits(10, false, false);
            // Exposed in open field, enemy at 45m (vanilla allowed bandaging here!), under light fire -> MUST BE BLOCKED!
            bool openUnderFire = BotPersonalityModel.CanSafelySelfBandage(
                inCover: false, underFire: true, suppression: 0.25f, enemyVisible: true, enemyDist: 45f,
                isOnGroundCrippled: false, openBleedingRate: 0.30f, in traits);
            Assert(!openUnderFire, "Soldier exposed in open field under fire MUST NOT kneel to bandage!");

            // Exposed with visible enemy at 60m even at 0 suppression -> MUST seek cover first!
            bool openVisibleEnemy = BotPersonalityModel.CanSafelySelfBandage(
                inCover: false, underFire: false, suppression: 0.05f, enemyVisible: true, enemyDist: 60f,
                isOnGroundCrippled: false, openBleedingRate: 0.25f, in traits);
            Assert(!openVisibleEnemy, "Soldier exposed to visible enemy at 60m must get to cover before bandaging!");

            // Behind cover, moderate suppression, enemy at 45m -> SAFE to bandage!
            bool behindCover = BotPersonalityModel.CanSafelySelfBandage(
                inCover: true, underFire: true, suppression: 0.35f, enemyVisible: false, enemyDist: 45f,
                isOnGroundCrippled: false, openBleedingRate: 0.30f, in traits);
            Assert(behindCover, "Wounded soldier safely behind cover should be allowed to bandage");
        }

        private static void TestIndividualHitReactionsDiverge()
        {
            var coward = new BotTraits { Archetype = BotArchetype.Coward, Courage = 0.2f, SelfPreservation = 0.95f, PainTolerance = 0.25f };
            var fanatic = new BotTraits { Archetype = BotArchetype.Fanatic, Courage = 0.96f, Aggression = 0.92f, PainTolerance = 0.92f };
            var disciplined = new BotTraits { Archetype = BotArchetype.Disciplined, Courage = 0.65f, Caution = 0.60f, PainTolerance = 0.64f };

            var openHit = new HitReactionInput
            {
                InjurySeverity = 0.35f, HitEnergy = 1.9f, InCover = false, UnderFire = true, EnemyVisible = true,
                NearestEnemyDist = 35f, NearbyAllies = 1, Morale = 60f, Suppression = 0.30f, Rng01 = 0.4f
            };

            var rCoward = BotPersonalityModel.EvaluateHitReaction(in coward, in openHit);
            var rFanatic = BotPersonalityModel.EvaluateHitReaction(in fanatic, in openHit);
            var rDisc = BotPersonalityModel.EvaluateHitReaction(in disciplined, in openHit);

            Assert(rCoward.Kind == HitReactionKind.PanicFlee && rCoward.ForbidImmediateBandage, $"Coward must panic flee (got {rCoward.Kind})");
            Assert(rFanatic.Kind == HitReactionKind.AdrenalineReturnFire && rFanatic.ForbidImmediateBandage, $"Fanatic must adrenaline return fire (got {rFanatic.Kind})");
            Assert(rDisc.Kind == HitReactionKind.SprintToCover && rDisc.ForbidImmediateBandage, $"Disciplined soldier must sprint to cover (got {rDisc.Kind})");

            var legHit = openHit;
            legHit.IsLegHit = true;
            legHit.InjurySeverity = 0.45f;
            var rLeg = BotPersonalityModel.EvaluateHitReaction(in disciplined, in legHit);
            Assert(rLeg.Kind == HitReactionKind.DiveProneAndCrawl, $"Heavy leg hit in open must drop prone & crawl to cover (got {rLeg.Kind})");
        }

        private static void TestFemoralLegArteryWoundAnimation()
        {
            var kind = WoundAnimationModel.ClassifyHit(
                isHead: false, headLocalY: 0f, isChest: false, chestLocalY: 0f,
                isPelvis: false, isThigh: true, isShinOrFoot: false, isArm: false,
                hitArtery: true, hitLungOrHeart: false, hitGut: false, helmetStopped: false, energy: 2.0f);
            Assert(kind == WoundAnimKind.FemoralLegArtery, $"Thigh arterial hit must classify as FemoralLegArtery (got {kind})");

            var anim = new WoundAnimationModel();
            anim.Trigger(kind, 2.0f, limbSide: 0);
            var sys = anim.Step(0.1f, heartPhase: 0.25f, bloodPressure01: 0.9f, consciousness01: 0.9f, isDead: false);
            var dia = anim.Step(0.1f, heartPhase: 0.75f, bloodPressure01: 0.9f, consciousness01: 0.9f, isDead: false);

            Assert(sys.Active && sys.ClutchWithBothHands && sys.DropTwoHandWeapon && sys.ForceKneelOrSit,
                "Femoral artery hit must drop weapon, kneel/sit & clutch thigh with BOTH hands!");
            Assert(sys.PulseIntensity01 > 0.75f && dia.PulseIntensity01 < 0.05f && sys.ExtraBleedMlPerSec > dia.ExtraBleedMlPerSec * 2f,
                $"Femoral artery must pulse strongly on systole ({sys.ExtraBleedMlPerSec:0} vs {dia.ExtraBleedMlPerSec:0} ml/s)");
        }

        private static void TestAllDetailedWoundAnimations()
        {
            Assert(WoundAnimationModel.ClassifyHit(false, 0, false, 0, true, false, false, false, false, false, true, false, 1.8f) == WoundAnimKind.AbdomenGut, "Gut hit classification");
            Assert(WoundAnimationModel.ClassifyHit(false, 0, true, 0, false, false, false, false, false, true, false, false, 1.9f) == WoundAnimKind.ChestLung, "Chest lung classification");
            Assert(WoundAnimationModel.ClassifyHit(false, 0, false, 0, false, false, false, true, false, false, false, false, 1.5f) == WoundAnimKind.ArmShoulder, "Arm hit classification");
            Assert(WoundAnimationModel.ClassifyHit(true, 0.05f, false, 0, false, false, false, false, false, false, false, true, 1.4f) == WoundAnimKind.HelmetConcussion, "Helmet stop classification");

            var anim = new WoundAnimationModel();
            anim.Trigger(WoundAnimKind.AbdomenGut, 1.8f);
            var gut = anim.Step(0.2f, 0.1f, 0.9f, 0.9f, false);
            Assert(gut.TargetHunch >= 0.85f && gut.ClutchWithBothHands && gut.SpeedMultiplier < 0.5f, "Gut hit must double soldier over clutching stomach");

            // Higher priority Neck/Femoral overrides lower priority LegLimp!
            anim.Reset();
            anim.Trigger(WoundAnimKind.LegLimpStumble, 1.2f, 1);
            anim.Trigger(WoundAnimKind.FemoralLegArtery, 2.0f, 1);
            Assert(anim.ActiveKind == WoundAnimKind.FemoralLegArtery, "Femoral artery must override minor leg limp");

            anim.Stabilize();
            Assert(!anim.Active, "Stabilizing must clear active wound animation");
        }

        private static void TestFakeSurrenderPlanningAndAmbush()
        {
            var deceiver = new BotTraits { Archetype = BotArchetype.Deceiver, Deception = 0.92f, Courage = 0.7f };
            var coward = new BotTraits { Archetype = BotArchetype.Coward, Deception = 0.1f, Courage = 0.2f };

            bool decPlans = PrisonerModel.ShouldPlanFakeSurrender(new PerfidyPlanInput
            {
                Traits = deceiver, HasConcealedSidearmOrGrenade = true, InjurySeverity = 0.2f, Rng01 = 0.3f
            });
            bool cowPlans = PrisonerModel.ShouldPlanFakeSurrender(new PerfidyPlanInput
            {
                Traits = coward, HasConcealedSidearmOrGrenade = true, InjurySeverity = 0.2f, Rng01 = 0.05f
            });
            Assert(decPlans && !cowPlans, $"Deceiver should fake surrender while Coward should not ({decPlans}, {cowPlans})");

            // While captor aims right at them (angle = 8 deg) -> does NOT ambush yet!
            bool premature = PrisonerModel.ShouldTriggerFakeSurrenderAmbush(new PerfidyAmbushInput
            {
                FakeDurationSec = 3.0f, CaptorDist = 5f, CaptorAimAngleAwayDeg = 8f, CaptorReloadingOrBandaging = false,
                CaptorAlive = true, HasConcealedWeapon = true, CompletelyDisarmed = false
            });
            Assert(!premature, "Faking POW must wait while captor aims straight at them");

            // Captor turns back (angle = 110 deg) -> AMBUSHES!
            bool ambushTurn = PrisonerModel.ShouldTriggerFakeSurrenderAmbush(new PerfidyAmbushInput
            {
                FakeDurationSec = 2.5f, CaptorDist = 6f, CaptorAimAngleAwayDeg = 110f, CaptorReloadingOrBandaging = false,
                CaptorAlive = true, HasConcealedWeapon = true, CompletelyDisarmed = false
            });
            Assert(ambushTurn, "Faking POW MUST ambush when captor turns back!");
        }

        private static void TestFullDisarmFoilsAmbushAndWarCrimeRule()
        {
            // Fully disarmed via [4] and no dropped gun within 5m -> ambush FOILED!
            bool afterDisarm = PrisonerModel.ShouldTriggerFakeSurrenderAmbush(new PerfidyAmbushInput
            {
                FakeDurationSec = 5.0f, CaptorDist = 5f, CaptorAimAngleAwayDeg = 150f, CaptorAlive = true,
                HasConcealedWeapon = true, DroppedWeaponWithin5m = false, CompletelyDisarmed = true
            });
            Assert(!afterDisarm, "Full disarm [4] with no loose gun nearby must prevent fake surrender ambush!");

            // War-crime rule: shooting genuine POW = war crime; shooting betrayed ambusher = NOT war crime!
            Assert(PrisonerModel.CountsAsPowExecution(isCaptive: true, PerfidyState.None), "Killing genuine POW counts as POW execution");
            Assert(!PrisonerModel.CountsAsPowExecution(isCaptive: true, PerfidyState.AmbushTriggered), "Killing ambushing fake-surrenderer must NOT count as POW execution");
        }

        private static void TestCivilianProfilesAndProportions()
        {
            var man = CivilianModel.GenerateProfile(101, CivilianKind.Man);
            var woman = CivilianModel.GenerateProfile(102, CivilianKind.Woman);
            var child = CivilianModel.GenerateProfile(103, CivilianKind.Child);
            var elderly = CivilianModel.GenerateProfile(104, CivilianKind.Elderly);

            Assert(child.BodyScale < 0.72f && man.BodyScale >= 0.99f && woman.BodyScale < man.BodyScale,
                $"Expected distinct civilian scales: Man={man.BodyScale}, Woman={woman.BodyScale}, Child={child.BodyScale}");
            Assert(elderly.RunSpeed < man.RunSpeed * 0.65f && elderly.MaxStamina < 0.55f && elderly.HunchBase > 0.25f,
                "Elderly must be slower, hunch naturally & tire much faster than young adults");
        }

        private static void TestCivilianBehaviorsAndFamilyProtection()
        {
            // 1. Protective parent rushes to protect child when shots erupt
            var parentProf = CivilianModel.GenerateProfile(1, CivilianKind.Woman);
            parentProf.Personality = CivilianPersonality.ProtectiveParent;
            var parent = new CivilianModel(parentProf);
            parent.OnGunshotOrBlast(18f, 1.0f);
            var pOut = parent.Step(new CivilianStepInput { Dt = 0.2f, NearestGunshotDist = 18f, TimeSinceGunshot = 0.5f, HasChildNearby = true, NearestSoldierDist = 20f });
            Assert(pOut.State == CivilianAiState.ProtectChild && pOut.MoveSpeed > 1.5f, $"Parent must move to protect child (got {pOut.State})");

            // 2. Child tightly follows parent
            var child = new CivilianModel(CivilianModel.GenerateProfile(2, CivilianKind.Child));
            child.OnGunshotOrBlast(18f, 1.0f);
            var cOut = child.Step(new CivilianStepInput { Dt = 0.2f, NearestGunshotDist = 18f, TimeSinceGunshot = 0.5f, HasParentNearby = true, NearestSoldierDist = 20f });
            Assert(cOut.State == CivilianAiState.FollowParent && cOut.MoveSpeed > 1.5f, $"Scared child must follow parent (got {cOut.State})");

            // 3. Soldier aiming close -> civilian yields with HandsUp
            var man = new CivilianModel(CivilianModel.GenerateProfile(3, CivilianKind.Man));
            var yOut = man.Step(new CivilianStepInput { Dt = 0.2f, NearestSoldierDist = 5f, SoldierAimingClose = true, NearestGunshotDist = 999f, TimeSinceGunshot = 99f });
            Assert(yOut.State == CivilianAiState.HandsUpYield && yOut.HandsUp && yOut.MoveSpeed == 0f, "Civilian must raise hands when armed soldier aims close");
        }

        private static void TestMapOptimizationClassifier()
        {
            // Distant smoke & ash -> CULLED at Level 1 & 2!
            var farSmoke = MapOptModel.ClassifyParticleSystem("Smoke column", "Distant smoke", false, false);
            Assert(farSmoke == MapOptCategory.CullDistantSmoke && MapOptModel.ShouldDisableCategory(farSmoke, 1, false), "Distant smoke must be culled at MapOptLevel=1");

            // Tactical smoke grenade (SmokeScreen) & bullet impacts -> STRICTLY KEPT!
            var tactSmoke = MapOptModel.ClassifyParticleSystem("Smoke", "SmokeScreen", false, isTacticalSmokeGrenade: true);
            Assert(tactSmoke == MapOptCategory.KeepTactical && !MapOptModel.ShouldDisableCategory(tactSmoke, 2, true), "Tactical smoke grenades must NEVER be culled!");

            // Map edge border -> STRICTLY KEPT!
            var border = MapOptModel.ClassifySceneMesh("Map edge (invisible)", "Panorama", true, 300f, false, false);
            Assert(border == MapOptCategory.KeepTactical, "Map edge borders must NEVER be culled!");

            // Distant city & grass -> culled at Aggressive (Level 2)
            var city = MapOptModel.ClassifySceneMesh("Distant city", "Atmosphere", false, 800f, false, false);
            var grass = MapOptModel.ClassifySceneMesh("Dry grass 12", "Ground", false, 0.4f, false, false);
            Assert(city == MapOptCategory.CullDistantScenery && MapOptModel.ShouldDisableCategory(city, 2, false), "Distant city culled in Aggressive mode");
            Assert(grass == MapOptCategory.CullSmallClutter && MapOptModel.ShouldDisableCategory(grass, 2, false), "Grass culled in Aggressive mode");
        }

        private static void TestAnatomySpinalCordParalyzesWithoutInstantDeath()
        {
            // Shot straight through Thoracic spine along Chest posterior midline (localZ = -0.095)
            var hitT = AnatomyModel.TraceOrgans(AnatomicalRegion.Chest, new SimVec3(0f, 0f, -0.15f), new SimVec3(0f, 0f, -0.04f));
            Assert((hitT & AnatomicalOrgan.ThoracicSpine) != 0, $"Expected ThoracicSpine hit, got {hitT}");

            var model = new AnatomyModel();
            var outT = model.ApplyOrganDamage(hitT, 1.8f);
            Assert(outT.ImmediateCollapse && outT.ParalyzeLegs && !outT.InstantFatal && !outT.ParalyzeArms,
                $"Thoracic spine must collapse & paralyze legs WITHOUT instant death! (fatal={outT.InstantFatal}, legs={outT.ParalyzeLegs}, collapse={outT.ImmediateCollapse})");
            Assert(model.GetSnapshot().MoveSpeedMult == 0f, "Paralyzed soldier MoveSpeedMult must be 0");

            // Lumbar spine hit in Pelvis -> also immediate paraplegia without instant death
            var hitL = AnatomyModel.TraceOrgans(AnatomicalRegion.Pelvis, new SimVec3(0f, 0.02f, -0.14f), new SimVec3(0f, 0.02f, -0.05f));
            Assert((hitL & AnatomicalOrgan.LumbarSpine) != 0, $"Expected LumbarSpine hit, got {hitL}");
            var model2 = new AnatomyModel();
            var outL = model2.ApplyOrganDamage(hitL, 1.6f);
            Assert(outL.ImmediateCollapse && outL.ParalyzeLegs && !outL.InstantFatal, "Lumbar spine must paralyze legs without instant death");
        }

        private static void TestAnatomyCervicalAndTracheaChoking()
        {
            // Cervical spine -> quadriplegia + breathing paralyzed, NOT instant death!
            var hitC = AnatomyModel.TraceOrgans(AnatomicalRegion.Chest, new SimVec3(0f, 0.22f, -0.10f), new SimVec3(0f, 0.22f, 0.0f));
            Assert((hitC & AnatomicalOrgan.CervicalSpine) != 0, $"Expected CervicalSpine hit, got {hitC}");
            var m1 = new AnatomyModel();
            var outC = m1.ApplyOrganDamage(hitC, 1.5f);
            Assert(outC.ParalyzeLegs && outC.ParalyzeArms && outC.ParalyzeBreathing && !outC.InstantFatal && outC.CannotShoutClearWords,
                "Cervical spine must paralyze limbs & breathing without instant death");

            // Trachea hit -> cannot shout clear words, throat damaged, drop weapon!
            var hitTr = AnatomyModel.TraceOrgans(AnatomicalRegion.Chest, new SimVec3(0f, 0.22f, 0.09f), new SimVec3(0f, 0.22f, 0.0f));
            Assert((hitTr & AnatomicalOrgan.Trachea) != 0, $"Expected Trachea hit, got {hitTr}");
            var m2 = new AnatomyModel();
            var outTr = m2.ApplyOrganDamage(hitTr, 1.4f);
            Assert(outTr.CannotShoutClearWords && outTr.DropWeapon && m2.ThroatDamaged, "Trachea hit must impair voice and drop weapon");
        }

        private static void TestAnatomyTwentyOrgansDistinctConsequences()
        {
            // Brain -> instant fatal
            var brain = AnatomyModel.TraceOrgans(AnatomicalRegion.Head, new SimVec3(0f, 0.06f, 0.12f), new SimVec3(0f, 0.06f, -0.12f));
            var mB = new AnatomyModel();
            Assert((brain & AnatomicalOrgan.Brain) != 0 && mB.ApplyOrganDamage(brain, 1.5f).InstantFatal, "Brain hit must be instant fatal");

            // Eyes -> blinded + drop weapon
            var eyes = AnatomyModel.TraceOrgans(AnatomicalRegion.Head, new SimVec3(-0.08f, 0.018f, 0.082f), new SimVec3(0.08f, 0.018f, 0.082f));
            var mE = new AnatomyModel();
            var outE = mE.ApplyOrganDamage(eyes, 1.0f);
            Assert((eyes & AnatomicalOrgan.Eyes) != 0 && outE.Blinded && outE.DropWeapon, "Eyes hit must blind & drop weapon");

            // Heart, Lungs, Liver, Spleen, Kidneys, Femoral, Femur bone
            var heart = AnatomyModel.TraceOrgans(AnatomicalRegion.Chest, new SimVec3(-0.035f, -0.005f, 0.12f), new SimVec3(-0.035f, -0.005f, 0.01f));
            var liver = AnatomyModel.TraceOrgans(AnatomicalRegion.Chest, new SimVec3(0.08f, -0.155f, 0.12f), new SimVec3(0.08f, -0.155f, -0.02f));
            var spleen = AnatomyModel.TraceOrgans(AnatomicalRegion.Chest, new SimVec3(-0.10f, -0.15f, 0.06f), new SimVec3(-0.10f, -0.15f, -0.06f));
            var kidney = AnatomyModel.TraceOrgans(AnatomicalRegion.Pelvis, new SimVec3(0.078f, 0.085f, -0.12f), new SimVec3(0.078f, 0.085f, -0.02f));
            var thigh = AnatomyModel.TraceOrgans(AnatomicalRegion.Thigh, new SimVec3(0.08f, 0.05f, 0.06f), new SimVec3(-0.05f, 0.05f, -0.04f), sideIndex: 0);

            Assert((heart & AnatomicalOrgan.Heart) != 0, "Heart trace failed");
            Assert((liver & AnatomicalOrgan.Liver) != 0, "Liver trace failed");
            Assert((spleen & AnatomicalOrgan.Spleen) != 0, "Spleen trace failed");
            Assert((kidney & AnatomicalOrgan.Kidneys) != 0, "Kidney trace failed");
            Assert((thigh & AnatomicalOrgan.FemoralArtery) != 0 && (thigh & AnatomicalOrgan.FemurOrKnee) != 0, "Thigh femoral+femur trace failed");

            var mT = new AnatomyModel();
            var outTh = mT.ApplyOrganDamage(thigh, 2.0f);
            Assert(outTh.TriggerLimbBoneKink && outTh.ImmediateCollapse, "Femur+Femoral hit must collapse & trigger limb bone kink");
        }

        private static void TestBodyDeformationBoundedAndExitLarger()
        {
            var entry = DeformationModel.ComputeImpactDeformation(AnatomicalRegion.Chest, 3.5f, isExitWound: false, isBluntArmorDent: false, boneFractured: false);
            var exit = DeformationModel.ComputeImpactDeformation(AnatomicalRegion.Chest, 3.5f, isExitWound: true, isBluntArmorDent: false, boneFractured: false);
            var armor = DeformationModel.ComputeImpactDeformation(AnatomicalRegion.Chest, 3.5f, isExitWound: false, isBluntArmorDent: true, boneFractured: false);
            var limbBreak = DeformationModel.ComputeImpactDeformation(AnatomicalRegion.Thigh, 2.5f, isExitWound: false, isBluntArmorDent: false, boneFractured: true);

            Assert(exit.CraterRadiusMeters > entry.CraterRadiusMeters && exit.CraterDepthMeters > entry.CraterDepthMeters,
                "Exit wound crater must be larger & deeper than entry crater");
            Assert(armor.CraterDepthMeters > 0.006f && armor.CraterDepthMeters < exit.CraterDepthMeters, "Armor dent must be visible yet milder than exit cavity");
            Assert(limbBreak.ShouldKinkBone && limbBreak.KinkAngleDeg >= 10f, "Fractured limb must kink bone visibly");

            float centerDisp = DeformationModel.EvaluateRadialProfile(0f, in entry, 0.5f);
            float rimDisp = DeformationModel.EvaluateRadialProfile(entry.CraterRadiusMeters * 1.35f, in entry, 0.5f);
            float farDisp = DeformationModel.EvaluateRadialProfile(entry.CraterRadiusMeters * 2.5f, in entry, 0.5f);
            Assert(centerDisp > 0.01f && rimDisp < 0f && farDisp == 0f,
                $"Radial profile must depress center ({centerDisp:0.000}), bulge rim ({rimDisp:0.000}), and vanish far ({farDisp:0.000})");
        }

        private static void TestNewOrganWoundAnimationsAndVariants()
        {
            Assert(WoundAnimationModel.ClassifyFromOrgans(AnatomicalOrgan.ThoracicSpine, false) == WoundAnimKind.SpinalParalysis, "ThoracicSpine -> SpinalParalysis");
            Assert(WoundAnimationModel.ClassifyFromOrgans(AnatomicalOrgan.Eyes, false) == WoundAnimKind.EyesFaceBlind, "Eyes -> EyesFaceBlind");
            Assert(WoundAnimationModel.ClassifyFromOrgans(AnatomicalOrgan.Heart, false) == WoundAnimKind.HeartStaggerCollapse, "Heart -> HeartStaggerCollapse");
            Assert(WoundAnimationModel.ClassifyFromOrgans(AnatomicalOrgan.Kidneys, false) == WoundAnimKind.KidneyBackSpasm, "Kidneys -> KidneyBackSpasm");
            Assert(WoundAnimationModel.ClassifyFromOrgans(AnatomicalOrgan.PelvisBone, false) == WoundAnimKind.PelvisCollapse, "PelvisBone -> PelvisCollapse");

            var wa = new WoundAnimationModel();
            wa.Trigger(WoundAnimKind.SpinalParalysis, 1.8f, -1, variant: 2);
            var s = wa.Step(0.5f, 0.2f, 0.9f, 0.9f, false);
            Assert(s.Active && s.ParalyzedLegsSprawl && s.ForceProne && s.SpeedMultiplier == 0f && s.Variant == 2,
                "SpinalParalysis animation must force prone sprawl with variant preserved");
        }

        private static void TestGrenadeDisciplineBlocksMatchStartSpam()
        {
            // All soldiers get staggered initial holds >= 14s
            float holdMin = 999f, holdMax = 0f;
            for (int i = 0; i < 40; i++)
            {
                float h = GrenadeDisciplineModel.ComputeInitialHoldSeconds(100 + i * 7, (BotArchetype)(i % 10));
                if (h < holdMin) holdMin = h;
                if (h > holdMax) holdMax = h;
            }
            Assert(holdMin >= 14f && holdMax <= 38f && (holdMax - holdMin) >= 8f,
                $"Match-start grenade hold must be staggered 14..38s (got {holdMin:0.0}..{holdMax:0.0})");

            // At t=3s (match start!) -> MUST BLOCK!
            var early = GrenadeDisciplineModel.EvaluateThrow(new GrenadeThrowInput
            {
                MatchElapsedSec = 3.0f, SoldierInitialHoldSec = 20f, TimeSinceOwnThrowSec = 99f,
                TimeSinceTeamThrowSec = 99f, TimeSinceSectorThrowSec = 99f, TargetDist = 18f,
                EnemyCountAtTarget = 3, TargetInCoverOrBuilding = true, NearestFriendlyToTargetDist = 25f, NearestCivilianToTargetDist = 40f, Rng01 = 0.05f
            });
            Assert(!early.AllowThrow && early.Reason == "match_start_hold", $"Opening grenade must be blocked! ({early.Reason})");

            // After hold expires (t=28s) + clear of friendlies/civilians -> ALLOWED!
            var ok = GrenadeDisciplineModel.EvaluateThrow(new GrenadeThrowInput
            {
                MatchElapsedSec = 28.0f, SoldierInitialHoldSec = 20f, TimeSinceOwnThrowSec = 99f,
                TimeSinceTeamThrowSec = 12f, TimeSinceSectorThrowSec = 20f, TargetDist = 18f,
                EnemyCountAtTarget = 2, TargetInCoverOrBuilding = true, NearestFriendlyToTargetDist = 22f, NearestCivilianToTargetDist = 30f, Rng01 = 0.15f
            });
            Assert(ok.AllowThrow, $"Valid mid-match tactical grenade should be allowed ({ok.Reason})");

            // Second soldier on same team 2s later -> BLOCKED by team cooldown!
            var spam = GrenadeDisciplineModel.EvaluateThrow(new GrenadeThrowInput
            {
                MatchElapsedSec = 30.0f, SoldierInitialHoldSec = 20f, TimeSinceOwnThrowSec = 99f,
                TimeSinceTeamThrowSec = 2.0f, TimeSinceSectorThrowSec = 20f, TargetDist = 18f,
                EnemyCountAtTarget = 3, TargetInCoverOrBuilding = true, NearestFriendlyToTargetDist = 22f, NearestCivilianToTargetDist = 30f, Rng01 = 0.05f
            });
            Assert(!spam.AllowThrow && spam.Reason == "team_grenade_cooldown", "Team cooldown must stop simultaneous squad grenade volleys!");
        }

        private static void TestSurrenderRebalanceAndCommanderRally()
        {
            // Armed soldier with 1 buddy fighting nearby -> refuses passive surrender!
            var withBuddy = PrisonerModel.EvaluateSurrender(new SurrenderInput
            {
                Morale = 22f, Suppression = 0.65f, NearbyArmedAllies = 1, NearbyVisibleEnemies = 2,
                NearestEnemyDist = 11f, AimedAtByEnemy = true, MatchElapsedSec = 40f
            });
            Assert(!withBuddy.ShouldSurrender, "Armed soldier with a fighting buddy must NOT casually surrender!");

            // Opening 10s of battle -> armed soldier refuses passive surrender!
            var opening = PrisonerModel.EvaluateSurrender(new SurrenderInput
            {
                Morale = 12f, Suppression = 0.85f, NearbyArmedAllies = 0, NearbyVisibleEnemies = 3,
                NearestEnemyDist = 9f, AimedAtByEnemy = true, MatchElapsedSec = 10f
            });
            Assert(!opening.ShouldSurrender, "Armed soldier must NOT passively surrender in opening 18s!");

            // Commander Rally ("Не сдаваться!") blocks passive surrender!
            var rallied = PrisonerModel.EvaluateSurrender(new SurrenderInput
            {
                Morale = 14f, Suppression = 0.90f, NearbyArmedAllies = 0, NearbyVisibleEnemies = 3,
                NearestEnemyDist = 9f, AimedAtByEnemy = true, MatchElapsedSec = 45f, CommanderRallyActive = true
            });
            Assert(!rallied.ShouldSurrender, "Commander rally shout must steel resolve against surrender!");
        }

        private static void TestVoiceDirectorAntiSpamAndPhysiologyGate()
        {
            var vd = new VoiceDirectorModel();

            // 1. First commander shout succeeds; immediate duplicate 0.5s later is THROTTLED!
            var r1 = vd.TryRequest(new VoiceRequest
            {
                SpeakerId = 10, Category = VoiceCategory.CommanderNoSurrender, DistanceToListener = 15f,
                NowSec = 10.0f, VariantCount = 7, Seed = 101
            });
            var r2 = vd.TryRequest(new VoiceRequest
            {
                SpeakerId = 11, Category = VoiceCategory.CommanderNoSurrender, DistanceToListener = 14f,
                NowSec = 10.5f, VariantCount = 7, Seed = 102
            });
            Assert(r1.Approved && !r2.Approved, "Global category cooldown must prevent consecutive commander shout spam!");

            // 2. Non-repeating LRU check over 6 consecutive pain calls -> NEVER repeats same variant back-to-back!
            int prevVar = -1;
            for (int i = 0; i < 6; i++)
            {
                var p = vd.TryRequest(new VoiceRequest
                {
                    SpeakerId = 200 + i, Category = VoiceCategory.PainHit, DistanceToListener = 12f,
                    NowSec = 20f + i * 2.0f, VariantCount = 6, Seed = 500 + i
                });
                Assert(p.Approved, $"Pain call {i} should succeed after cooldown ({p.RejectReason})");
                Assert(p.VariantIndex != prevVar, $"VoiceDirector repeated exact same clip {p.VariantIndex} back-to-back!");
                prevVar = p.VariantIndex;
            }

            // 3. Throat-damaged soldier CANNOT shout tactical Russian orders, and distress cries transmute to ThroatChoke!
            var blockedSpeech = vd.TryRequest(new VoiceRequest
            {
                SpeakerId = 301, Category = VoiceCategory.CommanderNoSurrender, DistanceToListener = 8f,
                NowSec = 50f, ThroatDamaged = true, VariantCount = 8, Seed = 301
            });
            var transmutedDistress = vd.TryRequest(new VoiceRequest
            {
                SpeakerId = 302, Category = VoiceCategory.MedicHelpCall, DistanceToListener = 8f,
                NowSec = 51f, ThroatDamaged = true, VariantCount = 7, Seed = 302
            });
            Assert(!blockedSpeech.Approved && blockedSpeech.RejectReason == "throat_damaged_cannot_speak",
                "Throat-damaged soldier must NOT speak tactical orders!");
            Assert(transmutedDistress.Approved && transmutedDistress.EffectiveCategory == VoiceCategory.ThroatChoke,
                "Throat-damaged distress cry MUST transmute into ThroatChoke gurgle!");

            // 4. Dead or distant (>100m) rejected
            var deadReq = vd.TryRequest(new VoiceRequest { SpeakerId = 400, Category = VoiceCategory.PainHit, DistanceToListener = 5f, NowSec = 60f, IsDead = true, VariantCount = 6 });
            var farReq = vd.TryRequest(new VoiceRequest { SpeakerId = 401, Category = VoiceCategory.PainHit, DistanceToListener = 120f, NowSec = 60f, VariantCount = 6 });
            Assert(!deadReq.Approved && !farReq.Approved, "Dead & distant (>100m) speakers must be rejected");
        }

    }
}
