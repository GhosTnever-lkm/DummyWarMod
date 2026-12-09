using System;
using System.Collections.Generic;
using System.Diagnostics;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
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

        private float nextSolverSweep;
        private float nextSceneSweep;
        private float nextRamSweep;
        private float smoothDt = 1f / 60f;
        private float lastApplyTime = -10f;

        private readonly List<MeshRenderer> cachedFoliage = new List<MeshRenderer>();
        private readonly List<Light> cachedDynamicLights = new List<Light>();
        private readonly List<Behaviour> cachedDecorBehaviours = new List<Behaviour>();
        private readonly List<ParticleSystem> cachedDecorParticles = new List<ParticleSystem>();
        private readonly List<RankedTarget> aliveRanked = new List<RankedTarget>(256);
        private readonly List<RankedTarget> deadRanked = new List<RankedTarget>(128);
        private bool sceneScanned;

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
            cachedFoliage.Clear();
            cachedDynamicLights.Clear();
            cachedDecorBehaviours.Clear();
            cachedDecorParticles.Clear();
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
            QualitySettings.pixelLightCount = ModConfig.DisableDynamicLights.Value ? 0 : (ModConfig.ShadowMode.Value == 0 ? 1 : 2);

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

            // 4. Physics Tick Rate (only adjust at normal 1x timescale when not paused)
            if (Mathf.Abs(Time.timeScale - 1f) < 0.02f && !GameMenu.Blocking)
            {
                int hz = Mathf.Clamp(ModConfig.PhysicsTickHz.Value, 30, 60);
                Time.fixedDeltaTime = 1f / hz;
            }

            // 5. Fast corpse settings
            if (ModConfig.FastCorpseCleanup.Value)
            {
                GameSettings.CorpseOptimize = true;
                if (GameSettings.CorpseStaticAfter > 10f || GameSettings.CorpseStaticAfter <= 0f)
                    GameSettings.CorpseStaticAfter = 8f;
                if (GameSettings.FreezeBodiesAfter > 20f || GameSettings.FreezeBodiesAfter <= 0f)
                    GameSettings.FreezeBodiesAfter = 15f;
                if (GameSettings.CorpseLimit == 0 || GameSettings.CorpseLimit > 10)
                    GameSettings.CorpseLimit = 8;
            }

            if (sceneScanned)
            {
                ApplySceneToggles();
            }

            UpdatePhysicsAndAiLod();
        }

        private void ApplyLightShadows()
        {
            int sm = ModConfig.ShadowMode.Value;
            if (sm < 0 || sm > 2) return;
            LightShadows ls = sm == 0 ? LightShadows.None : (sm == 1 ? LightShadows.Hard : LightShadows.Soft);
            if (RenderSettings.sun != null) RenderSettings.sun.shadows = ls;
            Light[] lights = FindObjectsByType<Light>(FindObjectsSortMode.None);
            for (int i = 0; i < lights.Length; i++)
            {
                if (lights[i] != null && lights[i].type == LightType.Directional)
                {
                    lights[i].shadows = ls;
                }
            }
        }

        private void ApplyCameraSettings()
        {
            float farClip = MapOptModel.RecommendedFarClip(ModConfig.MapOptimizationLevel.Value, ModConfig.FarClipPlane.Value);
            Camera main = (BattleDirector.Instance != null && BattleDirector.Instance.View != null)
                ? BattleDirector.Instance.View
                : Camera.main;

            if (main != null)
            {
                if (farClip >= 150f) main.farClipPlane = farClip;
                main.allowMSAA = ModConfig.MsaaLevel.Value > 0;
                if (ModConfig.UltraLookMode.Value == 2)
                {
                    UltraLook ul = main.GetComponent<UltraLook>();
                    if (ul != null && ul.enabled) ul.enabled = false;
                }
            }
        }

        private void ScanSceneObjects()
        {
            sceneScanned = true;
            cachedFoliage.Clear();
            cachedDynamicLights.Clear();
            cachedDecorBehaviours.Clear();
            cachedDecorParticles.Clear();

            MeshRenderer[] renderers = FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None);
            foreach (MeshRenderer r in renderers)
            {
                if (r == null) continue;
                string n = r.name;
                if (n.StartsWith("Dry grass") || n.StartsWith("Dry weeds") || n.StartsWith("Dead leaves")
                    || n.StartsWith("Grass") || n.StartsWith("Weeds") || n.StartsWith("Reeds"))
                {
                    r.shadowCastingMode = ShadowCastingMode.Off;
                    cachedFoliage.Add(r);
                }
            }

            Light[] lights = FindObjectsByType<Light>(FindObjectsSortMode.None);
            foreach (Light l in lights)
            {
                if (l == null) continue;
                if (l.type == LightType.Point && (l.GetComponent<Flicker>() != null || l.GetComponent<NearLamp>() != null))
                {
                    cachedDynamicLights.Add(l);
                }
                else if (l.type == LightType.Directional && ModConfig.ShadowMode.Value == 0)
                {
                    l.shadows = LightShadows.None;
                }
            }

            foreach (FlyingBird b in FindObjectsByType<FlyingBird>(FindObjectsSortMode.None))
                if (b != null) cachedDecorBehaviours.Add(b);
            foreach (RoomDust rd in FindObjectsByType<RoomDust>(FindObjectsSortMode.None))
                if (rd != null) cachedDecorBehaviours.Add(rd);
            foreach (DistantWar dw in FindObjectsByType<DistantWar>(FindObjectsSortMode.None))
                if (dw != null) cachedDecorBehaviours.Add(dw);

            foreach (ParticleSystem ps in FindObjectsByType<ParticleSystem>(FindObjectsSortMode.None))
            {
                if (ps == null) continue;
                if (ps.GetComponentInParent<ShotEffects>() != null) continue;
                if (ps.GetComponentInParent<RocketEffects>() != null) continue;
                if (ps.GetComponentInParent<SmokeScreen>() != null) continue;
                if (ps.name.Contains("Smoke") || ps.name.Contains("Ash") || ps.name.Contains("Dust") || ps.name.Contains("Plume"))
                {
                    cachedDecorParticles.Add(ps);
                }
            }

            ApplySceneToggles();
        }

        private void ApplySceneToggles()
        {
            bool hideGrass = ModConfig.HideGrassAndWeeds.Value;
            for (int i = cachedFoliage.Count - 1; i >= 0; i--)
            {
                MeshRenderer r = cachedFoliage[i];
                if (r == null) { cachedFoliage.RemoveAt(i); continue; }
                r.enabled = !hideGrass;
            }

            bool noDynLights = ModConfig.DisableDynamicLights.Value;
            for (int i = cachedDynamicLights.Count - 1; i >= 0; i--)
            {
                Light l = cachedDynamicLights[i];
                if (l == null) { cachedDynamicLights.RemoveAt(i); continue; }
                if (noDynLights) l.enabled = false;
            }

            bool noDecor = ModConfig.DisableDecorVfx.Value;
            for (int i = cachedDecorBehaviours.Count - 1; i >= 0; i--)
            {
                Behaviour b = cachedDecorBehaviours[i];
                if (b == null) { cachedDecorBehaviours.RemoveAt(i); continue; }
                b.enabled = !noDecor;
            }

            for (int i = cachedDecorParticles.Count - 1; i >= 0; i--)
            {
                ParticleSystem ps = cachedDecorParticles[i];
                if (ps == null) { cachedDecorParticles.RemoveAt(i); continue; }
                var em = ps.emission;
                var pr = ps.GetComponent<ParticleSystemRenderer>();
                bool disable = noDecor || ModConfig.MapOptimizationLevel.Value >= 1;
                em.enabled = !disable;
                if (disable)
                {
                    ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                    if (pr != null) pr.enabled = false;
                }
                else
                {
                    if (pr != null) pr.enabled = true;
                }
            }

            int sm = ModConfig.ShadowMode.Value;
            if (sm >= 0 && sm <= 2 && RenderSettings.sun != null)
            {
                RenderSettings.sun.shadows = sm == 0 ? LightShadows.None : (sm == 1 ? LightShadows.Hard : LightShadows.Soft);
            }
        }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;
            if (dt > 0f && dt < 0.5f)
            {
                smoothDt = Mathf.Lerp(smoothDt, dt, 1f - Mathf.Exp(-dt / 0.35f));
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
            }
        }

        private void SampleRamAndEnforceBudget()
        {
            CurrentRamMb = DummyWarMod.TestLab.NativeMetrics.GetWorkingSetMb();

            float limit = Mathf.Max(800f, ModConfig.RamLimitMb.Value);
            RamPressure01 = Mathf.Clamp01((CurrentRamMb - limit * 0.55f) / (limit * 0.45f));

            // If RAM exceeds 85% of budget, actively relieve debris, casings, and dry blood!
            if (CurrentRamMb >= limit * 0.85f)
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
                : Camera.main;
            Vector3 camPos = main != null ? main.transform.position : Vector3.zero;
            CombatBrain possessed = BattleDirector.Instance != null ? BattleDirector.Instance.Possessed : null;

            aliveRanked.Clear();
            deadRanked.Clear();
            var targets = demo.Targets;
            for (int i = 0; i < targets.Count; i++)
            {
                ArenaTarget t = targets[i];
                if (t == null || t.Body == null) continue;
                float dist = Vector3.Distance(t.transform.position, camPos);
                if (t.Body.Dead)
                    deadRanked.Add(new RankedTarget { Target = t, Distance = dist });
                else
                    aliveRanked.Add(new RankedTarget { Target = t, Distance = dist });
            }

            aliveRanked.Sort((a, b) => a.Distance.CompareTo(b.Distance));
            deadRanked.Sort((a, b) => a.Distance.CompareTo(b.Distance));

            int solverPreset = ModConfig.RagdollSolverPreset.Value;
            int aiThrottle = ModConfig.DistantAiThrottle.Value;
            bool lodEnabled = ModConfig.EnablePhysicsAiLod.Value;

            ActiveObjectBudget budget = PhysicsAiLodModel.ComputeBudget(aliveRanked.Count, solverPreset, RamPressure01);
            if (ModConfig.MaxActiveRagdolls.Value > 0)
                budget.MaxActiveRagdolls = ModConfig.MaxActiveRagdolls.Value;
            if (ModConfig.MaxActiveCorpses.Value > 0)
                budget.MaxTotalCorpses = ModConfig.MaxActiveCorpses.Value;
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
                    st.Lod = lod;
                }

                if (!t.Frozen && !t.Static)
                {
                    if (lod.Tier <= PhysicsLodTier.MidReduced) activeDynCount++;
                    ApplyPartPhysicsLod(t, st, in lod, budget.DisableWoundDecals);
                }
            }

            // 2. Dead corpses: NEVER freeze/static until fully fallen & settled on the ground!
            int keptCorpses = 0;
            for (int rank = 0; rank < deadRanked.Count; rank++)
            {
                ArenaTarget t = deadRanked[rank].Target;
                float dist = deadRanked[rank].Distance;
                bool isPlayerCorpse = possessed != null && t.Brain == possessed;

                if (!isPlayerCorpse)
                {
                    bool upright = IsCorpseStuckUpright(t);
                    if (upright && (t.Frozen || t.Static))
                    {
                        if (t.Static) t.Unstatic();
                        if (t.Frozen) t.Unfreeze();
                    }

                    if (upright && t.DeadFor >= 0.8f && !t.Frozen && !t.Static)
                    {
                        NudgeStuckUprightCorpse(t);
                    }

                    if (lodEnabled)
                    {
                        bool settled = IsCorpseSettledOnGround(t);
                        LodAssignment lod = PhysicsAiLodModel.EvaluateSoldier(
                            dist, rank, aliveRanked.Count, false, true, t.DeadFor, settled, false, solverPreset, aiThrottle, in budget);

                        if (lod.Tier == PhysicsLodTier.StaticCorpse && !t.Static && settled)
                        {
                            t.MakeStatic();
                        }
                        else if (lod.Tier == PhysicsLodTier.FrozenCorpse && !t.Frozen && !t.Static && settled)
                        {
                            t.Freeze();
                        }
                        else if (!t.Frozen && !t.Static)
                        {
                            ApplyPartPhysicsLod(t, null, in lod, true);
                        }
                    }
                }

                keptCorpses++;
            }

            // Trim excess farthest static corpses when over MaxTotalCorpses in big battles (>40 soldiers or high RAM)
            if (lodEnabled && deadRanked.Count > budget.MaxTotalCorpses && (aliveRanked.Count >= 36 || RamPressure01 > 0.5f))
            {
                int toRemove = deadRanked.Count - budget.MaxTotalCorpses;
                for (int i = deadRanked.Count - 1; i >= 0 && toRemove > 0; i--)
                {
                    ArenaTarget t = deadRanked[i].Target;
                    if (t == null || (possessed != null && t.Brain == possessed)) continue;
                    if (t.DeadFor < 6f) continue;

                    if (t.Brain != null) CombatBrain.All.Remove(t.Brain);
                    demo.Unregister(t);
                    Destroy(t.gameObject);
                    toRemove--;
                    keptCorpses--;
                }
            }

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

        private static void ApplyPartPhysicsLod(ArenaTarget t, SoldierTacticalState st, in LodAssignment lod, bool disableWoundDecals)
        {
            if (t.Body == null || t.Body.Parts == null) return;
            bool skipPhysics = st != null && st.AppliedLodTier == lod.Tier;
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
                    rb.solverIterations = lod.SolverIterations;
                    rb.solverVelocityIterations = lod.SolverVelocityIterations;
                    rb.interpolation = interp;
                    rb.sleepThreshold = lod.SleepThreshold;
                    if (lod.Tier >= PhysicsLodTier.FarSimplified)
                    {
                        rb.collisionDetectionMode = CollisionDetectionMode.Discrete;
                    }
                }
                if (st != null) st.AppliedLodTier = lod.Tier;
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
