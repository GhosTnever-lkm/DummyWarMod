using System;
using System.IO;
using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
        private static void TestTacticalLeanModelKinematicsToggleAndSafety()
        {
            var tuning = LeanTuning.Default;

            // 1. Speed: 0 -> 1 in <= 0.14s at SpeedMultiplier=1.0 (much faster than vanilla 0.25s + double-lag 0.50s)
            float lean = 0f;
            int side = 0;
            float elapsed = 0f;
            var holdRight = new LeanInputState { ManualAxis = 1f, IsAlive = true };
            while (elapsed < 0.5f && lean < 0.999f)
            {
                var r = TacticalLeanModel.StepCameraLean(lean, side, in holdRight, in tuning, 0.016f);
                lean = r.LeanValue;
                side = r.ToggledSide;
                elapsed += 0.016f;
            }
            Assert(lean >= 0.999f && elapsed <= 0.14f,
                $"Camera lean 0->1 took {elapsed:0.000}s (expected <= 0.14s)");

            // Body lean catches up in <= 0.10s for player
            float bodyLean = 0f;
            float bodyElapsed = 0f;
            while (bodyElapsed < 0.5f && bodyLean < 0.999f)
            {
                bodyLean = TacticalLeanModel.StepBodyLean(bodyLean, 1f, isPlayer: true, in tuning, 0.02f);
                bodyElapsed += 0.02f;
            }
            Assert(bodyLean >= 0.999f && bodyElapsed <= 0.10f,
                $"Player body lean 0->1 took {bodyElapsed:0.000}s (expected <= 0.10s)");

            // 2. Depth: ~30 deg chest (17 + 13), 14 deg camera roll, 0.24m lateral offset, safe 0.12m ADS offset, 3rd-person shoulder swing
            var fullRes = TacticalLeanModel.StepCameraLean(1f, 0, in holdRight, in tuning, 0.016f);
            Assert(Math.Abs(fullRes.ChestExtraRollDeg - 13.0f) < 0.05f,
                $"Expected ChestExtraRollDeg=13.0 (30 deg total), got {fullRes.ChestExtraRollDeg:0.00}");
            Assert(Math.Abs(fullRes.CameraTotalRollDeg - 14.0f) < 0.05f,
                $"Expected CameraTotalRollDeg=14.0, got {fullRes.CameraTotalRollDeg:0.00}");
            Assert(Math.Abs(fullRes.FirstPersonLateralOffsetM - 0.24f) < 0.005f,
                $"Expected FirstPersonLateralOffsetM=0.24m, got {fullRes.FirstPersonLateralOffsetM:0.000}");
            Assert(Math.Abs(fullRes.AdsLateralOffsetM - 0.12f) < 0.005f && fullRes.AdsLateralOffsetM <= 0.18f,
                $"Expected AdsLateralOffsetM=0.12m (<=0.18m), got {fullRes.AdsLateralOffsetM:0.000}");
            Assert(Math.Abs(fullRes.AdsDropOffsetM - 0.008f) < 0.001f,
                $"Expected AdsDropOffsetM=0.008m, got {fullRes.AdsDropOffsetM:0.0000}");

            // Pre-vanilla body lean compensation prevents double-stepping with vanilla MoveTowards(dt * 4)
            float dtFixed = 0.02f;
            float desiredMid = TacticalLeanModel.StepBodyLean(0f, 1f, isPlayer: true, in tuning, dtFixed);
            float preVanilla = TacticalLeanModel.ComputePreVanillaBodyLean(0f, desiredMid, 1f, dtFixed);
            float afterVanilla = preVanilla + Math.Min(1f - preVanilla, dtFixed * TacticalLeanModel.VanillaCameraRate);
            Assert(Math.Abs(afterVanilla - desiredMid) < 0.0005f,
                $"Pre-vanilla lean compensation mismatch: after={afterVanilla:0.0000}, desired={desiredMid:0.0000}");
            float preAtTarget = TacticalLeanModel.ComputePreVanillaBodyLean(0.95f, 1f, 1f, dtFixed);
            Assert(Math.Abs(preAtTarget - 1f) < 0.0001f,
                $"Pre-vanilla lean at target must stay 1.0, got {preAtTarget:0.0000}");

            // PhysX elliptical swing cone headroom even at max depth=1.4 and ShoulderBlend=1.0 (24 deg yaw, 36 deg roll)
            float yawNorm = 24f / TacticalLeanModel.PlayerChestAngularYLimitDeg;
            float rollNorm = 36f / TacticalLeanModel.PlayerChestAngularZLimitDeg;
            float coneRatio = yawNorm * yawNorm + rollNorm * rollNorm;
            Assert(coneRatio < 0.85f,
                $"Chest joint swing cone ratio too tight: {coneRatio:0.000} (expected < 0.85)");

            float shRight = TacticalLeanModel.ComputeThirdPersonShoulderX(0.55f, 1f, 1f);
            float shLeft = TacticalLeanModel.ComputeThirdPersonShoulderX(0.55f, -1f, 1f);
            Assert(shRight > 0.90f && shLeft < -0.75f,
                $"3rd-person shoulder swing unexpected: right={shRight:0.00}, left={shLeft:0.00}");

            // 3. Toggle mode state machine & auto-resets
            int ts = 0;
            ts = TacticalLeanModel.ResolveToggleSide(ts, pressedLeft: true, pressedRight: false, forceReset: false);
            Assert(ts == -1, $"Toggle Q should set -1, got {ts}");
            ts = TacticalLeanModel.ResolveToggleSide(ts, pressedLeft: true, pressedRight: false, forceReset: false);
            Assert(ts == 0, $"Second Toggle Q should reset to 0, got {ts}");
            ts = TacticalLeanModel.ResolveToggleSide(ts, pressedLeft: false, pressedRight: true, forceReset: false);
            Assert(ts == 1, $"Toggle E should set +1, got {ts}");
            ts = TacticalLeanModel.ResolveToggleSide(ts, pressedLeft: true, pressedRight: false, forceReset: false);
            Assert(ts == -1, $"Toggle Q while right-leaning should switch directly to -1, got {ts}");

            var toggleTuning = tuning;
            toggleTuning.ToggleMode = true;
            var sprintReset = new LeanInputState { IsAlive = true, IsSprinting = true };
            var srRes = TacticalLeanModel.StepCameraLean(-1f, -1, in sprintReset, in toggleTuning, 0.016f);
            Assert(srRes.ToggledSide == 0 && srRes.TargetLean == 0f, "Sprinting must auto-reset Toggle lean");

            var proneReset = new LeanInputState { IsAlive = true, IsProne = true };
            var prRes = TacticalLeanModel.StepCameraLean(1f, 1, in proneReset, in toggleTuning, 0.016f);
            Assert(prRes.ToggledSide == 0 && prRes.TargetLean == 0f, "Prone must auto-reset Toggle lean");

            var vehReset = new LeanInputState { IsAlive = true, InVehicle = true };
            var vrRes = TacticalLeanModel.StepCameraLean(1f, 1, in vehReset, in toggleTuning, 0.016f);
            Assert(vrRes.ToggledSide == 0 && vrRes.TargetLean == 0f, "Entering vehicle must auto-reset Toggle lean");

            // 4. Anti-sway scale & NaN/Inf safety
            Assert(TacticalLeanModel.ComputeAntiSwayDampScale(0.1f, 1f) < 0.25f, "AntiSway must yield sharply while actively leaning");
            Assert(TacticalLeanModel.ComputeAntiSwayDampScale(1f, 1f) >= 0.95f, "AntiSway must engage fully while holding steady lean to stop chest jitter");
            Assert(Math.Abs(TacticalLeanModel.ComputeAntiSwayDampScale(0f, 0f) - 1f) < 0.001f, "AntiSway must stay 1.0 when upright");

            var badInput = new LeanInputState { ManualAxis = float.NaN, AutoCoverLean = float.PositiveInfinity, IsAlive = true };
            var badTuning = new LeanTuning { Enabled = true, SpeedMultiplier = float.NaN, DepthMultiplier = float.PositiveInfinity };
            var badRes = TacticalLeanModel.StepCameraLean(float.NaN, 0, in badInput, in badTuning, float.NaN);
            Assert(!float.IsNaN(badRes.LeanValue) && !float.IsInfinity(badRes.FirstPersonLateralOffsetM)
                && !float.IsNaN(badRes.ChestExtraRollDeg),
                "TacticalLeanModel must sanitize NaN/Infinity inputs cleanly");
        }

        private static void TestRadialV3EnemyTargetingPagesAndHostileVehicle()
        {
            // 1. ArmedEnemy now has 2 pages; Page 1 keeps Flashbang pinned at slot 5; Page 2 has extended combat options
            Assert(RadialInteractionModel.GetPageCount(RadialContextKind.ArmedEnemy) == 2,
                "ArmedEnemy must expose 2 pages");

            var eClose = new RadialContextState
            {
                Kind = RadialContextKind.ArmedEnemy,
                PageIndex = 0,
                Language = RadialLanguage.Ru,
                HasFlashbang = true,
                TargetDistanceM = 18f
            };
            var eFar = eClose;
            eFar.TargetDistanceM = 55f;

            var sClose = RadialInteractionModel.BuildSectors(in eClose);
            var sFar = RadialInteractionModel.BuildSectors(in eFar);
            Assert(sClose.Count == 6 && sClose[0].ActionId == RadialActionId.EnemyOpenSurrenderSubmenu && sClose[0].Enabled,
                "Close enemy (18m) must enable Surrender dialogue at slot 0");
            Assert(sClose[5].ActionId == RadialActionId.EnemyThrowFlash,
                "ArmedEnemy Page 1 must keep Flashbang pinned at slot 5");
            Assert(!sFar[0].Enabled, "Far enemy (55m) must disable Surrender dialogue (>26m)");

            var eP2Ru = new RadialContextState { Kind = RadialContextKind.ArmedEnemy, PageIndex = 1, Language = RadialLanguage.Ru };
            var eP2En = eP2Ru;
            eP2En.Language = RadialLanguage.En;
            var sP2Ru = RadialInteractionModel.BuildSectors(in eP2Ru);
            var sP2En = RadialInteractionModel.BuildSectors(in eP2En);
            Assert(sP2Ru.Count == 6 && sP2En.Count == 6
                && sP2Ru[0].ActionId == RadialActionId.EnemyFocusFire
                && sP2Ru[1].ActionId == RadialActionId.EnemySmokeScreen
                && sP2Ru[2].ActionId == RadialActionId.EnemyReconScan
                && sP2Ru[3].ActionId == RadialActionId.EnemyAirSupport
                && sP2Ru[4].ActionId == RadialActionId.EnemyLaunchFpv
                && sP2Ru[5].ActionId == RadialActionId.SwitchToEnvironment,
                "ArmedEnemy Page 2 must expose FocusFire, Smoke, Recon, AirSupport, FPV, and SwitchToEnvironment");
            for (int i = 0; i < 6; i++)
            {
                Assert(sP2Ru[i].ActionId == sP2En[i].ActionId
                    && !string.IsNullOrEmpty(sP2Ru[i].Label) && !string.IsNullOrEmpty(sP2En[i].Label),
                    $"ArmedEnemy Page 2 RU/EN mismatch at slot {i}");
            }

            // 2. Surrender range & quick-tap smart fallback (>26m -> Ping)
            Assert(RadialInteractionModel.IsSurrenderInRange(0f) && RadialInteractionModel.IsSurrenderInRange(22f),
                "Surrender range must accept 0m (legacy default) and 22m");
            Assert(!RadialInteractionModel.IsSurrenderInRange(45f), "45m must exceed 26m surrender range");
            Assert(RadialInteractionModel.GetQuickTapAction(RadialContextKind.ArmedEnemy) == RadialActionId.EnemyDemandSurrender,
                "Legacy GetQuickTapAction(ArmedEnemy) must stay EnemyDemandSurrender");
            Assert(RadialInteractionModel.GetEffectiveQuickTapAction(RadialContextKind.ArmedEnemy, 50f) == RadialActionId.CommonPingTarget,
                "Effective quick-tap on distant enemy (>26m) must fall back to CommonPingTarget");

            // 3. HostileVehicle context (RU/EN + 6 combat sectors)
            string hvRu = RadialInteractionModel.ContextBadge(RadialContextKind.HostileVehicle, RadialLanguage.Ru);
            string hvEn = RadialInteractionModel.ContextBadge(RadialContextKind.HostileVehicle, RadialLanguage.En);
            Assert(!string.IsNullOrEmpty(hvRu) && !string.IsNullOrEmpty(hvEn) && hvRu != hvEn,
                "HostileVehicle must have distinct RU/EN badges");
            var hvSt = new RadialContextState { Kind = RadialContextKind.HostileVehicle, Language = RadialLanguage.Ru };
            var hvSec = RadialInteractionModel.BuildSectors(in hvSt);
            Assert(hvSec.Count == 6 && hvSec[0].ActionId == RadialActionId.EnemyFocusFire
                && hvSec[1].ActionId == RadialActionId.EnemyMortarStrike
                && hvSec[5].ActionId == RadialActionId.EnemyLaunchFpv,
                "HostileVehicle must expose 6 anti-armor sectors");
            Assert(RadialInteractionModel.GetQuickTapAction(RadialContextKind.HostileVehicle) == RadialActionId.CommonPingTarget,
                "HostileVehicle quick-tap must ping armor");

            // 4. Reticle-first scoring & adaptive cone
            float directEnemy65 = RadialInteractionModel.ScoreTargetCandidateEx(0f, 65f, 12f, 100f, RadialContextKind.ArmedEnemy, isDirectReticleHit: true);
            float nearDoor = RadialInteractionModel.ScoreTargetCandidateEx(1f, 2f, 30f, 3.2f, RadialContextKind.Door, isDirectReticleHit: false);
            float nearGun = RadialInteractionModel.ScoreTargetCandidateEx(3f, 1.5f, 28f, 3.4f, RadialContextKind.GroundWeapon, isDirectReticleHit: false);
            Assert(directEnemy65 < nearDoor && directEnemy65 < nearGun,
                $"Direct reticle hit on enemy at 65m ({directEnemy65:0.00}) must beat non-direct door ({nearDoor:0.00}) & weapon ({nearGun:0.00})");

            float coneNear = RadialInteractionModel.ComputeActorConeDeg(5f, isHostile: true);
            float coneFar = RadialInteractionModel.ComputeActorConeDeg(90f, isHostile: true);
            Assert(Math.Abs(coneNear - 28f) < 0.1f && coneFar <= 12f && coneFar >= 9.5f,
                $"Adaptive hostile cone unexpected: near={coneNear:0.0}, far={coneFar:0.0}");
        }

        private static void TestLeanAndRadialV3RuntimeWiringInvariants()
        {
            string modDir = FindModSourceDirectory();
            string pluginSrc = File.ReadAllText(Path.Combine(modDir, "Plugin.cs"));
            string reflSrc = File.ReadAllText(Path.Combine(modDir, "Tactics", "TacticalReflectionCache.cs"));
            string diagSrc = File.ReadAllText(Path.Combine(modDir, "Diagnostics", "ModDiagnostics.cs"));
            string rpoSrc = File.ReadAllText(Path.Combine(modDir, "Tactics", "RagdollPhysicsOverhaul.cs"));
            string cfgSrc = File.ReadAllText(Path.Combine(modDir, "ModConfig.cs"));
            string uiSrc = File.ReadAllText(Path.Combine(modDir, "UI", "ModUI.cs"));
            string leanSrc = File.ReadAllText(Path.Combine(modDir, "Tactics", "TacticalLeanSystem.cs"));
            string execSrc = File.ReadAllText(Path.Combine(modDir, "UI", "ContextualRadialMenu.Execution.cs"));
            string tgtSrc = File.ReadAllText(Path.Combine(modDir, "UI", "ContextualRadialMenu.Targeting.cs"));

            Assert(pluginSrc.Contains("AddComponent<TacticalLeanSystem>()"), "Plugin.cs must register TacticalLeanSystem");
            Assert(leanSrc.Contains("SceneManager.sceneLoaded += OnSceneLoaded")
                && leanSrc.Contains("SceneManager.sceneLoaded -= OnSceneLoaded")
                && leanSrc.Contains("DriveToEye")
                && leanSrc.Contains("SphereCast"),
                "TacticalLeanSystem must wire sceneLoaded cleanup, ADS DriveToEye sync, and wall SphereCast");
            Assert(!leanSrc.Contains("DirectorCheekRef(__instance) ="),
                "TacticalLeanSystem must NEVER write back into DirectorCheekRef (causes cumulative offset & FPS jitter)");
            Assert(!leanSrc.Contains("DirectorEyesRef(__instance)"),
                "TacticalLeanSystem must NEVER fight BattleDirector.Steady(eyes)");
            Assert(leanSrc.Contains("angularYLimit") && leanSrc.Contains("angularZLimit"),
                "TacticalLeanSystem must expand both angularYLimit and angularZLimit on Chest joint");
            Assert(!leanSrc.Contains("angularYZLimitSpring"),
                "angularYZLimitSpring is stripped from UnityEngine.PhysicsModule.dll");
            Assert(rpoSrc.Contains("ComputeAntiSwayDampScale"), "RagdollPhysicsOverhaul must yield anti-sway damping via TacticalLeanModel");
            Assert(reflSrc.Contains("DirectorLeanNowRef") && reflSrc.Contains("TargetLeanNowRef")
                && reflSrc.Contains("DirectorAimPointRef") && reflSrc.Contains("DirectorEyesRef"),
                "TacticalReflectionCache must cache lean & camera FieldRefs");
            Assert(diagSrc.Contains("TacticalReflectionCache.DirectorLeanNowRef")
                && diagSrc.Contains("TacticalReflectionCache.TargetLeanNowRef")
                && diagSrc.Contains("DriveStandingPose"),
                "ModDiagnostics must verify lean reflection bindings");
            Assert(cfgSrc.Contains("EnableEnhancedLean") && cfgSrc.Contains("LeanToggleMode")
                && cfgSrc.Contains("LeanSpeedMultiplier") && cfgSrc.Contains("LeanDepthMultiplier")
                && cfgSrc.Contains("ShowRadialTargetHint"),
                "ModConfig must expose lean and radial hint settings");
            Assert(uiSrc.Contains("EnableEnhancedLean") && uiSrc.Contains("ShowRadialTargetHint"),
                "ModUI must expose lean and radial hint controls");
            Assert(execSrc.Contains("RequestSupportAtWorldPos") && execSrc.Contains("GetResolvedTargetWorldPos")
                && execSrc.Contains("focusFire: true"),
                "ContextualRadialMenu.Execution must pass exact target coordinates to support and squad focus-fire orders");
            Assert(tgtSrc.Contains("rb.Head") && tgtSrc.Contains("rb.Chest") && tgtSrc.Contains("RaycastNonAlloc")
                && tgtSrc.Contains("HostileVehicle"),
                "ContextualRadialMenu.Targeting must use real bone positions, zero-GC RaycastNonAlloc, and HostileVehicle");
        }

        private static void TestSideCameraModelCyclePoseAndWiring()
        {
            // 1. Cycle order: ThirdPerson -> FirstPerson -> HelmetCam -> SideCam -> GunCam -> ThirdPerson
            Assert(SideCameraModel.NextViewMode(TacticalCameraViewMode.ThirdPerson, true, true, true, true) == TacticalCameraViewMode.FirstPerson, "3P -> 1P");
            Assert(SideCameraModel.NextViewMode(TacticalCameraViewMode.FirstPerson, true, true, true, true) == TacticalCameraViewMode.HelmetCam, "1P -> Helmet");
            Assert(SideCameraModel.NextViewMode(TacticalCameraViewMode.HelmetCam, true, true, true, true) == TacticalCameraViewMode.SideCam, "Helmet -> SideCam");
            Assert(SideCameraModel.NextViewMode(TacticalCameraViewMode.SideCam, true, true, true, true) == TacticalCameraViewMode.GunCam, "SideCam -> GunCam");
            Assert(SideCameraModel.NextViewMode(TacticalCameraViewMode.GunCam, true, true, true, true) == TacticalCameraViewMode.ThirdPerson, "GunCam -> 3P");

            // Fallbacks when HelmetCam off or unarmed
            Assert(SideCameraModel.NextViewMode(TacticalCameraViewMode.FirstPerson, false, true, true, true) == TacticalCameraViewMode.SideCam, "1P -> SideCam when Helmet off");
            Assert(SideCameraModel.NextViewMode(TacticalCameraViewMode.SideCam, true, true, true, false) == TacticalCameraViewMode.ThirdPerson, "SideCam -> 3P when unarmed");
            Assert(SideCameraModel.ToggleSide(1) == -1 && SideCameraModel.ToggleSide(-1) == 1, "ToggleSide must swap +1/-1");

            // 2. Pose geometry & aim zoom & lean integration & NaN safety
            var hipR = SideCameraModel.ComputePose(1, 0f, 0f, 1f, false);
            var aimR = SideCameraModel.ComputePose(1, 1f, 0f, 1f, false);
            var hipL = SideCameraModel.ComputePose(-1, 0f, 0f, 1f, false);
            var leanR = SideCameraModel.ComputePose(1, 0f, 1f, 1f, false);
            Assert(hipR.RightM > 0.23f && hipR.ForwardM < -0.04f && Math.Abs(hipR.FovDeg - 94f) < 0.1f, "Hip right SideCam pose mismatch");
            Assert(aimR.FovDeg < hipR.FovDeg && Math.Abs(aimR.FovDeg - 72f) < 0.1f && aimR.RightM < hipR.RightM, "Aim zoom SideCam pose mismatch");
            Assert(hipL.RightM < -0.23f, "Left SideCam must mirror to negative RightM");
            Assert(leanR.RollDeg < -10f && leanR.RightM > hipR.RightM + 0.15f, "SideCam must roll and shift with Q/E lean");

            var bad = SideCameraModel.ComputePose(0, float.NaN, float.PositiveInfinity, float.NaN, false);
            Assert(!float.IsNaN(bad.RightM) && !float.IsInfinity(bad.FovDeg) && !float.IsNaN(bad.RollDeg), "SideCameraModel must sanitize NaN/Inf");

            // 3. Runtime wiring checks
            string modDir = FindModSourceDirectory();
            string wcSrc = File.ReadAllText(Path.Combine(modDir, "Camera", "WeaponCameraController.cs"));
            string leanSrc = File.ReadAllText(Path.Combine(modDir, "Tactics", "TacticalLeanSystem.cs"));
            string feelSrc = File.ReadAllText(Path.Combine(modDir, "Weapons", "TacticalWeaponFeelSystem.cs"));
            string voiceSrc = File.ReadAllText(Path.Combine(modDir, "Audio", "VoiceSoundManager.cs"));
            string cfgSrc = File.ReadAllText(Path.Combine(modDir, "ModConfig.cs"));
            string uiSrc = File.ReadAllText(Path.Combine(modDir, "UI", "ModUI.cs"));

            Assert(wcSrc.Contains("SideCamActive") && wcSrc.Contains("SceneManager.sceneLoaded += OnSceneLoaded")
                && wcSrc.Contains("SceneManager.sceneLoaded -= OnSceneLoaded") && wcSrc.Contains("ApplySideCamera"),
                "WeaponCameraController must wire SideCamActive, ApplySideCamera & sceneLoaded cleanup");
            Assert(leanSrc.Contains("SideCamActive") && feelSrc.Contains("SideCamActive") && voiceSrc.Contains("SideCamActive"),
                "TacticalLeanSystem, TacticalWeaponFeelSystem, and VoiceSoundManager must integrate SideCamActive");
            Assert(cfgSrc.Contains("EnableSideCamera") && cfgSrc.Contains("SideCameraSide") && cfgSrc.Contains("SideCameraBodycamEffect")
                && uiSrc.Contains("EnableSideCamera") && uiSrc.Contains("SideCameraBodycamEffect"),
                "ModConfig and ModUI must expose SideCam controls");
        }
    }
}
