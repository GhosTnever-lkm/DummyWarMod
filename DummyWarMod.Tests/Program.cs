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
    internal static partial class Program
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

            Run("Reflex windows and attachment import", TestOpticWindows);
            Run("Optics: DWM1 calibration alignment & seating invariants", TestOpticCalibrationModelInvariants);
            Run("Controls: Lean Q/E never triggers weapon pickup", TestPickupKeybindSeparation);
            Run("Campaign: invalid outcome and last-good backup", TestCampaignOutcomeRecovery);
            Run("Mission placement: reset, stale frames and start", TestMissionPlacementLifecycle);
            Run("Firing range: scene-scoped sandbox settings", TestFiringRangeLifecycle);
            Run("AI: WeaponPickupArbiter blocks drop-pickup-drop loops", TestWeaponPickupArbiterNoLoops);
            Run("Operator: 12-slot customization, gear weight & INI compat", TestOperator12SlotCustomizationAndWeight);
            Run("Arsenal: models and foreend", ArsenalPass);
            Run("Sound: weapon banks", TestSoundPassWeaponBanks);
            Run("Sound: spatial mix", TestSoundPassSpatialMix);
            Run("Sound: event budget", TestSoundPassEventBudget);
            Run("Real bullets: flight", TestRealFlight);
            Run("Real bullets: barriers and ricochets", TestRealBarriers);
            Run("Real bullets: armour, tissue, sound", TestRealArmorAndTissue);
            Run("Bots: terrain memory", TestTerrainMemory);
            Run("Bots: individual styles", TestBotStyles);
            Run("Barrier budget", TestPhysicsBarrierBudget);
            Run("Blast exposure", TestPhysicsBlastExposure);
            Run("Mission routes and outcomes", MissionPass);
            Run("Vehicle crew roles", TestVehicleCrewRoles);
            Run("Vehicle mobility", TestVehicleMobility);
            Run("Vehicle models: weld keeps every triangle", TestVehicleMeshWeld);
            Run("Vehicle models: LODs keep the outline", TestVehicleMeshLod);
            Run("Vehicle models: wheels found and pivoted on the axle", TestVehicleWheelDetection);
            Run("Vehicle models: wheel spin, suspension, track scroll", TestVehicleRunningGear);
            Run("Vehicle models: damage look and LOD bands", TestVehicleDamageLook);
            Run("Vehicle models: procedural Kord and Tigr mount", TestVehicleProceduralParts);
            Run("Vehicle models: steer extraction, hull kick and seamed wheels", TestVehicleSteerAndSeams);
            Run("World models: operator tactical gear", TestWorldModelsOperatorGear);
            Run("World models: map props and loose props", TestWorldModelsPropsAndVehicles);
            Run("Loose decorative prop geometry", TestLooseDecorativePropGeometry);
            Run("NPC visual presentation contracts", TestNpcVisualPresentationContracts);
            Run("Visual capture manifest contracts", TestVisualCaptureManifestContracts);
            Run("Generic WAV container bounds: synthetic silent metadata", TestGenericWavContainerBounds);
            Run("TestLab explicit CLI configuration isolation", TestTestLabCliModeIsolation);
            Run("World models: air support, mines and field equipment", TestWorldModelsAirMinesAndEquip);
            Run("Native vehicles: steering never divides by zero, turrets reach the firing window", TestNativeVehicleDriveTuning);
            Run("Slope hold: a standing man does not creep downhill", TestSlopeHold);
            Run("New weapon modules survive saving and have prices", TestNewAttachmentsSurviveSanitize);
            Run("Gunsmith: catalogue is contiguous, priced and saved", TestGunsmithCatalogue);
            Run("Gunsmith: every module has a real trade-off or function", TestGunsmithTradeoffs);
            Run("Gunsmith: auto-build improves its own goal and respects compatibility", TestGunsmithAutoBuild);
            Run("Gunsmith: every module has its own valid model", TestGunsmithModels);
            Run("Gunsmith: drum capacity and rangefinder maths", TestGunsmithCapacityAndDrop);
            Run("X-ray tissue path", TestXrayTissuePath);
            Run("X-ray grip and recovery", TestXrayGripAndRecovery);
            Run("Gunsmith: triangle contact, outliers and inverted axes", TestMountSurface);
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
            Run("Hits: conserved momentum vector for exits, stops and ricochets", TestHitMomentumVector);
            Run("Hits: finite momentum guards and direction normalization", TestHitMomentumInvalidInputs);
            Run("Hits: calibre/region reflex without invented ragdoll spin", TestHitCalibreAndRegionReflex);
            Run("Hits: armour blunt reflex preserves physical momentum", TestHitArmourReflex);
            Run("Hits: material identity and non-increasing pooled VFX budget", TestHitMaterialVfxBudget);
            Run("Hits: flesh ownership and unnamed vehicle hull fallback", TestHitSurfaceOwnership);
            Run("Hits: runtime wiring in this worktree and pooled rendering", TestHitRuntimeWiring);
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
            Run("Voice Perception & Realism: actual-throw G-key guard, live grenade FOV/LOS warnings, call-and-response & silence gates", TestVoicePerceptionAndRealismGates);
            Run("Utility AI: Softmax diversity, hard POW/unarmed vetoes & continuous scoring", TestUtilityAiSoftmaxAndVetoes);
            Run("Intent Commitment: 3-6s discipline hysteresis & emergency override", TestIntentCommitmentHysteresis);
            Run("Dynamic Character Evolution & Skills: courage shift, Rookie->Disciplined, Stoic break & individual habits", TestDynamicCharacterEvolutionAndIndividualSkills);
            Run("Squad Plans: tactical plan hysteresis, dynamic commander/medic promotion, bounding overwatch & order delay", TestSquadPlansRoleReassignmentBoundingAndDelay);
            Run("Friend/Foe Radio & Combat Action Voices: PTT squelch/narrowband filter, raw 3D enemies & 5 action callouts", TestFriendFoeRadioAcousticsAndActionCallouts);
            Run("Frame Warmup Budgets: multi-frame pool prewarm chunks & Intel UHD staggered spawn batches", TestFrameWarmupModelBudgets);
            Run("Quick Battle Constructor: 9 maps, 4 presets, clamping & UTF-8 JSON round-trip", TestQuickBattleCatalogPresetsAndJsonRoundTrip);
            Run("Radial Y v2: LOS angle scoring, 7 contexts/pages, RU/EN, Door, Ping, Flick & Hold-Confirm", TestRadialInteractionV2ContextsPagesLocalizationAndFlick);
            Run("Prisoner v2: PowAction enum, 4-line Surrender Dialogue, Interrogation intel & HandsBound lock", TestPrisonerDialogueInterrogationAndBindingV2);
            Run("Voice v2: 16 new categories, 3-tier Y escalation, variant lookup chains & ±7% speaker pitch", TestVoiceExpansionEscalationLookupAndPitchV2);
            Run("Runtime Wiring v2: Radial 4-way partial split, ATAK Interrogation, Guide & Spike Profiler", TestRadialAndVoiceRuntimeWiringInvariants);
            Run("v2.5.2 Polish: 96MB Voice LRU cache, BP-003/005 pistol & helmet wear, Utility entropy & CQB Drill", TestVoiceLruBudgetBalanceProposalsAndTrainingDrill);
            Run("Audio v3: 6 environments (Room/Corridor/Trench/Forest/Urban/Open) & outdoor wall slapback echo", TestAudioV3SixEnvironmentsAndWallEcho);
            Run("Audio v3: Caliber loudness hierarchy, RMS calibration (-10dB VSS vs -19dB M82), 4 suppressors & burst ducking", TestAudioV3CaliberLoudnessRmsCalibrationAndBurstDucking);
            Run("Audio v3: Priority master bus limiter protects Voice/NearShot under 50-bot load", TestAudioV3PriorityLimiterUnder50BotLoad);
            Run("Audio v3: Footsteps (11 surfaces, 5 gaits, L/R cadence, gear rustle, rain splash, indoor slapback & AI hearing)", TestAudioV3FootstepsSurfacesGaitsGearRainAndAiHearing);
            Run("Audio v3: Caliber flyby + near-ear snap, 10 material impacts, shell casings & 3-layer explosions (0% tinnitus)", TestAudioV3CaliberFlybyImpactsCasingsAndExplosions);
            Run("Audio v3: Runtime wiring & stripped Unity Audio API guard (no AudioReverbFilter/reverbZoneMix/OnAudioFilterRead)", TestAudioV3RuntimeWiringAndStrippedAudioApiGuard);
            Run("v2.6.0 World Model: SoldierBeliefModel (AlertLevel Unaware->Suspicious->Alerted->Combat, fuzzy cues & clear decay)", TestSoldierBeliefModelAlertLevelsAndSearchDecay);
            Run("v2.6.0 Utility AI: Rebalanced weights (no Flank monopoly) & strong commitment hysteresis (<=4 switches/min)", TestUtilityAiRebalanceNoFlankMonopolyAndLowJitter);
            Run("v2.6.0 Loudness: True post-Clamp01 PCM makeup hierarchy (VSS < AKM < SCAR-H < AWM < Barrett M82 >5x VSS)", TestAudioV26PostClamp01PcmMakeupLoudnessHierarchy);
            Run("v2.6.0 Release Hygiene: Unified 2.6.0 version, NUL-free updated CHANGELOG.md & SoldierBeliefModel wiring", TestVersion260ConsistencyAndChangelogHealth);
            Run("Sprint 2 T7: Tactical coordinator hysteresis, suppression decay & morale NaN guards", TestSprint2T7TacticsAiHysteresisAndSuppression);
            Run("Sprint 2 T9/T10/T12: CQB frag attenuation, barrier penetration, balanced waves & acoustics", TestSprint2T9T10T12BallisticsMissionsAndAudio);
            Run("Sprint 2 T13: Field triage priority, CASEVAC stability & deep physiology NaN guards", TestSprint2T13MedicalTriageCasevacAndPhysiology);
            Run("Sprint 2 T14: Smoke wind/optics, minefield civilian safety, FPV link & shield fatigue", TestSprint2T14TacticalGearSmokeMinesFpvAndShield);
            Run("Sprint 2 T8: Prisoner cooldowns, contextual voice priority, civilian cover & radio sitrep", TestSprint2T8PrisonersVoiceCiviliansAndRadio);
            Run("Sprint 1: Grenade backoff, CASEVAC drag commitment, perf governor & LOD hysteresis", TestSprint1GrenadeDragPerfAndLod);
            Run("Sprint 2 T15: CAS/Mortar danger-close, airdrop wind safety & ATGM guidance loss", TestSprint2T15AirSupportAirdropAndAtgm);
            Run("Sprint 2 T16: NVG auto-gating, weather sensor ranges, minimap dedup & radial NaN safety", TestSprint2T16OpticsWeatherMinimapAndRadial);
            Run("Sprint 4: Perf governor frame ms/path budget, drag stamina & burst recoil NaN guards", TestSprint4PerfGovernorStaminaAndBurstRecoil);
            Run("Sprint 5: LOD hysteresis, thermal mirage/stress, grenade backoff & radio preemption NaN guards", TestSprint5HysteresisHeatBackoffAndRadio);
            Run("Sprint 6: TacticalSupportModel.ComputeSafeRadius all RadioSupportKind values & danger-close bounds", TestSprint6TacticalSupportSafeRadius);
            Run("Sprint 7: BotPersonalityModel sHold rebalance & BulletAcousticModel Mach cone bounds", TestSprint7HoldBiasAndMachCone);
            Run("Sprint 8: Civilian cover, smoke optics & NVG flash source NaN/boundary guards", TestSprint8BoundaryGuards);
            Run("Sprint 9: Ragdoll solver floors, governor clamps & extreme weapon heat guards", TestSprint9BoundaryGuards);
            Run("Sprint 10: Ragdoll +Inf/-Inf/NaN guards, medical CASEVAC & ballistic boundary guards", TestSprint10RagdollAndGuards);
            Run("Sprint 11: NaN/+Inf/-Inf/overflow fuzz guards across 9 core models", TestSprint11NaNInfFuzzNineModels);
            Run("Sprint 12: NaN/+Inf/-Inf/overflow hardening guards across 9 models", TestSprint12HardeningGuards);
            Run("QA T7: .dwmesh assets (DWM1/DWM2) integrity, barrel-muzzle sync & zero empty catch", TestQaDwMeshIntegrityAndBarrelMuzzleSync);
            Run("Lean v3: fast/deep kinematics, 3rd-person shoulder swing, Toggle Q/E & NaN safety", TestTacticalLeanModelKinematicsToggleAndSafety);
            Run("Radial Y v3: ArmedEnemy 2 pages, surrender range, HostileVehicle & reticle-first scoring", TestRadialV3EnemyTargetingPagesAndHostileVehicle);
            Run("Lean & Radial v3: runtime wiring invariants (ADS DriveToEye, exact coords, real bones)", TestLeanAndRadialV3RuntimeWiringInvariants);
            Run("SideCam: V-cycle order, Right/Left side pose, aim zoom, lean & wiring", TestSideCameraModelCyclePoseAndWiring);

            Run("Labyrinth: connected, mirrored for both teams, looped, seeded", TestLabyrinthConnectedMirroredAndLooped);
            Run("Hit direction: angle and fade", TestHitDirectionAngles);
            Run("Loose props: bullet and blast pushes stay bounded", TestLoosePropPushesBounded);
            Run("Labyrinth: spawns, objectives and covers stay clear of walls", TestLabyrinthSpawnsAndCoversStayClearOfWalls);
            Run("Saves: JSON round trip, damaged files are reported", TestSaveJsonRoundTripAndDamage);
            Run("Saves: campaign squad survives a restart", TestSquadRosterSurvivesRestart);
            Run("Defence: the zone always has guards, the nearest free man replaces a fallen one", TestZoneGarrison);
            Run("Campaign: squad, team choice, old saves join", TestCampaignStartAndTeam);
            Run("Campaign: each battle changes the next one", TestCampaignLinksBattles);
            Run("Campaign: timed defence, contested zone and bounded wave budget", TestCampaignDefenseProgress);
            Run("Campaign: resilient saves, unique identities and progress round-trip", TestCampaignSaveResilience);
            Run("Campaign: wounds, deaths, prisoners, recruits, end", TestCampaignSoldierFates);
            Run("Campaign: experience, fatigue and morale change a soldier in battle", TestCampaignRecordChangesBattle);
            Run("Graphics/VFX: Zero-Loss VFX governor, Micro-Bloom & crowd budgets", TestGraphicsVfxGovernorAndBudgets);
            Run("Graphics/VFX: quarter-res SSAO hysteresis", TestGraphicsSsaoHysteresis);
            Run("Graphics/VFX: cached SSAO depth cadence and history lifetime", TestGraphicsTemporalSsaoCadence);
            Run("Graphics/VFX: quarter-res and one-shot reflection contracts", TestGraphicsQuarterResAndReflectionContracts);
            Run("Graphics/VFX: atmosphere and first-person pure models", TestGraphicsAtmosphereAndFirstPersonModels);
            Run("Graphics/VFX: weather shadows and sun pitch", TestGraphicsWeatherShadowProfiles);
            Run("Graphics/VFX: bounded atmospheric runtime contracts", TestGraphicsAtmosphericRuntimeContracts);
            Run("Graphics/VFX: player polish, visor, NVG and vapor runtime contracts", TestGraphicsFirstPersonRuntimeContracts);
            Run("Graphics/VFX: bootstrap, warmup, presets and settings contracts", TestGraphicsBootstrapAndSettingsContracts);
            Run("Graphics/VFX: color grading, upscale crispness, rain wetness, muzzle gas & blasts", TestGraphicsPostGradeWetnessGasAndBlasts);
            Run("Graphics/VFX: static stripped-API & BattlefieldVfxSystem invariants", TestGraphicsStaticEngineGuards);
            Run("Weapon models: distance level selection", TestWeaponLodSelection);
            Run("Weapon models: DWL1 level file reader", TestWeaponLodFile);
            Run("Weapon models: generated levels and budgets", TestWeaponLodArt);
            Run("Weapon models: runtime swapper guards", TestWeaponLodRuntimeGuards);
            Run("Shadows/HUD: shadow-off bloom, lighting balance, Mode 4 depth & HUD overlap guards", TestShadowOffVisualsAndHudContracts);
            Run("Arsenal UI: scroll clamping, stat deltas, mod badges, weapon filters & wiring", TestArsenalUiModelContracts);
            Run("Bot Locomotion: transient single-leg grace, damping, yaw limits, hysteresis & step catch", TestBotLocomotionStabilityModelContracts);
            Run("Scope Polish: shader/renderer exclusions, eyepiece self-heal & stock sniper scopes", TestScopePolishExclusionAndRuntimeGuards);
            Run("Six Upgrades: thermal, Hold-C rear-view, multi X-ray, honest anatomy, CQB & 60s corpse", TestSixSystemUpgradesContracts);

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

        private static void TestQaDwMeshIntegrityAndBarrelMuzzleSync()
        {
            string baseDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
            if (!Directory.Exists(Path.Combine(baseDir, "src", "DummyWarMod")))
            {
                baseDir = @"D:\Games\DummyWar_Alpha_0.0.5_Hotfix1";
            }

            string assetsRoot = Path.Combine(baseDir, "DummyWar Alpha 0.0.5 Hotfix1", "BepInEx", "plugins", "DummyWarMod", "Assets");
            Assert(Directory.Exists(assetsRoot), "Assets root missing: " + assetsRoot);

            string[] folders = { "Weapons", "Attachments", "Gear", "Vehicles" };
            int totalChecked = 0;
            foreach (string folder in folders)
            {
                string dir = Path.Combine(assetsRoot, folder);
                Assert(Directory.Exists(dir), "Missing asset dir: " + dir);
                string[] files = Directory.GetFiles(dir, "*.dwmesh");
                Assert(files.Length > 0, "No .dwmesh files in " + folder);
                foreach (string file in files)
                {
                    byte[] data = File.ReadAllBytes(file);
                    Assert(data.Length > 16, "Truncated .dwmesh: " + Path.GetFileName(file));
                    string magic = System.Text.Encoding.ASCII.GetString(data, 0, 4);
                    Assert(magic == "DWM1" || magic == "DWM2", $"Invalid magic '{magic}' in {Path.GetFileName(file)}");
                    totalChecked++;
                }
            }
            Assert(totalChecked >= 45, $"Expected >=45 .dwmesh assets, found {totalChecked}");

            // Verify barrel->muzzle effective position wiring in both combat and studio
            string wms = File.ReadAllText(Path.Combine(baseDir, "src", "DummyWarMod", "Weapons", "WeaponModSystem.cs"));
            Assert(wms.Contains("effectiveMuzzlePos = muzzlePos + new Vector3(0f, 0f, barrelAddLen)"),
                "WeaponModSystem missing effectiveMuzzlePos barrel shift");
            Assert(wms.Contains("AttachmentMeshFactory.BuildMuzzle(root.transform, cfg.MuzzleEnum, effectiveMuzzlePos"),
                "WeaponModSystem BuildMuzzle must use effectiveMuzzlePos");

            string ops = File.ReadAllText(Path.Combine(baseDir, "src", "DummyWarMod", "UI", "OperatorPreviewStudio.cs"));
            Assert(ops.Contains("effectiveMuzzle = muzzlePos + new Vector3(0f, 0f, barrelExt)"),
                "OperatorPreviewStudio missing effectiveMuzzle barrel shift");
            Assert(ops.Contains("AttachmentMeshFactory.BuildMuzzle(outMuzzle, (MuzzleType)p.Muzzle, effectiveMuzzle"),
                "OperatorPreviewStudio BuildMuzzle must use effectiveMuzzle");

            // Zero empty catch blocks in Weapons & Tactics
            var emptyCatchRe = new Regex(@"catch\s*(\([^)]*\))?\s*\{\s*\}", RegexOptions.Multiline);
            foreach (string sub in new[] { "Weapons", "Tactics" })
            {
                string srcDir = Path.Combine(baseDir, "src", "DummyWarMod", sub);
                foreach (string cs in Directory.GetFiles(srcDir, "*.cs"))
                {
                    string txt = File.ReadAllText(cs);
                    Assert(!emptyCatchRe.IsMatch(txt), "Empty catch found in " + Path.GetFileName(cs));
                }
            }
        }

    }
}
