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
        public bool ShowPerfHud { get; set; }

        private float nextGovEvalTime;
        private float nextSleepPassTime;
        private float ramCleanupCooldown;
        private GUIStyle perfStyle;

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
                EmaFps = PerformanceGovernorModel.StepEmaFps(EmaFps, 1f / dt);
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
                    QualitySettings.shadowDistance = CurrentDecision.ShadowDistanceMeters;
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
            if (TestLabConfig.IsHeadless || !ShowPerfHud || GameMenu.Blocking || UI.ModUI.IsAnyWindowOpen) return;
            if (perfStyle == null)
            {
                perfStyle = new GUIStyle(GUI.skin.label) { fontSize = 11, fontStyle = FontStyle.Bold };
                perfStyle.normal.textColor = new Color(0.58f, 0.96f, 0.72f);
            }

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
                cachedPerfLine = $"[PERF F7] FPS: {EmaFps:0.0} | Tier: {CurrentDecision.Tier} | Heap: {memMb:0}MB | Bots:{bots} Veh:{vehs} Eq:{equip} | {cachedRustLabel}";
            }

            GUI.Label(new Rect(14, 34, 620, 22), cachedPerfLine, perfStyle);
        }
    }
}
