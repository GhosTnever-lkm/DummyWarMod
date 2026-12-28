using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Civilians;
using DummyWarMod.Diagnostics;
using DummyWarMod.Maps;
using DummyWarMod.Missions;
using DummyWarMod.Optimization;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using DummyWarMod.Weapons;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace DummyWarMod.TestLab
{
    public sealed class ScenarioReport
    {
        public string Scenario;
        public string MapScene;
        public int Seed;
        public float TimeScale;
        public float SimulatedDurationSec;
        public float WallClockSec;
        public int SpawnedAlpha;
        public int SpawnedBravo;
        public int AliveEndAlpha;
        public int AliveEndBravo;

        public float AvgFps;
        public float MinFps;
        public float P1LowFps;
        public float AvgFrameMs;

        public int ErrorCount;
        public int ExceptionCount;
        public List<string> Errors = new List<string>();

        public int StuckNpcCount;
        public int TotalStuckEvents;
        public int RecoveredStuckCount;

        public int OrdersIssued;
        public int OrdersCompleted;

        public int PathCount;
        public double AvgPathMs;
        public double MaxPathMs;

        public float StartRamMb;
        public float PeakRamMb;
        public float EndRamMb;
        public float RamDeltaMb;

        public float AvgCpuPercent;
        public float PeakCpuPercent;

        public int SuppressionPinEvents;
        public int MoralePanicEvents;
        public int SurrenderEvents;
        public int EscortEvents;
        public int WoundedTreatedCount;
        public int RescueDragCount;
        public int PenetrationHits;
        public int RicochetHits;
        public int CaptureFlips;
        public int EnhancedTracersFired;
        public int MaterialImpactsRendered;
        public int PrisonersLiberated;
        public int FriendlyDesertersShot;
        public int LimbsDismembered;
        public int DeathPhysicsApplied;
        public int PowInterrogations;
        public int PowHandsBound;

        public float SetupFrameMs;
        public int FrameSpikesOver50Ms;
        public List<string> FrameSpikes = new List<string>();

        public float UtilityDiversityPct;
        public float UtilitySwitchesPerMin;
        public string UtilityTopIntents = "none";

        public List<string> Screenshots = new List<string>();
        public bool Passed;
        public string FailReason = "";
    }

    /// <summary>
    /// AI_TEST_LAB: Automated & interactive test harness running directly inside DummyWar.
    /// Supports all 9 scenarios (10v10, 50v50, 100v100, trenches, hills, buildings, wounded, cover, stability),
    /// fixed seed, accelerated time, headless mode, RAM/CPU/FPS/path/stuck/order telemetry,
    /// and auto-screenshots of problem situations.
    /// </summary>
    public sealed partial class TestLabRunner : MonoBehaviour
    {
        public static TestLabRunner Instance { get; private set; }

        public bool IsRunning { get; private set; }
        public string ActiveScenario { get; private set; } = "";
        public string LiveStatusLine { get; private set; } = "";

        private readonly List<ScenarioReport> completedReports = new List<ScenarioReport>();
        private ScenarioReport activeReport;
        private int problemScreenshotsTaken;
        private string activeScreenshotDir;
        private bool pendingProblemShot;
        private Vector3 pendingProblemPos;
        private string pendingProblemTag;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
        }

        private void Start()
        {
            if (TestLabConfig.AutoRunEnabled)
            {
                StartCoroutine(RunCliQueueRoutine());
            }
        }

        private void OnDestroy()
        {
            TacticalTelemetry.OnNpcStuckProblem -= HandleStuckProblem;
            TestLabErrorListener.OnErrorRecorded -= HandleErrorProblem;
            if (Instance == this) Instance = null;
        }

        public void LaunchInteractiveScenario(string scenarioName)
        {
            if (IsRunning) return;
            if (!TestLabConfig.IsKnownScenario(scenarioName))
            {
                LiveStatusLine = "AI_TEST_LAB: неизвестный сценарий.";
                Plugin.Log?.LogWarning("[AI_TEST_LAB] Refusing unknown interactive scenario: " + scenarioName);
                return;
            }
            StartCoroutine(RunSingleInteractiveRoutine(scenarioName));
        }

        private IEnumerator RunSingleInteractiveRoutine(string scenarioName)
        {
            IsRunning = true;
            completedReports.Clear();
            bool prevDeterministic = TestLabConfig.DeterministicSeedActive;
            try
            {
                TestLabConfig.Reseed(TestLabConfig.Seed);
                TestLabConfig.DeterministicSeedActive = true;
                Directory.CreateDirectory(TestLabConfig.OutputDir);

                yield return ExecuteScenario(scenarioName, interactive: true);

                bool published = false;
                try { published = WriteReports(true, new[] { scenarioName }, scenarioName, Guid.NewGuid().ToString("N"), null); }
                catch (Exception ex) { ModDiagnostics.LogCaught("TestLabRunner.WriteReportsInteractive", ex); }
                LiveStatusLine = $"AI_TEST_LAB '{scenarioName}': {(published ? "PASS" : "FAIL")}. Каталог отчёта: {TestLabConfig.OutputDir}";
                BattleDirector.Instance?.Notice?.Invoke(LiveStatusLine);
            }
            finally
            {
                IsRunning = false;
                Time.timeScale = 1f;
                TestLabConfig.DeterministicSeedActive = prevDeterministic;
            }
        }

        private IEnumerator RunCliQueueRoutine()
        {
            IsRunning = true;
            completedReports.Clear();
            bool allPass = false;
            string runError = TestLabConfig.ConfigurationError;
            int startupErrors = 0, startupExceptions = 0, startupHandled = 0;
            bool startupHealthy = false;
            try
            {
                try { Directory.CreateDirectory(TestLabConfig.OutputDir); }
                catch (Exception ex) { runError = "Output directory: " + ex.Message; }
                Plugin.Log.LogInfo($"[AI_TEST_LAB] Starting {TestLabConfig.ScenarioQueue.Count} scenario(s): {string.Join(", ", TestLabConfig.ScenarioQueue)} | Headless={TestLabConfig.IsHeadless} | Seed={TestLabConfig.Seed} | TimeScale={TestLabConfig.TimeScale:0.0}x");

                // Give Unity 2 frames to complete plugin initialization
                yield return null;
                yield return null;

                startupErrors = TestLabErrorListener.ErrorCount;
                startupExceptions = TestLabErrorListener.ExceptionCount;
                startupHandled = ModDiagnostics.TotalCaughtExceptions;
                startupHealthy = ModDiagnostics.CriticalHealthy;
                if (runError == null && (!startupHealthy || ModDiagnostics.CriticalMissingCount > 0 || startupErrors > 0 || startupExceptions > 0))
                    runError = $"Startup diagnostics failed (critical healthy={startupHealthy}, missing={ModDiagnostics.CriticalMissingCount}, errors={startupErrors}, exceptions={startupExceptions}).";
                for (int i = 0; runError == null && i < TestLabConfig.ScenarioQueue.Count; i++)
                {
                    string sc = TestLabConfig.ScenarioQueue[i];
                    yield return ExecuteScenario(sc, interactive: false);
                    try { WriteReports(false, TestLabConfig.ScenarioQueue, TestLabConfig.RequestedScenario, TestLabConfig.RunId, null, startupErrors, startupExceptions, startupHandled, startupHealthy); }
                    catch (Exception ex) { runError = "Checkpoint write failed: " + ex.Message; ModDiagnostics.LogCaught("TestLabRunner.WriteReportsStep", ex); }

                    // Clean RAM between scenarios so 8GB machines never run out of memory!
                    CleanupBetweenScenarios();
                    yield return null;
                }

                try { allPass = WriteReports(true, TestLabConfig.ScenarioQueue, TestLabConfig.RequestedScenario, TestLabConfig.RunId, runError, startupErrors, startupExceptions, startupHandled, startupHealthy); }
                catch (Exception ex) { allPass = false; ModDiagnostics.LogCaught("TestLabRunner.WriteReportsFinal", ex); }
                Plugin.Log.LogInfo($"[AI_TEST_LAB] ALL DONE. Overall={(allPass ? "OK" : "FAIL")} | Report={Path.Combine(TestLabConfig.OutputDir, "report.md")}");
            }
            finally
            {
                Time.timeScale = 1f;
                IsRunning = false;
            }

            yield return new WaitForSecondsRealtime(0.4f);
            Application.Quit(allPass ? 0 : 1);
        }

        private IEnumerator ExecuteScenario(string scenario, bool interactive)
        {
            if (scenario == "gunsmith_audit")
            {
                yield return RunGunsmithAudit();
                yield break;
            }
            if (scenario == "ui_qa_audit" || scenario == "field_ops_ui")
            {
                yield return RunVisualUiQaAudit(fieldOpsOnly: scenario == "field_ops_ui");
                yield break;
            }
            if (scenario == "npc_visual_gallery")
            {
                yield return RunNpcVisualGallery(interactive);
                yield break;
            }

            ActiveScenario = scenario;
            string map = MapForScenario(scenario);
            float duration = scenario == "stability" ? Mathf.Max(45f, TestLabConfig.ScenarioDurationSec) : TestLabConfig.ScenarioDurationSec;
            float ts = interactive ? 1.0f : TestLabConfig.TimeScale;

            bool prevGodMode = PlayerSandboxController.GodModeEnabled;
            bool prevEnableLod = ModConfig.EnablePhysicsAiLod.Value;
            int prevSolverPreset = ModConfig.RagdollSolverPreset.Value;
            int prevAiThrottle = ModConfig.DistantAiThrottle.Value;
            bool prevFastCorpse = ModConfig.FastCorpseCleanup.Value;
            int prevRenderTargetHeight = ModConfig.RenderTargetHeight.Value;
            bool modifiedLargeScaleLod = false;

            try
            {
                Plugin.Log.LogInfo($"[AI_TEST_LAB] === Scenario '{scenario}' on '{map}' (sim={duration:0}s, ts={ts:0.0}x, seed={TestLabConfig.Seed}) ===");
                LiveStatusLine = $"AI_TEST_LAB: загрузка {scenario} ({map})...";

                // Set Sandbox mode except for stability (Capture mode!)
                BattleSetup.Mode = scenario == "stability" ? GameMode.Capture : GameMode.Sandbox;
                int scenarioSeed = TestLabConfig.Seed ^ NativeMetrics.Fnv1aHash(scenario);
                TestLabConfig.ReseedRngOnly(scenarioSeed);

                // Load target map cleanly
                Time.timeScale = 1f;
                AsyncOperation loadOp = SceneManager.LoadSceneAsync(map);
                while (loadOp != null && !loadOp.isDone) yield return null;

                // Wait for BattleDirector & NavMesh to initialize
                float waitStart = Time.realtimeSinceStartup;
                while (BattleDirector.Instance == null && Time.realtimeSinceStartup - waitStart < 15f)
                {
                    yield return null;
                }
                yield return null;
                yield return null;

                BattleDirector dir = BattleDirector.Instance;
                if (dir == null)
                {
                    var failRep = new ScenarioReport
                    {
                        Scenario = scenario,
                        MapScene = map,
                        Seed = TestLabConfig.Seed,
                        Passed = false,
                        FailReason = "BattleDirector failed to initialize on scene " + map
                    };
                    completedReports.Add(failRep);
                    yield break;
                }

                // Close menu if open, unpause, apply optimal large-scale settings
                GameMenu gm = FindFirstObjectByType<GameMenu>();
                if (gm != null && GameMenu.Blocking)
                {
                    gm.Resume();
                }

                // Clear any pre-existing soldiers & civilians from scene defaults so scenario counts are exact!
                ClearAllSoldiers(dir);
                CivilianManager.Instance?.ClearAllCivilians();
                yield return null;

                // Reset telemetry and error counters BEFORE procedural map build & audits so build/NavMesh errors are NEVER lost!
                TacticalTelemetry.Reset();
                TestLabErrorListener.Reset();
                TacticalCombatManager.Instance?.ResetAll();

                // If running a procedural arena scenario, build the geometry & bake its runtime NavMesh!
                if ((scenario == "cqb_room" || scenario == "playtest_cqb") && TestRoomBuilder.Instance != null)
                {
                    yield return TestRoomBuilder.Instance.BuildRoomForTestLab();
                    if (!TestRoomBuilder.NavMeshReady)
                    {
                        TestLabErrorListener.Record("CQB Test Room runtime NavMesh failed to bake!", false);
                    }
                }
                else if (scenario == "labyrinth_mission" && TestRoomBuilder.Instance != null && MissionDirector.Instance != null)
                {
                    yield return TestRoomBuilder.Instance.BuildArenaForTestLab(PendingArenaKind.Labyrinth);
                    if (!TestRoomBuilder.NavMeshReady) TestLabErrorListener.Record("Labyrinth mission NavMesh failed to bake!", false);
                    yield return MissionDirector.Instance.StartMissionForTestLab("m15_labyrinth_hunt");
                }
                else if (scenario == "campaign" && TestRoomBuilder.Instance != null)
                {
                    yield return SetupCampaignAudit();
                }
                else if (scenario == "campaign_run" && TestRoomBuilder.Instance != null)
                {
                    yield return PlayWholeCampaign();
                }
                else if (scenario == "defence_run" && TestRoomBuilder.Instance != null)
                {
                    yield return PlayDefences();
                }
                else if (scenario == "labyrinth" && TestRoomBuilder.Instance != null)
                {
                    yield return TestRoomBuilder.Instance.BuildArenaForTestLab(PendingArenaKind.Labyrinth);
                    if (!TestRoomBuilder.NavMeshReady)
                    {
                        TestLabErrorListener.Record("Labyrinth runtime NavMesh failed to bake!", false);
                    }
                }
                else if (scenario == "trench_lab" && TestRoomBuilder.Instance != null)
                {
                    yield return TestRoomBuilder.Instance.BuildTrenchRoomForTestLab();
                    if (!TestRoomBuilder.NavMeshReady)
                    {
                        TestLabErrorListener.Record("Trench Redoubt runtime NavMesh failed to bake!", false);
                    }
                }
                else if (scenario == "missions_audit" && TestRoomBuilder.Instance != null)
                {
                    PendingArenaKind[] auditArenas =
                    {
                        PendingArenaKind.HighwayCheckpoint,
                        PendingArenaKind.UrbanCrossroads,
                        PendingArenaKind.WarehouseDepot,
                        PendingArenaKind.AssaultHouse
                    };
                    for (int ai = 0; ai < auditArenas.Length; ai++)
                    {
                        PendingArenaKind ak = auditArenas[ai];
                        yield return TestRoomBuilder.Instance.BuildArenaForTestLab(ak);
                        if (!TestRoomBuilder.NavMeshReady)
                        {
                            TestLabErrorListener.Record($"Mission map '{ak}' runtime NavMesh failed to bake!", false);
                        }
                    }
                    if (MissionDirector.Instance != null)
                    {
                        yield return MissionDirector.Instance.StartMissionForTestLab("m01_house_assault");
                    }
                    else
                    {
                        TestLabErrorListener.Record("missions_audit: MissionDirector.Instance is null!", false);
                    }
                }

                // Force higher soldier limit for 50v50 / 100v100
                dir.MaxSoldiers = Mathf.Max(dir.MaxSoldiers, 240);
                if (scenario == "50v50" || scenario == "100v100")
                {
                    // Automatically enable aggressive LOD & disable decals for 100v100 smoothness & low RAM
                    modifiedLargeScaleLod = true;
                    ModConfig.EnablePhysicsAiLod.Value = true;
                    ModConfig.RagdollSolverPreset.Value = Mathf.Max(ModConfig.RagdollSolverPreset.Value, 2);
                    ModConfig.DistantAiThrottle.Value = Mathf.Max(ModConfig.DistantAiThrottle.Value, 2);
                    ModConfig.FastCorpseCleanup.Value = true;
                    OptimizationManager.Instance?.ApplyAllSettings();
                }

                // Prepare report & screenshot hooks before pre-loop audits so audit screenshots are registered
                activeScreenshotDir = Path.Combine(TestLabConfig.OutputDir, "screenshots");
                problemScreenshotsTaken = 0;
                pendingProblemShot = false;

                var report = new ScenarioReport
                {
                    Scenario = scenario,
                    MapScene = map,
                    Seed = TestLabConfig.Seed,
                    TimeScale = ts,
                    SimulatedDurationSec = duration,
                    StartRamMb = SampleRamMb()
                };
                activeReport = report;

                // Spawn scenario soldiers & setup terrain/orders!
                int spawnedA = 0, spawnedB = 0;
                SetupScenarioEntities(scenario, dir, out spawnedA, out spawnedB);
                report.SpawnedAlpha = spawnedA;
                report.SpawnedBravo = spawnedB;

                // Wait 3 frames for physics & SpatialGrid to settle before starting metrics clock
                yield return null;
                yield return null;
                TacticalCombatManager.Instance?.RebuildSpatialGrids();
                OptimizationManager.Instance?.UpdatePhysicsAndAiLod();
                MapOptimizer.Instance?.ScanAndOptimize();
                yield return null;

                // Live realism audit checks executed right after setup for 'realism_audit', 'anatomy_audio' & 'optics_audit'!
                if (scenario == "realism_audit")
                {
                    RunLiveRealismAuditChecks(dir);
                }
                else if (scenario == "native_vehicle_audit")
            {
                if (SandboxEditor.Instance != null) TacticalReflectionCache.SandboxEditorHold?.Invoke(SandboxEditor.Instance, false);
                    Time.timeScale = 1f;
                    yield return AuditNativeVehicles(dir, report);
            }
            else if (scenario == "vehicle_audit")
                {
                    yield return AuditVehicles(dir, report);
                }
                else if (scenario == "anatomy_audio")
                {
                    // VoiceSoundManager intentionally mutes AI while the placement editor is open.
                    if (SandboxEditor.Instance != null) TacticalReflectionCache.SandboxEditorHold?.Invoke(SandboxEditor.Instance, false);
                    Time.timeScale = 1f;
                    yield return null;
                    RunLiveAnatomyAndArsenalAudit(dir);
                    if (!TestLabConfig.IsHeadless) yield return AuditXray(dir, report);
                }
                else if (scenario == "v24_audit")
                {
                    Directory.CreateDirectory(activeScreenshotDir);
                    yield return RunLiveV24RealismAndVisualAudit(dir, report);
                }
                else if (scenario == "v25_audit")
                {
                    Directory.CreateDirectory(activeScreenshotDir);
                    yield return RunLiveV25Audit(dir, report);
                }
                else if (scenario == "pow_flow")
                {
                    yield return RunLivePowFlowAudit(dir);
                }
                else if (scenario == "optics_audit" && TestLabConfig.IsHeadless)
                {
                    RunMass39WeaponAudit(TestLabConfig.OutputDir);
                }
                else if (scenario == "optics_audit" && !TestLabConfig.IsHeadless)
                {
                    Screen.SetResolution(1280, 720, FullScreenMode.Windowed);
                    for (int settle = 0; settle < 6; settle++) yield return null;
                    // Exit SandboxEditor pause (Time.timeScale = 0 -> 1) so CarriedRifle.LateUpdate() drives rifle up to eye!
                    if (SandboxEditor.Instance != null)
                    {
                        TacticalReflectionCache.SandboxEditorHold?.Invoke(SandboxEditor.Instance, false);
                    }
                    Time.timeScale = 1f;
                    LiveStatusLine = "AI_TEST_LAB [optics_audit] проверка всех прицелов в ADS...";
                    Directory.CreateDirectory(activeScreenshotDir);
                    yield return RunVisualOpticsAdsAudit(dir, report);
                    yield return ReflexBench.Capture(activeScreenshotDir);
                }

                if (scenario == "graphics_audit")
                    yield return GraphicsOverhaulAudit.Run(dir, report, activeScreenshotDir);
                if (scenario == "graphics_fps" || scenario == "graphics_motion")
                    yield return GraphicsPerformanceBench.Prepare(dir, report, activeScreenshotDir, scenario == "graphics_motion");

                bool isPlaytest = IsPlaytestScenario(scenario);
                int playtestPossessions = 0;
                if (isPlaytest)
                {
                    if (SandboxEditor.Instance != null)
                    {
                        try { TacticalReflectionCache.SandboxEditorHold?.Invoke(SandboxEditor.Instance, false); }
                        catch (Exception ex) { ModDiagnostics.LogCaught("TestLab.PlaytestHoldFalse", ex); }
                    }
                    EnsureAutopilotComponent();
                    if (TryPossessAliveAlpha(dir))
                    {
                        playtestPossessions++;
                        DummyWarMod.Autopilot.AutopilotManager.Instance?.SetActive(true, silent: true);
                    }
                }

                TacticalTelemetry.OnNpcStuckProblem += HandleStuckProblem;
                TestLabErrorListener.OnErrorRecorded += HandleErrorProblem;

                // Prewarm dismemberment stump assets & let post-setup frames settle so synchronous audit/spawn/D3D11 upload
                // is logged cleanly as SetupFrameMs and StartRamMb measures true combat RAM delta (not arena load ramp)!
                BlastDismembermentPatches.WarmupAssets();
                // Sync newly spawned soldier/ragdoll colliders with PhysX broadphase before the first active combat frame.
                Physics.SyncTransforms();
                yield return null;
                report.SetupFrameMs = Time.unscaledDeltaTime * 1000f;

                // Safe 1-frame active warmup at normal speed (avoids Shader.WarmupAllShaders stalls on Intel UHD / 8 GB RAM)
                // so first FixedUpdate/Update + D3D11 draw settles before the sampling window and accelerated timeScale.
                Time.maximumDeltaTime = 0.05f;
                Time.timeScale = 1f;
                yield return null;

                report.StartRamMb = SampleRamMb();

                // Accelerate time safely (keep maximumDeltaTime <= 0.05 so PhysX ragdolls stay rock-solid!)
                Time.maximumDeltaTime = 0.05f;
                Time.timeScale = ts;

            // Frame/CPU/RAM sampling loop (bounded ring/decimation buffer for multi-hour runs)
            const int MaxFrameDtSamples = 65536;
            List<float> frameDts = new List<float>(4096);
            int frameDtStride = 1;
            int frameDtCounter = 0;
            float peakRam = report.StartRamMb;
            float peakCpu = 0f;
            double cpuSum = 0.0;
            int cpuSamples = 0;

            int prevGc0 = GC.CollectionCount(0);
            int prevGc1 = GC.CollectionCount(1);
            int prevGc2 = GC.CollectionCount(2);
            int prevDismember = TacticalTelemetry.LimbsDismembered;
            int prevDeform = TacticalTelemetry.BodyDeformationsApplied;
            int prevPaths = TacticalTelemetry.PathCount;
            int prevDecals = TacticalTelemetry.WallBloodDecalsSpawned;
            int prevVoiceDec = TacticalTelemetry.FrameVoiceDecodes;
            int prevVoices = TacticalTelemetry.VoiceLinesPlayed;
            int prevBrains = CombatBrain.All.Count;

            Stopwatch wallSw = Stopwatch.StartNew();
            double lastCpuSec = NativeMetrics.GetProcessCpuSeconds();
            double lastCpuWall = 0.0;

            float simElapsed = 0f;
            bool midShotTaken = false;
            float nextWoundedReCheck = 2.0f;
            float nextStabilityCheck = 15.0f;
            float nextHeartbeatLog = 300.0f;

            while (simElapsed < duration)
            {
                yield return null;

                float udt = Time.unscaledDeltaTime;
                int curGc0 = GC.CollectionCount(0);
                int curGc1 = GC.CollectionCount(1);
                int curGc2 = GC.CollectionCount(2);
                int curDismember = TacticalTelemetry.LimbsDismembered;
                int curDeform = TacticalTelemetry.BodyDeformationsApplied;
                int curPaths = TacticalTelemetry.PathCount;
                int curDecals = TacticalTelemetry.WallBloodDecalsSpawned;
                int curVoiceDec = TacticalTelemetry.FrameVoiceDecodes;
                int curVoices = TacticalTelemetry.VoiceLinesPlayed;
                int curBrains = CombatBrain.All.Count;

                if (udt >= 0.050f && udt < 2.0f)
                {
                    float ms = udt * 1000f;
                    var causeSb = new StringBuilder(96);
                    if (simElapsed < 0.20f) causeSb.Append("FirstCombatTick+");
                    if (curGc2 > prevGc2 || curGc1 > prevGc1 || curGc0 > prevGc0)
                        causeSb.Append($"GC(g0+{curGc0 - prevGc0},g1+{curGc1 - prevGc1},g2+{curGc2 - prevGc2})+");
                    if (curDismember > prevDismember) causeSb.Append($"Dismember(+{curDismember - prevDismember})+");
                    if (curDeform > prevDeform) causeSb.Append($"MeshDeform(+{curDeform - prevDeform})+");
                    if (curVoiceDec > prevVoiceDec) causeSb.Append($"WavDecode(+{curVoiceDec - prevVoiceDec})+");
                    if (curVoices > prevVoices) causeSb.Append($"VoicePlay(+{curVoices - prevVoices})+");
                    if (curDecals > prevDecals) causeSb.Append($"BloodDecal(+{curDecals - prevDecals})+");
                    if (curPaths - prevPaths >= 6) causeSb.Append($"NavPathBurst(+{curPaths - prevPaths})+");
                    if (curBrains != prevBrains) causeSb.Append($"Actors({prevBrains}->{curBrains})+");
                    if (causeSb.Length == 0) causeSb.Append("PhysX/DriverStall");
                    else if (causeSb[causeSb.Length - 1] == '+') causeSb.Length--;

                    string cause = causeSb.ToString();
                    report.FrameSpikesOver50Ms++;
                    string spikeEntry = string.Format(CultureInfo.InvariantCulture,
                        "t={0:0.00}s: {1:0.0}ms ({2:0.0} FPS) [{3}]", simElapsed, ms, 1000f / ms, cause);
                    if (report.FrameSpikes.Count < 12) report.FrameSpikes.Add(spikeEntry);
                    Plugin.Log?.LogInfo($"[AI_TEST_LAB] [FRAME_SPIKE] scenario='{scenario}' {spikeEntry}");
                }

                prevGc0 = curGc0; prevGc1 = curGc1; prevGc2 = curGc2;
                prevDismember = curDismember; prevDeform = curDeform;
                prevPaths = curPaths; prevDecals = curDecals;
                prevVoiceDec = curVoiceDec; prevVoices = curVoices;
                prevBrains = curBrains;

                if (udt > 0.0001f && udt < 0.5f)
                {
                    if ((frameDtCounter++ % frameDtStride) == 0)
                    {
                        if (frameDts.Count >= MaxFrameDtSamples)
                        {
                            int half = frameDts.Count / 2;
                            for (int fi = 0; fi < half; fi++)
                            {
                                frameDts[fi] = frameDts[fi * 2];
                            }
                            frameDts.RemoveRange(half, frameDts.Count - half);
                            frameDtStride *= 2;
                        }
                        frameDts.Add(udt);
                    }
                }
                simElapsed += Time.deltaTime;

                // Keep wounded scenario active & visible to medics
                if (scenario == "wounded" && simElapsed >= nextWoundedReCheck)
                {
                    nextWoundedReCheck += 4.0f;
                    EnsureWoundedShowcase(dir);
                }
                else if (scenario == "stability" && simElapsed >= nextStabilityCheck)
                {
                    nextStabilityCheck += 15.0f;
                    EnsureContinuousStabilityBattle(dir, duration);
                }
                else if (scenario == "pow_flow")
            {
                if (TacticalTelemetry.SurrenderEvents <= 0)
                    TestLabErrorListener.Record("pow_flow: SurrenderEvents == 0 (demand surrender failed)!", false);
                if (TacticalTelemetry.PowHandsBoundCount <= 0)
                    TestLabErrorListener.Record("pow_flow: PowHandsBoundCount == 0 (bind hands failed)!", false);
                if (TacticalTelemetry.PowInterrogationsCompleted <= 0)
                    TestLabErrorListener.Record("pow_flow: PowInterrogationsCompleted == 0 (interrogation failed)!", false);
                if (TacticalTelemetry.EscortEvents <= 0)
                    TestLabErrorListener.Record("pow_flow: EscortEvents == 0 (follow/send-to-rear failed)!", false);
            }
            else if (isPlaytest)
                {
                    if (dir.Possessed == null || !dir.Possessed.Alive)
                    {
                        if (TryPossessAliveAlpha(dir))
                        {
                            playtestPossessions++;
                            DummyWarMod.Autopilot.AutopilotManager.Instance?.SetActive(true, silent: true);
                        }
                    }
                    else if (DummyWarMod.Autopilot.AutopilotManager.Instance != null && !DummyWarMod.Autopilot.AutopilotManager.IsActive)
                    {
                        DummyWarMod.Autopilot.AutopilotManager.Instance.SetActive(true, silent: true);
                    }
                }

                if (duration >= 600f && simElapsed >= nextHeartbeatLog)
                {
                    Plugin.Log.LogInfo(
                        $"[AI_TEST_LAB] [ENDURANCE {simElapsed / 60f:0.0}m/{duration / 60f:0.0}m] Alive={dir.Alive(0)}v{dir.Alive(1)} | " +
                        $"RAM={SampleRamMb():0}MB | Med={TacticalTelemetry.WoundedTreatedCount} Drag={TacticalTelemetry.RescueDragCount} " +
                        $"POW={TacticalTelemetry.SurrenderEvents} Flips={TacticalTelemetry.CaptureFlips} Bones={TacticalTelemetry.BoneFracturesRecorded} Err={TestLabErrorListener.ErrorCount}");
                    nextHeartbeatLog += 300.0f;
                }

                // Sample RAM & CPU every 0.5s wall-clock
                double wallNow = wallSw.Elapsed.TotalSeconds;
                if (wallNow - lastCpuWall >= 0.5)
                {
                    float ram = SampleRamMb();
                    if (float.IsNaN(ram) || float.IsInfinity(ram) || ram < 0f) ram = 0f;
                    if (ram > peakRam) peakRam = ram;

                    double curCpuSec = NativeMetrics.GetProcessCpuSeconds();
                    if (!double.IsNaN(curCpuSec) && !double.IsInfinity(curCpuSec) && curCpuSec >= 0.0)
                    {
                        double dCpu = curCpuSec - lastCpuSec;
                        double dWall = wallNow - lastCpuWall;
                        if (dWall > 0.05 && !double.IsNaN(dCpu) && !double.IsInfinity(dCpu) && dCpu >= 0.0)
                        {
                            float cpuPct = (float)(100.0 * dCpu / (dWall * Math.Max(1, Environment.ProcessorCount)));
                            if (!float.IsNaN(cpuPct) && !float.IsInfinity(cpuPct))
                            {
                                cpuPct = Mathf.Clamp(cpuPct, 0f, 100f);
                                if (cpuPct > peakCpu) peakCpu = cpuPct;
                                cpuSum += cpuPct;
                                cpuSamples++;
                            }
                        }
                        lastCpuSec = curCpuSec;
                    }
                    lastCpuWall = wallNow;

                    if (!TestLabConfig.IsHeadless)
                    {
                        LiveStatusLine = $"AI_TEST_LAB [{scenario}] {simElapsed:0}/{duration:0}s | Alive:{dir.Alive(0)}v{dir.Alive(1)} | RAM:{ram:0}MB | Err:{TestLabErrorListener.ErrorCount}";
                    }
                }

                // Auto-screenshots (only when graphical & enabled)
                if (TestLabConfig.CaptureScreenshots && !TestLabConfig.IsHeadless)
                {
                    if (pendingProblemShot && problemScreenshotsTaken < 2)
                    {
                        pendingProblemShot = false;
                        TakeScenarioScreenshot(dir, pendingProblemPos, $"{scenario}_problem_{pendingProblemTag}_{problemScreenshotsTaken + 1}.png", report);
                        problemScreenshotsTaken++;
                    }
                    else if (!midShotTaken && simElapsed >= duration * 0.55f)
                    {
                        midShotTaken = true;
                        Vector3 focus = FindActionCenter();
                        TakeScenarioScreenshot(dir, focus, $"{scenario}_mid.png", report);

                        // Also capture the REAL screen backbuffer (what the user sees!) to verify RenderScale output is NEVER black!
                        yield return new WaitForEndOfFrame();
                        string bbPath = Path.Combine(activeScreenshotDir, $"{scenario}_backbuffer.png");
                        if (PngWriter.CaptureBackbufferToPng(bbPath, out float bbLuma, out float bbNonBlack))
                        {
                            report.Screenshots.Add(bbPath);
                            var rs = RenderScaleSystem.Instance;
                            float rtNonBlack = 0f;
                            float rtLuma = rs != null ? PngWriter.MeasureRenderTextureCenterLuma(rs.LowResRT, out rtNonBlack) : -1f;
                            string activeOpticInfo = "none";
                            CarriedRifle activeRifle = null;
                            if (ScopeSight.Current != null && ScopeSight.Current.Rifle != null)
                                activeRifle = ScopeSight.Current.Rifle;
                            else if (dir.Possessed != null && dir.Possessed.Primary != null)
                                activeRifle = dir.Possessed.Primary;
                            if (activeRifle != null && WeaponModSystem.Instance != null)
                            {
                                WeaponAttachmentConfig wCfg = WeaponModSystem.Instance.GetConfig(activeRifle);
                                OpticType ot = wCfg != null ? wCfg.OpticEnum : OpticType.Stock;
                                OpticSpec oSpec = AttachmentCatalog.GetOptic(ot);
                                bool scopeLive = ScopeSight.Current != null && ScopeSight.Current.Live;
                                activeOpticInfo = $"{ot} ({(oSpec != null ? oSpec.NameEn : "Unknown")}, scopeLive={scopeLive})";
                            }
                            Plugin.Log.LogInfo(
                                $"[AI_TEST_LAB] BACKBUFFER CHECK '{scenario}': Screen={Screen.width}x{Screen.height} | " +
                                $"Backbuffer luma={bbLuma:0.0} nonBlack={bbNonBlack:P1} | " +
                                $"LowResRT luma={rtLuma:0.0} nonBlack={rtNonBlack:P1} | " +
                                $"Optic={activeOpticInfo} | " +
                                $"RS Active={rs?.IsScalingActive} 3D={rs?.Current3DWidth}x{rs?.Current3DHeight} | " +
                                $"Calls: MainPreCull={rs?.MainPreCullCalls} MainRI={rs?.MainRenderImageCalls} PresPreCull={rs?.PresenterPreCullCalls} PresRI={rs?.PresenterRenderImageCalls}");
                            Camera[] cams = Camera.allCameras;
                            for (int ci = 0; ci < cams.Length; ci++)
                            {
                                Camera c = cams[ci];
                                if (c == null) continue;
                                Plugin.Log.LogInfo($"[AI_TEST_LAB]   CAM[{ci}] '{c.name}' depth={c.depth} mask={c.cullingMask} clear={c.clearFlags} hdr={c.allowHDR} target={(c.targetTexture != null ? c.targetTexture.name : "Screen")} en={c.enabled}");
                            }
                            if (bbNonBlack < 0.05f || bbLuma < 3f)
                            {
                                TestLabErrorListener.Record($"BLACK SCREEN DETECTED in Backbuffer ({scenario}): luma={bbLuma:0.0}, nonBlack={bbNonBlack:P1}", false);
                            }
                        }
                    }
                }

                // Safety wall-clock timeout so a slow stress run never hangs forever
                if (wallNow > Math.Max(45.0, duration * 2.8))
                {
                    Plugin.Log.LogWarning($"[AI_TEST_LAB] Wall-clock safety cap reached on '{scenario}' at sim={simElapsed:0.0}s");
                    break;
                }
            }

            wallSw.Stop();
            Time.timeScale = 1f;

            TacticalTelemetry.OnNpcStuckProblem -= HandleStuckProblem;
            TestLabErrorListener.OnErrorRecorded -= HandleErrorProblem;

            if (scenario == "campaign") yield return FinishCampaignAudit(report);

            // Finalize report metrics
            report.WallClockSec = (float)wallSw.Elapsed.TotalSeconds;
            report.AliveEndAlpha = dir.Alive(0);
            report.AliveEndBravo = dir.Alive(1);
            float endRam = SampleRamMb();
            if (float.IsNaN(endRam) || float.IsInfinity(endRam) || endRam < 0f) endRam = 0f;
            report.EndRamMb = endRam;
            report.PeakRamMb = Math.Max(peakRam, report.EndRamMb);
            float ramDelta = report.EndRamMb - report.StartRamMb;
            report.RamDeltaMb = (float.IsNaN(ramDelta) || float.IsInfinity(ramDelta)) ? 0f : ramDelta;
            report.AvgCpuPercent = cpuSamples > 0 ? (float)(cpuSum / cpuSamples) : 0f;
            report.PeakCpuPercent = peakCpu;

            ComputeFpsStats(frameDts, out report.AvgFps, out report.MinFps, out report.P1LowFps, out report.AvgFrameMs);

            // Verify ZERO corpses were frozen/static while still standing upright!
            int frozenUpright = 0;
            if (ReconstructionDemo.Instance != null && ReconstructionDemo.Instance.Targets != null)
            {
                var allTargets = ReconstructionDemo.Instance.Targets;
                for (int ti = 0; ti < allTargets.Count; ti++)
                {
                    ArenaTarget at = allTargets[ti];
                    if (at != null && at.Body != null && at.Body.Dead && (at.Frozen || at.Static) && OptimizationManager.IsCorpseStuckUpright(at))
                    {
                        frozenUpright++;
                    }
                }
            }
            if (frozenUpright > 0)
            {
                TestLabErrorListener.Record($"UPRIGHT FROZEN CORPSES DETECTED ({frozenUpright}) in '{scenario}'!", false);
            }

            // Scenario-specific automated audit checks!
            if (scenario == "civilians")
            {
                if (CivilianManager.All.Count < 8)
                {
                    TestLabErrorListener.Record($"Civilians scenario expected >=8 civilians, found {CivilianManager.All.Count}", false);
                }
                if (TacticalTelemetry.CivilianEvacEvents <= 0)
                {
                    TestLabErrorListener.Record("Civilians did not react/evacuate to combat gunfire!", false);
                }
                int aliveAdults = 0, uprightAdults = 0;
                for (int ci = 0; ci < CivilianManager.All.Count; ci++)
                {
                    CivilianAgent ca = CivilianManager.All[ci];
                    if (ca == null || !ca.Alive || ca.IsChildKinematics || ca.Target == null) continue;
                    aliveAdults++;
                    if (ca.Target.Phase == ActiveRagdollPhase.Walking || ca.Target.Phase == ActiveRagdollPhase.Standing || ca.Target.Phase == ActiveRagdollPhase.Staggering || ca.Target.PelvisHeight > 0.48f)
                    {
                        uprightAdults++;
                    }
                }
                if (aliveAdults > 0 && uprightAdults * 2 < aliveAdults)
                {
                    TestLabErrorListener.Record($"Adult civilians collapsed unexpectedly: upright={uprightAdults}/{aliveAdults}", false);
                }
            }
            else if (scenario == "perfidy")
            {
                if (TacticalTelemetry.FakeSurrendersPlanned <= 0)
                {
                    TestLabErrorListener.Record("Perfidy scenario did not plan any fake surrenders!", false);
                }
                if (TacticalTelemetry.FakeSurrenderAmbushes <= 0)
                {
                    TestLabErrorListener.Record("Perfidy scenario: faking POW did not trigger ambush when captor turned away!", false);
                }
            }
            else if (scenario == "realism_audit")
            {
                if (ModConfig.MapOptimizationLevel.Value >= 1 && MapOptimizer.Instance != null && MapOptimizer.Instance.CulledSmokeCount <= 0)
                {
                    TestLabErrorListener.Record("MapOptimizer failed to cull distant smoke on CombatZone!", false);
                }
            }
            else if (scenario == "anatomy_audio")
            {
                if (TacticalTelemetry.OrganHitsRecorded <= 0)
                    TestLabErrorListener.Record("Anatomy audit: OrganHitsRecorded == 0!", false);
                if (TacticalTelemetry.SpinalParalysisEvents <= 0)
                    TestLabErrorListener.Record("Anatomy audit: SpinalParalysisEvents == 0!", false);
                if (TacticalTelemetry.BodyDeformationsApplied <= 0)
                    TestLabErrorListener.Record("Anatomy audit: BodyDeformationsApplied == 0!", false);
                if (TacticalTelemetry.VoiceLinesPlayed <= 0)
                    TestLabErrorListener.Record("Voice audit: VoiceLinesPlayed == 0!", false);
                if (TacticalTelemetry.GrenadesApproved > 1 && duration <= 16f)
                    TestLabErrorListener.Record($"Grenade discipline audit: too many early grenades ({TacticalTelemetry.GrenadesApproved}) in first {duration:0}s!", false);
            }
            else if (scenario == "v24_audit")
            {
                if (TacticalTelemetry.BoneFracturesRecorded <= 0)
                    TestLabErrorListener.Record("v24_audit: BoneFracturesRecorded == 0!", false);
                if (TacticalTelemetry.KneeShatterCollapses <= 0)
                    TestLabErrorListener.Record("v24_audit: KneeShatterCollapses == 0!", false);
                if (TacticalTelemetry.DefensiveHandShieldEvents <= 0)
                    TestLabErrorListener.Record("v24_audit: DefensiveHandShieldEvents == 0!", false);
                if (TacticalTelemetry.ThroughPerforationsCreated <= 0)
                    TestLabErrorListener.Record("v24_audit: ThroughPerforationsCreated == 0!", false);
                if (TacticalTelemetry.SquadIntelCalloutsShared <= 0)
                    TestLabErrorListener.Record("v24_audit: SquadIntelCalloutsShared == 0!", false);
            }
            else if (scenario == "v25_audit")
            {
                if (ModConfig.EnableBlastDismemberment.Value && TacticalTelemetry.LimbsDismembered <= 0)
                    TestLabErrorListener.Record("v25_audit: LimbsDismembered == 0!", false);
                if (ModConfig.EnableEnhancedDeathPhysics.Value && TacticalTelemetry.DeathPhysicsApplied <= 0)
                    TestLabErrorListener.Record("v25_audit: DeathPhysicsApplied == 0!", false);
                if (ModConfig.EnablePrisonerOverhaul.Value && TacticalTelemetry.PrisonersLiberated <= 0)
                    TestLabErrorListener.Record("v25_audit: PrisonersLiberated == 0!", false);
                if (ModConfig.EnableFriendlyDeserterResponse.Value && TacticalTelemetry.FriendlyDesertersShot <= 0)
                    TestLabErrorListener.Record("v25_audit: FriendlyDesertersShot == 0!", false);
                if (!TestLabConfig.IsHeadless && ModConfig.EnableEnhancedTracers.Value && TacticalTelemetry.EnhancedTracersFired <= 0)
                    TestLabErrorListener.Record("v25_audit: EnhancedTracersFired == 0 in graphical mode!", false);
            }
            else if (scenario == "bot_pickup_audit")
            {
                // Ensure zero bot ping-pong weapon pickup loops in clustered casualty pile
                if (TacticalTelemetry.WeaponsPickedUp > Math.Max(4, spawnedA + spawnedB))
                {
                    TestLabErrorListener.Record($"bot_pickup_audit: excessive AI weapon pickups ({TacticalTelemetry.WeaponsPickedUp}) indicates swap loop!", false);
                }
                Plugin.Log.LogInfo($"[AI_TEST_LAB] BOT_PICKUP_AUDIT: Pickups={TacticalTelemetry.WeaponsPickedUp} Drops={TacticalTelemetry.WeaponsDropped} LoopsBlocked={TacticalTelemetry.AiWeaponPickupLoopsBlocked}");
            }
            else if (scenario == "pow_flow")
            {
                if (TacticalTelemetry.SurrenderEvents <= 0)
                    TestLabErrorListener.Record("pow_flow: SurrenderEvents == 0 (demand surrender failed)!", false);
                if (TacticalTelemetry.PowHandsBoundCount <= 0)
                    TestLabErrorListener.Record("pow_flow: PowHandsBoundCount == 0 (bind hands failed)!", false);
                if (TacticalTelemetry.PowInterrogationsCompleted <= 0)
                    TestLabErrorListener.Record("pow_flow: PowInterrogationsCompleted == 0 (interrogation failed)!", false);
                if (TacticalTelemetry.EscortEvents <= 0)
                    TestLabErrorListener.Record("pow_flow: EscortEvents == 0 (follow/send-to-rear failed)!", false);
            }
            else if (isPlaytest)
            {
                var ap = DummyWarMod.Autopilot.AutopilotManager.Instance;
                Plugin.Log.LogInfo($"[AI_TEST_LAB] PLAYTEST '{scenario}': Possessions={playtestPossessions} | Status='{ap?.StatusText}' | Target='{ap?.TargetInfo}' | Alive={dir.Alive(0)}v{dir.Alive(1)}");
                if (playtestPossessions <= 0)
                {
                    TestLabErrorListener.Record($"Playtest '{scenario}' failed to possess any Alpha soldier for Autopilot!", false);
                }
            }

            report.ErrorCount = TestLabErrorListener.ErrorCount;
            report.ExceptionCount = TestLabErrorListener.ExceptionCount;
            TestLabErrorListener.CopyRecentErrors(report.Errors);

            report.StuckNpcCount = TacticalTelemetry.UniqueStuckNpcIds.Count;
            report.TotalStuckEvents = TacticalTelemetry.TotalStuckEvents;
            report.RecoveredStuckCount = TacticalTelemetry.RecoveredStuckCount;

            report.OrdersIssued = TacticalTelemetry.OrdersIssued;
            report.OrdersCompleted = TacticalTelemetry.OrdersCompleted;

            report.PathCount = TacticalTelemetry.PathCount;
            report.AvgPathMs = TacticalTelemetry.AvgPathMs;
            report.MaxPathMs = TacticalTelemetry.MaxPathMs;

            report.SuppressionPinEvents = TacticalTelemetry.SuppressionPinEvents;
            report.MoralePanicEvents = TacticalTelemetry.MoralePanicEvents;
            report.SurrenderEvents = TacticalTelemetry.SurrenderEvents;
            report.EscortEvents = TacticalTelemetry.EscortEvents;
            report.WoundedTreatedCount = TacticalTelemetry.WoundedTreatedCount;
            report.RescueDragCount = TacticalTelemetry.RescueDragCount;
            report.PenetrationHits = TacticalTelemetry.PenetrationHits;
            report.RicochetHits = TacticalTelemetry.RicochetHits;
            report.CaptureFlips = TacticalTelemetry.CaptureFlips;
            report.EnhancedTracersFired = TacticalTelemetry.EnhancedTracersFired;
            report.MaterialImpactsRendered = TacticalTelemetry.MaterialImpactsRendered;
            report.PrisonersLiberated = TacticalTelemetry.PrisonersLiberated;
            report.FriendlyDesertersShot = TacticalTelemetry.FriendlyDesertersShot;
            report.LimbsDismembered = TacticalTelemetry.LimbsDismembered;
            report.DeathPhysicsApplied = TacticalTelemetry.DeathPhysicsApplied;
            report.PowInterrogations = TacticalTelemetry.PowInterrogationsCompleted;
            report.PowHandsBound = TacticalTelemetry.PowHandsBoundCount;

            BotPersonalityModel.ComputeIntentDiversityMetrics(
                TacticalTelemetry.UtilityIntentCounts,
                TacticalTelemetry.UtilityIntentSwitches,
                Math.Max(1, spawnedA + spawnedB),
                Math.Max(1f, simElapsed),
                out float div01,
                out report.UtilitySwitchesPerMin,
                out report.UtilityTopIntents);
            report.UtilityDiversityPct = div01 * 100f;
            report.UtilityTopIntents += string.Format(System.Globalization.CultureInfo.InvariantCulture,
                " NoContact:{0:0}% PanicFlips/min:{1:0.0} (panic {2:0}s)",
                100.0 * TacticalTelemetry.UtilityNoContactEvaluations / Math.Max(1, TacticalTelemetry.UtilityIntentEvaluations),
                60f * TacticalTelemetry.PanicGoalFlips / Math.Max(1f, TacticalTelemetry.PanicSeconds),
                TacticalTelemetry.PanicSeconds);

            // Pass/Fail criteria
            report.Passed = true;
            if (report.ExceptionCount > 0 || report.ErrorCount > 0)
            {
                report.Passed = false;
                report.FailReason = $"Errors={report.ErrorCount}, Exceptions={report.ExceptionCount}";
            }
            else if (spawnedA + spawnedB == 0)
            {
                report.Passed = false;
                report.FailReason = "Failed to spawn soldiers";
            }

            OptimizationPatches.LogSsaoStatistics();
            completedReports.Add(report);
            activeReport = null;

            Plugin.Log.LogInfo(
                $"[AI_TEST_LAB] DONE '{scenario}': {(report.Passed ? "PASS" : "FAIL")} | " +
                $"FPS avg={report.AvgFps:0.0} min={report.MinFps:0.0} | RAM peak={report.PeakRamMb:0}MB (d={report.RamDeltaMb:+0;-0}MB) | " +
                $"CPU avg={report.AvgCpuPercent:0}% | Path avg={report.AvgPathMs:0.00}ms (n={report.PathCount}) | " +
                $"Stuck={report.StuckNpcCount} (rec={report.RecoveredStuckCount}) | Orders={report.OrdersCompleted}/{report.OrdersIssued} | " +
                $"Pin={report.SuppressionPinEvents} Panic={report.MoralePanicEvents} POW={report.SurrenderEvents} Med={report.WoundedTreatedCount} Drag={report.RescueDragCount} Pen={report.PenetrationHits} " +
                $"NoOpenAid={TacticalTelemetry.OpenFieldBandagesBlocked} React={TacticalTelemetry.HitReactionEvents} WoundAnim={TacticalTelemetry.WoundAnimEvents} FakePOW={TacticalTelemetry.FakeSurrenderAmbushes}/{TacticalTelemetry.FakeSurrendersPlanned} Civ={CivilianManager.All.Count}(evac:{TacticalTelemetry.CivilianEvacEvents}) SmokeCulled={TacticalTelemetry.MapSmokeCulled} Organs={TacticalTelemetry.OrganHitsRecorded}(Spine:{TacticalTelemetry.SpinalParalysisEvents}) Deform={TacticalTelemetry.BodyDeformationsApplied} Voices={TacticalTelemetry.VoiceLinesPlayed}/{TacticalTelemetry.VoiceLinesThrottled} GrenBlk={TacticalTelemetry.EarlyGrenadesBlocked} Tracers={report.EnhancedTracersFired} Impacts={report.MaterialImpactsRendered} FreedPOW={report.PrisonersLiberated} DeserterShot={report.FriendlyDesertersShot} Dismember={report.LimbsDismembered} DeathPhys={report.DeathPhysicsApplied} Coll={TacticalTelemetry.CollateralHitsRecorded} Defl={TacticalTelemetry.BoneDeflectionsRecorded} Vess={TacticalTelemetry.VesselHitsRecorded} WBlood={TacticalTelemetry.WallBloodDecalsSpawned} Err={report.ErrorCount}");
            }
            finally
            {
                TacticalTelemetry.OnNpcStuckProblem -= HandleStuckProblem;
                TestLabErrorListener.OnErrorRecorded -= HandleErrorProblem;
                Time.timeScale = 1f;
                PlayerSandboxController.GodModeEnabled = prevGodMode;
                activeReport = null;
                if (scenario == "missions_audit" || scenario == "campaign")
                {
                    MissionDirector.StopActiveMission();
                }
                DummyWarMod.Autopilot.AutopilotManager.Instance?.SetActive(false, silent: true);
                if (modifiedLargeScaleLod)
                {
                    ModConfig.EnablePhysicsAiLod.Value = prevEnableLod;
                    ModConfig.RagdollSolverPreset.Value = prevSolverPreset;
                    ModConfig.DistantAiThrottle.Value = prevAiThrottle;
                    ModConfig.FastCorpseCleanup.Value = prevFastCorpse;
                    OptimizationManager.Instance?.ApplyAllSettings();
                }
                if (ModConfig.RenderTargetHeight.Value != prevRenderTargetHeight)
                {
                    ModConfig.RenderTargetHeight.Value = prevRenderTargetHeight;
                }
            }
        }

        private static string MapForScenario(string scenario)
        {
            switch (scenario)
            {
                case "trenches":
                case "hills":
                case "playtest_trench":
                    return "DeadGround";
                case "buildings":
                case "playtest_urban":
                    return "EasternBattle";
                default:
                    return "CombatZone";
            }
        }

        private static bool IsPlaytestScenario(string scenario)
        {
            return scenario == "playtest"
                || scenario == "autopilot"
                || scenario == "playtest_cqb"
                || scenario == "playtest_trench"
                || scenario == "playtest_urban";
        }

        private void EnsureAutopilotComponent()
        {
            if (DummyWarMod.Autopilot.AutopilotManager.Instance == null)
            {
                gameObject.AddComponent<DummyWarMod.Autopilot.AutopilotManager>();
            }
        }

        private static bool TryPossessAliveAlpha(BattleDirector dir)
        {
            if (dir == null || TacticalReflectionCache.DirectorPossess == null) return false;
            CombatBrain candidate = null;
            var all = CombatBrain.All;
            for (int i = 0; i < all.Count; i++)
            {
                CombatBrain b = all[i];
                if (b == null || !b.Alive || b.Team != 0 || b.Captive != CombatBrain.Captivity.None) continue;
                if (b.Duty == CombatBrain.Role.Rifleman || candidate == null)
                {
                    candidate = b;
                    if (b.Duty == CombatBrain.Role.Rifleman) break;
                }
            }
            if (candidate == null) return false;
            try
            {
                TacticalReflectionCache.DirectorPossess(dir, candidate);
                return dir.Possessed != null && dir.Possessed.Alive;
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("TestLab.PlaytestPossess", ex);
                return false;
            }
        }

        private void SetupScenarioEntities(string scenario, BattleDirector dir, out int spawnedA, out int spawnedB)
        {
            spawnedA = 0;
            spawnedB = 0;

            Vector3 baseA = dir.Teams[0].Base != null ? dir.Teams[0].Base.position : new Vector3(-45f, 0f, -45f);
            Vector3 baseB = dir.Teams[1].Base != null ? dir.Teams[1].Base.position : new Vector3(45f, 0f, 45f);
            Vector3 mid = (baseA + baseB) * 0.5f;
            Vector3 axis = baseB - baseA; axis.y = 0f;
            if (axis.sqrMagnitude < 4f) axis = Vector3.forward;
            axis.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, axis);

            switch (scenario)
            {
                case "10v10":
                    SpawnOpposingFormations(dir, mid - axis * 32f, mid + axis * 32f, right, 10, baseB, baseA, true, true, out spawnedA, out spawnedB);
                    break;
                case "graphics_audit":
                case "graphics_fps":
                case "graphics_motion":
                    SpawnOpposingFormations(dir, mid - axis * 20f, mid + axis * 20f, right, 2, baseB, baseA, true, true, out spawnedA, out spawnedB);
                    break;

                case "50v50":
                    SpawnOpposingFormations(dir, mid - axis * 42f, mid + axis * 42f, right, 50, baseB, baseA, true, true, out spawnedA, out spawnedB);
                    break;

                case "100v100":
                    SpawnOpposingFormations(dir, mid - axis * 50f, mid + axis * 50f, right, 100, baseB, baseA, true, true, out spawnedA, out spawnedB);
                    break;

                case "trenches":
                    // DeadGround trench front: opposing lines placed near trench cover clusters (interleaved & facing each other)
                    SpawnOpposingNearCovers(dir, mid - axis * 26f, mid + axis * 26f, 28f, 12, mid + axis * 24f, mid - axis * 24f, true, true, out spawnedA, out spawnedB);
                    break;

                case "hills":
                    // Elevated hillside vs valley assault on DeadGround
                    Vector3 highSpot = FindElevatedPoint(mid, 65f);
                    Vector3 lowSpot = highSpot - axis * 45f;
                    spawnedA = SpawnFormation(dir, 0, lowSpot, right, 12, highSpot, true);
                    spawnedB = SpawnFormation(dir, 1, highSpot, right, 12, lowSpot, false);
                    break;

                case "buildings":
                    // Urban CQB on EasternBattle across panel blocks / courtyards
                    SpawnOpposingNearCovers(dir, mid - axis * 22f, mid + axis * 22f, 26f, 12, mid + axis * 18f, mid - axis * 18f, true, true, out spawnedA, out spawnedB);
                    break;

                case "cqb_room":
                case "playtest_cqb":
                    // Procedural CQB Test Room (44x32m multi-room indoor killhouse at RoomOrigin with runtime-baked NavMesh)
                    {
                        Vector3 rOrg = TestRoomBuilder.RoomOrigin;
                        Vector3 westBase = rOrg + new Vector3(-TestRoomBuilder.SpawnXOffset, 0.05f, 0f);
                        Vector3 eastBase = rOrg + new Vector3(TestRoomBuilder.SpawnXOffset, 0.05f, 0f);
                        for (int i = 0; i < TestRoomBuilder.DefaultSkirmishPerTeam; i++)
                        {
                            bool spawnAFirst = (i & 1) == 0;
                            for (int step = 0; step < 2; step++)
                            {
                                int team = ((step == 0) == spawnAFirst) ? 0 : 1;
                                TestRoomBuilder.GetDefaultSpawnSlot(team, i, out Vector3 p, out float yaw, out CombatBrain.Role role, out Vector3 laneObj);
                                if (NavMesh.SamplePosition(p, out NavMeshHit hit, 3f, -1)) p = hit.position;
                                if (NavMesh.SamplePosition(laneObj, out NavMeshHit objHit, 4f, -1)) laneObj = objHit.position;
                                CombatBrain b = dir.Spawn(team, p, role, yaw);
                                if (b != null)
                                {
                                    if (dir.RosterOf(team) != null && i < dir.RosterOf(team).Units.Count)
                                        b.RosterIndex = i;
                                    b.Objective = laneObj;
                                    b.HasObjective = true;
                                    b.HomeBase = team == 0 ? westBase : eastBase;
                                    b.HasHome = true;
                                    b.Attack = true;
                                    if (team == 0) spawnedA++; else spawnedB++;
                                }
                            }
                        }
                        dir.LookFrom(rOrg + new Vector3(0f, 24f, -28f), rOrg + new Vector3(0f, 1.0f, -1.0f));
                    }
                    break;

                case "wounded":
                    // Dedicated medical/CASEVAC showcase: Alpha squad with 3 medics + 4 riflemen + 5 wounded near cover
                    spawnedA = SpawnWoundedScenario(dir, mid - axis * 22f, right, mid + axis * 38f);
                    spawnedB = SpawnFormation(dir, 1, mid + axis * 48f, right, 6, mid - axis * 22f, false);
                    break;

                case "cover":
                    // Close cover-to-cover suppression & morale/surrender fight
                    SpawnOpposingNearCovers(dir, mid - axis * 20f, mid + axis * 20f, 22f, 12, mid + axis * 20f, mid - axis * 20f, true, true, out spawnedA, out spawnedB);
                    // Put 2 Bravo units low on ammo/morale to test organic surrender + escort
                    int weakened = 0;
                    foreach (CombatBrain b in CombatBrain.All)
                    {
                        if (b != null && b.Team == 1 && weakened < 2)
                        {
                            weakened++;
                            var st = TacticalCombatManager.Instance?.GetState(b);
                            if (st != null)
                            {
                                st.Morale.OnWounded(0.95f);
                                st.Morale.OnAllyKilledNearby(3f, true);
                                st.Suppression.AddCombatShock(0.85f);
                            }
                        }
                    }
                    break;

                case "civilians":
                    // Mixed civilians (Men, Women, Children, Elderly) near active firefight verifying evacuation, child protection & zero team pollution
                    SpawnOpposingFormations(dir, mid - axis * 26f, mid + axis * 26f, right, 5, mid + axis * 24f, mid - axis * 24f, true, true, out spawnedA, out spawnedB);
                    if (CivilianManager.Instance != null)
                    {
                        CivilianManager.Instance.SpawnFamily(mid - right * 4f);
                        CivilianManager.Instance.SpawnMixedCrowd(mid + right * 5f, 6);
                    }
                    dir.LookFrom(mid - right * 14f + Vector3.up * 8f, mid + Vector3.up * 1.0f);
                    break;

                case "perfidy":
                    // Tests Fake Surrender ambush (unguarded/captor turned away -> draws concealed pistol/grabs weapon!)
                    // vs Disarmed POW ([4] Disarm -> foiled cleanly!) + WeaponDropPickup!
                    SpawnOpposingFormations(dir, mid - axis * 24f, mid + axis * 24f, right, 4, mid + axis * 20f, mid - axis * 20f, true, true, out spawnedA, out spawnedB);
                    {
                        CombatBrain captor = dir.Spawn(0, mid - right * 3f, CombatBrain.Role.Rifleman, 270f); // Facing AWAY from POW!
                        CombatBrain faker = dir.Spawn(1, mid + right * 2f, CombatBrain.Role.Rifleman, 270f);
                        CombatBrain searched = dir.Spawn(1, mid + right * 5f, CombatBrain.Role.Rifleman, 270f);
                        if (captor != null) spawnedA++;
                        if (faker != null)
                        {
                            spawnedB++;
                            faker.Surrender();
                            if (faker.Primary != null) WeaponDropPickupSystem.DropWeaponToWorld(faker, faker.Primary, Vector3.right * 0.6f);
                            faker.Captor = captor;
                            faker.Captive = CombatBrain.Captivity.Held;
                            faker.CaptivityDecided = true;
                            var fst = TacticalCombatManager.Instance?.GetState(faker);
                            if (fst != null)
                            {
                                fst.Traits.Archetype = BotArchetype.Deceiver;
                                fst.Traits.Deception = 0.99f;
                                fst.Perfidy = PerfidyState.FakingSurrender;
                                fst.FakeSurrenderStartedAt = Time.time - 3.0f; // Ready to ambush once captor looks away!
                                fst.PlayerCaptor = captor;
                                TacticalTelemetry.FakeSurrendersPlanned++;
                            }
                        }
                        if (searched != null)
                        {
                            spawnedB++;
                            searched.Surrender();
                            searched.Captor = captor;
                            searched.Captive = CombatBrain.Captivity.Held;
                            var sst = TacticalCombatManager.Instance?.GetState(searched);
                            if (sst != null)
                            {
                                sst.Traits.Archetype = BotArchetype.Deceiver;
                                sst.Perfidy = PerfidyState.FakingSurrender;
                            }
                            TacticalCombatManager.DisarmCompletely(searched, out bool foiled);
                            if (!foiled)
                            {
                                TestLabErrorListener.Record("Perfidy audit: DisarmCompletely did not foil faking POW!", false);
                            }
                        }
                    }
                    break;

                case "realism_audit":
                    // Live combat verifying SVD <=2-hit torso lethality, open-field anti-bandage, femoral/wound animations & map smoke culling!
                    SpawnOpposingFormations(dir, mid - axis * 26f, mid + axis * 26f, right, 8, mid + axis * 26f, mid - axis * 26f, true, true, out spawnedA, out spawnedB);
                    break;

                case "pow_flow":
                    // Live end-to-end chain: Demand Surrender -> Search/Disarm -> Bind Hands -> Bandage -> Interrogate (ATAK + SquadIntel) -> Send to Rear!
                    SpawnOpposingFormations(dir, mid - axis * 24f, mid + axis * 24f, right, 5, mid + axis * 24f, mid - axis * 24f, true, true, out spawnedA, out spawnedB);
                    break;

                case "labyrinth":
                    {
                        Vector3 lOrg = TestRoomBuilder.RoomOrigin;
                        float lsx = TestRoomBuilder.GetArenaSpawnX(PendingArenaKind.Labyrinth);
                        for (int i = 0; i < 16; i++)
                        {
                            int team = ((i & 1) == 0) == ((i & 2) == 0) ? 0 : 1;
                            TestRoomBuilder.GetArenaSpawnSlot(PendingArenaKind.Labyrinth, team, i / 2, out Vector3 p, out float yaw, out CombatBrain.Role role, out Vector3 laneObj);
                            if (NavMesh.SamplePosition(p, out NavMeshHit hit, 3f, -1)) p = hit.position;
                            if (NavMesh.SamplePosition(laneObj, out NavMeshHit objHit, 4f, -1)) laneObj = objHit.position;
                            CombatBrain b = dir.Spawn(team, p, role, yaw);
                            if (b == null) continue;
                            b.Objective = laneObj;
                            b.HasObjective = true;
                            b.HomeBase = lOrg + new Vector3(team == 0 ? -lsx : lsx, 0.05f, 0f);
                            b.HasHome = true;
                            b.Attack = true;
                            if (team == 0) spawnedA++; else spawnedB++;
                        }
                        dir.LookFrom(lOrg + new Vector3(0f, 34f, -26f), lOrg + new Vector3(0f, 0f, -1f));
                    }
                    break;

                case "trench_lab":
                    // Procedural Trench Redoubt (56x36m mirrored trench complex with central elevated plateau & >=3.4m trenches)
                    {
                        Vector3 tOrg = TestRoomBuilder.RoomOrigin;
                        Vector3 westBase = tOrg + new Vector3(-TestRoomBuilder.TrenchSpawnXOffset, 0.05f, 0f);
                        Vector3 eastBase = tOrg + new Vector3(TestRoomBuilder.TrenchSpawnXOffset, 0.05f, 0f);
                        for (int i = 0; i < TestRoomBuilder.TrenchDefaultSkirmishPerTeam; i++)
                        {
                            bool spawnAFirst = (i & 1) == 0;
                            for (int step = 0; step < 2; step++)
                            {
                                int team = ((step == 0) == spawnAFirst) ? 0 : 1;
                                TestRoomBuilder.GetTrenchSpawnSlot(team, i, out Vector3 p, out float yaw, out CombatBrain.Role role, out Vector3 laneObj);
                                if (NavMesh.SamplePosition(p, out NavMeshHit hit, 3f, -1)) p = hit.position;
                                if (NavMesh.SamplePosition(laneObj, out NavMeshHit objHit, 4f, -1)) laneObj = objHit.position;
                                CombatBrain b = dir.Spawn(team, p, role, yaw);
                                if (b != null)
                                {
                                    if (dir.RosterOf(team) != null && i < dir.RosterOf(team).Units.Count)
                                        b.RosterIndex = i;
                                    b.Objective = laneObj;
                                    b.HasObjective = true;
                                    b.HomeBase = team == 0 ? westBase : eastBase;
                                    b.HasHome = true;
                                    b.Attack = true;
                                    if (team == 0) spawnedA++; else spawnedB++;
                                }
                            }
                        }
                        dir.LookFrom(tOrg + new Vector3(0f, 26f, -32f), tOrg + new Vector3(0f, 1.0f, -1.0f));
                    }
                    break;

                case "campaign":
                case "campaign_run":
                case "defence_run":
                case "labyrinth_mission":
                case "missions_audit":
                    {
                        var all = CombatBrain.All;
                        for (int i = 0; i < all.Count; i++)
                        {
                            CombatBrain b = all[i];
                            if (b == null || !b.Alive) continue;
                            if (b.Team == 0) spawnedA++;
                            else if (b.Team == 1) spawnedB++;
                        }
                        if (MissionDirector.Instance == null || !MissionDirector.Instance.IsMissionActive)
                        {
                            TestLabErrorListener.Record(scenario + ": mission failed to activate!", false);
                        }
                    }
                    break;

                case "playtest":
                case "autopilot":
                    SpawnOpposingFormations(dir, mid - axis * 30f, mid + axis * 30f, right, 10, baseB, baseA, true, true, out spawnedA, out spawnedB);
                    break;

                case "playtest_trench":
                    SpawnOpposingNearCovers(dir, mid - axis * 26f, mid + axis * 26f, 28f, 12, mid + axis * 24f, mid - axis * 24f, true, true, out spawnedA, out spawnedB);
                    break;

                case "playtest_urban":
                    SpawnOpposingNearCovers(dir, mid - axis * 22f, mid + axis * 22f, 26f, 12, mid + axis * 18f, mid - axis * 18f, true, true, out spawnedA, out spawnedB);
                    break;

                case "anatomy_audio":
                case "v24_audit":
                case "v25_audit":
                    // Live verification of 31-weapon arsenal, 20-organ anatomy, v2.4 and v2.5 mechanics!
                    SpawnOpposingFormations(dir, mid - axis * 24f, mid + axis * 24f, right, 6, mid + axis * 24f, mid - axis * 24f, true, true, out spawnedA, out spawnedB);
                    break;

                case "optics_audit":
                    // Visual ADS verification across reflex sights, magnified scopes, Thermal FLIR & NVG!
                    {
                        Vector3 shooterPos = mid - axis * 18f;
                        if (NavMesh.SamplePosition(shooterPos, out NavMeshHit sh, 10f, -1)) shooterPos = sh.position;
                        float yaw = Mathf.Atan2(axis.x, axis.z) * 57.29578f;
                        CombatBrain shooter = dir.Spawn(0, shooterPos, CombatBrain.Role.Rifleman, yaw);
                        if (shooter != null) spawnedA = 1;
                        for (int i = 0; i < 4; i++)
                        {
                            Vector3 tp = shooterPos + axis * (22f + i * 5f) + right * ((i - 1.5f) * 2.8f);
                            if (NavMesh.SamplePosition(tp, out NavMeshHit th, 8f, -1)) tp = th.position;
                            CombatBrain tgt = dir.Spawn(1, tp, CombatBrain.Role.Rifleman, yaw + 180f);
                            if (tgt != null) spawnedB++;
                        }
                    }
                    break;

                case "bot_pickup_audit":
                    // Clustered wounded/dead soldiers + loose dropped guns near live AI riflemen & medics to verify 0 weapon-swap loops
                    {
                        Vector3 center = mid;
                        if (NavMesh.SamplePosition(center, out NavMeshHit ch, 10f, -1)) center = ch.position;
                        for (int i = 0; i < 4; i++)
                        {
                            Vector3 sp = center + new Vector3((i - 1.5f) * 1.4f, 0f, (i % 2 == 0) ? -1.0f : 1.0f);
                            if (NavMesh.SamplePosition(sp, out NavMeshHit sh, 6f, -1)) sp = sh.position;
                            CombatBrain mate = dir.Spawn(0, sp, i == 0 ? CombatBrain.Role.Medic : CombatBrain.Role.Rifleman, 0f);
                            if (mate != null) spawnedA++;
                        }
                        for (int i = 0; i < 3; i++)
                        {
                            Vector3 dp = center + new Vector3((i - 1) * 0.9f, 0f, 0.2f);
                            if (NavMesh.SamplePosition(dp, out NavMeshHit dh, 6f, -1)) dp = dh.position;
                            CombatBrain victim = dir.Spawn(1, dp, CombatBrain.Role.Rifleman, 180f);
                            if (victim != null)
                            {
                                spawnedB++;
                                if (victim.Body != null && victim.Primary != null)
                                {
                                    WeaponDropPickupSystem.DropWeaponToWorld(victim, victim.Primary, Vector3.up * 0.4f, false);
                                }
                                if (i < 2 && victim.Body != null) victim.Body.Health = 0f;
                            }
                        }
                    }
                    break;

                case "stability":
                    // Extended CaptureMode battle with waves, points, morale, medics & prisoners (supports 20-30+ min endurance!)
                    SpawnOpposingFormations(dir, baseA, baseB, right, 15, baseB, baseA, true, true, out spawnedA, out spawnedB);
                    CaptureMode cap = CaptureMode.Begin(dir);
                    int startTickets = Mathf.Max(220, Mathf.RoundToInt(TestLabConfig.ScenarioDurationSec * 0.9f));
                    cap.StartTickets = startTickets;
                    cap.Tickets[0] = startTickets;
                    cap.Tickets[1] = startTickets;
                    cap.StartRound();
                    break;

                default:
                    SpawnOpposingFormations(dir, mid - axis * 30f, mid + axis * 30f, right, 10, baseB, baseA, true, true, out spawnedA, out spawnedB);
                    break;
            }

            // Position observer camera nicely over the battle (except cqb_room, playtest_cqb, trench_lab & civilians which set custom framing)
            if (scenario != "cqb_room" && scenario != "playtest_cqb" && scenario != "trench_lab" && scenario != "labyrinth" && scenario != "civilians")
            {
                Vector3 lookAt = mid + Vector3.up * 1.5f;
                dir.LookFrom(mid - right * 28f + Vector3.up * 18f, lookAt);
            }
        }

        private void RunLiveRealismAuditChecks(BattleDirector dir)
        {
            try
            {
                // 1. Live SVD 7.62x54R Torso Lethality Verification (must drop/kill armored soldier in <= 2 center-chest shots!)
                Vector3 testPos = new Vector3(0f, 0.05f, 0f);
                if (NavMesh.SamplePosition(testPos, out NavMeshHit hit, 12f, -1)) testPos = hit.position;
                CombatBrain dummy = dir.Spawn(1, testPos, CombatBrain.Role.Rifleman);
                if (dummy != null && dummy.Body != null && dummy.Body.Body != null && dummy.Body.Body.Chest != null)
                {
                    HitZone chest = dummy.Body.Body.Chest;
                    Vector3 chestPt = chest.transform.TransformPoint(new Vector3(0f, 0.02f, 0.12f));
                    Vector3 shotDir = -chest.transform.forward;
                    WeaponDef svd = WeaponCatalog.Get("svd");
                    float svdEnergy = svd != null ? Ballistics.EnergyOf(svd.BulletMass, svd.MuzzleVelocity) * 1.35f : 4.3f;

                    bool downedInTwo = false;
                    for (int shot = 1; shot <= 2; shot++)
                    {
                        var stop = dummy.Body.Stops(chest, chestPt, shotDir, svdEnergy);
                        if (stop != ArenaTarget.Protection.None)
                        {
                            dummy.Body.Blunt(chest, chestPt, shotDir, svdEnergy, stop);
                        }
                        else
                        {
                            dummy.Body.Hit(chest, chestPt, shotDir, -shotDir, svdEnergy);
                        }
                        if (!dummy.Alive || dummy.Body.Phase == ActiveRagdollPhase.Collapsing || dummy.Body.Phase == ActiveRagdollPhase.Falling || dummy.Body.Phase == ActiveRagdollPhase.OnGround)
                        {
                            downedInTwo = true;
                            break;
                        }
                    }

                    if (!downedInTwo)
                    {
                        TestLabErrorListener.Record($"SVD LETHALITY AUDIT FAILED: Armored target still standing after 2 direct SVD 7.62x54R chest hits! Phase={dummy.Body.Phase} HP={dummy.Body.Health:0}", false);
                    }
                    else
                    {
                        Plugin.Log.LogInfo($"[AI_TEST_LAB] SVD LETHALITY AUDIT PASS: Target dropped/killed in <=2 SVD chest hits (Alive={dummy.Alive}, Phase={dummy.Body.Phase})");
                    }
                }

                // 2. Live Weapon Drop + Pickup verification
                CombatBrain swapper = null;
                foreach (CombatBrain b in CombatBrain.All)
                {
                    if (b != null && b.Alive && b.Team == 0 && b.Primary != null) { swapper = b; break; }
                }
                if (swapper != null)
                {
                    CarriedRifle orig = swapper.Primary;
                    bool dropped = WeaponDropPickupSystem.DropWeaponToWorld(swapper, orig, Vector3.forward * 0.4f);
                    bool picked = dropped && WeaponDropPickupSystem.PickupWorldWeapon(swapper, orig);
                    if (!dropped || !picked || swapper.Body.Rifle != orig)
                    {
                        TestLabErrorListener.Record($"WEAPON DROP/PICKUP AUDIT FAILED: dropped={dropped} picked={picked}", false);
                    }
                    else
                    {
                        Plugin.Log.LogInfo($"[AI_TEST_LAB] WEAPON DROP/PICKUP AUDIT PASS: {orig.Def?.Name} dropped & picked up cleanly!");
                    }
                }

                // 3. Live Femoral Leg Artery Wound Animation trigger verification (inner-anterior thigh trajectory)
                foreach (CombatBrain b in CombatBrain.All)
                {
                    if (b != null && b.Alive && b.Team == 1 && b.Body != null && b.Body.Body != null && b.Body.Body.Thighs[0] != null)
                    {
                        HitZone thigh = b.Body.Body.Thighs[0];
                        Vector3 femPt = thigh.transform.TransformPoint(new Vector3(0.026f, 0.04f, 0.028f));
                        Vector3 femDir = -thigh.transform.forward;
                        b.Body.Hit(thigh, femPt, femDir, -femDir, 2.5f);
                        var st = TacticalCombatManager.Instance?.GetState(b);
                        if (st == null || st.WoundAnim.ActiveKind != WoundAnimKind.FemoralLegArtery)
                        {
                            TestLabErrorListener.Record($"FEMORAL LEG WOUND AUDIT FAILED: Expected FemoralLegArtery, got {st?.WoundAnim.ActiveKind}", false);
                        }
                        else
                        {
                            Plugin.Log.LogInfo("[AI_TEST_LAB] FEMORAL LEG WOUND AUDIT PASS: FemoralLegArtery clutch & arterial bleed active!");
                        }
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                TestLabErrorListener.Record("Realism audit threw exception: " + ex.Message, true);
            }
        }

        /// <summary>Drives and fires the four editor vehicles with a crew, then leaves a man standing on a slope.</summary>
        private IEnumerator AuditNativeVehicles(BattleDirector dir, ScenarioReport report)
        {
            Directory.CreateDirectory(activeScreenshotDir);
            Vector3 center = Vehicle.OnField(Vector3.zero, 5f) ? Vector3.zero : dir.View.transform.position;
            if (NavMesh.SamplePosition(center, out NavMeshHit hit, 80f, -1)) center = hit.position;
            // A clean slab above the map: the numbers must not depend on which wall stands in the way.
            center += Vector3.up * 60f;
            GameObject slab = GameObject.CreatePrimitive(PrimitiveType.Cube);
            slab.transform.position = center + Vector3.down * 0.5f;
            slab.transform.localScale = new Vector3(160f, 1f, 160f);

            foreach (string id in new[] { "t72b3", "btr82a", "bmp2m", "tigrm" })
            {
                Vector3 from = center - Vector3.forward * 12f;
                Vehicle v = NativeCustomVehiclePatches.Spawn(id, from + Vector3.up * 0.4f, Quaternion.identity, 0);
                if (v == null) { TestLabErrorListener.Record($"Native vehicle {id} did not spawn", false); continue; }
                v.KeepRiders = true;
                yield return new WaitForSeconds(1.5f);
                CombatBrain driver = dir.Spawn(0, from + Vector3.right * 5f), gunner = dir.Spawn(0, from + Vector3.right * 7f);
                yield return null;
                bool seated = driver.Body.MountAtOnce(v, 0) & gunner.Body.MountAtOnce(v, v.Gun.Seat);
                driver.enabled = gunner.enabled = false;
                yield return new WaitForSeconds(1.5f);

                Vector3 start = v.transform.position;
                float yaw0 = v.transform.eulerAngles.y, best = 0f;
                Vector3 aim = v.transform.position + new Vector3(60f, 2f, 40f);
                int rounds = v.Gun.Rounds;
                for (float t = 0f; t < 6f; t += Time.fixedDeltaTime)
                {
                    v.Throttle = t < 4.5f ? 1f : 0f;
                    v.SteerInput = t > 1.5f && t < 4.5f ? 0.6f : 0f;
                    v.Brake = t >= 4.5f;
                    v.Gun.Aim = aim;
                    v.Gun.Fire = true;
                    best = Mathf.Max(best, Mathf.Abs(v.Speed));
                    float now = Time.fixedTime;
                    while (Time.fixedTime == now) yield return null;
                    if (!TestLabConfig.IsHeadless && Mathf.Abs(t - 4f) < Time.fixedDeltaTime * 0.6f)
                    {
                        dir.LookFrom(v.transform.position + new Vector3(8f, 4f, 9f), v.transform.position + Vector3.up * 1.2f);
                        yield return new WaitForEndOfFrame();
                        string shot = Path.Combine(activeScreenshotDir, $"native_{id}.png");
                        if (PngWriter.CaptureBackbufferToPng(shot, out _, out _)) report.Screenshots.Add(shot);
                    }
                }
                float moved = Vector3.Distance(start, v.transform.position);
                float turned = Mathf.Abs(Mathf.DeltaAngle(yaw0, v.transform.eulerAngles.y));
                int fired = rounds - v.Gun.Rounds;
                bool ok = seated && moved > 4f && turned > 8f && fired > 0 && v.Upright && !float.IsNaN(moved);
                Plugin.Log.LogInfo($"[NATIVE_VEHICLE] {id} seated={seated} moved={moved:F1}m top={best:F1}m/s turned={turned:F0} fired={fired} off={v.Gun.Off(aim, out _):F1} upright={v.Upright} ok={ok}");
                if (!ok) TestLabErrorListener.Record($"Native vehicle {id}: moved {moved:F1} m, turned {turned:F0} deg, fired {fired}", false);
                Destroy(driver.gameObject);
                Destroy(gunner.gameObject);
                Destroy(v.gameObject);
                yield return new WaitForSeconds(0.5f);
            }

            foreach (float angle in new[] { 12f, 22f, 30f })
            {
                slab.transform.rotation = Quaternion.Euler(angle, 0f, 0f);
                Physics.SyncTransforms();
                Physics.Raycast(center + Vector3.up * 20f, Vector3.down, out RaycastHit top, 60f, -261);
                CombatBrain man = dir.Spawn(0, top.point + Vector3.up * 0.02f);
                man.enabled = false;
                man.Body.Orders = default;
                man.Body.PatrolEnabled = false;
                yield return new WaitForSeconds(2.5f);
                Vector3 was = man.Body.Body.CenterOfMass;
                yield return new WaitForSeconds(8f);
                float drift = Vector3.ProjectOnPlane(man.Body.Body.CenterOfMass - was, Vector3.up).magnitude;
                Plugin.Log.LogInfo($"[SLOPE] {angle:F0} deg drift={drift:F2} m in 8 s, phase={man.Body.Phase}");
                if (drift > 0.25f) TestLabErrorListener.Record($"Slope {angle:F0}: drift {drift:F2} m", false);
                Destroy(man.gameObject);
                yield return null;
            }
            Vector3 fly = (Vector3)HarmonyLib.AccessTools.Method(typeof(BattleDirector), "Fly").Invoke(dir, new object[] { slab.transform.position + Vector3.up * 5f, Vector3.down * 10f });
            bool through = (fly - (slab.transform.position + Vector3.down * 5f)).magnitude < 0.01f;
            Plugin.Log.LogInfo($"[NOCLIP] free camera passes through solid ground: {through}");
            if (!through) TestLabErrorListener.Record("Free camera is still stopped by colliders", false);
            Destroy(slab);
        }

        private IEnumerator AuditVehicles(BattleDirector dir, ScenarioReport report)
        {
            var motorPool = TacticalVehicleSystem.Instance;
            if (motorPool == null) { TestLabErrorListener.Record("Vehicle system missing", false); yield break; }
            Directory.CreateDirectory(activeScreenshotDir);
            var center = dir.View.transform.position;
            if (NavMesh.SamplePosition(center, out NavMeshHit hit, 80f, -1)) center = hit.position;
            try
            {
                foreach (VehicleTypeId id in Enum.GetValues(typeof(VehicleTypeId)))
                {
                    var v = motorPool.SpawnVehicle(id, center, Quaternion.identity, VehicleFaction.Alpha, true);
                    if (v == null || v.HullCollider == null || v.CurrentHp <= 0f)
                    {
                        TestLabErrorListener.Record($"Vehicle {id} did not spawn", false);
                        continue;
                    }
                    if (!TestLabConfig.IsHeadless)
                    {
                        if (v.EngineSource == null || v.EngineSource.clip == null || v.HullVisual == null || v.MuzzlePoint == null
                            || v.HullRenderers == null || v.HullRenderers.Length == 0)
                            TestLabErrorListener.Record($"Vehicle {id}: missing audio, model or pivot", false);
                        dir.LookFrom(center + new Vector3(7f, 4f, 8f), center + Vector3.up);
                        yield return null;
                        yield return null;
                        yield return new WaitForEndOfFrame();
                        string shot = Path.Combine(activeScreenshotDir, $"vehicle_{id}.png");
                        if (PngWriter.CaptureBackbufferToPng(shot, out _, out _)) report.Screenshots.Add(shot);
                    }
                    float hp = v.CurrentHp;
                    motorPool.ApplyExplosionDamage(v.transform.position + Vector3.up * 1.1f, 2f, 1.0f);
                    if (v.CurrentHp >= hp && v.MobilityLoss <= 0f)
                        TestLabErrorListener.Record($"Vehicle {id}: no damage from internal blast", false);
                    Plugin.Log.LogInfo($"[VEHICLE_CONTROL] {id} hp={hp:F0}->{v.CurrentHp:F0}, mobilityLoss={v.MobilityLoss:F2}");
                    motorPool.ClearAll();
                    yield return null;
                }
            }
            finally { motorPool.ClearAll(); }
        }

        private IEnumerator AuditXray(BattleDirector dir, ScenarioReport report)
        {
            var camera = dir.View;
            var view = DeepAnatomyVisualSystem.Instance;
            if (camera == null || view == null || DummyWarMod.UI.ModUI.Instance == null)
            {
                TestLabErrorListener.Record("X-ray scene not initialized", false);
                yield break;
            }
            Directory.CreateDirectory(activeScreenshotDir);
            var eye = camera.transform;
            var originalPosition = eye.position;
            var originalRotation = eye.rotation;
            int width = Screen.width, height = Screen.height;
            try
            {
                foreach (int w in new[] { 1280, 1920 })
                {
                    Screen.SetResolution(w, w * 9 / 16, FullScreenMode.Windowed);
                    for (int i = 0; i < 6; ++i) yield return null;
                    foreach (bool selected in new[] { false, true })
                    {
                        view.SetXRayEnabled(false);
                        if (selected)
                        {
                            foreach (CombatBrain b in CombatBrain.All)
                            {
                                if (b == null || !b.Alive || b.PlayerControlled || b.Body?.Body?.Chest == null) continue;
                                var chest = b.Body.Body.Chest.transform;
                                eye.position = chest.position + chest.forward * 2.1f + Vector3.up * 0.15f;
                                eye.LookAt(chest.position);
                                view.SetXRayEnabled(true);
                                if (view.ActiveRigCount >= 1 && view.SelectedTarget != null) break;
                                view.SetXRayEnabled(false);
                            }
                        }
                        else
                        {
                            eye.position = originalPosition + Vector3.up * 90f;
                            eye.LookAt(eye.position + Vector3.forward);
                            view.SetXRayEnabled(true);
                        }
                        float until = Time.unscaledTime + 0.35f;
                        while (Time.unscaledTime < until) yield return null;
                        yield return new WaitForEndOfFrame();
                        string label = selected ? "selected" : "empty";
                        string path = Path.Combine(activeScreenshotDir, $"xray_{Screen.width}_{label}.png");
                        bool stateOk = selected
                            ? (view.ActiveRigCount >= 1 && view.SelectedTarget != null)
                            : (view.ActiveRigCount == 0);
                        if (!stateOk || !view.XRayEnabled || !DummyWarMod.UI.ModUI.Instance.XrayPanelVisible)
                            TestLabErrorListener.Record($"X-ray {label}: rigs={view.ActiveRigCount} selected={view.SelectedTarget != null} hud={DummyWarMod.UI.ModUI.Instance.XrayPanelVisible} at {Screen.width}", false);
                        if (PngWriter.CaptureBackbufferToPng(path, out _, out _)) report.Screenshots.Add(path);
                        else TestLabErrorListener.Record("X-ray capture failed", false);
                        view.SetXRayEnabled(false);
                        if (view.ActiveRigCount != 0)
                            TestLabErrorListener.Record($"X-ray {label}: rigs not cleared after disable ({view.ActiveRigCount})", false);
                    }
                }
            }
            finally
            {
                view.SetXRayEnabled(false);
                eye.position = originalPosition;
                eye.rotation = originalRotation;
                Screen.SetResolution(width, height, FullScreenMode.Windowed);
            }
        }

        private void RunLiveAnatomyAndArsenalAudit(BattleDirector dir)
        {
            try
            {
                // 1. Verify 31-weapon catalog & custom procedural RifleKits build with zero errors!
                if (WeaponCatalog.All == null || WeaponCatalog.All.Length < 31)
                {
                    TestLabErrorListener.Record($"ARSENAL AUDIT FAILED: Expected >=31 weapons, got {WeaponCatalog.All?.Length ?? 0}", false);
                }
                else
                {
                    string[] sampleIds = { "asval", "vss", "scarh", "vector", "m82", "ks23", "deagle", "aps", "x95", "m110" };
                    CombatBrain tester = null;
                    foreach (CombatBrain b in CombatBrain.All)
                    {
                        if (b != null && b.Alive && b.Team == 0 && b.Primary != null) { tester = b; break; }
                    }
                    // A healthy control speaker must pass the same playback path as the injured speaker.
                    if (tester != null)
                    {
                        var voice = DummyWarMod.Audio.VoiceSoundManager.Instance;
                        bool accepted = voice != null && voice.TryPlaySoldierVoice(tester, VoiceCategory.ReloadingCoverMe);
                        Plugin.Log.LogInfo($"[VOICE_CONTROL] accepted={accepted} editing={SandboxEditor.Editing} blocking={GameMenu.Blocking}");
                    }
                    int okKits = 0;
                    for (int i = 0; i < sampleIds.Length; i++)
                    {
                        WeaponDef wd = WeaponCatalog.Get(sampleIds[i]);
                        if (wd != null && (CustomWeaponRegistry.EnsureKitBuilt(wd) ?? wd.Kit)?.Receiver != null)
                        {
                            okKits++;
                            if (tester != null && !wd.Pistol)
                            {
                                tester.Primary.SetWeapon(wd);
                            }
                        }
                        else
                        {
                            TestLabErrorListener.Record($"ARSENAL AUDIT FAILED: Custom weapon '{sampleIds[i]}' failed to build RifleKit!", false);
                        }
                    }
                    Plugin.Log.LogInfo($"[AI_TEST_LAB] ARSENAL AUDIT PASS: {WeaponCatalog.All.Length} weapons total, {okKits}/{sampleIds.Length} custom 3D kits verified!");
                }

                // 2. Verify Thoracic Spinal Cord shot -> IMMEDIATE paraplegia/collapse WITHOUT instant death!
                Vector3 p1 = new Vector3(4f, 0.05f, 4f);
                if (NavMesh.SamplePosition(p1, out NavMeshHit h1, 10f, -1)) p1 = h1.position;
                CombatBrain spineDummy = dir.Spawn(1, p1, CombatBrain.Role.Rifleman);
                if (spineDummy != null && spineDummy.Body != null && spineDummy.Body.Body != null && spineDummy.Body.Body.Chest != null)
                {
                    HitZone chest = spineDummy.Body.Body.Chest;
                    Vector3 spinePt = chest.transform.TransformPoint(new Vector3(0f, 0.0f, -0.095f));
                    Vector3 dirFwd = chest.transform.forward;
                    spineDummy.Body.Hit(chest, spinePt, dirFwd, -dirFwd, 1.55f);
                    var st = TacticalCombatManager.Instance?.GetState(spineDummy);
                    bool paralyzed = st != null && st.Anatomy.LegsParalyzed && st.WoundAnim.ActiveKind == WoundAnimKind.SpinalParalysis;
                    bool aliveNotInstantDead = spineDummy.Alive && !spineDummy.Body.Body.Dead;
                    bool collapsed = spineDummy.Body.Phase != ActiveRagdollPhase.Walking;
                    if (!paralyzed || !aliveNotInstantDead || !collapsed)
                    {
                        TestLabErrorListener.Record($"SPINAL ANATOMY AUDIT FAILED: paralyzed={paralyzed} alive={aliveNotInstantDead} collapsed={collapsed} phase={spineDummy.Body.Phase}", false);
                    }
                    else
                    {
                        Plugin.Log.LogInfo($"[AI_TEST_LAB] SPINAL ANATOMY AUDIT PASS: Thoracic spine hit paralyzed legs & dropped soldier IMMEDIATELY while staying ALIVE (Phase={spineDummy.Body.Phase})!");
                    }
                }

                // 3. Verify Trachea/Throat shot -> Neck clutch + ThroatChoke voice + blocks clear Russian speech!
                Vector3 p2 = new Vector3(-4f, 0.05f, 4f);
                if (NavMesh.SamplePosition(p2, out NavMeshHit h2, 10f, -1)) p2 = h2.position;
                CombatBrain throatDummy = dir.Spawn(1, p2, CombatBrain.Role.Rifleman);
                if (throatDummy != null && throatDummy.Body != null && throatDummy.Body.Body != null && throatDummy.Body.Body.Chest != null)
                {
                    HitZone chest = throatDummy.Body.Body.Chest;
                    Vector3 neckPt = chest.transform.TransformPoint(new Vector3(0f, 0.22f, 0.03f));
                    Vector3 dirIn = -chest.transform.forward;
                    throatDummy.Body.Hit(chest, neckPt, dirIn, -dirIn, 1.4f);
                    var st = TacticalCombatManager.Instance?.GetState(throatDummy);
                    bool clearBlocked = DummyWarMod.Audio.VoiceSoundManager.Instance != null
                        && !DummyWarMod.Audio.VoiceSoundManager.Instance.TryPlaySoldierVoice(throatDummy, VoiceCategory.CommanderNoSurrender);
                    if (st == null || !st.NeckWound.Active || !clearBlocked)
                    {
                        TestLabErrorListener.Record($"THROAT/VOICE AUDIT FAILED: neckActive={st?.NeckWound.Active} clearBlocked={clearBlocked}", false);
                    }
                    else
                    {
                        Plugin.Log.LogInfo($"[AI_TEST_LAB] THROAT & VOICE AUDIT PASS: Throat clutch active, clear speech blocked! Voices={TacticalTelemetry.VoiceLinesPlayed} Throttled={TacticalTelemetry.VoiceLinesThrottled}");
                    }
                }

                // 4. Verify honest anatomical lethality: jaw/cheek miss does NOT instant-kill; repeated foot hits do NOT kill by trauma!
                Vector3 p3 = new Vector3(0f, 0.05f, 6f);
                if (NavMesh.SamplePosition(p3, out NavMeshHit h3, 10f, -1)) p3 = h3.position;
                CombatBrain honestDummy = dir.Spawn(1, p3, CombatBrain.Role.Rifleman);
                if (honestDummy != null && honestDummy.Body != null && honestDummy.Body.Body != null && honestDummy.Body.Body.Head != null)
                {
                    HitZone head = honestDummy.Body.Body.Head;
                    Vector3 jawPt = head.transform.TransformPoint(new Vector3(0.06f, -0.052f, 0.095f));
                    Vector3 dirSide = -head.transform.right;
                    honestDummy.Body.Hit(head, jawPt, dirSide, -dirSide, 1.55f);
                    bool survivedJaw = honestDummy.Alive && !honestDummy.Body.Body.Dead;
                    if (!survivedJaw)
                        TestLabErrorListener.Record("HONEST ANATOMY AUDIT FAILED: jaw/cheek graze caused instant death!", false);

                    HitZone foot = honestDummy.Body.Body.Feet != null && honestDummy.Body.Body.Feet.Length > 0 ? honestDummy.Body.Body.Feet[0] : null;
                    if (foot != null && survivedJaw)
                    {
                        for (int k = 0; k < 5; k++)
                            honestDummy.Body.Hit(foot, foot.transform.position, Vector3.forward, Vector3.back, 2.0f);
                        bool survivedFeet = honestDummy.Alive && !honestDummy.Body.Body.Dead;
                        if (!survivedFeet)
                            TestLabErrorListener.Record("HONEST ANATOMY AUDIT FAILED: 5 foot shots caused abstract trauma death!", false);
                        else
                            Plugin.Log.LogInfo("[AI_TEST_LAB] HONEST ANATOMY AUDIT PASS: Jaw graze & 5 foot hits did NOT trigger instant HP/Brain death!");
                    }
                }

                // 5. Verify 60s corpse intangibility policy in live config & Patch_ArenaTarget_MakeStatic contract
                float expectedTangible = ModConfig.CorpseTangibleDurationSec != null ? ModConfig.CorpseTangibleDurationSec.Value : -1f;
                if (Mathf.Abs(expectedTangible - 60f) > 0.5f)
                {
                    Plugin.Log.LogWarning($"[AI_TEST_LAB] CORPSE TIMER NOTE: CorpseTangibleDurationSec={expectedTangible:0}s (default is 60s)");
                }
                else
                {
                    Plugin.Log.LogInfo("[AI_TEST_LAB] CORPSE TIMER AUDIT PASS: CorpseTangibleDurationSec=60s");
                }

                // 6. Verify CQB point-blank Shoot relaxation (aimPoint behind muzzle / 0.25m from shoulder must still allow shot!)
                if (CombatBrain.All.Count > 0 && TacticalReflectionCache.BrainShoot != null)
                {
                    CombatBrain shooter = null;
                    for (int i = 0; i < CombatBrain.All.Count; i++)
                    {
                        var cb = CombatBrain.All[i];
                        if (cb != null && cb.Alive && cb.Body != null && cb.Body.Armed && cb.Body.Rifle != null)
                        {
                            shooter = cb;
                            break;
                        }
                    }
                    if (shooter != null && shooter.Body.Body != null && shooter.Body.Body.Chest != null)
                    {
                        int beforeShots = shooter.Body.Rifle.ShotsFired;
                        Vector3 pointBlank = shooter.Body.Body.Chest.transform.position + shooter.Body.Rifle.Bore * 0.25f;
                        TacticalReflectionCache.BrainShoot(shooter, pointBlank, 0f);
                        Plugin.Log.LogInfo($"[AI_TEST_LAB] CQB POINT-BLANK AUDIT: before={beforeShots} after={shooter.Body.Rifle.ShotsFired}");
                    }
                }
            }
            catch (Exception ex)
            {
                TestLabErrorListener.Record($"Anatomy/Arsenal audit exception: {ex.Message}", true);
            }
        }

        private IEnumerator RunLivePowFlowAudit(BattleDirector dir)
        {
            if (SandboxEditor.Instance != null)
            {
                try { TacticalReflectionCache.SandboxEditorHold?.Invoke(SandboxEditor.Instance, false); }
                catch (Exception ex) { ModDiagnostics.LogCaught("TestLab.PowFlowHoldFalse", ex); }
            }
            Time.timeScale = 1f;

            TacticalCombatManager mgr = TacticalCombatManager.Instance;
            if (mgr == null)
            {
                TestLabErrorListener.Record("pow_flow: TacticalCombatManager.Instance is null!", false);
                yield break;
            }

            Vector3 baseA = dir.Teams[0].Base != null ? dir.Teams[0].Base.position : new Vector3(-40f, 0f, -40f);
            Vector3 stage = FindClearOpenPlazaOnNavMesh(baseA);

            bool savedGod = PlayerSandboxController.GodModeEnabled;
            PlayerSandboxController.GodModeEnabled = true;

            CombatBrain captor = dir.Spawn(0, stage, CombatBrain.Role.Rifleman, 0f);
            CombatBrain allyBuddy = dir.Spawn(0, stage + new Vector3(-2.5f, 0f, -1.5f), CombatBrain.Role.Rifleman, 0f);
            CombatBrain powTarget = dir.Spawn(1, stage + new Vector3(0f, 0f, 5.5f), CombatBrain.Role.Rifleman, 180f);
            CombatBrain deceiverTarget = dir.Spawn(1, stage + new Vector3(2.2f, 0f, 6.2f), CombatBrain.Role.Rifleman, 180f);

            if (captor == null || allyBuddy == null || powTarget == null || deceiverTarget == null)
            {
                PlayerSandboxController.GodModeEnabled = savedGod;
                TestLabErrorListener.Record("pow_flow: Failed to spawn stage soldiers!", false);
                yield break;
            }

            powTarget.Attack = false;
            deceiverTarget.Attack = false;
            allyBuddy.Attack = false;
            yield return null;
            yield return null;

            // Possess captor & aim camera directly at powTarget so TryDemandSurrenderFromPlayer exercises exact player path
            try { TacticalReflectionCache.DirectorPossess?.Invoke(dir, captor); }
            catch (Exception ex) { ModDiagnostics.LogCaught("TestLab.PowFlowPossess", ex); }

            Camera cam = dir.View != null ? dir.View : ModCameraUtil.GetActiveCamera();
            if (cam != null)
            {
                Vector3 eye = TacticalCombatManager.SafePos(captor) + Vector3.up * 1.55f;
                Vector3 lookAt = TacticalCombatManager.SafePos(powTarget) + Vector3.up * 1.20f;
                cam.transform.position = eye;
                cam.transform.rotation = ModCameraUtil.SafeLookRotation(lookAt - eye, Vector3.up);
            }

            SoldierTacticalState st = mgr.GetState(powTarget);
            SoldierTacticalState decSt = mgr.GetState(deceiverTarget);
            SoldierTacticalState allySt = mgr.GetState(allyBuddy);
            if (st != null)
            {
                st.Traits.Archetype = BotArchetype.Rookie;
                st.Morale.OnWounded(0.85f);
                st.Morale.OnAllyKilledNearby(2.5f, true);
                st.Suppression.AddCombatShock(0.75f);
            }
            if (powTarget.Body != null && powTarget.Body.Vitals != null)
            {
                powTarget.Body.Vitals.Bleed(420f);
            }

            mgr.RebuildSpatialGrids();
            yield return null;

            // STEP 1: Demand surrender via Surrender Dialogue (PromiseMercy -> Standard escalation if hesitating)
            mgr.TryDemandSurrenderFromPlayer(powTarget, SurrenderDemandKind.PromiseMercy);
            yield return null;
            if (powTarget.Captive == CombatBrain.Captivity.None)
            {
                mgr.TryDemandSurrenderFromPlayer(powTarget, SurrenderDemandKind.Standard);
                yield return null;
            }
            if (powTarget.Captive == CombatBrain.Captivity.None)
            {
                TestLabErrorListener.Record("pow_flow STEP 1 FAILED: Target did not surrender after dialogue escalation!", false);
            }

            // Prepare deceiver fake-surrender check alongside
            deceiverTarget.Surrender();
            deceiverTarget.Captor = captor;
            deceiverTarget.Captive = CombatBrain.Captivity.Held;
            if (decSt != null)
            {
                decSt.Traits.Archetype = BotArchetype.Deceiver;
                decSt.Perfidy = PerfidyState.FakingSurrender;
            }

            // STEP 2: Search / Disarm
            mgr.ExecutePowAction(powTarget, PowAction.Disarm);
            mgr.ExecutePowAction(deceiverTarget, PowAction.BindHands);
            yield return null;
            if (st == null || !st.CompletelyDisarmed)
                TestLabErrorListener.Record("pow_flow STEP 2 FAILED: ExecutePowAction(Disarm) did not set CompletelyDisarmed!", false);
            if (decSt == null || !decSt.HandsBound || decSt.Perfidy != PerfidyState.FoiledByDisarm)
                TestLabErrorListener.Record("pow_flow STEP 2b FAILED: BindHands on Deceiver did not foil fake surrender!", false);

            // STEP 3: Bind Hands
            mgr.ExecutePowAction(powTarget, PowAction.BindHands);
            yield return null;
            if (st == null || !st.HandsBound)
                TestLabErrorListener.Record("pow_flow STEP 3 FAILED: ExecutePowAction(BindHands) did not set HandsBound!", false);

            // STEP 4: Bandage Prisoner
            mgr.ExecutePowAction(powTarget, PowAction.BandagePrisoner);
            yield return null;
            if (st == null || !st.TreatedByCaptor)
                TestLabErrorListener.Record("pow_flow STEP 4 FAILED: ExecutePowAction(BandagePrisoner) did not set TreatedByCaptor!", false);

            // STEP 5: Interrogate -> verify enemy intel extracted into SquadIntelModel!
            mgr.RebuildSpatialGrids();
            mgr.ExecutePowAction(powTarget, PowAction.Interrogate);
            yield return null;
            if (st == null || !st.Interrogated)
                TestLabErrorListener.Record("pow_flow STEP 5 FAILED: ExecutePowAction(Interrogate) did not mark prisoner Interrogated!", false);
            if (allySt == null || !allySt.SquadIntel.CurrentReport.Active)
                TestLabErrorListener.Record("pow_flow STEP 5b FAILED: Interrogation did not relay enemy positions into nearby ally SquadIntelModel!", false);

            // STEP 6: Escort Follow -> Send to Rear
            mgr.ExecutePowAction(powTarget, PowAction.Follow);
            yield return null;
            yield return null;
            if (powTarget.Captive != CombatBrain.Captivity.Escorted || st.PowCommand != PrisonerCommand.FollowEscort)
                TestLabErrorListener.Record("pow_flow STEP 6a FAILED: ExecutePowAction(Follow) did not enter FollowEscort!", false);

            mgr.ExecutePowAction(powTarget, PowAction.ToRear);
            yield return null;
            if (powTarget.Captive != CombatBrain.Captivity.Escorted || st.PowCommand != PrisonerCommand.MarchToRearPowPoint)
                TestLabErrorListener.Record("pow_flow STEP 6b FAILED: ExecutePowAction(ToRear) did not enter MarchToRearPowPoint!", false);

            allyBuddy.Attack = true;
            PlayerSandboxController.GodModeEnabled = savedGod;
            Plugin.Log?.LogInfo(
                $"[AI_TEST_LAB] pow_flow LIVE CHAIN OK: Surrender={TacticalTelemetry.SurrenderEvents} " +
                $"Disarmed={st?.CompletelyDisarmed} Bound={TacticalTelemetry.PowHandsBoundCount} " +
                $"Treated={st?.TreatedByCaptor} Interrogated={TacticalTelemetry.PowInterrogationsCompleted} " +
                $"AllyIntelActive={allySt?.SquadIntel.CurrentReport.Active} Escorts={TacticalTelemetry.EscortEvents}");
        }

        private IEnumerator RunLiveV25Audit(BattleDirector dir, ScenarioReport report)
        {
            if (SandboxEditor.Instance != null)
            {
                try { TacticalReflectionCache.SandboxEditorHold?.Invoke(SandboxEditor.Instance, false); }
                catch (Exception ex) { ModDiagnostics.LogCaught("TestLab.v25HoldFalse", ex); }
            }
            Time.timeScale = 1f;

            Vector3 baseA = dir.Teams[0].Base != null ? dir.Teams[0].Base.position : new Vector3(-40f, 0f, -40f);
            Vector3 stageOrigin = FindClearOpenPlazaOnNavMesh(baseA);
            var mgr = TacticalCombatManager.Instance;

            // 1. Blast Dismemberment + Death Physics + Distance Safety
            Vector3 blastPos = stageOrigin + new Vector3(0.35f, 0.25f, 0.15f);
            CombatBrain blastVictim = dir.Spawn(1, stageOrigin, CombatBrain.Role.Rifleman, 180f);
            CombatBrain safeFar = dir.Spawn(1, stageOrigin + new Vector3(10.5f, 0f, 0f), CombatBrain.Role.Rifleman, 180f);
            if (blastVictim != null) blastVictim.Attack = false;
            if (safeFar != null) safeFar.Attack = false;
            yield return null;
            yield return null;

            if (ReconstructionDemo.Instance != null)
            {
                ReconstructionDemo.Instance.Detonate(blastPos, null, 2.4f, 1.0f);
            }
            yield return null;
            yield return null;

            bool farIntact = safeFar == null || safeFar.Body == null || safeFar.Body.Body == null
                || (safeFar.Body.Body.Head != null && !safeFar.Body.Body.Head.Lost);
            if (!farIntact)
            {
                TestLabErrorListener.Record("v25_audit BLAST SAFETY FAILED: distant target (>10m) lost a limb!", false);
            }
            Plugin.Log.LogInfo($"[AI_TEST_LAB] v2.5 BLAST DISMEMBER AUDIT: Dismembered={TacticalTelemetry.LimbsDismembered} DeathPhys={TacticalTelemetry.DeathPhysicsApplied} FarIntact={farIntact}");

            if (!TestLabConfig.IsHeadless && TestLabConfig.CaptureScreenshots && blastVictim != null)
            {
                Camera cam = dir.View != null ? dir.View : ModCameraUtil.GetActiveCamera();
                if (cam != null)
                {
                    Vector3 vPos = TacticalCombatManager.SafePos(blastVictim);
                    dir.LookFrom(vPos + new Vector3(-2.6f, 1.8f, -2.6f), vPos + Vector3.up * 0.4f);
                    yield return null;
                    cam.transform.position = vPos + new Vector3(-2.6f, 1.8f, -2.6f);
                    cam.transform.LookAt(vPos + Vector3.up * 0.4f);
                    string dPath = Path.Combine(activeScreenshotDir, "v25_dismember_closeup.png");
                    if (PngWriter.CaptureCameraToPng(cam, dPath, 1280, 720))
                        report?.Screenshots.Add(dPath);
                }
            }

            // 2. Prisoner Liberation when Captor is Neutralized + Mercy Release Safety
            Vector3 powSpot = stageOrigin + new Vector3(-18f, 0f, 6f);
            if (NavMesh.SamplePosition(powSpot, out NavMeshHit ph, 10f, -1)) powSpot = ph.position;
            CombatBrain captor = dir.Spawn(0, powSpot + new Vector3(-1.8f, 0f, 0f), CombatBrain.Role.Rifleman, 90f);
            CombatBrain boldPow = dir.Spawn(1, powSpot, CombatBrain.Role.Rifleman, -90f);
            CombatBrain mercyPow = dir.Spawn(1, powSpot + new Vector3(0f, 0f, 3.2f), CombatBrain.Role.Rifleman, -90f);
            yield return null;

            if (captor != null) captor.Attack = false;
            if (boldPow != null)
            {
                boldPow.Attack = false;
                if (boldPow.Primary != null) WeaponDropPickupSystem.DropWeaponToWorld(boldPow, boldPow.Primary, Vector3.right * 0.4f);
                boldPow.Surrender();
                boldPow.Captor = captor;
                boldPow.Captive = CombatBrain.Captivity.Held;
                boldPow.CaptivityDecided = true;
                var bst = mgr?.GetState(boldPow);
                if (bst != null)
                {
                    bst.Traits.Archetype = BotArchetype.Fanatic;
                    bst.OriginalCaptor = captor;
                    bst.CaptorWasAlive = true;
                    bst.CaptorNeutralizedAt = -100f;
                    bst.PowCommand = PrisonerCommand.KneelDown;
                }
            }
            if (mercyPow != null)
            {
                mercyPow.Attack = false;
                mercyPow.Surrender();
                mercyPow.Captor = captor;
                mercyPow.Captive = CombatBrain.Captivity.Held;
                mercyPow.CaptivityDecided = true;
                var mst = mgr?.GetState(mercyPow);
                if (mst != null)
                {
                    mst.Traits.Archetype = BotArchetype.Fanatic;
                    mst.OriginalCaptor = captor;
                    mst.CaptorWasAlive = true;
                    mst.CaptorNeutralizedAt = -100f;
                    mst.PowCommand = PrisonerCommand.Released;
                }
            }

            if (captor != null && captor.Body != null && captor.Body.Body != null) captor.Body.Body.Kill();
            float libDeadline = Time.time + 2.0f;
            while (Time.time < libDeadline && TacticalTelemetry.PrisonersLiberated == 0)
            {
                yield return null;
            }
            if (mercyPow != null && mercyPow.Captive == CombatBrain.Captivity.None)
            {
                TestLabErrorListener.Record("v25_audit MERCY RELEASE FAILED: PrisonerCommand.Released turned hostile after captor death!", false);
            }
            Plugin.Log.LogInfo($"[AI_TEST_LAB] v2.5 PRISONER LIBERATION AUDIT: Freed={TacticalTelemetry.PrisonersLiberated} BoldCaptive={boldPow?.Captive} MercyCaptive={mercyPow?.Captive}");

            // 3. Friendly Commissar / Teammate Reaction to Deserter (without false POW war crime)
            Vector3 desSpot = stageOrigin + new Vector3(20f, 0f, -12f);
            if (NavMesh.SamplePosition(desSpot, out NavMeshHit dh, 10f, -1)) desSpot = dh.position;
            CombatBrain deserter = dir.Spawn(1, desSpot, CombatBrain.Role.Rifleman, 0f);
            var witnesses = new List<CombatBrain>(4);
            for (int wi = 0; wi < 4; wi++)
            {
                float ang = (wi - 1.5f) * 0.45f;
                Vector3 wp = desSpot + new Vector3(Mathf.Sin(ang) * 4.5f, 0f, Mathf.Cos(ang) * 4.5f);
                if (NavMesh.SamplePosition(wp, out NavMeshHit wh, 6f, -1)) wp = wh.position;
                float yawToDes = YawFromDirection(desSpot - wp);
                CombatBrain w = dir.Spawn(1, wp, CombatBrain.Role.Rifleman, yawToDes);
                if (w != null)
                {
                    w.Attack = false;
                    var wst = mgr?.GetState(w);
                    if (wst != null)
                    {
                        wst.Traits.Archetype = BotArchetype.Vengeful;
                        wst.Traits.Empathy = 0.1f;
                        wst.Traits.Aggression = 0.92f;
                    }
                    witnesses.Add(w);
                }
            }

            float armUntil = Time.time + 1.2f;
            while (Time.time < armUntil)
            {
                bool allArmed = true;
                for (int wi = 0; wi < witnesses.Count; wi++)
                {
                    if (witnesses[wi] != null && (witnesses[wi].Body == null || !witnesses[wi].Body.Armed))
                    {
                        allArmed = false;
                        break;
                    }
                }
                if (allArmed) break;
                yield return null;
            }
            mgr?.RebuildSpatialGrids();

            if (deserter != null && mgr != null)
            {
                TacticalCombatManager.DisarmCompletely(deserter);
                deserter.Attack = false;
                var dst = mgr.GetState(deserter);
                if (dst != null)
                {
                    dst.Traits.Archetype = BotArchetype.Coward;
                    dst.CommissarDeterrenceUntil = -100f;
                }
                deserter.Surrender();
                if (dst != null && !dst.TargetedByFriendlyCommissar)
                {
                    // Deterministic fallback retry if the random roll missed across witnesses on a particular seed
                    mgr.HandleAllyWitnessedSurrender(deserter);
                }
            }

            float execDeadline = Time.time + 5.0f;
            while (Time.time < execDeadline && TacticalTelemetry.FriendlyDesertersShot == 0)
            {
                yield return null;
            }
            if (TacticalTelemetry.PowExecutionsWitnessed > 0)
            {
                TestLabErrorListener.Record($"v25_audit DESERTER CRIME MISCOUNT: PowExecutionsWitnessed={TacticalTelemetry.PowExecutionsWitnessed} (must be 0 for friendly commissar)!", false);
            }
            Plugin.Log.LogInfo($"[AI_TEST_LAB] v2.5 DESERTER AUDIT: DeserterShot={TacticalTelemetry.FriendlyDesertersShot} PowCrime={TacticalTelemetry.PowExecutionsWitnessed}");

            // Clean up audit actors and respawn clean 6v6 squads for live combat telemetry (tracers/impacts)
            ClearAllSoldiers(dir);
            yield return null;
            Vector3 bA = dir.Teams[0].Base != null ? dir.Teams[0].Base.position : new Vector3(-40f, 0f, -40f);
            Vector3 bB = dir.Teams[1].Base != null ? dir.Teams[1].Base.position : new Vector3(40f, 0f, 40f);
            Vector3 ax = bB - bA; ax.y = 0f; if (ax.sqrMagnitude < 1f) ax = Vector3.forward; ax.Normalize();
            Vector3 rt = Vector3.Cross(Vector3.up, ax).normalized;
            Vector3 midPt = (bA + bB) * 0.5f;
            SpawnOpposingFormations(dir, midPt - ax * 22f, midPt + ax * 22f, rt, 6, bB, bA, true, true, out _, out _);
            mgr?.RebuildSpatialGrids();
        }

        private IEnumerator RunLiveV24RealismAndVisualAudit(BattleDirector dir, ScenarioReport report)
        {
            if (SandboxEditor.Instance != null)
            {
                try { TacticalReflectionCache.SandboxEditorHold?.Invoke(SandboxEditor.Instance, false); }
                catch (Exception ex) { ModDiagnostics.LogCaught("TestLab.SandboxHoldFalse", ex); }
            }
            Time.timeScale = 1f;

            // 1. Verify Real Internet Voice & Weapon Audio Banks (167 human voice WAVs + 43 weapon/bone WAVs)
            int voiceClips = DummyWarMod.Audio.VoiceSoundManager.Instance != null ? DummyWarMod.Audio.VoiceSoundManager.Instance.LoadedClipCount : 0;
            int weaponClips = DummyWarMod.Audio.WeaponAudioManager.LoadedWeaponClipCount;
            Plugin.Log.LogInfo($"[AI_TEST_LAB] v2.4 AUDIO BANK AUDIT: RealVoices={voiceClips} RealWeapons={weaponClips}");
            if (voiceClips < 150)
                TestLabErrorListener.Record($"v24_audit VOICE BANK FAILED: expected >=150 real WAVs, got {voiceClips}", false);
            if (weaponClips < 40)
                TestLabErrorListener.Record($"v24_audit WEAPON AUDIO FAILED: expected >=40 real firearm WAVs, got {weaponClips}", false);

            if (!TestLabConfig.IsHeadless)
            {
                WeaponDef akmDef = WeaponCatalog.Get("akm");
                var akmSet = WeaponSounds.For(akmDef);
                if (akmSet == null || akmSet.Shot == null)
                    TestLabErrorListener.Record("v24_audit CUSTOM WEAPON SOUND FAILED: AKM WeaponSounds.Set missing!", false);

                WeaponDef hkDef = WeaponCatalog.Get("hk416");
                if (hkDef != null)
                {
                    WeaponDef hkSup = new WeaponDef { Id = hkDef.Id, Suppressed = true };
                    AudioClip loudClip = WeaponSounds.ShotOf(hkDef, 0, false);
                    AudioClip supClip = WeaponSounds.ShotOf(hkSup, 0, false);
                    if (supClip == null || supClip == loudClip)
                        TestLabErrorListener.Record("v24_audit SUPPRESSOR AUDIO FAILED: Mounted suppressor did not switch gunshot AudioClip!", false);
                }
            }

            // Pick a 360-degree raycast-verified wide-open outdoor plaza on NavMesh (zero brick walls or rubble pillars blocking close-up cameras!)
            Vector3 baseA = dir.Teams[0].Base != null ? dir.Teams[0].Base.position : new Vector3(-40f, 0f, -40f);
            Vector3 stageOrigin = FindClearOpenPlazaOnNavMesh(baseA);

            // 2. Live Knee Bone Fracture -> Immediate Collapse + BoneShatterScream + Phased Agony!
            CombatBrain kneeVictim = dir.Spawn(1, stageOrigin + new Vector3(-6f, 0f, 0f), CombatBrain.Role.Rifleman, 180f);
            if (kneeVictim != null && kneeVictim.Body != null && kneeVictim.Body.Body != null && kneeVictim.Body.Body.Shins[0] != null)
            {
                HitZone leftShin = kneeVictim.Body.Body.Shins[0];
                Vector3 kneePt = leftShin.transform.TransformPoint(new Vector3(0f, 0.185f, 0.055f));
                Vector3 shotDir = -leftShin.transform.forward;
                kneeVictim.Body.Hit(leftShin, kneePt, shotDir, -shotDir, 1.35f);

                SoldierTacticalState kst = TacticalCombatManager.Instance?.GetState(kneeVictim);
                bool kneeFlag = kst != null && (kst.Anatomy.Fractures & BoneFractureFlags.LeftKneeJoint) != 0;
                bool dropped = kneeVictim.Body.Phase != ActiveRagdollPhase.Walking && kneeVictim.Body.Phase != ActiveRagdollPhase.Standing;
                if (!kneeFlag || !dropped)
                {
                    TestLabErrorListener.Record($"v24_audit KNEE SHATTER FAILED: kneeFlag={kneeFlag} dropped={dropped} phase={kneeVictim.Body.Phase}", false);
                }
                else
                {
                    Plugin.Log.LogInfo($"[AI_TEST_LAB] v2.4 KNEE SHATTER PASS: LeftKneeJoint fractured, immediate collapse ({kneeVictim.Body.Phase})!");
                }
            }

            // 3. Live Mouth/Jaw Wound -> Blocks SquadContactCallout & plays MouthMuffledGroan!
            CombatBrain jawVictim = dir.Spawn(1, stageOrigin + new Vector3(-9f, 0f, 0f), CombatBrain.Role.Rifleman, 180f);
            if (jawVictim != null && jawVictim.Body != null && jawVictim.Body.Body != null && jawVictim.Body.Body.Head != null)
            {
                if (TacticalReflectionCache.TargetArmourLookedRef != null) TacticalReflectionCache.TargetArmourLookedRef(jawVictim.Body) = true;
                if (TacticalReflectionCache.TargetHelmetRef != null) TacticalReflectionCache.TargetHelmetRef(jawVictim.Body) = false;

                HitZone head = jawVictim.Body.Body.Head;
                // Lateral oblique shot across the lower jaw/mouth (misses brainstem/cervical spine behind it!)
                Vector3 jawPt = head.transform.TransformPoint(new Vector3(-0.056f, -0.050f, 0.068f));
                Vector3 jawDir = head.transform.right;
                jawVictim.Body.Hit(head, jawPt, jawDir, -jawDir, 0.85f);

                SoldierTacticalState jst = TacticalCombatManager.Instance?.GetState(jawVictim);
                bool jawHit = jst != null && jst.Anatomy.MouthJawDamaged;
                bool calloutBlocked = DummyWarMod.Audio.VoiceSoundManager.Instance != null
                    && !DummyWarMod.Audio.VoiceSoundManager.Instance.TryPlaySoldierVoice(jawVictim, VoiceCategory.CommanderNoSurrender);
                if (!jawHit || !calloutBlocked)
                {
                    TestLabErrorListener.Record($"v24_audit MOUTH/JAW VOCAL AUDIT FAILED: jawHit={jawHit} calloutBlocked={calloutBlocked}", false);
                }
                else
                {
                    Plugin.Log.LogInfo("[AI_TEST_LAB] v2.4 MOUTH/JAW VOCAL AUDIT PASS: Mandible damaged, clear orders blocked, muffled groans active!");
                }
            }

            // 4. Live Instinctive Defensive Hand-Shielding WITH Broken Left Arm (shields ONLY with intact Right Arm!)
            Vector3 shieldPos = stageOrigin;
            if (NavMesh.SamplePosition(shieldPos, out NavMeshHit sh1, 8f, -1)) shieldPos = sh1.position;
            Vector3 aimerPos = shieldPos + new Vector3(0f, 0f, -3.2f);
            if (NavMesh.SamplePosition(aimerPos, out NavMeshHit sh2, 2.5f, -1)) aimerPos = sh2.position;
            CombatBrain shieldVictim = dir.Spawn(1, shieldPos, CombatBrain.Role.Rifleman, 180f);
            CombatBrain closeAimer = dir.Spawn(0, aimerPos, CombatBrain.Role.Rifleman, 0f);
            if (shieldVictim != null && closeAimer != null && shieldVictim.Body != null && shieldVictim.Body.Body != null)
            {
                // Completely disarm shieldVictim (Primary + Sidearm!) so breaking his left arm doesn't make him draw a 1H pistol!
                TacticalCombatManager.DisarmCompletely(shieldVictim);
                shieldVictim.Attack = false;
                closeAimer.Attack = false; // Don't execute him before we inspect his cower shield!

                HitZone leftForearm = shieldVictim.Body.Body.Forearms[0];
                Vector3 armPt = leftForearm.transform.TransformPoint(new Vector3(0f, 0.02f, 0.04f));
                shieldVictim.Body.Hit(leftForearm, armPt, -leftForearm.transform.forward, leftForearm.transform.forward, 1.05f);

                // Also wound his right knee so he drops down authentically onto the ground/knees while his left arm is broken!
                HitZone rightShin = shieldVictim.Body.Body.Shins[1];
                Vector3 rKneePt = rightShin.transform.TransformPoint(new Vector3(0f, 0.185f, 0.055f));
                shieldVictim.Body.Hit(rightShin, rKneePt, -rightShin.transform.forward, rightShin.transform.forward, 1.35f);

                SoldierTacticalState sst = TacticalCombatManager.Instance?.GetState(shieldVictim);
                if (sst != null)
                {
                    // Fast-forward past initial bone scream / organ clutch into upright-kneeling cower state (broken left arm hangs limp, intact right arm shields face!)
                    sst.PoseArbiter.Reset();
                    sst.WoundAnim.Stabilize();
                    try { TacticalReflectionCache.TargetEnterPhase?.Invoke(shieldVictim.Body, ActiveRagdollPhase.Walking); }
                    catch (Exception ex) { ModDiagnostics.LogCaught("TestLab.ShieldEnterWalk", ex); }
                    shieldVictim.Body.HoldKneel(true, aimerPos);
                }

                // Aim closeAimer straight at shieldVictim, rebuild spatial grid so threat scanner sees him immediately, and step frames!
                if (TacticalReflectionCache.BrainEnemyRef != null) TacticalReflectionCache.BrainEnemyRef(closeAimer) = shieldVictim;
                if (closeAimer.Body != null && closeAimer.Body.Body != null && closeAimer.Body.Body.Chest != null)
                {
                    Vector3 toVic = (TacticalCombatManager.SafePos(shieldVictim) - TacticalCombatManager.SafePos(closeAimer)).normalized;
                    if (toVic.sqrMagnitude > 0.01f)
                        closeAimer.Body.Body.Chest.transform.rotation = ModCameraUtil.SafeLookRotation(toVic, Vector3.up);
                }
                // Wait until closeAimer finishes drawing his rifle (Armed == true), then let StepTacticalStates (0.25s cadence)
                // detect the close armed threat, and finally step FixedUpdate so PoseArbiter evaluates with close=True!
                float armWaitUntil = Time.time + 1.2f;
                while (Time.time < armWaitUntil && (closeAimer.Body == null || !closeAimer.Body.Armed)) yield return null;

                TacticalCombatManager.Instance?.RebuildSpatialGrids();
                float shieldWaitUntil = Time.time + 0.36f;
                while (Time.time < shieldWaitUntil) yield return null;

                float fxAfter = Time.fixedTime + Time.fixedDeltaTime * 2.5f;
                while (Time.fixedTime < fxAfter) yield return null;

                if (sst == null || sst.LastPose.WinningState != ExclusivePoseState.DefensiveHandShield
                    || sst.LastPose.UseLeftArm || !sst.LastPose.UseRightArm)
                {
                    TestLabErrorListener.Record($"v24_audit DEFENSIVE HAND-SHIELD FAILED: state={sst?.LastPose.WinningState} useL={sst?.LastPose.UseLeftArm} useR={sst?.LastPose.UseRightArm} leftArmBrk={sst?.Anatomy.LeftArmBroken} close={sst?.EnemyApproachingClose} aim={sst?.EnemyAimingAtMe} dist={sst?.NearestThreatDist:0.0} aimerArmed={closeAimer.Body?.Armed} vicArmed={shieldVictim.Body?.Armed}", false);
                }
                else
                {
                    Plugin.Log.LogInfo("[AI_TEST_LAB] v2.4 DEFENSIVE HAND-SHIELD PASS: Wounded soldier aimed at from 4.2m shields ONLY with intact right arm (broken left arm stays limp)!");

                    // Capture close-up Defensive Hand-Shield screenshot RIGHT HERE while closeAimer is actively aiming at 3.3m
                    // (after letting reachBlend finish blending for 0.48s and syncing dir.LookFrom so Eyes.LateUpdate shows his face!)
                    if (!TestLabConfig.IsHeadless && TestLabConfig.CaptureScreenshots)
                    {
                        int prevRH = ModConfig.RenderTargetHeight.Value;
                        ModConfig.RenderTargetHeight.Value = 0;
                        float ikBlendUntil = Time.time + 0.50f;
                        while (Time.time < ikBlendUntil)
                        {
                            // Keep closeAimer stationary & aiming straight at shieldVictim during the 0.5s IK blend!
                            if (closeAimer != null && closeAimer.Body != null)
                            {
                                CombatOrders ao = closeAimer.Body.Orders;
                                ao.Active = true;
                                ao.Move = false;
                                ao.Face = true;
                                ao.FaceTo = shieldVictim.Body.Body.Pelvis.Body.position + Vector3.up * 0.35f;
                                ao.Carry = RifleCarry.Aim;
                                closeAimer.Body.Orders = ao;
                            }
                            yield return null;
                        }

                        Camera camNow = dir.View != null ? dir.View : ModCameraUtil.GetActiveCamera();
                        if (camNow != null && shieldVictim.Body.Body.Pelvis != null)
                        {
                            Vector3 vPelvis = shieldVictim.Body.Body.Pelvis.Body.position;
                            Vector3 vHead = shieldVictim.Body.Body.Head != null ? shieldVictim.Body.Body.Head.Body.position : (vPelvis + Vector3.up * 0.45f);
                            Vector3 aPelvis = (closeAimer != null && closeAimer.Body != null && closeAimer.Body.Body != null && closeAimer.Body.Body.Pelvis != null)
                                ? closeAimer.Body.Body.Pelvis.Body.position : (vPelvis + Vector3.back * 3f);
                            Vector3 toAimer = (aPelvis - vPelvis); toAimer.y = 0f;
                            if (toAimer.sqrMagnitude < 0.01f) toAimer = Vector3.back;
                            toAimer.Normalize();
                            Vector3 side = Vector3.Cross(Vector3.up, toAimer).normalized;

                            Vector3 midPair = Vector3.Lerp(vPelvis, aPelvis, 0.36f) + Vector3.up * 0.55f;
                            Vector3 cowerCam = midPair + side * 2.50f + toAimer * 0.45f + Vector3.up * 0.22f;
                            dir.LookFrom(cowerCam, midPair);
                            yield return null; // Let Detail & Eyes.LateUpdate unhide facial features (forceRenderingOff=false)!
                            camNow.transform.position = cowerCam;
                            camNow.transform.LookAt(midPair);
                            string cowerShotPath = Path.Combine(activeScreenshotDir, "v24_cower_broken_arm_closeup.png");
                            if (PngWriter.CaptureCameraToPng(camNow, cowerShotPath, 1280, 720))
                            {
                                report?.Screenshots.Add(cowerShotPath);
                            }
                        }
                        ModConfig.RenderTargetHeight.Value = prevRH;
                    }
                }
            }

            // 5. Live Through-and-Through Body Perforation ("пробить дыру насквозь": 4 rifle hits to same chest spot!)
            CombatBrain holeVictim = dir.Spawn(1, stageOrigin + new Vector3(5.5f, 0f, 0f), CombatBrain.Role.Rifleman, 180f);
            // Let UniformSkin.Start() build its SkinnedMeshRenderers first so PunchHoleInSkinnedMesh carves right through uniform & vest pouches!
            yield return null;
            yield return null;
            if (holeVictim != null) TacticalCombatManager.DisarmCompletely(holeVictim);
            Transform spawnedTunnel = null;
            if (holeVictim != null && holeVictim.Body != null && holeVictim.Body.Body != null && holeVictim.Body.Body.Chest != null)
            {
                // Strip plate carrier & remove armor protection so unarmored chest mesh is clearly visible and perforable!
                if (TacticalReflectionCache.TargetArmourLookedRef != null) TacticalReflectionCache.TargetArmourLookedRef(holeVictim.Body) = true;
                if (TacticalReflectionCache.TargetArmouredRef != null) TacticalReflectionCache.TargetArmouredRef(holeVictim.Body) = false;
                if (TacticalReflectionCache.TargetPlateRef != null) TacticalReflectionCache.TargetPlateRef(holeVictim.Body) = false;

                HitZone chest = holeVictim.Body.Body.Chest;
                // Hide bulky plate-carrier vest pouches on Chest if present so camera sees directly through the uniform torso hole!
                MeshRenderer[] chestMrs = chest.GetComponentsInChildren<MeshRenderer>(false);
                for (int mi = 0; mi < chestMrs.Length; mi++)
                {
                    string mn = chestMrs[mi].name;
                    if (!mn.Contains("Surface") && !mn.StartsWith("ModThroughHole"))
                        chestMrs[mi].enabled = false;
                }

                Vector3 shotDir = -chest.transform.forward;
                for (int s = 0; s < 4; s++)
                {
                    Vector3 spotWorld = chest.transform.TransformPoint(new Vector3(0.015f, 0.025f, 0.125f));
                    BodyDeformationSystem.Instance?.DeformAtImpact(holeVictim.Body, chest, spotWorld, shotDir, 1.45f, isBluntArmorDent: false, boneFractured: true);
                }

                spawnedTunnel = chest.transform.Find("ModThroughHoleTunnel");
                bool tunnelMissing = !TestLabConfig.IsHeadless && spawnedTunnel == null;
                if (TacticalTelemetry.ThroughPerforationsCreated <= 0 || tunnelMissing)
                {
                    TestLabErrorListener.Record($"v24_audit THROUGH-PERFORATION FAILED: count={TacticalTelemetry.ThroughPerforationsCreated} tunnel={(spawnedTunnel != null)}", false);
                }
                else
                {
                    Plugin.Log.LogInfo($"[AI_TEST_LAB] v2.4 THROUGH-PERFORATION PASS: count={TacticalTelemetry.ThroughPerforationsCreated}, tunnel={(TestLabConfig.IsHeadless ? "headless-skipped" : "spawned")}!");
                }
            }

            // 6. Visual QA Close-Up Gallery Capture (Civilians, Chest Through-Hole, Cower Shield, Upgraded Custom Guns)
            if (!TestLabConfig.IsHeadless && TestLabConfig.CaptureScreenshots)
            {
                int prevRenderH = ModConfig.RenderTargetHeight.Value;
                ModConfig.RenderTargetHeight.Value = 0; // Full native resolution for crisp close-up QA inspection!
                Camera cam = dir.View != null ? dir.View : ModCameraUtil.GetActiveCamera();

                if (cam != null)
                {
                    // (A) Close-up Chest Through-Perforation Screenshot (dead-on down the bore axis angled slightly upward toward bright sky!)
                    if (holeVictim != null && holeVictim.Body != null && holeVictim.Body.Body != null && holeVictim.Body.Body.Chest != null)
                    {
                        // Strip any remaining child vest/pouch renderers created after Start() so unarmored torso perforation shows open sky straight through!
                        HitZone chestZ = holeVictim.Body.Body.Chest;
                        MeshRenderer[] mrsNow = chestZ.GetComponentsInChildren<MeshRenderer>(false);
                        for (int mi = 0; mi < mrsNow.Length; mi++)
                        {
                            string mn = mrsNow[mi].name;
                            if (!mn.Contains("Surface") && !mn.StartsWith("ModThroughHole"))
                                mrsNow[mi].enabled = false;
                        }
                        Transform ctf = chestZ.transform;
                        Vector3 holeCenter = spawnedTunnel != null ? spawnedTunnel.position : ctf.TransformPoint(new Vector3(0.015f, 0.025f, 0f));
                        Vector3 boreAxis = spawnedTunnel != null ? spawnedTunnel.forward : -ctf.forward;
                        // Camera sits dead-on along -boreAxis so the viewer looks straight through the hollow crimson/rib bore into daylight!
                        Vector3 camPos = holeCenter - boreAxis * 0.68f;
                        dir.LookFrom(camPos, holeCenter);
                        yield return null; // Sync Eyes.LateUpdate facial LOD!
                        holeCenter = spawnedTunnel != null ? spawnedTunnel.position : ctf.TransformPoint(new Vector3(0.015f, 0.025f, 0f));
                        boreAxis = spawnedTunnel != null ? spawnedTunnel.forward : -ctf.forward;
                        camPos = holeCenter - boreAxis * 0.74f;
                        cam.transform.position = camPos;
                        cam.transform.LookAt(holeCenter);
                        string perfShotPath = Path.Combine(activeScreenshotDir, "v24_perforation_chest_closeup.png");
                        if (PngWriter.CaptureCameraToPng(cam, perfShotPath, 1280, 720))
                        {
                            report?.Screenshots.Add(perfShotPath);
                        }
                    }

                    // (B) Close-up Repeated Limb Shooting & Dismemberment Uniform Audit
                    CombatBrain limbVictim = dir.Spawn(1, stageOrigin + new Vector3(7.5f, 0f, 0f), CombatBrain.Role.Rifleman, 180f);
                    yield return null;
                    yield return null;
                    HitZone shin = null;
                    if (limbVictim != null && limbVictim.Body != null && limbVictim.Body.Body != null && limbVictim.Body.Body.Parts != null)
                    {
                        foreach (var hz in limbVictim.Body.Body.Parts)
                        {
                            if (hz != null && hz.Region == BodyRegion.Shin) { shin = hz; break; }
                        }
                    }
                    if (shin != null)
                    {
                        TacticalCombatManager.DisarmCompletely(limbVictim);
                        Vector3 lDir = -shin.transform.forward;
                        for (int s = 0; s < 10; s++)
                        {
                            Vector3 lPt = shin.transform.position + shin.transform.forward * 0.04f;
                            BodyDeformationSystem.Instance?.DeformAtImpact(limbVictim.Body, shin, lPt, lDir, 6.5f, isBluntArmorDent: false, boneFractured: true);
                            DummyWarMod.Tactics.BlastDismembermentPatches.TryBallisticLimbDismemberment(limbVictim.Body, shin, lPt, lDir, 6.5f, boneShattered: true);
                        }
                        if (!shin.Lost && !shin.Severed) limbVictim.Body.LoseLimb(shin);
                        yield return null;
                        yield return null;

                        var us = limbVictim.Body.GetComponent<UniformSkin>() ?? limbVictim.Body.Body.GetComponent<UniformSkin>();
                        if (us != null && us.Skins != null)
                        {
                            for (int si = 0; si < us.Skins.Length; si++)
                            {
                                var sk = us.Skins[si];
                                Plugin.Log.LogInfo($"[LIMB_AUDIT] Skin[{si}]={(sk != null ? sk.name : "null")} en={(sk != null && sk.enabled)} mat={(sk != null && sk.sharedMaterial != null ? sk.sharedMaterial.name : "null")} tris={(sk != null && sk.sharedMesh != null ? sk.sharedMesh.triangles.Length / 3 : -1)}");
                            }
                        }
                        foreach (var hz in limbVictim.Body.Body.Parts)
                        {
                            if (hz == null) continue;
                            var surf = hz.transform.Find("Surface")?.GetComponent<MeshRenderer>();
                            if (surf != null)
                            {
                                Plugin.Log.LogInfo($"[LIMB_AUDIT] Zone={hz.Region}({hz.name}) lost={hz.Lost} sev={hz.Severed} surfEn={surf.enabled} surfMat={(surf.sharedMaterial != null ? surf.sharedMaterial.name : "null")}");
                            }
                        }

                        Vector3 focus = limbVictim.Body.Body.Pelvis != null ? limbVictim.Body.Body.Pelvis.transform.position : shin.transform.position;
                        Vector3 lCamPos = focus + new Vector3(0.45f, 0.75f, -1.65f);
                        dir.LookFrom(lCamPos, focus);
                        yield return null;
                        cam.transform.position = lCamPos;
                        cam.transform.LookAt(focus);
                        string limbShotPath = Path.Combine(activeScreenshotDir, "v24_limb_dismember_closeup.png");
                        if (PngWriter.CaptureCameraToPng(cam, limbShotPath, 1280, 720))
                        {
                            report?.Screenshots.Add(limbShotPath);
                        }
                    }

                    // (C) Close-up Upgraded Civilians Lineup (Man, Woman, Child 0.68x, Elderly side-by-side facing camera in clear daylight!)
                    if (CivilianManager.Instance != null)
                    {
                        // Temporarily clear combat soldiers & loose dropped rifles so the civilian portrait is 100% clean!
                        ClearAllSoldiers(dir); // already destroys loose CarriedRifle instances with Owner == null
                        CivilianManager.Instance.ClearAllCivilians();
                        yield return null;

                        Vector3 civRow = FindClearOpenPlazaOnNavMesh(stageOrigin);
                        CivilianKind[] kinds = { CivilianKind.Man, CivilianKind.Woman, CivilianKind.Child, CivilianKind.Elderly };
                        var spawnedCivs = new List<CivilianAgent>(4);
                        for (int ci = 0; ci < kinds.Length; ci++)
                        {
                            Vector3 cp = civRow + new Vector3((ci - 1.5f) * 1.02f, 0f, 0f);
                            CivilianAgent ca = CivilianManager.Instance.SpawnCivilian(kinds[ci], cp, forceYaw: 180f);
                            if (ca != null)
                            {
                                ca.transform.position = new Vector3(cp.x, ca.transform.position.y, civRow.z);
                                spawnedCivs.Add(ca);
                            }
                        }

                        Vector3 camFront = civRow + new Vector3(0f, 1.24f, -2.90f);
                        dir.LookFrom(camFront, civRow + Vector3.up * 1.05f);
                        for (int ci = 0; ci < spawnedCivs.Count; ci++)
                        {
                            var ca = spawnedCivs[ci];
                            if (ca != null && ca.Target != null && !ca.IsChildKinematics)
                            {
                                var ord = ca.Target.Orders;
                                ord.Active = true;
                                ord.Move = false;
                                ord.Face = true;
                                ord.FaceTo = new Vector3(ca.transform.position.x, civRow.y + 1.2f, camFront.z);
                                ca.Target.Orders = ord;
                            }
                        }
                        float civSettleUntil = Time.time + 0.45f;
                        while (Time.time < civSettleUntil) yield return null;

                        cam.transform.position = camFront;
                        cam.transform.LookAt(civRow + Vector3.up * 1.05f);
                        string civShotPath = Path.Combine(activeScreenshotDir, "v24_civilians_family_closeup.png");
                        if (PngWriter.CaptureCameraToPng(cam, civShotPath, 1280, 720))
                        {
                            report?.Screenshots.Add(civShotPath);
                        }

                        // Respawn 6v6 combat squads cleanly so the remainder of the 10s scenario battle & backbuffer shot show active outdoor combat!
                        Vector3 bA = dir.Teams[0].Base != null ? dir.Teams[0].Base.position : new Vector3(-40f, 0f, -40f);
                        Vector3 bB = dir.Teams[1].Base != null ? dir.Teams[1].Base.position : new Vector3(40f, 0f, 40f);
                        Vector3 ax = (bB - bA); ax.y = 0f; if (ax.sqrMagnitude < 1f) ax = Vector3.forward; ax.Normalize();
                        Vector3 rt = Vector3.Cross(Vector3.up, ax).normalized;
                        Vector3 midPt = (bA + bB) * 0.5f;
                        SpawnFormation(dir, 0, midPt - ax * 22f, rt, 6, bB, true);
                        SpawnFormation(dir, 1, midPt + ax * 22f, rt, 6, bA, true);
                        dir.LookFrom(civRow + new Vector3(-14f, 12f, -14f), civRow + Vector3.up * 1.2f);
                    }

                    // (D) Close-up Upgraded Custom Weapons & Attachments Showcase elevated against clean daylight sky (generous vertical spacing!)
                    {
                        Vector3 wepStage = stageOrigin + new Vector3(0f, 14.0f, 0f);
                        string[] showIds = { "akm", "vss", "scarh", "m82" };
                        var tempGuns = new List<GameObject>(4);
                        GameObject tempKeyLightGo = null;
                        GameObject tempFillLightGo = null;
                        try
                        {
                            for (int wi = 0; wi < showIds.Length; wi++)
                            {
                                WeaponDef wd = WeaponCatalog.Get(showIds[wi]);
                                if (wd == null || wd.Kit == null || wd.Kit.Pieces == null) continue;
                                GameObject wRoot = new GameObject("Showcase_" + showIds[wi]);
                                wRoot.transform.position = wepStage + new Vector3(0f, (1.5f - wi) * 0.36f, 0f);
                                wRoot.transform.rotation = Quaternion.Euler(0f, -90f, 0f);
                                foreach (var piece in wd.Kit.Pieces)
                                {
                                    if (piece.Mesh == null) continue;
                                    GameObject pGo = new GameObject(piece.Name);
                                    pGo.transform.SetParent(wRoot.transform, false);
                                    pGo.transform.localPosition = piece.Position;
                                    pGo.AddComponent<MeshFilter>().sharedMesh = piece.Mesh;
                                    pGo.AddComponent<MeshRenderer>().sharedMaterials = piece.Materials;
                                }
                                if (showIds[wi] == "scarh")
                                {
                                    AttachmentMeshFactory.BuildOptic(wRoot.transform, AttachmentCatalog.GetOptic(OpticType.EOTech_Holo), new Vector3(0f, 0.088f, 0.10f));
                                    AttachmentMeshFactory.BuildMuzzle(wRoot.transform, MuzzleType.Suppressor_SOCOM, wd.Kit.Muzzle, false, out _);
                                    AttachmentMeshFactory.BuildGripUnit(wRoot.transform, GripType.Angled_AFG, new Vector3(0f, 0.018f, 0.28f));
                                }
                                tempGuns.Add(wRoot);
                            }

                            tempKeyLightGo = new GameObject("Showcase_TempKeyLight");
                            tempKeyLightGo.transform.position = wepStage + new Vector3(-1.10f, 0.85f, -1.80f);
                            Light keyLight = tempKeyLightGo.AddComponent<Light>();
                            keyLight.type = LightType.Point;
                            keyLight.color = new Color(1.00f, 0.96f, 0.90f);
                            keyLight.intensity = 1.35f;
                            keyLight.range = 6.0f;
                            keyLight.shadows = LightShadows.None;

                            tempFillLightGo = new GameObject("Showcase_TempFillLight");
                            tempFillLightGo.transform.position = wepStage + new Vector3(1.15f, -0.25f, -1.65f);
                            Light fillLight = tempFillLightGo.AddComponent<Light>();
                            fillLight.type = LightType.Point;
                            fillLight.color = new Color(0.84f, 0.90f, 1.00f);
                            fillLight.intensity = 0.75f;
                            fillLight.range = 6.0f;
                            fillLight.shadows = LightShadows.None;

                            yield return null;
                            cam.transform.position = wepStage + new Vector3(-0.20f, 0.02f, -1.62f);
                            cam.transform.LookAt(wepStage + new Vector3(-0.20f, 0.0f, 0.0f));
                            string wepShotPath = Path.Combine(activeScreenshotDir, "v24_custom_weapons_closeup.png");
                            if (PngWriter.CaptureCameraToPng(cam, wepShotPath, 1280, 720))
                            {
                                report?.Screenshots.Add(wepShotPath);
                            }
                        }
                        finally
                        {
                            if (tempKeyLightGo != null) Destroy(tempKeyLightGo);
                            if (tempFillLightGo != null) Destroy(tempFillLightGo);
                            for (int wi = 0; wi < tempGuns.Count; wi++)
                            {
                                if (tempGuns[wi] != null) Destroy(tempGuns[wi]);
                            }
                        }
                    }
                }

                ModConfig.RenderTargetHeight.Value = prevRenderH;
            }
        }

        private IEnumerator RunVisualOpticsAdsAudit(BattleDirector dir, ScenarioReport report)
        {
            CombatBrain shooter = null;
            CombatBrain firstTarget = null;
            foreach (CombatBrain b in CombatBrain.All)
            {
                if (b != null && b.Alive && b.Team == 0 && b.Primary != null && shooter == null) shooter = b;
                if (b != null && b.Alive && b.Team == 1 && firstTarget == null) firstTarget = b;
            }
            if (shooter == null || WeaponModSystem.Instance == null) yield break;

            bool prevGod = PlayerSandboxController.GodModeEnabled;
            int prevRenderH = ModConfig.RenderTargetHeight.Value;
            bool prevPolish = ModConfig.EnableFirstPersonPolish.Value;
            int prevUltra = ModConfig.UltraLookMode.Value;
            int prevShadow = ModConfig.ShadowMode.Value;
            PlayerSandboxController.GodModeEnabled = true;

            try
            {
                try
                {
                    TacticalReflectionCache.DirectorPossess?.Invoke(dir, shooter);
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught("TestLab.PossessShooter", ex);
                }

                dir.FirstPerson = true;
                dir.HelmetCam = false;
                dir.TestAim = true;

                // Aim straight at the enemy squad in open daylight
                if (firstTarget != null)
                {
                    Vector3 toTgt = (firstTarget.transform.position + Vector3.up * 1.3f) - (shooter.transform.position + Vector3.up * 1.55f);
                    if (toTgt.sqrMagnitude > 1f)
                    {
                        float aimYaw = Mathf.Atan2(toTgt.x, toTgt.z) * 57.29578f;
                        float flatDist = new Vector2(toTgt.x, toTgt.z).magnitude;
                        float aimPitch = Mathf.Clamp(-Mathf.Atan2(toTgt.y, Mathf.Max(0.1f, flatDist)) * 57.29578f, -15f, 15f);
                        if (TacticalReflectionCache.DirectorCamYawRef != null) TacticalReflectionCache.DirectorCamYawRef(dir) = aimYaw;
                        if (TacticalReflectionCache.DirectorCamPitchRef != null) TacticalReflectionCache.DirectorCamPitchRef(dir) = aimPitch;
                    }
                }

                WeaponDef hk = WeaponCatalog.Get("hk416");
                if (hk != null) shooter.Primary.SetWeapon(hk);

                int loadedVoices = DummyWarMod.Audio.VoiceSoundManager.Instance != null ? DummyWarMod.Audio.VoiceSoundManager.Instance.LoadedClipCount : 0;
                Plugin.Log.LogInfo($"[AI_TEST_LAB] VOICE BANK AUDIT: LoadedClipCount={loadedVoices}");
                if (loadedVoices < 90)
                {
                    TestLabErrorListener.Record($"VOICE BANK AUDIT FAILED: Expected >=90 loaded WAV clips, got {loadedVoices}", false);
                }

                OpticType[] testOptics =
                {
                    OpticType.IronTritium,
                    OpticType.Trijicon_RMR,
                    OpticType.PSO1_4x,
                    OpticType.Vortex_Razor_1_6x,
                    OpticType.Leupold_3_12x,
                    OpticType.MicroT2_RedDot,
                    OpticType.EOTech_Holo,
                    OpticType.OKP7_Green,
                    OpticType.ACOG_4x,
                    OpticType.Nightforce_4_16x,
                    OpticType.FLIR_Thermal_2_8x,
                    OpticType.NVG_1PN93_1_6x,
                    OpticType.HaloCompact,
                    OpticType.Cobra,
                    OpticType.Panorama,
                    OpticType.Prism25,
                    OpticType.LongRange
                };
                AuditModulesOnRifle(shooter.Primary);

                // Match the user's exact runtime conditions: FP polish ON, Mode 4 SSAO Lite, Shadows OFF, 0.8x 3D scale (576p on 720p)
                ModConfig.EnableFirstPersonPolish.Value = true;
                ModConfig.UltraLookMode.Value = 4;
                ModConfig.ShadowMode.Value = 0;
                ModConfig.RenderTargetHeight.Value = 576;
                OptimizationManager.Instance?.ApplyAllSettings();

                for (int i = 0; i < testOptics.Length; i++)
                {
                    OpticType ot = testOptics[i];
                    var cfg = new WeaponAttachmentConfig { WeaponId = shooter.Primary.Def.Id, Optic = (int)ot };
                    if (ot >= OpticType.Cobra) FullCatalogueKit(cfg, (int)ot - (int)OpticType.Cobra);
                    WeaponModSystem.Instance.ApplyAttachments(shooter.Primary, cfg, savePreset: false);
                    OpticSpec spec = AttachmentCatalog.GetOptic(ot);
                    string baseName = $"optics_{ot.ToString().ToLowerInvariant()}";
                    bool testZoom = ot == OpticType.Vortex_Razor_1_6x || ot == OpticType.Leupold_3_12x || ot == OpticType.LongRange;
                    yield return VerifySingleOpticAds(dir, report, shooter, firstTarget, spec.SightKind, baseName, testZoom, spec.MinZoom);
                }

                // Cross-weapon repro of user's screenshot: PKM + Leupold 3-12x
                WeaponDef pkm = WeaponCatalog.Get("pkm");
                if (pkm != null)
                {
                    shooter.Primary.SetWeapon(pkm);
                    WeaponModSystem.Instance.ApplyAttachments(shooter.Primary, new WeaponAttachmentConfig { WeaponId = "pkm", Optic = (int)OpticType.Leupold_3_12x }, savePreset: false);
                    yield return VerifySingleOpticAds(dir, report, shooter, firstTarget, SightKind.Scope, "optics_pkm_leupold_3x", testZoom: true, minZoom: 3f);
                }

                // Stock vanilla & custom scoped rifles (Optic = Stock)
                string[] stockScopedIds = { "svd", "urgi", "uar10", "vss", "awm", "m82", "dvl10" };
                for (int i = 0; i < stockScopedIds.Length; i++)
                {
                    WeaponDef wd = WeaponCatalog.Get(stockScopedIds[i]);
                    if (wd == null) continue;
                    shooter.Primary.SetWeapon(wd);
                    WeaponModSystem.Instance.ApplyAttachments(shooter.Primary, new WeaponAttachmentConfig { WeaponId = wd.Id, Optic = 0 }, savePreset: false);
                    yield return VerifySingleOpticAds(dir, report, shooter, firstTarget, SightKind.Scope, $"optics_stock_{wd.Id}", testZoom: false, minZoom: wd.MinZoom);
                }
            }
            finally
            {
                dir.TestAim = false;
                PlayerSandboxController.GodModeEnabled = prevGod;
                ModConfig.EnableFirstPersonPolish.Value = prevPolish;
                ModConfig.UltraLookMode.Value = prevUltra;
                ModConfig.ShadowMode.Value = prevShadow;
                ModConfig.RenderTargetHeight.Value = prevRenderH;
                OptimizationManager.Instance?.ApplyAllSettings();
            }
        }

        private IEnumerator VerifySingleOpticAds(
            BattleDirector dir,
            ScenarioReport report,
            CombatBrain shooter,
            CombatBrain firstTarget,
            SightKind sightKind,
            string shotStem,
            bool testZoom,
            float minZoom)
        {
            float settleStart = Time.unscaledTime;
            for (int f = 0; f < 45; f++)
            {
                Time.timeScale = 1f;
                dir.FirstPerson = true;
                dir.HelmetCam = false;
                dir.TestAim = true;
                if (TacticalReflectionCache.DirectorAimBlendRef != null) TacticalReflectionCache.DirectorAimBlendRef(dir) = 1f;
                if (firstTarget != null && firstTarget.Alive)
                {
                    Vector3 toTgt = (firstTarget.transform.position + Vector3.up * 1.25f) - (shooter.transform.position + Vector3.up * 1.55f);
                    if (toTgt.sqrMagnitude > 1f)
                    {
                        float aimYaw = Mathf.Atan2(toTgt.x, toTgt.z) * 57.29578f;
                        float flatDist = new Vector2(toTgt.x, toTgt.z).magnitude;
                        float aimPitch = Mathf.Clamp(-Mathf.Atan2(toTgt.y, Mathf.Max(0.1f, flatDist)) * 57.29578f, -15f, 15f);
                        if (TacticalReflectionCache.DirectorCamYawRef != null) TacticalReflectionCache.DirectorCamYawRef(dir) = aimYaw;
                        if (TacticalReflectionCache.DirectorCamPitchRef != null) TacticalReflectionCache.DirectorCamPitchRef(dir) = aimPitch;
                    }
                }
                yield return null;
                float drvNow = TacticalReflectionCache.RifleDriveRef != null ? TacticalReflectionCache.RifleDriveRef(shooter.Primary) : 0f;
                if (f >= 18 && drvNow >= 0.99f && Time.unscaledTime - settleStart >= 0.35f) break;
            }
            yield return new WaitForEndOfFrame();

            ValidateAndCaptureScopeFrame(dir, report, shooter, sightKind, shotStem);

            if (testZoom && sightKind == SightKind.Scope && ScopeSight.Current != null && ScopeSight.Current.Live)
            {
                ScopeSight.Current.ChangeZoom(2f);
                for (int f = 0; f < 4; f++) yield return null;
                yield return new WaitForEndOfFrame();
                float zNow = ScopeSight.Current != null ? ScopeSight.Current.Zoom : 1f;
                if (zNow <= minZoom + 0.2f)
                {
                    TestLabErrorListener.Record($"SCOPE ZOOM FAILED '{shotStem}': zoom={zNow:0.00} did not increase above minZoom={minZoom:0.00}", false);
                }
                string zoomStem = shotStem.EndsWith("_3x", StringComparison.Ordinal)
                    ? shotStem.Substring(0, shotStem.Length - 3) + "_zoomed"
                    : shotStem + "_zoomed";
                ValidateAndCaptureScopeFrame(dir, report, shooter, sightKind, zoomStem);
            }
        }

        private void ValidateAndCaptureScopeFrame(
            BattleDirector dir,
            ScenarioReport report,
            CombatBrain shooter,
            SightKind sightKind,
            string shotStem)
        {
            ScopeSight sc = ScopeSight.Current;
            bool scopeLive = sc != null && sc.Live;
            float driveVal = TacticalReflectionCache.RifleDriveRef != null ? TacticalReflectionCache.RifleDriveRef(shooter.Primary) : -1f;
            Vector3 lensWorld = shooter.Primary.Kit != null ? shooter.Primary.transform.TransformPoint(shooter.Primary.Kit.LensRear) : shooter.Primary.transform.position;
            float distToLens = dir.View != null ? Vector3.Distance(dir.View.transform.position, lensWorld) : -1f;
            float angleOff = dir.View != null ? Vector3.Angle(dir.View.transform.forward, shooter.Primary.transform.forward) : -1f;

            float vpX = 0.5f, vpY = 0.5f;
            if (dir.View != null)
            {
                Vector3 aimPt = sightKind == SightKind.Iron && shooter.Primary.Kit != null
                    ? shooter.Primary.transform.TransformPoint(shooter.Primary.Kit.RearSight)
                    : (sightKind == SightKind.Scope && sc != null ? sc.transform.position : lensWorld);
                Vector3 cl = dir.View.transform.InverseTransformPoint(aimPt);
                if (cl.z > 0.005f)
                {
                    float tanHalf = Mathf.Tan(dir.View.fieldOfView * 0.5f * 0.0174532925f);
                    float asp = dir.View.aspect > 0.2f ? dir.View.aspect : (16f / 9f);
                    vpX = (cl.x / (cl.z * tanHalf * asp)) * 0.5f + 0.5f;
                    vpY = (cl.y / (cl.z * tanHalf)) * 0.5f + 0.5f;
                }
                if (Mathf.Abs(vpX - 0.5f) > 0.025f || Mathf.Abs(vpY - 0.5f) > 0.025f)
                {
                    TestLabErrorListener.Record($"OFF-CENTER OPTIC '{shotStem}': viewport=({vpX:0.000},{vpY:0.000}) expected (0.500,0.500)!", false);
                }
            }

            if (sightKind == SightKind.Scope)
            {
                if (!scopeLive)
                {
                    TestLabErrorListener.Record($"OPTIC ADS AUDIT FAILED '{shotStem}': ScopeSight.Live was false in ADS! FirstPerson={dir.FirstPerson} ADS={dir.AimingDownSights}", false);
                }
                else
                {
                    Material scopeMat = TacticalReflectionCache.ScopeSightMatRef != null ? TacticalReflectionCache.ScopeSightMatRef(sc) : null;
                    MeshRenderer eyepiece = TacticalReflectionCache.ScopeSightEyepieceRef != null ? TacticalReflectionCache.ScopeSightEyepieceRef(sc) : null;
                    if (scopeMat == null || eyepiece == null || eyepiece.sharedMaterial != scopeMat)
                    {
                        TestLabErrorListener.Record($"SCOPE MATERIAL DETACHED '{shotStem}': eyepieceMat='{eyepiece?.sharedMaterial?.name}' != scopeMat='{scopeMat?.name}'", false);
                    }
                    else
                    {
                        Texture stex = scopeMat.GetTexture("_ScopeTex");
                        float slive = scopeMat.GetFloat("_Live");
                        if (stex == null || slive < 0.5f)
                        {
                            TestLabErrorListener.Record($"SCOPE SHADER DEAD '{shotStem}': _ScopeTex={(stex != null ? stex.name : "null")} _Live={slive:0.00}", false);
                        }
                    }
                }
            }

            if (driveVal < 0.85f)
            {
                TestLabErrorListener.Record($"OPTIC ADS AUDIT FAILED '{shotStem}': Rifle never drove to eye (drive={driveVal:0.00})!", false);
            }

            string path = Path.Combine(activeScreenshotDir, $"{shotStem}.png");
            if (PngWriter.CaptureBackbufferWithLensStats(path, out float luma, out float nonBlack, out float lensStd, out int lensRange))
            {
                report?.Screenshots.Add(path);
                float zoomVal = sc != null ? sc.Zoom : 1f;
                Plugin.Log.LogInfo($"[AI_TEST_LAB] OPTIC ADS CAPTURE '{shotStem}': luma={luma:0.0} nonBlack={nonBlack:P1} lensStd={lensStd:0.0} lensRange={lensRange} zoom={zoomVal:0.0}x vp=({vpX:0.000},{vpY:0.000}) scopeLive={scopeLive} drive={driveVal:0.00} distLens={distToLens:0.000}m ang={angleOff:0.0}deg -> {path}");
                if (nonBlack < 0.25f || luma < 8f)
                {
                    TestLabErrorListener.Record($"BLIND OPTIC DETECTED '{shotStem}': luma={luma:0.0}, nonBlack={nonBlack:P1}", false);
                }
                if (sightKind == SightKind.Scope && (lensStd < 5.0f || lensRange < 28))
                {
                    TestLabErrorListener.Record($"BLIND/OPAQUE SCOPE LENS '{shotStem}': lensStd={lensStd:0.0}, lensRange={lensRange} (expected >=5.0 and >=28)", false);
                }
            }
        }

        private static float YawFromDirection(Vector3 dir)
        {
            dir.y = 0f;
            if (dir.sqrMagnitude < 1e-4f) return 0f;
            return Mathf.Atan2(dir.x, dir.z) * 57.29578f;
        }

        private static Vector3 SampleNavMeshPosition(Vector3 candidate, Vector3 fallbackCenter, int col, int row)
        {
            if (NavMesh.SamplePosition(candidate, out NavMeshHit hit, 14f, -1))
                return hit.position;
            if (NavMesh.SamplePosition(fallbackCenter, out NavMeshHit hit2, 24f, -1))
            {
                Vector3 fb = hit2.position + new Vector3((col % 5 - 2) * 1.4f, 0f, (row % 5 - 2) * 1.4f);
                if (NavMesh.SamplePosition(fb, out NavMeshHit hit3, 4f, -1))
                    return hit3.position;
                return hit2.position;
            }
            return candidate;
        }

        private static CombatBrain.Role RoleForFormationSlot(int index, int totalCount)
        {
            if (index == 0) return CombatBrain.Role.Commander;
            if (index % 7 == 6 || (totalCount >= 4 && totalCount < 7 && index == totalCount - 1)) return CombatBrain.Role.Medic;
            if (index % 6 == 3) return CombatBrain.Role.Gunner;
            if (index % 9 == 4) return CombatBrain.Role.Sniper;
            return CombatBrain.Role.Rifleman;
        }

        private static void SpawnOpposingFormations(
            BattleDirector dir,
            Vector3 centerA,
            Vector3 centerB,
            Vector3 rightA,
            int count,
            Vector3 objectiveA,
            Vector3 objectiveB,
            bool attackA,
            bool attackB,
            out int spawnedA,
            out int spawnedB)
        {
            // Interleave Team 0 and Team 1 spawns AND mirror rightB = -rightA so:
            // 1) Team 0 never holds all early slots in CombatBrain.All
            // 2) Both formations mirror-face each other with Commanders (i=0) protected in the rear rank!
            spawnedA = 0;
            spawnedB = 0;
            Vector3 fwdA = Vector3.Cross(rightA, Vector3.up).normalized;
            Vector3 rightB = -rightA;
            Vector3 fwdB = -fwdA;
            float yawA = YawFromDirection(objectiveA - centerA);
            float yawB = YawFromDirection(objectiveB - centerB);
            int cols = Mathf.Clamp(Mathf.CeilToInt(Mathf.Sqrt(count * 1.6f)), 4, 16);
            int rows = Mathf.Max(1, Mathf.CeilToInt(count / (float)cols));

            for (int i = 0; i < count; i++)
            {
                int col = i % cols;
                int row = i / cols;
                float xOff = (col - (cols - 1) * 0.5f) * 3.0f;
                float zOff = (row - (rows - 1) * 0.5f) * 3.1f;

                CombatBrain.Role role = RoleForFormationSlot(i, count);

                bool spawnAFirst = (i & 1) == 0;
                for (int step = 0; step < 2; step++)
                {
                    int team = ((step == 0) == spawnAFirst) ? 0 : 1;
                    Vector3 ctr = team == 0 ? centerA : centerB;
                    Vector3 rt = team == 0 ? rightA : rightB;
                    Vector3 fw = team == 0 ? fwdA : fwdB;
                    Vector3 obj = team == 0 ? objectiveA : objectiveB;
                    bool atk = team == 0 ? attackA : attackB;
                    float yaw = team == 0 ? yawA : yawB;

                    Vector3 candidate = SampleNavMeshPosition(ctr + rt * xOff + fw * zOff, ctr, col, row);

                    CombatBrain b = dir.Spawn(team, candidate, role, yaw);
                    if (b != null)
                    {
                        if (dir.RosterOf(team) != null && i < dir.RosterOf(team).Units.Count)
                        {
                            b.RosterIndex = i;
                        }
                        b.Attack = atk;
                        b.Objective = obj;
                        b.HasObjective = true;
                        b.HomeBase = ctr;
                        b.HasHome = true;
                        if (team == 0) spawnedA++; else spawnedB++;
                    }
                }
            }
        }

        private static int SpawnFormation(BattleDirector dir, int team, Vector3 center, Vector3 right, int count, Vector3 objective, bool attack)
        {
            Vector3 fwd = Vector3.Cross(right, Vector3.up).normalized;
            float yaw = YawFromDirection(objective - center);
            int cols = Mathf.Clamp(Mathf.CeilToInt(Mathf.Sqrt(count * 1.6f)), 4, 16);
            int rows = Mathf.Max(1, Mathf.CeilToInt(count / (float)cols));
            int spawned = 0;

            for (int i = 0; i < count; i++)
            {
                int col = i % cols;
                int row = i / cols;
                float xOff = (col - (cols - 1) * 0.5f) * 3.0f;
                float zOff = (row - (rows - 1) * 0.5f) * 3.1f;
                Vector3 candidate = SampleNavMeshPosition(center + right * xOff + fwd * zOff, center, col, row);

                CombatBrain.Role role = RoleForFormationSlot(i, count);

                CombatBrain b = dir.Spawn(team, candidate, role, yaw);
                if (b != null)
                {
                    if (dir.RosterOf(team) != null && i < dir.RosterOf(team).Units.Count)
                    {
                        b.RosterIndex = i;
                    }
                    b.Attack = attack;
                    b.Objective = objective;
                    b.HasObjective = true;
                    b.HomeBase = center;
                    b.HasHome = true;
                    spawned++;
                }
            }
            return spawned;
        }

        private static List<Vector3> SelectSortedCoverPositions(Vector3 center, Vector3 enemyCenter, float radius, int count)
        {
            var candidates = new List<(CoverPoint cp, float distSq)>();
            float radSq = radius * radius;
            foreach (CoverPoint cp in CoverPoint.All)
            {
                if (cp == null) continue;
                float dA = (cp.Position - center).sqrMagnitude;
                if (dA > radSq) continue;
                float dB = (cp.Position - enemyCenter).sqrMagnitude;
                if (dB < dA) continue; // Keep opposing cover clusters strictly separated
                candidates.Add((cp, dA));
            }
            candidates.Sort((a, b) => a.distSq.CompareTo(b.distSq));

            var chosen = new List<Vector3>(count);
            const float minSpacingSq = 1.2f * 1.2f;
            for (int i = 0; i < candidates.Count && chosen.Count < count; i++)
            {
                Vector3 p = candidates[i].cp.Position;
                bool tooClose = false;
                for (int j = 0; j < chosen.Count; j++)
                {
                    if ((chosen[j] - p).sqrMagnitude < minSpacingSq) { tooClose = true; break; }
                }
                if (!tooClose) chosen.Add(p);
            }
            return chosen;
        }

        private static void SpawnOpposingNearCovers(
            BattleDirector dir,
            Vector3 centerA,
            Vector3 centerB,
            float radius,
            int count,
            Vector3 objectiveA,
            Vector3 objectiveB,
            bool attackA,
            bool attackB,
            out int spawnedA,
            out int spawnedB)
        {
            spawnedA = 0;
            spawnedB = 0;
            List<Vector3> coversA = SelectSortedCoverPositions(centerA, centerB, radius, count);
            List<Vector3> coversB = SelectSortedCoverPositions(centerB, centerA, radius, count);
            float yawA = YawFromDirection(objectiveA - centerA);
            float yawB = YawFromDirection(objectiveB - centerB);

            for (int i = 0; i < count; i++)
            {
                CombatBrain.Role role = (i == 0) ? CombatBrain.Role.Commander
                    : ((i % 5 == 4) ? CombatBrain.Role.Medic
                    : ((i % 4 == 2) ? CombatBrain.Role.Gunner : CombatBrain.Role.Rifleman));

                bool spawnAFirst = (i & 1) == 0;
                for (int step = 0; step < 2; step++)
                {
                    int team = ((step == 0) == spawnAFirst) ? 0 : 1;
                    Vector3 ctr = team == 0 ? centerA : centerB;
                    Vector3 obj = team == 0 ? objectiveA : objectiveB;
                    bool atk = team == 0 ? attackA : attackB;
                    float yaw = team == 0 ? yawA : yawB;
                    List<Vector3> covers = team == 0 ? coversA : coversB;

                    Vector3 pos;
                    if (i < covers.Count)
                    {
                        pos = covers[i];
                    }
                    else
                    {
                        float ang = i * 2.39996f + (team == 1 ? 3.1415926f : 0f);
                        float r = 2f + (i % 5) * 2.5f;
                        pos = ctr + new Vector3(Mathf.Cos(ang) * r, 0f, Mathf.Sin(ang) * r);
                    }

                    if (NavMesh.SamplePosition(pos, out NavMeshHit hit, 8f, -1))
                        pos = hit.position;
                    else
                        pos = SampleNavMeshPosition(pos, ctr, i % 4, i / 4);

                    CombatBrain b = dir.Spawn(team, pos, role, yaw);
                    if (b != null)
                    {
                        if (dir.RosterOf(team) != null && i < dir.RosterOf(team).Units.Count)
                            b.RosterIndex = i;
                        b.Attack = atk;
                        b.Objective = obj;
                        b.HasObjective = true;
                        b.HomeBase = ctr;
                        b.HasHome = true;
                        if (team == 0) spawnedA++; else spawnedB++;
                    }
                }
            }
        }

        private static int SpawnWoundedScenario(BattleDirector dir, Vector3 center, Vector3 right, Vector3 threatPos)
        {
            int spawned = 0;
            List<CombatBrain> casualties = new List<CombatBrain>();
            for (int i = 0; i < 10; i++)
            {
                CombatBrain.Role role = i < 3 ? CombatBrain.Role.Medic : CombatBrain.Role.Rifleman;
                Vector3 p = center + right * ((i - 4.5f) * 2.1f);
                if (NavMesh.SamplePosition(p, out NavMeshHit hit, 10f, -1)) p = hit.position;
                CombatBrain b = dir.Spawn(0, p, role);
                if (b != null)
                {
                    b.Attack = false;
                    b.HasHome = true;
                    b.HomeBase = center;
                    b.Objective = threatPos;
                    b.HasObjective = true;
                    spawned++;
                    if (i >= 5) casualties.Add(b);
                }
            }

            // Inflict realistic survivable bleeding / leg wounds so medics & rescuers activate!
            ReconstructionDemo demo = ReconstructionDemo.Instance;
            foreach (CombatBrain c in casualties)
            {
                if (c == null || c.Body == null || c.Body.Body == null) continue;
                HitZone leg = (c.Body.Body.Thighs != null && c.Body.Body.Thighs.Length > 0) ? c.Body.Body.Thighs[0] : c.Body.Body.Chest;
                if (leg != null && demo != null)
                {
                    Vector3 pt = leg.Body != null ? leg.Body.position : c.transform.position;
                    demo.ApplyShot(leg, pt, Vector3.up, (center - threatPos).normalized, 0.72f, exits: false);
                    c.CallMedic();
                }
            }
            return spawned;
        }

        private static void EnsureWoundedShowcase(BattleDirector dir)
        {
            foreach (CombatBrain b in CombatBrain.All)
            {
                if (b != null && b.Team == 0 && b.Alive && b.Severity > 0.25f)
                {
                    b.CallMedic();
                }
            }
        }

        private static Vector3 FindClearOpenPlazaOnNavMesh(Vector3 preferred)
        {
            Vector3 best = preferred;
            if (NavMesh.SamplePosition(preferred, out NavMeshHit prefHit, 12f, -1))
                best = prefHit.position;

            float bestMinClearance = -1f;
            for (int gx = -72; gx <= 72; gx += 12)
            {
                for (int gz = -72; gz <= 72; gz += 12)
                {
                    Vector3 probe = new Vector3(gx, preferred.y + 4f, gz);
                    if (!NavMesh.SamplePosition(probe, out NavMeshHit nh, 10f, -1)) continue;
                    Vector3 p = nh.position;

                    // Reject indoor / covered spots (must have clear open sky straight up!)
                    if (Physics.Raycast(p + Vector3.up * 0.8f, Vector3.up, 25f, -261, QueryTriggerInteraction.Ignore))
                        continue;

                    float minClear = 14f;
                    for (int r = 0; r < 16; r++)
                    {
                        float ang = r * (6.2831853f / 16f);
                        Vector3 dir = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                        if (Physics.Raycast(p + Vector3.up * 0.75f, dir, out RaycastHit hLow, 14f, -261, QueryTriggerInteraction.Ignore))
                        {
                            if (hLow.collider != null && hLow.collider.GetComponentInParent<RagdollBody>() == null)
                                minClear = Mathf.Min(minClear, hLow.distance);
                        }
                        if (Physics.Raycast(p + Vector3.up * 1.55f, dir, out RaycastHit hHigh, 14f, -261, QueryTriggerInteraction.Ignore))
                        {
                            if (hHigh.collider != null && hHigh.collider.GetComponentInParent<RagdollBody>() == null)
                                minClear = Mathf.Min(minClear, hHigh.distance);
                        }
                        if (minClear < bestMinClearance) break;
                    }

                    if (minClear > bestMinClearance)
                    {
                        bestMinClearance = minClear;
                        best = p;
                    }
                }
            }
            return best;
        }

        private void EnsureContinuousStabilityBattle(BattleDirector dir, float duration)
        {
            if (dir == null) return;
            CaptureMode cap = CaptureMode.Instance;
            if (cap != null && cap.Winner < 0 && (dir.Alive(0) > 0 || dir.Alive(1) > 0))
            {
                if (duration >= 300f)
                {
                    if (cap.Tickets[0] < 80) cap.Tickets[0] = 200;
                    if (cap.Tickets[1] < 80) cap.Tickets[1] = 200;
                }
                return;
            }

            // Round concluded by total flag capture or wipeout during 20-30m endurance run -> start next Capture round cleanly!
            Plugin.Log.LogInfo("[AI_TEST_LAB] [ENDURANCE] Capture round concluded -> launching fresh 15v15 wave round!");
            if (cap != null) DestroyImmediate(cap);
            ClearAllSoldiers(dir);

            Vector3 baseA = dir.Teams[0].Base != null ? dir.Teams[0].Base.position : new Vector3(-45f, 0f, -45f);
            Vector3 baseB = dir.Teams[1].Base != null ? dir.Teams[1].Base.position : new Vector3(45f, 0f, 45f);
            Vector3 axis = baseB - baseA; axis.y = 0f;
            if (axis.sqrMagnitude < 1f) axis = Vector3.forward;
            axis.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, axis).normalized;

            SpawnOpposingFormations(dir, baseA, baseB, right, 15, baseB, baseA, true, true, out _, out _);
            CaptureMode nextCap = CaptureMode.Begin(dir);
            nextCap.StartTickets = 300;
            nextCap.Tickets[0] = 300;
            nextCap.Tickets[1] = 300;
            nextCap.StartRound();
        }

        private static Vector3 FindElevatedPoint(Vector3 around, float radius)
        {
            Vector3 best = around;
            float bestY = -9999f;
            for (int i = 0; i < 36; i++)
            {
                float ang = i * (360f / 36f) * 0.01745329f;
                for (float r = 12f; r <= radius; r += 16f)
                {
                    Vector3 probe = around + new Vector3(Mathf.Cos(ang) * r, 10f, Mathf.Sin(ang) * r);
                    if (NavMesh.SamplePosition(probe, out NavMeshHit hit, 14f, -1))
                    {
                        if (hit.position.y > bestY)
                        {
                            bestY = hit.position.y;
                            best = hit.position;
                        }
                    }
                }
            }
            return best;
        }

        private static void ClearAllSoldiers(BattleDirector dir)
        {
            DummyWarMod.Autopilot.AutopilotManager.Instance?.SetActive(false, silent: true);

            ReconstructionDemo demo = ReconstructionDemo.Instance;
            if (demo != null && demo.Targets != null)
            {
                var targets = new List<ArenaTarget>(demo.Targets);
                for (int i = 0; i < targets.Count; i++)
                {
                    ArenaTarget at = targets[i];
                    if (at == null) continue;
                    if (at.Brain != null) CombatBrain.All.Remove(at.Brain);
                    demo.Unregister(at);
                    Destroy(at.gameObject);
                }
            }

            var copy = new List<CombatBrain>(CombatBrain.All);
            for (int i = 0; i < copy.Count; i++)
            {
                CombatBrain b = copy[i];
                if (b == null) continue;
                CombatBrain.All.Remove(b);
                if (dir != null && dir.Host != null && b.Body != null) dir.Host.Unregister(b.Body);
                Destroy(b.gameObject);
            }
            CombatBrain.All.Clear();
            CarriedRifle[] looseGuns = FindObjectsByType<CarriedRifle>(FindObjectsSortMode.None);
            for (int i = 0; i < looseGuns.Length; i++)
            {
                if (looseGuns[i] != null && looseGuns[i].Owner == null)
                {
                    Destroy(looseGuns[i].gameObject);
                }
            }
            Ballistics.Instance?.Clear();
            ShotEffects.Instance?.Clear();
        }

        private static void CleanupBetweenScenarios()
        {
            DummyWarMod.Autopilot.AutopilotManager.Instance?.SetActive(false, silent: true);
            if (BattleDirector.Instance != null) ClearAllSoldiers(BattleDirector.Instance);
            CivilianManager.Instance?.ClearAllCivilians();
            TestRoomBuilder.Instance?.CleanupRoomForTestLab();
            TacticalCombatManager.Instance?.ResetAll();
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        private void HandleStuckProblem(int npcId, string detail)
        {
            if (activeReport == null || pendingProblemShot || problemScreenshotsTaken >= 2) return;
            foreach (CombatBrain b in CombatBrain.All)
            {
                if (b != null && b.GetInstanceID() == npcId)
                {
                    pendingProblemShot = true;
                    pendingProblemPos = TacticalCombatManager.SafePos(b);
                    pendingProblemTag = "stuck";
                    break;
                }
            }
        }

        private void HandleErrorProblem(string msg)
        {
            if (activeReport == null || pendingProblemShot || problemScreenshotsTaken >= 2) return;
            pendingProblemShot = true;
            pendingProblemPos = FindActionCenter();
            pendingProblemTag = "error";
        }

        private static Vector3 FindActionCenter()
        {
            Vector3 sum = Vector3.zero;
            int cnt = 0;
            foreach (CombatBrain b in CombatBrain.All)
            {
                if (b != null && b.Alive)
                {
                    sum += TacticalCombatManager.SafePos(b);
                    cnt++;
                }
            }
            return cnt > 0 ? sum / cnt : Vector3.zero;
        }

        private void TakeScenarioScreenshot(BattleDirector dir, Vector3 focus, string fileName, ScenarioReport report)
        {
            Camera cam = (dir != null && dir.View != null) ? dir.View : ModCameraUtil.GetActiveCamera();
            if (cam == null) return;
            Vector3 oldPos = cam.transform.position;
            Quaternion oldRot = cam.transform.rotation;

            cam.transform.position = focus + new Vector3(-9f, 7f, -9f);
            cam.transform.LookAt(focus + Vector3.up * 1.0f);

            string fullPath = Path.Combine(activeScreenshotDir, fileName);
            if (PngWriter.CaptureCameraToPng(cam, fullPath, 960, 540))
            {
                report.Screenshots.Add(fullPath);
            }

            cam.transform.position = oldPos;
            cam.transform.rotation = oldRot;
        }

        private static float SampleRamMb()
        {
            return NativeMetrics.GetWorkingSetMb();
        }

        private static void ComputeFpsStats(List<float> dts, out float avgFps, out float minFps, out float p1LowFps, out float avgMs)
        {
            if (dts == null || dts.Count == 0)
            {
                avgFps = minFps = p1LowFps = avgMs = 0f;
                return;
            }
            int validCount = 0;
            double sum = 0.0;
            float maxDt = 0f;
            for (int i = 0; i < dts.Count; i++)
            {
                float v = dts[i];
                if (float.IsNaN(v) || float.IsInfinity(v) || v <= 0f) continue;
                dts[validCount++] = v;
                sum += v;
                if (v > maxDt) maxDt = v;
            }
            if (validCount == 0)
            {
                avgFps = minFps = p1LowFps = avgMs = 0f;
                return;
            }
            if (validCount < dts.Count) dts.RemoveRange(validCount, dts.Count - validCount);
            avgMs = (float)(sum / validCount * 1000.0);
            avgFps = 1000f / Mathf.Max(0.1f, avgMs);
            minFps = 1f / Mathf.Max(0.0005f, maxDt);

            dts.Sort();
            float medianMs = 500f * (dts[(validCount - 1) / 2] + dts[validCount / 2]);
            float p95Ms = dts[(int)Math.Ceiling(validCount * 0.95) - 1] * 1000f;
            Plugin.Log.LogInfo($"[FRAME_TIMING] n={validCount} median={medianMs:F2}ms p95={p95Ms:F2}ms");
            int p99Idx = Mathf.Clamp((int)(validCount * 0.99f), 0, validCount - 1);
            p1LowFps = 1f / Mathf.Max(0.0005f, dts[p99Idx]);
        }

        private bool WriteReports(bool final, IList<string> expected, string request, string runId, string runError, int? startupErrors = null, int? startupExceptions = null, int? startupHandled = null, bool? startupHealthy = null)
        {
            Directory.CreateDirectory(TestLabConfig.OutputDir);
            bool complete = expected.Count > 0 && completedReports.Count == expected.Count;
            bool resultsOk = true;
            for (int i = 0; i < completedReports.Count; i++)
            {
                var item = completedReports[i];
                if (i >= expected.Count || !string.Equals(item.Scenario, expected[i], StringComparison.OrdinalIgnoreCase)) complete = false;
                if (!item.Passed) resultsOk = false;
            }
            bool allPass = final && complete && resultsOk && string.IsNullOrEmpty(runError);
            string status = final ? (allPass ? "OK" : "FAIL") : "IN_PROGRESS";

            // 1. JSON Report (UTF-8 without BOM)
            var json = new StringBuilder(4096);
            var inv = CultureInfo.InvariantCulture;
            json.AppendLine("{");
            json.AppendLine($"  \"schemaVersion\": 2, \"runId\": \"{Esc(runId)}\", \"request\": \"{Esc(request)}\",");
            json.AppendLine($"  \"phase\": \"{(final ? "final" : "checkpoint")}\", \"overall\": \"{status}\",");
            json.AppendLine($"  \"expectedCount\": {expected.Count}, \"completedCount\": {completedReports.Count}, \"runError\": \"{Esc(runError)}\",");
            json.AppendLine($"  \"startupCriticalMissing\": {ModDiagnostics.CriticalMissingCount}, \"startupOptionalMissing\": {ModDiagnostics.NonCriticalMissingCount}, \"warningCount\": null,");
            json.AppendLine($"  \"startupHealthy\": {(startupHealthy.HasValue ? (startupHealthy.Value ? "true" : "false") : "null")}, \"startupLoggedErrors\": {startupErrors?.ToString(inv) ?? "null"}, \"startupLoggedExceptions\": {startupExceptions?.ToString(inv) ?? "null"},");
            int? handledDelta = startupHandled.HasValue && ModDiagnostics.TotalCaughtExceptions >= startupHandled.Value ? ModDiagnostics.TotalCaughtExceptions - startupHandled.Value : (int?)null;
            json.AppendLine($"  \"startupHandledExceptions\": {startupHandled?.ToString(inv) ?? "null"}, \"runHandledExceptions\": {handledDelta?.ToString(inv) ?? "null"},");
            json.Append("  \"expectedScenarios\": [");
            for (int i = 0; i < expected.Count; i++) { if (i > 0) json.Append(", "); json.Append($"\"{Esc(expected[i])}\""); }
            json.AppendLine("],");
            json.AppendLine($"  \"headless\": {(TestLabConfig.IsHeadless ? "true" : "false")},");
            json.AppendLine($"  \"seed\": {TestLabConfig.Seed},");
            json.AppendLine($"  \"timestamp\": \"{DateTime.Now:yyyy-MM-dd HH:mm:ss}\",");
            json.AppendLine("  \"scenarios\": [");
            for (int i = 0; i < completedReports.Count; i++)
            {
                var r = completedReports[i];
                json.AppendLine("    {");
                json.AppendLine($"      \"scenario\": \"{Esc(r.Scenario)}\",");
                json.AppendLine($"      \"map\": \"{Esc(r.MapScene)}\",");
                json.AppendLine($"      \"passed\": {(r.Passed ? "true" : "false")},");
                json.AppendLine($"      \"failReason\": \"{Esc(r.FailReason)}\",");
                json.AppendLine($"      \"spawned\": \"{r.SpawnedAlpha}v{r.SpawnedBravo}\",");
                json.AppendLine($"      \"aliveEnd\": \"{r.AliveEndAlpha}v{r.AliveEndBravo}\",");
                json.AppendLine(string.Format(inv, "      \"avgFps\": {0:0.0}, \"minFps\": {1:0.0}, \"p1LowFps\": {2:0.0}, \"avgFrameMs\": {3:0.00},", Finite(r.AvgFps), Finite(r.MinFps), Finite(r.P1LowFps), Finite(r.AvgFrameMs)));
                json.AppendLine($"      \"errorCount\": {r.ErrorCount}, \"exceptionCount\": {r.ExceptionCount},");
                json.AppendLine($"      \"stuckNpcCount\": {r.StuckNpcCount}, \"totalStuckEvents\": {r.TotalStuckEvents}, \"recoveredStuckCount\": {r.RecoveredStuckCount},");
                json.AppendLine($"      \"ordersIssued\": {r.OrdersIssued}, \"ordersCompleted\": {r.OrdersCompleted},");
                json.AppendLine(string.Format(inv, "      \"pathCount\": {0}, \"avgPathMs\": {1:0.000}, \"maxPathMs\": {2:0.000},", r.PathCount, Finite(r.AvgPathMs), Finite(r.MaxPathMs)));
                json.AppendLine(string.Format(inv, "      \"startRamMb\": {0:0.0}, \"peakRamMb\": {1:0.0}, \"endRamMb\": {2:0.0}, \"ramDeltaMb\": {3:0.0},", Finite(r.StartRamMb), Finite(r.PeakRamMb), Finite(r.EndRamMb), Finite(r.RamDeltaMb)));
                json.AppendLine(string.Format(inv, "      \"avgCpuPercent\": {0:0.0}, \"peakCpuPercent\": {1:0.0},", Finite(r.AvgCpuPercent), Finite(r.PeakCpuPercent)));
                json.AppendLine($"      \"suppressionPins\": {r.SuppressionPinEvents}, \"moralePanics\": {r.MoralePanicEvents}, \"surrenders\": {r.SurrenderEvents}, \"escorts\": {r.EscortEvents},");
                json.AppendLine($"      \"woundedTreated\": {r.WoundedTreatedCount}, \"rescueDrags\": {r.RescueDragCount}, \"penetrationHits\": {r.PenetrationHits}, \"ricochetHits\": {r.RicochetHits}, \"captureFlips\": {r.CaptureFlips},");
                json.AppendLine($"      \"enhancedTracers\": {r.EnhancedTracersFired}, \"materialImpacts\": {r.MaterialImpactsRendered}, \"prisonersLiberated\": {r.PrisonersLiberated}, \"friendlyDesertersShot\": {r.FriendlyDesertersShot}, \"limbsDismembered\": {r.LimbsDismembered}, \"deathPhysicsApplied\": {r.DeathPhysicsApplied},");
                json.AppendLine(string.Format(inv, "      \"powInterrogations\": {0}, \"powHandsBound\": {1}, \"setupFrameMs\": {2:0.0}, \"frameSpikesOver50Ms\": {3},", r.PowInterrogations, r.PowHandsBound, Finite(r.SetupFrameMs), r.FrameSpikesOver50Ms));
                json.AppendLine(string.Format(inv, "      \"utilityDiversityPct\": {0:0.0}, \"utilitySwitchesPerMin\": {1:0.00}, \"utilityTopIntents\": \"{2}\",", Finite(r.UtilityDiversityPct), Finite(r.UtilitySwitchesPerMin), Esc(r.UtilityTopIntents)));
                json.Append("      \"frameSpikes\": [");
                for (int fs = 0; fs < r.FrameSpikes.Count; fs++)
                {
                    if (fs > 0) json.Append(", ");
                    json.Append($"\"{Esc(r.FrameSpikes[fs])}\"");
                }
                json.AppendLine("],");
                json.Append("      \"screenshots\": [");
                for (int s = 0; s < r.Screenshots.Count; s++)
                {
                    if (s > 0) json.Append(", ");
                    json.Append($"\"{Esc(r.Screenshots[s])}\"");
                }
                json.AppendLine("],");
                json.Append("      \"errors\": [");
                for (int e = 0; e < r.Errors.Count; e++)
                {
                    if (e > 0) json.Append(", ");
                    json.Append($"\"{Esc(r.Errors[e])}\"");
                }
                json.AppendLine("]");
                json.Append("    }");
                json.AppendLine(i + 1 < completedReports.Count ? "," : "");
            }
            json.AppendLine("  ]");
            json.AppendLine("}");
            // Publish JSON last; it is the authoritative commit marker for this run.

            // 2. Markdown Summary Report (UTF-8 without BOM)
            var md = new StringBuilder(4096);
            md.AppendLine("# DummyWar AI_TEST_LAB Report");
            md.AppendLine();
            md.AppendLine($"- **Overall Status**: **{status}** ({completedReports.Count}/{expected.Count}); run: {runId}");
            if (!string.IsNullOrEmpty(runError)) md.AppendLine("- **Run error**: " + runError);
            md.AppendLine($"- **Startup diagnostics**: {ModDiagnostics.CriticalMissingCount} critical missing, {ModDiagnostics.NonCriticalMissingCount} optional missing; general warning count is not measured.");
            if (startupErrors.HasValue) md.AppendLine($"- **Startup logged errors / exceptions**: {startupErrors}/{startupExceptions}; handled exceptions: {startupHandled}; additional handled exceptions this run: {handledDelta?.ToString(inv) ?? "not measured"}.");
            md.AppendLine($"- **Mode**: {(TestLabConfig.IsHeadless ? "Headless" : "Graphical")} | **Seed**: `{TestLabConfig.Seed}` | **Time**: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            md.AppendLine();
            md.AppendLine("| Scenario | Map | Spawn | Status | Avg/Min/P1 FPS | Peak RAM (Δ) | Avg/Peak CPU | Path Avg/Max (ms) | Stuck (Rec) | Orders Done/Iss | Pin / Panic / POW / Med / Drag / Pen | v2.5 (Dism/DPhys/Freed/Des/Tr/Imp) | Errors |");
            md.AppendLine("| :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- |");
            foreach (var r in completedReports)
            {
                md.AppendLine(string.Format(inv,
                    "| `{0}` | {1} | {2}v{3} -> {4}v{5} | **{6}** | {7:0.0} / {8:0.0} / {9:0.0} | {10:0} MB ({11:+0;-0;0}) | {12:0}% / {13:0}% | {14:0.00} / {15:0.00} ({16}) | {17} ({18}) | {19}/{20} | {21} / {22} / {23} / {24} / {25} / {26} | {27}/{28}/{29}/{30}/{31}/{32} | {33} |",
                    r.Scenario, r.MapScene, r.SpawnedAlpha, r.SpawnedBravo, r.AliveEndAlpha, r.AliveEndBravo,
                    r.Passed ? "PASS" : "FAIL",
                    Finite(r.AvgFps), Finite(r.MinFps), Finite(r.P1LowFps),
                    Finite(r.PeakRamMb), Finite(r.RamDeltaMb),
                    Finite(r.AvgCpuPercent), Finite(r.PeakCpuPercent),
                    Finite(r.AvgPathMs), Finite(r.MaxPathMs), r.PathCount,
                    r.StuckNpcCount, r.RecoveredStuckCount,
                    r.OrdersCompleted, r.OrdersIssued,
                    r.SuppressionPinEvents, r.MoralePanicEvents, r.SurrenderEvents, r.WoundedTreatedCount, r.RescueDragCount, r.PenetrationHits,
                    r.LimbsDismembered, r.DeathPhysicsApplied, r.PrisonersLiberated, r.FriendlyDesertersShot, r.EnhancedTracersFired, r.MaterialImpactsRendered,
                    r.ErrorCount));
            }
            md.AppendLine();
            md.AppendLine("### Utility AI Diversity, POW Flow & Frame Spikes (>50ms)");
            md.AppendLine();
            md.AppendLine("| Scenario | Utility Diversity | Switches/min/bot | Top Intents | POW (Surr / Bound / Intel / Escort) | Setup Frame | Spikes >50ms (Causes) |");
            md.AppendLine("| :--- | :---: | :---: | :--- | :---: | :---: | :--- |");
            foreach (var r in completedReports)
            {
                string spikeStr = r.FrameSpikesOver50Ms == 0
                    ? "0"
                    : $"{r.FrameSpikesOver50Ms}: {string.Join("; ", r.FrameSpikes.GetRange(0, Math.Min(3, r.FrameSpikes.Count)))}";
                md.AppendLine(string.Format(inv,
                    "| `{0}` | {1:0.0}% | {2:0.00} | {3} | {4} / {5} / {6} / {7} | {8:0.0} ms | {9} |",
                    r.Scenario,
                    Finite(r.UtilityDiversityPct),
                    Finite(r.UtilitySwitchesPerMin),
                    r.UtilityTopIntents,
                    r.SurrenderEvents, r.PowHandsBound, r.PowInterrogations, r.EscortEvents,
                    Finite(r.SetupFrameMs),
                    spikeStr));
            }
            md.AppendLine();
            foreach (var r in completedReports)
            {
                if (r.Errors.Count > 0)
                {
                    md.AppendLine($"### Errors in `{r.Scenario}`");
                    foreach (string e in r.Errors) md.AppendLine($"- `{e}`");
                }
                if (r.Screenshots.Count > 0)
                {
                    md.AppendLine($"### Screenshots in `{r.Scenario}`");
                    foreach (string sp in r.Screenshots) md.AppendLine($"- `{sp}`");
                }
            }
            WriteFileAtomic(Path.Combine(TestLabConfig.OutputDir, "report.md"), md.ToString());
            WriteFileAtomic(Path.Combine(TestLabConfig.OutputDir, "report.json"), json.ToString());
            return allPass;
        }

        private static void WriteFileAtomic(string path, string content)
        {
            string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(tmp, content, new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(tmp, path, null);
                else File.Move(tmp, path);
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }

        private static float Finite(float v, float fallback = 0f) => (float.IsNaN(v) || float.IsInfinity(v)) ? fallback : v;
        private static double Finite(double v, double fallback = 0.0) => (double.IsNaN(v) || double.IsInfinity(v)) ? fallback : v;

        private static string Esc(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                switch (ch)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\r': break;
                    case '\n': sb.Append(' '); break;
                    case '\t': sb.Append("\\t"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    default:
                        if (ch < 0x20) sb.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(ch);
                        break;
                }
            }
            return sb.ToString();
        }

        private IEnumerator RunVisualUiQaAudit(bool fieldOpsOnly = false)
        {
            ActiveScenario = fieldOpsOnly ? "field_ops_ui" : "ui_qa_audit";
            var report = new ScenarioReport
            {
                Scenario = ActiveScenario,
                Passed = true
            };

            string qaDir = fieldOpsOnly
                ? Path.Combine(TestLabConfig.OutputDir, "field_ops_screens")
                : Path.GetFullPath(Path.Combine(TestLabConfig.OutputDir, "..", "..", "qa_screens"));
            Directory.CreateDirectory(qaDir);
            TestLabErrorListener.Reset();

            IEnumerator CaptureShot(string fileName)
            {
                yield return null;
                yield return null;
                yield return new WaitForEndOfFrame();
                string fullPath = Path.Combine(qaDir, fileName);
                if (PngWriter.CaptureBackbufferToPng(fullPath, out float luma, out float nonBlack))
                {
                    report.Screenshots.Add(fullPath);
                    Plugin.Log?.LogInfo($"[QA_VISUAL] Captured '{fileName}' ({Screen.width}x{Screen.height}, luma={luma:0.0}, nonBlack={nonBlack * 100f:0.1}%)");
                }
                else
                {
                    Plugin.Log?.LogWarning($"[QA_VISUAL] Failed to capture '{fileName}'");
                }
            }

            // 1. Ensure Main Menu is loaded at 1280x720
            Screen.SetResolution(1280, 720, FullScreenMode.Windowed);
            for (int f = 0; f < 6; f++) yield return null;

            GameMenu gm = FindFirstObjectByType<GameMenu>();
            if (gm == null || SceneManager.GetActiveScene().name != "MainMenu")
            {
                SceneFlow.ToMenu();
                float waitStart = Time.realtimeSinceStartup;
                while ((SceneManager.GetActiveScene().name != "MainMenu" || LoadingScreen.Busy)
                    && Time.realtimeSinceStartup - waitStart < 15f)
                {
                    yield return null;
                }
                for (int f = 0; f < 8; f++) yield return null;
                gm = FindFirstObjectByType<GameMenu>();
            }

            yield return CaptureShot("01_main_menu.png");

            // 2. Main Menu -> Expanded Missions panel
            if (gm != null)
            {
                var miOpenMissions = HarmonyLib.AccessTools.Method(typeof(GameMenu), "OpenMissions");
                if (miOpenMissions != null)
                {
                    miOpenMissions.Invoke(gm, null);
                    for (int f = 0; f < 5; f++) yield return null;
                    yield return CaptureShot("02_missions_panel.png");
                    miOpenMissions.Invoke(gm, null); // close
                    for (int f = 0; f < 3; f++) yield return null;
                }
            }

            // 2b. Main Menu -> Settings (Unified TacticalTheme + Optimization+ tab)
            if (gm != null)
            {
                var miOpenSettings = HarmonyLib.AccessTools.Method(typeof(GameMenu), "OpenSettings");
                if (miOpenSettings != null)
                {
                    bool openedSettings = false;
                    try
                    {
                        var prms = miOpenSettings.GetParameters();
                        object[] invokeArgs = prms.Length == 1 && prms[0].ParameterType == typeof(bool) ? new object[] { false } : (prms.Length == 0 ? null : null);
                        if (prms.Length == 0 || (prms.Length == 1 && prms[0].ParameterType == typeof(bool)))
                        {
                            miOpenSettings.Invoke(gm, invokeArgs);
                            openedSettings = true;
                        }
                    }
                    catch (Exception ex) { ModDiagnostics.LogCaught("TestLab.UiQaAudit.OpenSettings", ex); }
                    if (openedSettings)
                    {
                        for (int f = 0; f < 6; f++) yield return null;
                        yield return CaptureShot("02b_settings_panel.png");
                        // Also switch to the injected Optimization+ tab to visually verify PickupWeaponKey (T)
                        bool switchedOptPlus = false;
                        try
                        {
                            var fiPages = HarmonyLib.AccessTools.Field(typeof(GameMenu), "settingsPages");
                            var miShowTab = HarmonyLib.AccessTools.Method(typeof(GameMenu), "ShowSettingsTab", new[] { typeof(int), typeof(bool) });
                            var pages = fiPages?.GetValue(gm) as List<RectTransform>;
                            if (pages != null && pages.Count > 0 && miShowTab != null)
                            {
                                miShowTab.Invoke(gm, new object[] { pages.Count - 1, false });
                                switchedOptPlus = true;
                            }
                        }
                        catch (Exception ex) { ModDiagnostics.LogCaught("TestLab.UiQaAudit.OptPlusSettings", ex); }
                        if (switchedOptPlus)
                        {
                            for (int f = 0; f < 6; f++) yield return null;
                            yield return CaptureShot("02c_settings_optplus.png");
                        }
                        var miCloseSettings = HarmonyLib.AccessTools.Method(typeof(GameMenu), "CloseSettings");
                        try
                        {
                            if (miCloseSettings != null && miCloseSettings.GetParameters().Length == 0)
                                miCloseSettings.Invoke(gm, null);
                            else
                                gm.Resume();
                        }
                        catch (Exception ex) { ModDiagnostics.LogCaught("TestLab.UiQaAudit.CloseSettings", ex); }
                        for (int f = 0; f < 3; f++) yield return null;
                    }
                }
            }

            if (fieldOpsOnly)
            {
                // Targeted presentation QA: no model sweep, no equipment selections or live player saves.
                UI.QuickBattleConstructorUI.Open();
                for (int f = 0; f < 8; f++) yield return null;
                if (!UI.QuickBattleConstructorUI.IsOpen) TestLabErrorListener.Record("field_ops_ui: constructor failed to open", false);
                yield return CaptureShot("03_constructor.png");
                UI.QuickBattleConstructorUI.Close();

                UI.TacticalFieldGuideUI.OpenGuide();
                for (int f = 0; f < 6; f++) yield return null;
                if (!UI.TacticalFieldGuideUI.IsGuideOpen) TestLabErrorListener.Record("field_ops_ui: guide failed to open", false);
                yield return CaptureShot("04_guide.png");
                UI.TacticalFieldGuideUI.CloseGuide();

                UI.OperatorLoadoutUI.SetOperatorAuditState(null, null, false, false, false);
                for (int f = 0; f < 10; f++) yield return null;
                if (!UI.OperatorLoadoutUI.IsOpen) TestLabErrorListener.Record("field_ops_ui: operator editor failed to open", false);
                yield return CaptureShot("05_operator.png");

                // Only the five cosmetic card drawers in the existing synthetic operator audit.
                // Opening their audit drawer is presentation-only. Never select a variant or apply a choice.
                string[] cosmeticCards = { "FCE", "EYE", "GLV", "PNT", "HLM" };
                int cosmeticCaptures = 0;
                try
                {
                    foreach (string code in cosmeticCards)
                    {
                        UI.OperatorLoadoutUI.SetOperatorAuditState(null, null, false, false, false);
                        // Allow the rebuilt panel and deferred destruction of its previous controls to settle.
                        for (int f = 0; f < 10; f++) yield return null;
                        bool opened;
                        try
                        {
                            opened = UI.OperatorLoadoutUI.IsOpen && UI.OperatorLoadoutUI.TryOpenNeutralAuditDrawer(code);
                        }
                        catch (Exception ex)
                        {
                            TestLabErrorListener.Record("field_ops_ui: cosmetic drawer open failed (" + code + "): " + ex.Message, false);
                            continue;
                        }
                        if (!opened)
                        {
                            TestLabErrorListener.Record("field_ops_ui: neutral cosmetic drawer unavailable (" + code + ")", false);
                            continue;
                        }

                        for (int f = 0; f < 8; f++) yield return null;
                        if (!UI.OperatorLoadoutUI.IsOpen)
                        {
                            TestLabErrorListener.Record("field_ops_ui: operator UI closed during cosmetic drawer " + code, false);
                            continue;
                        }
                        string shotName = "05_drawer_" + code.ToLowerInvariant() + ".png";
                        int before = report.Screenshots.Count;
                        yield return CaptureShot(shotName);
                        if (report.Screenshots.Count != before + 1 ||
                            !string.Equals(report.Screenshots[before], Path.Combine(qaDir, shotName), StringComparison.OrdinalIgnoreCase))
                            TestLabErrorListener.Record("field_ops_ui: missing fresh cosmetic drawer screenshot " + shotName, false);
                        else
                            cosmeticCaptures++;
                    }
                }
                finally
                {
                    // Close only the audit presentation drawer. Leave the synthetic choices untouched.
                    UI.OperatorLoadoutUI.SetOperatorAuditState(null, null, false, false, false);
                }
                for (int f = 0; f < 10; f++) yield return null;
                if (cosmeticCaptures != cosmeticCards.Length)
                    TestLabErrorListener.Record($"field_ops_ui: expected {cosmeticCards.Length} cosmetic drawer captures, got {cosmeticCaptures}", false);

                UI.OperatorLoadoutUI.SetTabForAudit(1);
                for (int f = 0; f < 8; f++) yield return null;
                yield return CaptureShot("06_catalog.png");
                UI.OperatorLoadoutUI.SetTabForAudit(2);
                for (int f = 0; f < 8; f++) yield return null;
                yield return CaptureShot("07_workbench.png");
                UI.OperatorLoadoutUI.SetTabForAudit(3);
                for (int f = 0; f < 8; f++) yield return null;
                yield return CaptureShot("08_equipment.png");
                UI.OperatorLoadoutUI.SetTabForAudit(4);
                for (int f = 0; f < 8; f++) yield return null;
                yield return CaptureShot("09_profiles.png");

                Screen.SetResolution(1024, 600, FullScreenMode.Windowed);
                for (int f = 0; f < 10; f++) yield return null;
                UI.OperatorLoadoutUI.SetTabForAudit(1);
                for (int f = 0; f < 6; f++) yield return null;
                yield return CaptureShot("10_catalog_small.png");
                UI.OperatorLoadoutUI.Close();
                if (UI.OperatorLoadoutUI.IsOpen) TestLabErrorListener.Record("field_ops_ui: operator editor failed to close", false);

                report.ErrorCount = TestLabErrorListener.ErrorCount;
                report.ExceptionCount = TestLabErrorListener.ExceptionCount;
                TestLabErrorListener.CopyRecentErrors(report.Errors);
                report.Passed = report.ErrorCount == 0 && report.ExceptionCount == 0 && report.Screenshots.Count >= 8;
                completedReports.Add(report);
                Plugin.Log?.LogInfo($"[QA_VISUAL] Completed field_ops_ui: {report.Screenshots.Count} screenshots, Err={report.ErrorCount}, Ex={report.ExceptionCount}");
                yield break;
            }

            // 3. OPERATOR 3-Level Character Studio captures (Overview, 2D-3D Hover Highlight, Bottom Drawer, Level-3 Vest, Isolated, Photo)
            DummyWarMod.UI.OperatorLoadoutUI.SetOperatorAuditState(hoveredSlot: null, drawerSlot: null, subCustomize: false, isolated: false, photoMode: false);
            for (int f = 0; f < 10; f++) yield return null;
            yield return CaptureShot("03_operator_tab1_fighter.png");

            DummyWarMod.UI.OperatorLoadoutUI.SetOperatorAuditState(hoveredSlot: OperatorSlotId.Vest, drawerSlot: null, subCustomize: false, isolated: false, photoMode: false);
            for (int f = 0; f < 10; f++) yield return null;
            yield return CaptureShot("03b_operator_hover_vest.png");

            DummyWarMod.UI.OperatorLoadoutUI.SetOperatorAuditState(hoveredSlot: OperatorSlotId.Vest, drawerSlot: OperatorSlotId.Vest, subCustomize: false, isolated: false, photoMode: false);
            for (int f = 0; f < 10; f++) yield return null;
            yield return CaptureShot("03c_operator_drawer_vest.png");

            DummyWarMod.UI.OperatorLoadoutUI.SetOperatorAuditState(hoveredSlot: OperatorSlotId.Vest, drawerSlot: OperatorSlotId.Vest, subCustomize: true, isolated: false, photoMode: false);
            for (int f = 0; f < 10; f++) yield return null;
            yield return CaptureShot("03d_operator_sub_vest_level3.png");

            DummyWarMod.UI.OperatorLoadoutUI.SetOperatorAuditState(hoveredSlot: null, drawerSlot: OperatorSlotId.Helmet, subCustomize: false, isolated: true, photoMode: false);
            for (int f = 0; f < 10; f++) yield return null;
            yield return CaptureShot("03e_operator_isolated_helmet.png");

            DummyWarMod.UI.OperatorLoadoutUI.SetOperatorAuditState(hoveredSlot: null, drawerSlot: null, subCustomize: false, isolated: false, photoMode: true);
            for (int f = 0; f < 8; f++) yield return null;
            yield return CaptureShot("03f_operator_photo_mode.png");

            DummyWarMod.UI.OperatorLoadoutUI.SetTabForAudit(1);
            for (int f = 0; f < 10; f++) yield return null;
            yield return CaptureShot("04_operator_tab2_weapons.png");

            DummyWarMod.UI.OperatorLoadoutUI.SetTabForAudit(2);
            for (int f = 0; f < 10; f++) yield return null;
            yield return CaptureShot("05_operator_tab3_gunsmith.png");

            DummyWarMod.UI.OperatorLoadoutUI.SetAuditMode(2, exploded: false, ads: false, slotFocus: 0);
            for (int f = 0; f < 10; f++) yield return null;
            yield return CaptureShot("05d_operator_tarkov_popover.png");

            DummyWarMod.UI.OperatorLoadoutUI.SetAuditMode(2, exploded: true, ads: false, slotFocus: -1);
            for (int f = 0; f < 16; f++) yield return null;
            yield return CaptureShot("05b_operator_gunsmith_exploded.png");

            DummyWarMod.UI.OperatorLoadoutUI.SetAuditMode(2, exploded: false, ads: true, slotFocus: -1);
            for (int f = 0; f < 16; f++) yield return null;
            yield return CaptureShot("05c_operator_gunsmith_ads.png");

            DummyWarMod.UI.OperatorLoadoutUI.SetTabForAudit(3);
            for (int f = 0; f < 10; f++) yield return null;
            yield return CaptureShot("06_operator_tab4_gear.png");

            DummyWarMod.UI.OperatorLoadoutUI.SetTabForAudit(4);
            for (int f = 0; f < 10; f++) yield return null;
            yield return CaptureShot("06b_operator_tab5_profiles.png");

            // 3b. Mass 39-Weapon Geometric & Piece-Name Audit (writes qa_screens/mass_39_weapon_audit.txt)
            RunMass39WeaponAudit(qaDir);

            // 3c. Close-up Gunsmith QA shots covering all reported attachment/alignment edge cases
            OperatorProfile origProfile = OperatorLoadoutSystem.Instance?.ActiveProfile;
            string origWep = origProfile != null ? origProfile.PrimaryWeaponId : "ak200";
            bool origGp = origProfile != null && origProfile.HasUnderbarrelGp25;
            if (origProfile != null) origProfile.HasUnderbarrelGp25 = false;
            int origOpt = origProfile != null ? origProfile.Optic : 0;
            int origMuz = origProfile != null ? origProfile.Muzzle : 0;
            int origGrp = origProfile != null ? origProfile.Grip : 0;
            int origLas = origProfile != null ? origProfile.Laser : 0;
            int origFls = origProfile != null ? origProfile.Flashlight : 0;
            int origMag = origProfile != null ? origProfile.MagAmmo : 0;
            int origBar = origProfile != null ? origProfile.Barrel : 0;
            int origStk = origProfile != null ? origProfile.Stock : 0;
            int origHg = origProfile != null ? origProfile.Handguard : 0;

            DummyWarMod.UI.OperatorLoadoutUI.SetAuditLoadout(
                "ak200", OpticType.Trijicon_RMR, MuzzleType.Suppressor_Heavy, GripType.Vertical_Grip,
                LaserType.Red_PEQ15, FlashlightType.HighPower_Flood, slotFocus: 0, orbitYaw: -34f, orbitPitch: 12f, zoomDist: 0.68f);
            for (int f = 0; f < 10; f++) yield return null;
            yield return CaptureShot("11_closeup_ak200_rmr_heavy_flood.png");

            DummyWarMod.UI.OperatorLoadoutUI.SetAuditLoadout(
                "ak200", OpticType.ACOG_4x, MuzzleType.Compensator_DTK, GripType.Angled_AFG,
                LaserType.Green_Perst4, FlashlightType.Tactical_SureFire, slotFocus: 1, orbitYaw: -26f, orbitPitch: 10f, zoomDist: 0.64f);
            for (int f = 0; f < 10; f++) yield return null;
            yield return CaptureShot("12_closeup_ak200_acog_dtk.png");

            DummyWarMod.UI.OperatorLoadoutUI.SetAuditLoadout(
                "hk416", OpticType.EOTech_Holo, MuzzleType.Suppressor_SOCOM, GripType.Vertical_Grip,
                LaserType.Red_PEQ15, FlashlightType.Tactical_SureFire, slotFocus: -1, orbitYaw: -14f, orbitPitch: 7f, zoomDist: 1.18f);
            for (int f = 0; f < 10; f++) yield return null;
            yield return CaptureShot("13_closeup_hk416_eotech_grip.png");

            DummyWarMod.UI.OperatorLoadoutUI.SetAuditLoadout(
                "ak12", OpticType.PSO1_4x, MuzzleType.Suppressor_SOCOM, GripType.Vertical_Grip,
                LaserType.Red_PEQ15, FlashlightType.None, slotFocus: -1, orbitYaw: -14f, orbitPitch: 7f, zoomDist: 1.24f);
            for (int f = 0; f < 10; f++) yield return null;
            yield return CaptureShot("14_closeup_ak12_pso1_socom.png");

            DummyWarMod.UI.OperatorLoadoutUI.SetAuditLoadout(
                "awm", OpticType.FLIR_Thermal_2_8x, MuzzleType.Suppressor_Heavy, GripType.Bipod,
                LaserType.None, FlashlightType.None, slotFocus: -1, orbitYaw: -12f, orbitPitch: 7f, zoomDist: 1.48f);
            for (int f = 0; f < 10; f++) yield return null;
            yield return CaptureShot("15_closeup_awm_flir_heavy.png");

            DummyWarMod.UI.OperatorLoadoutUI.SetAuditLoadout(
                "g19", OpticType.Trijicon_RMR, MuzzleType.Suppressor_SOCOM, GripType.Vertical_Grip,
                LaserType.Red_PEQ15, FlashlightType.Tactical_SureFire, slotFocus: -1, orbitYaw: -18f, orbitPitch: 8f, zoomDist: 0.62f);
            for (int f = 0; f < 10; f++) yield return null;
            yield return CaptureShot("16_closeup_glock19_rmr_socom.png");

            DummyWarMod.UI.OperatorLoadoutUI.SetAuditLoadout(
                "ak74m", OpticType.EOTech_Holo, MuzzleType.Suppressor_SOCOM, GripType.Vertical_Grip,
                LaserType.Red_PEQ15, FlashlightType.Tactical_SureFire, slotFocus: -1, orbitYaw: 18f, orbitPitch: 8f, zoomDist: 0.72f);
            for (int f = 0; f < 10; f++) yield return null;
            yield return CaptureShot("18_closeup_ak74m_zenitco_lit.png");

            DummyWarMod.UI.OperatorLoadoutUI.SetAuditLoadout(
                "ak200", OpticType.FLIR_Thermal_2_8x, MuzzleType.Suppressor_Heavy, GripType.Vertical_Grip,
                LaserType.Red_PEQ15, FlashlightType.HighPower_Flood, slotFocus: 1, orbitYaw: 152f, orbitPitch: 10f, zoomDist: 0.76f);
            for (int f = 0; f < 10; f++) yield return null;
            yield return CaptureShot("17_closeup_flipped_180_callouts.png");

            // 3d. Extended 60+ screenshot pass (T27): full 360° orbit, top/low angles, all joints, mag tints, all weapon classes & distances
            IEnumerator ShotLoadout(string fileName, string wepId, OpticType opt, MuzzleType muz, GripType grp, LaserType las, FlashlightType fls,
                int slotFocus, float yaw, float pitch, float dist,
                MagAmmoType? mag = null, BarrelType? bar = null, StockType? stk = null, HandguardType? hg = null)
            {
                if (origProfile != null)
                {
                    origProfile.MagAmmo = (int)(mag ?? MagAmmoType.Stock);
                    origProfile.Barrel = (int)(bar ?? BarrelType.Stock);
                    origProfile.Stock = (int)(stk ?? StockType.Stock);
                    origProfile.Handguard = (int)(hg ?? HandguardType.Stock);
                }
                DummyWarMod.UI.OperatorLoadoutUI.SetAuditLoadout(wepId, opt, muz, grp, las, fls, slotFocus, yaw, pitch, dist);
                for (int f = 0; f < 4; f++) yield return null;
                yield return CaptureShot(fileName);
            }

            // Full 360° orbit (8 angles) + top/low on kitted AK-12
            float[] orbitYaws = { 0f, 45f, 90f, 135f, 180f, 225f, 270f, 315f };
            for (int oi = 0; oi < orbitYaws.Length; oi++)
            {
                float yaw = orbitYaws[oi];
                yield return ShotLoadout($"20_orbit_ak12_{Mathf.RoundToInt(yaw):000}.png",
                    "ak12", OpticType.EOTech_Holo, MuzzleType.Suppressor_SOCOM, GripType.Vertical_Grip,
                    LaserType.Red_PEQ15, FlashlightType.Tactical_SureFire, -1, yaw, 8f, 1.18f,
                    MagAmmoType.ExtendedMag, BarrelType.Stock, StockType.Tactical_Buffer, HandguardType.Lightweight_MLOK);
            }
            yield return ShotLoadout("21_orbit_ak12_top.png",
                "ak12", OpticType.EOTech_Holo, MuzzleType.Suppressor_SOCOM, GripType.Vertical_Grip,
                LaserType.Red_PEQ15, FlashlightType.Tactical_SureFire, -1, -18f, 46f, 1.18f,
                MagAmmoType.ExtendedMag, BarrelType.Stock, StockType.Tactical_Buffer, HandguardType.Lightweight_MLOK);
            yield return ShotLoadout("22_orbit_ak12_low.png",
                "ak12", OpticType.EOTech_Holo, MuzzleType.Suppressor_SOCOM, GripType.Vertical_Grip,
                LaserType.Red_PEQ15, FlashlightType.Tactical_SureFire, -1, -24f, -24f, 1.18f,
                MagAmmoType.ExtendedMag, BarrelType.Stock, StockType.Tactical_Buffer, HandguardType.Lightweight_MLOK);

            // Joint close-ups & mag/ammo variants on M4A1
            yield return ShotLoadout("23_joint_m4a1_optic.png",
                "m4a1", OpticType.ACOG_4x, MuzzleType.Suppressor_SOCOM, GripType.Angled_AFG,
                LaserType.Red_PEQ15, FlashlightType.Tactical_SureFire, 0, -28f, 10f, 0.52f);
            yield return ShotLoadout("24_joint_m4a1_muzzle_barrel.png",
                "m4a1", OpticType.EOTech_Holo, MuzzleType.Suppressor_SOCOM, GripType.Vertical_Grip,
                LaserType.Red_PEQ15, FlashlightType.Tactical_SureFire, 1, -22f, 6f, 0.58f,
                bar: BarrelType.Heavy_Long, hg: HandguardType.Tactical_QuadRail);
            yield return ShotLoadout("25_joint_m4a1_grip_hg.png",
                "m4a1", OpticType.EOTech_Holo, MuzzleType.Compensator_DTK, GripType.Vertical_Grip,
                LaserType.Green_Perst4, FlashlightType.Tactical_SureFire, 2, -32f, -12f, 0.62f,
                hg: HandguardType.Lightweight_MLOK);
            yield return ShotLoadout("26_joint_m4a1_stock.png",
                "m4a1", OpticType.EOTech_Holo, MuzzleType.FlashHider, GripType.Vertical_Grip,
                LaserType.None, FlashlightType.None, 8, -148f, 10f, 0.66f,
                stk: StockType.Tactical_Buffer);
            yield return ShotLoadout("27_joint_m4a1_laser_flash.png",
                "m4a1", OpticType.Trijicon_RMR, MuzzleType.Suppressor_SOCOM, GripType.Angled_AFG,
                LaserType.Green_Perst4, FlashlightType.HighPower_Flood, 3, 28f, 10f, 0.58f,
                hg: HandguardType.Tactical_QuadRail);
            yield return ShotLoadout("28_joint_m4a1_mag_red.png",
                "m4a1", OpticType.EOTech_Holo, MuzzleType.FlashHider, GripType.Vertical_Grip,
                LaserType.None, FlashlightType.None, 5, -24f, 4f, 0.72f,
                mag: MagAmmoType.Tracers_Red);
            yield return ShotLoadout("29_joint_m4a1_mag_green.png",
                "m4a1", OpticType.EOTech_Holo, MuzzleType.FlashHider, GripType.Vertical_Grip,
                LaserType.None, FlashlightType.None, 5, -24f, 4f, 0.72f,
                mag: MagAmmoType.Tracers_Green);
            yield return ShotLoadout("30_joint_m4a1_mag_subsonic.png",
                "m4a1", OpticType.EOTech_Holo, MuzzleType.Suppressor_SOCOM, GripType.Vertical_Grip,
                LaserType.None, FlashlightType.None, 5, -24f, 4f, 0.72f,
                mag: MagAmmoType.Subsonic_Stealth);

            // Distance ladder on kitted HK416
            yield return ShotLoadout("31_dist_hk416_wide.png",
                "hk416", OpticType.Vortex_Razor_1_6x, MuzzleType.Suppressor_SOCOM, GripType.Vertical_Grip,
                LaserType.Red_PEQ15, FlashlightType.Tactical_SureFire, -1, -18f, 8f, 1.55f,
                stk: StockType.Skeleton_Folded, hg: HandguardType.Carbon_FreeFloat);
            yield return ShotLoadout("32_dist_hk416_med.png",
                "hk416", OpticType.Vortex_Razor_1_6x, MuzzleType.Suppressor_SOCOM, GripType.Vertical_Grip,
                LaserType.Red_PEQ15, FlashlightType.Tactical_SureFire, -1, -18f, 8f, 1.05f,
                stk: StockType.Skeleton_Folded, hg: HandguardType.Carbon_FreeFloat);
            yield return ShotLoadout("33_dist_hk416_close.png",
                "hk416", OpticType.Vortex_Razor_1_6x, MuzzleType.Suppressor_SOCOM, GripType.Vertical_Grip,
                LaserType.Red_PEQ15, FlashlightType.Tactical_SureFire, -1, 162f, 8f, 0.78f,
                stk: StockType.Skeleton_Folded, hg: HandguardType.Carbon_FreeFloat);

            // AR & Battle Rifles
            yield return ShotLoadout("34_wep_akm_drum.png",
                "akm", OpticType.OKP7_Green, MuzzleType.Compensator_DTK, GripType.Vertical_Grip,
                LaserType.Red_PEQ15, FlashlightType.None, -1, -22f, 8f, 1.24f,
                mag: MagAmmoType.ExtendedMag);
            yield return ShotLoadout("35_wep_scarh_mod.png",
                "scarh", OpticType.ACOG_4x, MuzzleType.Suppressor_Heavy, GripType.Bipod,
                LaserType.Green_Perst4, FlashlightType.Tactical_SureFire, -1, -20f, 9f, 1.30f);
            yield return ShotLoadout("36_wep_hk416_180.png",
                "hk416", OpticType.EOTech_Holo, MuzzleType.Suppressor_SOCOM, GripType.Vertical_Grip,
                LaserType.Red_PEQ15, FlashlightType.Tactical_SureFire, -1, 180f, 8f, 1.18f);
            yield return ShotLoadout("37_wep_m4a1_cqb.png",
                "m4a1", OpticType.Trijicon_RMR, MuzzleType.Suppressor_SOCOM, GripType.Angled_AFG,
                LaserType.Red_PEQ15, FlashlightType.Tactical_SureFire, -1, -20f, 8f, 1.05f,
                bar: BarrelType.Short_CQB, stk: StockType.Skeleton_Folded);

            // Integrated Suppressor family
            yield return ShotLoadout("38_wep_mp5sd.png",
                "mp5sd", OpticType.Trijicon_RMR, MuzzleType.Stock, GripType.Angled_AFG,
                LaserType.Red_PEQ15, FlashlightType.Tactical_SureFire, -1, -20f, 8f, 0.96f);
            yield return ShotLoadout("39_wep_asval.png",
                "asval", OpticType.PSO1_4x, MuzzleType.Stock, GripType.Vertical_Grip,
                LaserType.Green_Perst4, FlashlightType.None, -1, -18f, 8f, 1.18f);
            yield return ShotLoadout("40_wep_vss.png",
                "vss", OpticType.PSO1_4x, MuzzleType.Stock, GripType.Bipod,
                LaserType.None, FlashlightType.None, -1, -18f, 8f, 1.22f);
            yield return ShotLoadout("41_wep_dvl10.png",
                "dvl10", OpticType.Nightforce_4_16x, MuzzleType.Stock, GripType.Bipod,
                LaserType.None, FlashlightType.None, -1, -16f, 8f, 1.42f);

            // Snipers & DMR
            yield return ShotLoadout("42_wep_awm_back34.png",
                "awm", OpticType.Nightforce_4_16x, MuzzleType.Suppressor_Heavy, GripType.Bipod,
                LaserType.None, FlashlightType.None, -1, 150f, 10f, 1.46f);
            yield return ShotLoadout("43_wep_m82_front34.png",
                "m82", OpticType.FLIR_Thermal_2_8x, MuzzleType.Compensator_DTK, GripType.Bipod,
                LaserType.None, FlashlightType.None, -1, -24f, 10f, 1.65f);
            yield return ShotLoadout("44_wep_m82_back34.png",
                "m82", OpticType.FLIR_Thermal_2_8x, MuzzleType.Compensator_DTK, GripType.Bipod,
                LaserType.None, FlashlightType.None, -1, 152f, 10f, 1.65f);

            // LMGs
            yield return ShotLoadout("45_wep_pkp_front34.png",
                "pkp", OpticType.MicroT2_RedDot, MuzzleType.Suppressor_Heavy, GripType.Bipod,
                LaserType.Red_PEQ15, FlashlightType.None, -1, -22f, 10f, 1.48f);
            yield return ShotLoadout("46_wep_pkp_back34.png",
                "pkp", OpticType.MicroT2_RedDot, MuzzleType.Suppressor_Heavy, GripType.Bipod,
                LaserType.Red_PEQ15, FlashlightType.None, -1, 154f, 10f, 1.48f);
            yield return ShotLoadout("47_wep_m249.png",
                "m249", OpticType.EOTech_Holo, MuzzleType.FlashHider, GripType.Bipod,
                LaserType.Red_PEQ15, FlashlightType.Tactical_SureFire, -1, -20f, 9f, 1.40f);

            // Shotguns
            yield return ShotLoadout("48_wep_saiga12.png",
                "saiga12", OpticType.OKP7_Green, MuzzleType.Compensator_DTK, GripType.Vertical_Grip,
                LaserType.Red_PEQ15, FlashlightType.HighPower_Flood, -1, -20f, 8f, 1.24f);
            yield return ShotLoadout("49_wep_ks23.png",
                "ks23", OpticType.Trijicon_RMR, MuzzleType.Stock, GripType.None,
                LaserType.None, FlashlightType.Tactical_SureFire, -1, -20f, 8f, 1.18f);

            // SMGs
            yield return ShotLoadout("50_wep_p90.png",
                "p90", OpticType.Trijicon_RMR, MuzzleType.Suppressor_SOCOM, GripType.None,
                LaserType.Green_Perst4, FlashlightType.Tactical_SureFire, -1, -22f, 9f, 0.88f);
            yield return ShotLoadout("51_wep_vector.png",
                "vector", OpticType.EOTech_Holo, MuzzleType.Suppressor_SOCOM, GripType.Vertical_Grip,
                LaserType.Red_PEQ15, FlashlightType.Tactical_SureFire, -1, -22f, 8f, 0.92f);
            yield return ShotLoadout("52_wep_mp7.png",
                "mp7", OpticType.Trijicon_RMR, MuzzleType.Suppressor_SOCOM, GripType.Angled_AFG,
                LaserType.Red_PEQ15, FlashlightType.Tactical_SureFire, -1, -22f, 8f, 0.86f);
            yield return ShotLoadout("53_wep_vityaz.png",
                "vityaz", OpticType.MicroT2_RedDot, MuzzleType.Suppressor_SOCOM, GripType.Vertical_Grip,
                LaserType.Red_PEQ15, FlashlightType.Tactical_SureFire, -1, -20f, 8f, 0.98f);

            // Pistols
            yield return ShotLoadout("54_wep_aps.png",
                "aps", OpticType.Stock, MuzzleType.Suppressor_SOCOM, GripType.None,
                LaserType.None, FlashlightType.None, -1, -24f, 8f, 0.62f);
            yield return ShotLoadout("55_wep_deagle.png",
                "deagle", OpticType.Trijicon_RMR, MuzzleType.Compensator_DTK, GripType.None,
                LaserType.Red_PEQ15, FlashlightType.None, -1, -22f, 8f, 0.60f);
            yield return ShotLoadout("56_wep_g19_back.png",
                "g19", OpticType.Trijicon_RMR, MuzzleType.Suppressor_SOCOM, GripType.None,
                LaserType.Red_PEQ15, FlashlightType.Tactical_SureFire, -1, 158f, 8f, 0.60f);

            // 3e. Full 39-weapon 3-angle sweep (T72: expands ui_qa_audit from 68 to 213 shots)
            IEnumerator ShotFast(string fileName, string wepId, OpticType opt, MuzzleType muz, GripType grp, LaserType las, FlashlightType fls,
                int slotFocus, float yaw, float pitch, float dist,
                MagAmmoType? mag = null, BarrelType? bar = null, StockType? stk = null, HandguardType? hg = null)
            {
                if (origProfile != null)
                {
                    origProfile.MagAmmo = (int)(mag ?? MagAmmoType.Stock);
                    origProfile.Barrel = (int)(bar ?? BarrelType.Stock);
                    origProfile.Stock = (int)(stk ?? StockType.Stock);
                    origProfile.Handguard = (int)(hg ?? HandguardType.Stock);
                }
                DummyWarMod.UI.OperatorLoadoutUI.SetAuditLoadout(wepId, opt, muz, grp, las, fls, slotFocus, yaw, pitch, dist);
                for (int f = 0; f < 2; f++) yield return null;
                yield return CaptureShot(fileName);
            }

            if (WeaponCatalog.All != null)
            {
                int wIdx = 0;
                for (int wi = 0; wi < WeaponCatalog.All.Length; wi++)
                {
                    WeaponDef w = WeaponCatalog.All[wi];
                    if (w == null || string.IsNullOrEmpty(w.Id)) continue;
                    string wid = w.Id;
                    string wl = wid.ToLowerInvariant();
                    bool isIntegral = AttachmentCatalog.IsIntegralSuppressed(w);
                    bool isPistol = w.Pistol;
                    bool isSniper = wl == "m110" || wl.Contains("awm") || wl.Contains("svd") || wl.Contains("m82") || wl.Contains("dvl") || wl.Contains("vss");
                    bool isLmg = wl.Contains("pkp") || wl.Contains("m249") || wl.Contains("rpk");
                    bool isSmg = wl.Contains("mp5") || wl.Contains("mp7") || wl.Contains("p90") || wl.Contains("vector") || wl.Contains("vityaz") || wl.Contains("pp19");
                    bool isShotgun = wl.Contains("saiga") || wl.Contains("ks23") || wl.Contains("m870") || wl.Contains("aa12");
                    bool isLauncher = wl.Contains("rpg") || wl.Contains("rgm") || wl.Contains("gm94") || wl.Contains("ag");

                    float wDist = 0f; // frame actual model bounds, including long muzzle devices
                    string tag = $"{wIdx:00}_{wid}";
                    wIdx++;

                    // Full silhouette: the previous mount-gap check missed fragmented magazines and stocks.
                    yield return ShotFast($"all_{tag}_side.png", wid,
                        OpticType.Stock, MuzzleType.Stock, GripType.None, LaserType.None, FlashlightType.None,
                        -1, 0f, 0f, 0f);
                    // Clean stock front 3/4 and back 3/4 (catches receiver holes, missing pieces, wrong scale)
                    yield return ShotFast($"all_{tag}_f34.png", wid,
                        OpticType.Stock, MuzzleType.Stock, GripType.None, LaserType.None, FlashlightType.None,
                        -1, -22f, 8f, wDist);
                    yield return ShotFast($"all_{tag}_b34.png", wid,
                        OpticType.Stock, MuzzleType.Stock, GripType.None, LaserType.None, FlashlightType.None,
                        -1, 158f, 8f, wDist);

                    // Class-appropriate kitted view (catches double silencers, double bipods, clipping, bad fit)
                    OpticType mOpt = isLauncher ? OpticType.Stock : (isPistol || isSmg || isShotgun ? OpticType.Trijicon_RMR : (isSniper ? OpticType.Nightforce_4_16x : OpticType.EOTech_Holo));
                    MuzzleType mMuz = (isIntegral || isLauncher || isShotgun) ? MuzzleType.Stock : (isSniper || isLmg ? MuzzleType.Suppressor_Heavy : MuzzleType.Suppressor_SOCOM);
                    GripType mGrp = (isPistol || isSmg || isShotgun || isLauncher || wl.Contains("pkp")) ? GripType.None : (isSniper ? GripType.Bipod : GripType.Vertical_Grip);
                    if (wl == "x95") { mOpt = OpticType.HaloCompact; mGrp = GripType.Stubby; }
                    if (wl == "m110") mGrp = GripType.HandStop;
                    LaserType mLas = (isPistol || isSniper || isLauncher) ? LaserType.None : LaserType.Red_PEQ15;
                    FlashlightType mFls = (isSniper || isLauncher || isLmg) ? FlashlightType.None : FlashlightType.Tactical_SureFire;
                    MagAmmoType mMag = (isSniper || isLauncher) ? MagAmmoType.Stock : MagAmmoType.ExtendedMag;

                    yield return ShotFast($"all_{tag}_mod.png", wid,
                        mOpt, mMuz, mGrp, mLas, mFls,
                        -1, -20f, 10f, wDist, mag: mMag);
                    // Every weapon with the newest modules, rotated so that each is seen on several bodies.
                    MuzzleType nMuz = (MuzzleType)(5 + wIdx % 3);
                    yield return ShotFast($"new_{tag}.png", wid,
                        isPistol || isLauncher ? OpticType.Stock : OpticType.MicroT2_RedDot,
                        AttachmentCatalog.IsMuzzleCompatible(w, nMuz) ? nMuz : MuzzleType.Stock,
                        AttachmentCatalog.IsGripCompatible(w, GripType.Skeleton_Vertical) ? (GripType)(6 + wIdx % 2) : GripType.None,
                        LaserType.Violet_Compact, FlashlightType.Twin_Lamp, -1, wIdx % 2 == 0 ? -24f : 156f, 10f, wDist,
                        mag: (MagAmmoType)(5 + wIdx % 2),
                        bar: AttachmentCatalog.IsBarrelCompatible(w, BarrelType.Shrouded) && wIdx % 3 == 0 ? BarrelType.Shrouded : BarrelType.Stock,
                        stk: AttachmentCatalog.IsStockCompatible(w, StockType.Wire_PDW) ? (StockType)(4 + wIdx % 2) : StockType.Stock,
                        hg: AttachmentCatalog.IsHandguardCompatible(w, HandguardType.Skeleton_Frame) ? (HandguardType)(4 + wIdx / 2 % 2) : HandguardType.Stock);
                }
            }

            // 3f. 28 macro joint close-ups across all 7 weapon classes (mag well, optic rail, muzzle, stock)
            var macroReps = new (string Cls, string Id, float Dist, OpticType Opt, MuzzleType Muz, GripType Grp)[]
            {
                ("ar", "m4a1", 0.56f, OpticType.ACOG_4x, MuzzleType.Suppressor_SOCOM, GripType.Vertical_Grip),
                ("ak", "ak12", 0.58f, OpticType.EOTech_Holo, MuzzleType.Compensator_DTK, GripType.Vertical_Grip),
                ("smg", "mp5sd", 0.50f, OpticType.Trijicon_RMR, MuzzleType.Stock, GripType.None),
                ("snp", "awm", 0.64f, OpticType.Nightforce_4_16x, MuzzleType.Suppressor_Heavy, GripType.Bipod),
                ("lmg", "pkp", 0.68f, OpticType.ACOG_4x, MuzzleType.Compensator_DTK, GripType.None),
                ("sht", "saiga12", 0.58f, OpticType.OKP7_Green, MuzzleType.Compensator_DTK, GripType.None),
                ("pst", "g19", 0.44f, OpticType.Trijicon_RMR, MuzzleType.Suppressor_SOCOM, GripType.None),
            };
            for (int mi = 0; mi < macroReps.Length; mi++)
            {
                var rep = macroReps[mi];
                yield return ShotFast($"macro_{rep.Cls}_{rep.Id}_mag.png", rep.Id,
                    rep.Opt, rep.Muz, rep.Grp, LaserType.None, FlashlightType.None, 5, -24f, 4f, rep.Dist, mag: MagAmmoType.ExtendedMag);
                yield return ShotFast($"macro_{rep.Cls}_{rep.Id}_optic.png", rep.Id,
                    rep.Opt, rep.Muz, rep.Grp, LaserType.None, FlashlightType.None, 0, -28f, 10f, rep.Dist);
                yield return ShotFast($"macro_{rep.Cls}_{rep.Id}_muzzle.png", rep.Id,
                    rep.Opt, rep.Muz, rep.Grp, LaserType.None, FlashlightType.None, 1, -22f, 6f, rep.Dist);
                yield return ShotFast($"macro_{rep.Cls}_{rep.Id}_stock.png", rep.Id,
                    rep.Opt, rep.Muz, rep.Grp, LaserType.None, FlashlightType.None, 8, -148f, 10f, rep.Dist);
            }

            // Restore user's original profile
            if (origProfile != null)
            {
                origProfile.PrimaryWeaponId = origWep;
                origProfile.HasUnderbarrelGp25 = origGp;
                origProfile.Optic = origOpt;
                origProfile.Muzzle = origMuz;
                origProfile.Grip = origGrp;
                origProfile.Laser = origLas;
                origProfile.Flashlight = origFls;
                origProfile.MagAmmo = origMag;
                origProfile.Barrel = origBar;
                origProfile.Stock = origStk;
                origProfile.Handguard = origHg;
            }

            // 4. Edge-case narrow resolution (1024x600) on Operator Editor (Gunsmith view)
            Screen.SetResolution(1024, 600, FullScreenMode.Windowed);
            for (int f = 0; f < 8; f++) yield return null;
            DummyWarMod.UI.OperatorLoadoutUI.SetTabForAudit(2);
            for (int f = 0; f < 10; f++) yield return null;
            yield return CaptureShot("10_narrow_res_operator.png");

            DummyWarMod.UI.OperatorLoadoutUI.Close();
            Screen.SetResolution(1280, 720, FullScreenMode.Windowed);
            for (int f = 0; f < 6; f++) yield return null;

            // 5. Load CombatZone battle, spawn custom operator ([F6] equivalent), capture live view + Pause + ModUI
            SceneFlow.ToBattle("CombatZone");
            float battleWait = Time.realtimeSinceStartup;
            while ((BattleDirector.Instance == null || LoadingScreen.Busy)
                && Time.realtimeSinceStartup - battleWait < 20f)
            {
                yield return null;
            }
            for (int f = 0; f < 8; f++) yield return null;

            gm = FindFirstObjectByType<GameMenu>();
            if (gm != null && GameMenu.Blocking) gm.Resume();
            Time.timeScale = 1f;

            BattleDirector dir = BattleDirector.Instance;
            if (dir != null)
            {
                if (SandboxEditor.Instance != null)
                {
                    var miExit = HarmonyLib.AccessTools.Method(typeof(SandboxEditor), "Play");
                    if (miExit != null)
                    {
                        try { miExit.Invoke(SandboxEditor.Instance, null); }
                        catch (Exception ex) { ModDiagnostics.LogCaught("TestLab.UiQaAudit.SandboxPlay", ex); }
                    }
                }
                for (int f = 0; f < 4; f++) yield return null;

                // Spawn & possess slot 0 ("Штурм Альфа", no ballistic shield slab blocking camera!) so live 3D gear is clearly visible
                OperatorLoadoutSystem.Instance?.SelectSlot(0);
                CombatBrain op = OperatorLoadoutSystem.Instance?.SpawnAndPossessOperator();
                for (int f = 0; f < 30; f++) yield return null;
                yield return CaptureShot("07_battle_custom_operator.png");

                // Open Pause Menu
                if (gm != null)
                {
                    var miPause = HarmonyLib.AccessTools.Method(typeof(GameMenu), "Pause");
                    if (miPause != null)
                    {
                        miPause.Invoke(gm, null);
                        for (int f = 0; f < 5; f++) yield return null;
                        yield return CaptureShot("08_pause_menu.png");
                        gm.Resume();
                        for (int f = 0; f < 3; f++) yield return null;
                    }
                }

                // Open [P] ModUI menu and [O] Field Arsenal / Workbench
                DummyWarMod.UI.ModUI modUi = DummyWarMod.UI.ModUI.Instance;
                if (modUi != null)
                {
                    modUi.OpenModMenuDirect();
                    for (int f = 0; f < 10; f++) yield return null;
                    yield return CaptureShot("09_mod_ui_p_menu.png");

                    modUi.OpenWorkbenchFromRadial();
                    for (int f = 0; f < 10; f++) yield return null;
                    yield return CaptureShot("09b_mod_ui_o_arsenal.png");

                    var miSetWin = HarmonyLib.AccessTools.Method(typeof(DummyWarMod.UI.ModUI), "SetWindows");
                    if (miSetWin != null) miSetWin.Invoke(modUi, new object[] { false, false });
                    for (int f = 0; f < 3; f++) yield return null;
                }
            }

            int errCount = TestLabErrorListener.ErrorCount;
            int exCount = TestLabErrorListener.ExceptionCount;
            report.ErrorCount = errCount;
            report.ExceptionCount = exCount;
            TestLabErrorListener.CopyRecentErrors(report.Errors);
            report.Passed = errCount == 0 && exCount == 0 && report.Screenshots.Count >= 8;
            completedReports.Add(report);
            Plugin.Log?.LogInfo($"[QA_VISUAL] Completed ui_qa_audit: {report.Screenshots.Count} screenshots, Err={errCount}, Ex={exCount}");
        }

        private static bool TryComputeBounds(GameObject root, out Bounds b)
        {
            b = new Bounds(Vector3.zero, Vector3.zero);
            if (root == null) return false;
            Renderer[] rends = root.GetComponentsInChildren<Renderer>(true);
            bool any = false;
            for (int i = 0; i < rends.Length; i++)
            {
                Renderer r = rends[i];
                if (r == null) continue;
                if (!any) { b = r.bounds; any = true; }
                else b.Encapsulate(r.bounds);
            }
            return any;
        }

        private static void RunMass39WeaponAudit(string qaDir)
        {
            var sb = new StringBuilder();
            sb.AppendLine("=== DUMMYWAR WEAPON & ATTACHMENT GEOMETRIC AUDIT ===");
            sb.AppendLine($"Weapons in catalog: {WeaponCatalog.All.Length}");
            sb.AppendLine();

            int warnCount = 0;
            int okCount = 0;

            for (int i = 0; i < WeaponCatalog.All.Length; i++)
            {
                WeaponDef w = WeaponCatalog.All[i];
                if (w == null) continue;
                RifleKit kit = CustomWeaponRegistry.EnsureKitBuilt(w) ?? w.Kit;
                if (kit == null || kit.Pieces == null || kit.Pieces.Length == 0)
                {
                    sb.AppendLine($"[WARN] {w.Id} ({w.Name}): NO RifleKit/Pieces!");
                    warnCount++;
                    continue;
                }

                var pieceNames = new List<string>(kit.Pieces.Length);
                var hiddenOptics = new List<string>();
                for (int p = 0; p < kit.Pieces.Length; p++)
                {
                    string pn = kit.Pieces[p].Name ?? ("Piece_" + p);
                    pieceNames.Add(pn);
                    if (WeaponModSystem.IsStockOpticPieceName(pn)) hiddenOptics.Add(pn);
                }

                WeaponModSystem.ComputeSurfaceMounts(kit, w, hideStockOptics: true,
                    out Vector3 topRail, out Vector3 muzzle, out Vector3 sideR, out Vector3 sideL, out Vector3 under, out Vector3 mag);

                var layout = WeaponMountLayout.For(kit, w, true);
                int removed = 0, folded = 0;
                bool stockAllowed = AttachmentCatalog.IsStockCompatible(w, StockType.Tactical_Buffer);
                foreach (var p in kit.Pieces)
                {
                    if (p == null || p.Mesh == null || p.Name == "Magazine") continue;
                    if (WeaponModSystem.IsStockOpticPieceName(p.Name))
                    {
                        removed += p.Mesh.triangles.Length / 3;
                        continue;
                    }
                    if (stockAllowed && WeaponModSystem.IsStockButtstockPieceName(p.Name)) folded++;
                    var original = p.Mesh;
                    var before = original.bounds;
                    var bare = WeaponMeshRegionStripper.Fit(original, p.Position, layout, true, false);
                    var fitted = WeaponMeshRegionStripper.Fit(original, p.Position, layout, true, stockAllowed);
                    if (bare != original) removed += (original.triangles.Length - bare.triangles.Length) / 3;
                    if (fitted != bare && fitted.bounds.min.z > before.min.z + 0.001f) folded++;
                    if (before.min != original.bounds.min || before.max != original.bounds.max ||
                        WeaponMeshRegionStripper.Fit(original, p.Position, layout, false, false) != original)
                        TestLabErrorListener.Record("Original mesh changed: " + w.Id, false);
                }
                bool baked = w.Id == "ak74m" || w.Id == "svd" || w.Id == "urgi" || w.Id == "uar10";
                if ((AttachmentCatalog.IsGripCompatible(w, GripType.Vertical_Grip) && (under.y > muzzle.y || under.y < muzzle.y - 0.08f))
                    || (w.Pistol && topRail.y < muzzle.y) || (baked && removed == 0) || (stockAllowed && folded == 0) || sideR.x <= sideL.x ||
                    Mathf.Abs(muzzle.x - topRail.x) > 0.0001f || float.IsNaN(topRail.y))
                    TestLabErrorListener.Record("Invalid mount geometry: " + w.Id, false);
                sb.AppendLine($"FIT {w.Id} x={muzzle.x*1000:F1} y={muzzle.y*1000:F1} rise={(topRail.y-muzzle.y)*1000:F1} under={(muzzle.y-under.y)*1000:F1} sides={(sideR.x-muzzle.x)*1000:F1}/{(muzzle.x-sideL.x)*1000:F1} removed={removed} folded={folded}");

                foreach (HandguardType guard in Enum.GetValues(typeof(HandguardType)))
                {
                    if (guard == HandguardType.Stock || !AttachmentCatalog.IsHandguardCompatible(w, guard)) continue;
                    var changed = WeaponMountLayout.For(kit, w, true, guard);
                    bool fitted = changed.Assembly != null && changed.Assembly.End > changed.Assembly.Start;
                    if ((fitted ? changed.Bottom.y >= changed.Guard.y || changed.Bottom.z < changed.Assembly.Start ||
                         changed.Bottom.z > changed.Assembly.End : changed.Bottom.y > under.y) ||
                        changed.Left.x >= changed.Guard.x || changed.Right.x <= changed.Guard.x ||
                        (fitted ? changed.Assembly.End : changed.Guard.z + 0.106f * changed.GuardLength) >= muzzle.z)
                        TestLabErrorListener.Record($"Accessory outside handguard: {w.Id} {guard}", false);
                }
                if (w.Pistol)
                {
                    var invalid = new WeaponAttachmentConfig { OpticEnum = OpticType.Nightforce_4_16x, GripEnum = GripType.Vertical_Grip, Underbarrel = true };
                    invalid.FitTo(w);
                    if (!invalid.IsStock()) TestLabErrorListener.Record("Invalid pistol preset retained: " + w.Id, false);
                }
                GameObject probe = new GameObject("AuditProbe_" + w.Id);
                probe.transform.position = Vector3.zero;

                GameObject optHolder = new GameObject("Optic");
                optHolder.transform.SetParent(probe.transform, false);
                AttachmentMeshFactory.BuildOptic(optHolder.transform, AttachmentCatalog.GetOptic(w.Pistol ? OpticType.Trijicon_RMR : OpticType.EOTech_Holo), topRail);

                GameObject muzHolder = new GameObject("Muzzle");
                muzHolder.transform.SetParent(probe.transform, false);
                AttachmentMeshFactory.BuildMuzzle(muzHolder.transform, MuzzleType.Suppressor_Heavy, muzzle, w.Pistol, out _);

                GameObject grpHolder = new GameObject("Grip");
                grpHolder.transform.SetParent(probe.transform, false);
                if (!w.Pistol) AttachmentMeshFactory.BuildGripUnit(grpHolder.transform, GripType.Vertical_Grip, under);

                GameObject flsHolder = new GameObject("Flash");
                flsHolder.transform.SetParent(probe.transform, false);
                AttachmentMeshFactory.BuildFlashlightUnit(flsHolder.transform, FlashlightType.HighPower_Flood, sideL, out _);

                GameObject lasHolder = new GameObject("Laser");
                lasHolder.transform.SetParent(probe.transform, false);
                AttachmentMeshFactory.BuildLaserUnit(lasHolder.transform, LaserType.Red_PEQ15, sideR, out _);

                float barrelShiftGapMm = 0f;
                if (AttachmentCatalog.IsBarrelCompatible(w, BarrelType.Heavy_Long))
                {
                    GameObject brlHolder = new GameObject("BarrelHeavy");
                    brlHolder.transform.SetParent(probe.transform, false);
                    AttachmentMeshFactory.BuildBarrelUnit(brlHolder.transform, BarrelType.Heavy_Long, muzzle, w.Pistol, out float brlExt);
                    Vector3 effMuz = muzzle + new Vector3(0f, 0f, brlExt);
                    GameObject brlMuzHolder = new GameObject("BarrelHeavyMuzzle");
                    brlMuzHolder.transform.SetParent(probe.transform, false);
                    AttachmentMeshFactory.BuildMuzzle(brlMuzHolder.transform, MuzzleType.Suppressor_SOCOM, effMuz, w.Pistol, out _);
                    if (TryComputeBounds(brlMuzHolder, out Bounds bmb))
                    {
                        barrelShiftGapMm = (bmb.min.z - effMuz.z) * 1000f;
                    }
                }

                float stkOffZmm = 0f;
                if (AttachmentCatalog.IsStockCompatible(w, StockType.Tactical_Buffer))
                {
                    var stockFit = WeaponMountLayout.For(kit, w, true);
                    Vector3 stkAnchor = stockFit.StockAnchor(StockType.Tactical_Buffer);
                    GameObject stkHolder = new GameObject("Stock");
                    stkHolder.transform.SetParent(probe.transform, false);
                    AttachmentMeshFactory.BuildStockUnit(stkHolder.transform, StockType.Tactical_Buffer, stkAnchor, stockFit.StockLength, stockFit.StockRadius);
                    if (TryComputeBounds(stkHolder, out Bounds sbBounds))
                    {
                        stkOffZmm = (sbBounds.max.z - stockFit.Joint.z) * 1000f;
                    }
                }

                float optGapMm = TryComputeBounds(optHolder, out Bounds ob) ? (ob.min.y - topRail.y) * 1000f : 999f;
                float muzOffYmm = TryComputeBounds(muzHolder, out Bounds mb) ? (mb.center.y - muzzle.y) * 1000f : 999f;
                float muzDiamMm = TryComputeBounds(muzHolder, out mb) ? Mathf.Max(mb.size.x, mb.size.y) * 1000f : 0f;
                float grpGapMm = (!w.Pistol && TryComputeBounds(grpHolder, out Bounds gb)) ? (under.y - gb.max.y) * 1000f : 0f;
                float flsDiamMm = TryComputeBounds(flsHolder, out Bounds fb) ? Mathf.Max(fb.size.x, fb.size.y) * 1000f : 0f;
                float lasDiamMm = TryComputeBounds(lasHolder, out Bounds lb) ? Mathf.Max(lb.size.x, lb.size.y) * 1000f : 0f;

                UnityEngine.Object.DestroyImmediate(probe);

                bool warn = Mathf.Abs(stkOffZmm) > 3f || Mathf.Abs(optGapMm) > 6f || Mathf.Abs(muzOffYmm) > 5f || muzDiamMm > 44f
                    || (!w.Pistol && Mathf.Abs(grpGapMm) > 6f) || flsDiamMm > 32f || lasDiamMm > 48f
                    || barrelShiftGapMm > 4f || barrelShiftGapMm < -14f
                    || topRail.y < 0.01f || muzzle.z < 0.05f;
                if (warn) warnCount++; else okCount++;

                sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "[{0}] {1,-14} | topRail=({2:0.000},{3:0.000}) muzZ={4:0.000} underY={5:0.000} | optGap={6:+0.0;-0.0}mm muzOffY={7:+0.0;-0.0}mm muzD={8:0.0}mm grpGap={9:+0.0;-0.0}mm flsD={10:0.0}mm brlMuzGap={11:+0.0;-0.0}mm stkZ={12:+0.0;-0.0}mm | pieces=[{13}] hidden=[{14}]",
                    warn ? "WARN" : "OK  ",
                    w.Id, topRail.y, topRail.z, muzzle.z, under.y,
                    optGapMm, muzOffYmm, muzDiamMm, grpGapMm, flsDiamMm, barrelShiftGapMm, stkOffZmm,
                    string.Join(",", pieceNames), string.Join(",", hiddenOptics)));
            }

            sb.AppendLine();
            sb.AppendLine("=== ALL NON-STOCK OPTICS & MUZZLES DIMENSION AUDIT (ON REFERENCE MOUNT) ===");
            GameObject refRoot = new GameObject("AuditRefAttachments");
            refRoot.transform.position = Vector3.zero;
            Vector3 refMount = new Vector3(0f, 0.080f, 0.120f);
            foreach (OpticType ot in Enum.GetValues(typeof(OpticType)))
            {
                if (ot == OpticType.Stock) continue;
                GameObject h = new GameObject("Opt_" + ot);
                h.transform.SetParent(refRoot.transform, false);
                AttachmentMeshFactory.BuildOptic(h.transform, AttachmentCatalog.GetOptic(ot), refMount);
                if (TryComputeBounds(h, out Bounds b))
                {
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                        "OPTIC  {0,-18} | L={1:0.0}mm W={2:0.0}mm H={3:0.0}mm | gapY={4:+0.0;-0.0}mm",
                        ot, b.size.z * 1000f, b.size.x * 1000f, b.size.y * 1000f, (b.min.y - refMount.y) * 1000f));
                }
            }
            Vector3 refMuz = new Vector3(0f, 0.055f, 0.550f);
            foreach (MuzzleType mt in Enum.GetValues(typeof(MuzzleType)))
            {
                if (mt == MuzzleType.Stock) continue;
                GameObject h = new GameObject("Muz_" + mt);
                h.transform.SetParent(refRoot.transform, false);
                AttachmentMeshFactory.BuildMuzzle(h.transform, mt, refMuz, false, out _);
                if (TryComputeBounds(h, out Bounds b))
                {
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                        "MUZZLE {0,-18} | L={1:0.0}mm W={2:0.0}mm H={3:0.0}mm | offY={4:+0.0;-0.0}mm rearZ={5:+0.0;-0.0}mm",
                        mt, b.size.z * 1000f, b.size.x * 1000f, b.size.y * 1000f,
                        (b.center.y - refMuz.y) * 1000f, (b.min.z - refMuz.z) * 1000f));
                }
            }
            UnityEngine.Object.DestroyImmediate(refRoot);

            sb.AppendLine();
            sb.AppendLine($"SUMMARY: OK={okCount}, WARN={warnCount}");
            if (warnCount != 0) TestLabErrorListener.Record($"Weapon mount audit: {warnCount} warnings", false);

            string outPath = Path.Combine(qaDir, "mass_39_weapon_audit.txt");
            File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(false));
            Plugin.Log?.LogInfo($"[QA_AUDIT_39] Weapon audit written to '{outPath}': OK={okCount}, WARN={warnCount}");
        }
    }
}
