using System;
using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Civilians;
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
    ///   vehicles, capture zones, civilians, smoke grenades (SmokeScreen), and map boundaries ("Map edge (invisible)") 100% intact!
    /// - Caps Camera.farClipPlane cleanly after Atmosphere.Start tries to force 1600m, and restores original shadows/probes/clip in Vanilla!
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
        private readonly List<ReflectionProbe> skyProbes = new List<ReflectionProbe>(4);
        private readonly List<CachedMesh> sceneMeshes = new List<CachedMesh>(512);

        // Persisted per scene (NOT wiped on pass-2 rescan) so original shadows & farClip can always be restored cleanly!
        private readonly Dictionary<int, ShadowCastingMode> originalShadows = new Dictionary<int, ShadowCastingMode>(512);
        private readonly HashSet<int> seenSmokeObjIds = new HashSet<int>();
        private readonly HashSet<int> seenSmokePsIds = new HashSet<int>();
        private readonly HashSet<int> seenSceneryObjIds = new HashSet<int>();
        private readonly HashSet<int> seenProbeIds = new HashSet<int>();

        private bool scanned;
        private float nextScanAt;
        private int scanPassesRemaining;
        private float vanillaFarClip = -1f;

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
            originalShadows.Clear();
            vanillaFarClip = -1f;
            scanned = false;
            scanPassesRemaining = 2; // Scan at +0.45s and again at +2.0s after Atmosphere/Panorama finish building!
            nextScanAt = Time.unscaledTime + 0.45f;
        }

        private void ClearCaches()
        {
            distantSmokeObjects.Clear();
            distantSmokeParticles.Clear();
            distantSceneryObjects.Clear();
            skyProbes.Clear();
            sceneMeshes.Clear();
            seenSmokeObjIds.Clear();
            seenSmokePsIds.Clear();
            seenSceneryObjIds.Clear();
            seenProbeIds.Clear();
            CulledSmokeCount = 0;
            CulledSceneryCount = 0;
            CulledClutterCount = 0;
            StrippedShadowCount = 0;
        }

        private void AddSmokeObject(GameObject go)
        {
            if (go != null && seenSmokeObjIds.Add(go.GetInstanceID()))
            {
                distantSmokeObjects.Add(go);
            }
        }

        private void AddSmokeParticle(ParticleSystem ps)
        {
            if (ps != null && seenSmokePsIds.Add(ps.GetInstanceID()))
            {
                distantSmokeParticles.Add(ps);
            }
        }

        private void AddSceneryObject(GameObject go)
        {
            if (go != null && seenSceneryObjIds.Add(go.GetInstanceID()))
            {
                distantSceneryObjects.Add(go);
            }
        }

        private void AddSkyProbe(ReflectionProbe rp)
        {
            if (rp != null && seenProbeIds.Add(rp.GetInstanceID()))
            {
                skyProbes.Add(rp);
            }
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
            Atmosphere[] atmos = FindObjectsByType<Atmosphere>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < atmos.Length; i++)
            {
                Atmosphere a = atmos[i];
                if (a == null) continue;
                Transform smokeTf = a.transform.Find("Distant smoke");
                if (smokeTf != null)
                {
                    AddSmokeObject(smokeTf.gameObject);
                    ParticleSystem[] pss = smokeTf.GetComponentsInChildren<ParticleSystem>(true);
                    for (int k = 0; k < pss.Length; k++) AddSmokeParticle(pss[k]);
                }

                Transform birdsTf = a.transform.Find("Birds");
                if (birdsTf != null) AddSceneryObject(birdsTf.gameObject);

                Transform cityTf = a.transform.Find("Distant city");
                if (cityTf != null) AddSceneryObject(cityTf.gameObject);

                Transform reflTf = a.transform.Find("Sky reflection");
                if (reflTf != null)
                {
                    AddSkyProbe(reflTf.GetComponent<ReflectionProbe>());
                }
            }

            // 2. DistantWar (1200-particle "Distant dust and smoke", "Ash", "Distant flashes", distant rockets!)
            // Use FindObjectsInactive.Include so objects disabled by Patch_DistantWar_Start or Pass 1 stay tracked!
            // NOTE: Never call StopAllCoroutines (stripped in Unity 2022.3.22f1); disabling GameObject halts coroutines cleanly!
            DistantWar[] dws = FindObjectsByType<DistantWar>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < dws.Length; i++)
            {
                if (dws[i] == null) continue;
                AddSmokeObject(dws[i].gameObject);
                ParticleSystem[] pss = dws[i].GetComponentsInChildren<ParticleSystem>(true);
                for (int k = 0; k < pss.Length; k++) AddSmokeParticle(pss[k]);
            }

            // 3. RoomDust & standalone FlyingBird objects (include inactive so Pass 2 never loses them)
            RoomDust[] dusts = FindObjectsByType<RoomDust>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < dusts.Length; i++)
            {
                if (dusts[i] == null) continue;
                AddSceneryObject(dusts[i].gameObject);
                ParticleSystem[] pss = dusts[i].GetComponentsInChildren<ParticleSystem>(true);
                for (int k = 0; k < pss.Length; k++) AddSmokeParticle(pss[k]);
            }

            FlyingBird[] birds = FindObjectsByType<FlyingBird>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < birds.Length; i++)
            {
                if (birds[i] != null) AddSceneryObject(birds[i].gameObject);
            }

            // 4. Panorama distant town & country meshes (NEVER touch "Map edge (invisible)" or "Panorama land"!)
            Panorama[] pans = FindObjectsByType<Panorama>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < pans.Length; i++)
            {
                if (pans[i] == null) continue;
                Transform pt = pans[i].transform.Find("Panorama town");
                if (pt != null) AddSceneryObject(pt.gameObject);
                Transform pc = pans[i].transform.Find("Panorama country");
                if (pc != null) AddSceneryObject(pc.gameObject);
            }

            // 5. Any remaining environmental smoke/plume ParticleSystems (strictly sparing ShotEffects, RocketEffects, SmokeScreen!)
            ParticleSystem[] allPs = FindObjectsByType<ParticleSystem>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < allPs.Length; i++)
            {
                ParticleSystem ps = allPs[i];
                if (ps == null || seenSmokePsIds.Contains(ps.GetInstanceID())) continue;
                bool isCombatVfx = false;
                bool isSmokeGrenade = false;
                for (Transform cur = ps.transform; cur != null; cur = cur.parent)
                {
                    if (cur.GetComponent<ShotEffects>() != null || cur.GetComponent<RocketEffects>() != null)
                    {
                        isCombatVfx = true;
                        break;
                    }
                    if (cur.GetComponent<SmokeScreen>() != null)
                    {
                        isSmokeGrenade = true;
                        break;
                    }
                }
                string parentName = ps.transform.parent != null ? ps.transform.parent.name : "";
                MapOptCategory cat = MapOptModel.ClassifyParticleSystem(ps.name, parentName, isCombatVfx, isSmokeGrenade);
                if (cat == MapOptCategory.CullDistantSmoke || cat == MapOptCategory.CullDistantScenery)
                {
                    AddSmokeParticle(ps);
                }
            }

            // 6. Scene MeshRenderers (active GameObjects only so pooled inactive markers/stumps are untouched;
            //    mr.enabled = false keeps GameObject active so Pass 2 always finds them!)
            MeshRenderer[] renderers = FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None);
            for (int i = 0; i < renderers.Length; i++)
            {
                MeshRenderer mr = renderers[i];
                if (mr == null) continue;
                string mrName = mr.name;
                if (mrName.StartsWith("Mod", StringComparison.Ordinal)) continue;

                Transform rootTf = mr.transform;
                while (rootTf.parent != null) rootTf = rootTf.parent;
                if (rootTf != null && rootTf.name.StartsWith("DummyWar", StringComparison.Ordinal))
                    continue;

                if (mr.GetComponentInParent<RagdollBody>() != null
                    || mr.GetComponentInParent<CarriedRifle>() != null
                    || mr.GetComponentInParent<Vehicle>() != null
                    || mr.GetComponentInParent<AirDrone>() != null
                    || mr.GetComponentInParent<CapturePoint>() != null
                    || mr.GetComponentInParent<Grenade>() != null
                    || mr.GetComponentInParent<CivilianAgent>() != null)
                    continue;

                string pName = mr.transform.parent != null ? mr.transform.parent.name : "";
                bool hasCol = mr.GetComponent<Collider>() != null;
                Vector3 sz = mr.bounds.size;
                float maxExt = Mathf.Max(sz.x, Mathf.Max(sz.y, sz.z));

                MapOptCategory cat = MapOptModel.ClassifySceneMesh(mrName, pName, hasCol, maxExt, false, false);
                if (cat != MapOptCategory.KeepTactical)
                {
                    int mrId = mr.GetInstanceID();
                    if (!originalShadows.TryGetValue(mrId, out ShadowCastingMode origShadows))
                    {
                        origShadows = mr.shadowCastingMode;
                        originalShadows[mrId] = origShadows;
                    }
                    sceneMeshes.Add(new CachedMesh
                    {
                        Renderer = mr,
                        Category = cat,
                        OrigShadows = origShadows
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

            bool disableProbe = ModConfig.DisableReflectionProbe.Value;
            for (int i = skyProbes.Count - 1; i >= 0; i--)
            {
                ReflectionProbe rp = skyProbes[i];
                if (rp == null) { skyProbes.RemoveAt(i); continue; }
                if (rp.enabled == disableProbe) rp.enabled = !disableProbe;
            }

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

            // Override Atmosphere.Start's forced 1600m farClipPlane (and restore vanilla clip when returning to Level 0 / Auto)!
            Camera main = (BattleDirector.Instance != null && BattleDirector.Instance.View != null)
                ? BattleDirector.Instance.View
                : Camera.main;
            if (main != null)
            {
                if (vanillaFarClip < 0f) vanillaFarClip = main.farClipPlane;
                float recFar = MapOptModel.RecommendedFarClip(effLevel, ModConfig.FarClipPlane.Value);
                float targetFar = recFar >= 150f ? recFar : vanillaFarClip;
                if (targetFar >= 150f && Mathf.Abs(main.farClipPlane - targetFar) > 0.5f)
                {
                    main.farClipPlane = targetFar;
                }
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
