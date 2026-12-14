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

        public WeatherMode CurrentWeather => currentWeather;
        public WeatherProfile CurrentWeatherProfile => AtmosphereWeatherModel.GetWeatherProfile(currentWeather);
        public AcousticProfile CurrentAcoustics => currentAcoustics;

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
            if (rainObj != null) Destroy(rainObj);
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
        }

        private void EnsureRainEmitter()
        {
            if (rainObj != null) return;
            rainObj = new GameObject("ModRainEmitter");
            DontDestroyOnLoad(rainObj);

            rainPs = rainObj.AddComponent<ParticleSystem>();
            var main = rainPs.main;
            main.loop = true;
            main.startLifetime = 0.75f;
            main.startSpeed = 18f;
            main.startSize = 0.045f;
            main.startColor = new Color(0.75f, 0.82f, 0.90f, 0.42f);
            main.maxParticles = 160; // Intel UHD friendly
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var emission = rainPs.emission;
            emission.rateOverTime = 140f;

            var shape = rainPs.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(22f, 0.5f, 22f);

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
                rainObj.transform.position = cam.transform.position + new Vector3(0f, 12f, 0f);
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
            bool roof = Physics.Raycast(pos, Vector3.up, 7.5f, EnvRayMask);
            int walls = 0;
            if (Physics.Raycast(pos, Vector3.forward, 8.5f, EnvRayMask)) walls++;
            if (Physics.Raycast(pos, Vector3.back, 8.5f, EnvRayMask)) walls++;
            if (Physics.Raycast(pos, Vector3.left, 8.5f, EnvRayMask)) walls++;
            if (Physics.Raycast(pos, Vector3.right, 8.5f, EnvRayMask)) walls++;
            currentAcoustics = AtmosphereWeatherModel.EvaluateAcoustics(roof, walls);
        }
    }
}
