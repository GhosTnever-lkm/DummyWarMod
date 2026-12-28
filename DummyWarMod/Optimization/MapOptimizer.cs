using System;
using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Civilians;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using DummyWarMod.Weapons;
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
        public int CurrentLightingMode { get; private set; }

        private struct CachedMesh
        {
            public MeshRenderer Renderer;
            public MapOptCategory Category;
            public ShadowCastingMode OrigShadows;
        }

        private struct OrigAtmosphereState
        {
            public Color Zenith;
            public Color Horizon;
            public Color Dust;
            public float Exposure;
            public float CloudCover;
        }

        private struct OrigLightState
        {
            public float Intensity;
            public Color Color;
            public Quaternion Rotation;
            public float ShadowStrength;
        }

        private readonly List<GameObject> distantSmokeObjects = new List<GameObject>(32);
        private readonly List<ParticleSystem> distantSmokeParticles = new List<ParticleSystem>(64);
        private readonly List<GameObject> distantSceneryObjects = new List<GameObject>(32);
        private readonly List<ReflectionProbe> skyProbes = new List<ReflectionProbe>(4);
        private readonly List<Atmosphere> cachedAtmospheres = new List<Atmosphere>(4);
        private readonly List<Light> cachedSunLights = new List<Light>(4);
        private readonly List<CachedMesh> sceneMeshes = new List<CachedMesh>(512);

        // Persisted per scene (NOT wiped on pass-2 rescan) so original shadows, lighting & farClip can always be restored cleanly!
        private readonly Dictionary<int, ShadowCastingMode> originalShadows = new Dictionary<int, ShadowCastingMode>(512);
        private readonly Dictionary<int, OrigAtmosphereState> origAtmospheres = new Dictionary<int, OrigAtmosphereState>(4);
        private readonly Dictionary<int, OrigLightState> origLights = new Dictionary<int, OrigLightState>(8);
        private struct OriginalSkyProbe
        {
            public ReflectionProbe Probe;
            public bool Enabled;
        }
        private readonly Dictionary<int, OriginalSkyProbe> origSkyProbes = new Dictionary<int, OriginalSkyProbe>(4);
        private readonly HashSet<int> seenSmokeObjIds = new HashSet<int>();
        private readonly HashSet<int> seenSmokePsIds = new HashSet<int>();
        private readonly HashSet<int> seenSceneryObjIds = new HashSet<int>();
        private readonly HashSet<int> seenProbeIds = new HashSet<int>();
        private readonly HashSet<int> seenAtmosIds = new HashSet<int>();
        private readonly HashSet<int> seenSunIds = new HashSet<int>();

        private bool scanned;
        private float nextScanAt;
        private int scanPassesRemaining;
        private float vanillaFarClip = -1f;

        private bool hasCapturedDayRenderSettings;
        private AmbientMode origAmbientMode;
        private float origAmbientIntensity = 1f;
        private Color origAmbientLight = new Color(0.5f, 0.5f, 0.5f, 1f);
        private Color origFogColor = new Color(0.5f, 0.5f, 0.5f, 1f);
        private bool origFogEnabled;
        private bool applyingLighting;
        private ReflectionProbe oneShotSky;
        private int reflectionLighting = -1;
        private WeatherMode reflectionWeather;
        private bool reflectionShadowsOff;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;
            ModConfig.OnOptimizationChanged += ApplyMapOptimization;
        }

        private void OnDestroy()
        {
            RestoreSkyProbeStates();
            ReleaseOneShotSky();
            for (int i = 0; i < cachedSunLights.Count; i++)
            {
                Light l = cachedSunLights[i];
                if (l != null && origLights.TryGetValue(l.GetInstanceID(), out OrigLightState original))
                {
                    l.transform.rotation = original.Rotation;
                    l.shadowStrength = original.ShadowStrength;
                }
            }
            SceneManager.sceneLoaded -= OnSceneLoaded;
            ModConfig.OnOptimizationChanged -= ApplyMapOptimization;
            if (Instance == this) Instance = null;
        }

        private void OnSceneLoaded(Scene s, LoadSceneMode m)
        {
            RestoreSkyProbeStates();
            ReleaseOneShotSky();
            ClearCaches();
            originalShadows.Clear();
            origAtmospheres.Clear();
            origLights.Clear();
            hasCapturedDayRenderSettings = false;
            vanillaFarClip = -1f;
            CurrentLightingMode = 0;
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
            cachedAtmospheres.Clear();
            cachedSunLights.Clear();
            sceneMeshes.Clear();
            seenSmokeObjIds.Clear();
            seenSmokePsIds.Clear();
            seenSceneryObjIds.Clear();
            seenProbeIds.Clear();
            seenAtmosIds.Clear();
            seenSunIds.Clear();
            CulledSmokeCount = 0;
            CulledSceneryCount = 0;
            CulledClutterCount = 0;
            StrippedShadowCount = 0;
        }

        private static readonly System.Reflection.FieldInfo fiRoomDustSpecks = AccessTools.Field(typeof(RoomDust), "specks");
        private static readonly System.Reflection.FieldInfo fiRoomDustHaze = AccessTools.Field(typeof(RoomDust), "haze");

        /// <summary>
        /// Guards core gameplay/engine GameObjects (ReconstructionDemo, Ballistics, Acoustics, BattleDirector,
        /// ShotEffects, etc.) from ever being deactivated by scenery/smoke culling!
        /// RoomDust is attached directly onto ReconstructionDemo.gameObject in vanilla, so disabling RoomDust.gameObject
        /// would kill Ballistics.Update(), Acoustics.Update(), and ReconstructionDemo.Update()!
        /// </summary>
        private static bool IsCriticalCoreObject(GameObject go)
        {
            if (go == null) return true;
            return go.GetComponent<ReconstructionDemo>() != null
                || go.GetComponent<Ballistics>() != null
                || go.GetComponent<Acoustics>() != null
                || go.GetComponent<BattleDirector>() != null
                || go.GetComponent<CasingSystem>() != null
                || go.GetComponent<LoadGovernor>() != null
                || go.GetComponent<ShotEffects>() != null
                || go.GetComponent<RocketEffects>() != null;
        }

        private void AddSmokeObject(GameObject go)
        {
            if (go != null && !IsCriticalCoreObject(go) && seenSmokeObjIds.Add(go.GetInstanceID()))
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
            if (go != null && !IsCriticalCoreObject(go) && seenSceneryObjIds.Add(go.GetInstanceID()))
            {
                distantSceneryObjects.Add(go);
            }
        }

        private void AddSkyProbe(ReflectionProbe rp)
        {
            if (rp == null || rp == oneShotSky) return;
            int id = rp.GetInstanceID();
            if (!seenProbeIds.Add(id)) return;
            // Rescans reset the discovery list, not the first observed state.
            if (!origSkyProbes.TryGetValue(id, out OriginalSkyProbe original)
                || original.Probe == null || original.Probe != rp)
            {
                origSkyProbes[id] = new OriginalSkyProbe { Probe = rp, Enabled = rp.enabled };
            }
            skyProbes.Add(rp);
        }

        private void RestoreSkyProbeStates()
        {
            foreach (OriginalSkyProbe original in origSkyProbes.Values)
            {
                ReflectionProbe rp = original.Probe;
                if (rp != null && rp != oneShotSky && rp.enabled != original.Enabled)
                    rp.enabled = original.Enabled;
            }
            origSkyProbes.Clear();
        }

        private void TrackAtmosphere(Atmosphere a)
        {
            if (a == null) return;
            int id = a.GetInstanceID();
            if (!origAtmospheres.ContainsKey(id))
            {
                origAtmospheres[id] = new OrigAtmosphereState
                {
                    Zenith = a.Zenith,
                    Horizon = a.Horizon,
                    Dust = a.Dust,
                    Exposure = a.Exposure,
                    CloudCover = a.CloudCover
                };
            }
            if (seenAtmosIds.Add(id))
            {
                cachedAtmospheres.Add(a);
            }
        }

        private void TrackSunLight(Light l)
        {
            if (l == null || l.type != LightType.Directional) return;
            int id = l.GetInstanceID();
            if (!origLights.ContainsKey(id))
            {
                origLights[id] = new OrigLightState
                {
                    Intensity = l.intensity,
                    Color = l.color,
                    Rotation = l.transform.rotation,
                    ShadowStrength = l.shadowStrength
                };
            }
            if (seenSunIds.Add(id))
            {
                cachedSunLights.Add(l);
            }
        }

        private void CaptureDayRenderSettingsIfNeeded()
        {
            if (hasCapturedDayRenderSettings) return;
            hasCapturedDayRenderSettings = true;
            origAmbientMode = RenderSettings.ambientMode;
            origAmbientIntensity = RenderSettings.ambientIntensity;
            origAmbientLight = RenderSettings.ambientLight;
            origFogColor = RenderSettings.fogColor;
            origFogEnabled = RenderSettings.fog;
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

            // 1. Atmosphere children: "Distant smoke", "Birds", "Distant city", "Sky reflection" + Day sky capture
            CaptureDayRenderSettingsIfNeeded();
            if (RenderSettings.sun != null) TrackSunLight(RenderSettings.sun);
            Light[] allLights = FindObjectsByType<Light>(FindObjectsSortMode.None);
            for (int i = 0; i < allLights.Length; i++)
            {
                if (allLights[i] != null && allLights[i].type == LightType.Directional
                    && allLights[i].gameObject.layer != DummyWarMod.UI.OperatorPreviewStudio.StudioLayer)
                {
                    TrackSunLight(allLights[i]);
                }
            }

            Atmosphere[] atmos = FindObjectsByType<Atmosphere>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < atmos.Length; i++)
            {
                Atmosphere a = atmos[i];
                if (a == null) continue;
                TrackAtmosphere(a);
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
            // CRITICAL: RoomDust is attached to ReconstructionDemo.gameObject alongside Ballistics, Acoustics,
            // CasingSystem, and ShotEffects! NEVER disable dusts[i].gameObject or scan all children — only cull
            // RoomDust's own specks & haze ParticleSystems!
            RoomDust[] dusts = FindObjectsByType<RoomDust>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < dusts.Length; i++)
            {
                if (dusts[i] == null) continue;
                ParticleSystem specks = fiRoomDustSpecks?.GetValue(dusts[i]) as ParticleSystem;
                ParticleSystem haze = fiRoomDustHaze?.GetValue(dusts[i]) as ParticleSystem;
                if (specks != null) AddSmokeParticle(specks);
                if (haze != null) AddSmokeParticle(haze);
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
            ApplyLightingMode();
            if (!scanned) return;

            int level = ModConfig.MapOptimizationLevel.Value;
            bool decorOff = ModConfig.DisableDecorVfx.Value;
            int effLevel = decorOff ? Mathf.Max(level, 1) : level;
            bool hideGrass = ModConfig.HideGrassAndWeeds.Value;

            int smokeCulled = 0;
            int sceneryCulled = 0;
            int clutterCulled = 0;
            int shadowStripped = 0;

            bool disableProbe = ModConfig.DisableReflectionProbe.Value || ModConfig.EnableOneShotSkyReflections.Value;
            for (int i = skyProbes.Count - 1; i >= 0; i--)
            {
                ReflectionProbe rp = skyProbes[i];
                if (rp == null) { skyProbes.RemoveAt(i); continue; }
                if (rp == oneShotSky) continue;
                if (!origSkyProbes.TryGetValue(rp.GetInstanceID(), out OriginalSkyProbe probeState)
                    || probeState.Probe != rp) continue;
                bool desired = !disableProbe && probeState.Enabled;
                if (rp.enabled != desired) rp.enabled = desired;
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
                : ModCameraUtil.GetActiveCamera();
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

        /// <summary>
        /// Applies Day (0) / Dusk (1) / Night (2) battlefield lighting safely using ONLY unstripped Unity 2022.3 APIs
        /// (no RenderSettings.fogDensity/fogStartDistance/fogEndDistance/fogMode/get_skybox!), darkening both
        /// directional sun lights, ambient/fog, and Atmosphere.SkyMaterial while cleanly restoring vanilla Day on mode=0.
        /// </summary>
        public void ApplyLightingMode()
        {
            if (applyingLighting || ThermalScopeEffect.IsNvgOrThermalRendering)
                return;

            int mode = ModConfig.LightingMode != null ? Mathf.Clamp(ModConfig.LightingMode.Value, 0, 2) : 0;
            applyingLighting = true;
            try
            {
                CaptureDayRenderSettingsIfNeeded();
                if (RenderSettings.sun != null) TrackSunLight(RenderSettings.sun);
                if (cachedSunLights.Count == 0)
                {
                    Light[] lights = FindObjectsByType<Light>(FindObjectsSortMode.None);
                    for (int i = 0; i < lights.Length; i++)
                    {
                        if (lights[i] != null && lights[i].type == LightType.Directional
                            && lights[i].gameObject.layer != DummyWarMod.UI.OperatorPreviewStudio.StudioLayer)
                            TrackSunLight(lights[i]);
                    }
                }
                if (cachedAtmospheres.Count == 0)
                {
                    Atmosphere[] atmos = FindObjectsByType<Atmosphere>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                    for (int i = 0; i < atmos.Length; i++)
                    {
                        if (atmos[i] != null) TrackAtmosphere(atmos[i]);
                    }
                }

                WeatherMode activeWeather = DynamicWeatherAndAcousticsSystem.Instance != null
                    ? DynamicWeatherAndAcousticsSystem.Instance.CurrentWeather
                    : WeatherMode.Clear;
                LightingProfile baseProfile = MapOptModel.GetLightingProfile(mode);
                LightingProfile profile = MapOptModel.CombineLightingWithWeather(baseProfile, activeWeather);
                bool hasAtmosphere = cachedAtmospheres.Count > 0;

                bool shadowsOff = ModConfig.ShadowMode != null && ModConfig.ShadowMode.Value == 0;
                ShadowOffLightingScale shScale = GraphicsVfxModel.EvaluateShadowOffLightingScale(shadowsOff);

                if (mode == 0 && activeWeather == WeatherMode.Clear)
                {
                    RenderSettings.ambientMode = origAmbientMode;
                    RenderSettings.ambientIntensity = origAmbientIntensity * shScale.AmbientIntensityScale;
                    RenderSettings.ambientLight = origAmbientLight;
                    RenderSettings.fogColor = origFogColor;
                    RenderSettings.fog = origFogEnabled;

                    for (int i = cachedSunLights.Count - 1; i >= 0; i--)
                    {
                        Light l = cachedSunLights[i];
                        if (l == null) { cachedSunLights.RemoveAt(i); continue; }
                        if (origLights.TryGetValue(l.GetInstanceID(), out OrigLightState orig))
                        {
                            l.intensity = orig.Intensity * shScale.SunIntensityScale;
                            l.color = orig.Color;
                            l.transform.rotation = orig.Rotation;
                            l.shadowStrength = orig.ShadowStrength;
                            if (ModConfig.UltraLookMode.Value == 4) l.shadowStrength = profile.ShadowStrength;
                        }
                    }

                    for (int i = cachedAtmospheres.Count - 1; i >= 0; i--)
                    {
                        Atmosphere a = cachedAtmospheres[i];
                        if (a == null) { cachedAtmospheres.RemoveAt(i); continue; }
                        if (origAtmospheres.TryGetValue(a.GetInstanceID(), out OrigAtmosphereState orig))
                        {
                            a.Zenith = orig.Zenith;
                            a.Horizon = orig.Horizon;
                            a.Dust = orig.Dust;
                            a.Exposure = orig.Exposure;
                            a.CloudCover = orig.CloudCover;
                            InvokeApplySky(a);
                        }
                    }
                }
                else
                {
                    // AmbientMode.Skybox lets Atmosphere Spherical Harmonics light tops from sky and undersides from ground bounce!
                    RenderSettings.ambientMode = hasAtmosphere ? AmbientMode.Skybox : AmbientMode.Flat;
                    RenderSettings.ambientIntensity = (mode == 0 ? origAmbientIntensity * profile.AmbientIntensity : profile.AmbientIntensity) * shScale.AmbientIntensityScale;
                    if (!hasAtmosphere)
                    {
                        RenderSettings.ambientLight = new Color(profile.AmbientR, profile.AmbientG, profile.AmbientB, 1f);
                    }
                    if (mode > 0)
                    {
                        RenderSettings.fogColor = new Color(profile.FogR, profile.FogG, profile.FogB, 1f);
                    }

                    Color sunTint = mode == 0 ? Color.white : new Color(profile.SunR, profile.SunG, profile.SunB, 1f);
                    for (int i = cachedSunLights.Count - 1; i >= 0; i--)
                    {
                        Light l = cachedSunLights[i];
                        if (l == null) { cachedSunLights.RemoveAt(i); continue; }
                        float baseInt = origLights.TryGetValue(l.GetInstanceID(), out OrigLightState orig)
                            ? orig.Intensity
                            : l.intensity;
                        Color baseCol = origLights.TryGetValue(l.GetInstanceID(), out orig) ? orig.Color : l.color;
                        l.intensity = Mathf.Clamp(baseInt * profile.SunIntensityMult, profile.SunIntensityMin, profile.SunIntensityMax) * shScale.SunIntensityScale;
                        l.color = mode == 0 ? baseCol : sunTint;
                        l.shadowStrength = profile.ShadowStrength;
                        if (origLights.TryGetValue(l.GetInstanceID(), out orig))
                        {
                            Vector3 angles = orig.Rotation.eulerAngles;
                            l.transform.rotation = profile.SunPitchDeg < 0f ? orig.Rotation
                                : Quaternion.Euler(profile.SunPitchDeg, angles.y, angles.z);
                        }
                    }

                    Color zenith = new Color(profile.SkyZenithR, profile.SkyZenithG, profile.SkyZenithB, 1f);
                    Color horizon = new Color(profile.SkyHorizonR, profile.SkyHorizonG, profile.SkyHorizonB, 1f);
                    Color dust = new Color(profile.SkyDustR, profile.SkyDustG, profile.SkyDustB, 1f);

                    for (int i = cachedAtmospheres.Count - 1; i >= 0; i--)
                    {
                        Atmosphere a = cachedAtmospheres[i];
                        if (a == null) { cachedAtmospheres.RemoveAt(i); continue; }
                        if (origAtmospheres.TryGetValue(a.GetInstanceID(), out OrigAtmosphereState orig))
                        {
                            if (mode == 0)
                            {
                                a.Zenith = Color.Lerp(orig.Zenith, zenith, activeWeather == WeatherMode.Clear ? 0f : 0.42f);
                                a.Horizon = Color.Lerp(orig.Horizon, horizon, activeWeather == WeatherMode.Clear ? 0f : 0.38f);
                                a.Dust = orig.Dust;
                            }
                            else
                            {
                                a.Zenith = zenith;
                                a.Horizon = horizon;
                                a.Dust = dust;
                            }
                            a.Exposure = Mathf.Max(0.05f, orig.Exposure * profile.SkyExposureMult);
                        }
                        else
                        {
                            if (mode > 0)
                            {
                                a.Zenith = zenith;
                                a.Horizon = horizon;
                                a.Dust = dust;
                            }
                            a.Exposure = Mathf.Max(0.05f, a.Exposure * profile.SkyExposureMult);
                        }
                        a.CloudCover = profile.CloudCover;
                        InvokeApplySky(a);
                    }
                }

                CurrentLightingMode = mode;
                RefreshOneShotSky(profile, activeWeather, shadowsOff);
                DummyWarMod.Maps.TestRoomBuilder.Instance?.RefreshWeatherAndLighting();
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("MapOptimizer.ApplyLightingMode", ex);
            }
            finally
            {
                applyingLighting = false;
            }
        }

        private void ReleaseOneShotSky()
        {
            if (oneShotSky != null) Destroy(oneShotSky.gameObject);
            oneShotSky = null;
            reflectionLighting = -1;
        }

        private void RefreshOneShotSky(LightingProfile profile, WeatherMode weather, bool shadowsOff)
        {
            if (DummyWarMod.TestLab.TestLabConfig.IsHeadless || Application.isBatchMode
                || ModConfig.EnableOneShotSkyReflections == null || !ModConfig.EnableOneShotSkyReflections.Value)
            {
                ReleaseOneShotSky();
                return;
            }
            ShadowOffLightingScale shScale = GraphicsVfxModel.EvaluateShadowOffLightingScale(shadowsOff);
            float targetIntensity = profile.ReflectionIntensity * shScale.ReflectionIntensityScale;
            if (oneShotSky != null && reflectionLighting == (int)profile.Mode && reflectionWeather == weather)
            {
                if (reflectionShadowsOff != shadowsOff)
                {
                    reflectionShadowsOff = shadowsOff;
                    oneShotSky.intensity = targetIntensity;
                }
                return;
            }
            if (oneShotSky == null)
            {
                var go = new GameObject("DummyWar_OneShotSky") { hideFlags = HideFlags.HideAndDontSave };
                oneShotSky = go.AddComponent<ReflectionProbe>();
                oneShotSky.mode = ReflectionProbeMode.Realtime;
                oneShotSky.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
                oneShotSky.timeSlicingMode = ReflectionProbeTimeSlicingMode.IndividualFaces;
                oneShotSky.clearFlags = ReflectionProbeClearFlags.Skybox;
                oneShotSky.cullingMask = 0;
                oneShotSky.resolution = 128;
                oneShotSky.size = new Vector3(4000f, 4000f, 4000f);
                oneShotSky.importance = 100;
            }
            oneShotSky.intensity = targetIntensity;
            reflectionLighting = (int)profile.Mode;
            reflectionWeather = weather;
            reflectionShadowsOff = shadowsOff;
            oneShotSky.RenderProbe(); // only here: one capture per scene or environment change, never Update.
            Plugin.Log?.LogInfo($"[GraphicsOverhaul] OneShotSky capture: mode={profile.Mode} weather={weather} resolution=128 cullingMask=0");
        }

        private static void InvokeApplySky(Atmosphere a)
        {
            if (a == null || TacticalReflectionCache.AtmosphereApplySky == null) return;
            try
            {
                TacticalReflectionCache.AtmosphereApplySky(a);
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("MapOptimizer.InvokeApplySky", ex);
            }
        }

        // Prevent Atmosphere.Start from re-expanding farClipPlane to 1600m or overwriting Dusk/Night sky
        [HarmonyPatch(typeof(Atmosphere), "Start", new Type[0])]
        private static class Patch_Atmosphere_Start
        {
            private static void Postfix(Atmosphere __instance)
            {
                if (Instance == null) return;
                if (__instance != null) Instance.TrackAtmosphere(__instance);
                if (ModConfig.LightingMode != null && ModConfig.LightingMode.Value > 0)
                {
                    Instance.ApplyLightingMode();
                }
                Instance.RequestImmediateRescan();
            }
        }

        // Guard Dusk/Night sun & ambient against UltraLook.Sun(bool) / UltraLook.Restore() overwriting lighting back to Day!
        [HarmonyPatch(typeof(UltraLook), "Sun", new[] { typeof(bool) })]
        private static class Patch_UltraLook_Sun
        {
            private static void Postfix()
            {
                if (Instance != null && ModConfig.LightingMode != null && ModConfig.LightingMode.Value > 0)
                {
                    Instance.ApplyLightingMode();
                }
            }
        }

        [HarmonyPatch(typeof(UltraLook), "Restore", new Type[0])]
        private static class Patch_UltraLook_Restore
        {
            private static void Postfix()
            {
                if (Instance != null && ModConfig.LightingMode != null && ModConfig.LightingMode.Value > 0)
                {
                    Instance.ApplyLightingMode();
                }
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
                    if (!IsCriticalCoreObject(__instance.gameObject))
                    {
                        __instance.gameObject.SetActive(false);
                    }
                }
            }
        }
    }
}
