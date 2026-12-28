using System;
using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using DummyWarMod.Tactics.TerminalBallistics;
using DummyWarMod.Weapons;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Optimization
{
    public sealed class OptimizationManager : MonoBehaviour
    {
        public static OptimizationManager Instance { get; private set; }

        private struct RankedTarget
        {
            public ArenaTarget Target;
            public float Distance;
        }

        private static readonly Comparison<RankedTarget> CompareByDistance = (a, b) => a.Distance.CompareTo(b.Distance);

        private float nextSolverSweep;
        private float nextSceneSweep;
        private float nextRamSweep;
        private float nextEmergencyGcAt;
        private float nextCrowdTrimAt;
        private float smoothDt = 1f / 60f;
        private float lastApplyTime = -10f;
        private float vanillaFarClip = -1f;

        private Camera cachedMainCam;
        private UltraLook cachedUltraLook;
        private int lastAppliedCameraMsaa = -1;

        private readonly List<Light> cachedDynamicLights = new List<Light>(32);
        private readonly List<Light> cachedDirectionalLights = new List<Light>(8);
        private readonly List<RankedTarget> aliveRanked = new List<RankedTarget>(256);
        private readonly List<RankedTarget> deadRanked = new List<RankedTarget>(128);
        private readonly HashSet<int> verifiedFlatCorpses = new HashSet<int>();
        private readonly Dictionary<int, PhysicsLodTier> appliedCorpseLod = new Dictionary<int, PhysicsLodTier>(64);

        private bool sceneScanned;
        private int lastAppliedSolverPreset = -1;
        private bool lastAppliedLodEnabled;
        private int lastAppliedLivingSolverCap = 0;
        private int lastPixelLightCount = -1;
        private int lastAppliedShadowMode = -1;

        public float CurrentFps => 1f / Mathf.Max(0.0001f, smoothDt);
        public float FrameMs => smoothDt * 1000f;
        public float CurrentRamMb { get; private set; }
        public float RamPressure01 { get; private set; }
        public int ActiveDynamicRagdolls { get; private set; }
        public int ActiveCorpsesCount { get; private set; }
        public ActiveObjectBudget CurrentBudget { get; private set; } = PhysicsAiLodModel.ComputeBudget(20, 1, 0f);

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
            ModConfig.OnOptimizationChanged += ApplyAllSettings;
            SceneManager.sceneLoaded += OnSceneLoaded;
            GameSettings.Changed += OnGameSettingsChanged;
        }

        private void Start()
        {
            ApplyAllSettings();
        }

        private void OnDestroy()
        {
            ModConfig.OnOptimizationChanged -= ApplyAllSettings;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            GameSettings.Changed -= OnGameSettingsChanged;
            if (Instance == this) Instance = null;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            sceneScanned = false;
            vanillaFarClip = -1f;
            cachedMainCam = null;
            cachedUltraLook = null;
            lastAppliedCameraMsaa = -1;
            cachedDynamicLights.Clear();
            cachedDirectionalLights.Clear();
            verifiedFlatCorpses.Clear();
            appliedCorpseLod.Clear();
            FrameTransformCache.Clear();
            lastAppliedSolverPreset = -1;
            lastAppliedLivingSolverCap = 0;
            lastAppliedShadowMode = -1;
            nextCrowdTrimAt = 0f;
            nextSceneSweep = Time.unscaledTime + 1.0f;
            ApplyAllSettings();
        }

        private void OnGameSettingsChanged()
        {
            if (Time.unscaledTime - lastApplyTime > 0.05f)
            {
                ApplyAllSettings();
            }
        }

        public void ApplyAllSettings()
        {
            lastApplyTime = Time.unscaledTime;

            // 1. Quality / Rendering settings (100% unstripped QualitySettings APIs!)
            QualitySettings.lodBias = Mathf.Clamp(ModConfig.LodBias.Value, 0.35f, 1.5f);
            lastPixelLightCount = -1;
            UpdatePixelLightCount();

            // 2. Shadows
            if (ModConfig.ShadowDistance.Value >= 0f)
            {
                QualitySettings.shadowDistance = ModConfig.ShadowMode.Value == 0 ? 0f : ModConfig.ShadowDistance.Value;
            }
            else if (ModConfig.ShadowMode.Value == 0)
            {
                QualitySettings.shadowDistance = 0f;
            }

            if (ModConfig.ShadowCascades.Value >= 0)
            {
                QualitySettings.shadowCascades = ModConfig.ShadowCascades.Value;
            }

            ApplyLightShadows();

            // 3. Camera Far Clip Plane & MSAA
            ApplyCameraSettings();

            // 4. Physics Tick Rate (when LOD is off or outside active battle; active battle adaptive Hz is applied in UpdatePhysicsAndAiLod)
            bool hasBattle = ReconstructionDemo.Instance != null && ReconstructionDemo.Instance.Targets != null;
            if ((!ModConfig.EnablePhysicsAiLod.Value || !hasBattle) && Mathf.Abs(Time.timeScale - 1f) < 0.02f && !GameMenu.Blocking)
            {
                int hz = Mathf.Clamp(ModConfig.PhysicsTickHz.Value, 30, 60);
                float targetFixed = 1f / hz;
                if (Mathf.Abs(Time.fixedDeltaTime - targetFixed) > 0.0005f)
                {
                    Time.fixedDeltaTime = targetFixed;
                }
            }

            // 5. Corpse static/intangible duration (single source of truth = ModConfig.CorpseTangibleDurationSec, default 60s)
            float tangibleSec = ModConfig.CorpseTangibleDurationSec != null ? ModConfig.CorpseTangibleDurationSec.Value : 60f;
            if (ModConfig.FastCorpseCleanup.Value)
            {
                GameSettings.CorpseOptimize = true;
                GameSettings.CorpseStaticAfter = Mathf.Min(15f, tangibleSec);
                if (GameSettings.FreezeBodiesAfter > 20f || GameSettings.FreezeBodiesAfter <= 0f)
                    GameSettings.FreezeBodiesAfter = 15f;
                if (GameSettings.CorpseLimit == 0 || GameSettings.CorpseLimit > 10)
                    GameSettings.CorpseLimit = 8;
            }
            else
            {
                GameSettings.CorpseStaticAfter = tangibleSec;
            }

            if (sceneScanned)
            {
                ApplySceneLightToggles();
            }

            UpdatePhysicsAndAiLod();
        }

        private void ApplyLightShadows()
        {
            int sm = ModConfig.ShadowMode.Value;
            if (sm < 0 || sm > 2) return;
            LightShadows ls = sm == 0 ? LightShadows.None : (sm == 1 ? LightShadows.Hard : LightShadows.Soft);
            if (RenderSettings.sun != null && RenderSettings.sun.shadows != ls)
            {
                RenderSettings.sun.shadows = ls;
            }

            for (int i = cachedDirectionalLights.Count - 1; i >= 0; i--)
            {
                Light l = cachedDirectionalLights[i];
                if (l == null) { cachedDirectionalLights.RemoveAt(i); continue; }
                if (l.shadows != ls) l.shadows = ls;
            }

            if (lastAppliedShadowMode != sm)
            {
                lastAppliedShadowMode = sm;
                MapOptimizer.Instance?.ApplyLightingMode();
            }
        }

        private void ApplyCameraSettings()
        {
            int level = ModConfig.MapOptimizationLevel.Value;
            int effLevel = ModConfig.DisableDecorVfx.Value ? Mathf.Max(level, 1) : level;
            float farClip = MapOptModel.RecommendedFarClip(effLevel, ModConfig.FarClipPlane.Value);

            Camera main = (BattleDirector.Instance != null && BattleDirector.Instance.View != null)
                ? BattleDirector.Instance.View
                : ModCameraUtil.GetActiveCamera();

            if (main == null) return;

            if (main != cachedMainCam)
            {
                cachedMainCam = main;
                cachedUltraLook = main.GetComponent<UltraLook>();
                lastAppliedCameraMsaa = -1;
                if (vanillaFarClip < 0f) vanillaFarClip = main.farClipPlane;
            }

            float targetFar = farClip >= 150f ? farClip : vanillaFarClip;
            if (targetFar >= 150f && Mathf.Abs(main.farClipPlane - targetFar) > 0.5f)
            {
                main.farClipPlane = targetFar;
            }

            int wantMsaaFlag = ModConfig.MsaaLevel.Value > 0 ? 1 : 0;
            if (lastAppliedCameraMsaa != wantMsaaFlag)
            {
                lastAppliedCameraMsaa = wantMsaaFlag;
                main.allowMSAA = wantMsaaFlag != 0;
            }

            if (ModConfig.UltraLookMode.Value == 2 && cachedUltraLook != null && cachedUltraLook.enabled)
            {
                cachedUltraLook.enabled = false;
                main.depthTextureMode = DepthTextureMode.None;
            }
            else if (ModConfig.UltraLookMode.Value != 0 && ModConfig.UltraLookMode.Value != 2)
            {
                if (cachedUltraLook != null && !cachedUltraLook.enabled) cachedUltraLook.enabled = true;
                // Mode 4 (SSAO Lite) manages its own DepthTextureMode.Depth inside StepSsao before culling.
                if (ModConfig.UltraLookMode.Value != 4 && main.depthTextureMode != DepthTextureMode.None)
                    main.depthTextureMode = DepthTextureMode.None;
            }
        }

        private void ScanSceneObjects()
        {
            sceneScanned = true;
            cachedDynamicLights.Clear();
            cachedDirectionalLights.Clear();

            // Foliage, decor behaviours (FlyingBird/RoomDust/DistantWar), and ambient particles
            // are managed exclusively by MapOptimizer so there is zero duplicate scene scanning or toggle conflict.
            Light[] lights = FindObjectsByType<Light>(FindObjectsSortMode.None);
            for (int i = 0; i < lights.Length; i++)
            {
                Light l = lights[i];
                if (l == null) continue;
                if (l.type == LightType.Point && (l.GetComponent<Flicker>() != null || l.GetComponent<NearLamp>() != null))
                {
                    cachedDynamicLights.Add(l);
                }
                else if (l.type == LightType.Directional)
                {
                    cachedDirectionalLights.Add(l);
                }
            }

            ApplySceneLightToggles();
        }

        private void ApplySceneLightToggles()
        {
            bool noDynLights = ModConfig.DisableDynamicLights.Value;
            for (int i = cachedDynamicLights.Count - 1; i >= 0; i--)
            {
                Light l = cachedDynamicLights[i];
                if (l == null) { cachedDynamicLights.RemoveAt(i); continue; }
                if (noDynLights && l.enabled) l.enabled = false;
            }

            ApplyLightShadows();
        }

        private void Update()
        {
            FrameTransformCache.RefreshIfNeeded();
            float dt = ModCameraUtil.SafeClampDt(Time.unscaledDeltaTime);
            if (!float.IsNaN(dt) && !float.IsInfinity(dt) && dt > 0f && dt < 0.5f)
            {
                float nextSmooth = Mathf.Lerp(smoothDt, dt, 1f - Mathf.Exp(-dt / 0.35f));
                smoothDt = (float.IsNaN(nextSmooth) || float.IsInfinity(nextSmooth) || nextSmooth <= 0f) ? (1f / 60f) : nextSmooth;
            }

            float now = Time.unscaledTime;
            if (!sceneScanned && now >= nextSceneSweep)
            {
                ScanSceneObjects();
            }

            if (now >= nextRamSweep)
            {
                nextRamSweep = now + 2.0f;
                SampleRamAndEnforceBudget();
            }

            if (now >= nextSolverSweep)
            {
                nextSolverSweep = now + 0.60f;
                UpdatePhysicsAndAiLod();
                ApplyCameraSettings();
                UpdatePixelLightCount();
            }
        }

        private void UpdatePixelLightCount()
        {
            int lightingMode = ModConfig.LightingMode != null ? ModConfig.LightingMode.Value : 0;
            int minForLighting = MapOptModel.GetLightingProfile(lightingMode).MinPixelLightCount;
            if (TacticalModules.HasAnyActiveFlashlight)
            {
                minForLighting = Mathf.Max(minForLighting, 2);
            }
            int baseCount = ModConfig.DisableDynamicLights.Value ? 0 : (ModConfig.ShadowMode.Value == 0 ? 1 : 2);
            int targetCount = Mathf.Max(baseCount, minForLighting);
            if (lastPixelLightCount != targetCount)
            {
                lastPixelLightCount = targetCount;
                QualitySettings.pixelLightCount = targetCount;
            }
        }

        private void SampleRamAndEnforceBudget()
        {
            float rawRam = DummyWarMod.TestLab.NativeMetrics.GetWorkingSetMb();
            CurrentRamMb = (float.IsNaN(rawRam) || float.IsInfinity(rawRam) || rawRam < 0f) ? 0f : rawRam;

            float limit = Mathf.Max(800f, ModConfig.RamLimitMb.Value);
            float press = (CurrentRamMb - limit * 0.55f) / (limit * 0.45f);
            RamPressure01 = (float.IsNaN(press) || float.IsInfinity(press)) ? 0f : Mathf.Clamp01(press);

            // Graduated 3-tier RAM watchdog (72% soft pre-trim, 85% strong trim, 95% emergency relief)
            // keeps memory flat on 8 GB RAM machines in 100v100 without frame-stuttering GC spam!
            if (CurrentRamMb >= limit * 0.95f)
            {
                if (ShotEffects.Instance != null) ShotEffects.Instance.Trim(0.8f);
                if (CasingSystem.Instance != null) CasingSystem.Instance.Trim(0.9f);
                if (ReconstructionDemo.Instance != null)
                {
                    ReconstructionDemo.Instance.TrimDebris(0.85f);
                    if (ReconstructionDemo.Instance.SurfaceBlood != null)
                    {
                        ReconstructionDemo.Instance.SurfaceBlood.TrimDry(250);
                    }
                }
                if (Time.unscaledTime >= nextEmergencyGcAt)
                {
                    nextEmergencyGcAt = Time.unscaledTime + 30f;
                    GC.Collect(0, GCCollectionMode.Optimized);
                }
            }
            else if (CurrentRamMb >= limit * 0.85f)
            {
                if (ShotEffects.Instance != null) ShotEffects.Instance.Trim(0.6f);
                if (CasingSystem.Instance != null) CasingSystem.Instance.Trim(0.75f);
                if (ReconstructionDemo.Instance != null)
                {
                    ReconstructionDemo.Instance.TrimDebris(0.7f);
                    if (ReconstructionDemo.Instance.SurfaceBlood != null)
                    {
                        ReconstructionDemo.Instance.SurfaceBlood.TrimDry(800);
                    }
                }
            }
            else if (CurrentRamMb >= limit * 0.72f)
            {
                if (CasingSystem.Instance != null) CasingSystem.Instance.Trim(0.35f);
                if (ReconstructionDemo.Instance != null)
                {
                    ReconstructionDemo.Instance.TrimDebris(0.35f);
                    if (ReconstructionDemo.Instance.SurfaceBlood != null)
                    {
                        ReconstructionDemo.Instance.SurfaceBlood.TrimDry(1500);
                    }
                }
            }
            else if (aliveRanked.Count >= 120 && Time.unscaledTime >= nextCrowdTrimAt)
            {
                // Massive battle (100v100) proactive maintenance trim even when RamLimitMb is generous
                nextCrowdTrimAt = Time.unscaledTime + 6.0f;
                if (ShotEffects.Instance != null) ShotEffects.Instance.Trim(0.35f);
                if (CasingSystem.Instance != null) CasingSystem.Instance.Trim(0.55f);
                if (ReconstructionDemo.Instance != null)
                {
                    ReconstructionDemo.Instance.TrimDebris(0.55f);
                    if (ReconstructionDemo.Instance.SurfaceBlood != null)
                    {
                        ReconstructionDemo.Instance.SurfaceBlood.TrimDry(1000);
                    }
                }
            }
        }

        /// <summary>
        /// Large-scale PhysX LOD, AI Distance LOD, and Active Physical Object Budget enforcement.
        /// Scales cleanly from 10v10 up to 100v100 while preserving full fidelity near the player!
        /// </summary>
        public void UpdatePhysicsAndAiLod()
        {
            ReconstructionDemo demo = ReconstructionDemo.Instance;
            if (demo == null || demo.Targets == null) return;

            Camera main = (BattleDirector.Instance != null && BattleDirector.Instance.View != null)
                ? BattleDirector.Instance.View
                : ModCameraUtil.GetActiveCamera();
            Vector3 camPos = main != null ? main.transform.position : Vector3.zero;
            CombatBrain possessed = BattleDirector.Instance != null ? BattleDirector.Instance.Possessed : null;

            aliveRanked.Clear();
            deadRanked.Clear();
            int nearCqbAlive = 0;
            var targets = demo.Targets;
            for (int i = 0; i < targets.Count; i++)
            {
                ArenaTarget t = targets[i];
                if (t == null || t.Body == null) continue;
                float dist = Vector3.Distance(t.transform.position, camPos);
                if (t.Body.Dead)
                {
                    deadRanked.Add(new RankedTarget { Target = t, Distance = dist });
                }
                else
                {
                    aliveRanked.Add(new RankedTarget { Target = t, Distance = dist });
                    if (dist <= 24f) nearCqbAlive++;
                }
            }

            aliveRanked.Sort(CompareByDistance);
            deadRanked.Sort(CompareByDistance);

            int solverPreset = ModConfig.RagdollSolverPreset.Value;
            int aiThrottle = ModConfig.DistantAiThrottle.Value;
            bool lodEnabled = ModConfig.EnablePhysicsAiLod.Value;
            int livingSolverCap = ComputeAdaptiveLivingSolverCap(nearCqbAlive, aliveRanked.Count, solverPreset, out int livingVelCap);
            bool forceReapplyPhysics = (solverPreset != lastAppliedSolverPreset || lodEnabled != lastAppliedLodEnabled || livingSolverCap != lastAppliedLivingSolverCap);

            ActiveObjectBudget budget = PhysicsAiLodModel.ComputeBudget(aliveRanked.Count, solverPreset, RamPressure01);
            if (PerformanceGovernorSystem.Instance != null)
            {
                budget.MaxPathsPerFrame = PerformanceGovernorSystem.Instance.GetAdaptivePathBudget(budget.MaxPathsPerFrame);
            }
            if (ModConfig.MaxActiveRagdolls.Value > 0)
                budget.MaxActiveRagdolls = ModConfig.MaxActiveRagdolls.Value;
            if (ModConfig.MaxActiveCorpses.Value > 0)
                budget.MaxTotalCorpses = ModConfig.MaxActiveCorpses.Value;
            if (ModConfig.CorpseTangibleDurationSec != null)
                budget.CorpseStaticAfterSec = ModConfig.CorpseTangibleDurationSec.Value;
            CurrentBudget = budget;

            TacticalCombatManager tac = TacticalCombatManager.Instance;
            int activeDynCount = 0;

            // 1. Living soldiers PhysX & AI LOD
            for (int rank = 0; rank < aliveRanked.Count; rank++)
            {
                ArenaTarget t = aliveRanked[rank].Target;
                float dist = aliveRanked[rank].Distance;
                bool isPlayer = possessed != null && t.Brain == possessed;
                bool inCombat = t.Brain != null && (t.Brain.Current == CombatBrain.Mode.Fight || t.Brain.EnemyVisible);

                LodAssignment lod = lodEnabled
                    ? PhysicsAiLodModel.EvaluateSoldier(dist, rank, aliveRanked.Count, isPlayer, false, 0f, inCombat, solverPreset, aiThrottle, in budget)
                    : new LodAssignment
                    {
                        Tier = PhysicsLodTier.NearFull,
                        SolverIterations = solverPreset == 0 ? 48 : 24,
                        SolverVelocityIterations = solverPreset == 0 ? 12 : 6,
                        EnableInterpolation = true,
                        SleepThreshold = 0.005f,
                        AiTickDivisor = 1
                    };

                SoldierTacticalState st = (tac != null && t.Brain != null) ? tac.GetState(t.Brain) : null;
                if (st != null)
                {
                    if (lodEnabled && !isPlayer && !forceReapplyPhysics && st.Lod.SolverIterations > 0)
                    {
                        float crowdTighten = aliveRanked.Count >= 140 ? 0.55f : (aliveRanked.Count >= 70 ? 0.72f : 1.0f);
                        PhysicsLodTier stabilizedTier = PhysicsAiLodModel.ApplyTierHysteresis(
                            st.Lod.Tier, lod.Tier, dist, 24f * crowdTighten, 58f * crowdTighten, 110f * crowdTighten);
                        if (stabilizedTier != lod.Tier && stabilizedTier == st.Lod.Tier)
                        {
                            lod = st.Lod;
                        }
                    }
                    st.Lod = lod;
                }

                if (!t.Frozen && !t.Static)
                {
                    if (lod.Tier <= PhysicsLodTier.MidReduced) activeDynCount++;
                    ApplyPartPhysicsLod(t, st, in lod, budget.DisableWoundDecals, forceReapplyPhysics, livingSolverCap, livingVelCap, isPlayer);
                }

                // Keep physical AnatomyLayer trigger colliders active on the closest <=24 living soldiers;
                // distant soldiers use zero-cost analytical AnatomyModel fallback to protect 50v50 / 100v100 FPS!
                if (t.Body != null)
                {
                    bool wantRig = !t.Frozen && !t.Static && rank < AnatomyHitboxRig.MaxActiveAnatomyRigs && lod.Tier < PhysicsLodTier.UltraFarMinimal;
                    AnatomyHitboxRig.SetActiveOn(t.Body, t, wantRig);
                }
            }

            // 2. Dead corpses: NEVER freeze/static until fully fallen & settled on the ground!
            //    Eliminates duplicate raycasts by reusing upright result & caching verified-flat kinematic corpses.
            int keptCorpses = 0;
            for (int rank = 0; rank < deadRanked.Count; rank++)
            {
                ArenaTarget t = deadRanked[rank].Target;
                float dist = deadRanked[rank].Distance;
                bool isPlayerCorpse = possessed != null && t.Brain == possessed;

                if (!isPlayerCorpse)
                {
                    int targetId = t.GetInstanceID();

                    if (t.Frozen || t.Static)
                    {
                        bool alreadyFlat = verifiedFlatCorpses.Contains(targetId);
                        if (!alreadyFlat)
                        {
                            if (IsCorpseStuckUpright(t))
                            {
                                if (t.Static) t.Unstatic();
                                if (t.Frozen) t.Unfreeze();
                                appliedCorpseLod.Remove(targetId);
                                if (t.DeadFor >= 0.8f)
                                {
                                    NudgeStuckUprightCorpse(t);
                                }
                            }
                            else
                            {
                                verifiedFlatCorpses.Add(targetId);
                                alreadyFlat = true;
                            }
                        }

                        // Settled Frozen corpse upgrades to StaticCorpse after CorpseStaticAfterSec everywhere (including <16m / <8m).
                        if (alreadyFlat && lodEnabled && !t.Static)
                        {
                            LodAssignment lod = PhysicsAiLodModel.EvaluateSoldier(
                                dist, rank, aliveRanked.Count, false, true, t.DeadFor, true, false, solverPreset, aiThrottle, in budget);
                            if (lod.Tier == PhysicsLodTier.StaticCorpse)
                            {
                                t.MakeStatic();
                            }
                        }
                    }
                    else
                    {
                        verifiedFlatCorpses.Remove(targetId);
                        bool upright = IsCorpseStuckUpright(t);
                        if (upright && t.DeadFor >= 0.8f)
                        {
                            NudgeStuckUprightCorpse(t);
                        }

                        if (lodEnabled)
                        {
                            bool settled = !upright && IsCorpseVelocitiesSettled(t);
                            LodAssignment lod = PhysicsAiLodModel.EvaluateSoldier(
                                dist, rank, aliveRanked.Count, false, true, t.DeadFor, settled, false, solverPreset, aiThrottle, in budget);

                            if (lod.Tier == PhysicsLodTier.StaticCorpse && settled)
                            {
                                t.MakeStatic();
                                verifiedFlatCorpses.Add(targetId);
                                appliedCorpseLod.Remove(targetId);
                            }
                            else if (lod.Tier == PhysicsLodTier.FrozenCorpse && settled)
                            {
                                t.Freeze();
                                verifiedFlatCorpses.Add(targetId);
                                appliedCorpseLod.Remove(targetId);
                            }
                            else
                            {
                                ApplyCorpsePhysicsLod(t, targetId, in lod, forceReapplyPhysics);
                            }
                        }
                    }
                }

                keptCorpses++;
            }

            // Trim excess farthest corpses in large battles (total >= 40 so late-battle attrition doesn't halt cleanup!)
            // Cap destroys per sweep to prevent single-frame PhysX/GC hitches.
            if (lodEnabled && deadRanked.Count > budget.MaxTotalCorpses && (aliveRanked.Count + deadRanked.Count >= 40 || RamPressure01 > 0.5f))
            {
                int maxDestroyThisSweep = RamPressure01 > 0.85f ? 12 : 6;
                int toRemove = Mathf.Min(deadRanked.Count - budget.MaxTotalCorpses, maxDestroyThisSweep);
                for (int i = deadRanked.Count - 1; i >= 0 && toRemove > 0; i--)
                {
                    ArenaTarget t = deadRanked[i].Target;
                    if (t == null || (possessed != null && t.Brain == possessed)) continue;
                    if (t.DeadFor < 6f) continue;

                    int id = t.GetInstanceID();
                    verifiedFlatCorpses.Remove(id);
                    appliedCorpseLod.Remove(id);

                    if (t.Brain != null) CombatBrain.All.Remove(t.Brain);
                    demo.Unregister(t);
                    Destroy(t.gameObject);
                    toRemove--;
                    keptCorpses--;
                }
            }

            lastAppliedSolverPreset = solverPreset;
            lastAppliedLodEnabled = lodEnabled;
            lastAppliedLivingSolverCap = livingSolverCap;
            ActiveDynamicRagdolls = activeDynCount;
            ActiveCorpsesCount = keptCorpses;

            // Adaptive PhysX tick rate for massive battles (50v50 / 100v100) to slash main-thread PhysX cost!
            if (lodEnabled && !GameMenu.Blocking && Time.timeScale >= 0.95f)
            {
                int desiredHz = Mathf.Clamp(ModConfig.PhysicsTickHz.Value, 30, 60);
                if (aliveRanked.Count >= 140) desiredHz = Mathf.Min(desiredHz, 30);
                else if (aliveRanked.Count >= 70) desiredHz = Mathf.Min(desiredHz, 36);
                float targetFixed = 1f / desiredHz;
                if (Mathf.Abs(Time.fixedDeltaTime - targetFixed) > 0.0005f)
                {
                    Time.fixedDeltaTime = targetFixed;
                }
            }
        }

        /// <summary>
        /// Checks whether a dead soldier's ragdoll is stuck standing/kneeling upright instead of lying on the ground.
        /// </summary>
        public static bool IsCorpseStuckUpright(ArenaTarget t)
        {
            if (t == null || t.Body == null || !t.Body.Dead) return false;
            HitZone chest = t.Body.Chest;
            HitZone pelvis = t.Body.Pelvis;
            if (chest == null || chest.Body == null || pelvis == null || pelvis.Body == null) return false;

            float minFootY = pelvis.Body.position.y - 0.85f;
            if (t.Body.Feet != null)
            {
                float best = float.MaxValue;
                for (int i = 0; i < t.Body.Feet.Length; i++)
                {
                    if (t.Body.Feet[i] != null && t.Body.Feet[i].Body != null)
                        best = Mathf.Min(best, t.Body.Feet[i].Body.position.y);
                }
                if (best < float.MaxValue) minFootY = best;
            }

            float chestHeightAboveFeet = chest.Body.position.y - minFootY;
            if (chestHeightAboveFeet > 0.62f)
                return true;

            // Also check height directly above supporting geometry/floor
            Vector3 cPos = chest.Body.position;
            if (Physics.Raycast(cPos + Vector3.up * 0.1f, Vector3.down, out RaycastHit hit, 3.0f, ~((1 << 8) | (1 << 2)), QueryTriggerInteraction.Ignore))
            {
                if (cPos.y - hit.point.y > 0.62f)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Returns true ONLY when a dead body has been dead >= 3.5s, is nearly motionless, and is actually lying on the ground
        /// (never upright, kneeling, or mid-fall!).
        /// </summary>
        public static bool IsCorpseSettledOnGround(ArenaTarget t)
        {
            if (t == null || t.Body == null || !t.Body.Dead) return false;
            if (t.DeadFor < 3.5f) return false;
            if (IsCorpseStuckUpright(t)) return false;
            return IsCorpseVelocitiesSettled(t);
        }

        private static bool IsCorpseVelocitiesSettled(ArenaTarget t)
        {
            if (t == null || t.Body == null || !t.Body.Dead) return false;
            if (t.DeadFor < 3.5f) return false;

            HitZone chest = t.Body.Chest;
            HitZone pelvis = t.Body.Pelvis;
            HitZone head = t.Body.Head;
            if (chest == null || chest.Body == null || pelvis == null || pelvis.Body == null) return false;

            // If still falling or moving, do NOT freeze yet
            if (!chest.Body.isKinematic)
            {
                if (chest.Body.velocity.sqrMagnitude > 0.04f || chest.Body.angularVelocity.sqrMagnitude > 0.30f)
                    return false;
            }
            if (!pelvis.Body.isKinematic)
            {
                if (pelvis.Body.velocity.sqrMagnitude > 0.04f || pelvis.Body.angularVelocity.sqrMagnitude > 0.30f)
                    return false;
            }
            if (head != null && head.Body != null && !head.Body.isKinematic)
            {
                if (head.Body.velocity.sqrMagnitude > 0.06f)
                    return false;
            }

            return true;
        }

        /// <summary>
        /// Gently releases residual joint stiffness and nudges a dead ragdoll that got caught upright/kneeling
        /// so gravity cleanly collapses it onto the floor.
        /// </summary>
        public static void NudgeStuckUprightCorpse(ArenaTarget t)
        {
            if (t == null || t.Body == null || !t.Body.Dead) return;
            t.Body.Kill();
            var parts = t.Body.Parts;
            for (int i = 0; i < parts.Count; i++)
            {
                HitZone hz = parts[i];
                if (hz != null && hz.Body != null && !hz.Body.isKinematic)
                {
                    hz.Body.WakeUp();
                }
            }
            HitZone chest = t.Body.Chest;
            HitZone pelvis = t.Body.Pelvis;
            if (chest != null && chest.Body != null && !chest.Body.isKinematic)
            {
                Vector3 fwd = chest.transform.forward;
                fwd.y = 0f;
                if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
                chest.Body.AddForce((-fwd.normalized * 1.8f + Vector3.down * 2.2f), ForceMode.VelocityChange);
            }
            if (pelvis != null && pelvis.Body != null && !pelvis.Body.isKinematic)
            {
                pelvis.Body.AddForce(Vector3.down * 1.4f, ForceMode.VelocityChange);
            }
        }

        private void ApplyCorpsePhysicsLod(ArenaTarget t, int targetId, in LodAssignment lod, bool forceReapply)
        {
            if (!forceReapply && appliedCorpseLod.TryGetValue(targetId, out PhysicsLodTier prev) && prev == lod.Tier)
            {
                return;
            }
            ApplyPartPhysicsLod(t, null, in lod, disableWoundDecals: true, forceReapplyPhysics: true);
            appliedCorpseLod[targetId] = lod.Tier;
        }

        private static int ComputeAdaptiveLivingSolverCap(int nearCqbAlive, int totalAlive, int solverPreset, out int velocityCap)
        {
            velocityCap = 0;
            PerformanceGovernorSystem gov = PerformanceGovernorSystem.Instance;
            GovernorTier tier = gov != null ? gov.CurrentDecision.Tier : GovernorTier.Balanced;
            bool framePressure = gov != null && (gov.EmaFrameMs >= 26f || (gov.LastFrameMs >= 50f && gov.EmaFrameMs >= 20f));

            int cap = 0;
            int velFloor = RagdollPhysicsModel.MinLivingSolverVelocityIterations;
            if (solverPreset == 0)
            {
                // Preserve Vanilla unless governor signals real pressure or heavy CQB crowd.
                if (tier == GovernorTier.EmergencyLow)
                    cap = RagdollPhysicsModel.MinLivingSolverIterations;
                else if (tier == GovernorTier.Performance || framePressure)
                    cap = (nearCqbAlive >= 6 || totalAlive >= 20) ? RagdollPhysicsModel.MinLivingSolverIterations : 24;
                else if (nearCqbAlive >= 8)
                    cap = 24;
            }
            else
            {
                if (tier == GovernorTier.EmergencyLow)
                    cap = RagdollPhysicsModel.MinLivingSolverIterations;
                else if (tier == GovernorTier.Performance || framePressure)
                    cap = (nearCqbAlive >= 4 || totalAlive >= 16) ? RagdollPhysicsModel.MinLivingSolverIterations : 22;
                else if (totalAlive > 28)
                    cap = RagdollPhysicsModel.MinLivingSolverIterations;
                else if (nearCqbAlive >= 5 || totalAlive >= 10)
                    cap = 24;
            }

            if (cap > 0)
            {
                if (cap < RagdollPhysicsModel.MinLivingSolverIterations)
                    cap = RagdollPhysicsModel.MinLivingSolverIterations;
                velocityCap = cap >= 24 ? Math.Max(6, velFloor) : velFloor;
            }
            return cap;
        }

        private static void ApplyPartPhysicsLod(ArenaTarget t, SoldierTacticalState st, in LodAssignment lod, bool disableWoundDecals, bool forceReapplyPhysics, int livingSolverCap = 0, int livingVelCap = 0, bool isPlayer = false)
        {
            if (t.Body == null || t.Body.Parts == null) return;
            bool skipPhysics = !forceReapplyPhysics && st != null && st.AppliedLodTier == lod.Tier;
            bool skipDecals = !disableWoundDecals || (st != null && st.AppliedWoundDecalsDisabled);
            if (skipPhysics && skipDecals) return;

            if (!skipPhysics)
            {
                var parts = t.Body.Parts;
                RigidbodyInterpolation interp = lod.EnableInterpolation ? RigidbodyInterpolation.Interpolate : RigidbodyInterpolation.None;

                for (int i = 0; i < parts.Count; i++)
                {
                    HitZone hz = parts[i];
                    if (hz == null || hz.Body == null) continue;
                    Rigidbody rb = hz.Body;
                    if (rb.isKinematic) continue;
                    bool keepLivingStable = !t.Body.Dead && ModConfig.EnableRagdollPhysicsOverhaul != null && ModConfig.EnableRagdollPhysicsOverhaul.Value;
                    int targetSolverIter = keepLivingStable
                        ? Mathf.Max(lod.SolverIterations, RagdollPhysicsModel.MinLivingSolverIterations)
                        : lod.SolverIterations;
                    int targetVelIter = keepLivingStable
                        ? Mathf.Max(lod.SolverVelocityIterations, RagdollPhysicsModel.MinLivingSolverVelocityIterations)
                        : lod.SolverVelocityIterations;
                    if (!t.Body.Dead && !isPlayer && livingSolverCap > 0)
                    {
                        int safeFloor = keepLivingStable ? RagdollPhysicsModel.MinLivingSolverIterations : 1;
                        int cappedIter = Mathf.Max(safeFloor, livingSolverCap);
                        if (targetSolverIter > cappedIter) targetSolverIter = cappedIter;
                        int safeVelFloor = keepLivingStable ? RagdollPhysicsModel.MinLivingSolverVelocityIterations : 1;
                        int cappedVel = livingVelCap > 0 ? Mathf.Max(safeVelFloor, livingVelCap) : targetVelIter;
                        if (targetVelIter > cappedVel) targetVelIter = cappedVel;
                    }
                    rb.solverIterations = targetSolverIter;
                    rb.solverVelocityIterations = targetVelIter;
                    rb.interpolation = interp;
                    rb.sleepThreshold = lod.SleepThreshold;
                    if (lod.Tier >= PhysicsLodTier.FarSimplified)
                    {
                        rb.collisionDetectionMode = CollisionDetectionMode.Discrete;
                    }
                }
                if (st != null) st.AppliedLodTier = lod.Tier;

                // Always disable child AnatomyLayer trigger colliders on dead corpses
                if (t.Body.Dead)
                {
                    AnatomyHitboxRig.SetActiveOn(t.Body, t, false);
                }
            }

            if (!skipDecals)
            {
                WoundBleeding wb = TacticalReflectionCache.TargetBleedingRef != null
                    ? TacticalReflectionCache.TargetBleedingRef(t)
                    : t.GetComponent<WoundBleeding>();
                if (wb != null && wb.DrawWoundDecals)
                {
                    wb.DrawWoundDecals = false;
                }
                if (st != null) st.AppliedWoundDecalsDisabled = true;
            }
        }
    }
}
