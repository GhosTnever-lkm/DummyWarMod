using System;
using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Audio;
using DummyWarMod.Simulation;
using DummyWarMod.TestLab;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Tactics
{
    /// <summary>
    /// Runtime system for Dynamic Fire Patches &amp; Incendiary/Thermite Grenades ([Alt+I] / [O]):
    /// burning ground zones with flickering light, infantry thermal damage, vehicle engine ignition,
    /// and 2.8x faster extinguishing during rain weather.
    /// </summary>
    public sealed class FireSpreadSystem : MonoBehaviour
    {
        public static FireSpreadSystem Instance { get; private set; }

        private sealed class FireZone
        {
            public GameObject Root;
            public ParticleSystem FlamesPs;
            public ParticleSystem SmokePs;
            public Light FireLight;
            public Vector3 Center;
            public float Radius;
            public float AgeSec;
            public float RemainingSec;
            public float NextSparkAt;
        }

        private readonly List<FireZone> zones = new List<FireZone>(FireSpreadModel.MaxFireZones + 2);
        private float nextDamageTick;

        private Texture2D texFlame;
        private Texture2D texSmoke;
        private Material matFlamePs;
        private Material matSmokePs;
        private bool assetsReady;

        public int ActiveFireCount => zones.Count;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnSceneLoaded(Scene s, LoadSceneMode m)
        {
            if (m == LoadSceneMode.Single) ClearAll();
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            ClearAll();
            if (matFlamePs != null) { Destroy(matFlamePs); matFlamePs = null; }
            if (matSmokePs != null) { Destroy(matSmokePs); matSmokePs = null; }
            if (texFlame != null) { Destroy(texFlame); texFlame = null; }
            if (texSmoke != null) { Destroy(texSmoke); texSmoke = null; }
            assetsReady = false;
            if (Instance == this) Instance = null;
        }

        public void ClearAll()
        {
            for (int i = 0; i < zones.Count; i++)
            {
                if (zones[i].Root != null) Destroy(zones[i].Root);
            }
            zones.Clear();
        }

        public void WarmupAssets()
        {
            if (TestLabConfig.IsHeadless || Application.isBatchMode) return;
            EnsureAssets();
        }

        private static Texture2D BuildWispyTex64(string name, bool flameShape)
        {
            const int S = 64;
            var t = new Texture2D(S, S, TextureFormat.RGBA32, true)
            {
                name = name,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            Color32[] px = new Color32[S * S];
            float half = (S - 1) * 0.5f;
            for (int y = 0; y < S; y++)
            {
                float ny = y / (float)(S - 1);
                float dy = (y - half) / half;
                for (int x = 0; x < S; x++)
                {
                    float dx = (x - half) / half;
                    float n = Mathf.PerlinNoise(x * 0.14f + 3.1f, y * 0.14f + (flameShape ? 1.7f : 7.3f));
                    float alpha;
                    if (flameShape)
                    {
                        float width = Mathf.Lerp(0.85f, 0.18f, ny);
                        float distX = Mathf.Abs(dx) / Mathf.Max(0.15f, width);
                        float body = Mathf.Clamp01(1f - distX) * Mathf.Clamp01(ny * 3.5f) * Mathf.Clamp01((1f - ny) * 1.45f);
                        alpha = body * (0.62f + 0.38f * n);
                    }
                    else
                    {
                        float r = Mathf.Sqrt(dx * dx + dy * dy);
                        alpha = Mathf.Clamp01(1f - r) * (0.58f + 0.42f * n);
                        alpha = alpha * alpha * (3f - 2f * alpha);
                    }
                    px[y * S + x] = new Color32(255, 255, 255, (byte)Mathf.Clamp(Mathf.RoundToInt(alpha * 255f), 0, 255));
                }
            }
            t.SetPixels32(px);
            t.Apply(true, true);
            return t;
        }

        private void EnsureAssets()
        {
            if (assetsReady) return;
            assetsReady = true;

            texFlame = BuildWispyTex64("DW_FlameWisp64", flameShape: true);
            texSmoke = BuildWispyTex64("DW_FireSmoke64", flameShape: false);

            Shader addSh = Shader.Find("Legacy Shaders/Particles/Additive")
                ?? Shader.Find("Particles/Standard Unlit")
                ?? Shader.Find("Sprites/Default");
            Shader alphaSh = Shader.Find("Legacy Shaders/Particles/Alpha Blended")
                ?? Shader.Find("Particles/Standard Unlit")
                ?? Shader.Find("Sprites/Default");

            if (addSh != null)
            {
                matFlamePs = new Material(addSh)
                {
                    name = "DW_FireFlamePsMat",
                    mainTexture = texFlame,
                    color = Color.white,
                    hideFlags = HideFlags.HideAndDontSave
                };
            }
            if (alphaSh != null)
            {
                matSmokePs = new Material(alphaSh)
                {
                    name = "DW_FireSmokePsMat",
                    mainTexture = texSmoke,
                    color = Color.white,
                    hideFlags = HideFlags.HideAndDontSave
                };
            }
        }

        public bool ThrowIncendiaryAhead()
        {
            Camera cam = ModCameraUtil.GetActiveCamera();
            if (cam == null) return false;
            Vector3 target = cam.transform.position + cam.transform.forward * 12f;
            if (Physics.Raycast(cam.transform.position, cam.transform.forward, out RaycastHit hit, 28f))
                target = hit.point;
            else if (Physics.Raycast(target + Vector3.up * 6f, Vector3.down, out RaycastHit downHit, 20f))
                target = downHit.point;

            SpawnFireZone(target, FireSpreadModel.DefaultDurationSec, FireSpreadModel.DefaultRadiusMeters);
            CombatImmersionSystem.Instance?.PushRadioSitrep("Зажигательная смесь / термит воспламенился!");
            return true;
        }

        public void SpawnFireZone(Vector3 center, float durationSec = FireSpreadModel.DefaultDurationSec, float radius = FireSpreadModel.DefaultRadiusMeters)
        {
            if (zones.Count >= FireSpreadModel.MaxFireZones)
            {
                if (zones[0].Root != null) Destroy(zones[0].Root);
                zones.RemoveAt(0);
            }

            GameObject root = new GameObject("DW_FireZone");
            root.transform.position = center;
            ParticleSystem flamesPs = null;
            ParticleSystem smokePs = null;
            Light fireLight = null;

            if (!TestLabConfig.IsHeadless)
            {
                EnsureAssets();
                BattlefieldVfxSystem.Instance?.StampScorchDecal(center, Vector3.up, radius * 1.45f, 0.88f);

                // 1. Living flame tongues (additive white-amber core -> deep orange)
                var flameGo = new GameObject("FlamesPs");
                flameGo.transform.SetParent(root.transform, false);
                flameGo.transform.localPosition = new Vector3(0f, 0.12f, 0f);
                flamesPs = flameGo.AddComponent<ParticleSystem>();
                var fMain = flamesPs.main;
                fMain.loop = true;
                fMain.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.85f);
                fMain.startSpeed = new ParticleSystem.MinMaxCurve(0.9f, 2.2f);
                fMain.startSize = new ParticleSystem.MinMaxCurve(0.55f, Mathf.Clamp(radius * 0.65f, 0.9f, 2.1f));
                fMain.startRotation = new ParticleSystem.MinMaxCurve(-0.35f, 0.35f);
                fMain.gravityModifier = -0.35f;
                fMain.maxParticles = 28;
                fMain.simulationSpace = ParticleSystemSimulationSpace.World;
                var fEm = flamesPs.emission;
                fEm.rateOverTime = 26f;
                var fShape = flamesPs.shape;
                fShape.shapeType = ParticleSystemShapeType.Circle;
                fShape.radius = Mathf.Max(0.35f, radius * 0.42f);
                var fCol = flamesPs.colorOverLifetime;
                fCol.enabled = true;
                var fGrad = new Gradient();
                fGrad.SetKeys(
                    new[]
                    {
                        new GradientColorKey(new Color(1.0f, 0.92f, 0.55f), 0f),
                        new GradientColorKey(new Color(1.0f, 0.46f, 0.10f), 0.42f),
                        new GradientColorKey(new Color(0.58f, 0.10f, 0.02f), 1f)
                    },
                    new[]
                    {
                        new GradientAlphaKey(0f, 0f),
                        new GradientAlphaKey(0.92f, 0.16f),
                        new GradientAlphaKey(0.55f, 0.68f),
                        new GradientAlphaKey(0f, 1f)
                    });
                fCol.color = new ParticleSystem.MinMaxGradient(fGrad);
                var fSize = flamesPs.sizeOverLifetime;
                fSize.enabled = true;
                fSize.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                    new Keyframe(0f, 0.68f), new Keyframe(0.35f, 1.08f), new Keyframe(1f, 0.25f)));
                var fRend = flameGo.GetComponent<ParticleSystemRenderer>();
                if (fRend != null && matFlamePs != null)
                {
                    fRend.sharedMaterial = matFlamePs;
                    fRend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    fRend.receiveShadows = false;
                }
                flamesPs.Play(true);

                // 2. Oily dark rising smoke column
                var smokeGo = new GameObject("SmokePs");
                smokeGo.transform.SetParent(root.transform, false);
                smokeGo.transform.localPosition = new Vector3(0f, 0.55f, 0f);
                smokePs = smokeGo.AddComponent<ParticleSystem>();
                var sMain = smokePs.main;
                sMain.loop = true;
                sMain.startLifetime = new ParticleSystem.MinMaxCurve(2.2f, 3.8f);
                sMain.startSpeed = new ParticleSystem.MinMaxCurve(0.85f, 1.65f);
                sMain.startSize = new ParticleSystem.MinMaxCurve(0.85f, Mathf.Clamp(radius * 0.85f, 1.2f, 2.8f));
                sMain.startRotation = new ParticleSystem.MinMaxCurve(0f, 6.2831853f);
                sMain.gravityModifier = -0.18f;
                sMain.maxParticles = 24;
                sMain.simulationSpace = ParticleSystemSimulationSpace.World;
                var sEm = smokePs.emission;
                sEm.rateOverTime = 6.5f;
                var sShape = smokePs.shape;
                sShape.shapeType = ParticleSystemShapeType.Circle;
                sShape.radius = Mathf.Max(0.3f, radius * 0.36f);
                var sCol = smokePs.colorOverLifetime;
                sCol.enabled = true;
                var sGrad = new Gradient();
                sGrad.SetKeys(
                    new[]
                    {
                        new GradientColorKey(new Color(0.14f, 0.13f, 0.12f), 0f),
                        new GradientColorKey(new Color(0.22f, 0.21f, 0.20f), 1f)
                    },
                    new[]
                    {
                        new GradientAlphaKey(0f, 0f),
                        new GradientAlphaKey(0.46f, 0.22f),
                        new GradientAlphaKey(0.30f, 0.72f),
                        new GradientAlphaKey(0f, 1f)
                    });
                sCol.color = new ParticleSystem.MinMaxGradient(sGrad);
                var sSize = smokePs.sizeOverLifetime;
                sSize.enabled = true;
                sSize.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                    new Keyframe(0f, 0.55f), new Keyframe(1f, 1.75f)));
                var sRot = smokePs.rotationOverLifetime;
                sRot.enabled = true;
                sRot.z = new ParticleSystem.MinMaxCurve(-0.35f, 0.35f);
                var sRend = smokeGo.GetComponent<ParticleSystemRenderer>();
                if (sRend != null && matSmokePs != null)
                {
                    sRend.sharedMaterial = matSmokePs;
                    sRend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    sRend.receiveShadows = false;
                }
                smokePs.Play(true);

                fireLight = root.AddComponent<Light>();
                fireLight.type = LightType.Point;
                fireLight.shadows = LightShadows.None;
                fireLight.range = radius * 3.8f;
                fireLight.intensity = 2.9f;
                fireLight.color = new Color(1.0f, 0.48f, 0.14f);
            }

            zones.Add(new FireZone
            {
                Root = root,
                FlamesPs = flamesPs,
                SmokePs = smokePs,
                FireLight = fireLight,
                Center = center,
                Radius = radius,
                AgeSec = 0f,
                RemainingSec = durationSec,
                NextSparkAt = Time.time + 0.35f
            });
        }

        private void Update()
        {
            if (!TestLabConfig.IsHeadless && !GameMenu.Blocking && !UI.ModUI.IsAnyWindowOpen && !SandboxEditor.Typing)
            {
                bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
                if (alt && Input.GetKeyDown(KeyCode.I))
                {
                    ThrowIncendiaryAhead();
                }
            }

            if (zones.Count == 0) return;

            float dt = Mathf.Min(Time.deltaTime, 0.1f);
            bool isRaining = DynamicWeatherAndAcousticsSystem.Instance != null && (int)DynamicWeatherAndAcousticsSystem.Instance.CurrentWeather == 2;
            bool doDamage = Time.time >= nextDamageTick;
            if (doDamage) nextDamageTick = Time.time + 0.35f;

            var brains = CombatBrain.All;

            for (int i = zones.Count - 1; i >= 0; i--)
            {
                FireZone z = zones[i];
                z.AgeSec += dt;
                var step = FireSpreadModel.StepFireZone(z.AgeSec, z.RemainingSec, isRaining, dt);
                z.RemainingSec = step.RemainingSec;

                if (step.Extinguished || z.Root == null)
                {
                    if (z.Root != null) Destroy(z.Root);
                    zones.RemoveAt(i);
                    continue;
                }

                if (z.FlamesPs != null)
                {
                    var fEm = z.FlamesPs.emission;
                    fEm.rateOverTime = 26f * step.Intensity01;
                }
                if (z.SmokePs != null)
                {
                    var sEm = z.SmokePs.emission;
                    sEm.rateOverTime = 6.5f * Mathf.Max(0.2f, step.Intensity01);
                }
                if (z.FireLight != null)
                {
                    bool lightsOff = ModConfig.DisableDynamicLights != null && ModConfig.DisableDynamicLights.Value;
                    Camera cam = ModCameraUtil.GetActiveCamera();
                    bool tooFar = cam != null && (z.Center - cam.transform.position).sqrMagnitude > 38f * 38f;
                    z.FireLight.enabled = !lightsOff && !tooFar;
                    if (z.FireLight.enabled)
                    {
                        z.FireLight.intensity = 2.9f * step.Intensity01 * (0.86f + 0.22f * Mathf.Sin(Time.time * 23f + i));
                    }
                }
                if (!TestLabConfig.IsHeadless && Time.time >= z.NextSparkAt && ShotEffects.Instance != null)
                {
                    z.NextSparkAt = Time.time + UnityEngine.Random.Range(0.28f, 0.58f);
                    ShotEffects.Instance.Sparks(
                        z.Center + new Vector3(UnityEngine.Random.Range(-z.Radius * 0.35f, z.Radius * 0.35f), 0.25f, UnityEngine.Random.Range(-z.Radius * 0.35f, z.Radius * 0.35f)),
                        Vector3.up, 2, 3.6f);
                }

                if (doDamage)
                {
                    for (int b = 0; b < brains.Count; b++)
                    {
                        CombatBrain br = brains[b];
                        if (br == null || !br.Alive || br.Body == null || br.Body.Body == null || br.Body.Body.Pelvis == null || br.Body.Body.Pelvis.Body == null) continue;
                        float dist = Vector3.Distance(z.Center, br.Body.Body.Pelvis.Body.position);
                        if (dist < z.Radius)
                        {
                            float dmg = FireSpreadModel.ComputeBurnDamageAtDistance(dist, z.Radius, step.DpsAtCenter, 0.35f);
                            if (dmg > 0f && br.Body.Health > 0f)
                                br.Body.Health = Mathf.Max(0f, br.Body.Health - dmg);
                        }
                    }
                }
            }
        }
    }
}
