using System;
using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using UnityEngine;
using UnityEngine.Rendering;

namespace DummyWarMod.Weapons
{
    /// <summary>
    /// Lightweight zero-allocation static query facade for Thermal/NVG PiP optics state
    /// (used by TacticalModules for IR laser visibility & raycast gating during Twilight/Night modes).
    /// </summary>
    public static class ThermalScopeEffect
    {
        /// <summary>True strictly during Thermal or NVG PiP camera rendering (OnPreRender..OnPostRender).</summary>
        public static bool IsNvgOrThermalRendering => ThermalScopeCameraHook.IsNvgOrThermalRendering;

        /// <summary>True while an active Thermal/NVG scope hook is armed (for LateUpdate IR laser raycast prep).</summary>
        public static bool IsNvgOrThermalArmed => ThermalScopeCameraHook.IsNvgOrThermalArmed;

        /// <summary>Convenience alias: true while Thermal/NVG optics are rendering or armed.</summary>
        public static bool IsNightVisionOrThermalActive => ThermalScopeCameraHook.IsNvgOrThermalRendering || ThermalScopeCameraHook.IsNvgOrThermalArmed;

        public static bool IsThermalRendering => ThermalScopeCameraHook.IsThermalRendering;
        public static bool IsNvgRendering => ThermalScopeCameraHook.IsNvgRendering;
    }

    /// <summary>
    /// Attaches to ScopeSight's PiP camera (ScopeSight.view) to deliver GENUINE Thermal (FLIR)
    /// and Night Vision (NVG) imaging inside the 3D scope lens while keeping the outside world normal!
    ///
    /// - Living soldiers glow blazing hot; dead bodies smoothly cool down over 45 seconds.
    /// - Active vehicles & flying FPV/Bomber drones emit strong engine/motor thermal signatures.
    /// - IR Lasers become visible ONLY inside Thermal/NVG scopes.
    /// - All renderer materials & RenderSettings are immediately restored in OnPostRender()
    ///   before the main camera renders.
    /// </summary>
    public sealed class ThermalScopeCameraHook : MonoBehaviour
    {
        private static ThermalScopeCameraHook activeInstance;

        public static bool IsNvgOrThermalRendering { get; private set; }
        public static bool IsThermalRendering { get; private set; }
        public static bool IsNvgRendering { get; private set; }
        public static bool IsNvgOrThermalArmed => activeInstance != null && activeInstance.isActiveAndEnabled && (activeInstance.ThermalActive || activeInstance.NvgActive);

        public bool ThermalActive;
        public bool NvgActive;
        public ThermalPalette Palette = ThermalPalette.WhiteHot;

        private Material gunnerPostMat;
        private Material nvgTintMat;
        private RenderTexture nvgTmpRt;
        private Material hotMatLiving;
        private Material hotMatWarm;
        private Material hotMatCool;
        private Material hotMatVehicle;
        private Material[][][] heatArrayPools;
        private bool gunnerShaderSearched;
        private bool nvgShaderSearched;

        private const int TierLiving = 0;
        private const int TierWarm = 1;
        private const int TierCool = 2;
        private const int TierVehicle = 3;
        private const int MaxPooledSubmeshes = 8;

        private struct SavedRenderer
        {
            public Renderer Renderer;
            public Material[] SharedMaterials;
        }

        private readonly List<SavedRenderer> swapped = new List<SavedRenderer>(512);
        private readonly List<Renderer> rendererScratch = new List<Renderer>(32);
        private readonly HashSet<int> visitedRenderers = new HashSet<int>();

        // Saved lighting state
        private bool stateSaved;
        private Color savedAmbientLight;
        private float savedAmbientIntensity;
        private AmbientMode savedAmbientMode;
        private bool savedFog;
        private Color savedFogColor;
        private Light savedSun;
        private bool savedSunEnabled;
        private float savedSunIntensity;
        private Color savedSunColor;

        private void OnEnable()
        {
            activeInstance = this;
        }

        private void EnsureMaterials()
        {
            if (hotMatLiving == null)
            {
                // Prefer opaque Geometry ZWrite shader (Unlit/Color) for proper depth sorting between soldiers & smoke;
                // fall back safely to Sprites/Default -> Standard -> Diffuse if stripped.
                Shader unlit = Shader.Find("Unlit/Color");
                if (unlit == null) unlit = Shader.Find("Sprites/Default");
                if (unlit == null) unlit = Shader.Find("Standard");
                if (unlit == null) unlit = Shader.Find("Diffuse");

                if (unlit != null)
                {
                    hotMatLiving = new Material(unlit) { hideFlags = HideFlags.HideAndDontSave };
                    hotMatWarm = new Material(unlit) { hideFlags = HideFlags.HideAndDontSave };
                    hotMatCool = new Material(unlit) { hideFlags = HideFlags.HideAndDontSave };
                    hotMatVehicle = new Material(unlit) { hideFlags = HideFlags.HideAndDontSave };
                    BuildHeatMatPools();
                }
            }

            if (gunnerPostMat == null && !gunnerShaderSearched)
            {
                gunnerShaderSearched = true;
                Shader gs = Shader.Find("CombatSandbox/GunnerSight");
                if (gs != null)
                {
                    gunnerPostMat = new Material(gs) { hideFlags = HideFlags.HideAndDontSave };
                }
            }

            if (nvgTintMat == null && !nvgShaderSearched)
            {
                nvgShaderSearched = true;
                Shader sp = Shader.Find("Sprites/Default");
                if (sp != null)
                {
                    // Gen-3 P43 Green Phosphor multiplier applied cleanly over monochrome luminance!
                    nvgTintMat = new Material(sp)
                    {
                        color = new Color(0.20f, 0.88f, 0.32f, 1.0f),
                        hideFlags = HideFlags.HideAndDontSave
                    };
                }
            }
        }

        private void BuildHeatMatPools()
        {
            Material[] tiers = { hotMatLiving, hotMatWarm, hotMatCool, hotMatVehicle };
            heatArrayPools = new Material[tiers.Length][][];
            for (int t = 0; t < tiers.Length; t++)
            {
                heatArrayPools[t] = new Material[MaxPooledSubmeshes][];
                for (int len = 1; len <= MaxPooledSubmeshes; len++)
                {
                    Material[] arr = new Material[len];
                    for (int m = 0; m < len; m++) arr[m] = tiers[t];
                    heatArrayPools[t][len - 1] = arr;
                }
            }
        }

        private Material[] GetHeatMaterialArray(int tier, Material heatMat, int count)
        {
            if (count <= 0) return Array.Empty<Material>();
            if (heatArrayPools != null && tier >= 0 && tier < heatArrayPools.Length && count >= 1 && count <= MaxPooledSubmeshes)
            {
                return heatArrayPools[tier][count - 1];
            }
            Material[] mats = new Material[count];
            for (int m = 0; m < count; m++) mats[m] = heatMat;
            return mats;
        }

        private void UpdatePaletteColors()
        {
            if (hotMatLiving == null || hotMatWarm == null || hotMatCool == null || hotMatVehicle == null) return;
            switch (Palette)
            {
                case ThermalPalette.BlackHot:
                    hotMatLiving.color = new Color(0.02f, 0.02f, 0.02f, 1f);
                    hotMatWarm.color = new Color(0.18f, 0.18f, 0.20f, 1f);
                    hotMatCool.color = new Color(0.45f, 0.45f, 0.48f, 1f);
                    hotMatVehicle.color = new Color(0.08f, 0.08f, 0.10f, 1f);
                    break;
                case ThermalPalette.IronAmber:
                    hotMatLiving.color = new Color(1.0f, 0.92f, 0.42f, 1f);
                    hotMatWarm.color = new Color(1.0f, 0.45f, 0.10f, 1f);
                    hotMatCool.color = new Color(0.55f, 0.14f, 0.32f, 1f);
                    hotMatVehicle.color = new Color(1.0f, 0.62f, 0.15f, 1f);
                    break;
                default: // WhiteHot
                    hotMatLiving.color = new Color(0.88f, 0.89f, 0.90f, 1f);
                    hotMatWarm.color = new Color(0.68f, 0.70f, 0.72f, 1f);
                    hotMatCool.color = new Color(0.38f, 0.40f, 0.44f, 1f);
                    hotMatVehicle.color = new Color(0.80f, 0.81f, 0.83f, 1f);
                    break;
            }
        }

        private void OnPreRender()
        {
            if (!NvgActive && nvgTmpRt != null)
            {
                ReleaseNvgTmpRt();
            }
            if (!ThermalActive && !NvgActive) return;

            try
            {
                EnsureMaterials();
                SaveLighting();
                swapped.Clear();
                visitedRenderers.Clear();

                IsNvgOrThermalRendering = true;
                IsThermalRendering = ThermalActive;
                IsNvgRendering = NvgActive;

                // Reveal IR lasers inside thermal/NVG camera
                TacticalModules.SetIrLasersVisible(true);

                bool darkScene = savedSun == null || !savedSunEnabled || savedSunIntensity < 0.45f;

                if (ThermalActive)
                {
                    UpdatePaletteColors();

                    bool blackHot = Palette == ThermalPalette.BlackHot;
                    bool amber = Palette == ThermalPalette.IronAmber;

                    RenderSettings.ambientMode = AmbientMode.Flat;
                    RenderSettings.ambientLight = blackHot
                        ? new Color(0.76f, 0.79f, 0.84f)
                        : (amber ? new Color(0.16f, 0.12f, 0.30f) : new Color(0.20f, 0.23f, 0.27f));
                    RenderSettings.ambientIntensity = blackHot ? 1.2f : (darkScene ? 0.85f : 0.58f);
                    RenderSettings.fog = true;
                    RenderSettings.fogColor = blackHot
                        ? new Color(0.70f, 0.74f, 0.78f)
                        : (amber ? new Color(0.10f, 0.07f, 0.22f) : new Color(0.12f, 0.15f, 0.19f));

                    if (savedSun != null)
                    {
                        savedSun.enabled = true;
                        savedSun.intensity = blackHot ? 0.65f : 0.30f;
                        savedSun.color = blackHot
                            ? new Color(0.88f, 0.90f, 0.94f)
                            : (amber ? new Color(0.45f, 0.26f, 0.62f) : new Color(0.45f, 0.52f, 0.62f));
                    }

                    if (hotMatLiving != null)
                    {
                        // Highlight living / cooling soldiers with heat signature
                        ReconstructionDemo demo = ReconstructionDemo.Instance;
                        if (demo != null && demo.Targets != null)
                        {
                            CombatBrain own = BattleDirector.Instance != null ? BattleDirector.Instance.Possessed : null;
                            for (int i = 0; i < demo.Targets.Count; i++)
                            {
                                ArenaTarget t = demo.Targets[i];
                                if (t == null || t.Body == null) continue;
                                if (own != null && t.Brain == own) continue; // Don't swap own hands/body

                                int tier;
                                Material heatMat;
                                if (!t.Body.Dead)
                                {
                                    tier = TierLiving;
                                    heatMat = hotMatLiving;
                                }
                                else if (t.DeadFor < 15f)
                                {
                                    tier = TierWarm;
                                    heatMat = hotMatWarm;
                                }
                                else if (t.DeadFor < 45f)
                                {
                                    tier = TierCool;
                                    heatMat = hotMatCool;
                                }
                                else
                                {
                                    continue; // Cold corpse blends into background!
                                }

                                SwapHierarchy(t.transform, tier, heatMat);
                            }
                        }

                        // Highlight active vehicles (engines warm; visitedRenderers preserves hotter crew inside!)
                        if (Vehicle.All != null)
                        {
                            for (int i = 0; i < Vehicle.All.Count; i++)
                            {
                                Vehicle v = Vehicle.All[i];
                                if (v == null || v.Wrecked) continue;
                                SwapHierarchy(v.transform, TierVehicle, hotMatVehicle);
                            }
                        }

                        // Highlight active drones (hot motors & batteries)
                        if (AirDrone.Every != null)
                        {
                            for (int i = 0; i < AirDrone.Every.Count; i++)
                            {
                                AirDrone d = AirDrone.Every[i];
                                if (d == null) continue;
                                SwapHierarchy(d.transform, TierLiving, hotMatLiving);
                            }
                        }
                    }
                }
                else if (NvgActive)
                {
                    // Gen-3 Night Vision light amplification: lift dark shadows cleanly (neutral light before P43 monochrome green phosphor pass!)
                    // In Twilight/Night mode, temporarily re-enable & boost sun + ambient so pitch-black maps remain crystal-clear inside 1PN93.
                    RenderSettings.ambientMode = AmbientMode.Flat;
                    RenderSettings.ambientLight = darkScene
                        ? new Color(0.76f, 0.84f, 0.78f)
                        : new Color(0.62f, 0.68f, 0.64f);
                    RenderSettings.ambientIntensity = darkScene ? 1.45f : 1.20f;
                    RenderSettings.fog = true;
                    RenderSettings.fogColor = darkScene
                        ? new Color(0.28f, 0.36f, 0.30f)
                        : new Color(0.24f, 0.30f, 0.26f);

                    if (savedSun != null)
                    {
                        savedSun.enabled = true;
                        savedSun.intensity = Mathf.Max(savedSunIntensity, darkScene ? 0.95f : 0.85f);
                        savedSun.color = darkScene
                            ? new Color(0.90f, 0.98f, 0.92f)
                            : new Color(0.88f, 0.96f, 0.90f);
                    }
                }
            }
            catch (Exception ex)
            {
                RestoreAll();
                ModDiagnostics.LogCaught("ThermalScope.OnPreRender", ex);
            }
        }

        private static bool IsExcludedRendererName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return name == "Optic"
                || name == "LensGlass"
                || name == "Reticle"
                || name == "RedDot"
                || name == "HoloReticle"
                || name == "OkpChevron"
                || name == "RmrDot"
                || name == "ModLaserDot";
        }

        private void SwapHierarchy(Transform root, int tier, Material heatMat)
        {
            if (root == null || heatMat == null) return;
            rendererScratch.Clear();
            root.GetComponentsInChildren(false, rendererScratch);
            for (int i = 0; i < rendererScratch.Count; i++)
            {
                Renderer r = rendererScratch[i];
                if (r == null || !r.enabled || r is ParticleSystemRenderer || r is LineRenderer || r is TrailRenderer) continue;
                if (IsExcludedRendererName(r.name)) continue;
                if (!visitedRenderers.Add(r.GetInstanceID())) continue;

                Material[] orig = r.sharedMaterials;
                if (orig == null || orig.Length == 0) continue;

                swapped.Add(new SavedRenderer { Renderer = r, SharedMaterials = orig });
                r.sharedMaterials = GetHeatMaterialArray(tier, heatMat, orig.Length);
            }
        }

        private void OnRenderImage(RenderTexture src, RenderTexture dst)
        {
            if (src == null) return;
            if (ThermalActive && gunnerPostMat != null && Palette != ThermalPalette.IronAmber)
            {
                // Native monochrome TV sensor shader with crisp sensor noise!
                gunnerPostMat.SetFloat("_Mode", 1f);
                gunnerPostMat.SetFloat("_Noise", 0.045f);
                gunnerPostMat.SetFloat("_Clock", Time.time % 100f);
                Graphics.Blit(src, dst, gunnerPostMat);
                return;
            }
            if (NvgActive)
            {
                // Clean monochrome luminance + subtle Gen-3 grain -> P43 Green Phosphor tint (ZERO crushed black noise!)
                if (gunnerPostMat != null && nvgTintMat != null && src.width > 0 && src.height > 0)
                {
                    if (nvgTmpRt == null || nvgTmpRt.width != src.width || nvgTmpRt.height != src.height)
                    {
                        ReleaseNvgTmpRt();
                        nvgTmpRt = new RenderTexture(src.width, src.height, 0)
                        {
                            name = "DummyWarMod_NVG_Tmp",
                            hideFlags = HideFlags.HideAndDontSave
                        };
                    }
                    gunnerPostMat.SetFloat("_Mode", 1f);
                    gunnerPostMat.SetFloat("_Noise", 0.018f);
                    gunnerPostMat.SetFloat("_Clock", Time.time % 100f);
                    Graphics.Blit(src, nvgTmpRt, gunnerPostMat);
                    Graphics.Blit(nvgTmpRt, dst, nvgTintMat);
                    return;
                }
                if (nvgTintMat != null)
                {
                    Graphics.Blit(src, dst, nvgTintMat);
                    return;
                }
            }
            Graphics.Blit(src, dst);
        }

        private void ReleaseNvgTmpRt()
        {
            if (nvgTmpRt != null)
            {
                if (RenderTexture.active == nvgTmpRt) RenderTexture.active = null;
                nvgTmpRt.Release();
                Destroy(nvgTmpRt);
                nvgTmpRt = null;
            }
        }

        private void OnPostRender()
        {
            RestoreAll();
        }

        private void OnDisable()
        {
            if (activeInstance == this) activeInstance = null;
            RestoreAll();
            ReleaseNvgTmpRt();
        }

        private void OnDestroy()
        {
            if (activeInstance == this) activeInstance = null;
            RestoreAll();
            ReleaseNvgTmpRt();
            if (gunnerPostMat != null) { Destroy(gunnerPostMat); gunnerPostMat = null; }
            if (nvgTintMat != null) { Destroy(nvgTintMat); nvgTintMat = null; }
            if (hotMatLiving != null) { Destroy(hotMatLiving); hotMatLiving = null; }
            if (hotMatWarm != null) { Destroy(hotMatWarm); hotMatWarm = null; }
            if (hotMatCool != null) { Destroy(hotMatCool); hotMatCool = null; }
            if (hotMatVehicle != null) { Destroy(hotMatVehicle); hotMatVehicle = null; }
            heatArrayPools = null;
        }

        private void SaveLighting()
        {
            // If the previous frame never reached OnPostRender, the live RenderSettings are still thermal/NVG-modified:
            // keep the original baseline instead of overwriting it with already-tinted values.
            if (stateSaved) return;
            stateSaved = true;
            savedAmbientLight = RenderSettings.ambientLight;
            savedAmbientIntensity = RenderSettings.ambientIntensity;
            savedAmbientMode = RenderSettings.ambientMode;
            savedFog = RenderSettings.fog;
            savedFogColor = RenderSettings.fogColor;

            savedSun = RenderSettings.sun;
            if (savedSun != null)
            {
                savedSunEnabled = savedSun.enabled;
                savedSunIntensity = savedSun.intensity;
                savedSunColor = savedSun.color;
            }
        }

        private void RestoreAll()
        {
            IsNvgOrThermalRendering = false;
            IsThermalRendering = false;
            IsNvgRendering = false;
            TacticalModules.SetIrLasersVisible(false);

            for (int i = swapped.Count - 1; i >= 0; i--)
            {
                var s = swapped[i];
                if (s.Renderer != null && s.SharedMaterials != null)
                {
                    s.Renderer.sharedMaterials = s.SharedMaterials;
                }
            }
            swapped.Clear();
            rendererScratch.Clear();
            visitedRenderers.Clear();

            if (stateSaved)
            {
                RenderSettings.ambientMode = savedAmbientMode;
                RenderSettings.ambientLight = savedAmbientLight;
                RenderSettings.ambientIntensity = savedAmbientIntensity;
                RenderSettings.fog = savedFog;
                RenderSettings.fogColor = savedFogColor;
                if (savedSun != null)
                {
                    savedSun.enabled = savedSunEnabled;
                    savedSun.intensity = savedSunIntensity;
                    savedSun.color = savedSunColor;
                    savedSun = null;
                }
                stateSaved = false;
            }
        }
    }
}
