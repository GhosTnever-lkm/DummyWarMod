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

            // 1c. Verify Gunsmith Tarkov/ABI 8-metric telemetry, Barrel/Stock/Handguard, Price, Mass & BuildCode round-trip
            var stockProfile = new OperatorProfile();
            stockProfile.PrimaryWeaponId = "ak12";
            stockProfile.Optic = 0; stockProfile.Muzzle = 0; stockProfile.Grip = 0;
            stockProfile.Laser = 0; stockProfile.Flashlight = 0; stockProfile.MagAmmo = 0;
            stockProfile.Barrel = 0; stockProfile.Stock = 0; stockProfile.Handguard = 0; stockProfile.WeaponFinishIndex = 0;
            OperatorStatSummary baseGun = OperatorLoadoutModel.EvaluateStats(stockProfile, 900f, 1.0f, 1.8f, 3.5f, false);

            var heavyProfile = stockProfile.Clone();
            heavyProfile.Optic = 7;      // Vortex Razor LPVO
            heavyProfile.Muzzle = 3;     // DTK
            heavyProfile.Grip = 1;       // Vertical Grip
            heavyProfile.Barrel = 2;     // Heavy Long Barrel
            heavyProfile.Stock = 2;      // Tactical Buffer Stock
            heavyProfile.Handguard = 2;  // Quad-Rail
            heavyProfile.WeaponFinishIndex = 3;
            OperatorStatSummary heavyGun = OperatorLoadoutModel.EvaluateStats(heavyProfile, 900f, 1.0f, 1.8f, 3.5f, false);

            Assert(heavyGun.VerticalRecoilControl > baseGun.VerticalRecoilControl + 15f
                && heavyGun.HorizontalRecoilControl > baseGun.HorizontalRecoilControl + 10f,
                "DTK + Vertical Grip + Buffer Stock + Quad-Rail must boost Vertical & Horizontal Recoil Control");
            Assert(heavyGun.MuzzleVelocityMs > baseGun.MuzzleVelocityMs + 40f
                && heavyGun.EffectiveRangeM > baseGun.EffectiveRangeM + 20f
                && heavyGun.Accuracy > baseGun.Accuracy + 5f,
                "Heavy Long Barrel + LPVO must boost Muzzle Velocity, Effective Range & Accuracy");
            Assert(heavyGun.WeaponStability > baseGun.WeaponStability + 5f
                && heavyGun.ReferencePriceRub > baseGun.ReferencePriceRub + 50000
                && heavyGun.TotalMassKg > baseGun.TotalMassKg + 0.5f,
                "Mounted modules must raise Stability, ReferencePriceRub & TotalMassKg");

            var cqbProfile = stockProfile.Clone();
            cqbProfile.Barrel = 1;    // Short CQB Barrel
            cqbProfile.Stock = 1;     // Skeleton Folding
            cqbProfile.Handguard = 1; // Lightweight M-LOK
            OperatorStatSummary cqbGun = OperatorLoadoutModel.EvaluateStats(cqbProfile, 900f, 1.0f, 1.8f, 3.5f, false);
            Assert(cqbGun.Ergonomics > baseGun.Ergonomics + 8f && cqbGun.AdsSpeed > baseGun.AdsSpeed + 5f && cqbGun.AdsTimeMs < baseGun.AdsTimeMs,
                "CQB Barrel + Skeleton Stock + M-LOK must boost Ergonomics & ADS Speed");

            // Barrel/Stock/Handguard INI persistence & clamping
            var storeV2 = new OperatorPresetStoreData();
            storeV2.EnsureSlots();
            storeV2.Slots[0] = heavyProfile.Clone();
            storeV2.Slots[0].Barrel = 99;
            string serV2 = OperatorLoadoutModel.SerializeStore(storeV2);
            var desV2 = OperatorLoadoutModel.DeserializeStore(serV2);
            Assert(desV2.Slots[0].Barrel == OperatorLoadoutModel.BarrelPricesRub.Length - 1 && desV2.Slots[0].Stock == 2 && desV2.Slots[0].Handguard == 2,
                $"Barrel/Stock/Handguard must serialize & clamp cleanly (got B={desV2.Slots[0].Barrel}, S={desV2.Slots[0].Stock}, H={desV2.Slots[0].Handguard})");

            // BuildCode encode/decode round-trip
            string code = OperatorLoadoutModel.EncodeBuildCode(heavyProfile);
            var decoded = new OperatorProfile();
            Assert(OperatorLoadoutModel.TryApplyBuildCode(code, decoded)
                && decoded.PrimaryWeaponId == "ak12"
                && decoded.Optic == 7 && decoded.Muzzle == 3 && decoded.Grip == 1
                && decoded.Barrel == 2 && decoded.Stock == 2 && decoded.Handguard == 2
                && decoded.WeaponFinishIndex == 3,
                $"BuildCode '{code}' must round-trip all 10 Gunsmith slots cleanly");
            Assert(!OperatorLoadoutModel.TryApplyBuildCode("INVALID-CODE", decoded),
                "TryApplyBuildCode must reject malformed codes cleanly");

            // 1d. Verify unified TacticalTheme & OperatorLoadoutUI.IsOpen guard across all 14 IMGUI HUD overlays
            string modDir = FindModSourceDirectory();
            string themeSrc = File.ReadAllText(Path.Combine(modDir, "UI", "TacticalTheme.cs"));
            Assert(themeSrc.Contains("CreatePanel(") && themeSrc.Contains("CreateButton(") && themeSrc.Contains("DrawHudPanel("),
                "TacticalTheme must expose unified uGUI and IMGUI design-system primitives");
            string[] allHudOverlays =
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
            foreach (string rel in allHudOverlays)
            {
                string s = File.ReadAllText(Path.Combine(modDir, rel));
                Assert(s.Contains("OperatorLoadoutUI.IsOpen"), $"{rel} OnGUI must hide while full-screen 3D Gunsmith (OperatorLoadoutUI) is open");
            }

            // 2. Verify converted 3D .dwmesh packs exist and have valid DWM1 headers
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

            // 3. T64 regression checks: attachment compatibility & default preset cleanliness (T60-T63)
            string attDefSrc = File.ReadAllText(Path.Combine(modDir, "Weapons", "AttachmentDefinitions.cs"));
            Assert(attDefSrc.Contains("IsIntegralSuppressed(WeaponDef w)")
                && attDefSrc.Contains("val") && attDefSrc.Contains("vss")
                && attDefSrc.Contains("mp5sd") && attDefSrc.Contains("dvl"),
                "IsIntegralSuppressed must cover asval, vss, mp5sd, and dvl10");
            Assert(attDefSrc.Contains("if (IsIntegralSuppressed(w)) return false;"),
                "IsMuzzleCompatible must forbid mounting external suppressors/muzzles over integral suppressors");
            Assert(attDefSrc.Contains("p90") && attDefSrc.Contains("mp7") && attDefSrc.Contains("vector")
                && attDefSrc.Contains("rpg") && attDefSrc.Contains("rgm"),
                "AttachmentDefinitions must define SMG/PDW and launcher compatibility filters");
            Assert(attDefSrc.Contains("if (IsCompactSmgOrPdw(w) || IsLauncher(w))")
                && !attDefSrc.Substring(
                    attDefSrc.IndexOf("if (IsCompactSmgOrPdw(w) || IsLauncher(w))", StringComparison.Ordinal),
                    280).Contains("Nightforce_4_16x")
                && !attDefSrc.Substring(
                    attDefSrc.IndexOf("if (IsCompactSmgOrPdw(w) || IsLauncher(w))", StringComparison.Ordinal),
                    280).Contains("Leupold_3_12x"),
                "SMG/PDW and launchers must forbid sniper optics (Nightforce 4-16x / Leupold 3-12x)");

            OperatorProfile[] defaults = OperatorLoadoutModel.CreateDefaultPresets();
            OperatorProfile FindPreset(string name)
            {
                foreach (var p in defaults)
                {
                    if (p != null && string.Equals(p.PresetName, name, StringComparison.Ordinal)) return p;
                }
                return null;
            }

            OperatorProfile assault = FindPreset("1. Штурм Альфа");
            Assert(assault != null && !(assault.HasUnderbarrelGp25 && assault.Grip == 1),
                "Preset '1. Штурм Альфа' must not mount GP-25 and Vertical_Grip (Grip=1) simultaneously on AK-12");

            OperatorProfile stealth = FindPreset("2. Спецназ Тихий");
            Assert(stealth != null && stealth.Muzzle == 0 && stealth.Barrel == 0,
                "Preset '2. Спецназ Тихий' (asval) must keep integral suppressor (Muzzle=0, Barrel=0)");

            OperatorProfile gunner = FindPreset("4. Пулемётчик");
            Assert(gunner != null && gunner.Grip == 0 && gunner.Stock == 0 && gunner.Handguard == 0 && gunner.Barrel == 0,
                $"Preset '4. Пулемётчик' (pkp) must have no double bipod, AR stock, Quad-Rail, or non-stock barrel (G={gunner?.Grip}, S={gunner?.Stock}, H={gunner?.Handguard}, B={gunner?.Barrel})");

            OperatorProfile shield = FindPreset("5. CQB Щитовик");
            Assert(shield != null && shield.Handguard == 0 && shield.Stock == 0 && shield.Grip == 0 && shield.Barrel == 0,
                $"Preset '5. CQB Щитовик' (mp7) must keep clean stock chassis/stock/grip/barrel (H={shield?.Handguard}, S={shield?.Stock}, G={shield?.Grip}, B={shield?.Barrel})");
        }
    }
}
