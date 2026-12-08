using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using UnityEngine;
using UnityEngine.Rendering;

namespace DummyWarMod.Weapons
{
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

        private struct SavedRenderer
        {
            public Renderer Renderer;
            public Material[] SharedMaterials;
        }

        private readonly List<SavedRenderer> swapped = new List<SavedRenderer>(512);

        // Saved lighting state
        private bool stateSaved;
        private Color savedAmbientLight;
        private float savedAmbientIntensity;
        private AmbientMode savedAmbientMode;
        private bool savedFog;
        private Color savedFogColor;
        private Light savedSun;
        private float savedSunIntensity;
        private Color savedSunColor;

        private void EnsureMaterials()
        {
            if (hotMatLiving == null)
            {
                Shader unlit = Shader.Find("Sprites/Default");
                if (unlit == null) unlit = Shader.Find("Unlit/Color");
                if (unlit == null) unlit = Shader.Find("Standard");

                hotMatLiving = new Material(unlit) { hideFlags = HideFlags.HideAndDontSave };
                hotMatWarm = new Material(unlit) { hideFlags = HideFlags.HideAndDontSave };
                hotMatCool = new Material(unlit) { hideFlags = HideFlags.HideAndDontSave };
                hotMatVehicle = new Material(unlit) { hideFlags = HideFlags.HideAndDontSave };
            }

            if (gunnerPostMat == null)
            {
                Shader gs = Shader.Find("CombatSandbox/GunnerSight");
                if (gs != null)
                {
                    gunnerPostMat = new Material(gs) { hideFlags = HideFlags.HideAndDontSave };
                }
            }

            if (nvgTintMat == null)
            {
                Shader sp = Shader.Find("Sprites/Default");
                if (sp != null)
                {
                    // Gen-3 P43 Green Phosphor multiplier applied cleanly over monochrome luminance!
                    nvgTintMat = new Material(sp)
                    {
                        color = new Color(0.24f, 1.0f, 0.36f, 1.0f),
                        hideFlags = HideFlags.HideAndDontSave
                    };
                }
            }
        }

        private void UpdatePaletteColors()
        {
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
                    hotMatLiving.color = new Color(1.0f, 1.0f, 1.0f, 1f);
                    hotMatWarm.color = new Color(0.76f, 0.78f, 0.80f, 1f);
                    hotMatCool.color = new Color(0.38f, 0.40f, 0.44f, 1f);
                    hotMatVehicle.color = new Color(0.90f, 0.90f, 0.92f, 1f);
                    break;
            }
        }

        private void OnPreRender()
        {
            if (!ThermalActive && !NvgActive) return;

            EnsureMaterials();
            SaveLighting();
            swapped.Clear();

            // Reveal IR lasers inside thermal/NVG camera
            TacticalModules.SetIrLasersVisible(true);

            if (ThermalActive)
            {
                UpdatePaletteColors();

                bool blackHot = Palette == ThermalPalette.BlackHot;
                bool amber = Palette == ThermalPalette.IronAmber;

                RenderSettings.ambientMode = AmbientMode.Flat;
                RenderSettings.ambientLight = blackHot
                    ? new Color(0.76f, 0.79f, 0.84f)
                    : (amber ? new Color(0.16f, 0.12f, 0.30f) : new Color(0.20f, 0.23f, 0.27f));
                RenderSettings.ambientIntensity = blackHot ? 1.2f : 0.72f;
                RenderSettings.fog = true;
                RenderSettings.fogColor = blackHot
                    ? new Color(0.70f, 0.74f, 0.78f)
                    : (amber ? new Color(0.10f, 0.07f, 0.22f) : new Color(0.12f, 0.15f, 0.19f));

                if (savedSun != null)
                {
                    savedSun.intensity = blackHot ? 0.65f : 0.38f;
                    savedSun.color = blackHot
                        ? new Color(0.88f, 0.90f, 0.94f)
                        : (amber ? new Color(0.45f, 0.26f, 0.62f) : new Color(0.45f, 0.52f, 0.62f));
                }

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

                        Material heatMat;
                        if (!t.Body.Dead)
                        {
                            heatMat = hotMatLiving;
                        }
                        else if (t.DeadFor < 15f)
                        {
                            heatMat = hotMatWarm;
                        }
                        else if (t.DeadFor < 45f)
                        {
                            heatMat = hotMatCool;
                        }
                        else
                        {
                            continue; // Cold corpse blends into background!
                        }

                        SwapHierarchy(t.transform, heatMat);
                    }
                }

                // Highlight active vehicles (engines warm)
                if (Vehicle.All != null)
                {
                    for (int i = 0; i < Vehicle.All.Count; i++)
                    {
                        Vehicle v = Vehicle.All[i];
                        if (v == null || v.Wrecked) continue;
                        SwapHierarchy(v.transform, hotMatVehicle);
                    }
                }

                // Highlight active drones (hot motors & batteries)
                if (AirDrone.Every != null)
                {
                    for (int i = 0; i < AirDrone.Every.Count; i++)
                    {
                        AirDrone d = AirDrone.Every[i];
                        if (d == null) continue;
                        SwapHierarchy(d.transform, hotMatLiving);
                    }
                }
            }
            else if (NvgActive)
            {
                // Gen-3 Night Vision light amplification: lift dark shadows cleanly (neutral light before P43 monochrome green phosphor pass!)
                RenderSettings.ambientMode = AmbientMode.Flat;
                RenderSettings.ambientLight = new Color(0.62f, 0.68f, 0.64f);
                RenderSettings.ambientIntensity = 1.65f;
                RenderSettings.fog = true;
                RenderSettings.fogColor = new Color(0.24f, 0.30f, 0.26f);

                if (savedSun != null)
                {
                    savedSun.intensity = Mathf.Max(savedSunIntensity, 1.15f);
                    savedSun.color = new Color(0.88f, 0.96f, 0.90f);
                }
            }
        }

        private void SwapHierarchy(Transform root, Material heatMat)
        {
            Renderer[] rends = root.GetComponentsInChildren<Renderer>(false);
            for (int i = 0; i < rends.Length; i++)
            {
                Renderer r = rends[i];
                if (r == null || !r.enabled || r is ParticleSystemRenderer || r is LineRenderer) continue;
                if (r.name == "Optic") continue;
                Material[] orig = r.sharedMaterials;
                if (orig == null || orig.Length == 0) continue;

                swapped.Add(new SavedRenderer { Renderer = r, SharedMaterials = orig });
                Material[] mats = new Material[orig.Length];
                for (int m = 0; m < mats.Length; m++) mats[m] = heatMat;
                r.sharedMaterials = mats;
            }
        }

        private void OnRenderImage(RenderTexture src, RenderTexture dst)
        {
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
                if (gunnerPostMat != null && nvgTintMat != null)
                {
                    if (nvgTmpRt == null || nvgTmpRt.width != src.width || nvgTmpRt.height != src.height)
                    {
                        if (nvgTmpRt != null) { nvgTmpRt.Release(); Destroy(nvgTmpRt); }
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

        private void OnPostRender()
        {
            RestoreAll();
        }

        private void OnDisable()
        {
            RestoreAll();
        }

        private void OnDestroy()
        {
            RestoreAll();
            if (gunnerPostMat != null) Destroy(gunnerPostMat);
            if (nvgTintMat != null) Destroy(nvgTintMat);
            if (nvgTmpRt != null) { nvgTmpRt.Release(); Destroy(nvgTmpRt); nvgTmpRt = null; }
            if (hotMatLiving != null) Destroy(hotMatLiving);
            if (hotMatWarm != null) Destroy(hotMatWarm);
            if (hotMatCool != null) Destroy(hotMatCool);
            if (hotMatVehicle != null) Destroy(hotMatVehicle);
        }

        private void SaveLighting()
        {
            stateSaved = true;
            savedAmbientLight = RenderSettings.ambientLight;
            savedAmbientIntensity = RenderSettings.ambientIntensity;
            savedAmbientMode = RenderSettings.ambientMode;
            savedFog = RenderSettings.fog;
            savedFogColor = RenderSettings.fogColor;

            savedSun = RenderSettings.sun;
            if (savedSun != null)
            {
                savedSunIntensity = savedSun.intensity;
                savedSunColor = savedSun.color;
            }
        }

        private void RestoreAll()
        {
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

            if (stateSaved)
            {
                RenderSettings.ambientMode = savedAmbientMode;
                RenderSettings.ambientLight = savedAmbientLight;
                RenderSettings.ambientIntensity = savedAmbientIntensity;
                RenderSettings.fog = savedFog;
                RenderSettings.fogColor = savedFogColor;
                if (savedSun != null)
                {
                    savedSun.intensity = savedSunIntensity;
                    savedSun.color = savedSunColor;
                }
                stateSaved = false;
            }
        }
    }
}
