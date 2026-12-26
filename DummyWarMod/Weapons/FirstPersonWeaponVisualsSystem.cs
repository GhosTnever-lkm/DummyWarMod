using System.Collections.Generic;
using CombatSandbox.Demo;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using DummyWarMod.TestLab;
using HarmonyLib;
using UnityEngine;

namespace DummyWarMod.Weapons
{
    /// <summary>Owns only the possessed player's held rifle. Shared catalog assets are never edited.</summary>
    public sealed class FirstPersonWeaponVisualsSystem : MonoBehaviour
    {
        public static FirstPersonWeaponVisualsSystem Instance { get; private set; }
        private sealed class Surface
        {
            public Renderer Renderer;
            public Material[] Original, Clones;
            public MaterialPropertyBlock OriginalProperties, WorkingProperties;
            public bool HotMetal;
        }
        private readonly List<Surface> surfaces = new List<Surface>(48);
        private CarriedRifle active;
        private WeaponDef boundDef;
        private Texture2D microNormal;
        private float lastShotAt, nextPortWispAt;
        private static readonly int EmissionColor = Shader.PropertyToID("_EmissionColor");
        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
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
        private static bool IsHotMetal(Transform part, Transform rifle)
        {
            for (Transform t = part; t != null && t != rifle; t = t.parent)
            {
                string name = t.name.ToLowerInvariant();
                if (name.Contains("barrel") || name.Contains("muzzle") || name.Contains("suppress")
                    || name.Contains("brake") || name.Contains("dtk")) return true;
            }
            return false;
        }
        private void Bind(CarriedRifle rifle)
        {
            RestoreOriginals();
            active = rifle;
            boundDef = rifle.Def;
            lastShotAt = rifle.LastShotAt;
            WarmupAssets();
            Renderer[] renderers = rifle.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (!(renderer is MeshRenderer) && !(renderer is SkinnedMeshRenderer)) continue;
                // Runtime VFX own their material/property blocks; never polish or heat the cone itself.
                if (renderer.name.StartsWith("DW_")) continue;
                string name = renderer.name.ToLowerInvariant();
                if (name.Contains("lens") || name.Contains("glass") || name.Contains("dot")) continue;
                Material[] original = renderer.sharedMaterials;
                if (original == null || original.Length == 0) continue;
                var surface = new Surface { Renderer = renderer, Original = original, Clones = new Material[original.Length],
                    OriginalProperties = new MaterialPropertyBlock(), WorkingProperties = new MaterialPropertyBlock(),
                    HotMetal = IsHotMetal(renderer.transform, rifle.transform) };
                renderer.GetPropertyBlock(surface.OriginalProperties);
                renderer.GetPropertyBlock(surface.WorkingProperties);
                for (int m = 0; m < original.Length; m++)
                {
                    if (original[m] == null) continue;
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
                    if (surface.HotMetal && clone.HasProperty("_EmissionColor")) clone.EnableKeyword("_EMISSION");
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
                    if (surface.Clones[m] != null) Destroy(surface.Clones[m]);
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
            MuzzleDeviceClass device = active.Def.Suppressed ? MuzzleDeviceClass.Suppressor : MuzzleDeviceClass.MuzzleBrakeDtk;
            WeaponHeatGlowSpec glow = GraphicsVfxModel.EvaluateWeaponHeatGlow(device, active.Heat);
            Color emission = new Color(glow.R * glow.Intensity, glow.G * glow.Intensity, glow.B * glow.Intensity, 1f);
            for (int i = 0; i < surfaces.Count; i++)
            {
                Surface surface = surfaces[i];
                if (!surface.HotMetal || surface.Renderer == null) continue;
                surface.WorkingProperties.SetColor(EmissionColor, emission);
                surface.Renderer.SetPropertyBlock(surface.WorkingProperties);
            }
            if (active.LastShotAt != lastShotAt)
            {
                lastShotAt = active.LastShotAt;
                if (Time.time >= nextPortWispAt && ShotEffects.Instance != null)
                {
                    nextPortWispAt = Time.time + 0.12f;
                    ShotEffects.Instance.Wisp(active.EjectionPort, 0.15f + active.Heat * 0.45f);
                }
            }
        }
        private void OnDisable() => RestoreOriginals();
        private void OnDestroy()
        {
            RestoreOriginals();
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
