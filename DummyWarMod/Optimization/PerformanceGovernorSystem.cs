using System;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using DummyWarMod.TestLab;
using UnityEngine;

namespace DummyWarMod.Optimization
{
    /// <summary>
    /// Runtime system for Pillar E (#41-#48, #50):
    /// Adaptive FPS Governor (i3-1315U / Intel UHD / 8 GB RAM), 8 GB RAM Guard,
    /// Distance Physics Sleep for distant ragdolls, and Compact Perf HUD ([F7]).
    /// </summary>
    public sealed class PerformanceGovernorSystem : MonoBehaviour
    {
        public static PerformanceGovernorSystem Instance { get; private set; }

        public GovernorDecision CurrentDecision { get; private set; }
        public float EmaFps { get; private set; } = 60f;
        public float EmaFrameMs { get; private set; } = 16.6f;
        public float LastFrameMs { get; private set; } = 16.6f;
        public int AdaptivePathBudget { get; private set; } = 8;
        public bool ShowPerfHud { get; set; }

        public int GetAdaptivePathBudget(int baseMaxPathsPerFrame)
        {
            return PerformanceGovernorModel.EvaluateSpikeAdaptivePathBudget(
                baseMaxPathsPerFrame, LastFrameMs, EmaFps, CurrentDecision.Tier);
        }

        private float nextGovEvalTime;
        private float nextSleepPassTime;
        private float ramCleanupCooldown;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            CurrentDecision = new GovernorDecision
            {
                Tier = GovernorTier.Balanced,
                ScanRateMultiplier = 1f,
                ShadowDistanceMeters = 55f,
                TriggerRamCleanup = false,
                CorpseSleepDistMeters = PerformanceGovernorModel.DefaultCorpseSleepDist
            };
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            float dt = ModCameraUtil.SafeClampDt(Time.unscaledDeltaTime);
            if (dt > 0.0001f)
            {
                float instantMs = dt * 1000f;
                LastFrameMs = (float.IsNaN(instantMs) || float.IsInfinity(instantMs)) ? 16.6f : instantMs;
                float fps = PerformanceGovernorModel.StepEmaFps(EmaFps, 1f / dt);
                EmaFps = (float.IsNaN(fps) || float.IsInfinity(fps)) ? 60f : fps;
                float ems = PerformanceGovernorModel.StepEmaFrameMs(EmaFrameMs, LastFrameMs);
                EmaFrameMs = (float.IsNaN(ems) || float.IsInfinity(ems)) ? 16.6f : ems;
                AdaptivePathBudget = PerformanceGovernorModel.EvaluateSpikeAdaptivePathBudget(
                    8, LastFrameMs, EmaFps, CurrentDecision.Tier);
            }
            if (ramCleanupCooldown > 0f) ramCleanupCooldown = Mathf.Max(0f, ramCleanupCooldown - dt);

            if (!TestLabConfig.IsHeadless && !GameMenu.Blocking && !UI.ModUI.IsAnyWindowOpen && !SandboxEditor.Typing && Input.GetKeyDown(KeyCode.F7))
            {
                ShowPerfHud = !ShowPerfHud;
            }

            float now = Time.unscaledTime;
            if (now >= nextGovEvalTime)
            {
                nextGovEvalTime = now + 2.0f;
                float memMb = GC.GetTotalMemory(false) / (1024f * 1024f);
                CurrentDecision = PerformanceGovernorModel.Evaluate(EmaFps, memMb, CurrentDecision.Tier, ramCleanupCooldown);

                if (!TestLabConfig.IsHeadless)
                {
                    bool shadowsOff = ModConfig.ShadowMode != null && ModConfig.ShadowMode.Value == 0;
                    QualitySettings.shadowDistance = shadowsOff ? 0f : CurrentDecision.ShadowDistanceMeters;
                }

                if (CurrentDecision.TriggerRamCleanup)
                {
                    ramCleanupCooldown = 45f;
                    BattlefieldCleanupSystem.CleanupBattlefield(false, true, false, false);
                    GC.Collect(0, GCCollectionMode.Optimized);
                }
            }

            if (now >= nextSleepPassTime)
            {
                nextSleepPassTime = now + 3.0f;
                SleepDistantRagdolls();
            }
        }

        private void SleepDistantRagdolls()
        {
            Camera cam = ModCameraUtil.GetActiveCamera();
            if (cam == null) return;
            Vector3 cp = cam.transform.position;
            float maxDistSq = CurrentDecision.CorpseSleepDistMeters * CurrentDecision.CorpseSleepDistMeters;
            if (float.IsNaN(maxDistSq) || float.IsInfinity(maxDistSq) || maxDistSq <= 0f) return;
            var brains = CombatBrain.All;
            for (int i = 0; i < brains.Count; i++)
            {
                CombatBrain b = brains[i];
                if (b == null || b.Alive || b.Body == null || b.Body.Body == null || b.Body.Body.Pelvis == null || b.Body.Body.Pelvis.Body == null) continue;
                Rigidbody prb = b.Body.Body.Pelvis.Body;
                if ((prb.position - cp).sqrMagnitude > maxDistSq)
                {
                    if (!prb.IsSleeping()) prb.Sleep();
                }
            }
        }

        private string cachedPerfLine = string.Empty;
        private string cachedRustLabel;
        private float nextPerfLineAt;

        private void OnGUI()
        {
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            if (TestLabConfig.IsHeadless || !ShowPerfHud || GameMenu.Blocking || UI.ModUI.IsAnyWindowOpen || UI.OperatorLoadoutUI.IsOpen) return;

            float now = Time.unscaledTime;
            if (now >= nextPerfLineAt || string.IsNullOrEmpty(cachedPerfLine))
            {
                nextPerfLineAt = now + 0.25f;
                int bots = CombatBrain.All.Count;
                int vehs = TacticalVehicleSystem.Instance != null ? TacticalVehicleSystem.Instance.Vehicles.Count : 0;
                int equip = TacticalEquipmentSystem.Instance != null ? TacticalEquipmentSystem.Instance.ActiveItemCount : 0;
                float memMb = GC.GetTotalMemory(false) / (1024f * 1024f);
                if (cachedRustLabel == null)
                    cachedRustLabel = NativeRustBridge.IsAvailable ? $"Rust v{NativeRustBridge.NativeVersion}" : "C#";
                cachedPerfLine = $"PERF F7 · FPS {EmaFps:0.0} ({EmaFrameMs:0.0}ms) · Path {AdaptivePathBudget} · Tier {CurrentDecision.Tier} · Heap {memMb:0}MB · Bots {bots} Veh {vehs} Eq {equip} · {cachedRustLabel}";
            }

            UI.TacticalTheme.DrawHudChip(
                new Rect(16f, 34f, 590f, 24f),
                cachedPerfLine,
                UI.TacticalTheme.AccentPositive,
                UI.TacticalTheme.AccentPositive,
                TextAnchor.MiddleLeft,
                11);
        }
    }
}
