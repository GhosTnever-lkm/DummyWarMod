using System;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Optimization;
using DummyWarMod.Simulation;
using DummyWarMod.TestLab;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Tactics
{
    /// <summary>
    /// Zero-GC Battlefield VFX Coordinator:
    /// - GPU-instanced blast scorch craters &amp; burnt ash beds (up to 256 in 1 draw call, 0 GameObjects)
    /// - GPU-instanced rain ground splash rings around camera during Rain weather (1 draw call)
    /// - Multi-stage gas/dust explosions with shockwave ring, clods, shrapnel sparks &amp; smoulder
    /// - Strictly pooled transient combat flash lights (max 2 PointLights, LightShadows.None)
    /// </summary>
    public sealed class BattlefieldVfxSystem : MonoBehaviour
    {
        public static BattlefieldVfxSystem Instance { get; private set; }

        public const int MaxScorchDecals = 256;
        public const int MaxRainSplashes = 96;
        private const int MaxFlashLights = 2;
        private const int EnvRayMask = ~((1 << 2) | (1 << 8));

        private struct ScorchSlot
        {
            public bool Active;
            public Matrix4x4 Matrix;
            public float BaseAlpha;
            public float BornAt;
        }

        private struct FlashLightSlot
        {
            public Light Light;
            public float BornAt;
            public float Duration;
            public float StartIntensity;
            public bool Active;
        }

        private struct RainSplashSlot
        {
            public Vector3 Pos;
            public float Phase;
            public float Speed;
            public float Scale;
        }

        private readonly ScorchSlot[] scorchSlots = new ScorchSlot[MaxScorchDecals];
        private int scorchCursor;
        private int activeScorchCount;

        private readonly FlashLightSlot[] flashSlots = new FlashLightSlot[MaxFlashLights];
        private int flashCursor;

        private readonly RainSplashSlot[] splashSlots = new RainSplashSlot[MaxRainSplashes];
        private float cachedRainGroundY;
        private float nextRainGroundProbeAt;
        private bool rainInitialized;

        private Mesh quadMesh;
        private Texture2D scorchTex;
        private Texture2D rainRingTex;
        private Material scorchMat;
        private Material rainRingMat;
        private InstancedBatchBucket scorchBucket;
        private InstancedBatchBucket rainSplashBucket;
        private bool assetsReady;

        public int ActiveScorchCount => activeScorchCount;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            ClearAll();
            ReleaseAssets();
            if (Instance == this) Instance = null;
        }

        private void OnSceneLoaded(Scene s, LoadSceneMode m)
        {
            if (m == LoadSceneMode.Single)
            {
                ClearAll();
            }
        }

        public void ClearAll()
        {
            for (int i = 0; i < MaxScorchDecals; i++) scorchSlots[i].Active = false;
            scorchCursor = 0;
            activeScorchCount = 0;
            for (int i = 0; i < MaxFlashLights; i++)
            {
                flashSlots[i].Active = false;
                if (flashSlots[i].Light != null) flashSlots[i].Light.enabled = false;
            }
            scorchBucket?.Clear();
            rainSplashBucket?.Clear();
            nextRainGroundProbeAt = 0f;
        }

        private void ReleaseAssets()
        {
            for (int i = 0; i < MaxFlashLights; i++)
            {
                if (flashSlots[i].Light != null)
                {
                    Destroy(flashSlots[i].Light.gameObject);
                    flashSlots[i].Light = null;
                }
            }
            if (scorchMat != null) { Destroy(scorchMat); scorchMat = null; }
            if (rainRingMat != null) { Destroy(rainRingMat); rainRingMat = null; }
            if (scorchTex != null) { Destroy(scorchTex); scorchTex = null; }
            if (rainRingTex != null) { Destroy(rainRingTex); rainRingTex = null; }
            if (quadMesh != null) { Destroy(quadMesh); quadMesh = null; }
            scorchBucket = null;
            rainSplashBucket = null;
            assetsReady = false;
        }

        public static VfxFrameBudget GetCurrentBudget()
        {
            var preset = ModConfig.VfxQualityMode != null
                ? (VfxQualityPreset)ModConfig.VfxQualityMode.Value
                : VfxQualityPreset.AutoZeroLoss;
            var gov = PerformanceGovernorSystem.Instance;
            GovernorTier tier = gov != null ? gov.CurrentDecision.Tier : GovernorTier.Balanced;
            float emaMs = gov != null ? gov.EmaFrameMs : 16.6f;
            int alive = CombatBrain.All != null ? CombatBrain.All.Count : 0;
            float scale = RenderScaleSystem.Instance != null && RenderScaleSystem.Instance.IsScalingActive && Screen.height > 0
                ? Mathf.Clamp((float)RenderScaleSystem.Instance.Current3DHeight / Screen.height, 0.25f, 1f)
                : 1f;
            return GraphicsVfxModel.EvaluateVfxFrameBudget(preset, tier, emaMs, alive, scale);
        }

        public void WarmupAssets()
        {
            if (TestLabConfig.IsHeadless || Application.isBatchMode) return;
            EnsureAssets();
        }

        private void EnsureAssets()
        {
            if (assetsReady) return;
            assetsReady = true;

            quadMesh = new Mesh
            {
                name = "DW_VfxUnitQuad",
                hideFlags = HideFlags.HideAndDontSave
            };
            quadMesh.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3( 0.5f, -0.5f, 0f),
                new Vector3( 0.5f,  0.5f, 0f),
                new Vector3(-0.5f,  0.5f, 0f)
            };
            quadMesh.uv = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(1f, 1f),
                new Vector2(0f, 1f)
            };
            quadMesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            quadMesh.RecalculateNormals();

            scorchTex = BuildScorchTexture128();
            rainRingTex = BuildRainRingTexture64();

            Shader sh = Shader.Find("Legacy Shaders/Particles/Alpha Blended")
                ?? Shader.Find("Sprites/Default")
                ?? Shader.Find("Particles/Standard Unlit");
            if (sh != null)
            {
                scorchMat = new Material(sh)
                {
                    name = "DW_BlastScorchMat",
                    mainTexture = scorchTex,
                    color = Color.white,
                    enableInstancing = true,
                    renderQueue = 2495,
                    hideFlags = HideFlags.HideAndDontSave
                };
                rainRingMat = new Material(sh)
                {
                    name = "DW_RainSplashMat",
                    mainTexture = rainRingTex,
                    color = Color.white,
                    enableInstancing = true,
                    renderQueue = 2990,
                    hideFlags = HideFlags.HideAndDontSave
                };
            }

            scorchBucket = new InstancedBatchBucket(quadMesh, scorchMat, MaxScorchDecals, ShadowCastingMode.Off, false);
            rainSplashBucket = new InstancedBatchBucket(quadMesh, rainRingMat, MaxRainSplashes, ShadowCastingMode.Off, false);

            for (int i = 0; i < MaxFlashLights; i++)
            {
                var go = new GameObject("DW_PooledBlastFlash_" + i) { hideFlags = HideFlags.HideAndDontSave };
                DontDestroyOnLoad(go);
                Light l = go.AddComponent<Light>();
                l.type = LightType.Point;
                l.shadows = LightShadows.None;
                l.enabled = false;
                flashSlots[i].Light = l;
            }

            InitRainSplashes();
        }

        private void InitRainSplashes()
        {
            if (rainInitialized) return;
            rainInitialized = true;
            var rng = new SimRng(4242);
            for (int i = 0; i < MaxRainSplashes; i++)
            {
                float r = rng.Range(1.2f, 14.0f);
                float ang = rng.Range(0f, 6.2831853f);
                splashSlots[i] = new RainSplashSlot
                {
                    Pos = new Vector3(Mathf.Cos(ang) * r, 0f, Mathf.Sin(ang) * r),
                    Phase = rng.NextFloat(),
                    Speed = rng.Range(2.1f, 3.6f),
                    Scale = rng.Range(0.20f, 0.44f)
                };
            }
        }

        private static Texture2D BuildScorchTexture128()
        {
            const int S = 128;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, true)
            {
                name = "DW_BlastScorch128",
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
                    float ang = Mathf.Atan2(dy, dx);
                    // Radial blast soot streaks + irregular charred perimeter
                    float rays = Mathf.Abs(Mathf.Sin(ang * 7f + 0.5f)) * 0.14f + Mathf.Abs(Mathf.Cos(ang * 13f - 1.1f)) * 0.08f;
                    float n1 = Mathf.PerlinNoise(x * 0.075f + 2.3f, y * 0.075f + 8.1f);
                    float n2 = Mathf.PerlinNoise(x * 0.19f + 12.7f, y * 0.19f + 4.4f);
                    float edge = 0.72f + rays + (n1 - 0.5f) * 0.30f;
                    float alpha = Mathf.Clamp01((edge - r) * 2.4f);
                    alpha = alpha * alpha * (3f - 2f * alpha);

                    // Charred black center -> warm grey-ash ring
                    float ashRing = Mathf.Clamp01(1f - Mathf.Abs(r - 0.38f) * 3.8f) * 0.18f;
                    float lum = Mathf.Clamp01(0.035f + ashRing * (0.6f + 0.4f * n2) + r * 0.055f);
                    px[y * S + x] = new Color32(
                        (byte)Mathf.RoundToInt(lum * 255f),
                        (byte)Mathf.RoundToInt(lum * 0.94f * 255f),
                        (byte)Mathf.RoundToInt(lum * 0.88f * 255f),
                        (byte)Mathf.RoundToInt(alpha * 235f));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(true, true);
            return tex;
        }

        private static Texture2D BuildRainRingTexture64()
        {
            const int S = 64;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, true)
            {
                name = "DW_RainRing64",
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
                    float ring = Mathf.Clamp01(1f - Mathf.Abs(r - 0.72f) / 0.14f);
                    float alpha = ring * ring;
                    px[y * S + x] = new Color32(215, 226, 236, (byte)Mathf.RoundToInt(alpha * 130f));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(true, true);
            return tex;
        }

        public void StampScorchDecal(Vector3 point, Vector3 normal, float diameterM, float alpha = 0.88f)
        {
            if (TestLabConfig.IsHeadless || Application.isBatchMode) return;
            if (ModConfig.EnablePersistentBattleScars != null && !ModConfig.EnablePersistentBattleScars.Value) return;
            VfxFrameBudget budget = GetCurrentBudget();
            if (budget.ScorchDecalCapacity <= 0) return;

            EnsureAssets();
            Vector3 n = normal.sqrMagnitude > 0.001f ? normal.normalized : Vector3.up;
            float size = Mathf.Clamp(diameterM, 0.45f, 6.2f);
            float zBias = 0.006f + (scorchCursor & 7) * 0.0011f;
            Quaternion rot = ModCameraUtil.SafeLookRotation(-n, Mathf.Abs(n.y) > 0.9f ? Vector3.forward : Vector3.up)
                * Quaternion.Euler(0f, 0f, (scorchCursor * 53) % 360);

            int cap = Mathf.Clamp(budget.ScorchDecalCapacity, 16, MaxScorchDecals);
            int idx = scorchCursor % cap;
            scorchCursor = (scorchCursor + 1) % MaxScorchDecals;

            if (!scorchSlots[idx].Active) activeScorchCount++;
            scorchSlots[idx] = new ScorchSlot
            {
                Active = true,
                Matrix = Matrix4x4.TRS(point + n * zBias, rot, new Vector3(size, size, 1f)),
                BaseAlpha = Mathf.Clamp01(alpha),
                BornAt = Time.time
            };
        }

        public void TriggerFlashLight(Vector3 pos, Color color, float intensity, float range, float durationSec = 0.065f)
        {
            if (TestLabConfig.IsHeadless || Application.isBatchMode) return;
            if (ModConfig.DisableDynamicLights != null && ModConfig.DisableDynamicLights.Value) return;
            VfxFrameBudget budget = GetCurrentBudget();
            if (budget.MaxTransientFlashLights <= 0) return;

            EnsureAssets();
            int idx = flashCursor % Mathf.Min(MaxFlashLights, budget.MaxTransientFlashLights);
            flashCursor++;
            ref FlashLightSlot s = ref flashSlots[idx];
            if (s.Light == null) return;
            s.Light.transform.position = pos;
            s.Light.color = color;
            s.Light.intensity = intensity;
            s.Light.range = range;
            s.Light.enabled = true;
            s.BornAt = Time.unscaledTime;
            s.Duration = Mathf.Clamp(durationSec, 0.03f, 0.14f);
            s.StartIntensity = intensity;
            s.Active = true;
        }

        public void OnExplosionDetonate(Vector3 centre, float power)
        {
            if (TestLabConfig.IsHeadless || Application.isBatchMode) return;
            if (float.IsNaN(centre.x) || float.IsInfinity(centre.x) || float.IsNaN(power) || float.IsInfinity(power)) return;

            VfxFrameBudget budget = GetCurrentBudget();
            if (budget.MaxVfxDistanceM <= 1f) return;

            Camera cam = ModCameraUtil.GetActiveCamera();
            float distSq = cam != null ? (centre - cam.transform.position).sqrMagnitude : 100f;
            if (distSq > budget.MaxVfxDistanceM * budget.MaxVfxDistanceM) return;

            BlastVisualSpec spec = GraphicsVfxModel.EvaluateBlastVisual(power, budget.ParticleCountScale01);
            AtmosphericVisualsSystem.Instance?.OnNearbyExplosion(centre, power);

            Vector3 surfacePt = centre;
            Vector3 surfaceNrm = Vector3.up;
            bool hasSurface = Physics.Raycast(centre + Vector3.up * 0.6f, Vector3.down, out RaycastHit hit, 2.8f, EnvRayMask, QueryTriggerInteraction.Ignore);
            if (hasSurface)
            {
                surfacePt = hit.point;
                surfaceNrm = hit.normal.sqrMagnitude > 0.01f ? hit.normal.normalized : Vector3.up;
                StampScorchDecal(surfacePt, surfaceNrm, spec.ScorchDiameterM, 0.90f);
            }

            ShotEffects fx = ShotEffects.Instance;
            if (fx != null)
            {
                try
                {
                    fx.Explosion(centre, spec.ExplosionScale);
                    if (spec.SparkCount > 0)
                    {
                        fx.Sparks(surfacePt + surfaceNrm * 0.12f, surfaceNrm, spec.SparkCount, 8.5f);
                    }
                    if (spec.ClodCount > 0)
                    {
                        for (int i = 0; i < spec.ClodCount; i++)
                        {
                            float ang = (i / (float)spec.ClodCount) * 6.2831853f + UnityEngine.Random.Range(-0.25f, 0.25f);
                            Vector3 radial = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                            Vector3 vel = radial * UnityEngine.Random.Range(2.4f, 6.8f) + Vector3.up * UnityEngine.Random.Range(3.2f, 8.0f);
                            fx.Clod(surfacePt + surfaceNrm * 0.08f, vel, UnityEngine.Random.Range(0.035f, 0.085f));
                        }
                    }

                    // Ground-hugging shockwave dust ring using pooled vanilla dust ParticleSystem
                    ParticleSystem dustPs = TacticalReflectionCache.ShotFxDustRef != null
                        ? TacticalReflectionCache.ShotFxDustRef(fx)
                        : null;
                    if (dustPs != null && spec.DustRingCount > 0)
                    {
                        Vector3 tang = Mathf.Abs(surfaceNrm.y) > 0.8f ? Vector3.right : Vector3.Cross(surfaceNrm, Vector3.up).normalized;
                        Vector3 bitang = Vector3.Cross(surfaceNrm, tang).normalized;
                        Color32 ringCol = new Color32(158, 148, 134, 145);
                        for (int i = 0; i < spec.DustRingCount; i++)
                        {
                            float a = (i / (float)spec.DustRingCount) * 6.2831853f;
                            Vector3 dir = tang * Mathf.Cos(a) + bitang * Mathf.Sin(a);
                            var ep = new ParticleSystem.EmitParams
                            {
                                position = surfacePt + surfaceNrm * 0.14f + dir * 0.35f,
                                velocity = dir * spec.DustRingSpeedMps + surfaceNrm * UnityEngine.Random.Range(0.45f, 1.35f),
                                startLifetime = UnityEngine.Random.Range(0.55f, 1.05f),
                                startSize = UnityEngine.Random.Range(0.42f, 0.85f) * Mathf.Clamp(spec.ExplosionScale * 0.72f, 0.6f, 1.5f),
                                rotation = UnityEngine.Random.Range(0f, 360f),
                                startColor = ringCol
                            };
                            dustPs.Emit(ep, 1);
                        }
                    }

                    if (hasSurface && hit.transform != null && distSq <= 45f * 45f)
                    {
                        fx.Smoulder(hit.transform, surfacePt + surfaceNrm * 0.05f, spec.SmoulderDurationSec, Mathf.Clamp01(power * 0.14f));
                    }
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught("BattlefieldVfx.OnExplosion", ex);
                }
            }

            TriggerFlashLight(centre + Vector3.up * 0.35f, new Color(1.0f, 0.68f, 0.28f), spec.FlashIntensity, spec.FlashRangeM, 0.07f);
        }

        private void Update()
        {
            float nowU = Time.unscaledTime;
            for (int i = 0; i < MaxFlashLights; i++)
            {
                if (!flashSlots[i].Active) continue;
                Light l = flashSlots[i].Light;
                if (l == null) { flashSlots[i].Active = false; continue; }
                float t = (nowU - flashSlots[i].BornAt) / flashSlots[i].Duration;
                if (t >= 1f)
                {
                    l.enabled = false;
                    flashSlots[i].Active = false;
                }
                else
                {
                    l.intensity = flashSlots[i].StartIntensity * (1f - t) * (1f - t);
                }
            }
        }

        private void LateUpdate()
        {
            if (TestLabConfig.IsHeadless || Application.isBatchMode || !assetsReady) return;

            // 1. Render GPU-instanced blast scorch craters (1 draw call)
            if (activeScorchCount > 0 && scorchBucket != null)
            {
                scorchBucket.BeginFrame();
                for (int i = 0; i < MaxScorchDecals; i++)
                {
                    if (!scorchSlots[i].Active) continue;
                    scorchBucket.Submit(scorchSlots[i].Matrix, new Color(1f, 1f, 1f, scorchSlots[i].BaseAlpha));
                }
                scorchBucket.Render();
            }

            // 2. Render GPU-instanced ground rain splash rings around camera (1 draw call, zero per-drop raycasts)
            var weatherSys = DynamicWeatherAndAcousticsSystem.Instance;
            if (weatherSys != null && weatherSys.CurrentWeather == WeatherMode.Rain
                && weatherSys.CurrentAcoustics.Environment != AcousticEnvironment.IndoorCQB
                && weatherSys.CurrentAcoustics.Environment != AcousticEnvironment.Corridor
                && rainSplashBucket != null)
            {
                Camera cam = ModCameraUtil.GetActiveCamera();
                if (cam != null)
                {
                    Vector3 cp = cam.transform.position;
                    float now = Time.unscaledTime;
                    if (now >= nextRainGroundProbeAt)
                    {
                        nextRainGroundProbeAt = now + 0.25f;
                        if (Physics.Raycast(cp + Vector3.up * 0.5f, Vector3.down, out RaycastHit gh, 18f, EnvRayMask, QueryTriggerInteraction.Ignore))
                        {
                            cachedRainGroundY = gh.point.y + 0.025f;
                        }
                        else
                        {
                            cachedRainGroundY = cp.y - 1.55f;
                        }
                    }

                    VfxFrameBudget budget = GetCurrentBudget();
                    int splashCount = Mathf.Clamp(budget.RainSplashInstanceCount, 0, MaxRainSplashes);
                    if (splashCount > 0)
                    {
                        float dt = ModCameraUtil.SafeClampDt(Time.unscaledDeltaTime);
                        Quaternion flatRot = Quaternion.Euler(90f, 0f, 0f);
                        rainSplashBucket.BeginFrame();
                        for (int i = 0; i < splashCount; i++)
                        {
                            ref RainSplashSlot rs = ref splashSlots[i];
                            rs.Phase += dt * rs.Speed;
                            if (rs.Phase >= 1f) rs.Phase -= 1f;
                            float s = Mathf.Lerp(0.06f, rs.Scale, rs.Phase);
                            float a = (1f - rs.Phase) * 0.52f;
                            Vector3 wp = new Vector3(cp.x + rs.Pos.x, cachedRainGroundY, cp.z + rs.Pos.z);
                            rainSplashBucket.Submit(Matrix4x4.TRS(wp, flatRot, new Vector3(s, s, 1f)), new Color(1f, 1f, 1f, a));
                        }
                        rainSplashBucket.Render();
                    }
                }
            }
        }

        [HarmonyPatch(typeof(ReconstructionDemo), nameof(ReconstructionDemo.Detonate))]
        private static class Patch_ReconstructionDemo_Detonate_Vfx
        {
            private static void Postfix(Vector3 centre, float power)
            {
                Instance?.OnExplosionDetonate(centre, power);
            }
        }
    }
}
