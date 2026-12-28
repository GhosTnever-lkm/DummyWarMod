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
    /// <summary>Opt-in visual evidence, never used by normal play or FPS benchmarks.</summary>
    internal static class GraphicsOverhaulAudit
    {
        internal static IEnumerator Run(BattleDirector dir, ScenarioReport report, string output)
        {
            if (TestLabConfig.IsHeadless)
            {
                TestLabErrorListener.Record("graphics_audit requires -Visual", false);
                yield break;
            }
            Directory.CreateDirectory(output);
            if (SandboxEditor.Instance != null) TacticalReflectionCache.SandboxEditorHold?.Invoke(SandboxEditor.Instance, false);
            Time.timeScale = 1f;
            CombatBrain player = null;
            foreach (CombatBrain brain in CombatBrain.All)
                if (brain != null && brain.Alive && brain.Team == 0 && brain.Primary != null) { player = brain; break; }
            if (player == null) { TestLabErrorListener.Record("graphics_audit has no player candidate", false); yield break; }
            bool oldGod = PlayerSandboxController.GodModeEnabled;
            int oldLight = ModConfig.LightingMode.Value, oldShadows = ModConfig.ShadowMode.Value;
            WeatherMode oldWeather = DynamicWeatherAndAcousticsSystem.Instance.CurrentWeather;
            try
            {
                PlayerSandboxController.GodModeEnabled = true;
                CarriedRifle rifle = player.Primary;
                WeaponDef weapon = WeaponCatalog.Get("hk416");
                if (weapon != null) rifle.SetWeapon(weapon);
                WeaponModSystem.Instance.ApplyAttachments(rifle, new WeaponAttachmentConfig
                { WeaponId = rifle.Def.Id, Laser = (int)LaserType.Green_Perst4, LaserOn = true,
                    Flashlight = (int)FlashlightType.Tactical_SureFire, FlashlightOn = true, Muzzle = 1 }, savePreset: false);
                Renderer[] renderers = rifle.GetComponentsInChildren<Renderer>(true);
                var originals = new Material[renderers.Length][];
                for (int i = 0; i < renderers.Length; i++) originals[i] = renderers[i].sharedMaterials;
                TacticalReflectionCache.DirectorPossess?.Invoke(dir, player);
                dir.FirstPerson = true; dir.HelmetCam = false; dir.TestAim = false;
                ModConfig.LightingMode.Value = 1; ModConfig.ShadowMode.Value = 2;
                OptimizationManager.Instance?.ApplyAllSettings();
                DynamicWeatherAndAcousticsSystem.Instance.ApplyWeather(WeatherMode.Clear);
                // Set the real heat property on the audit rifle, not a cosmetic-only fake material.
                float until = Time.unscaledTime + 3f;
                while (Time.unscaledTime < until)
                {
                    if (TacticalReflectionCache.RifleHeatRef != null) TacticalReflectionCache.RifleHeatRef(rifle) = 0.72f;
                    FirstPersonWeaponVisualsSystem.Instance?.SetAuditThermal(rifle, 0.72f, 0.78f);
                    yield return null;
                }
                yield return new WaitForEndOfFrame();
                Capture(report, output, "graphics_dusk_weapon");
                var tactical = rifle.GetComponent<TacticalModules>();
                tactical?.UpdateAtmosphericLight();
                MeshRenderer frontCone = null;
                foreach (MeshRenderer candidate in rifle.GetComponentsInChildren<MeshRenderer>(true))
                    if (candidate.name == "DW_FlashlightVolume12") { frontCone = candidate; break; }
                if (frontCone != null)
                {
                    string frontPath = Path.Combine(output, "graphics_cone_front_on.png");
                    if (PngWriter.CaptureCameraToPng(dir.View, frontPath, 1280, 720)) report.Screenshots.Add(frontPath);
                    try
                    {
                        frontCone.enabled = false;
                        frontPath = Path.Combine(output, "graphics_cone_front_off.png");
                        if (PngWriter.CaptureCameraToPng(dir.View, frontPath, 1280, 720)) report.Screenshots.Add(frontPath);
                    }
                    finally { frontCone.enabled = true; }
                    Plugin.Log.LogInfo($"[GraphicsOverhaul] CONE_FRONT alignment={Vector3.Dot(dir.View.transform.forward, rifle.Bore):0.000} viewFade={GraphicsVfxModel.EvaluateConeViewFade(Vector3.Dot(dir.View.transform.forward, rifle.Bore)):0.000} material={frontCone.sharedMaterial.name}");
                }
                int polished = 0, normalMapped = 0, hotMaterials = 0;
                foreach (Renderer renderer in renderers) foreach (Material material in renderer.sharedMaterials)
                {
                    if (material == null || !material.name.EndsWith("_FPPolish")) continue;
                    polished++;
                    if (material.HasProperty("_BumpMap") && material.GetTexture("_BumpMap") != null) normalMapped++;
                    if (material.HasProperty("_EmissionColor")) hotMaterials++;
                }
                if (polished == 0 || normalMapped == 0 || hotMaterials == 0)
                    TestLabErrorListener.Record($"graphics_audit player polish missing: clones={polished} normals={normalMapped} emissionCapable={hotMaterials}", false);
                var air = AtmosphericVisualsSystem.Instance;
                if (air == null || air.ConeMaterial == null || air.ConeMaterial.shader == null)
                    TestLabErrorListener.Record("graphics_audit additive cone shader unavailable/unsupported", false);
                DynamicWeatherAndAcousticsSystem.Instance.ApplyWeather(WeatherMode.Rain);
                ModConfig.LightingMode.Value = 2; OptimizationManager.Instance?.ApplyAllSettings(); MapOptimizer.Instance?.ApplyLightingMode();
                air?.OnNearbyExplosion(dir.View.transform.position + dir.View.transform.forward * 6f, 5f);
                until = Time.unscaledTime + 5f;
                while (Time.unscaledTime < until)
                {
                    if (TacticalReflectionCache.RifleHeatRef != null) TacticalReflectionCache.RifleHeatRef(rifle) = 0.72f;
                    FirstPersonWeaponVisualsSystem.Instance?.SetAuditThermal(rifle, 0.72f, 0.78f);
                    yield return null;
                }
                yield return new WaitForEndOfFrame();
                Capture(report, output, "graphics_rain_visor");
                Camera camera = dir.View;
                Vector3 savedPosition = camera.transform.position; Quaternion savedRotation = camera.transform.rotation;
                Vector3 focus = rifle.Muzzle + rifle.Bore * 3f;
                MeshRenderer coneRenderer = null;
                foreach (MeshRenderer candidate in rifle.GetComponentsInChildren<MeshRenderer>(true))
                    if (candidate.name == "DW_FlashlightVolume12") { coneRenderer = candidate; break; }
                try
                {
                    camera.transform.position = focus + rifle.transform.right * 4f + Vector3.up;
                    camera.transform.LookAt(focus);
                    rifle.GetComponent<TacticalModules>()?.UpdateAtmosphericLight();
                    string conePath = Path.Combine(output, "graphics_cone_side.png");
                    if (PngWriter.CaptureCameraToPng(camera, conePath, 1280, 720)) report.Screenshots.Add(conePath);
                    if (coneRenderer != null)
                    {
                        coneRenderer.enabled = false;
                        conePath = Path.Combine(output, "graphics_cone_off.png");
                        if (PngWriter.CaptureCameraToPng(camera, conePath, 1280, 720)) report.Screenshots.Add(conePath);
                    }
                    else TestLabErrorListener.Record("graphics_audit cone mesh absent", false);
                }
                finally
                {
                    if (coneRenderer != null) coneRenderer.enabled = true;
                    camera.transform.position = savedPosition; camera.transform.rotation = savedRotation;
                    rifle.GetComponent<TacticalModules>()?.UpdateAtmosphericLight();
                }
                NightVisionSystem.Instance.CycleNvgMode();
                until = Time.unscaledTime + 2f; while (Time.unscaledTime < until) yield return null;
                yield return new WaitForEndOfFrame();
                Capture(report, output, "graphics_nvg_binocular");
                NightVisionSystem.Instance.ClearAll();
                FirstPersonWeaponVisualsSystem.Instance.RestoreOriginals();
                bool restored = true;
                for (int i = 0; i < renderers.Length; i++)
                {
                    if (renderers[i] == null) continue;
                    Material[] actual = renderers[i].sharedMaterials;
                    if (actual.Length != originals[i].Length) { restored = false; continue; }
                    for (int m = 0; m < actual.Length; m++) if (actual[m] != originals[i][m]) restored = false;
                }
                if (!restored) TestLabErrorListener.Record("graphics_audit original material references not restored", false);
                Plugin.Log.LogInfo($"[GraphicsOverhaul] AUDIT clones={polished} normals={normalMapped} emissionCapable={hotMaterials} heat={rifle.Heat:0.00} originalMaterialsRestored={restored} coneShader={air?.ConeMaterial?.shader?.name}");
            }
            finally
            {
                PlayerSandboxController.GodModeEnabled = oldGod;
                NightVisionSystem.Instance?.ClearAll();
                ModConfig.LightingMode.Value = oldLight; ModConfig.ShadowMode.Value = oldShadows;
                DynamicWeatherAndAcousticsSystem.Instance.ApplyWeather(oldWeather);
                OptimizationManager.Instance?.ApplyAllSettings();
            }
        }
        private static void Capture(ScenarioReport report, string output, string name)
        {
            string path = Path.Combine(output, name + ".png");
            if (PngWriter.CaptureBackbufferToPng(path, out float luma, out float nonBlack))
            {
                report.Screenshots.Add(path);
                Plugin.Log.LogInfo($"[GraphicsOverhaul] CAPTURE {name} luma={luma:0.0} nonBlack={nonBlack:P1}");
            }
            else TestLabErrorListener.Record("graphics_audit screenshot failed: " + name, false);
        }
    }
}
