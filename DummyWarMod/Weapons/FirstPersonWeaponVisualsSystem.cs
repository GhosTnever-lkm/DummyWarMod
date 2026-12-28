using System.Collections.Generic;
using CombatSandbox.Demo;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using DummyWarMod.TestLab;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Weapons
{
    /// <summary>Owns only the possessed player's held rifle. Shared catalog assets are never edited.</summary>
    public sealed class FirstPersonWeaponVisualsSystem : MonoBehaviour
    {
        public static FirstPersonWeaponVisualsSystem Instance { get; private set; }
        private enum HotPartKind
        {
            None = 0,
            BarrelOrBrake = 1,
            Suppressor = 2
        }
        private sealed class Surface
        {
            public Renderer Renderer;
            public Material[] Original, Clones;
            public MaterialPropertyBlock OriginalProperties, WorkingProperties;
            public HotPartKind HotKind;
        }
        private readonly List<Surface> surfaces = new List<Surface>(48);
        private readonly Dictionary<int, WeaponThermalState> rifleThermals = new Dictionary<int, WeaponThermalState>(16);
        private CarriedRifle active;
        private WeaponDef boundDef;
        private Texture2D microNormal;
        private float lastShotAt, nextPortWispAt;
        private int lastShotsFired;
        private static readonly int EmissionColor = Shader.PropertyToID("_EmissionColor");
        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }
        private void OnSceneLoaded(Scene s, LoadSceneMode m)
        {
            if (m == LoadSceneMode.Single) rifleThermals.Clear();
        }
        internal void SetAuditThermal(CarriedRifle rifle, float barrel01, float suppressor01)
        {
            if (rifle == null) return;
            rifleThermals[rifle.GetInstanceID()] = new WeaponThermalState
            {
                BarrelTemp01 = Mathf.Clamp01(barrel01),
                SuppressorTemp01 = Mathf.Clamp01(suppressor01)
            };
        }
        public void WarmupAssets()
        {
            if (microNormal != null || TestLabConfig.IsHeadless || Application.isBatchMode) return;
            microNormal = new Texture2D(64, 64, TextureFormat.RGBA32, true, true)
                { name = "DW_BluingPolymerMicroNormal64", hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Repeat };
            var pixels = new Color32[64 * 64];
            uint rng = 17023;
            for (int i = 0; i < pixels.Length; i++)
            {
                rng = rng * 1664525u + 1013904223u;
                byte nx = (byte)(120 + ((rng >> 24) & 15));
                rng = rng * 1664525u + 1013904223u;
                byte ny = (byte)(120 + ((rng >> 24) & 15));
                pixels[i] = new Color32(nx, ny, 255, nx);
            }
            microNormal.SetPixels32(pixels);
            microNormal.Apply(true, true);
        }
        private static HotPartKind ClassifyHotPart(Transform part, Transform rifle)
        {
            for (Transform t = part; t != null && t != rifle; t = t.parent)
            {
                string name = t.name.ToLowerInvariant();
                if (name.Contains("suppress") || name.Contains("silenc") || name.Contains("pbs")
                    || name.Contains("socom") || name.Contains("can"))
                    return HotPartKind.Suppressor;
                if (name.Contains("barrel") || name.Contains("muzzle")
                    || name.Contains("brake") || name.Contains("dtk") || name.Contains("flash"))
                    return HotPartKind.BarrelOrBrake;
            }
            return HotPartKind.None;
        }
        private void Bind(CarriedRifle rifle)
        {
            RestoreOriginals();
            active = rifle;
            boundDef = rifle.Def;
            lastShotAt = rifle.LastShotAt;
            lastShotsFired = rifle.ShotsFired;
            WarmupAssets();
            Renderer[] renderers = rifle.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (!(renderer is MeshRenderer) && !(renderer is SkinnedMeshRenderer)) continue;
                // Never touch ScopeSight PiP eyepieces, reticles, lenses, LEDs, or runtime VFX renderers.
                bool hasScope = renderer.GetComponent<ScopeSight>() != null || renderer.GetComponentInParent<ScopeSight>() != null;
                if (GraphicsVfxModel.ShouldSkipWeaponPolishRenderer(renderer.name, hasScope)) continue;
                Material[] original = renderer.sharedMaterials;
                if (original == null || original.Length == 0) continue;

                int polishableCount = 0;
                for (int m = 0; m < original.Length; m++)
                {
                    if (original[m] != null && original[m].shader != null
                        && GraphicsVfxModel.IsPolishableWeaponShader(original[m].shader.name))
                    {
                        polishableCount++;
                    }
                }
                if (polishableCount == 0) continue;

                var surface = new Surface { Renderer = renderer, Original = original, Clones = new Material[original.Length],
                    OriginalProperties = new MaterialPropertyBlock(), WorkingProperties = new MaterialPropertyBlock(),
                    HotKind = ClassifyHotPart(renderer.transform, rifle.transform) };
                renderer.GetPropertyBlock(surface.OriginalProperties);
                renderer.GetPropertyBlock(surface.WorkingProperties);
                for (int m = 0; m < original.Length; m++)
                {
                    if (original[m] == null || original[m].shader == null
                        || !GraphicsVfxModel.IsPolishableWeaponShader(original[m].shader.name))
                    {
                        surface.Clones[m] = original[m];
                        continue;
                    }
                    var clone = new Material(original[m]) { name = original[m].name + "_FPPolish", hideFlags = HideFlags.HideAndDontSave };
                    surface.Clones[m] = clone;
                    // The shipped Rifle finish shader has neither normals nor emission. Upgrade only
                    // its player-owned clone; matching color/roughness/metallic values stay on the clone.
                    if (clone.shader != null && clone.shader.name == "CombatSandbox/Rifle finish")
                    {
                        Shader standard = Shader.Find("Standard");
                        if (standard != null) clone.shader = standard;
                    }
                    if (clone.HasProperty("_BumpMap") && clone.GetTexture("_BumpMap") == null)
                    {
                        clone.SetTexture("_BumpMap", microNormal);
                        if (clone.HasProperty("_BumpScale")) clone.SetFloat("_BumpScale", 0.18f);
                        clone.EnableKeyword("_NORMALMAP");
                    }
                    if (surface.HotKind != HotPartKind.None && clone.HasProperty("_EmissionColor")) clone.EnableKeyword("_EMISSION");
                }
                renderer.sharedMaterials = surface.Clones;
                surfaces.Add(surface);
            }
        }
        public void RestoreFor(CarriedRifle rifle)
        {
            if (active == rifle) RestoreOriginals();
        }
        public void RestoreOriginals()
        {
            for (int i = 0; i < surfaces.Count; i++)
            {
                Surface surface = surfaces[i];
                if (surface.Renderer != null)
                {
                    surface.Renderer.sharedMaterials = surface.Original;
                    surface.Renderer.SetPropertyBlock(surface.OriginalProperties);
                }
                for (int m = 0; m < surface.Clones.Length; m++)
                    if (surface.Clones[m] != null && (surface.Original == null || m >= surface.Original.Length || surface.Clones[m] != surface.Original[m]))
                        Destroy(surface.Clones[m]);
            }
            surfaces.Clear();
            active = null;
            boundDef = null;
        }
        private void LateUpdate()
        {
            CombatBrain player = PlayerSandboxController.GetPlayer();
            CarriedRifle desired = !TestLabConfig.IsHeadless && ModConfig.EnableFirstPersonPolish.Value
                && player != null && player.Alive && player.Body != null ? player.Body.Rifle : null;
            if (desired != null && !desired.Held) desired = null;
            if (desired == null) { if (surfaces.Count != 0) RestoreOriginals(); return; }
            if (desired != active || desired.Def != boundDef) Bind(desired);
            int rifleId = active.GetInstanceID();
            if (rifleThermals.Count > 64) rifleThermals.Clear();
            rifleThermals.TryGetValue(rifleId, out WeaponThermalState thermal);
            int shotsNow = active.ShotsFired;
            int shotsDelta = shotsNow > lastShotsFired ? shotsNow - lastShotsFired : 0;
            lastShotsFired = shotsNow;
            bool isSuppressed = active.Def != null && active.Def.Suppressed;
            bool isPistol = active.Def != null && active.Def.Pistol;
            bool isMg = active.Def != null && active.Def.Class == WeaponClass.MachineGun;
            MuzzleDeviceClass device = isSuppressed ? MuzzleDeviceClass.Suppressor : MuzzleDeviceClass.MuzzleBrakeDtk;
            float dt = Mathf.Clamp(Time.deltaTime, 0f, 0.25f);
            GraphicsVfxModel.StepWeaponThermal(ref thermal, shotsDelta, device, isPistol, isMg, dt);
            rifleThermals[rifleId] = thermal;

            WeaponHeatGlowSpec barrelGlow = GraphicsVfxModel.EvaluateWeaponHeatGlow(MuzzleDeviceClass.MuzzleBrakeDtk, thermal.BarrelTemp01);
            WeaponHeatGlowSpec suppGlow = GraphicsVfxModel.EvaluateWeaponHeatGlow(MuzzleDeviceClass.Suppressor, thermal.SuppressorTemp01);
            Color barrelEm = new Color(barrelGlow.R * barrelGlow.Intensity, barrelGlow.G * barrelGlow.Intensity, barrelGlow.B * barrelGlow.Intensity, 1f);
            Color suppEm = new Color(suppGlow.R * suppGlow.Intensity, suppGlow.G * suppGlow.Intensity, suppGlow.B * suppGlow.Intensity, 1f);
            for (int i = 0; i < surfaces.Count; i++)
            {
                Surface surface = surfaces[i];
                if (surface.HotKind == HotPartKind.None || surface.Renderer == null) continue;
                surface.WorkingProperties.SetColor(EmissionColor, surface.HotKind == HotPartKind.Suppressor ? suppEm : barrelEm);
                surface.Renderer.SetPropertyBlock(surface.WorkingProperties);
            }
            if (active.LastShotAt != lastShotAt)
            {
                lastShotAt = active.LastShotAt;
                float wispHeat = Mathf.Max(thermal.BarrelTemp01, thermal.SuppressorTemp01);
                if (Time.time >= nextPortWispAt && ShotEffects.Instance != null)
                {
                    nextPortWispAt = Time.time + 0.14f;
                    ShotEffects.Instance.Wisp(active.EjectionPort, 0.12f + wispHeat * 0.45f);
                }
            }
        }
        private void OnDisable() => RestoreOriginals();
        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            RestoreOriginals();
            rifleThermals.Clear();
            if (microNormal != null) Destroy(microNormal);
            if (Instance == this) Instance = null;
        }
        [HarmonyPatch(typeof(CarriedRifle), nameof(CarriedRifle.SetWeapon))]
        private static class Patch_SetWeapon_Restore
        {
            private static void Prefix(CarriedRifle __instance) => Instance?.RestoreFor(__instance);
        }
        [HarmonyPatch(typeof(CarriedRifle), nameof(CarriedRifle.Drop))]
        private static class Patch_Drop_Restore
        {
            private static void Prefix(CarriedRifle __instance) => Instance?.RestoreFor(__instance);
        }
        [HarmonyPatch(typeof(WeaponModSystem), nameof(WeaponModSystem.ApplyAttachments))]
        private static class Patch_Attachments_Restore
        {
            private static void Prefix(CarriedRifle rifle) => Instance?.RestoreFor(rifle);
        }
    }
}
