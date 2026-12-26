using System;
using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Tactics
{
    /// <summary>
    /// Tracks active smoke screens (vanilla SmokeScreen + player tactical smoke grenades [Alt+G])
    /// and provides zero-GC 3D optical concealment checks for CombatBrain.CanSee and AI Vehicles.
    /// </summary>
    public sealed class SmokeConcealmentSystem : MonoBehaviour
    {
        public static SmokeConcealmentSystem Instance { get; private set; }

        private struct CustomSmokeCloud
        {
            public GameObject Go;
            public ParticleSystem Ps;
            public Vector3 Center;
            public float RadiusM;
            public float SpawnedAt;
            public float DurationSec;
            public bool StoppedEmitting;
        }

        private const int MaxClouds = 24;
        private readonly SmokeCloudVolume[] activeVolumes = new SmokeCloudVolume[MaxClouds];
        private int activeCount;

        private readonly List<CustomSmokeCloud> customClouds = new List<CustomSmokeCloud>(12);
        private float nextSyncAt;
        private SmokeScreen[] cachedVanillaScreens = System.Array.Empty<SmokeScreen>();
        private int cachedVanillaScreensFrame = -1;
        private float nextVanillaScreenScanAt;
        private static Texture2D texSmokeSoft;
        private static Material matSmokeParticle;

        public int ActiveSmokeCount => activeCount;
        public bool IsPointInSmoke(Vector3 position)
        {
            if (!IsFinite(position)) return false;
            var point = new SimVec3(position.x, position.y, position.z);
            for (int i = 0; i < activeCount; i++)
                if (activeVolumes[i].Density01 > 0.2f && (point - activeVolumes[i].Center).SqrMagnitude
                    <= activeVolumes[i].RadiusM * activeVolumes[i].RadiusM) return true;
            return false;
        }
        private static bool IsHeadless => DummyWarMod.TestLab.TestLabConfig.IsHeadless || Application.isBatchMode;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            ClearAll();
            if (Instance == this)
            {
                Instance = null;
                if (matSmokeParticle != null) { Destroy(matSmokeParticle); matSmokeParticle = null; }
                if (texSmokeSoft != null) { Destroy(texSmokeSoft); texSmokeSoft = null; }
            }
        }

        private void OnSceneLoaded(Scene s, LoadSceneMode m)
        {
            if (m == LoadSceneMode.Single) ClearAll();
        }

        public void ClearAll()
        {
            activeCount = 0;
            nextSyncAt = 0f;
            cachedVanillaScreens = System.Array.Empty<SmokeScreen>();
            cachedVanillaScreensFrame = -1;
            nextVanillaScreenScanAt = 0f;
            for (int i = 0; i < customClouds.Count; i++)
            {
                if (customClouds[i].Go != null) Destroy(customClouds[i].Go);
            }
            customClouds.Clear();
        }

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        private static bool IsFinite(Vector3 v) => IsFinite(v.x) && IsFinite(v.y) && IsFinite(v.z);

        /// <summary>
        /// Zero-GC optical occlusion check used by CombatBrain.CanSee and TacticalVehicleSystem AI.
        /// </summary>
        private static float GetCurrentWindSpeedMs()
        {
            if (DynamicWeatherAndAcousticsSystem.Instance == null) return 1.8f;
            switch (DynamicWeatherAndAcousticsSystem.Instance.CurrentWeather)
            {
                case WeatherMode.Rain: return 8.5f;
                case WeatherMode.Overcast: return 4.2f;
                case WeatherMode.HeavyFog: return 1.0f;
                default: return 1.8f;
            }
        }

        public bool IsSightBlockedBySmoke(Vector3 from, Vector3 to, bool viewerHasThermal = false)
        {
            return IsSightBlockedBySmoke(from, to, viewerHasThermal, viewerHasNvg: false);
        }

        public bool IsSightBlockedBySmoke(Vector3 from, Vector3 to, bool viewerHasThermal, bool viewerHasNvg)
        {
            if (activeCount <= 0 || !IsFinite(from) || !IsFinite(to)) return false;
            return SmokeConcealmentModel.IsConcealedFromOptics(
                new SimVec3(from.x, from.y, from.z),
                new SimVec3(to.x, to.y, to.z),
                activeVolumes,
                activeCount,
                GetCurrentWindSpeedMs(),
                viewerHasNvg,
                viewerHasThermal);
        }

        /// <summary>
        /// Deploys an instant tactical smoke grenade screen ahead of the player ([Alt+G] or [O] menu).
        /// </summary>
        public void DeployTacticalSmokeAhead()
        {
            Camera cam = ModCameraUtil.GetActiveCamera();
            CombatBrain player = PlayerSandboxController.GetPlayer();
            Vector3 origin = player != null && player.Body != null
                ? player.Body.transform.position
                : (cam != null ? cam.transform.position : Vector3.zero);
            Vector3 fwd = cam != null ? cam.transform.forward : Vector3.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
            fwd.Normalize();

            Vector3 pos = origin + fwd * 8.5f + Vector3.up * 0.6f;
            SpawnCustomSmokeCloud(pos, 5.8f, 22.0f);
            BattleDirector.Instance?.Notice?.Invoke("Дымовая завеса поставлена! Боты и техника не видят сквозь дым (22с).");
        }

        public void SpawnCustomSmokeCloud(Vector3 center, float radiusM, float durationSec)
        {
            if (!IsFinite(center) || !IsFinite(radiusM) || radiusM <= 0.05f || !IsFinite(durationSec) || durationSec <= 0.1f)
                return;
            if (customClouds.Count >= 10)
            {
                if (customClouds[0].Go != null) Destroy(customClouds[0].Go);
                customClouds.RemoveAt(0);
            }

            GameObject go = null;
            ParticleSystem ps = null;
            if (!IsHeadless)
            {
                EnsureVisuals();
                go = new GameObject("DW_TacticalSmokeCloud");
                go.transform.position = center;

                ps = go.AddComponent<ParticleSystem>();
                var main = ps.main;
                main.loop = true;
                main.startLifetime = new ParticleSystem.MinMaxCurve(4.2f, 6.2f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(0.45f, 1.15f);
                main.startSize = new ParticleSystem.MinMaxCurve(radiusM * 0.55f, radiusM * 0.92f);
                main.startRotation = new ParticleSystem.MinMaxCurve(0f, 6.2831853f);
                main.startColor = new ParticleSystem.MinMaxGradient(
                    new Color(0.86f, 0.88f, 0.90f, 0.68f),
                    new Color(0.76f, 0.79f, 0.82f, 0.80f));
                main.gravityModifier = -0.025f;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.maxParticles = 42;

                var emission = ps.emission;
                emission.rateOverTime = 8.5f;

                var shape = ps.shape;
                shape.shapeType = ParticleSystemShapeType.Sphere;
                shape.radius = Mathf.Max(0.4f, radiusM * 0.28f);

                var colLife = ps.colorOverLifetime;
                colLife.enabled = true;
                Gradient grad = new Gradient();
                grad.SetKeys(
                    new[] { new GradientColorKey(new Color(0.90f, 0.91f, 0.93f), 0f), new GradientColorKey(new Color(0.78f, 0.80f, 0.83f), 1f) },
                    new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.76f, 0.16f), new GradientAlphaKey(0.60f, 0.72f), new GradientAlphaKey(0f, 1f) });
                colLife.color = new ParticleSystem.MinMaxGradient(grad);

                var sizeLife = ps.sizeOverLifetime;
                sizeLife.enabled = true;
                AnimationCurve scCurve = new AnimationCurve(
                    new Keyframe(0f, 0.48f),
                    new Keyframe(0.35f, 0.95f),
                    new Keyframe(1f, 1.38f));
                sizeLife.size = new ParticleSystem.MinMaxCurve(1f, scCurve);

                var rotLife = ps.rotationOverLifetime;
                rotLife.enabled = true;
                rotLife.z = new ParticleSystem.MinMaxCurve(-0.22f, 0.22f);

                ParticleSystemRenderer psr = go.GetComponent<ParticleSystemRenderer>();
                if (psr != null && matSmokeParticle != null)
                {
                    psr.sharedMaterial = matSmokeParticle;
                    psr.renderMode = ParticleSystemRenderMode.Billboard;
                    psr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    psr.receiveShadows = false;
                }

                // Initial soft puff burst so cover appears promptly without solid sphere pop-in
                ps.Emit(10);
                ps.Play();
            }

            customClouds.Add(new CustomSmokeCloud
            {
                Go = go,
                Ps = ps,
                Center = center,
                RadiusM = radiusM,
                SpawnedAt = Time.time,
                DurationSec = durationSec,
                StoppedEmitting = false
            });
            SyncSmokeVolumes();
        }

        public void WarmupAssets()
        {
            if (IsHeadless) return;
            EnsureVisuals();
        }

        private static void EnsureVisuals()
        {
            if (matSmokeParticle != null && texSmokeSoft != null) return;

            if (texSmokeSoft == null)
            {
                const int S = 64;
                texSmokeSoft = new Texture2D(S, S, TextureFormat.RGBA32, false)
                {
                    name = "DW_SoftSmokeCloudTex",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                    hideFlags = HideFlags.HideAndDontSave
                };
                Color32[] px = new Color32[S * S];
                float half = (S - 1) * 0.5f;
                for (int y = 0; y < S; y++)
                {
                    float dy = (y - half) / half;
                    for (int x = 0; x < S; x++)
                    {
                        float dx = (x - half) / half;
                        float r = Mathf.Sqrt(dx * dx + dy * dy);
                        // Multi-octave organic cloud edge so particles never look like hard circles or spheres
                        float n1 = Mathf.PerlinNoise(x * 0.095f + 3.1f, y * 0.095f + 7.4f);
                        float n2 = Mathf.PerlinNoise(x * 0.21f + 11.7f, y * 0.21f + 2.3f);
                        float wispy = 0.72f + 0.28f * (n1 * 0.65f + n2 * 0.35f);
                        float radial = Mathf.Clamp01(1f - r);
                        float softAlpha = radial * radial * (3f - 2f * radial) * wispy;
                        byte a = (byte)Mathf.Clamp(Mathf.RoundToInt(softAlpha * 255f), 0, 255);
                        byte lum = (byte)Mathf.Clamp(Mathf.RoundToInt((0.86f + 0.14f * n1) * 255f), 0, 255);
                        px[y * S + x] = new Color32(lum, lum, lum, a);
                    }
                }
                texSmokeSoft.SetPixels32(px);
                texSmokeSoft.Apply(false, true);
            }

            Shader sh = Shader.Find("Legacy Shaders/Particles/Alpha Blended")
                ?? Shader.Find("Particles/Alpha Blended")
                ?? Shader.Find("Particles/Standard Unlit")
                ?? Shader.Find("Sprites/Default");
            if (sh != null)
            {
                matSmokeParticle = new Material(sh)
                {
                    name = "DW_SoftSmokeMat",
                    mainTexture = texSmokeSoft,
                    // Neutral white tint prevents double-multiplying RGB/Alpha in Linear ColorSpace
                    color = Color.white,
                    hideFlags = HideFlags.HideAndDontSave
                };
            }
        }

        private void Update()
        {
            if (!IsHeadless && !GameMenu.Blocking && !UI.ModUI.IsAnyWindowOpen && !SandboxEditor.Typing)
            {
                bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
                if (alt && Input.GetKeyDown(KeyCode.P))
                {
                    DeployTacticalSmokeAhead();
                }
                else if (!alt && Input.GetKeyDown(KeyCode.G))
                {
                    TacticalMinefieldSystem.Instance?.TryDefuseNearestMine();
                }
            }

            float now = Time.time;
            if (now < nextSyncAt) return;
            nextSyncAt = now + 0.25f;
            SyncSmokeVolumes();
        }

        private void SyncSmokeVolumes()
        {
            float now = Time.time;
            int idx = 0;

            // 1. Custom tactical smoke clouds
            for (int i = customClouds.Count - 1; i >= 0; i--)
            {
                CustomSmokeCloud c = customClouds[i];
                float age = now - c.SpawnedAt;
                if (age >= c.DurationSec + 5.5f)
                {
                    if (c.Go != null) Destroy(c.Go);
                    customClouds.RemoveAt(i);
                    continue;
                }

                // Gracefully stop emitting particles near the end so existing wisps dissipate naturally
                if (!c.StoppedEmitting && age >= Mathf.Max(2.0f, c.DurationSec - 4.0f))
                {
                    c.StoppedEmitting = true;
                    if (c.Ps != null) c.Ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
                    customClouds[i] = c;
                }

                float baseDens = SmokeConcealmentModel.ComputeLifecycleDensity(age, c.DurationSec);
                float windAdjustedDens = SmokeConcealmentModel.ComputeWindAdjustedDensity(baseDens, GetCurrentWindSpeedMs(), age);
                if (windAdjustedDens > 0.08f && idx < MaxClouds)
                {
                    activeVolumes[idx++] = new SmokeCloudVolume
                    {
                        Center = new SimVec3(c.Center.x, c.Center.y + 1.2f, c.Center.z),
                        RadiusM = c.RadiusM,
                        Density01 = baseDens
                    };
                }
            }

            // 2. Vanilla SmokeScreen objects in scene (throttled per frame & 0.5s cache)
            try
            {
                int curFrame = Time.frameCount;
                if (curFrame != cachedVanillaScreensFrame && now >= nextVanillaScreenScanAt)
                {
                    cachedVanillaScreens = UnityEngine.Object.FindObjectsByType<SmokeScreen>(FindObjectsSortMode.None)
                        ?? System.Array.Empty<SmokeScreen>();
                    cachedVanillaScreensFrame = curFrame;
                    nextVanillaScreenScanAt = now + 0.5f;
                }
                for (int i = 0; cachedVanillaScreens != null && i < cachedVanillaScreens.Length && idx < MaxClouds; i++)
                {
                    SmokeScreen s = cachedVanillaScreens[i];
                    if (s == null || !s.gameObject.activeInHierarchy) continue;
                    Vector3 p = s.transform.position;
                    if (!IsFinite(p)) continue;
                    activeVolumes[idx++] = new SmokeCloudVolume
                    {
                        Center = new SimVec3(p.x, p.y + 1.2f, p.z),
                        RadiusM = 5.4f,
                        Density01 = 0.92f
                    };
                }
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("SmokeConcealment.Sync", ex);
            }

            activeCount = idx;
        }
    }
}
