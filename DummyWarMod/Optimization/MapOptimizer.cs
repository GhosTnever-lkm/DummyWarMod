using System;
using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Optimization
{
    /// <summary>
    /// Deep Map Optimizer:
    /// - Eliminates heavy distant smoke columns, DistantWar 1200-particle dust/smoke/ash/flashes, RoomDust, and Birds
    ///   (properly calling StopEmittingAndClear + disabling renderers/objects so ZERO prewarmed billboards remain!).
    /// - Removes unneeded distant horizon clutter (Distant city, Panorama town/country) & tiny non-collider clutter in Aggressive mode.
    /// - Strips shadow casting from small decorative props (<1.75m) while keeping all tactical cover, walls, buildings,
    ///   vehicles, smoke grenades (SmokeScreen), and map boundaries ("Map edge (invisible)") 100% intact!
    /// - Caps Camera.farClipPlane cleanly after Atmosphere.Start tries to force 1600m!
    /// </summary>
    public sealed class MapOptimizer : MonoBehaviour
    {
        public static MapOptimizer Instance { get; private set; }

        public int CulledSmokeCount { get; private set; }
        public int CulledSceneryCount { get; private set; }
        public int CulledClutterCount { get; private set; }
        public int StrippedShadowCount { get; private set; }

        private struct CachedMesh
        {
            public MeshRenderer Renderer;
            public MapOptCategory Category;
            public ShadowCastingMode OrigShadows;
        }

        private readonly List<GameObject> distantSmokeObjects = new List<GameObject>(32);
        private readonly List<ParticleSystem> distantSmokeParticles = new List<ParticleSystem>(64);
        private readonly List<GameObject> distantSceneryObjects = new List<GameObject>(32);
        private readonly List<CachedMesh> sceneMeshes = new List<CachedMesh>(512);

        private bool scanned;
        private float nextScanAt;
        private int scanPassesRemaining;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;
            ModConfig.OnOptimizationChanged += ApplyMapOptimization;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            ModConfig.OnOptimizationChanged -= ApplyMapOptimization;
            if (Instance == this) Instance = null;
        }

        private void OnSceneLoaded(Scene s, LoadSceneMode m)
        {
            ClearCaches();
            scanned = false;
            scanPassesRemaining = 2; // Scan at +0.45s and again at +2.0s after Atmosphere/Panorama finish building!
            nextScanAt = Time.unscaledTime + 0.45f;
        }

        private void ClearCaches()
        {
            distantSmokeObjects.Clear();
            distantSmokeParticles.Clear();
            distantSceneryObjects.Clear();
            sceneMeshes.Clear();
            CulledSmokeCount = 0;
            CulledSceneryCount = 0;
            CulledClutterCount = 0;
            StrippedShadowCount = 0;
        }

        private void Update()
        {
            if (scanPassesRemaining > 0 && Time.unscaledTime >= nextScanAt)
            {
                scanPassesRemaining--;
                nextScanAt = Time.unscaledTime + 1.55f;
                ScanAndOptimize();
            }
        }

        public void RequestImmediateRescan()
        {
            scanPassesRemaining = 1;
            nextScanAt = Time.unscaledTime + 0.10f;
        }

        public void ScanAndOptimize()
        {
            ClearCaches();
            scanned = true;

            // 1. Atmosphere children: "Distant smoke", "Birds", "Distant city", "Sky reflection"
            Atmosphere[] atmos = FindObjectsByType<Atmosphere>(FindObjectsSortMode.None);
            for (int i = 0; i < atmos.Length; i++)
            {
                Atmosphere a = atmos[i];
                if (a == null) continue;
                Transform smokeTf = a.transform.Find("Distant smoke");
                if (smokeTf != null)
                {
                    distantSmokeObjects.Add(smokeTf.gameObject);
                    ParticleSystem[] pss = smokeTf.GetComponentsInChildren<ParticleSystem>(true);
                    for (int k = 0; k < pss.Length; k++) if (pss[k] != null) distantSmokeParticles.Add(pss[k]);
                }

                Transform birdsTf = a.transform.Find("Birds");
                if (birdsTf != null) distantSceneryObjects.Add(birdsTf.gameObject);

                Transform cityTf = a.transform.Find("Distant city");
                if (cityTf != null) distantSceneryObjects.Add(cityTf.gameObject);

                Transform reflTf = a.transform.Find("Sky reflection");
                if (reflTf != null && ModConfig.DisableReflectionProbe.Value)
                {
                    ReflectionProbe rp = reflTf.GetComponent<ReflectionProbe>();
                    if (rp != null) rp.enabled = false;
                }
            }

            // 2. DistantWar (1200-particle "Distant dust and smoke", "Ash", "Distant flashes", distant rockets!)
            // NOTE: Never call StopAllCoroutines (stripped in Unity 2022.3.22f1); disabling GameObject halts coroutines cleanly!
            DistantWar[] dws = FindObjectsByType<DistantWar>(FindObjectsSortMode.None);
            for (int i = 0; i < dws.Length; i++)
            {
                if (dws[i] == null) continue;
                distantSmokeObjects.Add(dws[i].gameObject);
                ParticleSystem[] pss = dws[i].GetComponentsInChildren<ParticleSystem>(true);
                for (int k = 0; k < pss.Length; k++) if (pss[k] != null) distantSmokeParticles.Add(pss[k]);
            }

            // 3. RoomDust
            RoomDust[] dusts = FindObjectsByType<RoomDust>(FindObjectsSortMode.None);
            for (int i = 0; i < dusts.Length; i++)
            {
                if (dusts[i] == null) continue;
                distantSceneryObjects.Add(dusts[i].gameObject);
                ParticleSystem[] pss = dusts[i].GetComponentsInChildren<ParticleSystem>(true);
                for (int k = 0; k < pss.Length; k++) if (pss[k] != null) distantSmokeParticles.Add(pss[k]);
            }

            // 4. Panorama distant town & country meshes (NEVER touch "Map edge (invisible)" or "Panorama land"!)
            Panorama[] pans = FindObjectsByType<Panorama>(FindObjectsSortMode.None);
            for (int i = 0; i < pans.Length; i++)
            {
                if (pans[i] == null) continue;
                Transform pt = pans[i].transform.Find("Panorama town");
                if (pt != null) distantSceneryObjects.Add(pt.gameObject);
                Transform pc = pans[i].transform.Find("Panorama country");
                if (pc != null) distantSceneryObjects.Add(pc.gameObject);
            }

            // 5. Any remaining environmental smoke/plume ParticleSystems (strictly sparing ShotEffects, RocketEffects, SmokeScreen!)
            ParticleSystem[] allPs = FindObjectsByType<ParticleSystem>(FindObjectsSortMode.None);
            for (int i = 0; i < allPs.Length; i++)
            {
                ParticleSystem ps = allPs[i];
                if (ps == null || distantSmokeParticles.Contains(ps)) continue;
                bool isCombatVfx = ps.GetComponentInParent<ShotEffects>() != null || ps.GetComponentInParent<RocketEffects>() != null;
                bool isSmokeGrenade = ps.GetComponentInParent<SmokeScreen>() != null;
                string parentName = ps.transform.parent != null ? ps.transform.parent.name : "";
                MapOptCategory cat = MapOptModel.ClassifyParticleSystem(ps.name, parentName, isCombatVfx, isSmokeGrenade);
                if (cat == MapOptCategory.CullDistantSmoke || cat == MapOptCategory.CullDistantScenery)
                {
                    distantSmokeParticles.Add(ps);
                }
            }

            // 6. Scene MeshRenderers (clutter & small-prop shadow stripping — never touching units/weapons/vehicles/TestRoom!)
            MeshRenderer[] renderers = FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None);
            for (int i = 0; i < renderers.Length; i++)
            {
                MeshRenderer mr = renderers[i];
                if (mr == null) continue;
                if (mr.GetComponentInParent<RagdollBody>() != null
                    || mr.GetComponentInParent<CarriedRifle>() != null
                    || mr.GetComponentInParent<Vehicle>() != null
                    || mr.GetComponentInParent<AirDrone>() != null)
                    continue;

                string pName = mr.transform.parent != null ? mr.transform.parent.name : "";
                Transform rootTf = mr.transform;
                while (rootTf.parent != null) rootTf = rootTf.parent;
                bool isTestRoom = rootTf != null && rootTf.name == "DummyWar_CqbTestRoom";
                bool hasCol = mr.GetComponent<Collider>() != null;
                Vector3 sz = mr.bounds.size;
                float maxExt = Mathf.Max(sz.x, Mathf.Max(sz.y, sz.z));

                MapOptCategory cat = MapOptModel.ClassifySceneMesh(mr.name, pName, hasCol, maxExt, false, isTestRoom);
                if (cat != MapOptCategory.KeepTactical)
                {
                    sceneMeshes.Add(new CachedMesh
                    {
                        Renderer = mr,
                        Category = cat,
                        OrigShadows = mr.shadowCastingMode
                    });
                }
            }

            ApplyMapOptimization();
        }

        public void ApplyMapOptimization()
        {
            if (!scanned) return;

            int level = ModConfig.MapOptimizationLevel.Value;
            bool decorOff = ModConfig.DisableDecorVfx.Value;
            int effLevel = decorOff ? Mathf.Max(level, 1) : level;
            bool hideGrass = ModConfig.HideGrassAndWeeds.Value;

            int smokeCulled = 0;
            int sceneryCulled = 0;
            int clutterCulled = 0;
            int shadowStripped = 0;

            bool killSmoke = MapOptModel.ShouldDisableCategory(MapOptCategory.CullDistantSmoke, effLevel, hideGrass);
            for (int i = distantSmokeParticles.Count - 1; i >= 0; i--)
            {
                ParticleSystem ps = distantSmokeParticles[i];
                if (ps == null) { distantSmokeParticles.RemoveAt(i); continue; }
                var em = ps.emission;
                var pr = ps.GetComponent<ParticleSystemRenderer>();
                if (killSmoke)
                {
                    em.enabled = false;
                    ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                    if (pr != null) pr.enabled = false;
                    smokeCulled++;
                }
                else
                {
                    em.enabled = true;
                    if (pr != null) pr.enabled = true;
                    ps.Play(true);
                }
            }

            for (int i = distantSmokeObjects.Count - 1; i >= 0; i--)
            {
                GameObject go = distantSmokeObjects[i];
                if (go == null) { distantSmokeObjects.RemoveAt(i); continue; }
                if (go.activeSelf == killSmoke) go.SetActive(!killSmoke);
                if (killSmoke) smokeCulled++;
            }

            // Birds & RoomDust disabled already at Level 1; Distant City / Panorama Town disabled at Level 2!
            bool killFarScenery = MapOptModel.ShouldDisableCategory(MapOptCategory.CullDistantScenery, effLevel, hideGrass);
            for (int i = distantSceneryObjects.Count - 1; i >= 0; i--)
            {
                GameObject go = distantSceneryObjects[i];
                if (go == null) { distantSceneryObjects.RemoveAt(i); continue; }
                string lower = go.name.ToLowerInvariant();
                bool isAlwaysLightKill = lower.Contains("bird") || lower.Contains("roomdust");
                bool disable = isAlwaysLightKill ? (effLevel >= 1) : killFarScenery;
                if (go.activeSelf == disable) go.SetActive(!disable);
                if (disable) sceneryCulled++;
            }

            for (int i = sceneMeshes.Count - 1; i >= 0; i--)
            {
                CachedMesh cm = sceneMeshes[i];
                if (cm.Renderer == null) { sceneMeshes.RemoveAt(i); continue; }

                bool disableMesh = MapOptModel.ShouldDisableCategory(cm.Category, effLevel, hideGrass);
                if (cm.Renderer.enabled == disableMesh)
                {
                    cm.Renderer.enabled = !disableMesh;
                }
                if (disableMesh)
                {
                    if (cm.Category == MapOptCategory.CullDistantScenery) sceneryCulled++;
                    else clutterCulled++;
                }
                else if (MapOptModel.ShouldStripShadows(cm.Category, effLevel))
                {
                    if (cm.Renderer.shadowCastingMode != ShadowCastingMode.Off)
                    {
                        cm.Renderer.shadowCastingMode = ShadowCastingMode.Off;
                    }
                    shadowStripped++;
                }
                else if (effLevel == 0 && cm.Renderer.shadowCastingMode != cm.OrigShadows)
                {
                    cm.Renderer.shadowCastingMode = cm.OrigShadows;
                }
            }

            // Override Atmosphere.Start's forced 1600m farClipPlane!
            float recFar = MapOptModel.RecommendedFarClip(effLevel, ModConfig.FarClipPlane.Value);
            if (recFar >= 150f)
            {
                Camera main = (BattleDirector.Instance != null && BattleDirector.Instance.View != null)
                    ? BattleDirector.Instance.View
                    : Camera.main;
                if (main != null) main.farClipPlane = recFar;
            }

            CulledSmokeCount = smokeCulled;
            CulledSceneryCount = sceneryCulled;
            CulledClutterCount = clutterCulled;
            StrippedShadowCount = shadowStripped;
            TacticalTelemetry.MapSmokeCulled = smokeCulled;
            TacticalTelemetry.MapObjectsCulled = sceneryCulled + clutterCulled;
        }

        // Prevent Atmosphere.Start from re-expanding farClipPlane to 1600m and immediately trigger rescan
        [HarmonyPatch(typeof(Atmosphere), "Start")]
        private static class Patch_Atmosphere_Start
        {
            private static void Postfix()
            {
                Instance?.RequestImmediateRescan();
            }
        }

        [HarmonyPatch(typeof(DistantWar), "Start")]
        private static class Patch_DistantWar_Start
        {
            private static void Postfix(DistantWar __instance)
            {
                if (__instance == null) return;
                if (ModConfig.MapOptimizationLevel.Value >= 1 || ModConfig.DisableDecorVfx.Value)
                {
                    ParticleSystem[] pss = __instance.GetComponentsInChildren<ParticleSystem>(true);
                    for (int i = 0; i < pss.Length; i++)
                    {
                        if (pss[i] != null) pss[i].Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                    }
                    __instance.gameObject.SetActive(false);
                }
            }
        }
    }
}
