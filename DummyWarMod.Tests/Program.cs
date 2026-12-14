using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    /// <summary>
    /// Fast, zero-render, low-RAM (<30MB) deterministic test suite for DummyWarMod.Simulation.
    /// Tests Suppression, Morale, Medical/CASEVAC, Prisoners/Escort, Ballistics Penetration/Drag/Ricochet,
    /// Tactical Coordinator, SpatialGrid O(1) queries, PhysX/AI LOD budgets, and seeded multi-minute battles.
    /// </summary>
    internal static class Program
    {
        private static int passed;
        private static int failed;
        private static readonly List<string> failures = new List<string>();

        private static int Main(string[] args)
        {
            Stopwatch totalSw = Stopwatch.StartNew();
            Console.WriteLine("=================================================================");
            Console.WriteLine("  DummyWarMod Pure-Logic & Headless Simulation Test Suite");
            Console.WriteLine("=================================================================");

            Run("Suppression: near-miss builds fear & pins prone", TestSuppressionBuildupAndPinning);
            Run("Suppression: cover dampens suppression & speeds recovery", TestSuppressionCoverAndCommander);
            Run("Suppression: explosion causes immediate high suppression & flinch", TestSuppressionExplosion);
            Run("Morale: casualties + commander death break unit into panic", TestMoraleCascadeToPanic);
            Run("Morale: cover + commander + allies rally shaken squad", TestMoraleRally);
            Run("Morale: flanking + outnumbered drains morale faster", TestMoraleFlankedAndOutnumbered);
            Run("Medical: arterial bleed lethal without tourniquet/bandage", TestMedicalArterialBleedAndTourniquet);
            Run("Medical: leg fracture degrades mobility & triggers CASEVAC", TestMedicalLegFractureAndCasevac);
            Run("Medical: triage prioritizes arterial bleed over minor wound", TestMedicalTriagePriority);
            Run("Medical: medic treatment stabilizes & restores fluid", TestMedicalMedicStabilization);
            Run("Prisoner: healthy squad with allies refuses surrender", TestPrisonerRefusesWithAllies);
            Run("Prisoner: isolated demoralized or disarmed soldier surrenders", TestPrisonerSurrendersWhenBroken);
            Run("Prisoner: player direct surrender demand tips shaken enemy", TestPrisonerDirectDemand);
            Run("Prisoner: unguarded captive rejoins nearby armed friendlies", TestPrisonerEscapeAndCommands);
            Run("Ballistics: transonic drag & distance velocity/energy drop", TestBallisticsDistanceAndTransonicDrag);
            Run("Ballistics: rifle penetrates wood/drywall, stops at thick concrete/armor", TestBallisticsMaterialPenetration);
            Run("Ballistics: grazing hit on steel/concrete ricochets cleanly", TestBallisticsRicochet);
            Run("Ballistics: material classifier handles map prop names", TestBallisticsMaterialClassifier);
            Run("Tactics: squad role split assigns BaseOfFire + FlankL + FlankR + Assault + Medic", TestTacticsRoleAssignment);
            Run("Tactics: orthogonal flank waypoints diverge left & right", TestTacticsFlankWaypoints);
            Run("Tactics: cover selector prefers protected high-ground & avoids killzones", TestTacticsCoverAndKillzones);
            Run("Tactics: capture priority breaks deadlocks & targets interior slot", TestTacticsCapturePriorityAndInterior);
            Run("SpatialGrid: exact match vs brute force on 200 soldiers + O(1) speed", TestSpatialGridAccuracyAndSpeed);
            Run("Physics/AI LOD: scales budgets cleanly for 10v10, 50v50, 100v100", TestPhysicsAiLodScaling);
            Run("Corpse Fix: never freezes/disables colliders while upright or mid-fall", TestCorpseNeverFreezesUprightOrMidFall);
            Run("Bot Personality: archetypes & situational CQB/withdraw/push decisions", TestBotPersonalityAndSituationalDecisions);
            Run("POW Memory: witnessing POW death reduces surrender chance per personality (not 100% hard lock)", TestWitnessedPowExecutionRefusesSurrenderForever);
            Run("POW Mercy: sparing/releasing POW boosts enemy trust in surrender", TestEnemyMercyBoostsSurrenderTrust);
            Run("Neck Wound: throat hit triggers two-hand clutch, kneeling & systolic blood pulse", TestNeckWoundDetectionAndPulsingBleed);
            Run("Lethality: SVD 7.62x54R drops/kills armored torso in 1-2 hits (NEVER 4-5!)", TestSvdLethalityKillsInOneToTwoBodyHits);
            Run("Lethality: 5.45/5.56 vs 9mm armor plate durability & backface trauma", TestRifleVsPistolArmorPlateDurability);
            Run("Lethality: helmet deflects pistol/graze with concussion, rifle penetrates direct", TestHelmetDeflectionAndPenetration);
            Run("Personalities: 10 distinct soldier archetypes with unique courage/deception/empathy", TestTenDistinctBotPersonalities);
            Run("Anti-Open-Field Bandage: strictly forbids bandaging exposed under fire, allows in cover", TestOpenFieldBandagingBlockedUnderFire);
            Run("Hit Reactions: individual characters react differently (cover sprint, crawl, rage fire, panic)", TestIndividualHitReactionsDiverge);
            Run("Wound Animations: femoral leg artery forces two-hand thigh clutch + pulsing bleed", TestFemoralLegArteryWoundAnimation);
            Run("Wound Animations: gut, chest, arm, leg limp, helmet & blast concussion state machine", TestAllDetailedWoundAnimations);
            Run("Fake Surrender: Deceiver/Fanatic fakes surrender & ambushes when captor turns away", TestFakeSurrenderPlanningAndAmbush);
            Run("Fake Surrender Counterplay: [4] Disarm foils ambush & shooting ambusher is NOT POW crime", TestFullDisarmFoilsAmbushAndWarCrimeRule);
            Run("Civilians: Man/Woman/Child(0.68x)/Elderly profiles, speed & stamina differentiation", TestCivilianProfilesAndProportions);
            Run("Civilians AI: Parent protects Child, Child follows, BraveHelper helps Elderly, HandsUp", TestCivilianBehaviorsAndFamilyProtection);
            Run("Map Optimizer: culls distant smoke/city/birds/grass while preserving tactical smoke & borders", TestMapOptimizationClassifier);
            Run("Anatomy: Thoracic/Lumbar spinal cord hit paralyzes legs & drops IMMEDIATELY without instant death", TestAnatomySpinalCordParalyzesWithoutInstantDeath);
            Run("Anatomy: Cervical spine quadriplegia + Trachea/Carotid blocks clear speech into choking", TestAnatomyCervicalAndTracheaChoking);
            Run("Anatomy: 20 organs (Brain/Eyes/Jaw/Heart/Lungs/Liver/Spleen/Kidneys/Pelvis/Femoral/Bones)", TestAnatomyTwentyOrgansDistinctConsequences);
            Run("Body Deformation: bounded entry craters, larger exit blowouts, armor dents & bone kinks", TestBodyDeformationBoundedAndExitLarger);
            Run("Wound Animations: SpinalParalysis, EyesFaceBlind, HeartStagger, KidneySpasm & 3 variants", TestNewOrganWoundAnimationsAndVariants);
            Run("Grenade Discipline: blocks opening-second volleys, enforces team/sector cooldown & blast safety", TestGrenadeDisciplineBlocksMatchStartSpam);
            Run("Surrender Rebalance: blocks premature surrender with buddies / opening 18s / Commander Rally", TestSurrenderRebalanceAndCommanderRally);
            Run("Voice Director: anti-spam cooldowns, LRU non-repeating clips, throat speech gate & preemption", TestVoiceDirectorAntiSpamAndPhysiologyGate);
            Run("v2.4 Bone Fractures: knee/femur/arm/jaw/rib tracing, immediate knee collapse & permanent limp", TestBoneFracturesKneeFemurArmsJawRibs);
            Run("v2.4 Pose Arbiter: phased knee agony (scream->writhe->self-aid) & zero animation overlap", TestPoseArbiterPhasedBoneAgonyAndZeroOverlap);
            Run("v2.4 Defensive Hand-Shield: wounded cowering respects broken left/right/both arms strictly", TestInstinctiveDefensiveHandShieldingWithBrokenArms);
            Run("v2.4 Body Perforation: 3 rifle chest hits or 1 .50 BMG punches 3D see-through hole", TestThroughAndThroughBodyPerforationEscalation);
            Run("v2.4 Vocal & 3D Acoustics: mouth/lung debuffs + true 40m inverse-distance & wall occlusion", TestVocalPhysiologyMouthLungThroatAnd40m3dAcoustics);
            Run("v2.4 Squad Intel: vocal-gated fuzzy enemy callout, 7-13s decay & instant combat distraction", TestSquadTacticalIntelFuzzyShareDecayAndDistraction);
            Run("v2.4 Anti-Oscillation: obstacle-avoid deadband lock, target hysteresis & facing filter", TestPuppetAntiOscillationAvoidAndTargetHysteresis);
            Run("v2.5 Prisoner Liberation: captor neutralized, archetype timings & mercy-released non-betrayal", TestPrisonerLiberationArchetypesAndMercyRule);
            Run("v2.5 Ally Surrender Reaction: ShoutStop vs ExecuteDeserter & CommissarDeterrence block", TestAllySurrenderReactionAndCommissarDeterrence);
            Run("v2.5 Blast Dismemberment: region proximity hierarchy, wall LOS protection & point-blank head", TestBlastDismembermentProximityLosAndHeadPointBlank);
            Run("v2.5 Death Physics: CNS collapse vs fencing spasm vs thoracic crumple & hit impulse bounds", TestDeathPhysicsProfilesAndHitImpulseBounds);
            Run("v2.5 Recalibrated Deformation: tight <=1.6cm head crater, sharp profile & through-perforation", TestRecalibratedDeformationTightHeadAndSharpProfile);
            Run("Reg[REG-001]: mid-range 5.45/5.56 lethality thresholds (1.32 plate / 1.28 helmet & torso vs 9mm)", TestRegressionMidRangeRifleLethalityThresholds);
            Run("Reg[REG-001]: SpatialGrid AnyWithin<TState> exact match, negative coords, edge cases & Clear", TestRegressionSpatialGridAnyWithinStatefulAndClear);
            Run("Reg[REG-001]: CanSafelySelfBandage reacts to real openBleedingRate (no 0.25f hardcode)", TestRegressionOpenBleedingSelfBandageSensitivity);
            Run("Reg[REG-002]: Y-key surrender respects Archetype/Deterrence & blocks small-squad deadlock", TestRegressionYKeyTraitsAndSmallGroupSurrender);
            Run("Reg[REG-002]: Prisoner liberation unguarded >18m, all archetypes & ally reaction edge cases", TestRegressionPrisonerLiberationAndCommissarEdgeCases);
            Run("Reg[REG-002]: GrenadeDiscipline enforces all 7 cooldown, range, friendly & civilian safety gates", TestRegressionGrenadeDisciplineAllSafetyGates);
            Run("Reg[REG-003]: DismembermentModel all 7 limb regions, blastPower scaling & wall attenuation", TestRegressionDismembermentAllRegionsAndWallAttenuation);
            Run("Reg[REG-003]: DeformationModel head<=1.6cm, armor dent & distant cluster separation", TestRegressionDeformationHeadCapArmorAndClusterSplit);
            Run("Reg[REG-003]: WoundAnim ArmShoulder/ChestLung & PoseArbiter non-overlapping organ clutch", TestRegressionWoundAnimAndPoseArbiterSeparation);
            Run("Reg[REG-005]: MED-001 limb vs torso hemostasis, tourniquet reset, commutativity & NaN safety", TestRegressionMed001HemostasisAndSafety);
            Run("Reg[REG-006]: BAL-001..003 .338/.50 BMG AP, buckshot plate protection, SVD curve & NaN safety", TestRegressionBal001To003LethalityCurvesAndSafety);
            Run("Reg[REG-007]: MED-002..003 chest seal, tension pneumothorax, splint, analgesic, fluid & CASEVAC", TestRegressionMed002And003InterventionsAndCasevac);
            Run("IDEA-006B: WeaponReliabilityModel heat dispersion bloom, dirt fouling, rare jams & AI auto-clear", TestWeaponReliabilityHeatAndJamming);
            Run("Reg[REG-004]: Runtime invariants shield (spawn, canSee, HearShot, SelfAid, BreakBone, Y-key, stripped API)", TestRegressionRuntimeSourceInvariantsAndApiGuard);
            Run("Reg[REG-008]: English zero-conflict hotkeys (no vanilla/Cyrillic overlap) & slung-rifle recovery", TestRegressionHotkeysAndSlungRifleRecovery);
            Run("Reg[REG-009]: VoiceDirector physiology cutoff, channels/LRU, Ballistics tokens/normal, Grenade & MapOpt", TestRegressionAud002Wpn001002AndMapOptWords);
            Run("Reg[REG-010]: TAC-001..005 & IDEA-001A SquadIntel, Personality, Coordinator, Morale & Suppression", TestRegressionTac001To005AndPlayerSquadOrders);
            Run("Reg[REG-011]: CIV-001/005, AG-003..006 PoseArbiter/Dismember/Neck & WeaponReliability 0.90/22s", TestRegressionCiv001005Ag003006AndReliability);
            Run("Reg[REG-012]: IDEA-002C lighting profiles, WPN-007 IR PiP, REF-013 POW & TAC-006 autopilot", TestRegressionLightingPowConvoyAutopilotAndIrLaser);
            Run("Missions: 10 tactical missions catalog across 6 maps & all 7 objective state machines", TestMissionCatalogAndAllTenMissions);
            Run("IDEA-008: AmmoScavengeModel caliber groups, belt separation, 8-mag cap & donor drain", TestAmmoScavengeModelIdea008);
            Run("IDEA-011: FlashbangImpact LOS wall occlusion, facing scaling, falloff & NaN safety", TestFlashbangModelIdea011);
            Run("AnatomyBallistics: tissue specs, bone deflection & multi-target collateral penetration", TestAnatomyTissueAndPenetrationCollateral);
            Run("AnatomyBallistics: backface-free exit point & 1.5-3m angle/vessel wall blood splatter", TestBackfaceFreeExitAndWallSplatter);
            Run("AnatomyBallistics: energy-lost proportional impulse (stopped vs exit) & bounded live flinch", TestBallisticImpulseAndLocalFlinch);
            Run("DeepAnatomy: expanded major vessels (Subclavian/Iliac/Popliteal/Radial/VenaCava) & joints (Elbow/Ankle/Scapula)", TestExpandedAnatomyVesselsAndJoints);
            Run("Dismemberment: ballistic heavy-caliber/multi-hit half-limb sever & systolic arterial stump pulse (tourniquet cutoff)", TestBallisticDismembermentAndStumpPulse);
            Run("AshfrontJuice: weighted knee-buckle crumple kinematics, expanding death pools & fading bloody footprints", TestAshfrontKneeBucklePoolsAndFootprints);
            Run("SurrenderOverhaul: hesitation standoff, flashbang/domino collapse, crossfire ducking & prone perfidy block", TestSurrenderOverhaulHesitationDominoAndCrossfire);
            Run("RagdollPhysics: balanced mass/CoM ratio, compliant limits, anti-sway hit yield & progressive corpse settling", TestRagdollPhysicsOverhaul);
            Run("RadialInteraction: context sectors (6 kinds), clockwise deadzone selection, quick-tap & safe slow-mo", TestContextualRadialInteraction);
            Run("DynamicBloodDamage: wound depth tiers, systolic bleed decay, clothing soak, non-scripted torque & deterioration", TestDynamicBloodAndDamageOverhaul);
            Run("StructuralAnatomy: bone vs soft-tissue integrity, flail joint release & impact-dependent dismemberment", TestStructuralAnatomyAndDismemberment);
            Run("WeaponBallistics: centralized caliber DB, kinetic energy, mechanism recoil & FMJ/AP/HP/Subsonic/Tracer", TestWeaponBallisticsDatabaseAndAmmoVariants);
            Run("NativeRustBridge: SIMD mesh deformation, transonic ballistic step & multi-threaded 64-soldier threat batch", TestNativeRustBridgePerformanceAndAccuracy);
            Run("DragCrawl & WeaponFeel: body drag spring, wounded crawl smear, bipod/ledge mount, mag check & door breach", TestDragCrawlAndWeaponFeelModels);
            Run("SupportWeatherCampaign: radio salvo/flares, indoor acoustics, rain wash & persistent squad roster", TestTacticalSupportWeatherAndSquadCampaign);
            Run("DeepPhysiology: ATLS 4-stage shock, pneumothorax/ChestSeal, spinal tiers, field meds & Rust batch", TestDeepPhysiologyClinicalAndRustBatch);
            Run("Vehicles: 5 military vehicles, directional armor, engine fire, ammo cook-off & ram power", TestMilitaryVehicleModel);
            Run("VehicleAI: target lead, turret slew, frontal angling, wounded reverse & friendly-fire safety", TestVehicleAiCrewTactics);
            Run("BulletAcoustics: supersonic N-wave crack vs subsonic whiz, stereo pan, flinch & ricochet", TestBulletAcousticsSupersonicAndRicochet);
            Run("Minefield: PMN-2, MON-50 directional cone & TM-62M anti-tank (ignores infantry)", TestMinefieldTriggerAndAntiTankRules);
            Run("SmokeConcealment: 3D optical chord occlusion, lifecycle density, point-blank & thermal", TestSmokeOpticalConcealmentModel);
            Run("Pillar A (1-10): Binocs/Rangefinder, JTAC, Sandbag, Wire, EW Jammer, Radar & Sentry", TestTacticalEquipmentAndEwSystems);
            Run("Pillar B (11-20): Wind Drift, Zeroing 100-400m, Mirage, Suppressor, Ammo & TapRackBang", TestAdvancedBallisticsWindZeroingAndAmmo);
            Run("Pillar C (21-30): Compass, Formations, Veterancy, Mine-Spot, Doctrine & Counter-Battery", TestSquadTacticsFormationsVeterancyAndDoctrine);
            Run("Pillar D (31-40): Tinnitus, ATLS Vignette, Threat Angle, Tucha Smoke, Repair & Recoil", TestCombatImmersionTinnitusVignetteAndVehicles);
            Run("Pillar E (41-50): Adaptive FPS Governor, 8GB RAM Guard & Corpse Sleep Thresholds", TestPerformanceGovernorAndRamGuard);
            Run("Rust v270 Kernels: SIMD Wind Ballistics, Batch 3D Smoke Occlusion & Batch Mine Triggers", TestRustV270BatchWindSmokeAndMineKernels);
            Run("AirSupport & MANPADS: Mi-24P orbit, Igla-S 2s IR lock-on & flare decoy probability", TestAirSupportGunshipAndManpadsModel);
            Run("Fragmentation & Rust v280: cover shrapnel shield, indoor barotrauma & pneumothorax", TestFragmentationAndRustV280Kernel);
            Run("FpvDrone: 4S LiPo drain, RSSI range static, EW jamming & contact shaped-charge fuse", TestFpvKamikazeDroneModel);
            Run("FireSpread: Molotov/Thermite bloom/fade, distance burn DPS & 2.8x rain extinguishing", TestFireSpreadAndRainExtinguishModel);
            Run("ATGM Cornet-M/Javelin: 1.6s lock-on, Top-Attack loft/dive, 1.85x roof damage & backblast", TestAtgmTopAttackLockAndBackblastModel);
            Run("CombatStamina: weapon weight drain, Hold Breath -78% sway, exhaustion & adrenaline recovery", TestCombatStaminaHoldBreathAndEncumbranceModel);
            Run("TacticalMinimap ATAK: heading-up projection, rim clamp & fog-of-war enemy detection", TestTacticalMinimapProjectionAndFogOfWarModel);
            Run("AirdropSupply: parachute wind drift, canopy sway, touchdown & full ammo/ATGM/med resupply", TestAirdropParachuteDescentAndResupplyModel);
            Run("TacticalPing 3D: context priority (Armor>Enemy>Medic>Move), fade alpha & expiration", TestTacticalPingContextAndFadeModel);
            Run("HelmetNVG Gen-3: P43/WP45 mode cycle, battery drain, auto-gate flash bloom & recovery", TestNightVisionBatteryAndAutoGateModel);
            Run("Underbarrel GP-25: 40mm parabolic arc, 12m safety arming fuse & VOG/Smoke/Incendiary cycle", TestUnderbarrelLauncherArcAndArmingModel);
            Run("BallisticShield Vant-VM: BR-5 kinetic durability, viewport crack tiers & 14Hz strobe pulse", TestBallisticShieldDurabilityAndStrobeModel);
            Run("QA Wave 1 Hardening: zero empty catches, Escape consumption, sceneLoaded cleanup & cross-hooks", TestQaWave1HardeningInvariants);
            Run("QA Wave 2 Hardening: Alt+G/Alt+B collision fix, GameMenu guards, HUD non-overlap & NaN safety", TestQaWave2HardeningInvariants);
            Run("QA Wave 3 Mega-Hardening (217 fixes): ModCameraUtil, SafeLookRotation, Awake guards & SimMath NaN/Inf", TestQaWave3MegaHardening200Plus);
            Run("QA Wave 4 Gameplay & Perf Hardening (163 fixes): AntiStuck, Nav hysteresis, HUD Repaint/GC, FFI & SimVec3", TestQaWave4GameplayAndPerfHardening);
            Run("Headless 5-min Sim (10v10 / 50v50 / 100v100): deterministic fixed seed & <1s runtime", TestDeterministicHeadlessBattles);
            Run("Sim Symmetry: multi-seed 100v100 has zero turn-order skew (both Alpha & Bravo win fairly)", TestSymmetricBattleBalanceNo75v0Skew);
            Run("Endurance 30-min Sim (1800s): continuous wave combat, medics, morale & zero drift", Test30MinuteEnduranceSimulation);
            Run("v2.5.1 Overhaul: Operator Editor persistence/stats, 180s corpse tangibility, realistic dismemberment & 3D .dwmesh packs", TestUserRequestedOverhaul);

            totalSw.Stop();
            long ramMb = Process.GetCurrentProcess().WorkingSet64 / (1024 * 1024);
            Console.WriteLine("-----------------------------------------------------------------");
            Console.WriteLine($"Result: {passed} PASSED, {failed} FAILED | Time: {totalSw.ElapsedMilliseconds} ms | RAM: {ramMb} MB");
            if (failed > 0)
            {
                Console.WriteLine("FAILURES:");
                foreach (string f in failures) Console.WriteLine("  - " + f);
                return 1;
            }
            Console.WriteLine("STATUS: OK");
            return 0;
        }

        private static void Run(string name, Action test)
        {
            try
            {
                test();
                passed++;
                Console.WriteLine($"  [PASS] {name}");
            }
            catch (Exception ex)
            {
                failed++;
                string msg = $"{name}: {ex.Message}";
                failures.Add(msg);
                Console.WriteLine($"  [FAIL] {msg}");
            }
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        // ---------------- SUPPRESSION ----------------

        private static void TestSuppressionBuildupAndPinning()
        {
            var sup = new SuppressionModel();
            for (int i = 0; i < 4; i++)
                sup.AddNearMiss(0.8f, 0.004f, 880f, inCover: false, morale01: 0.7f);

            var snap = sup.Step(0.1f, inCover: false, commanderNearby: false, morale01: 0.7f);
            Assert(snap.Level >= 0.72f, $"Expected heavy suppression >=0.72, got {snap.Level:0.00}");
            Assert(snap.Posture == SuppressionPosture.PinnedProne, $"Expected PinnedProne, got {snap.Posture}");
            Assert(snap.AccuracyPenaltyDeg > 2.5f, $"Expected high aim penalty, got {snap.AccuracyPenaltyDeg:0.00}");
            Assert(snap.WantsImmediateCover, "Exposed pinned soldier must want cover");
        }

        private static void TestSuppressionCoverAndCommander()
        {
            var open = new SuppressionModel();
            var covered = new SuppressionModel();
            float gOpen = open.AddNearMiss(1.5f, 0.004f, 880f, inCover: false, morale01: 0.8f);
            float gCov = covered.AddNearMiss(1.5f, 0.004f, 880f, inCover: true, morale01: 0.8f);
            Assert(gCov < gOpen * 0.75f, $"Cover should reduce suppression gain ({gCov:0.00} vs {gOpen:0.00})");

            // Now bring both to high suppression and verify faster decay in cover + near commander
            open.AddCombatShock(0.95f);
            covered.AddCombatShock(0.95f);
            for (int i = 0; i < 25; i++) // 2.5s
            {
                open.Step(0.1f, inCover: false, commanderNearby: false, morale01: 0.8f);
                covered.Step(0.1f, inCover: true, commanderNearby: true, morale01: 0.8f);
            }
            Assert(covered.Level < open.Level - 0.12f, $"Covered soldier with commander should recover faster ({covered.Level:0.00} vs {open.Level:0.00})");
            for (int i = 0; i < 40; i++)
                covered.Step(0.1f, inCover: true, commanderNearby: true, morale01: 0.8f);
            Assert(covered.Level < 0.05f, $"Expected near-zero suppression after safe cover recovery, got {covered.Level:0.00}");
        }

        private static void TestSuppressionExplosion()
        {
            var sup = new SuppressionModel();
            float gain = sup.AddExplosion(6f, 1.0f, inCover: false);
            var snap = sup.Step(0.05f, inCover: false, commanderNearby: false, morale01: 0.8f);
            Assert(gain > 0.65f && snap.Posture == SuppressionPosture.PinnedProne,
                $"Nearby blast should pin soldier (gain={gain:0.00}, posture={snap.Posture})");
        }

        // ---------------- MORALE ----------------

        private static void TestMoraleCascadeToPanic()
        {
            var m = new MoraleModel(80f, bravery: 0.55f);
            m.OnAllyKilledNearby(5f, wasCommander: true);
            m.OnAllyKilledNearby(8f, wasCommander: false);
            m.OnWounded(0.6f);
            m.OnExplosionShock(0.8f);
            var ctx = new MoraleContext
            {
                Suppression = 0.85f,
                InjurySeverity = 0.5f,
                NearbyAliveAllies = 0,
                NearbyVisibleEnemies = 4,
                InCover = false,
                CommanderAliveNearby = false,
                IsFlanked = true,
                SquadAverageMorale = 25f
            };
            MoraleSnapshot snap = default;
            for (int i = 0; i < 30; i++) snap = m.Step(0.1f, in ctx);

            Assert(snap.State == MoraleState.Panicked, $"Expected Panicked, got {snap.State} ({snap.Morale:0.0})");
            Assert(snap.ShouldRetreat && snap.CombatIneffective, "Panicked unit must retreat & lose combat effectiveness");
        }

        private static void TestMoraleRally()
        {
            var m = new MoraleModel(38f, bravery: 0.7f);
            var ctx = new MoraleContext
            {
                Suppression = 0.05f,
                InjurySeverity = 0f,
                NearbyAliveAllies = 4,
                NearbyVisibleEnemies = 1,
                InCover = true,
                CommanderAliveNearby = true,
                SquadAverageMorale = 80f
            };
            MoraleSnapshot snap = default;
            for (int i = 0; i < 80; i++) snap = m.Step(0.1f, in ctx);
            Assert(snap.State == MoraleState.Steady, $"Expected rally to Steady, got {snap.State} ({snap.Morale:0.0})");
        }

        private static void TestMoraleFlankedAndOutnumbered()
        {
            var mFront = new MoraleModel(75f, 0.6f);
            var mFlank = new MoraleModel(75f, 0.6f);
            var c1 = new MoraleContext { Suppression = 0.4f, NearbyAliveAllies = 2, NearbyVisibleEnemies = 2, InCover = true, SquadAverageMorale = 70f };
            var c2 = new MoraleContext { Suppression = 0.4f, NearbyAliveAllies = 0, NearbyVisibleEnemies = 4, InCover = false, IsFlanked = true, SquadAverageMorale = 70f };
            for (int i = 0; i < 30; i++) { mFront.Step(0.1f, in c1); mFlank.Step(0.1f, in c2); }
            Assert(mFlank.Morale < mFront.Morale - 25f, $"Flanked/outnumbered morale ({mFlank.Morale:0.0}) must drop far below front ({mFront.Morale:0.0})");
        }

        // ---------------- MEDICAL ----------------

        private static void TestMedicalArterialBleedAndTourniquet()
        {
            var untreated = new MedicalModel();
            var treated = new MedicalModel();
            untreated.InflictWound(WoundZoneKind.Leg, 1.2f, arterial: true, venous: false);
            treated.InflictWound(WoundZoneKind.Leg, 1.2f, arterial: true, venous: false);

            treated.ApplyTourniquet();
            treated.ApplyBandage();

            MedicalSnapshot sUnt = default, sTr = default;
            for (int i = 0; i < 1200; i++) // 120s
            {
                sUnt = untreated.Step(0.1f, exposedToEnemy: false, inCover: true);
                sTr = treated.Step(0.1f, exposedToEnemy: false, inCover: true);
            }
            Assert(sUnt.Status == EvacStatus.Deceased, $"Untreated arterial bleed should be fatal, bloodLost={sUnt.BloodLostMl:0}");
            Assert(sTr.Status != EvacStatus.Deceased && sTr.BloodLostMl < 500f, $"Tourniquet+bandage must save soldier, bloodLost={sTr.BloodLostMl:0}");
        }

        private static void TestMedicalLegFractureAndCasevac()
        {
            var med = new MedicalModel();
            WoundType wt = med.InflictWound(WoundZoneKind.Leg, 1.4f, arterial: false, venous: true);
            var snap = med.Step(0.5f, exposedToEnemy: true, inCover: false);
            Assert(snap.HasLegFracture, $"Heavy leg shot should fracture leg (type={wt}, legDmg={snap.LegDamage:0.00})");
            Assert(snap.MobilityMultiplier < 0.65f, $"Leg fracture must impair mobility ({snap.MobilityMultiplier:0.00})");
            Assert(snap.Status == EvacStatus.NeedsCasevacDrag, $"Exposed leg-fractured soldier needs CASEVAC drag, got {snap.Status}");
        }

        private static void TestMedicalTriagePriority()
        {
            var minor = new MedicalModel();
            minor.InflictWound(WoundZoneKind.Arm, 0.4f, false, false);
            var severe = new MedicalModel();
            severe.InflictWound(WoundZoneKind.Chest, 1.1f, arterial: true, venous: false);

            var sMin = minor.Step(1f, false, true);
            var sSev = severe.Step(1f, true, false);
            Assert(sSev.TriagePriority > sMin.TriagePriority + 50f,
                $"Arterial+chest triage ({sSev.TriagePriority:0}) must beat minor wound ({sMin.TriagePriority:0})");
        }

        private static void TestMedicalMedicStabilization()
        {
            var med = new MedicalModel();
            med.InflictWound(WoundZoneKind.Chest, 1.0f, true, false);
            for (int i = 0; i < 200; i++) med.Step(0.1f, false, true);
            float beforeLoss = med.BloodLostMl;
            med.ApplyMedicTreatment(800f);
            var snap = med.Step(0.1f, false, true);
            Assert(snap.Stabilized && snap.BleedRateMlPerSec < 0.01f && snap.BloodLostMl < beforeLoss,
                "Medic treatment must stop bleeding and restore fluids");
        }

        // ---------------- PRISONERS ----------------

        private static void TestPrisonerRefusesWithAllies()
        {
            var res = PrisonerModel.EvaluateSurrender(new SurrenderInput
            {
                Morale = 75f, Suppression = 0.2f, NearbyArmedAllies = 3,
                NearbyVisibleEnemies = 2, NearestEnemyDist = 14f
            });
            Assert(!res.ShouldSurrender, "Healthy soldier with 3 armed allies must not surrender");
        }

        private static void TestPrisonerSurrendersWhenBroken()
        {
            var res = PrisonerModel.EvaluateSurrender(new SurrenderInput
            {
                Morale = 10f, Suppression = 0.8f, OutOfAmmo = true,
                NearbyArmedAllies = 0, NearbyVisibleEnemies = 2, NearestEnemyDist = 9f, AimedAtByEnemy = true
            });
            Assert(res.ShouldSurrender && res.SurrenderScore >= 1f, $"Broken isolated soldier should surrender (score={res.SurrenderScore:0.00})");
        }

        private static void TestPrisonerDirectDemand()
        {
            var withoutDemand = PrisonerModel.EvaluateSurrender(new SurrenderInput
            {
                Morale = 28f, Suppression = 0.45f, NearbyArmedAllies = 0,
                NearbyVisibleEnemies = 1, NearestEnemyDist = 8f, AimedAtByEnemy = true, DirectDemandShouted = false
            });
            var withDemand = PrisonerModel.EvaluateSurrender(new SurrenderInput
            {
                Morale = 28f, Suppression = 0.45f, NearbyArmedAllies = 0,
                NearbyVisibleEnemies = 1, NearestEnemyDist = 8f, AimedAtByEnemy = true, DirectDemandShouted = true
            });
            Assert(withDemand.SurrenderScore > withoutDemand.SurrenderScore + 0.4f && withDemand.ShouldSurrender,
                "Player surrender shout must push shaken isolated enemy to surrender");
        }

        private static void TestPrisonerEscapeAndCommands()
        {
            Assert(!PrisonerModel.ShouldRejoinFriendlies(captorAlive: true, captorDist: 4f, nearbyEnemiesWithin30m: 1, nearbyArmedAlliesWithin15m: 2, unguardedSeconds: 20f),
                "Escorted prisoner must stay compliant while guard is right there");
            Assert(PrisonerModel.ShouldRejoinFriendlies(captorAlive: false, captorDist: 99f, nearbyEnemiesWithin30m: 0, nearbyArmedAlliesWithin15m: 2, unguardedSeconds: 10f),
                "Abandoned prisoner with rescued allies nearby should rejoin");
            Assert(PrisonerModel.NextPlayerCommand(PrisonerCommand.None) == PrisonerCommand.FollowEscort, "First POW cmd should be FollowEscort");
            Assert(PrisonerModel.NextPlayerCommand(PrisonerCommand.FollowEscort) == PrisonerCommand.KneelDown, "Second POW cmd should be KneelDown");
            Assert(PrisonerModel.NextPlayerCommand(PrisonerCommand.KneelDown) == PrisonerCommand.LieProne, "Third POW cmd should be LieProne");
            Assert(PrisonerModel.NextPlayerCommand(PrisonerCommand.LieProne) == PrisonerCommand.HoldHere, "Fourth POW cmd should be HoldHere");
            Assert(PrisonerModel.NextPlayerCommand(PrisonerCommand.HoldHere) == PrisonerCommand.MarchToRearPowPoint, "Fifth POW cmd should be MarchToRearPowPoint");
            Assert(!string.IsNullOrEmpty(PrisonerModel.CommandLabelRu(PrisonerCommand.KneelDown))
                && !string.IsNullOrEmpty(PrisonerModel.CommandLabelRu(PrisonerCommand.LieProne))
                && !string.IsNullOrEmpty(PrisonerModel.CommandLabelRu(PrisonerCommand.Released)), "All POW command labels must be localized");
        }

        // ---------------- BALLISTICS ----------------

        private static void TestBallisticsDistanceAndTransonicDrag()
        {
            // Compare 5.45mm at 0m, 200m, 500m
            SimVec3 pos = SimVec3.Zero;
            SimVec3 vel = new SimVec3(0f, 0f, 890f);
            float e0 = BallisticsModel.EnergyOf(0.0034f, vel.Magnitude);
            float e200 = 0f, e500 = 0f;
            float drop500 = 0f;

            for (int step = 0; step < 3000; step++)
            {
                BallisticsModel.StepFlight(ref pos, ref vel, new SimVec3(3f, 0f, 0f), 0.0014f, -9.81f, 1f / 240f);
                if (e200 == 0f && pos.Z >= 200f) e200 = BallisticsModel.EnergyOf(0.0034f, vel.Magnitude);
                if (e500 == 0f && pos.Z >= 500f) { e500 = BallisticsModel.EnergyOf(0.0034f, vel.Magnitude); drop500 = -pos.Y; break; }
            }
            Assert(e200 > 0f && e500 > 0f && e0 > e200 && e200 > e500,
                $"Energy must strictly decay with distance (e0={e0:0.00}, e200={e200:0.00}, e500={e500:0.00})");
            Assert(drop500 > 0.8f && drop500 < 5.5f, $"Realistic 500m bullet drop expected, got {drop500:0.00}m");
            Assert(pos.X > 0.1f, $"Crosswind must deflect bullet laterally (x={pos.X:0.00}m)");
            // Transonic wave-drag boost check
            Assert(BallisticsModel.EffectiveDrag(0.0014f, 360f) > BallisticsModel.EffectiveDrag(0.0014f, 200f),
                "Transonic drag near Mach 1 must exceed subsonic drag");
        }

        private static void TestBallisticsMaterialPenetration()
        {
            SimVec3 dir = new SimVec3(0f, 0f, 1f);
            SimVec3 norm = new SimVec3(0f, 0f, -1f);
            SimVec3 zeroScatter = SimVec3.Zero;

            // 5.45mm rifle hits 12cm wood door -> MUST penetrate
            var wood = BallisticsModel.EvaluateObstacleImpact(dir, norm, 860f, 0.0034f, 0.12f, ObstacleMaterial.Wood, false, 0.99f, zeroScatter);
            Assert(wood.Penetrated && wood.ExitSpeed > 300f && wood.ExitSpeed < 860f,
                $"Rifle must penetrate 12cm wood (pen={wood.Penetrated}, exit={wood.ExitSpeed:0})");

            // 5.45mm rifle hits 40cm concrete bunker -> MUST stop
            var bunker = BallisticsModel.EvaluateObstacleImpact(dir, norm, 860f, 0.0034f, 0.40f, ObstacleMaterial.Concrete, false, 0.99f, zeroScatter);
            Assert(!bunker.Penetrated, "5.45mm must NOT penetrate 40cm concrete");

            // 7.62x54R heavy round penetrates 15cm brick, whereas 9mm pistol stops!
            var heavyBrick = BallisticsModel.EvaluateObstacleImpact(dir, norm, 830f, 0.0096f, 0.15f, ObstacleMaterial.Brick, false, 0.99f, zeroScatter);
            var pistolBrick = BallisticsModel.EvaluateObstacleImpact(dir, norm, 360f, 0.0075f, 0.15f, ObstacleMaterial.Brick, false, 0.99f, zeroScatter);
            Assert(heavyBrick.Penetrated && !pistolBrick.Penetrated,
                $"7.62x54R should pierce 15cm brick ({heavyBrick.Penetrated}) while 9mm stops ({pistolBrick.Penetrated})");

            // Steel armor stops rifle
            var armor = BallisticsModel.EvaluateObstacleImpact(dir, norm, 880f, 0.004f, 0.05f, ObstacleMaterial.SteelArmor, false, 0.99f, zeroScatter);
            Assert(!armor.Penetrated, "5cm steel armor must stop rifle round");
        }

        private static void TestBallisticsRicochet()
        {
            // 6-degree grazing shot on concrete
            SimVec3 dir = new SimVec3(0.9945f, -0.1045f, 0f).Normalized();
            SimVec3 norm = SimVec3.Up;
            var res = BallisticsModel.EvaluateObstacleImpact(dir, norm, 820f, 0.004f, 0.5f, ObstacleMaterial.Concrete, false, 0.05f, SimVec3.Zero);
            Assert(res.Ricocheted && res.ExitDirection.Y > 0f && res.ExitSpeed < 820f,
                $"Grazing concrete hit should ricochet upward (rico={res.Ricocheted}, y={res.ExitDirection.Y:0.00})");
        }

        private static void TestBallisticsMaterialClassifier()
        {
            Assert(BallisticsModel.ClassifyMaterial("Wood_Crate_01", "Box") == ObstacleMaterial.Wood, "Wood classify");
            Assert(BallisticsModel.ClassifyMaterial("Sandbag_Mat", "Cover") == ObstacleMaterial.EarthSandbag, "Sandbag classify");
            Assert(BallisticsModel.ClassifyMaterial("BTR_Steel", "Hull") == ObstacleMaterial.SteelArmor, "Armor classify");
            Assert(BallisticsModel.ClassifyMaterial("BrickWall", "Wall") == ObstacleMaterial.Brick, "Brick classify");
            Assert(BallisticsModel.ClassifyMaterial("Drywall_Int", "Partition") == ObstacleMaterial.PlasterDrywall, "Drywall classify");
        }

        // ---------------- TACTICAL COORDINATOR ----------------

        private static void TestTacticsRoleAssignment()
        {
            Assert(TacticalCoordinatorModel.AssignRole(0, 6, true, false) == FireteamRole.SupportMedic, "Medic role");
            Assert(TacticalCoordinatorModel.AssignRole(1, 6, false, true) == FireteamRole.BaseOfFire, "Gunner/Sniper BaseOfFire");
            var roles = new HashSet<FireteamRole>();
            for (int i = 0; i < 5; i++) roles.Add(TacticalCoordinatorModel.AssignRole(i, 5, false, false));
            Assert(roles.Contains(FireteamRole.BaseOfFire) && roles.Contains(FireteamRole.FlankLeft)
                && roles.Contains(FireteamRole.FlankRight) && roles.Contains(FireteamRole.AssaultCap),
                "5-man squad must include BaseOfFire, FlankLeft, FlankRight, AssaultCap");
        }

        private static void TestTacticsFlankWaypoints()
        {
            SimVec3 unit = new SimVec3(0f, 0f, 0f);
            SimVec3 enemy = new SimVec3(0f, 0f, 80f);
            SimVec3 left = TacticalCoordinatorModel.ComputeFlankWaypoint(unit, enemy, FireteamRole.FlankLeft, 24f);
            SimVec3 right = TacticalCoordinatorModel.ComputeFlankWaypoint(unit, enemy, FireteamRole.FlankRight, 24f);
            Assert(left.X < -15f && right.X > 15f, $"Flanks should diverge laterally (L.X={left.X:0.0}, R.X={right.X:0.0})");
            Assert(left.Z > 35f && right.Z > 35f, "Flanks should advance forward toward objective");
        }

        private static void TestTacticsCoverAndKillzones()
        {
            var covers = new List<CoverCandidate>
            {
                // Index 0: close, low, inside a recent killzone
                new CoverCandidate { Index = 0, Position = new SimVec3(0f, 0f, 8f), Facing = SimVec3.Forward, ArcDeg = 65f, Low = true },
                // Index 1: slightly farther, high ground (+3m), safe
                new CoverCandidate { Index = 1, Position = new SimVec3(6f, 3f, 10f), Facing = SimVec3.Forward, ArcDeg = 65f, Low = true },
                // Index 2: facing wrong way (back to threat)
                new CoverCandidate { Index = 2, Position = new SimVec3(1f, 0f, 3f), Facing = -SimVec3.Forward, ArcDeg = 65f, Low = true }
            };
            var killzones = new List<KillzoneEntry>
            {
                new KillzoneEntry { Position = new SimVec3(0f, 0f, 8f), Timestamp = 95f, DangerWeight = 2f }
            };
            int picked = TacticalCoordinatorModel.ChooseBestCover(
                SimVec3.Zero, new SimVec3(0f, 0f, 60f), new SimVec3(0f, 0f, 60f),
                FireteamRole.AssaultCap, 25f, covers, killzones, now: 100f);
            Assert(picked == 1, $"Expected high-ground non-killzone cover #1, got #{picked}");
        }

        private static void TestTacticsCapturePriorityAndInterior()
        {
            var points = new List<CapturePointState>
            {
                new CapturePointState { Index = 0, Position = new SimVec3(0f, 0f, 40f), Radius = 8f, Owner = 1, NearbyEnemies = 5, StuckSeconds = 60f },
                new CapturePointState { Index = 1, Position = new SimVec3(30f, 0f, 55f), Radius = 8f, Owner = -1, NearbyEnemies = 0, StuckSeconds = 0f }
            };
            int best = TacticalCoordinatorModel.ChooseCapturePriority(0, SimVec3.Zero, points);
            Assert(best == 1, $"Should pivot from stalled heavily-defended point 0 to open neutral point 1 (got {best})");

            SimVec3 slot = TacticalCoordinatorModel.ComputeCaptureInteriorSlot(points[1].Position, points[1].Radius, 4);
            float d = SimVec3.FlatDistance(slot, points[1].Position);
            Assert(d < points[1].Radius * 0.75f, $"Capture interior slot must be well inside radius ({d:0.0}m / {points[1].Radius}m)");
        }

        // ---------------- SPATIAL GRID ----------------

        private static void TestSpatialGridAccuracyAndSpeed()
        {
            var rng = new SimRng(42);
            var grid = new SpatialGrid<int>(12f);
            var pts = new (float x, float z)[200];
            for (int i = 0; i < 200; i++)
            {
                pts[i] = (rng.Range(-120f, 120f), rng.Range(-120f, 120f));
                grid.Insert(i, pts[i].x, pts[i].z);
            }

            var found = new List<int>(32);
            Stopwatch sw = Stopwatch.StartNew();
            for (int q = 0; q < 200; q++)
            {
                grid.QueryRadius(pts[q].x, pts[q].z, 18f, found);
                // Verify exact match against brute-force on first 25 queries
                if (q < 25)
                {
                    int brute = 0;
                    for (int j = 0; j < 200; j++)
                    {
                        float dx = pts[j].x - pts[q].x;
                        float dz = pts[j].z - pts[q].z;
                        if (dx * dx + dz * dz <= 18f * 18f) brute++;
                    }
                    Assert(found.Count == brute, $"SpatialGrid mismatch at q={q}: grid={found.Count}, brute={brute}");
                }
            }
            sw.Stop();
            Assert(sw.ElapsedMilliseconds < 25, $"200 SpatialGrid queries took too long: {sw.ElapsedMilliseconds}ms");
        }

        // ---------------- PHYSICS / AI LOD ----------------

        private static void TestPhysicsAiLodScaling()
        {
            var b10 = PhysicsAiLodModel.ComputeBudget(20, 1, 0.2f);
            var b100 = PhysicsAiLodModel.ComputeBudget(200, 2, 0.7f);
            Assert(b100.MaxActiveRagdolls < b10.MaxActiveRagdolls, "100v100 must tighten active ragdoll cap");
            Assert(b100.MaxPathsPerFrame > b10.MaxPathsPerFrame, "100v100 must increase pathfinding budget above vanilla 2/frame");
            Assert(b100.DisableWoundDecals, "100v100 must disable wound decals to save RAM/draw calls");

            var near = PhysicsAiLodModel.EvaluateSoldier(10f, 2, 200, false, false, 0f, true, 2, 1, in b100);
            var overCap = PhysicsAiLodModel.EvaluateSoldier(95f, 80, 200, false, false, 0f, false, 2, 2, in b100);
            var deadFresh = PhysicsAiLodModel.EvaluateSoldier(20f, 5, 200, false, true, 15f, false, 2, 2, in b100);
            var deadOld = PhysicsAiLodModel.EvaluateSoldier(20f, 5, 200, false, true, 185f, false, 2, 2, in b100);

            Assert(near.Tier == PhysicsLodTier.NearFull && near.AiTickDivisor == 1, "Near combat soldier must stay NearFull");
            Assert(overCap.Tier == PhysicsLodTier.UltraFarMinimal && overCap.AiTickDivisor >= 8 && overCap.SimplifiedVision,
                $"Far over-budget soldier must downgrade (tier={overCap.Tier}, div={overCap.AiTickDivisor})");
            Assert(deadFresh.Tier == PhysicsLodTier.FrozenCorpse, "Corpse at 15s (<180s) must remain tangible FrozenCorpse");
            Assert(deadOld.Tier == PhysicsLodTier.StaticCorpse, "Old corpse (>=180s) must become StaticCorpse");
        }

        private static void TestCorpseNeverFreezesUprightOrMidFall()
        {
            var b = PhysicsAiLodModel.ComputeBudget(80, 2, 0.5f);

            // Fresh corpse (0.2s) over MaxDynamicCorpses cap -> MUST NOT freeze mid-air or standing!
            var midFall = PhysicsAiLodModel.EvaluateSoldier(12f, 25, 80, false, true, 0.2f, corpseSettledOnGround: false, false, 2, 2, in b);
            Assert(midFall.Tier != PhysicsLodTier.FrozenCorpse && midFall.Tier != PhysicsLodTier.StaticCorpse,
                $"Fresh mid-fall corpse must stay dynamic, got {midFall.Tier}");

            // Even after 12 seconds, if corpse is still upright/not settled -> MUST NOT freeze!
            var stuckUpright = PhysicsAiLodModel.EvaluateSoldier(25f, 25, 80, false, true, 12f, corpseSettledOnGround: false, false, 2, 2, in b);
            Assert(stuckUpright.Tier != PhysicsLodTier.FrozenCorpse && stuckUpright.Tier != PhysicsLodTier.StaticCorpse,
                $"Unsettled upright corpse must NOT freeze/static, got {stuckUpright.Tier}");

            // Close settled corpse (8m from player) -> stays FrozenCorpse (tangible colliders), NOT collider-less StaticCorpse!
            var nearSettled = PhysicsAiLodModel.EvaluateSoldier(8f, 2, 80, false, true, 20f, corpseSettledOnGround: true, false, 2, 2, in b);
            Assert(nearSettled.Tier == PhysicsLodTier.FrozenCorpse, $"Close settled corpse should stay tangible FrozenCorpse, got {nearSettled.Tier}");

            // Far settled corpse at 20s (<180s) stays tangible FrozenCorpse; after 185s (>=180s) becomes StaticCorpse
            var farSettled20s = PhysicsAiLodModel.EvaluateSoldier(28f, 10, 80, false, true, 20f, corpseSettledOnGround: true, false, 2, 2, in b);
            Assert(farSettled20s.Tier == PhysicsLodTier.FrozenCorpse, $"Corpse at 20s must stay tangible FrozenCorpse, got {farSettled20s.Tier}");
            var farSettled185s = PhysicsAiLodModel.EvaluateSoldier(28f, 10, 80, false, true, 185f, corpseSettledOnGround: true, false, 2, 2, in b);
            Assert(farSettled185s.Tier == PhysicsLodTier.StaticCorpse, $"Far settled corpse after 180s should become StaticCorpse, got {farSettled185s.Tier}");
        }

        private static void TestBotPersonalityAndSituationalDecisions()
        {
            // Verify archetype diversity across seeds
            var seen = new HashSet<BotArchetype>();
            for (int s = 1; s <= 120; s++)
            {
                seen.Add(BotPersonalityModel.GenerateTraits(s, false, false).Archetype);
            }
            Assert(seen.Count >= 5, $"Generator should produce all 5 base archetypes (got {seen.Count})");

            // Aggressive bot vs suppressed close enemy -> AggressivePush + grenade
            var aggro = new BotTraits { Archetype = BotArchetype.Aggressive, Aggression = 0.9f, Caution = 0.3f, SelfPreservation = 0.35f, Initiative = 0.85f, BaseTrust = 0.5f };
            var memClean = new WitnessMemory();
            var dPush = BotPersonalityModel.EvaluateSituation(in aggro, memClean, new SituationInput
            {
                Morale = 80f, Suppression = 0.15f, NearbyAllies = 2, NearbyEnemies = 1, NearestEnemyDist = 14f,
                HasCover = true, HasGrenades = true, EnemySuppressedOrReloading = true, InCloseQuarters = true
            });
            Assert(dPush.Intent == TacticalIntent.AggressivePush && dPush.WantThrowGrenade,
                $"Aggressive bot should push & grenade suppressed foe (got {dPush.Intent}, gren={dPush.WantThrowGrenade})");

            // Cautious bot heavily outnumbered without cover -> TacticalWithdraw
            var cautious = new BotTraits { Archetype = BotArchetype.Cautious, Aggression = 0.35f, Caution = 0.85f, SelfPreservation = 0.85f, Initiative = 0.5f, BaseTrust = 0.7f };
            var dRetreat = BotPersonalityModel.EvaluateSituation(in cautious, memClean, new SituationInput
            {
                Morale = 40f, Suppression = 0.55f, NearbyAllies = 0, NearbyEnemies = 4, NearestEnemyDist = 18f,
                HasCover = false, HasGrenades = true, InCloseQuarters = false
            });
            Assert(dRetreat.Intent == TacticalIntent.TacticalWithdraw, $"Outnumbered exposed cautious bot should tactically withdraw (got {dRetreat.Intent})");

            // Cautious bot in cover in CQB room -> AmbushCorner
            var dAmbush = BotPersonalityModel.EvaluateSituation(in cautious, memClean, new SituationInput
            {
                Morale = 78f, Suppression = 0.1f, NearbyAllies = 1, NearbyEnemies = 1, NearestEnemyDist = 12f,
                HasCover = true, HasGrenades = false, InCloseQuarters = true
            });
            Assert(dAmbush.Intent == TacticalIntent.AmbushCorner, $"Cautious bot in CQB cover should ambush corner (got {dAmbush.Intent})");
        }

        private static void TestWitnessedPowExecutionRefusesSurrenderForever()
        {
            var mem = new WitnessMemory();
            mem.RecordPowExecutionWitnessed(directSight: true, currentTime: 10f);
            Assert(!mem.NeverSurrender && mem.WitnessedPowExecution && mem.VengeanceRage >= 0.99f,
                "Direct witness must record POW death + rage without 100% permanent NeverSurrender lock");

            mem.Step(100f);
            mem.RecordEnemyMercy();
            float distrust = mem.ComputeSurrenderDistrust();
            Assert(distrust >= 0.35f && distrust < 0.80f,
                $"POW execution witness distrust must reduce chance proportionally, not hard-lock 1.0 (got {distrust:0.00})");

            // Personality-driven surrender chance reduction: Stoic/Fanatic refuse while hopeless unarmed Coward can still surrender!
            var stoicDec = PrisonerModel.EvaluateSurrender(new SurrenderInput
            {
                Morale = 10f, Suppression = 0.70f, InjurySeverity = 0.4f,
                OutOfAmmo = false, Unarmed = false, NearbyArmedAllies = 0,
                NearbyVisibleEnemies = 2, NearestEnemyDist = 8f,
                DirectDemandShouted = true, AimedAtByEnemy = true,
                Archetype = BotArchetype.Stoic,
                WitnessedPowExecution = mem.WitnessedPowExecution,
                DistrustPenalty = distrust,
                MercyTrustBonus = mem.ComputeMercyTrustBonus()
            });
            var hopelessCowardDec = PrisonerModel.EvaluateSurrender(new SurrenderInput
            {
                Morale = 2f, Suppression = 0.95f, InjurySeverity = 0.7f,
                OutOfAmmo = true, Unarmed = true, NearbyArmedAllies = 0,
                NearbyVisibleEnemies = 3, NearestEnemyDist = 4f,
                DirectDemandShouted = true, AimedAtByEnemy = true,
                Archetype = BotArchetype.Coward,
                WitnessedPowExecution = mem.WitnessedPowExecution,
                DistrustPenalty = distrust,
                MercyTrustBonus = mem.ComputeMercyTrustBonus()
            });
            Assert(!stoicDec.ShouldSurrender && hopelessCowardDec.ShouldSurrender,
                $"Stoic witness should refuse while hopeless unarmed Coward can still surrender (stoic={stoicDec.ShouldSurrender}/{stoicDec.SurrenderScore:0.00}, coward={hopelessCowardDec.ShouldSurrender}/{hopelessCowardDec.SurrenderScore:0.00})");
            Assert(PrisonerModel.ComputeWitnessExecutionMultiplier(BotArchetype.Fanatic) < PrisonerModel.ComputeWitnessExecutionMultiplier(BotArchetype.Disciplined)
                && PrisonerModel.ComputeWitnessExecutionMultiplier(BotArchetype.Disciplined) < PrisonerModel.ComputeWitnessExecutionMultiplier(BotArchetype.Coward),
                "Witness POW execution penalty must differentiate across personalities");
        }

        private static void TestEnemyMercyBoostsSurrenderTrust()
        {
            var mem = new WitnessMemory();
            mem.RecordEnemyMercy();
            mem.RecordEnemyMercy();
            float bonus = mem.ComputeMercyTrustBonus();
            Assert(bonus >= 0.30f, $"Mercy should boost surrender trust (got {bonus:0.00})");

            var baseDec = PrisonerModel.EvaluateSurrender(new SurrenderInput
            {
                Morale = 30f, Suppression = 0.4f, NearbyArmedAllies = 0,
                NearbyVisibleEnemies = 1, NearestEnemyDist = 10f, AimedAtByEnemy = true
            });
            var mercyDec = PrisonerModel.EvaluateSurrender(new SurrenderInput
            {
                Morale = 30f, Suppression = 0.4f, NearbyArmedAllies = 0,
                NearbyVisibleEnemies = 1, NearestEnemyDist = 10f, AimedAtByEnemy = true,
                MercyTrustBonus = bonus
            });
            Assert(mercyDec.SurrenderScore > baseDec.SurrenderScore + 0.25f, "Enemy mercy should measurably increase surrender willingness");
        }

        private static void TestNeckWoundDetectionAndPulsingBleed()
        {
            // Geometry detection tests matching RagdollBody proportions
            Assert(NeckWoundModel.IsNeckHit(isHeadZone: true, headLocalY: -0.08f, isChestZone: false, chestLocalY: 0f), "Lower Head / throat must detect neck hit");
            Assert(!NeckWoundModel.IsNeckHit(isHeadZone: true, headLocalY: 0.04f, isChestZone: false, chestLocalY: 0f), "Upper Head / skull is NOT a neck hit");
            Assert(NeckWoundModel.IsNeckHit(isHeadZone: false, headLocalY: 0f, isChestZone: true, chestLocalY: 0.19f), "Upper Chest / Neck capsule must detect neck hit");
            Assert(!NeckWoundModel.IsNeckHit(isHeadZone: false, headLocalY: 0f, isChestZone: true, chestLocalY: 0.0f), "Mid Chest is NOT a neck hit");

            var neck = new NeckWoundModel();
            neck.Inflict(1.0f);
            // Systole (heartPhase = 0.25 -> sin = +1) vs Diastole (heartPhase = 0.75 -> sin = -1)
            var sys = neck.Step(0.1f, heartPhase: 0.25f, bloodPressure01: 0.9f, consciousness01: 0.9f, isDead: false);
            var dia = neck.Step(0.1f, heartPhase: 0.75f, bloodPressure01: 0.9f, consciousness01: 0.9f, isDead: false);
            Assert(sys.Active && sys.ClutchingNeck && !sys.CollapsedToKnees, "Conscious neck-wounded soldier must immediately clutch throat with both hands");
            Assert(sys.PulseIntensity01 > 0.8f && dia.PulseIntensity01 < 0.05f && sys.BleedMlPerSec > dia.BleedMlPerSec * 2f,
                $"Carotid bleed must pulse strongly on systole ({sys.PulseIntensity01:0.00}, {sys.BleedMlPerSec:0}ml/s) vs diastole ({dia.PulseIntensity01:0.00}, {dia.BleedMlPerSec:0}ml/s)");

            // After ~2s of bleeding -> collapses to knees while still clutching neck
            NeckWoundSnapshot later = default;
            for (int i = 0; i < 20; i++) later = neck.Step(0.1f, 0.25f, 0.65f, 0.60f, false);
            Assert(later.ClutchingNeck && later.CollapsedToKnees, "Neck-wounded soldier should drop to knees while clutching throat");

            // Medic stabilization stops neck bleed
            neck.Stabilize();
            var healed = neck.Step(0.1f, 0.25f, 0.9f, 0.9f, false);
            Assert(!healed.Active && !healed.ClutchingNeck, "Bandaging must stabilize neck wound");
        }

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

        // ---------------- v2.4.0 BONE FRACTURES, POSE ARBITER, PERFORATION, 3D AUDIO & SQUAD INTEL ----------------

        private static void TestBoneFracturesKneeFemurArmsJawRibs()
        {
            // 1. Left Knee shatter (proximal shin / patella)
            var anat = new AnatomyModel();
            var kneeBones = AnatomyModel.TraceBones(AnatomicalRegion.Shin, new SimVec3(0f, 0.185f, 0.12f), new SimVec3(0f, 0.185f, -0.12f), sideIndex: 0, impactEnergy: 1.3f);
            Assert((kneeBones & BoneFractureFlags.LeftKneeJoint) != 0, $"Expected LeftKneeJoint, got {kneeBones}");
            var kneeOut = anat.ApplyOrganDamage(AnatomicalOrgan.None, 1.3f, kneeBones);
            Assert(kneeOut.BoneShatteredNow && kneeOut.KneeShatteredNow && kneeOut.ImmediateCollapse, "Shattered knee must trigger immediate collapse & KneeShatteredNow!");
            Assert(anat.AnyKneeShattered && anat.LeftLegOrKneeBroken && !anat.GetSnapshot().CanSprint && anat.GetSnapshot().MoveSpeedMult <= 0.36f,
                "Shattered knee must disable sprint and cause severe permanent limp!");

            // 2. Left & Right Arm fractures tracked independently
            var armBonesR = AnatomyModel.TraceBones(AnatomicalRegion.Forearm, new SimVec3(0f, 0.02f, 0.08f), new SimVec3(0f, 0.02f, -0.08f), sideIndex: 1, impactEnergy: 1.1f);
            Assert((armBonesR & BoneFractureFlags.RightHumerusForearm) != 0, "Expected RightHumerusForearm");
            anat.ApplyOrganDamage(AnatomicalOrgan.None, 1.1f, armBonesR);
            Assert(anat.RightArmBroken && !anat.LeftArmBroken, "Only right arm should be broken!");

            // 3. Lower Jaw / Mouth fracture -> MouthJawDamaged + CannotShoutClearWords
            var anatJaw = new AnatomyModel();
            var jawOrg = AnatomyModel.TraceOrgans(AnatomicalRegion.Head, new SimVec3(0f, -0.052f, 0.14f), new SimVec3(0f, -0.052f, 0.01f));
            var jawBone = AnatomyModel.TraceBones(AnatomicalRegion.Head, new SimVec3(0f, -0.052f, 0.14f), new SimVec3(0f, -0.052f, 0.01f), 0, 1.1f);
            var jawOut = anatJaw.ApplyOrganDamage(jawOrg, 1.1f, jawBone);
            Assert(anatJaw.MouthJawDamaged && jawOut.CannotShoutClearWords && !jawOut.InstantFatal, "Jaw/mouth hit must block speech without instant brain death!");

            // 4. Rib cage fracture + lung puncture -> CannotShoutLoudly + wind knocked out
            var anatRib = new AnatomyModel();
            var ribBone = AnatomyModel.TraceBones(AnatomicalRegion.Chest, new SimVec3(0f, 0.02f, 0.14f), new SimVec3(0f, 0.02f, 0.04f), 0, 1.2f);
            var ribOut = anatRib.ApplyOrganDamage(AnatomicalOrgan.LeftLung, 1.2f, ribBone);
            Assert((ribBone & BoneFractureFlags.RibCageSternum) != 0 && anatRib.LungDamaged && ribOut.CannotShoutLoudly,
                "Rib/lung hit must puncture lung and block loud shouting!");
        }

        private static void TestPoseArbiterPhasedBoneAgonyAndZeroOverlap()
        {
            var arb = new PoseArbiterModel();
            arb.NotifyBoneShattered(nowSec: 10.0f, limbSide: 0, isLegOrKnee: true);

            // Phase 1 (t = 11.0s, age = 1.0s): CollapseAndScream overrides active bandaging & surrender!
            var p1 = arb.Evaluate(11.0f, new PoseArbiterInput
            {
                IsPerformingSelfAid = true,
                IsSurrenderedOrCaptive = true,
                IsOnGround = true,
                InjurySeverity = 0.45f,
                LeftLegBroken = true,
                ActiveBoneAgony = arb.IsBoneAgonyActive(11.0f),
                BoneAgonyAgeSec = arb.BoneAgonyAge(11.0f),
                BoneAgonyLimbSide = arb.BoneFractureSide
            });
            Assert(p1.WinningState == ExclusivePoseState.BoneFractureAgony && p1.BonePhase == BoneAgonyPhase.CollapseAndScream,
                $"Expected BoneFractureAgony/CollapseAndScream, got {p1.WinningState}/{p1.BonePhase}");
            Assert(p1.RequestBoneScreamVoice && p1.CancelActiveSelfAid && p1.ClearSurrenderHands && p1.BlockAimingAndFiring,
                "Phase 1 knee agony must scream, cancel overlapping self-aid/surrender, and block firing!");

            // Phase 2 (t = 14.2s, age = 4.2s): WritheAndDragToCover (no duplicate scream!)
            var p2 = arb.Evaluate(14.2f, new PoseArbiterInput
            {
                IsOnGround = true,
                InjurySeverity = 0.45f,
                LeftLegBroken = true,
                ActiveBoneAgony = arb.IsBoneAgonyActive(14.2f),
                BoneAgonyAgeSec = arb.BoneAgonyAge(14.2f),
                BoneAgonyLimbSide = arb.BoneFractureSide
            });
            Assert(p2.WinningState == ExclusivePoseState.BoneFractureAgony && p2.BonePhase == BoneAgonyPhase.WritheAndDragToCover && !p2.RequestBoneScreamVoice,
                $"Expected WritheAndDragToCover without duplicate scream, got {p2.BonePhase}");

            // Phase 3 (t = 17.0s, age = 7.0s): Acute bone shock over -> SelfAidBandaging cleanly allowed!
            var p3 = arb.Evaluate(17.0f, new PoseArbiterInput
            {
                IsPerformingSelfAid = true,
                IsOnGround = true,
                InjurySeverity = 0.45f,
                LeftLegBroken = true,
                ActiveBoneAgony = arb.IsBoneAgonyActive(17.0f),
                BoneAgonyAgeSec = arb.BoneAgonyAge(17.0f),
                BoneAgonyLimbSide = arb.BoneFractureSide
            });
            Assert(p3.WinningState == ExclusivePoseState.SelfAidBandaging && !p3.CancelActiveSelfAid,
                $"After 6.2s acute agony, soldier must transition cleanly to SelfAidBandaging (got {p3.WinningState})");
        }

        private static void TestInstinctiveDefensiveHandShieldingWithBrokenArms()
        {
            var arb = new PoseArbiterModel();

            // 1. Both arms intact: downed wounded soldier sees enemy aiming at him at 9m -> shields with BOTH hands!
            var both = arb.Evaluate(20f, new PoseArbiterInput
            {
                IsOnGround = true,
                InjurySeverity = 0.55f,
                EnemyAimingDirectlyAtMe = true,
                NearestEnemyDist = 9.0f,
                IsPerformingSelfAid = true
            });
            Assert(both.WinningState == ExclusivePoseState.DefensiveHandShield, $"Expected DefensiveHandShield, got {both.WinningState}");
            Assert(both.UseLeftArm && both.UseRightArm && both.ForceTwoHands && both.TriggerNativeGroundCower && both.CancelActiveSelfAid,
                "Both intact arms must shield together and interrupt bandaging!");

            // 2. Left arm broken: shields ONLY with RIGHT arm; left arm forced limp!
            var leftBroken = arb.Evaluate(22f, new PoseArbiterInput
            {
                IsKneelingOrCrippled = true,
                InjurySeverity = 0.55f,
                LeftArmBroken = true,
                EnemyApproachingClose = true,
                NearestEnemyDist = 5.2f
            });
            Assert(leftBroken.WinningState == ExclusivePoseState.DefensiveHandShield, "Should still shield with intact right arm");
            Assert(!leftBroken.UseLeftArm && leftBroken.UseRightArm && !leftBroken.ForceTwoHands && leftBroken.LeftArmForceLimp && !leftBroken.RightArmForceLimp,
                "Broken left arm must NEVER be raised to shield!");

            // 3. Right arm broken: shields ONLY with LEFT arm; right arm forced limp!
            var rightBroken = arb.Evaluate(24f, new PoseArbiterInput
            {
                IsOnGround = true,
                InjurySeverity = 0.55f,
                RightArmBroken = true,
                EnemyAimingDirectlyAtMe = true,
                NearestEnemyDist = 6.0f
            });
            Assert(rightBroken.UseLeftArm && !rightBroken.UseRightArm && !rightBroken.ForceTwoHands && rightBroken.RightArmForceLimp,
                "Broken right arm must NEVER be raised to shield!");

            // 4. Both arms broken: neither arm used, both forced limp!
            var bothBroken = arb.Evaluate(26f, new PoseArbiterInput
            {
                IsOnGround = true,
                InjurySeverity = 0.65f,
                LeftArmBroken = true,
                RightArmBroken = true,
                EnemyAimingDirectlyAtMe = true,
                NearestEnemyDist = 4.0f
            });
            Assert(!bothBroken.UseLeftArm && !bothBroken.UseRightArm && !bothBroken.ForceTwoHands && bothBroken.LeftArmForceLimp && bothBroken.RightArmForceLimp,
                "When both arms are broken, neither arm may shield!");
        }

        private static void TestThroughAndThroughBodyPerforationEscalation()
        {
            var tracker = new WoundClusterTracker();
            SimVec3 spot = new SimVec3(0.01f, 0.03f, 0.11f);
            SimVec3 dir = new SimVec3(0f, 0f, -1f);

            // Armor plate block never perforates flesh
            var blocked = tracker.RecordImpact(AnatomicalRegion.Chest, 0, spot, dir, 2.2f, stoppedByArmor: true);
            var blockedSpec = DeformationModel.ComputeImpactDeformation(AnatomicalRegion.Chest, 2.2f, false, true, false, in blocked);
            Assert(!blockedSpec.PunchThroughHole, "Armor-stopped hit must never punch a through-hole!");

            // 3 unarmored rifle hits in same chest spot escalate: SurfaceEntry -> DeepTornCrater -> ThroughPerforation!
            var h1 = tracker.RecordImpact(AnatomicalRegion.Chest, 0, spot, dir, 1.25f, stoppedByArmor: false);
            var h2 = tracker.RecordImpact(AnatomicalRegion.Chest, 0, spot + new SimVec3(0.01f, -0.01f, 0f), dir, 1.25f, stoppedByArmor: false);
            var h3 = tracker.RecordImpact(AnatomicalRegion.Chest, 0, spot + new SimVec3(-0.01f, 0.01f, 0f), dir, 1.25f, stoppedByArmor: false);

            Assert(h1.Stage == PerforationStage.SurfaceEntry, $"Hit 1 expected SurfaceEntry, got {h1.Stage}");
            Assert(h2.Stage == PerforationStage.DeepTornCrater, $"Hit 2 expected DeepTornCrater, got {h2.Stage}");
            Assert(h3.Stage == PerforationStage.ThroughPerforation, $"Hit 3 expected ThroughPerforation, got {h3.Stage}");

            var spec3 = DeformationModel.ComputeImpactDeformation(AnatomicalRegion.Chest, 1.25f, false, false, true, in h3);
            Assert(spec3.PunchThroughHole && spec3.ThroughHoleRadiusMeters >= 0.025f && spec3.ThroughHoleRadiusMeters <= 0.060f,
                $"Expected valid through-hole radius 2.5..6.0cm, got {spec3.ThroughHoleRadiusMeters:0.000}m");

            // Single .50 BMG / 4-gauge KS-23 blast (6.2 kJ) punches through immediately on 1st hit!
            var bmg = tracker.RecordImpact(AnatomicalRegion.Pelvis, 0, new SimVec3(0f, 0f, 0.10f), dir, 6.2f, stoppedByArmor: false);
            Assert(bmg.Stage == PerforationStage.ThroughPerforation, ".50 BMG / KS-23 blast must perforate on first unarmored torso hit!");
        }

        private static void TestVocalPhysiologyMouthLungThroatAnd40m3dAcoustics()
        {
            var vd = new VoiceDirectorModel();

            // 1. Mouth/Jaw wound blocks clear tactical words, transmutes pain/pleas into MouthMuffledGroan!
            var mouthOrder = vd.TryRequest(new VoiceRequest
            {
                SpeakerId = 701, Category = VoiceCategory.SquadContactCallout, DistanceToListener = 10f,
                NowSec = 10f, MouthDamaged = true, VariantCount = 8, Seed = 1
            });
            var mouthPain = vd.TryRequest(new VoiceRequest
            {
                SpeakerId = 702, Category = VoiceCategory.PleadMercy, DistanceToListener = 10f,
                NowSec = 10f, MouthDamaged = true, VariantCount = 8, Seed = 2
            });
            Assert(!mouthOrder.Approved && mouthOrder.RejectReason == "mouth_damaged_cannot_articulate",
                "Mouth-wounded soldier must NOT articulate tactical callouts!");
            Assert(mouthPain.Approved && mouthPain.EffectiveCategory == VoiceCategory.MouthMuffledGroan && mouthPain.CategoryTransmuted,
                "Mouth-wounded plea must transmute to MouthMuffledGroan!");

            // 2. Lung puncture blocks loud shouting & halves volume/range, transmutes scream into LungWheezeCough!
            var lungShout = vd.TryRequest(new VoiceRequest
            {
                SpeakerId = 703, Category = VoiceCategory.CommanderNoSurrender, DistanceToListener = 10f,
                NowSec = 12f, LungDamaged = true, VariantCount = 7, Seed = 3
            });
            var lungScream = vd.TryRequest(new VoiceRequest
            {
                SpeakerId = 704, Category = VoiceCategory.BoneShatterScream, DistanceToListener = 10f,
                NowSec = 12f, LungDamaged = true, VariantCount = 8, Seed = 4
            });
            Assert(!lungShout.Approved, "Punctured lung must block loud tactical shouting!");
            Assert(lungScream.Approved && lungScream.EffectiveCategory == VoiceCategory.LungWheezeCough && lungScream.VolumeMultiplier <= 0.50f && lungScream.RangeMultiplier <= 0.50f,
                "Punctured lung scream must become quiet breathless LungWheezeCough!");

            // 3. True 3D spatial acoustics: 1.2m vs 40m vs wall-occluded vs beyond max range!
            var nearAc = VoiceDirectorModel.Compute3dVoiceAcoustics(VoiceCategory.PainHit, 1.2f, wallOccluded: false);
            var far40Ac = VoiceDirectorModel.Compute3dVoiceAcoustics(VoiceCategory.PainHit, 40.0f, wallOccluded: false);
            var wall20Ac = VoiceDirectorModel.Compute3dVoiceAcoustics(VoiceCategory.PainHit, 20.0f, wallOccluded: true);
            var beyondAc = VoiceDirectorModel.Compute3dVoiceAcoustics(VoiceCategory.ThroatChoke, 45.0f, wallOccluded: false);

            Assert(nearAc.DirectGain >= 0.90f && nearAc.LowPassCutoffHz > 15000f, $"1.2m voice should be crisp & loud (gain={nearAc.DirectGain:0.00})");
            Assert(far40Ac.DirectGain < 0.035f && far40Ac.LowPassCutoffHz < 3900f && far40Ac.PropagationDelaySec > 0.10f,
                $"40m voice MUST sound distant (<3.5% gain, air low-pass), got gain={far40Ac.DirectGain:0.000}, lpf={far40Ac.LowPassCutoffHz:0}Hz");
            Assert(wall20Ac.LowPassCutoffHz <= 920f, $"Wall-occluded voice must muffle <=920Hz, got {wall20Ac.LowPassCutoffHz:0}Hz");
            Assert(beyondAc.DirectGain == 0f, $"Beyond max audible distance gain must reach exact 0, got {beyondAc.DirectGain}");

            // 4. POW player voice commands: articulate, high priority, crisp 3D close range
            var powCats = new[]
            {
                VoiceCategory.PowDemandSurrender, VoiceCategory.PowCmdFollow, VoiceCategory.PowCmdKneel,
                VoiceCategory.PowCmdProne, VoiceCategory.PowCmdDisarm, VoiceCategory.PowCmdRear, VoiceCategory.PowCmdRelease
            };
            for (int i = 0; i < powCats.Length; i++)
            {
                var cat = powCats[i];
                Assert(VoiceDirectorModel.GetPriority(cat) >= 85, $"{cat} priority must >= 85");
                Assert(VoiceDirectorModel.IsArticulateSpeechCategory(cat), $"{cat} must be articulate speech");
                var cmdDec = vd.TryRequest(new VoiceRequest
                {
                    SpeakerId = 800 + i, Category = cat, DistanceToListener = 1.0f,
                    NowSec = 80f + i, VariantCount = 2, Seed = i
                });
                Assert(cmdDec.Approved && cmdDec.EffectiveCategory == cat, $"{cat} must approve cleanly");
            }
        }

        private static void TestSquadTacticalIntelFuzzyShareDecayAndDistraction()
        {
            var spotter = new SquadIntelModel();
            var mateA = new SquadIntelModel();
            var mateB = new SquadIntelModel();

            SimVec3 matePos = new SimVec3(0f, 0f, 0f);
            SimVec3 actualEnemy = new SimVec3(28f, 0f, 14f);

            // Muted spotter (shot in throat/mouth) CANNOT shout squad callout!
            Assert(!spotter.TryEmitSpotCallout(new SpotCalloutInput
            {
                SpotterId = 50, SpotterPos = matePos, EnemyActualPos = actualEnemy, NowSec = 10f,
                SpotterAlive = true, SpotterConscious = true, EnemyCurrentlyVisible = true, ThroatDamaged = true
            }, out _), "Throat-wounded soldier cannot call out enemy direction!");
            Assert(spotter.TryEmitSpotCallout(new SpotCalloutInput
            {
                SpotterId = 50, SpotterPos = matePos, EnemyActualPos = actualEnemy, NowSec = 10f,
                SpotterAlive = true, SpotterConscious = true, EnemyCurrentlyVisible = true
            }, out float vocalRange) && vocalRange >= 30f, "Healthy spotter should emit 38m callout!");

            mateA.ReceiveSquadCallout(1, matePos, actualEnemy, enemyCount: 3, receiverStress01: 0.4f, receiverComposure01: 0.6f, nowSec: 10f, deterministicSeed: 777);
            mateB.ReceiveSquadCallout(1, matePos, actualEnemy, enemyCount: 3, receiverStress01: 0.2f, receiverComposure01: 0.7f, nowSec: 10f, deterministicSeed: 888);

            float errA = (mateA.CurrentReport.EstimatedPos - actualEnemy).Magnitude;
            Assert(mateA.CurrentReport.Active && errA > 0.5f && errA <= mateA.CurrentReport.UncertaintyRadiusM + 0.05f,
                $"Callout must be approximate/fuzzy (err={errA:0.00}m, maxR={mateA.CurrentReport.UncertaintyRadiusM:0.00}m), never exact wallhack!");

            // MateA takes suppressive fire 1.5s later -> IMMEDIATELY forgets stale verbal report to focus on survival!
            var afterFire = mateA.StepMemory(0.2f, 11.5f, matePos, hasDirectVisualEnemy: false, tookHitOrHeavySuppression: true, heardCloserThreat: false, hasClearLineOfSightToReportedSpot: false);
            Assert(!afterFire.Active && !mateA.CurrentReport.Active, "Taking heavy suppression/hit must immediately clear stale verbal report!");

            // MateB checks the reported sector visually for 2.4s and sees nobody -> forgets cleanly without endless fixation!
            for (int i = 0; i < 6; i++)
            {
                mateB.StepMemory(0.45f, 11f + i * 0.45f, matePos, false, false, false, hasClearLineOfSightToReportedSpot: true);
            }
            Assert(!mateB.CurrentReport.Active, "Clearing the reported sector visually for >2.2s must clear the report!");
        }

        private static void TestPuppetAntiOscillationAvoidAndTargetHysteresis()
        {
            var nav = new SquadIntelModel();

            // Jittering perpendicular dot product across [-0.19 .. +0.19] MUST keep a locked sign without left-right waddling!
            int firstSign = nav.StabilizeAvoidTangentSign(0.08f, nowSec: 5.0f, fallbackInstanceId: 42);
            float[] jitterDots = { -0.14f, 0.17f, -0.05f, 0.19f, -0.18f, 0.02f };
            for (int i = 0; i < jitterDots.Length; i++)
            {
                int s = nav.StabilizeAvoidTangentSign(jitterDots[i], 5.1f + i * 0.1f, 42);
                Assert(s == firstSign, $"Avoid tangent flipped sign inside deadband at step {i} (dot={jitterDots[i]})!");
            }

            // Target hysteresis blocks 10Hz switching between two nearly equidistant visible enemies
            Assert(nav.ShouldAcceptNewTarget(101, 24f, 999f, false, 10.0f), "Initial target lock must succeed");
            Assert(!nav.ShouldAcceptNewTarget(102, 22.5f, 24.0f, currentTargetVisible: true, nowSec: 10.2f),
                "Must NOT thrash to marginally closer enemy 0.2s after locking a visible target!");
            Assert(nav.ShouldAcceptNewTarget(103, 4.5f, 24.0f, currentTargetVisible: true, nowSec: 10.3f),
                "MUST switch immediately when a point-blank (<8m) threat rushes in!");
        }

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

        // ---------------- FAST HEADLESS DETERMINISTIC MULTI-MINUTE SIM ----------------

        private sealed class SimSoldier
        {
            public int Id;
            public int SlotIndex;
            public int Team;
            public SimVec3 Pos;
            public FireteamRole Role;
            public BotTraits Traits;
            public SuppressionModel Sup = new SuppressionModel();
            public MoraleModel Morale;
            public MedicalModel Med = new MedicalModel();
            public bool Surrendered;
            public int Ammo = 30;
            public int SpareMags = 6;
            public int OrdersCompleted;
        }

        private static (int aliveA, int aliveB, int surrendered, int pinned, int treated, int respawns, int checksum) RunHeadlessBattle(
            int perSide, int seed, float simSeconds, bool allowWaveReinforcements = false)
        {
            var rng = new SimRng(seed);
            var units = new List<SimSoldier>(perSide * 2);
            var grid = new SpatialGrid<SimSoldier>(16f);
            var scratch = new List<SimSoldier>(32);

            // Generate symmetric paired spawn offsets & initial stats so neither team gets RNG-order or Id%3 cover bias!
            for (int i = 0; i < perSide; i++)
            {
                float xA = rng.Range(-45f, 45f);
                float zDepthA = rng.Range(45f, 70f);
                float initMorA = rng.Range(74f, 92f);
                float compA = rng.Range(0.45f, 0.85f);

                float xB = rng.Range(-45f, 45f);
                float zDepthB = rng.Range(45f, 70f);
                float initMorB = rng.Range(74f, 92f);
                float compB = rng.Range(0.45f, 0.85f);

                var role = TacticalCoordinatorModel.AssignRole(i, perSide, i % 6 == 5, i % 6 == 0);
                units.Add(new SimSoldier
                {
                    Id = i,
                    SlotIndex = i,
                    Team = 0,
                    Pos = new SimVec3(xA, 0f, -zDepthA),
                    Role = role,
                    Traits = BotPersonalityModel.GenerateTraits(seed ^ (i * 7919 + 17), i % 6 == 0, i % 6 == 5),
                    Morale = new MoraleModel(initMorA, compA)
                });
                units.Add(new SimSoldier
                {
                    Id = 1000 + i,
                    SlotIndex = i,
                    Team = 1,
                    Pos = new SimVec3(xB, 0f, zDepthB),
                    Role = role,
                    Traits = BotPersonalityModel.GenerateTraits(seed ^ (i * 7919 + 104729), i % 6 == 0, i % 6 == 5),
                    Morale = new MoraleModel(initMorB, compB)
                });
            }

            float dt = 0.25f;
            int steps = (int)(simSeconds / dt);
            int pinnedEvents = 0;
            int treatedEvents = 0;
            int respawnEvents = 0;

            for (int s = 0; s < steps; s++)
            {
                float elapsedSec = (s + 1) * dt;
                grid.Clear();

                float morSum0 = 0f, morSum1 = 0f;
                int aliveCnt0 = 0, aliveCnt1 = 0;

                for (int i = 0; i < units.Count; i++)
                {
                    var u = units[i];
                    if (!u.Med.IsDead)
                    {
                        grid.Insert(u, u.Pos.X, u.Pos.Z);
                        if (!u.Surrendered)
                        {
                            if (u.Team == 0) { morSum0 += u.Morale.Morale; aliveCnt0++; }
                            else { morSum1 += u.Morale.Morale; aliveCnt1++; }
                        }
                    }
                }

                // In continuous 20-30 min endurance mode (like CaptureMode waves), reinforce depleted squads every 15s
                if (allowWaveReinforcements && (s % 60 == 0) && s > 0)
                {
                    for (int t = 0; t < 2; t++)
                    {
                        int activeOnTeam = t == 0 ? aliveCnt0 : aliveCnt1;
                        if (activeOnTeam < perSide / 2)
                        {
                            for (int k = 0; k < perSide && activeOnTeam < (perSide * 3) / 4; k++)
                            {
                                SimSoldier slot = units[k * 2 + t];
                                if (slot.Med.IsDead || slot.Surrendered)
                                {
                                    slot.Med = new MedicalModel();
                                    slot.Sup = new SuppressionModel();
                                    slot.Morale = new MoraleModel(rng.Range(76f, 92f), rng.Range(0.45f, 0.85f));
                                    slot.Surrendered = false;
                                    slot.Ammo = 30;
                                    slot.SpareMags = 6;
                                    slot.Pos = new SimVec3(rng.Range(-45f, 45f), 0f, t == 0 ? rng.Range(-70f, -50f) : rng.Range(50f, 70f));
                                    grid.Insert(slot, slot.Pos.X, slot.Pos.Z);
                                    activeOnTeam++;
                                    respawnEvents++;
                                }
                            }
                        }
                    }
                }

                float squadAvgMorale0 = aliveCnt0 > 0 ? (morSum0 / aliveCnt0) : 50f;
                float squadAvgMorale1 = aliveCnt1 > 0 ? (morSum1 / aliveCnt1) : 50f;

                // Interleave Team 0 and Team 1 execution order and alternate parity every tick & slot
                // so NEITHER team ever receives systematic first-mover suppression/fire priority!
                for (int k = 0; k < perSide; k++)
                {
                    bool team0First = ((s + k) & 1) == 0;
                    for (int pass = 0; pass < 2; pass++)
                    {
                        int teamOffset = (pass == 0) ? (team0First ? 0 : 1) : (team0First ? 1 : 0);
                        SimSoldier u = units[k * 2 + teamOffset];
                        if (u.Med.IsDead || u.Surrendered) continue;

                        grid.QueryRadius(u.Pos.X, u.Pos.Z, 40f, scratch);
                        int allies = 0, enemies = 0;
                        bool commanderNearby = false;
                        SimSoldier nearestEnemy = null;
                        float nearestDist = float.MaxValue;
                        SimSoldier woundedAlly = null;

                        for (int j = 0; j < scratch.Count; j++)
                        {
                            SimSoldier o = scratch[j];
                            if (o == u || o.Med.IsDead || o.Surrendered) continue;
                            float d = SimVec3.FlatDistance(u.Pos, o.Pos);
                            if (o.Team == u.Team)
                            {
                                if (d <= 25f)
                                {
                                    allies++;
                                    if (o.SlotIndex % 6 == 0) commanderNearby = true;
                                }
                                if (u.Role == FireteamRole.SupportMedic && o.Med.BloodLostMl > 350f && !o.Med.Stabilized && woundedAlly == null)
                                    woundedAlly = o;
                            }
                            else
                            {
                                if (d <= 30f) enemies++;
                                if (d < nearestDist) { nearestDist = d; nearestEnemy = o; }
                            }
                        }

                        // Symmetric role-independent cover check using SlotIndex instead of team-offset Id!
                        bool inCover = (u.SlotIndex % 3 == 0);
                        var medSnap = u.Med.Step(dt, exposedToEnemy: !inCover && enemies > 0, inCover: inCover);
                        if (u.Med.IsDead) continue;

                        var supSnap = u.Sup.Step(dt, inCover, commanderNearby, u.Morale.Morale * 0.01f);
                        if (supSnap.Posture == SuppressionPosture.PinnedProne) pinnedEvents++;

                        bool trulyOutOfAmmo = u.Ammo <= 0 && u.SpareMags <= 0;
                        var morSnap = u.Morale.Step(dt, new MoraleContext
                        {
                            Suppression = supSnap.Level,
                            InjurySeverity = medSnap.Shock,
                            NearbyAliveAllies = allies,
                            NearbyVisibleEnemies = enemies,
                            InCover = inCover,
                            CommanderAliveNearby = commanderNearby,
                            OutOfAmmo = trulyOutOfAmmo,
                            SquadAverageMorale = u.Team == 0 ? squadAvgMorale0 : squadAvgMorale1
                        });

                        // Check surrender with realistic MatchElapsedSec, personality Archetype, and close threat check
                        if (morSnap.State == MoraleState.Panicked && nearestEnemy != null && nearestDist < 24f)
                        {
                            var sur = PrisonerModel.EvaluateSurrender(new SurrenderInput
                            {
                                Morale = morSnap.Morale,
                                Suppression = supSnap.Level,
                                InjurySeverity = medSnap.Shock,
                                OutOfAmmo = trulyOutOfAmmo,
                                NearbyArmedAllies = allies,
                                NearbyVisibleEnemies = enemies,
                                NearestEnemyDist = nearestDist,
                                AimedAtByEnemy = nearestDist < 14f,
                                MatchElapsedSec = elapsedSec,
                                CommanderRallyActive = commanderNearby && elapsedSec < 90f,
                                Archetype = u.Traits.Archetype
                            });
                            if (sur.ShouldSurrender) { u.Surrendered = true; continue; }
                        }

                        // Medic treats nearby casualty
                        if (woundedAlly != null && SimVec3.FlatDistance(u.Pos, woundedAlly.Pos) < 4f)
                        {
                            woundedAlly.Med.ApplyMedicTreatment(600f);
                            treatedEvents++;
                            u.OrdersCompleted++;
                            continue;
                        }

                        // Movement toward flank/objective or retreat
                        SimVec3 goal = woundedAlly != null ? woundedAlly.Pos : (u.Team == 0 ? new SimVec3(0f, 0f, 15f) : new SimVec3(0f, 0f, -15f));
                        if (morSnap.ShouldRetreat && nearestEnemy != null)
                        {
                            goal = u.Pos + (u.Pos - nearestEnemy.Pos).FlatNormalized() * 12f;
                        }
                        else if (u.Role == FireteamRole.FlankLeft || u.Role == FireteamRole.FlankRight)
                        {
                            goal = TacticalCoordinatorModel.ComputeFlankWaypoint(u.Pos, goal, u.Role, 20f);
                        }

                        SimVec3 toGoal = (goal - u.Pos).Flat();
                        if (toGoal.Magnitude > 2f)
                        {
                            float speed = 3.2f * medSnap.MobilityMultiplier * supSnap.SpeedMultiplier;
                            u.Pos = u.Pos + toGoal.Normalized() * (speed * dt);
                        }
                        else
                        {
                            u.OrdersCompleted++;
                        }

                        // Fire at nearest enemy
                        if (nearestEnemy != null && nearestDist < 42f && !morSnap.CombatIneffective && u.Ammo > 0 && rng.NextFloat() < 0.22f)
                        {
                            u.Ammo--;
                            nearestEnemy.Sup.AddNearMiss(rng.Range(0.5f, 3.5f), 0.004f, 840f, inCover: nearestEnemy.SlotIndex % 3 == 0, morale01: nearestEnemy.Morale.Morale * 0.01f);
                            float hitChance = SimMath.Clamp(0.22f - nearestDist * 0.003f - supSnap.Level * 0.14f - (nearestEnemy.SlotIndex % 3 == 0 ? 0.05f : 0f), 0.02f, 0.24f);
                            if (rng.NextFloat() < hitChance)
                            {
                                var zone = (WoundZoneKind)rng.RangeInt(0, 5);
                                nearestEnemy.Med.InflictWound(zone, rng.Range(0.45f, 1.25f), arterial: rng.NextFloat() < 0.22f, venous: rng.NextFloat() < 0.35f);
                                nearestEnemy.Morale.OnWounded(0.35f);
                            }
                        }
                        else if (u.Ammo <= 0 && u.SpareMags > 0 && rng.NextFloat() < 0.35f)
                        {
                            u.SpareMags--;
                            u.Ammo = 30;
                        }
                    }
                }
            }

            int a = 0, b = 0, surr = 0, checksum = 17;
            foreach (var u in units)
            {
                if (u.Surrendered) surr++;
                else if (!u.Med.IsDead) { if (u.Team == 0) a++; else b++; }
                Assert(!float.IsNaN(u.Pos.X) && !float.IsNaN(u.Pos.Z) && !float.IsNaN(u.Morale.Morale), "NaN detected in simulation state!");
                checksum = unchecked(checksum * 31 + (int)(u.Pos.X * 10f) + (int)(u.Pos.Z * 10f) + (int)u.Morale.Morale + (u.Med.IsDead ? 7 : 0));
            }
            return (a, b, surr, pinnedEvents, treatedEvents, respawnEvents, checksum);
        }

        private static void TestDeterministicHeadlessBattles()
        {
            RunHeadlessBattle(4, seed: 1, simSeconds: 2f); // Warmup JIT before timing
            Stopwatch sw = Stopwatch.StartNew();
            var r10a = RunHeadlessBattle(10, seed: 1337, simSeconds: 300f); // 5-minute 10v10
            var r10b = RunHeadlessBattle(10, seed: 1337, simSeconds: 300f); // exact replay!
            var r50 = RunHeadlessBattle(50, seed: 2026, simSeconds: 300f);  // 5-minute 50v50
            var r100 = RunHeadlessBattle(100, seed: 9001, simSeconds: 300f);// 5-minute 100v100
            sw.Stop();

            Assert(r10a.checksum == r10b.checksum && r10a.aliveA == r10b.aliveA && r10a.aliveB == r10b.aliveB,
                $"Determinism violation! Run1={r10a.checksum} vs Run2={r10b.checksum}");
            Assert(r100.pinned > 100, $"Expected active suppression pinning in 100v100 (got {r100.pinned})");
            Assert(r100.treated > 0, $"Expected medics treating casualties in 100v100 (got {r100.treated})");
            Assert(r100.surrendered <= 65, $"Expected disciplined surrender count (<=65 of 200), got POW={r100.surrendered}");
            Assert(sw.ElapsedMilliseconds < 4500, $"Four 5-min headless sims should finish <4.5s, took {sw.ElapsedMilliseconds}ms");
            Console.WriteLine($"         [SIM] 4x 5-min battles (10v10x2, 50v50, 100v100) completed in {sw.ElapsedMilliseconds}ms | 100v100: alive={r100.aliveA}v{r100.aliveB}, POW={r100.surrendered}, pinned={r100.pinned}, treated={r100.treated}");
        }

        private static void TestSymmetricBattleBalanceNo75v0Skew()
        {
            int alphaWins = 0, bravoWins = 0, totalAliveA = 0, totalAliveB = 0, totalPow = 0;
            int[] seeds = { 101, 202, 303, 404, 505, 606, 707, 808, 909, 1010, 1111, 1212 };
            for (int i = 0; i < seeds.Length; i++)
            {
                var r = RunHeadlessBattle(100, seeds[i], simSeconds: 240f);
                totalAliveA += r.aliveA;
                totalAliveB += r.aliveB;
                totalPow += r.surrendered;
                if (r.aliveA > r.aliveB) alphaWins++;
                else if (r.aliveB > r.aliveA) bravoWins++;
            }

            Console.WriteLine($"         [BALANCE] 12x 100v100 seeds: AlphaWins={alphaWins}, BravoWins={bravoWins}, TotalAlive={totalAliveA}v{totalAliveB}, AvgPOW={totalPow / seeds.Length}");
            Assert(alphaWins >= 3 && bravoWins >= 3,
                $"Asymmetric team bias detected! AlphaWins={alphaWins}, BravoWins={bravoWins} across 12 seeds");
            float shareA = (float)totalAliveA / Math.Max(1, totalAliveA + totalAliveB);
            Assert(shareA >= 0.30f && shareA <= 0.70f,
                $"Aggregate survivor skew out of bounds: shareA={shareA:0.00} ({totalAliveA}v{totalAliveB})");
        }

        private static void Test30MinuteEnduranceSimulation()
        {
            Stopwatch sw = Stopwatch.StartNew();
            var endA = RunHeadlessBattle(40, seed: 20261208, simSeconds: 1800f, allowWaveReinforcements: true);
            var endB = RunHeadlessBattle(40, seed: 20261208, simSeconds: 1800f, allowWaveReinforcements: true);
            sw.Stop();

            Assert(endA.checksum == endB.checksum, $"30-minute endurance determinism drift: {endA.checksum} vs {endB.checksum}");
            Assert(endA.aliveA > 0 && endA.aliveB > 0, $"Expected active ongoing wave battle at t=30m, got {endA.aliveA}v{endA.aliveB}");
            Assert(endA.treated >= 20, $"Expected sustained medic treatments over 30m battle, got {endA.treated}");
            Assert(endA.respawns >= 20, $"Expected sustained wave reinforcements over 30m battle, got {endA.respawns}");
            Assert(sw.ElapsedMilliseconds < 6500, $"2x 30-min (1800s) endurance runs should finish <6.5s, took {sw.ElapsedMilliseconds}ms");
            Console.WriteLine($"         [ENDURANCE 30m] 2x 1800s (30 min) wave sims finished in {sw.ElapsedMilliseconds}ms | alive={endA.aliveA}v{endA.aliveB}, treated={endA.treated}, waves={endA.respawns}, POW={endA.surrendered}");
        }

        private static void TestMissionCatalogAndAllTenMissions()
        {
            // 1. Catalog integrity: 10 unique missions covering all 6 maps & all 7 objective types
            Assert(MissionCatalog.All.Length == 14, $"Expected 14 tactical missions, got {MissionCatalog.All.Length}");
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var maps = new HashSet<MissionMapKind>();
            var kinds = new HashSet<MissionObjectiveKind>();
            for (int i = 0; i < MissionCatalog.All.Length; i++)
            {
                MissionDefinition m = MissionCatalog.All[i];
                Assert(m != null && !string.IsNullOrEmpty(m.Id) && ids.Add(m.Id), $"Duplicate or empty mission id at {i}");
                Assert(m.Number == i + 1, $"Mission numbering gap at {m.Id}: {m.Number}");
                Assert(!string.IsNullOrEmpty(m.TitleRu) && !string.IsNullOrEmpty(m.MapNameRu) && !string.IsNullOrEmpty(m.ObjectiveShortRu),
                    $"Missing RU text on {m.Id}");
                Assert(m.AllyCount >= 4 && m.EnemyCount >= 4, $"Invalid squad counts on {m.Id}");
                maps.Add(m.MapKind);
                kinds.Add(m.ObjectiveKind);
            }
            Assert(maps.Count == 6, $"All 6 maps must be represented in MissionCatalog (got {maps.Count})");
            Assert(kinds.Count == 7, $"All 7 objective types must be represented in MissionCatalog (got {kinds.Count})");
            Assert(MissionCatalog.GetNext("m14_checkpoint_defense").Id == "m01_house_assault", "GetNext must wrap m14 -> m01");
            Assert(MissionCatalog.LightingLabelRu(0) == "День" && MissionCatalog.LightingLabelRu(1) == "Сумерки" && MissionCatalog.LightingLabelRu(2) == "Ночь",
                "LightingLabelRu labels mismatch");

            // 2. AssaultAndHold (m01_house_assault & m06_hill_redoubt counterattack wave)
            var m01 = MissionCatalog.FindById("m01_house_assault");
            var st = MissionModel.CreateInitialState(m01);
            // Contested zone does not advance
            st = MissionModel.Step(m01, st, new MissionTickInput { Dt = 1.0f, AliveAllies = 6, AliveEnemies = 6, AlliesInPrimaryZone = 2, EnemiesInPrimaryZone = 2 });
            Assert(st.HoldProgressSec == 0f && st.Status == MissionStatus.Active, "Contested zone must not advance hold");
            // Uncontested ally hold reaches Victory
            for (int i = 0; i < 22 && st.Status == MissionStatus.Active; i++)
                st = MissionModel.Step(m01, st, new MissionTickInput { Dt = 1.0f, AliveAllies = 6, AliveEnemies = 4, AlliesInPrimaryZone = 3, EnemiesInPrimaryZone = 0 });
            Assert(st.Status == MissionStatus.Victory && st.PrimaryComplete, $"m01 should reach Victory (status={st.Status})");

            // m06 counterattack wave fires at 45% progress
            var m06 = MissionCatalog.FindById("m06_hill_redoubt");
            var st6 = MissionModel.CreateInitialState(m06);
            bool waveFired = false;
            for (int i = 0; i < 15; i++)
            {
                st6 = MissionModel.Step(m06, st6, new MissionTickInput { Dt = 1.0f, AliveAllies = 10, AliveEnemies = 5, AlliesInPrimaryZone = 4, EnemiesInPrimaryZone = 0 });
                if (st6.SpawnWaveRequested) waveFired = true;
            }
            Assert(waveFired && st6.CurrentWave == 2, "m06_hill_redoubt must spawn counterattack wave 2 at >=45% capture");

            // 3. WaveDefense (m02_house_defense): 3 waves -> Victory; enemy holding zone -> Defeat
            var m02 = MissionCatalog.FindById("m02_house_defense");
            var st2 = MissionModel.CreateInitialState(m02);
            int waveSpawns = 0;
            for (int i = 0; i < 40 && st2.Status == MissionStatus.Active; i++)
            {
                st2 = MissionModel.Step(m02, st2, new MissionTickInput { Dt = 1.0f, AliveAllies = 6, AliveEnemies = 0, AlliesInPrimaryZone = 4, EnemiesInPrimaryZone = 0 });
                if (st2.SpawnWaveRequested) waveSpawns++;
            }
            Assert(st2.Status == MissionStatus.Victory && waveSpawns == 2 && st2.CurrentWave == 3,
                $"m02 WaveDefense must spawn waves 2 & 3 then win (status={st2.Status}, spawns={waveSpawns}, wave={st2.CurrentWave})");

            var st2Fail = MissionModel.CreateInitialState(m02);
            for (int i = 0; i < 30 && st2Fail.Status == MissionStatus.Active; i++)
                st2Fail = MissionModel.Step(m02, st2Fail, new MissionTickInput { Dt = 1.0f, AliveAllies = 3, AliveEnemies = 5, AlliesInPrimaryZone = 0, EnemiesInPrimaryZone = 2 });
            Assert(st2Fail.Status == MissionStatus.Defeat, "WaveDefense must lose when enemies hold defense zone uncontested");

            // 4. HostageRescue (m03_hostage_rescue): excessive losses -> Defeat; clear enemies -> Victory
            var m03 = MissionCatalog.FindById("m03_hostage_rescue");
            var st3Fail = MissionModel.Step(m03, MissionModel.CreateInitialState(m03),
                new MissionTickInput { Dt = 1.0f, AliveAllies = 6, AliveEnemies = 4, AliveHostages = 2, DeadHostages = 2 });
            Assert(st3Fail.Status == MissionStatus.Defeat, "HostageRescue must fail when DeadHostages >= MaxCivilianLosses");

            var st3Win = MissionModel.CreateInitialState(m03);
            for (int i = 0; i < 12 && st3Win.Status == MissionStatus.Active; i++)
                st3Win = MissionModel.Step(m03, st3Win, new MissionTickInput { Dt = 1.0f, AliveAllies = 5, AliveEnemies = 0, AliveHostages = 4, DeadHostages = 0 });
            Assert(st3Win.Status == MissionStatus.Victory, "HostageRescue must win when enemies cleared and hostages saved");

            // 5. HvtElimination (m05_hvt_crossroads): alive POW capture bonus + extraction
            var m05 = MissionCatalog.FindById("m05_hvt_crossroads");
            var st5 = MissionModel.CreateInitialState(m05);
            st5 = MissionModel.Step(m05, st5, new MissionTickInput { Dt = 1.0f, AliveAllies = 6, AliveEnemies = 4, HvtAlive = true, HvtCaptured = true, PlayerInExtractZone = false });
            Assert(st5.PrimaryComplete && st5.HvtCapturedAliveBonus && st5.Status == MissionStatus.Active,
                "Capturing HVT alive must complete primary with bonus and require extraction");
            for (int i = 0; i < 4 && st5.Status == MissionStatus.Active; i++)
                st5 = MissionModel.Step(m05, st5, new MissionTickInput { Dt = 1.0f, AliveAllies = 6, AliveEnemies = 4, HvtAlive = true, HvtCaptured = true, PlayerInExtractZone = true });
            Assert(st5.Status == MissionStatus.Victory && st5.ResultReasonRu.Contains("ЖИВЫМ"),
                "Extracting after HVT capture must yield Victory with alive-capture bonus");

            // 6. DemolitionRaid (m07_depot_sabotage): 1/2 cannot win on extract; 2/2 + extract wins
            var m07 = MissionCatalog.FindById("m07_depot_sabotage");
            var st7 = MissionModel.CreateInitialState(m07);
            for (int i = 0; i < 5; i++)
                st7 = MissionModel.Step(m07, st7, new MissionTickInput { Dt = 1.0f, AliveAllies = 5, AliveEnemies = 4, TargetsDestroyed = 1, PlayerInExtractZone = true });
            Assert(st7.Status == MissionStatus.Active && !st7.PrimaryComplete, "1/2 demolition targets must not allow extraction victory");
            for (int i = 0; i < 4 && st7.Status == MissionStatus.Active; i++)
                st7 = MissionModel.Step(m07, st7, new MissionTickInput { Dt = 1.0f, AliveAllies = 5, AliveEnemies = 4, TargetsDestroyed = 2, PlayerInExtractZone = true });
            Assert(st7.Status == MissionStatus.Victory, "2/2 demolition + extraction must yield Victory");

            // 7. AmbushCasevac (m08_convoy_ambush): VIP wipe -> Defeat; hold perimeter with alive VIPs -> Victory
            var m08 = MissionCatalog.FindById("m08_convoy_ambush");
            var st8Fail = MissionModel.CreateInitialState(m08);
            for (int i = 0; i < 5 && st8Fail.Status == MissionStatus.Active; i++)
                st8Fail = MissionModel.Step(m08, st8Fail, new MissionTickInput { Dt = 1.0f, AliveAllies = 5, AliveEnemies = 6, AliveWoundedVips = 0 });
            Assert(st8Fail.Status == MissionStatus.Defeat, "AmbushCasevac must fail if both wounded VIPs die");

            var st8Win = MissionModel.CreateInitialState(m08);
            for (int i = 0; i < 50 && st8Win.Status == MissionStatus.Active; i++)
                st8Win = MissionModel.Step(m08, st8Win, new MissionTickInput { Dt = 1.0f, AliveAllies = 6, AliveEnemies = 5, AlliesInPrimaryZone = 4, EnemiesInPrimaryZone = 2, AliveWoundedVips = 2, StabilizedVips = 2 });
            Assert(st8Win.Status == MissionStatus.Victory, "AmbushCasevac must win after holding perimeter for 45s");

            // 8. ThreeZoneDomination (m09_industrial_dom) + wipeout + NaN Dt safety
            var m09 = MissionCatalog.FindById("m09_industrial_dom");
            var st9 = MissionModel.CreateInitialState(m09);
            st9 = MissionModel.Step(m09, st9, new MissionTickInput { Dt = float.NaN, AliveAllies = 8, AliveEnemies = 8, Zone0Owner = 0, Zone1Owner = 0, Zone2Owner = 0 });
            Assert(!float.IsNaN(st9.ElapsedSec) && !float.IsNaN(st9.AlphaScore), "NaN Dt must never corrupt mission state");
            for (int i = 0; i < 35 && st9.Status == MissionStatus.Active; i++)
                st9 = MissionModel.Step(m09, st9, new MissionTickInput { Dt = 1.0f, AliveAllies = 8, AliveEnemies = 8, Zone0Owner = 0, Zone1Owner = 0, Zone2Owner = 0 });
            Assert(st9.Status == MissionStatus.Victory && st9.AlphaScore >= 100f, "Holding 3/3 zones must win Domination");

            var st9Lose = MissionModel.CreateInitialState(m09);
            for (int i = 0; i < 35 && st9Lose.Status == MissionStatus.Active; i++)
                st9Lose = MissionModel.Step(m09, st9Lose, new MissionTickInput { Dt = 1.0f, AliveAllies = 8, AliveEnemies = 8, Zone0Owner = 1, Zone1Owner = 1, Zone2Owner = 1 });
            Assert(st9Lose.Status == MissionStatus.Defeat && st9Lose.BravoScore >= 100f, "Bravo holding 3/3 zones must cause Domination Defeat");

            // Universal wipeout check after 3s grace
            var stWipe = MissionModel.CreateInitialState(m01);
            for (int i = 0; i < 4 && stWipe.Status == MissionStatus.Active; i++)
                stWipe = MissionModel.Step(m01, stWipe, new MissionTickInput { Dt = 1.0f, AliveAllies = 0, AliveEnemies = 5 });
            Assert(stWipe.Status == MissionStatus.Defeat, "Allies wipeout after 3s grace must cause Defeat");
        }

        private static void TestAmmoScavengeModelIdea008()
        {
            // 1. Caliber normalization across Latin/Cyrillic symbols + cross-rifle compatibility
            var ak74 = AmmoScavengeModel.ResolveGroup("ak74", "5.45×39 мм", 30, false, false);
            var aks74u = AmmoScavengeModel.ResolveGroup("aks74u", "5.45х39 mm", 30, false, false);
            var rpk74 = AmmoScavengeModel.ResolveGroup("rpk74", "5.45x39", 45, false, true);
            Assert(ak74 == AmmoCompatGroup.Rifle545 && aks74u == AmmoCompatGroup.Rifle545 && rpk74 == AmmoCompatGroup.Rifle545,
                "AK-74, AKS-74U and RPK-74M must share Rifle545 group");
            Assert(AmmoScavengeModel.AreCompatible(ak74, rpk74), "5.45 rifles must be compatible");

            var asval = AmmoScavengeModel.ResolveGroup("asval", "9×39 мм", 20, false, false);
            var vss = AmmoScavengeModel.ResolveGroup("vss", "9x39 mm", 10, false, false);
            var vec45 = AmmoScavengeModel.ResolveGroup("custom45", ".45 ACP", 25, false, false);
            Assert(asval == AmmoCompatGroup.Subsonic9x39 && AmmoScavengeModel.AreCompatible(asval, vss),
                "AS Val and VSS must share Subsonic9x39");
            Assert(vec45 == AmmoCompatGroup.Smg45Acp && !AmmoScavengeModel.AreCompatible(ak74, vec45),
                ".45 ACP must map to Smg45Acp without colliding with 5.45");

            // 2. Belt-fed MGs stay strictly separate from box-fed rifles; launchers excluded
            var svd = AmmoScavengeModel.ResolveGroup("svd", "7.62×54R мм", 10, false, false);
            var pkm = AmmoScavengeModel.ResolveGroup("pkm", "7.62×54R мм", 100, false, true);
            var m4 = AmmoScavengeModel.ResolveGroup("m4", "5.56x45", 30, false, false);
            var m249 = AmmoScavengeModel.ResolveGroup("m249", "5.56x45", 100, false, true);
            var rpg = AmmoScavengeModel.ResolveGroup("rpg7", "85 мм", 1, true, false);
            Assert(svd == AmmoCompatGroup.Rifle762x54R && pkm == AmmoCompatGroup.Belt762x54R && !AmmoScavengeModel.AreCompatible(svd, pkm),
                "Belt-fed PKM must NOT share mags with box-fed SVD");
            Assert(m4 == AmmoCompatGroup.Rifle556 && m249 == AmmoCompatGroup.Belt556 && !AmmoScavengeModel.AreCompatible(m4, m249),
                "Belt-fed M249 must NOT share mags with M4");
            Assert(rpg == AmmoCompatGroup.None && !AmmoScavengeModel.AreCompatible(rpg, rpg),
                "Launchers must never scavenge");

            // 3. Exact transfer, mag-cap clamping, 8-mag spare cap, and zero infinite-ammo exploit
            var taken = new List<int>();
            var donorSpares = new List<int> { 45, 0, 28, 30 };
            var plan = AmmoScavengeModel.PlanTransfer(
                ak74, rpk74, receiverMagCap: 30, receiverCurrentSpareCount: 6, receiverBoxMagazine: true,
                donorLoadedRounds: 40, donorSpareMags: donorSpares, outAddedMags: taken);
            Assert(plan.CanScavenge, "Receiver with 6/8 mags must be able to scavenge 2 mags");
            Assert(plan.MagazinesAdded == 2 && taken.Count == 2, $"Expected 2 mags capped at 8 total, got {plan.MagazinesAdded}");
            Assert(taken[0] == 30 && taken[1] == 28, $"Expected [30, 28] clamped to AK-74 cap, got [{taken[0]}, {taken[1]}]");
            Assert(plan.DonorSpareRemoved == 2 && plan.DonorRemainingRounds == 40, "Loaded donor rounds remain untouched when slots filled by spares");

            // 4. Full receiver (8/8 spare mags) cannot hoard more
            var fullPlan = AmmoScavengeModel.PlanTransfer(
                ak74, aks74u, receiverMagCap: 30, receiverCurrentSpareCount: 8, receiverBoxMagazine: true,
                donorLoadedRounds: 30, donorSpareMags: new List<int> { 30 }, outAddedMags: taken);
            Assert(!fullPlan.CanScavenge && fullPlan.TotalRoundsTaken == 0, "8/8 spare mags cap must block hoarding");

            // 5. Stripping loaded mag from donor with empty spares leaves donor at 0 (no repeat exploit)
            var stripLoaded = AmmoScavengeModel.PlanTransfer(
                ak74, aks74u, receiverMagCap: 30, receiverCurrentSpareCount: 2, receiverBoxMagazine: true,
                donorLoadedRounds: 24, donorSpareMags: new List<int> { 0 }, outAddedMags: taken);
            Assert(stripLoaded.CanScavenge && stripLoaded.TotalRoundsTaken == 24 && stripLoaded.DonorRemainingRounds == 0,
                "Loaded rounds must be stripped cleanly and leave donor at 0");
            var secondTry = AmmoScavengeModel.PlanTransfer(
                ak74, aks74u, receiverMagCap: 30, receiverCurrentSpareCount: 3, receiverBoxMagazine: true,
                donorLoadedRounds: stripLoaded.DonorRemainingRounds, donorSpareMags: new List<int> { 0 }, outAddedMags: taken);
            Assert(!secondTry.CanScavenge, "Already drained donor gun must yield 0 rounds on repeat");
        }

        private static void TestFlashbangModelIdea011()
        {
            // 1. Solid wall (LOS == false) strictly protects soldier even at 1.5m
            var behindWall = GrenadeDisciplineModel.EvaluateFlashbangImpact(1.5f, 1.0f, hasLineOfSight: false);
            Assert(!behindWall.Affected && behindWall.BlindDurationSec == 0f && !behindWall.TriggerHandShield,
                "Solid wall must completely block flashbang");

            // 2. Outside 10.5m radius or invalid/NaN distance -> unaffected
            var tooFar = GrenadeDisciplineModel.EvaluateFlashbangImpact(10.6f, 1.0f, hasLineOfSight: true);
            var nanDist = GrenadeDisciplineModel.EvaluateFlashbangImpact(float.NaN, 1.0f, hasLineOfSight: true);
            var negDist = GrenadeDisciplineModel.EvaluateFlashbangImpact(-1.0f, 1.0f, hasLineOfSight: true);
            Assert(!tooFar.Affected && !nanDist.Affected && !negDist.Affected,
                "Out-of-range, NaN or negative distance must return unaffected");

            // 3. Direct close look vs turned away vs edge of room
            var directClose = GrenadeDisciplineModel.EvaluateFlashbangImpact(2.0f, 0.95f, hasLineOfSight: true);
            var turnedAway = GrenadeDisciplineModel.EvaluateFlashbangImpact(2.0f, -0.85f, hasLineOfSight: true);
            var farLooking = GrenadeDisciplineModel.EvaluateFlashbangImpact(9.0f, 0.90f, hasLineOfSight: true);
            Assert(directClose.Affected && directClose.TriggerHandShield, "Close direct flash must blind and trigger eye-shielding");
            Assert(directClose.BlindDurationSec > turnedAway.BlindDurationSec && directClose.AimPenaltyDeg > turnedAway.AimPenaltyDeg,
                "Looking directly into flash must blind longer & degrade aim more than turning away");
            Assert(directClose.BlindDurationSec > farLooking.BlindDurationSec,
                "Closer flash must blind longer than far flash");
            Assert(directClose.BlindDurationSec >= 1.6f && directClose.BlindDurationSec <= 5.0f,
                $"Blind duration must stay within [1.6..5.0]s, got {directClose.BlindDurationSec}");
            Assert(directClose.AimPenaltyDeg >= 4.0f && directClose.AimPenaltyDeg <= 11.5f,
                $"Aim penalty must stay within [4..11.5] deg, got {directClose.AimPenaltyDeg}");

            // 4. NaN lookDot falls back cleanly without producing NaN outputs
            var nanLook = GrenadeDisciplineModel.EvaluateFlashbangImpact(3.0f, float.NaN, hasLineOfSight: true);
            Assert(nanLook.Affected && !float.IsNaN(nanLook.BlindDurationSec) && !float.IsNaN(nanLook.PlayerFlashAlpha),
                "NaN lookDot must never corrupt flashbang outputs");
        }

        private static void TestAnatomyTissueAndPenetrationCollateral()
        {
            // 1. Tissue property hierarchy: bone costs/deflects/transfers more than soft flesh; major vessels spray hardest
            TissueSpec flesh = AnatomyTissueModel.ForKind(TissueKind.SoftFlesh);
            TissueSpec bone = AnatomyTissueModel.ForKind(TissueKind.CorticalBone);
            TissueSpec skull = AnatomyTissueModel.ForKind(TissueKind.SkullBone);
            TissueSpec aorta = AnatomyTissueModel.ForOrgan(AnatomicalOrgan.Aorta);
            TissueSpec carotid = AnatomyTissueModel.ForOrgan(AnatomicalOrgan.CarotidArtery);
            Assert(bone.PenetrationCost > flesh.PenetrationCost && bone.ImpulseMultiplier > flesh.ImpulseMultiplier && bone.BoneDeflectionMaxDeg > 5f,
                "Cortical bone must have higher penetrationCost, impulseMultiplier, and deflection than soft flesh");
            Assert(skull.BoneDeflectionMaxDeg > bone.BoneDeflectionMaxDeg, "Skull must have stronger curved deflection than flat bone");
            Assert(aorta.Bleed.IsArterial && aorta.Bleed.WallSplatterMultiplier >= 2.0f && carotid.Bleed.WallSplatterMultiplier >= 2.0f,
                "Major arterial vessels must carry >= 2.0x wall splatter profile");

            // 2. Initial penetration power ordering across calibers & pellets
            float p9mm = BallisticPenetrationModel.ComputeInitialPenetrationPower(0.008f, 360f, false, false);
            float p545 = BallisticPenetrationModel.ComputeInitialPenetrationPower(0.0038f, 880f, false, false);
            float p762r = BallisticPenetrationModel.ComputeInitialPenetrationPower(0.0096f, 830f, false, false);
            float p50bmg = BallisticPenetrationModel.ComputeInitialPenetrationPower(0.043f, 890f, false, false);
            float pellet = BallisticPenetrationModel.ComputeInitialPenetrationPower(0.0035f, 390f, false, true);
            Assert(pellet < p9mm && p9mm < p545 && p545 < p762r && p762r < p50bmg,
                $"Expected penetration power hierarchy pellet({pellet:0.00}) < 9mm({p9mm:0.00}) < 5.45({p545:0.00}) < 7.62R({p762r:0.00}) < .50({p50bmg:0.00})");

            // 3. Rifle 5.45/7.62R pierces target #1 and retains enough power to pierce target #2 (collateral!)
            TissueSpec chestSoft = AnatomyTissueModel.ForRegionBase(AnatomicalRegion.Chest);
            var hit1 = BallisticPenetrationModel.EvaluateTissuePass(new PenetrationStepInput
            {
                RemainingPower = p762r,
                IncomingSpeedMps = 830f,
                IncomingEnergy = 3.30f,
                Direction = new SimVec3(0f, 0f, 1f),
                HitNormal = new SimVec3(0.45f, 0f, -0.89f),
                Tissue = bone, // Passes through bone too!
                ThicknessScale = 1.0f,
                Seed01 = 0.75f
            });
            Assert(hit1.BulletExited && !hit1.BulletStopped, "7.62x54R must exit target #1 for collateral");
            Assert(hit1.DeflectedByBone && hit1.DeflectionDeg >= 1.5f && hit1.DeflectionDeg <= bone.BoneDeflectionMaxDeg,
                $"Bone pass must deflect bullet within [1.5..{bone.BoneDeflectionMaxDeg}] deg, got {hit1.DeflectionDeg}");
            Assert(hit1.EnergyLost > 0.1f && hit1.EnergyLost < 3.30f, "Exiting bullet must only dump partial lost energy");

            // Target #2 (collateral hit using remaining power/speed/energy & deflected exit direction!)
            var hit2 = BallisticPenetrationModel.EvaluateTissuePass(new PenetrationStepInput
            {
                RemainingPower = hit1.RemainingPower,
                IncomingSpeedMps = hit1.RemainingSpeedMps,
                IncomingEnergy = hit1.RemainingEnergy,
                Direction = hit1.ExitDirection,
                HitNormal = new SimVec3(0f, 0f, -1f),
                Tissue = chestSoft,
                ThicknessScale = 1.0f,
                Seed01 = 0.5f
            });
            Assert(hit2.BulletExited && hit2.RemainingSpeedMps >= BallisticPenetrationModel.MinExitSpeedMps,
                "7.62x54R must be capable of piercing collateral target #2 cleanly");

            // 4. Low-power buckshot pellet stops inside target #1 and dumps 100% energy
            var pelletStop = BallisticPenetrationModel.EvaluateTissuePass(new PenetrationStepInput
            {
                RemainingPower = pellet,
                IncomingSpeedMps = 390f,
                IncomingEnergy = 0.45f,
                Direction = new SimVec3(0f, 0f, 1f),
                HitNormal = new SimVec3(0f, 0f, -1f),
                Tissue = chestSoft,
                ThicknessScale = 1.0f,
                Seed01 = 0.5f
            });
            Assert(pelletStop.BulletStopped && !pelletStop.BulletExited && Math.Abs(pelletStop.EnergyLost - 0.45f) < 1e-4f,
                "Stopped pellet must dump 100% of remaining energy into the body");

            // 5. NaN safety
            var nanRes = BallisticPenetrationModel.EvaluateTissuePass(new PenetrationStepInput
            {
                RemainingPower = float.NaN,
                IncomingSpeedMps = float.NaN,
                IncomingEnergy = float.NaN,
                Direction = new SimVec3(0f, 0f, 1f),
                Tissue = bone
            });
            Assert(nanRes.BulletStopped && !float.IsNaN(nanRes.EnergyLost), "NaN inputs must stop safely without NaN outputs");
        }

        private static void TestBackfaceFreeExitAndWallSplatter()
        {
            // 1. Backface-free analytical OBB exit (front Z=-0.12 -> exit Z=+0.12 along +Z)
            bool okBox = BallisticPenetrationModel.TryComputeLocalBoxExit(
                new SimVec3(0f, 0f, -0.12f), new SimVec3(0f, 0f, 1f),
                new SimVec3(0f, 0f, 0f), new SimVec3(0.16f, 0.22f, 0.12f),
                out SimVec3 exitB, out SimVec3 nrmB, out float chordB);
            Assert(okBox && Math.Abs(exitB.Z - 0.12f) < 0.01f && nrmB.Z > 0.9f && chordB > 0.20f,
                $"Analytical OBB exit failed: z={exitB.Z:0.000}, nz={nrmB.Z:0.00}, chord={chordB:0.000}");

            // 2. Backface-free analytical Sphere exit
            bool okSph = BallisticPenetrationModel.TryComputeLocalSphereExit(
                new SimVec3(0f, 0f, -0.09f), new SimVec3(0f, 0f, 1f),
                new SimVec3(0f, 0f, 0f), 0.09f,
                out SimVec3 exitS, out SimVec3 nrmS, out float chordS);
            Assert(okSph && exitS.Z > 0.08f && nrmS.Z > 0.9f && chordS > 0.16f,
                $"Analytical Sphere exit failed: z={exitS.Z:0.000}, chord={chordS:0.000}");

            // 3. Wall blood splatter ray strictly within [1.5 .. 3.0] m, scales with vessel + oblique angle
            BleedProfile softBleed = AnatomyTissueModel.ForKind(TissueKind.SoftFlesh).Bleed;
            BleedProfile vesselBleed = AnatomyTissueModel.ForOrgan(AnatomicalOrgan.CarotidArtery).Bleed;

            var softPerp = BallisticPenetrationModel.EvaluateWallSplatter(1.0f, 1.2f, 1.0f, in softBleed, hitMajorVessel: false);
            var softGrazing = BallisticPenetrationModel.EvaluateWallSplatter(1.0f, 1.2f, 0.40f, in softBleed, hitMajorVessel: false);
            var vesselSpray = BallisticPenetrationModel.EvaluateWallSplatter(1.8f, 1.2f, 0.95f, in vesselBleed, hitMajorVessel: true);

            Assert(softPerp.MaxRayDistanceM >= 1.5f && softPerp.MaxRayDistanceM <= 3.0f,
                $"Soft splatter ray must stay in [1.5..3.0]m, got {softPerp.MaxRayDistanceM}");
            Assert(vesselSpray.MaxRayDistanceM >= 2.4f && vesselSpray.MaxRayDistanceM <= 3.0f,
                $"Major vessel splatter ray must reach [2.4..3.0]m, got {vesselSpray.MaxRayDistanceM}");
            Assert(softGrazing.TangentStretch > 2.0f && Math.Abs(softPerp.TangentStretch - 1.0f) < 1e-4f,
                $"Oblique wall hit must elongate splatter along tangent, got {softGrazing.TangentStretch:0.00}");
            Assert(vesselSpray.ArterialBrightRed && vesselSpray.BaseSizeM > softPerp.BaseSizeM * 1.25f,
                "Major vessel exit must spawn brighter arterial and larger wall splatter");

            // 4. Physical flight delay, parabolic gravity drop, vertical wall gravity drips & drying curve
            var farWall = BallisticPenetrationModel.EvaluateWallSplatter(1.8f, 2.4f, 0.95f, in vesselBleed, hitMajorVessel: true);
            Assert(vesselSpray.FlightDelaySec > 0.01f && farWall.FlightDelaySec > vesselSpray.FlightDelaySec,
                "Farther wall must have longer droplet flight delay");
            Assert(farWall.GravityDropM > vesselSpray.GravityDropM && farWall.GravityDropM <= 0.34f,
                "Farther wall splatter must drop slightly lower under gravity");
            Assert(vesselSpray.DripCount >= 2 && vesselSpray.DripMaxLengthM > softPerp.DripMaxLengthM,
                "Arterial vessel hit must produce >= 2 longer vertical gravity drips");
            float dEarly = BallisticPenetrationModel.EvaluateDripRunoffProgress01(1.0f, 5.0f);
            float dLate = BallisticPenetrationModel.EvaluateDripRunoffProgress01(4.0f, 5.0f);
            float dEnd = BallisticPenetrationModel.EvaluateDripRunoffProgress01(5.0f, 5.0f);
            Assert(dEarly > 0.30f && dLate > dEarly && Math.Abs(dEnd - 1.0f) < 1e-4f,
                "Viscous gravity drip must flow fastest initially and settle cleanly at 1.0");
            float dryFresh = BallisticPenetrationModel.EvaluateBloodDrying01(0f);
            float dryMid = BallisticPenetrationModel.EvaluateBloodDrying01(14f);
            float dryOld = BallisticPenetrationModel.EvaluateBloodDrying01(35f);
            Assert(dryFresh == 0f && dryMid > 0.45f && dryMid < 0.55f && dryOld == 1f,
                "Blood drying curve must smoothly oxidize from 0 to 1 over ~28s");
        }

        private static void TestBallisticImpulseAndLocalFlinch()
        {
            // 1. Stopped bullet delivers STRICTLY MORE impulse (100% transfer) than through-and-through exit!
            var stopped = BallisticHitReactionModel.EvaluateImpactAndFlinch(
                AnatomicalRegion.Chest, incomingEnergy: 2.0f, energyLost: 2.0f, tissueImpulseMultiplier: 1.0f, bulletStopped: true, targetAlive: true);
            var exited = BallisticHitReactionModel.EvaluateImpactAndFlinch(
                AnatomicalRegion.Chest, incomingEnergy: 2.0f, energyLost: 0.70f, tissueImpulseMultiplier: 1.0f, bulletStopped: false, targetAlive: true);
            Assert(Math.Abs(stopped.EnergyTransferRatio - 1.0f) < 1e-4f && exited.EnergyTransferRatio < 0.50f,
                "Stopped bullet must transfer 100%, exiting bullet only lost fraction");
            Assert(stopped.LinearImpulseNs > exited.LinearImpulseNs * 1.25f,
                $"Stopped impulse ({stopped.LinearImpulseNs:0.0}) must substantially exceed exiting impulse ({exited.LinearImpulseNs:0.0})");

            // 2. Bone tissue multiplier increases kinetic impulse over soft flesh
            var boneHit = BallisticHitReactionModel.EvaluateImpactAndFlinch(
                AnatomicalRegion.Thigh, 2.0f, 1.1f, AnatomyTissueModel.ForKind(TissueKind.CorticalBone).ImpulseMultiplier, false, true);
            var fleshHit = BallisticHitReactionModel.EvaluateImpactAndFlinch(
                AnatomicalRegion.Thigh, 2.0f, 1.1f, AnatomyTissueModel.ForKind(TissueKind.SoftFlesh).ImpulseMultiplier, false, true);
            Assert(boneHit.LinearImpulseNs > fleshHit.LinearImpulseNs, "Bone impact must transfer more impulse than soft flesh");

            // 3. Live local flinch is strictly angle-bounded per region and disabled on dead targets
            var liveHead = BallisticHitReactionModel.EvaluateImpactAndFlinch(AnatomicalRegion.Head, 5.0f, 5.0f, 1.48f, true, targetAlive: true);
            var deadHead = BallisticHitReactionModel.EvaluateImpactAndFlinch(AnatomicalRegion.Head, 5.0f, 5.0f, 1.48f, true, targetAlive: false);
            Assert(liveHead.ApplyLocalFlinch && liveHead.FlinchTargetAngleDeg <= 18.0f && liveHead.FlinchDurationSec <= 0.36f,
                $"Live head flinch must stay capped <=18 deg, got {liveHead.FlinchTargetAngleDeg}");
            Assert(!deadHead.ApplyLocalFlinch && deadHead.LinearImpulseNs > liveHead.LinearImpulseNs,
                "Dead target must not trigger live spring flinch and should receive unattenuated ragdoll impulse");
        }

        private static void TestExpandedAnatomyVesselsAndJoints()
        {
            // 1. Verify all 5 new vessels in AnatomyTissueModel (arterial vs venous bleeding + wall splatter)
            TissueSpec subclavian = AnatomyTissueModel.ForOrgan(AnatomicalOrgan.SubclavianArtery);
            TissueSpec iliac = AnatomyTissueModel.ForOrgan(AnatomicalOrgan.IliacArtery);
            TissueSpec popliteal = AnatomyTissueModel.ForOrgan(AnatomicalOrgan.PoplitealArtery);
            TissueSpec radial = AnatomyTissueModel.ForOrgan(AnatomicalOrgan.RadialArtery);
            TissueSpec venaCava = AnatomyTissueModel.ForOrgan(AnatomicalOrgan.VenaCava);
            Assert(subclavian.Kind == TissueKind.MajorVessel && subclavian.Bleed.IsArterial && subclavian.Bleed.BaseRateMlPerSec >= 45f,
                "SubclavianArtery must be high-pressure arterial MajorVessel");
            Assert(iliac.Kind == TissueKind.MajorVessel && iliac.Bleed.IsArterial && iliac.Bleed.BaseRateMlPerSec >= 50f,
                "IliacArtery must be catastrophic arterial MajorVessel");
            Assert(popliteal.Kind == TissueKind.MajorVessel && popliteal.Bleed.IsArterial && popliteal.Bleed.BaseRateMlPerSec >= 32f,
                "PoplitealArtery must be arterial MajorVessel behind knee");
            Assert(radial.Kind == TissueKind.MajorVessel && radial.Bleed.IsArterial && radial.Bleed.BaseRateMlPerSec >= 18f,
                "RadialArtery must be arterial forearm vessel");
            Assert(venaCava.Kind == TissueKind.MajorVessel && !venaCava.Bleed.IsArterial && venaCava.Bleed.IsInternal && venaCava.Bleed.BaseRateMlPerSec >= 48f,
                "VenaCava must be massive internal venous MajorVessel");

            // 2. Verify Elbow/Ankle joints use JointCartilage and Scapula uses CorticalBone
            TissueSpec elbowSpec = AnatomyTissueModel.ForBone(BoneFractureFlags.LeftElbowJoint);
            TissueSpec ankleSpec = AnatomyTissueModel.ForBone(BoneFractureFlags.RightAnkleJoint);
            TissueSpec scapulaSpec = AnatomyTissueModel.ForBone(BoneFractureFlags.Scapula);
            Assert(elbowSpec.Kind == TissueKind.JointCartilage && ankleSpec.Kind == TissueKind.JointCartilage,
                "Elbow and ankle joints must map to JointCartilage");
            Assert(scapulaSpec.Kind == TissueKind.CorticalBone && scapulaSpec.BoneDeflectionMaxDeg >= 10f,
                "Scapula must map to CorticalBone with realistic bone deflection");

            // 3. Verify 3D ray tracing finds new vessels & joints in AnatomyModel
            AnatomicalOrgan chestVessels = AnatomyModel.TraceOrgans(AnatomicalRegion.Chest,
                new SimVec3(-0.10f, 0.135f, -0.10f), new SimVec3(-0.10f, 0.135f, 0.12f));
            Assert((chestVessels & AnatomicalOrgan.SubclavianArtery) != 0, "SubclavianArtery ray trace failed");

            AnatomicalOrgan vcHit = AnatomyModel.TraceOrgans(AnatomicalRegion.Chest,
                new SimVec3(0.024f, -0.04f, -0.14f), new SimVec3(0.024f, -0.04f, 0.12f));
            Assert((vcHit & AnatomicalOrgan.VenaCava) != 0, "VenaCava ray trace failed");

            AnatomicalOrgan iliacHit = AnatomyModel.TraceOrgans(AnatomicalRegion.Pelvis,
                new SimVec3(-0.055f, -0.03f, -0.12f), new SimVec3(-0.055f, -0.03f, 0.12f));
            Assert((iliacHit & AnatomicalOrgan.IliacArtery) != 0, "IliacArtery ray trace failed");

            AnatomicalOrgan popHit = AnatomyModel.TraceOrgans(AnatomicalRegion.Shin,
                new SimVec3(0f, 0.16f, -0.10f), new SimVec3(0f, 0.16f, 0.08f));
            Assert((popHit & AnatomicalOrgan.PoplitealArtery) != 0, "PoplitealArtery ray trace failed");

            AnatomicalOrgan radHit = AnatomyModel.TraceOrgans(AnatomicalRegion.Forearm,
                new SimVec3(0f, -0.02f, -0.06f), new SimVec3(0f, -0.02f, 0.08f));
            Assert((radHit & AnatomicalOrgan.RadialArtery) != 0, "RadialArtery ray trace failed");

            BoneFractureFlags scapBone = AnatomyModel.TraceBones(AnatomicalRegion.Chest,
                new SimVec3(0.105f, 0.065f, -0.15f), new SimVec3(0.105f, 0.065f, -0.04f), sideIndex: 1, impactEnergy: 1.0f);
            Assert((scapBone & BoneFractureFlags.Scapula) != 0, "Scapula bone ray trace failed");

            BoneFractureFlags elbowBone = AnatomyModel.TraceBones(AnatomicalRegion.Forearm,
                new SimVec3(0f, 0.15f, -0.08f), new SimVec3(0f, 0.15f, 0.08f), sideIndex: 0, impactEnergy: 1.0f);
            Assert((elbowBone & BoneFractureFlags.LeftElbowJoint) != 0, "LeftElbowJoint ray trace failed");

            BoneFractureFlags ankleBone = AnatomyModel.TraceBones(AnatomicalRegion.Shin,
                new SimVec3(0f, -0.18f, -0.08f), new SimVec3(0f, -0.18f, 0.08f), sideIndex: 1, impactEnergy: 1.0f);
            Assert((ankleBone & BoneFractureFlags.RightAnkleJoint) != 0, "RightAnkleJoint ray trace failed");

            // 4. Verify clinical consequences in ApplyOrganDamage
            var anat = new AnatomyModel();
            var iliacOut = anat.ApplyOrganDamage(AnatomicalOrgan.IliacArtery, 1.5f);
            Assert(iliacOut.ImmediateCollapse && iliacOut.ExtraInternalBleedMlPerSec > 45f,
                "IliacArtery hit must cause immediate collapse and massive hemorrhage");

            var elbowOut = anat.ApplyOrganDamage(AnatomicalOrgan.None, 1.2f, BoneFractureFlags.RightElbowJoint);
            Assert(elbowOut.DropWeapon && anat.RightArmBroken && elbowOut.BoneShatteredNow,
                "RightElbowJoint fracture must mark RightArmBroken and drop weapon");

            var ankleOut = anat.ApplyOrganDamage(AnatomicalOrgan.None, 1.2f, BoneFractureFlags.LeftAnkleJoint);
            Assert(ankleOut.ImmediateCollapse && anat.LeftLegOrKneeBroken,
                "LeftAnkleJoint fracture must collapse soldier and mark LeftLegOrKneeBroken");
        }

        private static void TestBallisticDismembermentAndStumpPulse()
        {
            // 1. .50 BMG single shot severs half-leg (Shin), forearm, thigh, and head cleanly
            var bmgShin = DismembermentModel.EvaluateBallisticDismemberment(
                AnatomicalRegion.Shin, impactEnergy: 8.5f, cumulativeHitsOnLimb: 1, boneShattered: true, alreadyDead: false, rng01: 0.10f);
            Assert(bmgShin.ShouldSever && bmgShin.ThrowSpeed >= 2.0f && bmgShin.ArterialBleedRate >= 30f,
                "50 BMG hit on Shin must sever half-leg with arterial bleed and launch speed");

            var bmgHead = DismembermentModel.EvaluateBallisticDismemberment(
                AnatomicalRegion.Head, impactEnergy: 8.5f, cumulativeHitsOnLimb: 1, boneShattered: true, alreadyDead: false, rng01: 0.10f);
            Assert(bmgHead.ShouldSever && bmgHead.ArterialBleedRate >= 70f,
                "50 BMG direct head hit must be capable of ballistic head dismemberment");

            // 2. Concentrated rifle fire on Shin (half-leg): 1st/2nd hits do NOT sever, 3rd+ shattered bone hit severs!
            var rifleHit1 = DismembermentModel.EvaluateBallisticDismemberment(
                AnatomicalRegion.Shin, impactEnergy: 1.45f, cumulativeHitsOnLimb: 1, boneShattered: true, alreadyDead: false, rng01: 0.01f);
            var rifleHit2 = DismembermentModel.EvaluateBallisticDismemberment(
                AnatomicalRegion.Shin, impactEnergy: 1.45f, cumulativeHitsOnLimb: 2, boneShattered: true, alreadyDead: false, rng01: 0.01f);
            var rifleHit3NoBone = DismembermentModel.EvaluateBallisticDismemberment(
                AnatomicalRegion.Shin, impactEnergy: 1.45f, cumulativeHitsOnLimb: 3, boneShattered: false, alreadyDead: false, rng01: 0.01f);
            var rifleHit3Bone = DismembermentModel.EvaluateBallisticDismemberment(
                AnatomicalRegion.Shin, impactEnergy: 1.45f, cumulativeHitsOnLimb: 3, boneShattered: true, alreadyDead: false, rng01: 0.05f);
            var rifleHit7Bone = DismembermentModel.EvaluateBallisticDismemberment(
                AnatomicalRegion.Shin, impactEnergy: 1.80f, cumulativeHitsOnLimb: 7, boneShattered: true, alreadyDead: false, rng01: 0.05f);
            Assert(!rifleHit1.ShouldSever && !rifleHit2.ShouldSever && !rifleHit3NoBone.ShouldSever && !rifleHit3Bone.ShouldSever && rifleHit7Bone.ShouldSever,
                "Concentrated 5.45/7.62 hits on Shin must NOT sever on 3 hits, and must require >=7 hits with shattered bone before tearing half-leg off");

            // 3. Chest & Pelvis are strictly protected + NaN safety
            var chestAttempt = DismembermentModel.EvaluateBallisticDismemberment(
                AnatomicalRegion.Chest, impactEnergy: 50f, cumulativeHitsOnLimb: 10, boneShattered: true, alreadyDead: false, rng01: 0f);
            var pelvisAttempt = DismembermentModel.EvaluateBallisticDismemberment(
                AnatomicalRegion.Pelvis, impactEnergy: 50f, cumulativeHitsOnLimb: 10, boneShattered: true, alreadyDead: false, rng01: 0f);
            var nanAttempt = DismembermentModel.EvaluateBallisticDismemberment(
                AnatomicalRegion.Shin, impactEnergy: float.NaN, cumulativeHitsOnLimb: 5, boneShattered: true, alreadyDead: false, rng01: float.NaN);
            Assert(!chestAttempt.ShouldSever && !pelvisAttempt.ShouldSever && !nanAttempt.ShouldSever,
                "Chest, Pelvis, and NaN inputs must never dismember");

            // 4. Live systolic arterial pulse from amputated stump: beats while alive, drops with blood loss, 0 on death or tourniquet!
            // Systolic peak around cycle = 0.14 => timeSec = 0.14 / 1.92 ~= 0.073s
            float peakFull = DismembermentModel.EvaluateStumpArterialPulse(0.073f, remainingBlood01: 0.95f, tourniquetApplied: false, isDead: false);
            float peakLowBlood = DismembermentModel.EvaluateStumpArterialPulse(0.073f, remainingBlood01: 0.35f, tourniquetApplied: false, isDead: false);
            float diastolic = DismembermentModel.EvaluateStumpArterialPulse(0.32f, remainingBlood01: 0.95f, tourniquetApplied: false, isDead: false);
            float withTourniquet = DismembermentModel.EvaluateStumpArterialPulse(0.073f, remainingBlood01: 0.95f, tourniquetApplied: true, isDead: false);
            float whenDead = DismembermentModel.EvaluateStumpArterialPulse(0.073f, remainingBlood01: 0.95f, tourniquetApplied: false, isDead: true);
            float bledOut = DismembermentModel.EvaluateStumpArterialPulse(0.073f, remainingBlood01: 0.10f, tourniquetApplied: false, isDead: false);

            Assert(peakFull > 0.75f && peakLowBlood > 0.25f && peakLowBlood < peakFull,
                $"Stump systolic pulse must peak strong and weaken with blood loss (full={peakFull:0.00}, low={peakLowBlood:0.00})");
            Assert(diastolic < peakFull * 0.25f,
                $"Diastolic trough ({diastolic:0.00}) must be far lower than systolic jet peak ({peakFull:0.00})");
            Assert(withTourniquet == 0f && whenDead == 0f && bledOut == 0f,
                "Stump arterial jets must stop completely (0) on tourniquet, death, or exsanguination");
        }

        private static void TestAshfrontKneeBucklePoolsAndFootprints()
        {
            // 1. Standing CNS & Thoracic deaths produce weighted knee-buckle crouch-fold kinematics; prone/low does NOT
            var standCns = DeathPhysicsModel.EvaluateKneeBuckleKinematics(DeathProfileKind.InstantCnsCollapse, hitDirForwardDot: 0.1f, pelvisHeightAboveFeetM: 0.92f);
            var standBackShot = DeathPhysicsModel.EvaluateKneeBuckleKinematics(DeathProfileKind.ThoracicAgonyCrumple, hitDirForwardDot: 0.85f, pelvisHeightAboveFeetM: 0.92f);
            var standFrontShot = DeathPhysicsModel.EvaluateKneeBuckleKinematics(DeathProfileKind.ThoracicAgonyCrumple, hitDirForwardDot: -0.85f, pelvisHeightAboveFeetM: 0.92f);
            var alreadyProne = DeathPhysicsModel.EvaluateKneeBuckleKinematics(DeathProfileKind.InstantCnsCollapse, hitDirForwardDot: 0f, pelvisHeightAboveFeetM: 0.25f);
            var nanHeight = DeathPhysicsModel.EvaluateKneeBuckleKinematics(DeathProfileKind.InstantCnsCollapse, float.NaN, float.NaN);

            Assert(standCns.ApplyBuckle && standCns.PelvisDropSpeed >= 0.70f && standCns.KneeForwardPop >= 0.85f,
                $"Standing CNS death must trigger strong knee-buckle & pelvis drop (drop={standCns.PelvisDropSpeed:0.00}, knee={standCns.KneeForwardPop:0.00})");
            Assert(standBackShot.ChestForwardFold > standFrontShot.ChestForwardFold * 1.4f,
                "Shot from behind must drive deeper forward chest fold than frontal shot");
            Assert(!alreadyProne.ApplyBuckle && !nanHeight.ApplyBuckle,
                "Prone/low or NaN pelvis height must cleanly skip standing knee-buckle");

            // 2. Expanding death blood pool smoothly grows from startDiameterM to maxDiameterM
            float p0 = BallisticPenetrationModel.EvaluateDeathPoolDiameterM(0f, 8f, 0.18f, 0.84f);
            float pEarly = BallisticPenetrationModel.EvaluateDeathPoolDiameterM(2f, 8f, 0.18f, 0.84f);
            float pMid = BallisticPenetrationModel.EvaluateDeathPoolDiameterM(5f, 8f, 0.18f, 0.84f);
            float pEnd = BallisticPenetrationModel.EvaluateDeathPoolDiameterM(8f, 8f, 0.18f, 0.84f);
            float pNan = BallisticPenetrationModel.EvaluateDeathPoolDiameterM(float.NaN, 8f, 0.18f, 0.84f);
            Assert(Math.Abs(p0 - 0.18f) < 1e-4f && pEarly > 0.40f && pMid > pEarly && Math.Abs(pEnd - 0.84f) < 1e-4f && Math.Abs(pNan - 0.18f) < 1e-4f,
                $"Death blood pool expansion invalid: p0={p0:0.00}, p2={pEarly:0.00}, p5={pMid:0.00}, p8={pEnd:0.00}");

            // 3. Bloody boot footprints fade monotonically across 5 steps and zero out past maxSteps
            float fp0 = BallisticPenetrationModel.EvaluateFootprintAlpha(0, 5, 0.80f);
            float fp2 = BallisticPenetrationModel.EvaluateFootprintAlpha(2, 5, 0.80f);
            float fp4 = BallisticPenetrationModel.EvaluateFootprintAlpha(4, 5, 0.80f);
            float fpOut = BallisticPenetrationModel.EvaluateFootprintAlpha(5, 5, 0.80f);
            Assert(fp0 > 0.75f && fp2 < fp0 && fp4 > 0.10f && fp4 < fp2 && fpOut == 0f,
                $"Bloody footprint alpha curve invalid: {fp0:0.00} -> {fp2:0.00} -> {fp4:0.00} -> {fpOut:0.00}");
        }

        private static void TestSurrenderOverhaulHesitationDominoAndCrossfire()
        {
            // 1. Flashbang / domino surrender / repeated Y shout realistically breaks borderline soldiers!
            var baseInput = new SurrenderInput
            {
                Morale = 36f, Suppression = 0.25f, NearbyArmedAllies = 1, NearbyVisibleEnemies = 1,
                NearestEnemyDist = 14f, DirectDemandShouted = true, AimedAtByEnemy = true,
                MatchElapsedSec = 25f, Archetype = BotArchetype.Disciplined
            };
            var firstEval = PrisonerModel.EvaluateSurrender(in baseInput);
            Assert(!firstEval.ShouldSurrender && PrisonerModel.ShouldEnterSurrenderHesitation(in baseInput, in firstEval),
                $"Borderline disciplined soldier under Y demand should hesitate first (score={firstEval.SurrenderScore:0.00})");

            var flashedInput = baseInput;
            flashedInput.IsFlashedOrConcussed = true;
            Assert(PrisonerModel.EvaluateSurrender(in flashedInput).ShouldSurrender,
                "Flashed/concussed soldier under close Y demand must surrender immediately");

            var dominoInput = baseInput;
            dominoInput.NearbySurrenderedAllies = 2;
            dominoInput.DirectDemandCount = 2;
            Assert(PrisonerModel.EvaluateSurrender(in dominoInput).ShouldSurrender,
                "Domino surrendered allies + 2nd Y demand must break borderline soldier into surrender");

            // 2. Hesitation resolution: holds briefly, breaks on 2nd demand, bold archetype can snap-fire if unguarded!
            var holdEarly = PrisonerModel.EvaluateHesitationOutcome(BotArchetype.Disciplined, 0.40f, 32f, 0.3f, demandCount: 1, aimedAtClose: true, isFlashed: false, unarmedOrDry: false, rng01: 0.5f);
            var secondShout = PrisonerModel.EvaluateHesitationOutcome(BotArchetype.Disciplined, 0.45f, 32f, 0.3f, demandCount: 2, aimedAtClose: true, isFlashed: false, unarmedOrDry: false, rng01: 0.9f);
            var snapBack = PrisonerModel.EvaluateHesitationOutcome(BotArchetype.Aggressive, 2.30f, 45f, 0.1f, demandCount: 1, aimedAtClose: false, isFlashed: false, unarmedOrDry: false, rng01: 0.95f);
            Assert(holdEarly.Action == HesitationAction.KeepHesitating && secondShout.Action == HesitationAction.ComplySurrender && snapBack.Action == HesitationAction.DesperateSnapFire,
                $"Hesitation transitions invalid: early={holdEarly.Action}, 2nd={secondShout.Action}, snap={snapBack.Action}");

            // 3. Prisoner postures: drop weapon -> auto-kneel when captor close -> duck prone under crossfire -> limp on escort!
            var dropPhase = PrisonerModel.EvaluatePrisonerPosture(PrisonerCommand.None, 0.1f, false, timeSinceSurrender: 0.25f, captorDist: 6f, legInjured: false, armBroken: false, PerfidyState.None);
            var autoKneel = PrisonerModel.EvaluatePrisonerPosture(PrisonerCommand.None, 0.1f, false, timeSinceSurrender: 3.5f, captorDist: 5f, legInjured: false, armBroken: false, PerfidyState.None);
            var crossfire = PrisonerModel.EvaluatePrisonerPosture(PrisonerCommand.HoldHere, 0.78f, true, timeSinceSurrender: 4.0f, captorDist: 8f, legInjured: false, armBroken: false, PerfidyState.None);
            var limpEscort = PrisonerModel.EvaluatePrisonerPosture(PrisonerCommand.FollowEscort, 0.1f, false, timeSinceSurrender: 5.0f, captorDist: 6f, legInjured: true, armBroken: false, PerfidyState.None);
            var healthyEscort = PrisonerModel.EvaluatePrisonerPosture(PrisonerCommand.FollowEscort, 0.1f, false, timeSinceSurrender: 5.0f, captorDist: 6f, legInjured: false, armBroken: false, PerfidyState.None);
            Assert(dropPhase.Phase == SurrenderPhase.DroppingWeapon && dropPhase.HandsUp, "First 0.65s must be DroppingWeapon hands-up");
            Assert(autoKneel.Phase == SurrenderPhase.KneelingCompliant && autoKneel.Kneel && autoKneel.HandsBehindHead, "Waiting captive near captor must naturally kneel with hands behind head");
            Assert(crossfire.Phase == SurrenderPhase.DuckingCrossfire && crossfire.Prone, "Captive under heavy crossfire/blast must drop prone instead of standing stiffly");
            Assert(limpEscort.SpeedMult < healthyEscort.SpeedMult * 0.70f, "Leg-injured captive must visibly limp slower under escort");

            // 4. Kneeling & prone commands significantly impede fake-surrender ambush!
            var standAmbush = new PerfidyAmbushInput
            {
                FakeDurationSec = 2.4f, CaptorDist = 8f, CaptorAimAngleAwayDeg = 60f, CaptorAlive = true,
                HasConcealedWeapon = true, CurrentPosture = PrisonerCommand.HoldHere
            };
            var proneAmbush = standAmbush;
            proneAmbush.CurrentPosture = PrisonerCommand.LieProne;
            Assert(PrisonerModel.ShouldTriggerFakeSurrenderAmbush(in standAmbush) && !PrisonerModel.ShouldTriggerFakeSurrenderAmbush(in proneAmbush),
                "Prone posture must prevent premature fake-surrender ambush that succeeds while standing");

            // 5. Anti-mid-firefight sudden surrender + 2.6..3.8s combat-momentum POW execution grace + personal % + instant ally rescue!
            var midFight = new SurrenderInput
            {
                Morale = 5f, Suppression = 0.9f, InjurySeverity = 0.6f, NearbyArmedAllies = 0,
                NearbyVisibleEnemies = 3, NearestEnemyDist = 8f, DirectDemandShouted = false,
                AimedAtByEnemy = true, MatchElapsedSec = 40f, Archetype = BotArchetype.Coward,
                InActiveFirefight = true
            };
            Assert(!PrisonerModel.EvaluateSurrender(in midFight).ShouldSurrender,
                "Armed soldier must NOT suddenly surrender mid-gunfight while actively being shot at");
            Assert(!PrisonerModel.CountsAsPowExecution(true, PerfidyState.None, secondsSinceSurrender: 0.5f, wasInActiveFirefight: true)
                && !PrisonerModel.CountsAsPowExecution(true, PerfidyState.None, secondsSinceSurrender: 3.0f, wasInActiveFirefight: true)
                && PrisonerModel.CountsAsPowExecution(true, PerfidyState.None, secondsSinceSurrender: 4.2f, wasInActiveFirefight: true),
                "Combat-momentum grace window must prevent unfair 'killed POW' flag during active gunfire");

            float pCoward = PrisonerModel.ComputePersonalSurrenderChance(new BotTraits { Archetype = BotArchetype.Coward, Courage = 0.2f, SelfPreservation = 0.9f, BaseTrust = 0.8f });
            float pStoic = PrisonerModel.ComputePersonalSurrenderChance(new BotTraits { Archetype = BotArchetype.Stoic, Courage = 0.85f, SelfPreservation = 0.3f, BaseTrust = 0.35f });
            Assert(pCoward > pStoic * 1.6f, $"Personal surrender willingness must vary widely per personality ({pCoward:0.00} vs {pStoic:0.00})");

            // Even Coward drops hands immediately when allies win the sector & captor is dead!
            var sectorWon = PrisonerModel.EvaluatePrisonerLiberation(new PrisonerLiberationInput
            {
                Archetype = BotArchetype.Coward,
                CaptorAlive = false,
                ActiveGuardsWithin10mWithLos = 0,
                CloseEnemiesWithin16m = 0,
                NearbyArmedAlliesWithin24m = 2,
                UnguardedSeconds = 0.45f,
                RecentlySurrenderedWithoutCaptor = true
            });
            Assert(sectorWon.ShouldLiberate && sectorWon.Reason == "allies_won_sector_liberation",
                $"Captive surrounded by victorious allies must drop hands immediately (got {sectorWon.ShouldLiberate}/{sectorWon.Reason})");
        }

        private static void TestRagdollPhysicsOverhaul()
        {
            var chest = RagdollPhysicsModel.GetSegmentSpec(RagdollSegmentKind.Chest);
            var pelvis = RagdollPhysicsModel.GetSegmentSpec(RagdollSegmentKind.Pelvis);
            var hand = RagdollPhysicsModel.GetSegmentSpec(RagdollSegmentKind.Hand);
            var foot = RagdollPhysicsModel.GetSegmentSpec(RagdollSegmentKind.Foot);

            float totalMass = RagdollPhysicsModel.ComputeTotalBalancedMassKg();
            Assert(totalMass >= 74f && totalMass <= 84f, $"Balanced total body mass must stay realistic (74..84kg), got {totalMass:0.0}kg");
            Assert(chest.MassKg / pelvis.MassKg <= 1.35f, $"Chest/Pelvis ratio must lower CoM (<=1.35), got {chest.MassKg / pelvis.MassKg:0.00}");
            Assert(chest.MassKg / hand.MassKg <= 12.0f, $"Max PhysX mass ratio Chest/Hand must be <=12:1 to prevent jitter, got {chest.MassKg / hand.MassKg:0.0}");
            Assert(foot.MassKg >= 2.0f, $"Foot mass must be >=2.0kg for stable ground anchor, got {foot.MassKg:0.0}");
            Assert(chest.LimitSpring > 100f && chest.LimitDamper > 15f && chest.ProjectionAngle <= 6f,
                "Joints must have compliant limit spring/damper and tight angular projection");

            // Living anti-sway active when standing still & grounded
            var idleSway = RagdollPhysicsModel.EvaluateLivingAntiSway(
                isDead: false, isGrounded: true, canStand: true, isProne: false,
                supportStrength: 0.95f, requestedHorizSpeed: 0f, secondsSinceImpact: 5f, staggerMagnitude: 0f, balanceError: 0.08f);
            Assert(idleSway.Active && idleSway.ChestAngularDampFactor > 0.08f, "Idle standing ragdoll must receive anti-sway stabilization");

            // Must yield IMMEDIATELY upon bullet hit so impact feels snappy!
            var hitSway = RagdollPhysicsModel.EvaluateLivingAntiSway(
                isDead: false, isGrounded: true, canStand: true, isProne: false,
                supportStrength: 0.95f, requestedHorizSpeed: 0f, secondsSinceImpact: 0.15f, staggerMagnitude: 0f, balanceError: 0.08f);
            Assert(!hitSway.Active, "Anti-sway MUST immediately yield for 0.65s after a hit");

            // Must yield when airborne/staggered/dead
            var airSway = RagdollPhysicsModel.EvaluateLivingAntiSway(
                isDead: false, isGrounded: false, canStand: true, isProne: false,
                supportStrength: 0.2f, requestedHorizSpeed: 2f, secondsSinceImpact: 5f, staggerMagnitude: 0f, balanceError: 0.1f);
            Assert(!airSway.Active, "Anti-sway must NOT activate when airborne");

            // Corpse settling: fast drop at t=0.5s, calm settling at t=4.5s, wakes cleanly if disturbed
            var falling = RagdollPhysicsModel.EvaluateCorpseSettling(0.5f, 2.5f, 3.0f, 15f, recentlyDisturbed: false);
            var settled = RagdollPhysicsModel.EvaluateCorpseSettling(4.5f, 0.05f, 0.08f, 15f, recentlyDisturbed: false);
            var kicked = RagdollPhysicsModel.EvaluateCorpseSettling(4.5f, 0.05f, 0.08f, 15f, recentlyDisturbed: true);

            Assert(!falling.AllowSleep && falling.AngularDrag < settled.AngularDrag,
                "Falling corpse must stay lively during initial drop and settle progressively later");
            Assert(settled.AllowSleep && settled.PassiveJointDamper > falling.PassiveJointDamper * 2f,
                "Calm corpse after 4.5s should have smooth passive ligament damping and allow natural sleep");
            Assert(!kicked.AllowSleep && kicked.AngularDrag < settled.AngularDrag,
                "Disturbed/shot corpse must instantly release settling damping");
        }

        private static void TestContextualRadialInteraction()
        {
            // 1. All 6 contexts return non-empty tailored sector sets (4..6 sectors)
            RadialContextKind[] kinds = {
                RadialContextKind.Prisoner, RadialContextKind.ArmedEnemy, RadialContextKind.Ally,
                RadialContextKind.Vehicle, RadialContextKind.GroundWeapon, RadialContextKind.Environment
            };
            foreach (var k in kinds)
            {
                var st = new RadialContextState
                {
                    Kind = k, TargetWounded = true, PlayerInVehicle = false, VehicleFlipped = true,
                    PlayerArmed = true, CanScavengeAmmo = true, HasFlashbang = true, PlayerWounded = true
                };
                var sectors = RadialInteractionModel.BuildSectors(in st);
                Assert(sectors.Count >= 4 && sectors.Count <= 6, $"Context {k} expected 4..6 sectors, got {sectors.Count}");
                Assert(!string.IsNullOrEmpty(RadialInteractionModel.ContextBadgeRu(k)), $"Context {k} missing Russian badge");
            }

            // 2. Deadzone & clockwise angle selection for 4 and 6 sectors
            Assert(RadialInteractionModel.SelectSectorIndex(0f, 0f, 6) == -1, "Origin must stay in deadzone");
            Assert(RadialInteractionModel.SelectSectorIndex(10f, 10f, 6) == -1, "Inside 30px deadzone must return -1");
            Assert(RadialInteractionModel.SelectSectorIndex(0f, 80f, 4) == 0, "12 o'clock must select sector 0");
            Assert(RadialInteractionModel.SelectSectorIndex(80f, 0f, 4) == 1, "3 o'clock must select sector 1 (4-way)");
            Assert(RadialInteractionModel.SelectSectorIndex(0f, -80f, 4) == 2, "6 o'clock must select sector 2 (4-way)");
            Assert(RadialInteractionModel.SelectSectorIndex(-80f, 0f, 4) == 3, "9 o'clock must select sector 3 (4-way)");
            Assert(RadialInteractionModel.SelectSectorIndex(0f, -80f, 6) == 3, "6 o'clock must select sector 3 (6-way)");

            // 3. Quick-tap reflex vs hold+drag
            Assert(RadialInteractionModel.ShouldTreatAsQuickTap(0.11f, 4f), "Short tap with minimal mouse move must trigger quick-tap");
            Assert(!RadialInteractionModel.ShouldTreatAsQuickTap(0.35f, 4f), "Long hold must not trigger quick-tap");
            Assert(!RadialInteractionModel.ShouldTreatAsQuickTap(0.11f, 60f), "Fast flick with cursor move must use selected sector");
            Assert(RadialInteractionModel.GetQuickTapAction(RadialContextKind.ArmedEnemy) == RadialActionId.EnemyDemandSurrender,
                "Quick-tap on armed enemy must demand surrender");

            // 4. Slow-mo never unpauses paused game and clamps bounds
            Assert(Math.Abs(RadialInteractionModel.ComputeSlowMoScale(0.25f, 1.0f, false) - 0.25f) < 0.001f, "Slow-mo should apply 0.25x during active play");
            Assert(Math.Abs(RadialInteractionModel.ComputeSlowMoScale(0.25f, 0.0f, true) - 0.0f) < 0.001f, "Slow-mo must NEVER unpause a paused game");
            Assert(RadialInteractionModel.ComputeSlowMoScale(0.01f, 1.0f, false) >= RadialInteractionModel.MinSlowMoScale, "Slow-mo must clamp >= MinSlowMoScale");
        }

        private static void TestDynamicBloodAndDamageOverhaul()
        {
            // 1. Wound depth classification: superficial vs penetrating vs severe vs catastrophic
            var graze = DynamicBloodDamageModel.ClassifyWoundDepth(0.55f, 0.22f, false, false, false, false, false);
            var pen = DynamicBloodDamageModel.ClassifyWoundDepth(0.85f, 0.85f, false, false, false, false, false);
            var sev = DynamicBloodDamageModel.ClassifyWoundDepth(1.35f, 0.90f, true, true, false, false, false);
            var cat = DynamicBloodDamageModel.ClassifyWoundDepth(3.60f, 0.95f, true, true, true, true, false);
            Assert(graze == WoundDepthClass.Superficial, $"Glancing shot must classify as Superficial, got {graze}");
            Assert(pen == WoundDepthClass.Penetrating, $"Direct non-exiting hit must classify as Penetrating, got {pen}");
            Assert(sev == WoundDepthClass.SeverePerforating, $"Arterial exit must classify as SeverePerforating, got {sev}");
            Assert(cat == WoundDepthClass.Catastrophic, $"Heavy caliber bone-shattering hit must classify as Catastrophic, got {cat}");

            // 2. Dynamic bleeding pressure drops with blood loss & freezes on bandage
            var freshArt = DynamicBloodDamageModel.EvaluateDynamicBleed(WoundDepthClass.SeverePerforating, true, 0.05f, 0.3f, 0.25f, false, false);
            var lowPresArt = DynamicBloodDamageModel.EvaluateDynamicBleed(WoundDepthClass.SeverePerforating, true, 0.75f, 0.8f, 0.25f, false, false);
            var bandaged = DynamicBloodDamageModel.EvaluateDynamicBleed(WoundDepthClass.SeverePerforating, true, 0.20f, 0.3f, 0.25f, false, true);
            Assert(freshArt.BloodPressure01 > lowPresArt.BloodPressure01, "Blood pressure must decrease with blood loss");
            Assert(bandaged.InstantRate < freshArt.InstantRate * 0.1f, "Bandaging must sharply suppress bleed rate");

            // 3. Clothing soak grows over time and stops when bandaged
            float d0 = DynamicBloodDamageModel.ComputeClothingSoakDiameterM(WoundDepthClass.SeverePerforating, 0f, 0.8f, false);
            float d15 = DynamicBloodDamageModel.ComputeClothingSoakDiameterM(WoundDepthClass.SeverePerforating, 15f, 0.8f, false);
            float dBand = DynamicBloodDamageModel.ComputeClothingSoakDiameterM(WoundDepthClass.SeverePerforating, 15f, 0.8f, true);
            Assert(d15 > d0 * 2.0f, $"Clothing blood soak should expand organically over 15s ({d0:0.000} -> {d15:0.000})");
            Assert(Math.Abs(dBand - d0) < 0.001f, "Bandaged wound must stop clothing soak growth");

            // 4. Moving drip trail active when bleeding & moving
            float dripFast = DynamicBloodDamageModel.ComputeDripTrailIntervalSec(0.85f, 2.8f, 0.25f);
            float dripMinor = DynamicBloodDamageModel.ComputeDripTrailIntervalSec(0.08f, 2.8f, 0.10f);
            Assert(dripFast > 0.2f && dripFast < 1.5f, $"Active bleeder moving must drip onto floor, got {dripFast:0.00}s");
            Assert(dripMinor <= 0f, "Minor superficial bleed should not leave heavy drip trail");

            // 5. Non-scripted physical variation across seeds & hit sides
            var rxLeft = DynamicBloodDamageModel.ComputeNonScriptedReaction(WoundDepthClass.SeverePerforating, 1.4f, 0.8f, -0.8f, 0.76f, 2.5f, -0.5f, 0.1f, 0.1f, 0, 101);
            var rxRight = DynamicBloodDamageModel.ComputeNonScriptedReaction(WoundDepthClass.SeverePerforating, 1.4f, 0.8f, 0.8f, 0.76f, 2.5f, -0.5f, 0.1f, 0.1f, 0, 202);
            Assert(rxLeft.TorqueSpinYaw < 0f && rxRight.TorqueSpinYaw > 0f, "Left vs right hit must spin torso in opposite physical directions");
            Assert(Math.Abs(rxLeft.SprayConeAngleDeg - rxRight.SprayConeAngleDeg) > 0.01f, "Different seeds must produce non-identical spray geometry");

            // 6. Progressive deterioration stages
            var detAdr = DynamicBloodDamageModel.EvaluateDeterioration(0.25f, 0.30f, 1, 1.0f);
            var detWeak = DynamicBloodDamageModel.EvaluateDeterioration(0.35f, 0.30f, 1, 6.0f);
            var detCrit = DynamicBloodDamageModel.EvaluateDeterioration(0.82f, 0.75f, 3, 12.0f);
            Assert(detAdr.Stage == DeteriorationStage.AdrenalineSurge, $"Expected AdrenalineSurge early, got {detAdr.Stage}");
            Assert(detWeak.Stage == DeteriorationStage.Weakening && detWeak.MoveSpeedScale < 1f, $"Expected Weakening later, got {detWeak.Stage}");
            Assert(detCrit.Stage == DeteriorationStage.CriticalCollapse && detCrit.ShouldBuckleKnees, "Severe blood loss must reach CriticalCollapse");
        }

        private static void TestStructuralAnatomyAndDismemberment()
        {
            // 1. Single rifle hit on forearm fractures/destroys joint -> flail limb, NOT instant sever
            var arm = LimbSegmentIntegrity.CreateIntact();
            var st1 = AnatomicalStructureModel.ApplyStructuralImpact(ref arm, AnatomicalRegion.Forearm, ImpactDamageKind.BallisticRifle, 1.35f, hitJoint: true, isPointBlank: false);
            Assert(st1 == LimbStructuralState.JointDestroyedFlail || st1 == LimbStructuralState.Fractured,
                $"Single rifle hit on forearm joint should fracture/flail, not instant sever (got {st1})");
            var fxFlail = AnatomicalStructureModel.EvaluateRemainingBodyEffect(AnatomicalRegion.Forearm, LimbStructuralState.JointDestroyedFlail);
            Assert(fxFlail.DropHeldWeapon && fxFlail.ReleaseJointMotor, "Destroyed arm joint must drop weapon & release joint motor");

            // 2. Cumulative follow-up rifle hits shred remaining soft tissue -> eventual sever
            LimbStructuralState stCum = st1;
            for (int i = 0; i < 4 && stCum != LimbStructuralState.Severed; i++)
                stCum = AnatomicalStructureModel.ApplyStructuralImpact(ref arm, AnatomicalRegion.Forearm, ImpactDamageKind.BallisticRifle, 1.35f, hitJoint: true, isPointBlank: false);
            Assert(stCum == LimbStructuralState.Severed, "Cumulative hits on damaged forearm must eventually sever");

            // 3. Heavy .50 BMG on shin severs immediately
            var shin = LimbSegmentIntegrity.CreateIntact();
            var stHeavy = AnatomicalStructureModel.ApplyStructuralImpact(ref shin, AnatomicalRegion.Shin, ImpactDamageKind.BallisticHeavy, 4.2f, hitJoint: false, isPointBlank: false);
            Assert(stHeavy == LimbStructuralState.Severed, $"Heavy .50 BMG on shin should sever immediately, got {stHeavy}");

            // 4. Torso/Pelvis never sever via limb model
            var chest = LimbSegmentIntegrity.CreateIntact();
            var stChest = AnatomicalStructureModel.ApplyStructuralImpact(ref chest, AnatomicalRegion.Chest, ImpactDamageKind.BallisticHeavy, 5.0f, hitJoint: false, isPointBlank: true);
            Assert(stChest == LimbStructuralState.Intact, "Chest must never sever via limb dismemberment");
        }

        private static void TestWeaponBallisticsDatabaseAndAmmoVariants()
        {
            // 1. Resolve diverse calibers & verify energy hierarchy (.50 BMG > .338 > 7.62x54R > 5.45 > 9x19)
            var c50 = WeaponBallisticsDatabase.ResolveCaliber(".50 BMG");
            var c338 = WeaponBallisticsDatabase.ResolveCaliber(".338 Lapua");
            var c762r = WeaponBallisticsDatabase.ResolveCaliber("7.62×54R");
            var c545 = WeaponBallisticsDatabase.ResolveCaliber("5.45×39 мм");
            var c9 = WeaponBallisticsDatabase.ResolveCaliber("9×19 Parabellum");

            float e50 = WeaponBallisticsDatabase.ComputeMuzzleEnergyJoules(c50.BulletMassKg, c50.MuzzleVelocityMs);
            float e338 = WeaponBallisticsDatabase.ComputeMuzzleEnergyJoules(c338.BulletMassKg, c338.MuzzleVelocityMs);
            float e762r = WeaponBallisticsDatabase.ComputeMuzzleEnergyJoules(c762r.BulletMassKg, c762r.MuzzleVelocityMs);
            float e545 = WeaponBallisticsDatabase.ComputeMuzzleEnergyJoules(c545.BulletMassKg, c545.MuzzleVelocityMs);
            float e9 = WeaponBallisticsDatabase.ComputeMuzzleEnergyJoules(c9.BulletMassKg, c9.MuzzleVelocityMs);

            Assert(e50 > e338 && e338 > e762r && e762r > e545 && e545 > e9,
                $"Energy hierarchy violated: .50={e50:0}, .338={e338:0}, 7.62R={e762r:0}, 5.45={e545:0}, 9mm={e9:0}");

            // 2. Ammo variants alter penetration, tissue trauma, velocity, loudness & drop coherently
            var fmj = WeaponBallisticsDatabase.ApplyAmmoVariant(in c545, AmmoVariantKind.FMJ);
            var ap = WeaponBallisticsDatabase.ApplyAmmoVariant(in c545, AmmoVariantKind.AP);
            var hp = WeaponBallisticsDatabase.ApplyAmmoVariant(in c545, AmmoVariantKind.HP);
            var sub = WeaponBallisticsDatabase.ApplyAmmoVariant(in c545, AmmoVariantKind.Subsonic);
            var tr = WeaponBallisticsDatabase.ApplyAmmoVariant(in c545, AmmoVariantKind.Tracer);

            Assert(ap.ArmorPenetration > fmj.ArmorPenetration && fmj.ArmorPenetration > hp.ArmorPenetration,
                "AP must penetrate better than FMJ, and FMJ better than HP");
            Assert(hp.TissueTrauma > fmj.TissueTrauma && fmj.TissueTrauma > ap.TissueTrauma,
                "HP must cause more tissue trauma than FMJ and AP");
            Assert(sub.MuzzleVelocityMs <= 315f && sub.LoudnessMultiplier < 0.7f && sub.DropAt200mMeters > fmj.DropAt200mMeters * 3f,
                "Subsonic must stay <=315 m/s, be much quieter, and have steeper 200m drop");
            Assert(tr.TracerEvery == 1, "Tracer variant must trace every round");

            // 3. Mechanism-aware recoil scales inversely with weapon mass
            float recHeavy = WeaponBallisticsDatabase.ComputeRecoilFactor(c762r.BulletMassKg, c762r.MuzzleVelocityMs, 8.5f, WeaponMechanismKind.GasPiston);
            float recLight = WeaponBallisticsDatabase.ComputeRecoilFactor(c762r.BulletMassKg, c762r.MuzzleVelocityMs, 3.8f, WeaponMechanismKind.BoltAction);
            Assert(recLight > recHeavy * 1.5f, "Lighter bolt-action rifle must kick harder than heavy gas-piston MG");
        }

        private static void TestNativeRustBridgePerformanceAndAccuracy()
        {
            // 1. Radial mesh deformation pushes center vertices inward & lifts rim
            float[] verts = new float[]
            {
                0f, 0f, 0f,      // center (hit)
                0.01f, 0f, 0f,   // inside crater
                0.045f, 0f, 0f,  // inside rim (r=0.04, outer=0.055)
                1.0f, 0f, 0f     // far untouched
            };
            int moved = NativeRustBridge.DeformMeshVertices(verts, 4, 0f, 0f, 0f, 0f, 0f, -1f, 0.04f, 0.015f, 0.004f, 1.38f);
            Assert(moved == 3, $"Expected 3 moved vertices, got {moved}");
            Assert(verts[2] < -0.014f, $"Center vertex should be pushed inward, got z={verts[2]}");
            Assert(verts[8] > 0.001f, $"Rim vertex should lift outward, got z={verts[8]}");
            Assert(Math.Abs(verts[11]) < 1e-6f, "Far vertex must remain untouched");

            // 2. Transonic ballistic step reduces speed and applies gravity drop
            float[] pos = new float[] { 0f, 10f, 0f };
            float[] vel = new float[] { 0f, 0f, 360f };
            float[] dk = new float[] { 0.0012f };
            NativeRustBridge.BatchBallisticStep(pos, vel, dk, 1, 0.1f, 9.81f);
            Assert(vel[2] < 360f && vel[1] < -0.9f && pos[2] > 30f, "Ballistic step must apply drag & gravity");

            // 3. Multi-threaded 64-soldier nearest threat & ally count
            const int N = 64;
            float[] pxz = new float[N * 2];
            int[] teams = new int[N];
            byte[] alive = new byte[N];
            int[] outIdx = new int[N];
            float[] outDsq = new float[N];
            int[] outAllies = new int[N];
            for (int i = 0; i < N; i++)
            {
                teams[i] = i % 2;
                alive[i] = 1;
                pxz[i * 2] = i * 2.0f;
                pxz[i * 2 + 1] = 0f;
            }
            NativeRustBridge.BatchNearestThreats(pxz, teams, alive, N, 10f * 10f, outIdx, outDsq, outAllies);
            Assert(outIdx[0] == 1 && Math.Abs(outDsq[0] - 4f) < 0.01f, "Nearest enemy of soldier 0 must be soldier 1 at distSq=4");
            Assert(outAllies[0] >= 2, "Soldier 0 should count nearby teammates within 10m");
        }

        private static void TestDragCrawlAndWeaponFeelModels()
        {
            var pull = DragAndCrawlModel.EvaluateDragPull(1.9f, 0f, 78f, true, true);
            Assert(!pull.ShouldRelease && pull.ForceNewtons > 400f && pull.PlayerSpeedMultiplier < 0.75f,
                "Valid body drag should exert spring force and slow carrier");
            var release = DragAndCrawlModel.EvaluateDragPull(4.0f, 0f, 78f, true, true);
            Assert(release.ShouldRelease, "Drag tether > 3.25m must auto-release");

            var crawl = DragAndCrawlModel.EvaluateWoundedCrawl(true, true, true, 0.25f, 0.35f, 1.0f);
            Assert(crawl.Active && crawl.ForwardPullForce > 50f, "Wounded leg-fractured soldier should crawl");

            var bipod = TacticalWeaponFeelModel.EvaluateWeaponMount(true, 0.6f, true, 0.1f);
            var ledge = TacticalWeaponFeelModel.EvaluateWeaponMount(true, 0.6f, false, 0.1f);
            Assert(bipod.Kind == WeaponMountKind.BipodSupport && bipod.RecoilMultiplier < ledge.RecoilMultiplier && ledge.RecoilMultiplier < 0.5f,
                "Bipod & ledge mounts must significantly dampen recoil");
            Assert(TacticalWeaponFeelModel.IsEmergencyDoubleTapReload(0.25f) && !TacticalWeaponFeelModel.IsEmergencyDoubleTapReload(0.8f),
                "Double-tap R window check");
            Assert(TacticalWeaponFeelModel.DescribeMagFullnessRu(30, 30).Contains("полон"), "Full mag label check");
            var breach = TacticalWeaponFeelModel.EvaluateDoorBreach(2800f, true, false);
            Assert(breach.ShouldBreach && breach.ShouldShatter, "Close shotgun blast must shatter door");
        }

        private static void TestTacticalSupportWeatherAndSquadCampaign()
        {
            var mortar = TacticalSupportModel.GetSpec(RadioSupportKind.MortarStrike);
            Assert(mortar.SalvoCount >= 3 && mortar.DelaySec >= 3.5f, "Mortar strike must have multi-shell salvo & warning delay");
            Assert(TacticalSupportModel.ShouldAiPopTacticalSmoke(true, false, 0.5f, 0f), "AI should pop smoke under fire during CASEVAC");

            var indoor = AtmosphereWeatherModel.EvaluateAcoustics(true, 3);
            var outdoor = AtmosphereWeatherModel.EvaluateAcoustics(false, 0);
            Assert(indoor.Environment == AcousticEnvironment.IndoorCQB && indoor.ResonanceGain > outdoor.ResonanceGain,
                "Indoor CQB acoustics must boost resonance vs outdoor");
            var rain = AtmosphereWeatherModel.GetWeatherProfile(WeatherMode.Rain);
            Assert(rain.BloodWashRateMultiplier > 2.0f && rain.RainIntensity01 > 0.5f, "Rain must wash blood faster");

            var roster = SquadCampaignModel.CreateDefaultRoster();
            Assert(roster.Members.Count == 6, "Default campaign squad has 6 members");
            SquadCampaignModel.RecordMissionOutcome(roster, true, 5, 15);
            Assert(roster.CompletedMissions == 1 && roster.TotalLosses == 1, "Mission outcome must record win & 1 KIA");
            int rec = SquadCampaignModel.RecruitReplacements(roster, 42);
            Assert(rec == 1 && roster.Members[5].Alive, "Replacement recruitment must refill KIA slot");
        }

        private static void TestDeepPhysiologyClinicalAndRustBatch()
        {
            // 1. Limb tourniquet anatomy validation & hemostasis
            var st = HemodynamicsState.CreateHealthy();
            DeepPhysiologyModel.RegisterTrauma(ref st, AnatomicalRegion.Thigh, true, 48f, false, true, false, SpinalInjuryLevel.None, 0.55f);
            Assert(!DeepPhysiologyModel.ApplyFieldTreatment(ref st, FieldTreatmentKind.Tourniquet, AnatomicalRegion.Chest, true),
                "Tourniquet must be rejected on Chest/Torso");
            Assert(!DeepPhysiologyModel.ApplyFieldTreatment(ref st, FieldTreatmentKind.Tourniquet, AnatomicalRegion.Head, true),
                "Tourniquet must be rejected on Head");
            Assert(DeepPhysiologyModel.ApplyFieldTreatment(ref st, FieldTreatmentKind.Tourniquet, AnatomicalRegion.Thigh, true),
                "Tourniquet must succeed on Thigh");
            Assert(st.LimbBleedMlPerSec < 2.5f, "Tourniquet must stop >95% of femoral limb bleed");

            // 2. ATLS 4-stage hemorrhagic shock progression & IV Saline infusion recovery
            var shockSt = HemodynamicsState.CreateHealthy();
            DeepPhysiologyModel.RegisterTrauma(ref shockSt, AnatomicalRegion.Chest, true, 65f, false, false, false, SpinalInjuryLevel.None, 0.4f);
            PhysiologyOutput shockOut = default;
            for (int i = 0; i < 45; i++) shockOut = DeepPhysiologyModel.Step(ref shockSt, 1.0f);
            Assert(shockSt.Shock >= ShockStage.Stage2_Decompensated && shockSt.SystolicBp < 105f && shockSt.HeartRateBpm > 105f,
                "Severe torso bleed must drive ATLS shock, hypotension & compensatory tachycardia");
            Assert(DeepPhysiologyModel.ApplyFieldTreatment(ref shockSt, FieldTreatmentKind.HemostaticPacking, AnatomicalRegion.Chest, true),
                "Hemostatic packing must succeed on torso");
            Assert(DeepPhysiologyModel.ApplyFieldTreatment(ref shockSt, FieldTreatmentKind.SalineInfusion, AnatomicalRegion.Chest, true),
                "Saline infusion must succeed");
            float volBeforeIv = shockSt.BloodVolumeMl;
            for (int i = 0; i < 10; i++) DeepPhysiologyModel.Step(ref shockSt, 1.0f);
            Assert(shockSt.BloodVolumeMl > volBeforeIv, "Hemostatic packing + IV saline must recover blood volume");

            // 3. Open/tension pneumothorax SpO2 drop + Chest Seal recovery
            var lungSt = HemodynamicsState.CreateHealthy();
            DeepPhysiologyModel.RegisterTrauma(ref lungSt, AnatomicalRegion.Chest, false, 6f, true, false, false, SpinalInjuryLevel.None, 0.35f);
            for (int i = 0; i < 8; i++) DeepPhysiologyModel.Step(ref lungSt, 1.0f);
            float o2BeforeSeal = lungSt.SpO2Percent;
            Assert(o2BeforeSeal < 82f, "Unsealed pneumothorax must drop SpO2 significantly");
            Assert(DeepPhysiologyModel.ApplyFieldTreatment(ref lungSt, FieldTreatmentKind.ChestSeal, AnatomicalRegion.Chest, false),
                "ChestSeal must apply to pneumothorax");
            for (int i = 0; i < 6; i++) DeepPhysiologyModel.Step(ref lungSt, 1.0f);
            Assert(lungSt.SpO2Percent > o2BeforeSeal + 8f, "ChestSeal must restore SpO2");

            // 4. Spinal cord injury tiers & hand tendon weapon drop
            var spineLow = HemodynamicsState.CreateHealthy();
            DeepPhysiologyModel.RegisterTrauma(ref spineLow, AnatomicalRegion.Pelvis, true, 5f, false, false, false, SpinalInjuryLevel.ThoracicLumbar_T1_L5, 0.4f);
            var outLow = DeepPhysiologyModel.Step(ref spineLow, 0.2f);
            Assert(outLow.LegsParalyzed && !outLow.ArmsParalyzed && !outLow.IsFatal, "T1-L5 injury must paralyze legs without instant death");

            var spineHigh = HemodynamicsState.CreateHealthy();
            DeepPhysiologyModel.RegisterTrauma(ref spineHigh, AnatomicalRegion.Head, true, 5f, false, false, false, SpinalInjuryLevel.CervicalHigh_C1_C4, 0.5f);
            var outHigh = DeepPhysiologyModel.Step(ref spineHigh, 0.2f);
            Assert(outHigh.LegsParalyzed && outHigh.ArmsParalyzed && outHigh.IsFatal, "C1-C4 injury must cause immediate fatal arrest");

            var handSt = HemodynamicsState.CreateHealthy();
            DeepPhysiologyModel.RegisterTrauma(ref handSt, AnatomicalRegion.Hand, true, 8f, false, false, true, SpinalInjuryLevel.None, 0.45f);
            var outHand = DeepPhysiologyModel.Step(ref handSt, 0.2f);
            Assert(outHand.MustDropWeapon, "Severed right-hand tendon must force weapon drop");

            // 5. NativeRustBridge.BatchStepPhysiology batch execution (32 soldiers)
            const int n = 32;
            float[] blood = new float[n];
            float[] bleed = new float[n];
            float[] pneumo = new float[n];
            byte[] sealedArr = new byte[n];
            byte[] infArr = new byte[n];
            float[] pain = new float[n];
            float[] sys = new float[n];
            float[] hr = new float[n];
            float[] spo2 = new float[n];
            byte[] shock = new byte[n];
            for (int i = 0; i < n; i++)
            {
                blood[i] = 5000f;
                bleed[i] = i % 2 == 0 ? 55f : 0f;
                pneumo[i] = i % 4 == 0 ? 0.7f : 0f;
                sealedArr[i] = 0;
                infArr[i] = (byte)(i == 1 ? 1 : 0);
                pain[i] = 0.35f;
                sys[i] = 120f;
                hr[i] = 72f;
                spo2[i] = 99f;
            }
            for (int step = 0; step < 30; step++)
            {
                NativeRustBridge.BatchStepPhysiology(blood, bleed, pneumo, sealedArr, infArr, pain, sys, hr, spo2, shock, n, 0.5f);
            }
            Assert(blood[0] < 4450f && shock[0] >= 1 && spo2[0] < 70f,
                $"BatchStepPhysiology must advance bleed, shock stage & pneumothorax SpO2 drop accurately (got blood={blood[0]:0.0}, shock={shock[0]}, spo2={spo2[0]:0.0})");
            Assert(blood[1] >= 4999f && shock[1] == 0 && spo2[1] >= 98f,
                "BatchStepPhysiology must keep healthy/infused soldiers stable");
        }

        private static void TestMilitaryVehicleModel()
        {
            // VehicleModel: all 5 specs valid, directional armor & cook-off
            Assert(VehicleModel.AllTypes.Length == 5, "Expected 5 military vehicle types");
            var tank = VehicleModel.GetSpec(VehicleTypeId.Tank_T72B3);
            Assert(tank.FrontArmorMm > tank.SideArmorMm && tank.SideArmorMm > tank.RearArmorMm,
                "Tank armor must be strongest at Front, weaker at Side and Rear");

            // Light autocannon (55mm pen) bounces off T-72B3 Front, penetrates Rear
            var frontHit = VehicleModel.EvaluateHit(tank, ArmorFace.Front, 55f, 120f, tank.MaxHp);
            Assert(!frontHit.Penetrated && frontHit.DamageApplied == 0f, "55mm pen must not penetrate T-72B3 frontal armor");

            var rearHit = VehicleModel.EvaluateHit(tank, ArmorFace.Rear, 100f, 220f, tank.MaxHp);
            Assert(rearHit.Penetrated && rearHit.DamageApplied > 200f && rearHit.NewHp < tank.MaxHp,
                "100mm pen must penetrate T-72B3 rear armor");

            // Engine fire <= 35% HP & ammo-rack cook-off at 0 HP
            var fireHit = VehicleModel.EvaluateHit(tank, ArmorFace.Rear, 140f, 200f, tank.MaxHp * 0.36f);
            Assert(fireHit.EngineFireActive && !fireHit.AmmoCookOffNow, "HP <= 35% must ignite engine fire");
            var killHit = VehicleModel.EvaluateHit(tank, ArmorFace.Rear, 250f, 600f, fireHit.NewHp);
            Assert(killHit.AmmoCookOffNow && killHit.NewHp <= 0.01f, "Lethal hit to 0 HP must trigger ammo-rack cook-off");

            // Ramming power scales with speed and vanishes when stationary
            Assert(VehicleModel.ComputeRamPower(tank, 0.5f) == 0f, "Stationary tank must have 0 ram power");
            Assert(VehicleModel.ComputeRamPower(tank, 10f) > 150f, "Moving tank must have high ram destruction power");
        }

        private static void TestVehicleAiCrewTactics()
        {
            var tank = VehicleModel.GetSpec(VehicleTypeId.Tank_T72B3);

            // 1. Target lead predicts moving target ahead
            var lead = VehicleAiModel.ComputeLeadAimPoint(
                new SimVec3(0f, 0f, 0f),
                new SimVec3(0f, 1f, 60f),
                new SimVec3(10f, 0f, 0f),
                tank.CannonMuzzleSpeed);
            Assert(lead.X > 1.0f && lead.Y > 1.0f, $"Lead aim must lead moving target X & drop Y (got {lead.X:0.00}, {lead.Y:0.00})");

            // 2. Healthy tank with clear LOS & aimed turret fires at enemy vehicle
            var inp = new VehicleAiInput
            {
                Spec = tank,
                CurrentHp = tank.MaxHp,
                HullYawDeg = 0f,
                TurretLocalYawDeg = 2f,
                GunPitchDeg = 0f,
                VehiclePos = new SimVec3(0f, 0f, 0f),
                TargetKind = VehicleAiTargetKind.EnemyVehicle,
                TargetPos = new SimVec3(1f, 2f, 42f),
                TargetVel = new SimVec3(0f, 0f, 0f),
                HasLineOfSight = true,
                NearestFriendlyToTargetDist = 25f,
                DeltaTime = 0.1f
            };
            var cmd = VehicleAiModel.Step(in inp);
            Assert(cmd.ShouldFire && !cmd.IsRetreating, "Aimed healthy tank with clear LOS must fire");

            // 3. Friendly soldier too close to splash target -> MUST HOLD FIRE!
            inp.NearestFriendlyToTargetDist = 4.0f;
            var ffCmd = VehicleAiModel.Step(in inp);
            Assert(!ffCmd.ShouldFire, "Tank must hold HE fire when friendly is inside splash radius");

            // 4. Critically damaged tank (<=35% HP) reverses while keeping front armor facing enemy
            inp.NearestFriendlyToTargetDist = 30f;
            inp.CurrentHp = tank.MaxHp * 0.28f;
            var retCmd = VehicleAiModel.Step(in inp);
            Assert(retCmd.IsRetreating && retCmd.DesiredThrottle < -0.4f, "Wounded tank must reverse retreat");
        }

        private static void TestBulletAcousticsSupersonicAndRicochet()
        {
            // 1. Supersonic rifle round (850 m/s) passing 1.2m to the right of listener -> SupersonicCrack + right pan + camera flinch
            var crack = BulletAcousticModel.EvaluateFlyby(
                new SimVec3(1.2f, 1.6f, -10f),
                new SimVec3(1.2f, 1.6f, 10f),
                new SimVec3(0f, 1.6f, 0f),
                new SimVec3(1f, 0f, 0f),
                850f,
                0.010f);
            Assert(crack.Kind == BulletPassKind.SupersonicCrack && crack.StereoPan > 0.8f && crack.Volume01 > 0.5f && crack.CameraFlinchDeg > 0.02f,
                $"Expected right-side supersonic crack with flinch (got {crack.Kind}, pan={crack.StereoPan:0.00}, flinch={crack.CameraFlinchDeg:0.000})");

            // 2. Subsonic round (290 m/s) passing 1.5m to the left -> SubsonicWhiz, left pan, zero flinch
            var whiz = BulletAcousticModel.EvaluateFlyby(
                new SimVec3(-1.5f, 1.6f, -8f),
                new SimVec3(-1.5f, 1.6f, 8f),
                new SimVec3(0f, 1.6f, 0f),
                new SimVec3(1f, 0f, 0f),
                290f,
                0.009f);
            Assert(whiz.Kind == BulletPassKind.SubsonicWhiz && whiz.StereoPan < -0.8f && whiz.CameraFlinchDeg == 0f,
                $"Expected left-side subsonic whiz with 0 flinch (got {whiz.Kind}, pan={whiz.StereoPan:0.00})");

            // 3. Distant bullet (12m away) -> None (no false cracks)
            var far = BulletAcousticModel.EvaluateFlyby(
                new SimVec3(12f, 1.6f, -10f),
                new SimVec3(12f, 1.6f, 10f),
                new SimVec3(0f, 1.6f, 0f),
                new SimVec3(1f, 0f, 0f),
                850f,
                0.010f);
            Assert(far.Kind == BulletPassKind.None, "Bullet 12m away must not trigger near-ear crack");

            // 4. Ricochet attenuation: metal louder than stone, silent beyond 32m
            float metalVol = BulletAcousticModel.EvaluateRicochetVolume(6f, 320f, isMetal: true);
            float stoneVol = BulletAcousticModel.EvaluateRicochetVolume(6f, 320f, isMetal: false);
            float farVol = BulletAcousticModel.EvaluateRicochetVolume(40f, 320f, isMetal: true);
            Assert(metalVol > stoneVol && stoneVol > 0.2f && farVol == 0f,
                $"Ricochet volume scaling invalid (metal={metalVol:0.00}, stone={stoneVol:0.00}, far={farVol:0.00})");
        }

        private static void TestMinefieldTriggerAndAntiTankRules()
        {
            // 1. TM-62M Anti-Tank mine: ignores infantry, detonates under hostile vehicle
            var tm = MinefieldModel.GetSpec(MineKind.TM62M_AntiTank);
            var infStep = MinefieldModel.EvaluateTrigger(tm, 5.0f, new SimVec3(0, 0, 0), new SimVec3(0, 0, 1), new SimVec3(0.4f, 0, 0.2f), isVehicle: false, isHostileOrNeutral: true);
            Assert(!infStep.Detonated, "TM-62M anti-tank mine must NOT detonate under infantry weight");
            var tankRoll = MinefieldModel.EvaluateTrigger(tm, 5.0f, new SimVec3(0, 0, 0), new SimVec3(0, 0, 1), new SimVec3(1.5f, 0, 0.5f), isVehicle: true, isHostileOrNeutral: true);
            Assert(tankRoll.Detonated && tankRoll.ArmorPenetrationMm >= 400f, "TM-62M must detonate under hostile vehicle with high AT penetration");

            // 2. MON-50 Directional mine: triggers in forward cone, NOT behind mine, and respects arm delay
            var mon = MinefieldModel.GetSpec(MineKind.MON50_Directional);
            var early = MinefieldModel.EvaluateTrigger(mon, 0.5f, new SimVec3(0, 0, 0), new SimVec3(0, 0, 1), new SimVec3(0, 0, 2.5f), isVehicle: false, isHostileOrNeutral: true);
            Assert(!early.Detonated, "Mine must not detonate before ArmDelaySec completes");
            var behind = MinefieldModel.EvaluateTrigger(mon, 4.0f, new SimVec3(0, 0, 0), new SimVec3(0, 0, 1), new SimVec3(0, 0, -2.0f), isVehicle: false, isHostileOrNeutral: true);
            Assert(!behind.Detonated, "MON-50 directional mine must not trigger from behind");
            var front = MinefieldModel.EvaluateTrigger(mon, 4.0f, new SimVec3(0, 0, 0), new SimVec3(0, 0, 1), new SimVec3(0.5f, 0, 3.0f), isVehicle: false, isHostileOrNeutral: true);
            Assert(front.Detonated, "MON-50 must trigger when hostile enters forward cone");

            // 3. PMN-2 triggers on hostile infantry within 0.95m, ignores friendly
            var pmn = MinefieldModel.GetSpec(MineKind.PMN2_AntiPersonnel);
            Assert(!MinefieldModel.EvaluateTrigger(pmn, 3.0f, new SimVec3(0, 0, 0), new SimVec3(0, 0, 1), new SimVec3(0.4f, 0, 0), false, isHostileOrNeutral: false).Detonated,
                "PMN-2 must ignore friendly team");
            Assert(MinefieldModel.EvaluateTrigger(pmn, 3.0f, new SimVec3(0, 0, 0), new SimVec3(0, 0, 1), new SimVec3(0.4f, 0, 0), false, isHostileOrNeutral: true).Detonated,
                "PMN-2 must detonate on hostile within 0.95m");
        }

        private static void TestSmokeOpticalConcealmentModel()
        {
            var clouds = new[]
            {
                new SmokeCloudVolume { Center = new SimVec3(0f, 1.5f, 10f), RadiusM = 5.5f, Density01 = 0.95f }
            };

            // Sight straight through smoke cloud at 20m -> BLOCKED for normal vision
            Assert(SmokeConcealmentModel.IsLineOfSightBlocked(new SimVec3(0f, 1.5f, 0f), new SimVec3(0f, 1.5f, 20f), clouds, 1, viewerHasThermal: false),
                "Dense smoke cloud directly between viewer and target must block normal LOS");

            // Sight well clear of cloud -> NOT blocked
            Assert(!SmokeConcealmentModel.IsLineOfSightBlocked(new SimVec3(12f, 1.5f, 0f), new SimVec3(12f, 1.5f, 20f), clouds, 1, viewerHasThermal: false),
                "Sight passing outside smoke cloud must remain clear");

            // Point-blank (<3.2m) inside smoke -> visible silhouette
            Assert(!SmokeConcealmentModel.IsLineOfSightBlocked(new SimVec3(0f, 1.5f, 9f), new SimVec3(0f, 1.5f, 11.2f), clouds, 1, viewerHasThermal: false),
                "Point-blank target <3.2m inside smoke should remain visible");

            // Lifecycle bloom & fade
            float dStart = SmokeConcealmentModel.ComputeLifecycleDensity(0.4f, 20f);
            float dPeak = SmokeConcealmentModel.ComputeLifecycleDensity(8.0f, 20f);
            float dEnd = SmokeConcealmentModel.ComputeLifecycleDensity(19.0f, 20f);
            Assert(dStart < dPeak && dPeak == 1.0f && dEnd < 0.4f,
                $"Smoke lifecycle curve invalid (start={dStart:0.00}, peak={dPeak:0.00}, end={dEnd:0.00})");
        }

        private static void TestTacticalEquipmentAndEwSystems()
        {
            var rf = TacticalEquipmentModel.ComputeRangefinderSolution(300f, 0f, 820f, 100f);
            Assert(rf.DistanceMeters == 300f && rf.DropMeters > 0.4f && rf.ElevationMrad > 1.2f && rf.ElevationMoa > 4f,
                "Rangefinder must compute positive ballistic drop & MRAD/MOA beyond zero distance");
            Assert(TacticalEquipmentModel.IsDroneJammed(0f, 0f, 20f, 15f), "Drone within 35m EW dome must be jammed");
            Assert(!TacticalEquipmentModel.IsDroneJammed(0f, 0f, 40f, 10f), "Drone outside 35m EW dome must not be jammed");
            Assert(TacticalEquipmentModel.IsMovingTargetDetectedByRadar(0f, 0f, 30f, 20f, 3.0f), "Moving enemy within 65m must trigger SBR-3 radar");
            Assert(!TacticalEquipmentModel.IsMovingTargetDetectedByRadar(0f, 0f, 30f, 20f, 0.1f), "Stationary target must not trigger motion radar");
            Assert(TacticalEquipmentModel.IsInBarbedWire(0f, 0f, 1.0f, 0.5f), "Unit inside wire bounds must be slowed");
            var sentryFire = TacticalEquipmentModel.EvaluateSentryTurret(10f, 14f, 25f, 60, false, 0.1f);
            Assert(sentryFire.HasTarget && sentryFire.ShouldFire, "Aligned sentry with ammo & clear LOS must fire");
            var sentrySmoke = TacticalEquipmentModel.EvaluateSentryTurret(10f, 14f, 25f, 60, true, 0.1f);
            Assert(!sentrySmoke.ShouldFire, "Sentry must respect 3D smoke concealment");
        }

        private static void TestAdvancedBallisticsWindZeroingAndAmmo()
        {
            var windRain = AdvancedBallisticsModel.StepWind(10f, 2);
            var windClear = AdvancedBallisticsModel.StepWind(10f, 0);
            Assert(windRain.SpeedMps > windClear.SpeedMps, "Rain weather must produce stronger wind than clear");
            float drift = AdvancedBallisticsModel.ComputeCrosswindDriftMeters(300f, 820f, 8f);
            Assert(drift > 0.1f, "Crosswind at 300m must produce measurable lateral bullet drift");
            Assert(AdvancedBallisticsModel.CycleZeroingMeters(100f, 1) == 200f, "Zeroing step up 100 -> 200");
            Assert(AdvancedBallisticsModel.CycleZeroingMeters(200f, -1) == 100f, "Zeroing step down 200 -> 100");
            Assert(AdvancedBallisticsModel.ComputeBarrelMirageIntensity(0.85f) > 0.5f, "Hot barrel must trigger mirage");
            var sup = AdvancedBallisticsModel.StepSuppressorHeat(0.75f, true, 0.05f);
            Assert(sup.GasBlowbackActive && sup.NoiseLeakMultiplier > 1.2f, "Overheated suppressor must leak noise & gas");
            var ap = AdvancedBallisticsModel.GetAmmoProfile(LiveAmmoKind.AP);
            var sub = AdvancedBallisticsModel.GetAmmoProfile(LiveAmmoKind.Subsonic);
            Assert(ap.PenetrationScale > 1.3f && !sub.IsSupersonicCapable, "AP must boost pen and Subsonic must be subsonic");
            bool jammed = true; float cd = 0f;
            Assert(AdvancedBallisticsModel.TryTapRackBangClear(ref jammed, ref cd) && !jammed && cd > 0f, "Tap-Rack-Bang must clear jam");
        }

        private static void TestSquadTacticsFormationsVeterancyAndDoctrine()
        {
            Assert(SquadTacticsExtModel.FormatCompassHeading(0f).StartsWith("N"), "0 deg must format as N");
            Assert(SquadTacticsExtModel.FormatCompassHeading(90f).StartsWith("E"), "90 deg must format as E");
            SquadTacticsExtModel.ComputeFormationOffset(SquadFormationKind.Wedge, 0, 3f, out float rx, out float fz);
            Assert(rx > 0f && fz < 0f, "Wedge slot 0 must be right-rear");
            var elite = SquadTacticsExtModel.GetVeterancyBonuses(6);
            Assert(elite.Rank == VeterancyRank.Elite && elite.AccuracyMult > 1.2f, "6 kills must promote soldier to Elite");
            Assert(SquadTacticsExtModel.CanBotSpotMine(6, 4.5f, false), "Elite bot must spot mine at 4.5m in daylight");
            Assert(!SquadTacticsExtModel.CanBotSpotMine(0, 4.5f, false), "Recruit must not spot mine at 4.5m");
            var sniperDoc = SquadTacticsExtModel.GetWeaponRangeDoctrine("SVD");
            var cqbDoc = SquadTacticsExtModel.GetWeaponRangeDoctrine("Saiga-12K");
            Assert(sniperDoc.MinPreferredDist > cqbDoc.MaxPreferredDist, "Sniper doctrine must keep greater distance than shotgun");
            Assert(SquadTacticsExtModel.ShouldDropProneForCounterBattery(15f), "Artillery impact within 25m must trigger prone scatter");
        }

        private static void TestCombatImmersionTinnitusVignetteAndVehicles()
        {
            var tin = CombatImmersionModel.TriggerBlastTinnitus(0f, 5f, 8f);
            Assert(tin.Intensity01 > 0.4f && tin.VolumeDucking01 > 0.2f, "Close blast must induce tinnitus & ducking");
            var dec = CombatImmersionModel.DecayTinnitus(tin.Intensity01, 2f);
            Assert(dec.Intensity01 < tin.Intensity01, "Tinnitus must decay over time");
            var vig = CombatImmersionModel.ComputeShockVignette(3, 145f, 1.0f);
            Assert(vig.DarkEdgeAlpha > 0.4f && vig.RedPulseAlpha > 0.1f, "ATLS Stage 3 shock must drive dark+red vignette");
            var rec = CombatImmersionModel.ComputeVehicleGunRecoil(125f, 0f);
            Assert(rec.PitchKickDeg < -2.0f, "125mm tank cannon must pitch hull backward");
            Assert(CombatImmersionModel.ApplyVehicleFieldRepair(500f, 1000f) == 750f, "Field repair must restore +25% max HP");
            int salvos = 2;
            Assert(CombatImmersionModel.CanFireVehicleSmokeSalvo(ref salvos) && salvos == 1, "Tucha launcher must decrement salvos");
        }

        private static void TestPerformanceGovernorAndRamGuard()
        {
            var low = PerformanceGovernorModel.Evaluate(35f, 1500f, GovernorTier.Balanced, 0f);
            Assert(low.Tier == GovernorTier.Performance && low.ScanRateMultiplier < 1f && low.ShadowDistanceMeters < 55f,
                "Low FPS <45 must shift governor to Performance tier");
            var ram = PerformanceGovernorModel.Evaluate(62f, 2250f, GovernorTier.Balanced, 0f);
            Assert(ram.TriggerRamCleanup, "RAM >= 2100MB must trigger RAM guard cleanup");
            float ema = PerformanceGovernorModel.StepEmaFps(60f, 40f);
            Assert(ema < 60f && ema > 55f, "EMA FPS smoothing must step smoothly");
        }

        private static void TestRustV270BatchWindSmokeAndMineKernels()
        {
            // 1. Batch Wind Ballistics
            float[] pos = { 0f, 2f, 0f };
            float[] vel = { 0f, 0f, 800f };
            float[] drag = { 0.0005f };
            NativeRustBridge.BatchWindBallistics(pos, vel, drag, 1, 0.1f, 9.81f, 10f, 0f);
            Assert(pos[2] > 70f && vel[0] > 0f && vel[1] < 0f, "Wind ballistics kernel must advance Z, apply gravity & +X crosswind drift");

            // 2. Batch 3D Smoke Occlusion
            float[] rays = { 0f, 1.5f, 0f, 0f, 1.5f, 20f, 15f, 1.5f, 0f, 15f, 1.5f, 20f };
            float[] clouds = { 0f, 1.5f, 10f, 5.5f, 0.95f };
            byte[] blocked = new byte[2];
            NativeRustBridge.BatchSmokeOcclusion(rays, 2, clouds, 1, 0.55f, blocked);
            Assert(blocked[0] == 1 && blocked[1] == 0, "Batch smoke occlusion must block ray 0 through cloud and leave ray 1 clear");

            // 3. Batch Mine Triggers (AT mine ignores infantry, triggers on vehicle)
            float[] mines = { 0f, 0f, 0f, 2.5f, 1f }; // AT-only mine
            float[] targets = { 0.5f, 0f, 0.5f, 0f, 1.0f, 0f, 1.0f, 1f }; // target 0=infantry, target 1=vehicle
            int[] trig = new int[1];
            NativeRustBridge.BatchMineTriggers(mines, 1, targets, 2, trig);
            Assert(trig[0] == 1, $"AT mine must ignore infantry (idx 0) and trigger on vehicle (idx 1), got {trig[0]}");
        }

        private static void TestAirSupportGunshipAndManpadsModel()
        {
            var pose = AirSupportModel.ComputeOrbitPose(0f, 0f, 0f, 38f, 29f, 0.24f);
            Assert(Math.Abs(pose.X - 38f) < 0.01f && pose.Y == 29f && pose.RollBankDeg < 0f,
                "Mi-24P orbit must maintain radius, altitude & inward bank angle");

            ManpadsLockState lk = default;
            for (int i = 0; i < 20; i++) lk = AirSupportModel.StepManpadsLock(lk.LockProgress01, true, 90f, 0.12f);
            Assert(lk.IsLocked && lk.SeekerToneHz > 1500f, "Igla-S seeker must achieve 100% IR lock after ~2.0s");

            float decoy3 = AirSupportModel.ComputeFlareDecoyChance(3, 30f);
            float decoy0 = AirSupportModel.ComputeFlareDecoyChance(0, 30f);
            Assert(decoy0 == 0f && decoy3 > 0.5f && decoy3 <= 0.72f, "Active flares must provide realistic IR decoy chance");
            Assert(AirSupportModel.ShouldGunshipPopFlares(0.9f, true, 0f, 6), "Gunship must pop flares on incoming missile");
        }

        private static void TestFragmentationAndRustV280Kernel()
        {
            // Target 0: open at 3m (cover=0); Target 1: behind wall at 3m (cover=1.0)
            float[] targets = { 3f, 0f, 0f, 0f, 3f, 0f, 0f, 1.0f };
            float[] frag = new float[2];
            float[] overp = new float[2];
            float indoorMult = FragmentationModel.GetIndoorBarotraumaMultiplier(2);
            NativeRustBridge.BatchFragmentationEval(0f, 0f, 0f, 10f, 8f, indoorMult, targets, 2, frag, overp);

            Assert(frag[0] > 30f && frag[1] < frag[0] * 0.15f, "Solid cover must block >85% of primary fragmentation");
            Assert(overp[0] > 0.55f && overp[1] > 0.25f, "Indoor overpressure must remain dangerous & wrap partially around cover");

            var openTrauma = FragmentationModel.ComputeTargetTrauma(frag[0], overp[0], false);
            var armoredTrauma = FragmentationModel.ComputeTargetTrauma(frag[0], overp[0], true);
            Assert(openTrauma.BleedMlPerSec > 0f && openTrauma.CausesKnockdown && armoredTrauma.FragDamage < openTrauma.FragDamage,
                "Fragmentation trauma must cause bleeding/knockdown and respect body armor");
        }

        private static void TestFpvKamikazeDroneModel()
        {
            var fresh = FpvDroneModel.EvaluateLinkAndBattery(1f, 30f, false);
            Assert(fresh.BatteryVolts > 16.4f && fresh.RssiPercent > 99f && !fresh.LinkLost, "Close FPV drone must have full RSSI & high LiPo voltage");

            var ew = FpvDroneModel.EvaluateLinkAndBattery(5f, 40f, true);
            Assert(ew.StaticNoise01 >= 0.8f && ew.RssiPercent < 25f, "EW jammer dome must degrade FPV analog video RSSI");

            var far = FpvDroneModel.EvaluateLinkAndBattery(5f, 175f, false);
            Assert(far.LinkLost, "Exceeding 165m max range must trigger link loss");
            Assert(FpvDroneModel.ShouldDetonateOnImpact(25f, 0.8f), "High-speed contact must trigger shaped-charge warhead");
        }

        private static void TestFireSpreadAndRainExtinguishModel()
        {
            var dry = FireSpreadModel.StepFireZone(2f, 10f, isRaining: false, dt: 1f);
            var rain = FireSpreadModel.StepFireZone(2f, 10f, isRaining: true, dt: 1f);
            Assert(rain.RemainingSec < dry.RemainingSec - 1.5f && rain.Intensity01 < dry.Intensity01,
                "Rain must extinguish fire 2.8x faster and dampen intensity");

            float dmgCenter = FireSpreadModel.ComputeBurnDamageAtDistance(0.2f, 3.2f, dry.DpsAtCenter, 0.5f);
            float dmgOut = FireSpreadModel.ComputeBurnDamageAtDistance(4.0f, 3.2f, dry.DpsAtCenter, 0.5f);
            Assert(dmgCenter > 5f && dmgOut == 0f, "Fire must burn inside radius and deal 0 damage outside");
        }

        private static void TestAtgmTopAttackLockAndBackblastModel()
        {
            var partial = AtgmModel.StepLockOn(0f, true, 95f, AtgmAttackMode.TopAttack, 0.8f);
            Assert(partial.LockProgress01 > 0.45f && !partial.IsLocked, "ATGM lock must progress smoothly over 1.6s");
            var locked = AtgmModel.StepLockOn(partial.LockProgress01, true, 95f, AtgmAttackMode.TopAttack, 0.9f);
            Assert(locked.IsLocked && locked.TargetRangeM == 95f, "ATGM must lock after 1.6s within 12..280m");

            var tooClose = AtgmModel.StepLockOn(0.5f, true, 6f, AtgmAttackMode.Direct, 0.5f);
            Assert(!tooClose.IsLocked && tooClose.LockProgress01 < 0.5f, "ATGM must reject targets closer than 12m arming distance");

            SimVec3 loftPoint = AtgmModel.ComputeGuidancePoint(new SimVec3(0f, 2f, 0f), new SimVec3(0f, 0f, 80f), AtgmAttackMode.TopAttack, false, out bool climbed);
            Assert(!climbed && loftPoint.Y >= 18f, "Top-Attack ATGM must loft upward to +18.5m apex");

            SimVec3 divePoint = AtgmModel.ComputeGuidancePoint(new SimVec3(0f, 18f, 65f), new SimVec3(0f, 0f, 80f), AtgmAttackMode.TopAttack, false, out bool climbedNow);
            Assert(climbedNow && divePoint.Y <= 2.0f, "Top-Attack ATGM must transition to terminal dive near target");

            float topDmg = AtgmModel.ComputeArmorDamagePower(AtgmModel.BaseWarheadPower, AtgmAttackMode.TopAttack, true);
            float directDmg = AtgmModel.ComputeArmorDamagePower(AtgmModel.BaseWarheadPower, AtgmAttackMode.Direct, false);
            Assert(topDmg > directDmg * 1.5f, "Top-Attack roof hit must deal significantly higher armor damage than direct hit");

            float behind = AtgmModel.EvaluateBackblastHazard(new SimVec3(0f, 1f, 0f), new SimVec3(0f, 0f, 1f), new SimVec3(0f, 1f, -3.0f));
            float inFront = AtgmModel.EvaluateBackblastHazard(new SimVec3(0f, 1f, 0f), new SimVec3(0f, 0f, 1f), new SimVec3(0f, 1f, 3.0f));
            Assert(behind > 0.45f && inFront == 0f, "ATGM backblast must hit rear cone only");
        }

        private static void TestCombatStaminaHoldBreathAndEncumbranceModel()
        {
            Assert(CombatStaminaModel.EstimateWeaponWeightKg("Barrett M82 .50 BMG") > 12f, "Heavy anti-materiel rifle must have high encumbrance weight");
            Assert(CombatStaminaModel.EstimateWeaponWeightKg("Glock 19") < 2f, "Sidearm must be lightweight");

            var s = CombatStaminaState.CreateFresh();
            var holding = CombatStaminaModel.Step(s, 0f, false, true, true, 3.7f, 0f, 0.1f);
            Assert(holding.IsHoldingBreath && holding.SwayMultiplier <= 0.25f, "Holding breath while aiming must reduce sway by ~78%");

            // Sprint until exhausted with heavy weapon
            for (int i = 0; i < 120; i++)
                s = CombatStaminaModel.Step(s, 5.2f, true, false, false, 13.5f, 0.2f, 0.1f);
            Assert(s.IsExhausted && s.SwayMultiplier > 1.5f && s.HeavyBreathing01 > 0.4f,
                "Prolonged sprinting with heavy rifle must trigger exhaustion, heavy breathing, and high aim sway");

            // Cannot hold breath while exhausted
            var tryHoldExhausted = CombatStaminaModel.Step(s, 0f, false, true, true, 13.5f, 0.2f, 0.1f);
            Assert(!tryHoldExhausted.IsHoldingBreath, "Exhausted player cannot steady breath until stamina recovers");
        }

        private static void TestTacticalMinimapProjectionAndFogOfWarModel()
        {
            Assert(TacticalMinimapModel.CycleMode(MinimapDisplayMode.Off) == MinimapDisplayMode.Compact, "Off cycles to Compact");
            Assert(TacticalMinimapModel.CycleMode(MinimapDisplayMode.Compact) == MinimapDisplayMode.Expanded, "Compact cycles to Expanded");
            Assert(TacticalMinimapModel.CycleMode(MinimapDisplayMode.Expanded) == MinimapDisplayMode.Off, "Expanded cycles to Off");

            // Target 30m directly ahead when player faces East (+X, yaw=90 deg) -> should project straight up (+Y) in heading-up mode
            var aheadEast = TacticalMinimapModel.ProjectWorldToMinimap(0f, 0f, 90f, 30f, 0f, 60f, headingUp: true);
            Assert(Math.Abs(aheadEast.NormX) < 0.02f && Math.Abs(aheadEast.NormY - 0.5f) < 0.02f && !aheadEast.ClampedToEdge,
                "Target 30m ahead facing East must map to (0, +0.5) on heading-up ATAK radar");

            var farTarget = TacticalMinimapModel.ProjectWorldToMinimap(0f, 0f, 0f, 200f, 0f, 60f, headingUp: false);
            Assert(farTarget.ClampedToEdge && Math.Abs(farTarget.NormX - 1f) < 0.01f, "Out-of-range blip must clamp cleanly to radar rim");

            Assert(!TacticalMinimapModel.ShouldShowEnemyBlip(45f, false, false), "Distant occluded enemy must stay hidden in fog of war");
            Assert(TacticalMinimapModel.ShouldShowEnemyBlip(14f, false, false), "Close enemy (<18m) must appear via acoustic sense");
            Assert(TacticalMinimapModel.ShouldShowEnemyBlip(80f, false, true), "Recon/radar must reveal distant enemy");
        }

        private static void TestAirdropParachuteDescentAndResupplyModel()
        {
            var mid = AirdropSupplyModel.StepParachuteDescent(new SimVec3(0f, 30f, 0f), 0f, windX: 6f, windZ: 0f, elapsedSec: 1.0f, dt: 0.1f);
            Assert(mid.Phase == AirdropPhase.Descending && !mid.JustLanded && mid.Position.Y < 30f && mid.Position.X > 0.1f,
                "Parachute crate must descend smoothly and drift with wind");

            var land = AirdropSupplyModel.StepParachuteDescent(new SimVec3(2f, 0.7f, 0f), 0f, windX: 2f, windZ: 0f, elapsedSec: 8.5f, dt: 0.1f);
            Assert(land.Phase == AirdropPhase.Landed && land.JustLanded && land.SwayRollDeg == 0f,
                "Crate reaching groundY+0.55m must trigger touchdown and zero sway");

            var supply = AirdropSupplyModel.ComputeResupply(currentSpareMags: 2, targetSpareMags: 6, currentAtgm: 1, maxAtgm: 3, needsMedical: true);
            Assert(supply.MagazinesAdded == 4 && supply.AtgmMissilesAdded == 2 && supply.HealedPlayer,
                "Airdrop resupply must refill missing magazines, ATGM missiles, and heal player");
        }

        private static void TestTacticalPingContextAndFadeModel()
        {
            Assert(TacticalPingModel.ClassifyPingTarget(true, true, true) == TacticalPingKind.ArmorThreat, "Armor must take priority in ping classification");
            Assert(TacticalPingModel.ClassifyPingTarget(false, true, true) == TacticalPingKind.EnemyContact, "Enemy must take priority over medic/move");
            Assert(TacticalPingModel.ClassifyPingTarget(false, false, true) == TacticalPingKind.MedicNeeded, "Wounded friendly must classify as MedicNeeded");
            Assert(TacticalPingModel.ClassifyPingTarget(false, false, false) == TacticalPingKind.MoveRally, "Open ground must classify as MoveRally");

            var mid = TacticalPingModel.StepPing(10f, 1f);
            Assert(!mid.Expired && mid.Alpha01 == 1f, "Mid-life ping must have full alpha");
            var fading = TacticalPingModel.StepPing(2.0f, 0.5f);
            Assert(!fading.Expired && fading.Alpha01 > 0.4f && fading.Alpha01 < 0.6f, "Ping in final 3s must fade smoothly");
            var done = TacticalPingModel.StepPing(0.2f, 0.5f);
            Assert(done.Expired && done.Alpha01 == 0f, "Expired ping must clear cleanly");
        }

        private static void TestNightVisionBatteryAndAutoGateModel()
        {
            Assert(NightVisionModel.CycleMode(NvgTubeMode.Off) == NvgTubeMode.GreenP43, "Off cycles to Green P43");
            Assert(NightVisionModel.CycleMode(NvgTubeMode.GreenP43) == NvgTubeMode.WhitePhosphor, "Green P43 cycles to White Phosphor");
            Assert(NightVisionModel.CycleMode(NvgTubeMode.WhitePhosphor) == NvgTubeMode.Off, "White Phosphor cycles to Off");

            var s = NvgRuntimeState.CreateFresh();
            s.Mode = NvgTubeMode.WhitePhosphor;
            var normal = NightVisionModel.Step(s, 0f, 0.1f);
            Assert(normal.EffectiveGain > 1.05f && normal.Battery01 < 1f, "Active WP45 NVG must boost gain and drain battery slowly");

            var flashed = NightVisionModel.Step(normal, 0.95f, 0.1f);
            Assert(flashed.AutoGateBloom01 >= 0.9f && flashed.EffectiveGain < normal.EffectiveGain * 0.55f,
                "Bright flash must trigger NVG auto-gating bloom protection");

            var recovered = flashed;
            for (int i = 0; i < 20; i++) recovered = NightVisionModel.Step(recovered, 0f, 0.1f);
            Assert(recovered.AutoGateBloom01 < 0.05f && recovered.EffectiveGain > 1.0f,
                "NVG auto-gate bloom must recover cleanly after flash");
        }

        private static void TestUnderbarrelLauncherArcAndArmingModel()
        {
            Assert(UnderbarrelLauncherModel.CycleAmmo(UglAmmoKind.Vog25Frag) == UglAmmoKind.Gdm40Smoke, "VOG-25 cycles to GDM-40 Smoke");
            Assert(UnderbarrelLauncherModel.CycleAmmo(UglAmmoKind.Gdm40Smoke) == UglAmmoKind.Vg40Incendiary, "Smoke cycles to Incendiary");
            Assert(UnderbarrelLauncherModel.CycleAmmo(UglAmmoKind.Vg40Incendiary) == UglAmmoKind.Vog25Frag, "Incendiary cycles back to VOG-25");

            var pos = new SimVec3(0f, 1.5f, 0f);
            var vel = new SimVec3(0f, 10f, 75f);
            var closeStep = UnderbarrelLauncherModel.StepProjectile(pos, vel, 0f, 0f, 0f, 0.1f);
            Assert(!closeStep.IsArmed && closeStep.TraveledMeters < 12f && closeStep.Velocity.Y < vel.Y,
                "40mm round must NOT arm before 12m safety distance and must experience gravity drop");

            var armedStep = UnderbarrelLauncherModel.StepProjectile(closeStep.Position, closeStep.Velocity, closeStep.TraveledMeters, 2f, 0f, 0.1f);
            Assert(armedStep.IsArmed && armedStep.TraveledMeters >= 12f, "40mm round must arm cleanly after passing 12m");
        }

        private static void TestBallisticShieldDurabilityAndStrobeModel()
        {
            var s = BallisticShieldState.CreateFresh();
            s.Deployed = true;
            s.StrobeActive = true;

            // Rifle hits degrade shield gradually and crack viewport
            for (int i = 0; i < 6; i++) s = BallisticShieldModel.ApplyImpact(s, 2.1f, isExplosive: false);
            Assert(s.Deployed && s.BlockedHits == 6 && s.Durability01 < 0.7f && s.CrackTier >= ShieldViewportCrackTier.LightCracks,
                "BR-5 shield must stop multiple rifle hits while progressing viewport crack tiers");

            // Heavy explosive impacts shatter shield and auto-stow
            for (int i = 0; i < 3; i++) s = BallisticShieldModel.ApplyImpact(s, 5.0f, isExplosive: true);
            Assert(!s.Deployed && s.Durability01 <= 0.01f && s.CrackTier == ShieldViewportCrackTier.Shattered,
                "Repeated explosive hits must shatter shield and force stow");

            Assert(BallisticShieldModel.EvaluateStrobePulseOn(0.01f, true), "14Hz strobe must pulse ON in active half-cycle");
            Assert(!BallisticShieldModel.EvaluateStrobePulseOn(0.05f, true), "14Hz strobe must pulse OFF in dark half-cycle");
            Assert(!BallisticShieldModel.EvaluateStrobePulseOn(0.01f, false), "Disabled strobe must always be OFF");
        }

        private static void TestQaWave1HardeningInvariants()
        {
            string modDir = FindModSourceDirectory();
            string[] allCs = Directory.GetFiles(modDir, "*.cs", SearchOption.AllDirectories);
            var emptyCatchRx = new Regex(@"\bcatch\s*\{\s*\}", RegexOptions.Compiled);
            for (int i = 0; i < allCs.Length; i++)
            {
                string src = File.ReadAllText(allCs[i]);
                Assert(!emptyCatchRx.IsMatch(src), $"Empty silent catch {{ }} forbidden in {Path.GetFileName(allCs[i])}");
            }

            string[] sceneCleanedSystems =
            {
                Path.Combine("Tactics", "AtgmSystem.cs"),
                Path.Combine("Tactics", "FpvDroneSystem.cs"),
                Path.Combine("Weapons", "UnderbarrelLauncherSystem.cs"),
                Path.Combine("Tactics", "NightVisionSystem.cs"),
                Path.Combine("Tactics", "CombatStaminaSystem.cs"),
                Path.Combine("UI", "TacticalMinimapSystem.cs"),
                Path.Combine("Tactics", "BallisticShieldSystem.cs"),
                Path.Combine("Tactics", "TacticalPingSystem.cs"),
                Path.Combine("Tactics", "AirdropSupplySystem.cs"),
                Path.Combine("Tactics", "AirSupportSystem.cs"),
                Path.Combine("Tactics", "FireSpreadSystem.cs"),
                Path.Combine("Tactics", "TacticalEquipmentSystem.cs")
            };
            for (int i = 0; i < sceneCleanedSystems.Length; i++)
            {
                string src = File.ReadAllText(Path.Combine(modDir, sceneCleanedSystems[i]));
                Assert(src.Contains("SceneManager.sceneLoaded += OnSceneLoaded")
                    && src.Contains("SceneManager.sceneLoaded -= OnSceneLoaded"),
                    $"{sceneCleanedSystems[i]} must subscribe/unsubscribe SceneManager.sceneLoaded");
            }

            string minimapSrc = File.ReadAllText(Path.Combine(modDir, "UI", "TacticalMinimapSystem.cs"));
            Assert(minimapSrc.Contains("BlipKind.Ping") && minimapSrc.Contains("GetActivePingPositions"),
                "ATAK minimap must render active 3D squad pings");

            string flashSrc = File.ReadAllText(Path.Combine(modDir, "Weapons", "FlashbangSystem.cs"));
            Assert(flashSrc.Contains("NightVisionSystem.Instance?.NotifyBrightFlash"),
                "Flashbangs must trigger NVG auto-gating bloom");

            string immersionSrc = File.ReadAllText(Path.Combine(modDir, "Audio", "CombatImmersionSystem.cs"));
            Assert(immersionSrc.Contains("NotifyBrightFlash")
                && immersionSrc.Contains("NotifyCombatAdrenaline")
                && immersionSrc.Contains("RegisterShieldImpact"),
                "Explosions must cross-notify NVG, CombatStamina, and BallisticShield");
        }

        private static void TestQaWave2HardeningInvariants()
        {
            string modDir = FindModSourceDirectory();

            // 1. Hotkey collision regressions: Smoke moved to Alt+P (no Alt+G clash with Flashbang), no duplicate Alt+B in TacticalSupportSystem
            string smokeSrc = File.ReadAllText(Path.Combine(modDir, "Tactics", "SmokeConcealmentSystem.cs"));
            Assert(smokeSrc.Contains("(alt && Input.GetKeyDown(KeyCode.P))") && !smokeSrc.Contains("(alt && Input.GetKeyDown(KeyCode.G))"),
                "SmokeConcealmentSystem must use Alt+P instead of colliding with Flashbang Alt+G");

            string supportSrc = File.ReadAllText(Path.Combine(modDir, "Tactics", "TacticalSupportSystem.cs"));
            Assert(supportSrc.Contains("!GameMenu.Blocking") && !supportSrc.Contains("TryBreachDoorAhead"),
                "TacticalSupportSystem must guard against GameMenu.Blocking and must NOT duplicate Alt+B door breach");

            // 2. SceneLoaded cleanup in CombatImmersion, SquadTacticsExt, AdvancedWeaponRealism
            string[] extraSceneSystems =
            {
                Path.Combine("Audio", "CombatImmersionSystem.cs"),
                Path.Combine("Tactics", "SquadTacticsExtSystem.cs"),
                Path.Combine("Weapons", "AdvancedWeaponRealismSystem.cs")
            };
            for (int i = 0; i < extraSceneSystems.Length; i++)
            {
                string src = File.ReadAllText(Path.Combine(modDir, extraSceneSystems[i]));
                Assert(src.Contains("SceneManager.sceneLoaded += OnSceneLoaded")
                    && src.Contains("SceneManager.sceneLoaded -= OnSceneLoaded"),
                    $"{extraSceneSystems[i]} must subscribe/unsubscribe SceneManager.sceneLoaded");
            }

            // 3. Numerical NaN/Infinity guards in Wave 6-9 pure models
            var nanProj = TacticalMinimapModel.ProjectWorldToMinimap(float.NaN, 0f, 0f, 10f, 10f, 60f, true);
            Assert(!float.IsNaN(nanProj.NormX) && !float.IsNaN(nanProj.NormY), "TacticalMinimapModel must reject NaN coordinates");

            var infShield = BallisticShieldModel.ApplyImpact(BallisticShieldState.CreateFresh(), float.PositiveInfinity, false);
            Assert(!float.IsNaN(infShield.Durability01) && infShield.Durability01 >= 0f && infShield.Durability01 <= 1f,
                "BallisticShieldModel must clamp Infinity impact cleanly");
            Assert(!BallisticShieldModel.EvaluateStrobePulseOn(float.PositiveInfinity, true),
                "BallisticShieldModel strobe must return false on Infinity time");

            Assert(AtgmModel.ComputeArmorDamagePower(float.NaN, AtgmAttackMode.TopAttack, true) == 0f,
                "AtgmModel must return 0 damage on NaN power");
        }

        private static void TestQaWave3MegaHardening200Plus()
        {
            // 1. SimMath NaN/Infinity/div0/dt safety invariants
            Assert(SimMath.Sanitize(float.NaN, 1.5f) == 1.5f, "SimMath.Sanitize must replace NaN");
            Assert(SimMath.Sanitize(float.PositiveInfinity, -2f) == -2f, "SimMath.Sanitize must replace +Inf");
            Assert(SimMath.SanitizePositive(-5f, 0f) == 0f, "SimMath.SanitizePositive must clamp negative");
            Assert(SimMath.SafeDiv(10f, 0f, 3f) == 3f, "SimMath.SafeDiv must guard divide-by-zero");
            Assert(SimMath.SafeDiv(float.NaN, 2f, 0f) == 0f, "SimMath.SafeDiv must guard NaN numerator");
            Assert(SimMath.SafeDt(float.NaN) == 0f && SimMath.SafeDt(-1f) == 0f && SimMath.SafeDt(5f, 0.05f) == 0.05f,
                "SimMath.SafeDt must sanitize NaN/negative/spike dt");
            Assert(SimMath.Clamp(float.NaN, 2f, 5f) == 2f, "SimMath.Clamp must return min on NaN");
            Assert(SimMath.Clamp01(float.PositiveInfinity) == 0f, "SimMath.Clamp01 must return 0 on Inf");
            Assert(!float.IsNaN(SimMath.Exp(float.PositiveInfinity)) && !float.IsInfinity(SimMath.Exp(1000f)),
                "SimMath.Exp must never overflow to Infinity");
            Assert(SimMath.Sqrt(-10f) == 0f && SimMath.Sqrt(float.NaN) == 0f, "SimMath.Sqrt must return 0 on negative/NaN");

            // 2. Hardened Simulation models reject NaN/Infinity cleanly
            var shockV = CombatImmersionModel.ComputeShockVignette(3, float.NaN, float.PositiveInfinity);
            Assert(!float.IsNaN(shockV.DarkEdgeAlpha) && !float.IsNaN(shockV.RedPulseAlpha),
                "CombatImmersionModel.ComputeShockVignette must not return NaN");
            var tinV = CombatImmersionModel.DecayTinnitus(float.NaN, float.PositiveInfinity);
            Assert(!float.IsNaN(tinV.Intensity01) && !float.IsNaN(tinV.VolumeDucking01),
                "CombatImmersionModel.DecayTinnitus must not return NaN");
            Assert(!float.IsNaN(FireSpreadModel.ComputeBurnDamageAtDistance(float.NaN, float.PositiveInfinity, float.NaN, float.PositiveInfinity)),
                "FireSpreadModel.ComputeBurnDamageAtDistance must not return NaN");
            Assert(!float.IsNaN(PerformanceGovernorModel.StepEmaFps(float.NaN, float.PositiveInfinity)),
                "PerformanceGovernorModel.StepEmaFps must not return NaN");
            Assert(!float.IsNaN(WeaponBallisticsDatabase.ComputeDropMetersAtRange(float.NaN, float.PositiveInfinity, float.NaN)),
                "WeaponBallisticsDatabase.ComputeDropMetersAtRange must not return NaN");
            Assert(!float.IsNaN(SmokeConcealmentModel.ComputeLifecycleDensity(float.NaN, float.PositiveInfinity)),
                "SmokeConcealmentModel.ComputeLifecycleDensity must not return NaN");

            // 3. Static codebase hardening invariants (zero regressions)
            string modDir = FindModSourceDirectory();
            string[] csFiles = Directory.GetFiles(modDir, "*.cs", SearchOption.AllDirectories);
            int rawCamMain = 0;
            int rawLookRot = 0;
            int rawAwakeNoGuard = 0;
            int rawTexNoHide = 0;

            foreach (string file in csFiles)
            {
                if (Path.GetFileName(file).Equals("ModCameraUtil.cs", StringComparison.OrdinalIgnoreCase)) continue;
                string txt = File.ReadAllText(file);
                string[] lines = txt.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
                foreach (string rawLine in lines)
                {
                    string trim = rawLine.TrimStart();
                    if (trim.StartsWith("//")) continue;
                    if (trim.Contains("Camera.main")) rawCamMain++;
                    if (trim.Contains("Quaternion.LookRotation(")) rawLookRot++;
                    if (trim.Contains("new Texture2D(1, 1);")) rawTexNoHide++;
                }
                if (System.Text.RegularExpressions.Regex.IsMatch(txt, @"void Awake\(\)\s*\{\s*Instance\s*=\s*this;"))
                    rawAwakeNoGuard++;
            }

            Assert(rawCamMain == 0, $"Expected 0 raw Camera.main calls outside ModCameraUtil, found {rawCamMain}");
            Assert(rawLookRot == 0, $"Expected 0 raw Quaternion.LookRotation calls outside ModCameraUtil, found {rawLookRot}");
            Assert(rawAwakeNoGuard == 0, $"Expected 0 singletons missing duplicate Awake guard, found {rawAwakeNoGuard}");
            Assert(rawTexNoHide == 0, $"Expected 0 Texture2D(1,1) missing HideAndDontSave, found {rawTexNoHide}");

            string immersionSrc = File.ReadAllText(Path.Combine(modDir, "Audio", "CombatImmersionSystem.cs"));
            Assert(immersionSrc.Contains("GameMenu.Blocking") && immersionSrc.Contains("ModUI.IsAnyWindowOpen"),
                "CombatImmersionSystem.OnGUI must respect GameMenu.Blocking and ModUI.IsAnyWindowOpen");

            string dynBloodSrc = File.ReadAllText(Path.Combine(modDir, "Tactics", "DynamicBloodAndDamageSystem.cs"));
            Assert(dynBloodSrc.Contains("renderQueue = 3010") && dynBloodSrc.Contains("HideFlags.HideAndDontSave"),
                "DynamicBloodAndDamageSystem.sharedSoakMat must have HideFlags.HideAndDontSave");
        }

        private static void TestQaWave4GameplayAndPerfHardening()
        {
            // 1. SimVec3 div0 / NaN / Infinity safety
            SimVec3 nanVec = new SimVec3(float.NaN, 1f, float.PositiveInfinity);
            Assert(nanVec.Magnitude == 0f && nanVec.FlatMagnitude == 0f, "SimVec3 Magnitude must return 0 on NaN/Inf");
            SimVec3 normNan = nanVec.Normalized();
            Assert(!float.IsNaN(normNan.X) && !float.IsNaN(normNan.Y) && !float.IsNaN(normNan.Z),
                "SimVec3.Normalized must never return NaN");
            SimVec3 divZero = new SimVec3(5f, 3f, 2f) / 0f;
            Assert(divZero.X == 0f && divZero.Y == 0f && divZero.Z == 0f, "SimVec3 / 0 must return Zero");
            SimVec3 divNan = new SimVec3(5f, 3f, 2f) / float.NaN;
            Assert(divNan.X == 0f && divNan.Y == 0f && divNan.Z == 0f, "SimVec3 / NaN must return Zero");
            Assert(!float.IsNaN(SimVec3.AngleDeg(nanVec, SimVec3.Forward)), "SimVec3.AngleDeg must be finite on NaN");
            Assert(!float.IsNaN(SimVec3.FlatAngleDeg(nanVec, SimVec3.Forward)), "SimVec3.FlatAngleDeg must be finite on NaN");

            // 2. NativeRustBridge FFI bounds / null / NaN guards (zero crash / zero throw)
            Assert(NativeRustBridge.DeformMeshVertices(new float[2], 1, 0, 0, 0, 0, 1, 0, 1f, 0.2f, 0.05f, 1.4f) == 0,
                "DeformMeshVertices must reject undersized buffer");
            Assert(NativeRustBridge.DeformMeshVertices(new float[3], 1, float.NaN, 0, 0, 0, 1, 0, 1f, 0.2f, 0.05f, 1.4f) == 0,
                "DeformMeshVertices must reject NaN hit");
            Assert(!NativeRustBridge.RecalculateNormals(new float[3], 1, new int[3], 3, new float[2]),
                "RecalculateNormals must reject undersized normalsOutXyz");
            NativeRustBridge.BatchBallisticStep(new float[3], new float[2], new float[1], 1, 0.016f);
            NativeRustBridge.BatchBallisticStep(new float[3], new float[3], new float[1], 1, float.NaN);
            NativeRustBridge.BatchNearestThreats(new float[2], new int[1], new byte[1], 1, float.NaN, null, null, null);
            NativeRustBridge.BatchStepPhysiology(new float[1], new float[1], null, new byte[1], new byte[1], new float[1],
                new float[1], new float[1], new float[1], new byte[1], 1, 0.05f);
            NativeRustBridge.BatchWindBallistics(new float[3], new float[3], new float[1], 1, 0.016f, 9.81f, float.NaN, 0f);
            NativeRustBridge.BatchSmokeOcclusion(new float[6], 1, new float[2], 1, 0.5f, new byte[1]);
            NativeRustBridge.BatchMineTriggers(new float[5], 1, new float[2], 1, new int[1]);
            NativeRustBridge.BatchFragmentationEval(float.NaN, 0, 0, 5f, 10f, 1f, new float[4], 1, new float[1], new float[1]);

            // 3. Source-level invariants for Wave 4 gameplay + HUD perf fixes
            string modDir = FindModSourceDirectory();
            string[] hudRepaintFiles =
            {
                Path.Combine("Audio", "CombatImmersionSystem.cs"),
                Path.Combine("Optimization", "PerformanceGovernorSystem.cs"),
                Path.Combine("Tactics", "AirSupportSystem.cs"),
                Path.Combine("Tactics", "AtgmSystem.cs"),
                Path.Combine("Tactics", "BallisticShieldSystem.cs"),
                Path.Combine("Tactics", "CombatStaminaSystem.cs"),
                Path.Combine("Tactics", "FpvDroneSystem.cs"),
                Path.Combine("Tactics", "NightVisionSystem.cs"),
                Path.Combine("Tactics", "SquadTacticsExtSystem.cs"),
                Path.Combine("Tactics", "TacticalEquipmentSystem.cs"),
                Path.Combine("Tactics", "TacticalPingSystem.cs"),
                Path.Combine("UI", "TacticalMinimapSystem.cs"),
                Path.Combine("Weapons", "AdvancedWeaponRealismSystem.cs"),
                Path.Combine("Weapons", "UnderbarrelLauncherSystem.cs")
            };
            foreach (string rel in hudRepaintFiles)
            {
                string src = File.ReadAllText(Path.Combine(modDir, rel));
                Assert(src.Contains("EventType.Repaint"), $"{rel} OnGUI must guard with EventType.Repaint");
            }

            string squadCoord = File.ReadAllText(Path.Combine(modDir, "Tactics", "TacticalCombatManager.SquadCoord.cs"));
            Assert(squadCoord.Contains("if (st.CurrentlyStuck)") && squadCoord.Contains("if (moved >= 1.1f)") && squadCoord.Contains("ReleaseCover(b)"),
                "TacticalCombatManager.SquadCoord.UpdateAntiStuck must preserve LastProgressPos while CurrentlyStuck and release cover on Level 3");

            string navPatch = File.ReadAllText(Path.Combine(modDir, "Tactics", "TacticalPatches.Navigation.cs"));
            Assert(navPatch.Contains("lastPathAt + 0.28f") && navPatch.Contains("lastPathAt + 0.35f"),
                "TacticalPatches.Navigation must apply anti-ping-pong hysteresis on goalDeltaSq replans and OrdersIssued");

            string flashSrc = File.ReadAllText(Path.Combine(modDir, "Weapons", "FlashbangSystem.cs"));
            Assert(flashSrc.Contains("ResetFlashOverlay();") && flashSrc.Contains("Destroy(cachedBodyMat)"),
                "FlashbangSystem.OnDestroy must reset overlay and destroy cached materials");
        }

        private static void TestUserRequestedOverhaul()
        {
            // 1. OperatorLoadoutModel: 5 presets, round-trip serialization, sanitization & stat deltas
            var store = new OperatorPresetStoreData();
            store.EnsureSlots();
            Assert(store.Slots.Length == OperatorLoadoutModel.PresetSlotCount, "Must have 5 operator preset slots");
            store.ActiveSlot = 2;
            store.Slots[2].Callsign = "ВЕКТОР-99";
            store.Slots[2].PrimaryWeaponId = "asval";
            store.Slots[2].Muzzle = 2; // Heavy Suppressor
            store.Slots[2].Grip = 1;   // Vertical Grip
            store.Slots[2].ArmorTier = 3; // Juggernaut
            store.Slots[2].GrenadeCount = 99; // Should sanitize to 6

            string serialized = OperatorLoadoutModel.SerializeStore(store);
            var restored = OperatorLoadoutModel.DeserializeStore(serialized);
            Assert(restored.ActiveSlot == 2, "ActiveSlot must round-trip cleanly");
            Assert(restored.ActiveProfile.Callsign == "ВЕКТОР-99", "Callsign must round-trip cleanly");
            Assert(restored.ActiveProfile.PrimaryWeaponId == "asval", "PrimaryWeaponId must round-trip cleanly");
            Assert(restored.ActiveProfile.GrenadeCount == 6, "GrenadeCount must clamp to <= 6 on Sanitize");

            OperatorStatSummary stats = OperatorLoadoutModel.EvaluateStats(restored.ActiveProfile);
            Assert(stats.StealthDelta > 40f, "Heavy Suppressor must strongly boost Stealth delta");
            Assert(stats.RecoilDelta > 20f, "Heavy Suppressor + Vertical Grip must boost RecoilControl delta");
            Assert(stats.EffectiveMaxHp >= 200f && stats.MoveSpeedMult < 0.90f, "Juggernaut tier must grant >=200 HP with speed tradeoff");

            // 1b. Verify Arena Breakout Gunsmith hover comparison diff
            var naked = restored.ActiveProfile.Clone();
            naked.Muzzle = 0;
            naked.Grip = 0;
            OperatorStatSummary nakedStats = OperatorLoadoutModel.EvaluateStats(naked);
            OperatorStatDiff diff = OperatorLoadoutModel.CompareStats(nakedStats, stats);
            Assert(diff.HasAnyChange && diff.StealthDiff > 35f && diff.RecoilDiff > 15f,
                $"CompareStats must report positive Stealth/Recoil diff when mounting suppressor+grip (stealth={diff.StealthDiff:0.0}, recoil={diff.RecoilDiff:0.0})");

            // 2. Verify converted 3D .dwmesh packs exist and have valid DWM1 headers
            string modDir = FindModSourceDirectory();
            string repoRoot = Path.GetFullPath(Path.Combine(modDir, "..", ".."));
            string weaponsDir = Path.Combine(repoRoot, "DummyWar Alpha 0.0.5 Hotfix1", "BepInEx", "plugins", "DummyWarMod", "Assets", "Weapons");
            string attDir = Path.Combine(repoRoot, "DummyWar Alpha 0.0.5 Hotfix1", "BepInEx", "plugins", "DummyWarMod", "Assets", "Attachments");
            Assert(Directory.Exists(weaponsDir) && Directory.Exists(attDir), "Assets/Weapons and Assets/Attachments directories must exist");

            string[] wFiles = Directory.GetFiles(weaponsDir, "weapon_*.dwmesh");
            string[] aFiles = Directory.GetFiles(attDir, "att_*.dwmesh");
            Assert(wFiles.Length >= 24, $"Expected >=24 converted weapon .dwmesh files, got {wFiles.Length}");
            Assert(aFiles.Length >= 13, $"Expected >=13 converted attachment .dwmesh files, got {aFiles.Length}");

            foreach (string f in wFiles)
            {
                byte[] hdr = File.ReadAllBytes(f);
                Assert(hdr.Length > 64 && hdr[0] == (byte)'D' && hdr[1] == (byte)'W' && hdr[2] == (byte)'M' && hdr[3] == (byte)'1',
                    $"Invalid DWM1 header in {Path.GetFileName(f)}");
            }
        }
    }
}
