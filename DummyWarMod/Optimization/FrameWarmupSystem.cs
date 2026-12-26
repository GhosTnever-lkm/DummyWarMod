using System;
using System.Collections;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using DummyWarMod.Tactics.TerminalBallistics;
using DummyWarMod.TestLab;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Optimization
{
    /// <summary>
    /// Multi-frame post-load asset and object-pool prewarming controller.
    /// Spreads heavy procedural texture/material/mesh/pool creation across several frames
    /// immediately after scene load so the first shots, blood splatters, and smoke clouds
    /// execute with smooth frame times on Intel UHD / 8 GB RAM hardware.
    /// </summary>
    public sealed class FrameWarmupSystem : MonoBehaviour
    {
        public static FrameWarmupSystem Instance { get; private set; }

        public bool IsWarmingUp { get; private set; }
        public int WarmupRunsCompleted { get; private set; }

        private int warmupGeneration;
        private Coroutine activeRoutine;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;
            SceneManager.sceneUnloaded += OnSceneUnloaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            CancelWarmup();
            if (Instance == this) Instance = null;
        }

        private void OnSceneUnloaded(Scene scene)
        {
            CancelWarmup();
        }

        public void CancelWarmup()
        {
            warmupGeneration++;
            if (activeRoutine != null)
            {
                StopCoroutine(activeRoutine);
                activeRoutine = null;
            }
            IsWarmingUp = false;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (TestLabConfig.IsHeadless || Application.isBatchMode) return;
            if (mode != LoadSceneMode.Single) return;
            string name = scene.name ?? "";
            if (string.Equals(name, "MainMenu", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "Menu", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            TriggerWarmup(expectedSoldiers: 24);
        }

        public void TriggerWarmup(int expectedSoldiers)
        {
            if (TestLabConfig.IsHeadless || Application.isBatchMode) return;
            int safeSoldiers = Mathf.Clamp(expectedSoldiers, 0, 200);
            CancelWarmup();
            activeRoutine = StartCoroutine(WarmupRoutine(warmupGeneration, safeSoldiers));
        }

        private IEnumerator WarmupRoutine(int gen, int expectedSoldiers)
        {
            IsWarmingUp = true;
            // Let the first scene frame settle cleanly before allocating pool chunks
            yield return null;
            if (gen != warmupGeneration) yield break;

            int preset = ModConfig.RagdollSolverPreset != null ? ModConfig.RagdollSolverPreset.Value : 1;
            FrameWarmupPlan plan = FrameWarmupModel.ComputePlan(preset, expectedSoldiers, isHeadless: false);

            // Step 1: Prewarm smoke procedural cloud texture & material
            try
            {
                SmokeConcealmentSystem.Instance?.WarmupAssets();
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("FrameWarmup.SmokeAssets", ex);
            }
            yield return null;
            if (gen != warmupGeneration) yield break;

            // Step 1b: Prewarm 7-layer dismemberment stump textures, materials & meshes so the first explosion never spikes!
            try
            {
                BlastDismembermentPatches.WarmupAssets();
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("FrameWarmup.DismembermentAssets", ex);
            }
            yield return null;
            if (gen != warmupGeneration) yield break;

            // Step 1c: Prewarm BattlefieldVfxSystem (GPU-instanced scorch craters, rain rings, 2 pooled flash lights) & FireSpreadSystem!
            try
            {
                BattlefieldVfxSystem.Instance?.WarmupAssets();
                FireSpreadSystem.Instance?.WarmupAssets();
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("FrameWarmup.BattlefieldVfxAssets", ex);
            }
            yield return null;
            if (gen != warmupGeneration) yield break;

            // Step 1d: Prewarm PBR arena textures & normal maps if a custom arena is active
            try
            {
                AtmosphericVisualsSystem.Instance?.WarmupAssets();
                DummyWarMod.Weapons.FirstPersonWeaponVisualsSystem.Instance?.WarmupAssets();
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("FrameWarmup.GraphicsOverhaulAirWeapon", ex);
            }
            yield return null;
            if (gen != warmupGeneration) yield break;
            try
            {
                DummyWarMod.Audio.CombatImmersionSystem.Instance?.WarmupVisualAssets();
                NightVisionSystem.Instance?.WarmupVisualAssets();
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("FrameWarmup.GraphicsOverhaulVisorNvg", ex);
            }
            yield return null;
            if (gen != warmupGeneration) yield break;

            // PBR arena textures follow the bounded graphics-overhaul warmup chunks.
            try
            {
                if (DummyWarMod.Maps.TestRoomBuilder.IsTestRoomActive)
                {
                    DummyWarMod.Maps.TestRoomBuilder.Instance?.WarmupMaterialsStep();
                }
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("FrameWarmup.PbrArenaAssets", ex);
            }
            yield return null;
            if (gen != warmupGeneration) yield break;

            // Step 2..N: Prewarm WallBloodDecalPool textures/materials/meshes and inactive pooled GameObjects in small chunks
            int safetyFrames = 0;
            while (safetyFrames < 16)
            {
                safetyFrames++;
                WallBloodDecalPool bloodPool = WallBloodDecalPool.Instance;
                if (bloodPool == null) break;

                bool done = true;
                try
                {
                    done = bloodPool.StepWarmupChunk(
                        plan.PrewarmDecals,
                        plan.PrewarmDrips,
                        plan.PrewarmDeathPools,
                        plan.PrewarmFootprints,
                        plan.DecalsPerFrame,
                        plan.DripsPerFrame,
                        plan.DeathPoolsPerFrame,
                        plan.FootprintsPerFrame);
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught("FrameWarmup.BloodPoolChunk", ex);
                    break;
                }

                if (done) break;
                yield return null;
                if (gen != warmupGeneration) yield break;
            }

            if (gen == warmupGeneration)
            {
                IsWarmingUp = false;
                activeRoutine = null;
                WarmupRunsCompleted++;
                Plugin.Log?.LogInfo($"[Warmup] Pools prewarmed in {safetyFrames + 1} frames (decals={plan.PrewarmDecals}, drips={plan.PrewarmDrips}, pools={plan.PrewarmDeathPools}, prints={plan.PrewarmFootprints}).");
            }
        }
    }
}
