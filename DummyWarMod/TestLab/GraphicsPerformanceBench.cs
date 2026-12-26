using System.Collections;
using System.IO;
using CombatSandbox.Demo;
using DummyWarMod.Optimization;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using DummyWarMod.Weapons;
using UnityEngine;

namespace DummyWarMod.TestLab
{
    /// <summary>Only attached by explicit TestLab graphics scenarios; never a normal-game component.</summary>
    internal sealed class GraphicsPerformanceBench : MonoBehaviour
    {
        private BattleDirector director;
        private CarriedRifle rifle;
        private bool moving;
        private float startAt, yaw, pitch;
        private void Update()
        {
            if (rifle == null || director == null) return;
            if (TacticalReflectionCache.RifleHeatRef != null) TacticalReflectionCache.RifleHeatRef(rifle) = 0.72f;
            director.FirstPerson = true; director.HelmetCam = false; director.TestAim = false;
            if (!moving) return;
            float t = Time.unscaledTime - startAt;
            if (TacticalReflectionCache.DirectorCamYawRef != null) TacticalReflectionCache.DirectorCamYawRef(director) = yaw + Mathf.Sin(t * 0.8f) * 28f;
            if (TacticalReflectionCache.DirectorCamPitchRef != null) TacticalReflectionCache.DirectorCamPitchRef(director) = pitch + Mathf.Sin(t * 1.1f) * 4f;
        }
        internal static IEnumerator Prepare(BattleDirector dir, ScenarioReport report, string output, bool motion)
        {
            if (TestLabConfig.IsHeadless) { TestLabErrorListener.Record("graphics benchmarks require -Visual", false); yield break; }
            CombatBrain player = null;
            foreach (CombatBrain b in CombatBrain.All) if (b != null && b.Alive && b.Team == 0 && b.Primary != null) { player = b; break; }
            if (player == null) { TestLabErrorListener.Record("graphics benchmark has no player", false); yield break; }
            if (SandboxEditor.Instance != null) TacticalReflectionCache.SandboxEditorHold?.Invoke(SandboxEditor.Instance, false);
            Time.timeScale = 1f; PlayerSandboxController.GodModeEnabled = true;
            CarriedRifle rifle = player.Primary;
            WeaponDef weapon = WeaponCatalog.Get("hk416"); if (weapon != null) rifle.SetWeapon(weapon);
            WeaponModSystem.Instance.ApplyAttachments(rifle, new WeaponAttachmentConfig
            { WeaponId = rifle.Def.Id, Flashlight = (int)FlashlightType.Tactical_SureFire, FlashlightOn = !motion,
                Laser = (int)LaserType.Green_Perst4, LaserOn = true, Muzzle = 1 }, savePreset: false);
            TacticalReflectionCache.DirectorPossess?.Invoke(dir, player);
            var bench = player.gameObject.AddComponent<GraphicsPerformanceBench>();
            bench.director = dir; bench.rifle = rifle;
            bench.startAt = Time.unscaledTime; bench.moving = motion;
            bench.yaw = TacticalReflectionCache.DirectorCamYawRef != null ? TacticalReflectionCache.DirectorCamYawRef(dir) : 0f;
            bench.pitch = TacticalReflectionCache.DirectorCamPitchRef != null ? TacticalReflectionCache.DirectorCamPitchRef(dir) : 0f;
            ModConfig.LightingMode.Value = motion ? 0 : 2; ModConfig.ShadowMode.Value = 0;
            OptimizationManager.Instance?.ApplyAllSettings();
            DynamicWeatherAndAcousticsSystem.Instance.ApplyWeather(motion ? WeatherMode.Clear : WeatherMode.Rain);
            MapOptimizer.Instance?.ApplyLightingMode();
            if (!motion) NightVisionSystem.Instance.CycleNvgMode();
            float until = Time.unscaledTime + 8f; while (Time.unscaledTime < until) yield return null;
            Directory.CreateDirectory(output);
            if (motion)
            {
                // Freeze simulation AND camera for a true same-frame visual AO comparison.
                bench.moving = false; Time.timeScale = 0f;
                try
                {
                    until = Time.unscaledTime + 1f; while (Time.unscaledTime < until) yield return null;
                    yield return new WaitForEndOfFrame();
                    Capture(report, output, "graphics_ao_on");
                    OptimizationPatches.SuppressSsaoForAudit = true;
                    yield return null; yield return new WaitForEndOfFrame();
                    Capture(report, output, "graphics_ao_off");
                }
                finally { OptimizationPatches.SuppressSsaoForAudit = false; Time.timeScale = 1f; bench.moving = true; }
                until = Time.unscaledTime + 1.5f; while (Time.unscaledTime < until) yield return null;
                // These PNGs are pre-metrics. Capture overhead is not hidden in the FPS/p95 table.
                for (int i = 0; i < 10; i++)
                {
                    // Space expensive PNG reads: a burst would push EMA over 29ms and toggle native bloom.
                    until = Time.unscaledTime + 0.75f; while (Time.unscaledTime < until) yield return null;
                    yield return new WaitForEndOfFrame(); Capture(report, output, "graphics_motion_" + i.ToString("00"));
                }
                until = Time.unscaledTime + 1f; while (Time.unscaledTime < until) yield return null;
            }
            Plugin.Log.LogInfo($"[GraphicsOverhaul] FP_BENCH motion={motion} heatHold=0.72 weather={DynamicWeatherAndAcousticsSystem.Instance.CurrentWeather} nightVision={NightVisionSystem.Instance.IsNvgActive} toggles={ModConfig.EnableOneShotSkyReflections.Value}/{ModConfig.EnableAtmosphericVolumetrics.Value}/{ModConfig.EnableFirstPersonPolish.Value}");
        }
        private static void Capture(ScenarioReport report, string output, string name)
        {
            OptimizationPatches.LogSsaoAuditFrame(name);
            string path = Path.Combine(output, name + ".png");
            if (PngWriter.CaptureBackbufferToPng(path, out float luma, out float nonBlack)) report.Screenshots.Add(path);
            else TestLabErrorListener.Record("graphics benchmark capture failed: " + name, false);
        }
        private void OnDestroy() { OptimizationPatches.SuppressSsaoForAudit = false; }
    }
}
