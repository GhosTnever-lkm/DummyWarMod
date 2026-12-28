using CombatSandbox.Demo;
using DummyWarMod.Simulation;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Tactics
{
    /// <summary>
    /// Runtime Indoor/Outdoor Acoustic Environment probe (5-ray enclosure check at 2 Hz)
    /// and lightweight Intel-UHD-friendly Dynamic Weather system (Clear / Overcast / Rain / HeavyFog).
    /// </summary>
    public sealed class DynamicWeatherAndAcousticsSystem : MonoBehaviour
    {
        public static DynamicWeatherAndAcousticsSystem Instance { get; private set; }

        private const int EnvRayMask = ~((1 << 2) | (1 << 8));

        private float nextAcousticProbeAt;
        private WeatherMode currentWeather = WeatherMode.Clear;
        private AcousticProfile currentAcoustics = AtmosphereWeatherModel.EvaluateAcoustics(false, 0);

        private GameObject rainObj;
        private ParticleSystem rainPs;
        private Material rainMat;

        public WeatherMode CurrentWeather => currentWeather;
        public WeatherProfile CurrentWeatherProfile => AtmosphereWeatherModel.GetWeatherProfile(currentWeather);
        public AcousticProfile CurrentAcoustics => currentAcoustics;
        // Blast systems must sample the detonation site, not the observer camera.
        public AcousticProfile SampleAcousticsAt(Vector3 pos)
        {
            bool roof = Physics.Raycast(pos, Vector3.up, out RaycastHit roofHit, 10.5f, EnvRayMask, QueryTriggerInteraction.Ignore);
            float ceilDist = roof ? roofHit.distance : 36f;
            float fDist = ProbeAxis(pos, Vector3.forward, out bool fSoft, out bool fHard);
            float bDist = ProbeAxis(pos, Vector3.back, out bool bSoft, out bool bHard);
            float lDist = ProbeAxis(pos, Vector3.left, out bool lSoft, out bool lHard);
            float rDist = ProbeAxis(pos, Vector3.right, out bool rSoft, out bool rHard);
            int hard = (fHard ? 1 : 0) + (bHard ? 1 : 0) + (lHard ? 1 : 0) + (rHard ? 1 : 0);
            int close = (fDist <= 4f ? 1 : 0) + (bDist <= 4f ? 1 : 0) + (lDist <= 4f ? 1 : 0) + (rDist <= 4f ? 1 : 0);
            int soft = (fSoft ? 1 : 0) + (bSoft ? 1 : 0) + (lSoft ? 1 : 0) + (rSoft ? 1 : 0);
            Vector3[] diagonals = { new Vector3(0.7071f, 0f, 0.7071f), new Vector3(-0.7071f, 0f, 0.7071f), new Vector3(0.7071f, 0f, -0.7071f), new Vector3(-0.7071f, 0f, -0.7071f) };
            for (int i = 0; i < diagonals.Length; i++)
            {
                float d = ProbeAxis(pos, diagonals[i], out bool s, out bool h);
                if (h) hard++; if (s) soft++; if (d <= 4f) close++;
            }
            return AtmosphereWeatherModel.EvaluateDetailedAcoustics(roof, ceilDist, fDist, bDist, lDist, rDist, hard, close, soft);
        }
        public SensorVisibilityResult CurrentSensorVisibility { get; private set; } = AtmosphereWeatherModel.EvaluateSensorDetectionRange(100f, 120f, WeatherMode.Clear, 0f);

        public SensorVisibilityResult EvaluateCurrentSensorRange(float baseVisualRangeM, float baseThermalRangeM, float darkness01, float fogDensity01 = -1f)
        {
            return AtmosphereWeatherModel.EvaluateSensorDetectionRange(baseVisualRangeM, baseThermalRangeM, currentWeather, darkness01, fogDensity01);
        }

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
            if (rainObj != null) { Destroy(rainObj); rainObj = null; rainPs = null; }
            if (rainMat != null) { Destroy(rainMat); rainMat = null; }
            if (Instance == this) Instance = null;
        }

        private void OnSceneLoaded(Scene s, LoadSceneMode mode)
        {
            ApplyWeather(currentWeather);
        }

        public WeatherMode CycleWeather()
        {
            WeatherMode next = (WeatherMode)(((int)currentWeather + 1) % 4);
            ApplyWeather(next);
            string label = next == WeatherMode.Clear ? "Ясно"
                : next == WeatherMode.Overcast ? "Пасмурно"
                : next == WeatherMode.Rain ? "Дождь"
                : "Густой туман";
            BattleDirector.Instance?.Notice?.Invoke($"[Погода] {label}");
            return next;
        }

        public void ApplyWeather(WeatherMode mode)
        {
            currentWeather = mode;
            WeatherProfile p = AtmosphereWeatherModel.GetWeatherProfile(mode);
            float weatherDarkness = mode == WeatherMode.Rain ? 0.35f : (mode == WeatherMode.Overcast ? 0.20f : 0f);
            CurrentSensorVisibility = AtmosphereWeatherModel.EvaluateSensorDetectionRange(100f, 120f, mode, weatherDarkness);

            // Safe RenderSettings properties ONLY (never touch stripped fogDensity/fogMode/get_skybox!)
            RenderSettings.fog = p.EnableFog;
            if (mode == WeatherMode.HeavyFog)
            {
                RenderSettings.fogColor = new Color(0.62f, 0.65f, 0.68f, 1f);
            }
            else if (mode == WeatherMode.Rain)
            {
                RenderSettings.fogColor = new Color(0.36f, 0.40f, 0.45f, 1f);
            }
            else if (mode == WeatherMode.Overcast)
            {
                RenderSettings.fogColor = new Color(0.50f, 0.53f, 0.56f, 1f);
            }

            if (p.RainIntensity01 > 0.05f)
            {
                EnsureRainEmitter();
                if (rainObj != null) rainObj.SetActive(true);
                if (rainPs != null) rainPs.Play(true);
            }
            else if (rainObj != null)
            {
                rainObj.SetActive(false);
            }

            Optimization.MapOptimizer.Instance?.ApplyLightingMode();
            Maps.TestRoomBuilder.Instance?.RefreshWeatherAndLighting();
        }

        private void EnsureRainEmitter()
        {
            if (rainObj != null) return;
            rainObj = new GameObject("ModRainEmitter");
            DontDestroyOnLoad(rainObj);

            rainPs = rainObj.AddComponent<ParticleSystem>();
            var main = rainPs.main;
            main.loop = true;
            main.startLifetime = 0.68f;
            main.startSpeed = 22f;
            main.startSize = 0.032f;
            main.startColor = new Color(0.76f, 0.83f, 0.91f, 0.36f);
            main.maxParticles = 220; // Intel UHD friendly
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var emission = rainPs.emission;
            emission.rateOverTime = 210f;

            var shape = rainPs.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(24f, 0.5f, 24f);

            var psr = rainObj.GetComponent<ParticleSystemRenderer>();
            if (psr != null)
            {
                psr.renderMode = ParticleSystemRenderMode.Stretch;
                psr.lengthScale = 3.2f;
                psr.velocityScale = 0.08f;
                psr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                psr.receiveShadows = false;
                Shader sh = Shader.Find("Particles/Standard Unlit") ?? Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color") ?? Shader.Find("Standard");
                if (sh != null)
                {
                    rainMat = new Material(sh)
                    {
                        name = "DW_RainParticleMat",
                        color = new Color(0.76f, 0.83f, 0.91f, 0.36f),
                        hideFlags = HideFlags.HideAndDontSave
                    };
                    psr.sharedMaterial = rainMat;
                }
            }

            rainObj.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
        }

        private void Update()
        {
            if (!TestLab.TestLabConfig.IsHeadless && !GameMenu.Blocking && !UI.ModUI.IsAnyWindowOpen && !SandboxEditor.Typing && Input.GetKeyDown(KeyCode.F8))
            {
                CycleWeather();
            }

            Camera cam = ModCameraUtil.GetActiveCamera();
            if (cam == null) return;

            if (rainObj != null && rainObj.activeSelf)
            {
                // Slight wind-angled fall for realistic diagonal rain sheets
                float windTiltX = 6f;
                float windTiltZ = 4f;
                if (Weapons.AdvancedWeaponRealismSystem.Instance != null)
                {
                    WindState w = Weapons.AdvancedWeaponRealismSystem.Instance.CurrentWind;
                    windTiltX = Mathf.Clamp(w.WindZ * 1.4f, -18f, 18f);
                    windTiltZ = Mathf.Clamp(-w.WindX * 1.4f, -18f, 18f);
                }
                rainObj.transform.position = cam.transform.position + new Vector3(0f, 12f, 0f);
                rainObj.transform.rotation = Quaternion.Euler(90f + windTiltX, 0f, windTiltZ);
            }

            float now = Time.unscaledTime;
            if (now >= nextAcousticProbeAt)
            {
                nextAcousticProbeAt = now + 0.50f;
                ProbeAcoustics(cam.transform.position);
            }
        }

        private void ProbeAcoustics(Vector3 pos)
        {
            bool roof = Physics.Raycast(pos, Vector3.up, out RaycastHit roofHit, 10.5f, EnvRayMask, QueryTriggerInteraction.Ignore);
            float ceilDist = roof ? roofHit.distance : 36f;

            float fDist = ProbeAxis(pos, Vector3.forward, out bool fSoft, out bool fHard);
            float bDist = ProbeAxis(pos, Vector3.back, out bool bSoft, out bool bHard);
            float lDist = ProbeAxis(pos, Vector3.left, out bool lSoft, out bool lHard);
            float rDist = ProbeAxis(pos, Vector3.right, out bool rSoft, out bool rHard);

            // 4 diagonal rays for reliable corridor/trench/forest/urban classification
            int hard24 = (fHard ? 1 : 0) + (bHard ? 1 : 0) + (lHard ? 1 : 0) + (rHard ? 1 : 0);
            int close4 = (fDist <= 4.0f ? 1 : 0) + (bDist <= 4.0f ? 1 : 0) + (lDist <= 4.0f ? 1 : 0) + (rDist <= 4.0f ? 1 : 0);
            int softHits = (fSoft ? 1 : 0) + (bSoft ? 1 : 0) + (lSoft ? 1 : 0) + (rSoft ? 1 : 0);

            Vector3 d1 = new Vector3(0.7071f, 0f, 0.7071f);
            Vector3 d2 = new Vector3(-0.7071f, 0f, 0.7071f);
            Vector3 d3 = new Vector3(0.7071f, 0f, -0.7071f);
            Vector3 d4 = new Vector3(-0.7071f, 0f, -0.7071f);
            float dd1 = ProbeAxis(pos, d1, out bool s1, out bool h1);
            float dd2 = ProbeAxis(pos, d2, out bool s2, out bool h2);
            float dd3 = ProbeAxis(pos, d3, out bool s3, out bool h3);
            float dd4 = ProbeAxis(pos, d4, out bool s4, out bool h4);

            if (h1) hard24++; if (h2) hard24++; if (h3) hard24++; if (h4) hard24++;
            if (s1) softHits++; if (s2) softHits++; if (s3) softHits++; if (s4) softHits++;
            if (dd1 <= 4.0f) close4++; if (dd2 <= 4.0f) close4++; if (dd3 <= 4.0f) close4++; if (dd4 <= 4.0f) close4++;

            currentAcoustics = AtmosphereWeatherModel.EvaluateDetailedAcoustics(
                roof, ceilDist, fDist, bDist, lDist, rDist, hard24, close4, softHits);
        }

        private static float ProbeAxis(Vector3 origin, Vector3 dir, out bool isSoftFoliage, out bool isHardWall)
        {
            isSoftFoliage = false;
            isHardWall = false;
            if (!Physics.Raycast(origin, dir, out RaycastHit hit, 28f, EnvRayMask, QueryTriggerInteraction.Ignore))
                return 36f;

            string nm = hit.collider != null ? (hit.collider.name ?? "") : "";
            if (nm.IndexOf("tree", System.StringComparison.OrdinalIgnoreCase) >= 0
                || nm.IndexOf("bush", System.StringComparison.OrdinalIgnoreCase) >= 0
                || nm.IndexOf("leaf", System.StringComparison.OrdinalIgnoreCase) >= 0
                || nm.IndexOf("foliage", System.StringComparison.OrdinalIgnoreCase) >= 0
                || nm.IndexOf("hedge", System.StringComparison.OrdinalIgnoreCase) >= 0
                || nm.IndexOf("pine", System.StringComparison.OrdinalIgnoreCase) >= 0
                || nm.IndexOf("birch", System.StringComparison.OrdinalIgnoreCase) >= 0
                || nm.IndexOf("trunk", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                isSoftFoliage = true;
            }
            else if (hit.distance <= 24f)
            {
                isHardWall = true;
            }
            return hit.distance;
        }

        /// <summary>
        /// Probes the actual ground surface directly under worldPos for footsteps &amp; shell casing clinks!
        /// Reads vanilla FootstepSounds.Surface, renderer material name, and collider/parent name (handles custom procedural maps).
        /// </summary>
        public static FootstepSurfaceKind ProbeFloorSurfaceAt(Vector3 worldPos)
        {
            Vector3 origin = worldPos + Vector3.up * 0.45f;
            if (!Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 2.2f, EnvRayMask, QueryTriggerInteraction.Ignore))
                return FootstepSurfaceKind.Earth;

            Collider col = hit.collider;
            if (col == null) return FootstepSurfaceKind.Concrete;

            try
            {
                string vanSurf = FootstepSounds.Surface(col);
                if (!string.IsNullOrEmpty(vanSurf) && !string.Equals(vanSurf, "Concrete", System.StringComparison.OrdinalIgnoreCase))
                    return TacticalAudioModel.ClassifyFootstepSurface(vanSurf);
            }
            catch (System.Exception ex)
            {
                Diagnostics.ModDiagnostics.LogCaught("Acoustics.ProbeVanillaFloor", ex);
            }

            // Inspect collider name, material name & parent name (catches TestRoom/TrenchRedoubt/AssaultHouse/Terrain floors!)
            string colName = col.name ?? "";
            FootstepSurfaceKind byName = TacticalAudioModel.ClassifyFootstepSurface(colName);
            if (byName != FootstepSurfaceKind.Concrete || colName.ToLowerInvariant().Contains("concrete") || colName.ToLowerInvariant().Contains("floor"))
                return byName;

            Renderer rend = col.GetComponent<Renderer>();
            if (rend != null && rend.sharedMaterial != null && !string.IsNullOrEmpty(rend.sharedMaterial.name))
            {
                FootstepSurfaceKind byMat = TacticalAudioModel.ClassifyFootstepSurface(rend.sharedMaterial.name);
                if (byMat != FootstepSurfaceKind.Concrete) return byMat;
            }

            if (col.GetType().Name.IndexOf("Terrain", System.StringComparison.OrdinalIgnoreCase) >= 0)
                return FootstepSurfaceKind.Earth;

            Transform parent = col.transform.parent;
            if (parent != null && !string.IsNullOrEmpty(parent.name))
            {
                return TacticalAudioModel.ClassifyFootstepSurface(parent.name);
            }
            return FootstepSurfaceKind.Concrete;
        }
    }
}
