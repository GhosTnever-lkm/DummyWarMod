using System;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Audio;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using DummyWarMod.TestLab;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Weapons
{
    /// <summary>
    /// Runtime system for Pillar B (#11-#20):
    /// Dynamic Wind & Wind Drift, Scope Zeroing ([PageUp]/[PageDown]), Barrel Heat Mirage,
    /// Suppressor Overheat/Wear, Bolt Lock on Empty, Live Ammo Switcher ([Alt+T]),
    /// Dry-Fire Click, DOPE Card HUD, Tap-Rack-Bang Jam Clear ([Alt+X]).
    /// </summary>
    public sealed class AdvancedWeaponRealismSystem : MonoBehaviour
    {
        public static AdvancedWeaponRealismSystem Instance { get; private set; }

        public WindState CurrentWind { get; private set; }
        public float CurrentZeroMeters { get; private set; } = 100f;
        public LiveAmmoKind CurrentAmmoKind { get; private set; } = LiveAmmoKind.FMJ;
        public SuppressorThermalState SuppressorState { get; private set; }
        public float BarrelHeat01 { get; private set; }
        public bool IsJammed { get; private set; }
        public bool IsBoltLockedOpen { get; private set; }

        private float jamCooldownSec;
        private AudioSource clickSource;
        private AudioClip dryClickClip;
        private GUIStyle dopeStyle;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnSceneLoaded(Scene s, LoadSceneMode m)
        {
            if (m == LoadSceneMode.Single) ResetDefaults();
        }

        private void Start()
        {
            if (!TestLabConfig.IsHeadless)
            {
                BuildDryFireClickClip();
            }
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (dryClickClip != null) Destroy(dryClickClip);
            if (Instance == this) Instance = null;
        }

        public void ResetDefaults()
        {
            CurrentZeroMeters = 100f;
            CurrentAmmoKind = LiveAmmoKind.FMJ;
            BarrelHeat01 = 0f;
            SuppressorState = default;
            IsJammed = false;
            IsBoltLockedOpen = false;
        }

        private void BuildDryFireClickClip()
        {
            int sr = 22050;
            int len = 1400; // ~63 ms metallic click
            float[] data = new float[len];
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)sr;
                float env = Mathf.Exp(-t * 95f);
                data[i] = (Mathf.Sin(t * 2f * 3.14159265f * 2650f) * 0.55f + Mathf.Sin(t * 2f * 3.14159265f * 4120f) * 0.35f) * env;
            }
            dryClickClip = AudioClip.Create("DW_DryFireClick", len, 1, sr, false);
            dryClickClip.SetData(data, 0);
            clickSource = gameObject.AddComponent<AudioSource>();
            clickSource.spatialBlend = 0f;
            clickSource.playOnAwake = false;
        }

        public void PlayDryFireClick()
        {
            if (TestLabConfig.IsHeadless || clickSource == null || dryClickClip == null) return;
            clickSource.PlayOneShot(dryClickClip, 0.55f);
        }

        public void CycleZeroing(int direction)
        {
            CurrentZeroMeters = AdvancedBallisticsModel.CycleZeroingMeters(CurrentZeroMeters, direction);
            CombatImmersionSystem.Instance?.PushRadioSitrep($"Пристрелка прицела: {CurrentZeroMeters:0} м");
        }

        public void CycleAmmoKind()
        {
            int next = ((int)CurrentAmmoKind + 1) % 5;
            CurrentAmmoKind = (LiveAmmoKind)next;
            CombatImmersionSystem.Instance?.PushRadioSitrep("Боеприпасы: " + AdvancedBallisticsModel.GetAmmoLabel(CurrentAmmoKind));
        }

        public void NotifyPlayerShot(int magAmmoRemaining)
        {
            BarrelHeat01 = Mathf.Clamp01(BarrelHeat01 + 0.048f);
            SuppressorState = AdvancedBallisticsModel.StepSuppressorHeat(SuppressorState.Heat01, true, 0.02f);
            IsBoltLockedOpen = AdvancedBallisticsModel.ShouldBoltLockOpen(magAmmoRemaining);
        }

        public bool TryClearJamTapRackBang()
        {
            bool j = IsJammed;
            float cd = jamCooldownSec;
            bool cleared = AdvancedBallisticsModel.TryTapRackBangClear(ref j, ref cd);
            IsJammed = j;
            jamCooldownSec = cd;
            if (cleared)
            {
                PlayDryFireClick();
                CombatImmersionSystem.Instance?.PushRadioSitrep("Задержка устранена (Tap-Rack-Bang)");
            }
            return cleared;
        }

        private void Update()
        {
            float dt = ModCameraUtil.SafeClampDt(Time.deltaTime);
            int weather = 0;
            if (DynamicWeatherAndAcousticsSystem.Instance != null)
                weather = (int)DynamicWeatherAndAcousticsSystem.Instance.CurrentWeather;

            CurrentWind = AdvancedBallisticsModel.StepWind(Time.time, weather);
            BarrelHeat01 = Mathf.Max(0f, BarrelHeat01 - 0.045f * dt);
            SuppressorState = AdvancedBallisticsModel.StepSuppressorHeat(SuppressorState.Heat01, false, dt);
            if (jamCooldownSec > 0f) jamCooldownSec = Mathf.Max(0f, jamCooldownSec - dt);

            if (TestLabConfig.IsHeadless || GameMenu.Blocking || UI.ModUI.IsAnyWindowOpen || SandboxEditor.Typing) return;

            bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
            if (Input.GetKeyDown(KeyCode.PageUp)) CycleZeroing(1);
            else if (Input.GetKeyDown(KeyCode.PageDown)) CycleZeroing(-1);
            else if (alt && Input.GetKeyDown(KeyCode.T)) CycleAmmoKind();
            else if (alt && Input.GetKeyDown(KeyCode.X))
            {
                if (!TryClearJamTapRackBang()) PlayDryFireClick();
            }
        }

        private float nextDopeRefreshAt;
        private string cachedDopeLine = string.Empty;

        private void OnGUI()
        {
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            if (TestLabConfig.IsHeadless || GameMenu.Blocking || UI.ModUI.IsAnyWindowOpen) return;
            if (FpvDroneSystem.Instance != null && FpvDroneSystem.Instance.IsPilotingFpv) return;
            if (TacticalEquipmentSystem.Instance == null || !TacticalEquipmentSystem.Instance.BinocularsActive)
            {
                // Show compact ballistic status only if heat/zeroing/non-FMJ active
                if (CurrentZeroMeters <= 100.5f && CurrentAmmoKind == LiveAmmoKind.FMJ && BarrelHeat01 < 0.55f)
                    return;
            }

            if (dopeStyle == null)
            {
                dopeStyle = new GUIStyle(GUI.skin.label) { fontSize = 11, fontStyle = FontStyle.Bold };
                dopeStyle.normal.textColor = new Color(0.92f, 0.94f, 0.82f);
            }

            float now = Time.unscaledTime;
            if (now >= nextDopeRefreshAt || string.IsNullOrEmpty(cachedDopeLine))
            {
                nextDopeRefreshAt = now + 0.20f;
                float drift100 = AdvancedBallisticsModel.ComputeCrosswindDriftMeters(100f, 820f, CurrentWind.SpeedMps);
                string mirage = AdvancedBallisticsModel.ComputeBarrelMirageIntensity(BarrelHeat01) > 0.05f ? " | МАРЕВО!" : string.Empty;
                cachedDopeLine = $"[БК: {AdvancedBallisticsModel.GetAmmoLabel(CurrentAmmoKind)} | Zero: {CurrentZeroMeters:0}м | Ветер: {CurrentWind.SpeedMps:0.0} м/с ({drift100 * 100f:0.0} см/100м){mirage}]";
            }
            GUI.Label(new Rect(14, Screen.height - 60, 560, 22), cachedDopeLine, dopeStyle);
        }
    }
}
