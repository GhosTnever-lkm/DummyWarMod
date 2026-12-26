using CombatSandbox.Demo;
using DummyWarMod.Simulation;
using DummyWarMod.TestLab;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Tactics
{
    /// <summary>Bounded camera-local air: 56 dust motes, 48 ember slots, one occluded sky billboard.</summary>
    public sealed class AtmosphericVisualsSystem : MonoBehaviour
    {
        public static AtmosphericVisualsSystem Instance { get; private set; }
        public Mesh ConeMesh { get; private set; }
        public Material ConeMaterial { get; private set; }
        private Mesh quad;
        private Texture2D softTexture;
        private Material airMaterial, haloMaterial;
        private ParticleSystem dust, embers;
        private GameObject halo;
        private float nextDustAt, nextHaloProbeAt;
        private bool haloUnoccluded;
        private const int EnvironmentMask = ~((1 << 2) | (1 << 8) | (1 << 29) | (1 << 30));
        public static bool Enabled => ModConfig.EnableAtmosphericVolumetrics != null
            && ModConfig.EnableAtmosphericVolumetrics.Value && !TestLabConfig.IsHeadless && !Application.isBatchMode;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }
        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (dust != null) dust.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            if (embers != null) embers.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            if (halo != null) halo.SetActive(false);
            nextDustAt = nextHaloProbeAt = 0f;
        }
        public static AtmosphericVisualSpec EvaluateAt(Vector3 position)
        {
            var environment = DynamicWeatherAndAcousticsSystem.Instance;
            WeatherMode weather = environment != null ? environment.CurrentWeather : WeatherMode.Clear;
            AcousticEnvironment acoustics = environment != null ? environment.CurrentAcoustics.Environment : AcousticEnvironment.Outdoor;
            bool indoors = acoustics == AcousticEnvironment.IndoorCQB || acoustics == AcousticEnvironment.Corridor;
            bool smoke = SmokeConcealmentSystem.Instance != null && SmokeConcealmentSystem.Instance.IsPointInSmoke(position);
            return GraphicsVfxModel.EvaluateAtmosphericVisuals(ModConfig.LightingMode.Value, weather, indoors, smoke, Enabled);
        }
        public void WarmupAssets()
        {
            if (!Enabled || softTexture != null) return;
            softTexture = new Texture2D(128, 128, TextureFormat.RGBA32, false)
                { name = "DW_AirSoft128", hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[128 * 128];
            for (int y = 0; y < 128; y++) for (int x = 0; x < 128; x++)
            {
                float dx = (x + 0.5f - 64f) / 64f, dy = (y + 0.5f - 64f) / 64f;
                float a = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                a = a * a * a;
                byte fade = (byte)(a * 255f);
                pixels[y * 128 + x] = new Color32(fade, fade, fade, fade);
            }
            softTexture.SetPixels32(pixels);
            softTexture.Apply(false, true);
            Shader additive = Shader.Find("Legacy Shaders/Particles/Additive") ?? Shader.Find("Particles/Additive")
                ?? Shader.Find("Particles/Standard Surface");
            Shader alpha = Shader.Find("Legacy Shaders/Particles/Alpha Blended") ?? Shader.Find("Sprites/Default");
            if (additive != null)
                ConeMaterial = CreateAdditiveMaterial(additive, "DW_VolumetricCone");
            if (alpha == null) return;
            airMaterial = new Material(alpha) { mainTexture = softTexture, hideFlags = HideFlags.HideAndDontSave };
            haloMaterial = additive != null ? CreateAdditiveMaterial(additive, "DW_SkyHalo")
                : new Material(alpha) { hideFlags = HideFlags.HideAndDontSave };
            haloMaterial.mainTexture = softTexture;
            if (haloMaterial.HasProperty("_EmissionMap")) haloMaterial.SetTexture("_EmissionMap", softTexture);
            ConeMesh = BuildConeMesh();
            quad = new Mesh { name = "DW_SkyHaloQuad", hideFlags = HideFlags.HideAndDontSave };
            quad.vertices = new[] { new Vector3(-0.5f,-0.5f,0), new Vector3(0.5f,-0.5f,0), new Vector3(0.5f,0.5f,0), new Vector3(-0.5f,0.5f,0) };
            quad.uv = new[] { new Vector2(0,0), new Vector2(1,0), new Vector2(1,1), new Vector2(0,1) };
            quad.triangles = new[] { 0,2,1,0,3,2 };
            quad.RecalculateNormals();
            quad.RecalculateBounds();
            halo = new GameObject("DW_SunMoonHalo") { hideFlags = HideFlags.HideAndDontSave };
            halo.transform.SetParent(transform, false);
            halo.AddComponent<MeshFilter>().sharedMesh = quad;
            var renderer = halo.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = haloMaterial;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            halo.SetActive(false);
            dust = CreateParticles("DW_CameraDust56", 56);
            embers = CreateParticles("DW_ExplosionEmbers48", 48);
            Plugin.Log?.LogInfo($"[GraphicsOverhaul] Air assets: coneShader={(additive != null ? additive.name : "MISSING")} dustCap=56 embersCap=48 halo=128x128");
        }
        private static Material CreateAdditiveMaterial(Shader shader, string name)
        {
            var material = new Material(shader) { name = name, hideFlags = HideFlags.HideAndDontSave, renderQueue = 3000 };
            // This player ships Standard Surface, not either legacy additive shader. Its blend state
            // is material-driven and its particle vertex colors preserve our mesh alpha falloff.
            if (shader.name == "Particles/Standard Surface")
            {
                material.SetFloat("_Mode", 4f);
                material.SetFloat("_SrcBlend", 1f); // Premultiplied vertex-alpha RGB; BlendMode.One
                material.SetFloat("_DstBlend", 1f); // BlendMode.One
                material.SetFloat("_ZWrite", 0f);
                material.SetFloat("_Cull", 0f); // CullMode.Off
                material.SetFloat("_LightingEnabled", 0f);
                material.SetColor("_Color", Color.white);
                material.SetFloat("_EmissionEnabled", 1f);
                material.SetColor("_EmissionColor", Color.white);
                material.SetFloat("_SoftParticlesEnabled", 0f);
                material.DisableKeyword("_ALPHATEST_ON");
                material.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                material.EnableKeyword("_ALPHABLEND_ON");
                material.EnableKeyword("_EMISSION");
            }
            return material;
        }
        private ParticleSystem CreateParticles(string name, int capacity)
        {
            var go = new GameObject(name) { hideFlags = HideFlags.HideAndDontSave };
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = false;
            main.maxParticles = capacity;
            main.startSpeed = 0f;
            main.startLifetime = 6f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var emission = ps.emission; emission.enabled = false;
            var shape = ps.shape; shape.enabled = false;
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = airMaterial;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            return ps;
        }
        private static Mesh BuildConeMesh()
        {
            const int sides = 12, rings = 4;
            var vertices = new Vector3[sides * rings];
            var colors = new Color32[vertices.Length];
            var triangles = new int[sides * (rings - 1) * 6];
            float[] lengths = { 0.01f, 0.12f, 0.55f, 1f };
            byte[] alpha = { 0, 56, 24, 0 };
            for (int ring = 0; ring < rings; ring++) for (int side = 0; side < sides; side++)
            {
                float angle = side * 6.2831853f / sides;
                float z = lengths[ring];
                int i = ring * sides + side;
                vertices[i] = new Vector3(Mathf.Cos(angle) * z, Mathf.Sin(angle) * z, z);
                // Surface-particle emission does not multiply by vertex alpha in every shipped variant.
                // Premultiply the same falloff into RGB as well: zero at BOTH ends, never a solid white tube.
                byte a = alpha[ring];
                colors[i] = new Color32(a, (byte)(a * 0.976f), (byte)(a * 0.902f), a);
                if (ring == rings - 1) continue;
                int t = (ring * sides + side) * 6, next = ring * sides + (side + 1) % sides;
                triangles[t] = i; triangles[t+1] = next; triangles[t+2] = i + sides;
                triangles[t+3] = next; triangles[t+4] = next + sides; triangles[t+5] = i + sides;
            }
            var mesh = new Mesh { name = "DW_12SidedVolumeCone", hideFlags = HideFlags.HideAndDontSave };
            mesh.vertices = vertices; mesh.SetColors(new System.Collections.Generic.List<Color32>(colors)); mesh.triangles = triangles;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
        public void OnNearbyExplosion(Vector3 position, float power)
        {
            if (!Enabled) return;
            Camera camera = ModCameraUtil.GetActiveCamera();
            if (camera == null || (camera.transform.position - position).sqrMagnitude > 35f * 35f) return;
            WarmupAssets();
            if (embers == null) return;
            int count = Mathf.Clamp(10 + (int)power, 10, 16);
            for (int i = 0; i < count; i++)
            {
                var particle = new ParticleSystem.EmitParams
                {
                    position = position + UnityEngine.Random.insideUnitSphere * 0.5f,
                    velocity = new Vector3(UnityEngine.Random.Range(-0.35f,0.35f), UnityEngine.Random.Range(0.3f,0.85f), UnityEngine.Random.Range(-0.35f,0.35f)),
                    startSize = UnityEngine.Random.Range(0.018f,0.045f),
                    startLifetime = UnityEngine.Random.Range(1.8f,3.8f),
                    startColor = new Color(2.5f,0.75f,0.12f,0.75f)
                };
                embers.Emit(particle, 1);
            }
        }
        private void LateUpdate()
        {
            bool visible = Enabled && !GameMenu.Blocking && !UI.ModUI.IsAnyWindowOpen && !UI.OperatorLoadoutUI.IsOpen;
            if (!visible)
            {
                if (halo != null) halo.SetActive(false);
                if (dust != null) dust.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                if (embers != null) embers.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                return;
            }
            Camera camera = ModCameraUtil.GetActiveCamera();
            if (camera == null) return;
            WarmupAssets();
            AtmosphericVisualSpec spec = EvaluateAt(camera.transform.position);
            float now = Time.unscaledTime;
            if (dust != null && spec.DustCount > 0 && now >= nextDustAt)
            {
                nextDustAt = now + 0.12f; // 8.3/s * <=6s, always under the 56-slot cap.
                var particle = new ParticleSystem.EmitParams
                {
                    position = camera.transform.position + camera.transform.forward * 2f + UnityEngine.Random.insideUnitSphere * 3f,
                    velocity = new Vector3(0.015f,0.025f,0.008f), startSize = UnityEngine.Random.Range(0.015f,0.04f),
                    startLifetime = UnityEngine.Random.Range(4f,6f), startColor = new Color(0.85f,0.79f,0.65f,spec.DustAlpha)
                };
                dust.Emit(particle,1);
            }
            Light sun = RenderSettings.sun;
            if (halo == null || sun == null) { if (halo != null) halo.SetActive(false); return; }
            Vector3 direction = -sun.transform.forward;
            if (now >= nextHaloProbeAt)
            {
                nextHaloProbeAt = now + 0.1f;
                haloUnoccluded = !Physics.Raycast(camera.transform.position, direction, 350f, EnvironmentMask, QueryTriggerInteraction.Ignore);
            }
            bool show = haloUnoccluded && Vector3.Dot(camera.transform.forward, direction) > 0.05f;
            halo.SetActive(show);
            if (!show) return;
            halo.transform.position = camera.transform.position + direction * 150f;
            halo.transform.rotation = ModCameraUtil.SafeLookRotation(direction);
            halo.transform.localScale = Vector3.one * (spec.HaloSizeDeg * 2.618f);
            Color haloTint = new Color(sun.color.r, sun.color.g, sun.color.b, spec.HaloAlpha);
            haloMaterial.SetColor("_TintColor", haloTint);
            haloMaterial.SetColor("_Color", new Color(sun.color.r * spec.HaloAlpha, sun.color.g * spec.HaloAlpha, sun.color.b * spec.HaloAlpha, spec.HaloAlpha));
            haloMaterial.SetColor("_EmissionColor", new Color(sun.color.r * spec.HaloAlpha, sun.color.g * spec.HaloAlpha, sun.color.b * spec.HaloAlpha, 1f));
        }
        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (Instance == this) Instance = null;
            if (dust != null) Destroy(dust.gameObject);
            if (embers != null) Destroy(embers.gameObject);
            if (halo != null) Destroy(halo);
            if (ConeMesh != null) Destroy(ConeMesh);
            if (ConeMaterial != null) Destroy(ConeMaterial);
            if (quad != null) Destroy(quad);
            if (airMaterial != null) Destroy(airMaterial);
            if (haloMaterial != null) Destroy(haloMaterial);
            if (softTexture != null) Destroy(softTexture);
        }
    }
}
