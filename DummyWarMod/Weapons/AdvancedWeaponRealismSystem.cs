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
        public float ThermalMirage01 { get; private set; }
        public float BurstThermalStress01 { get; private set; }
        public int ConsecutiveShots { get; private set; }
        public bool IsJammed { get; private set; }
        public bool IsBoltLockedOpen { get; private set; }

        private float jamCooldownSec;
        private float lastShotTime = -10f;
        private float nextBarrelWispAt;
        private AudioSource clickSource;
        private AudioClip dryClickClip;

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
            ThermalMirage01 = 0f;
            BurstThermalStress01 = 0f;
            ConsecutiveShots = 0;
            lastShotTime = -10f;
            jamCooldownSec = 0f;
            nextDopeRefreshAt = 0f;
            cachedDopeLine = string.Empty;
            SuppressorState = default;
            IsJammed = false;
            IsBoltLockedOpen = false;
        }

        private static float Sanitize01(float v)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) return 0f;
            return Mathf.Clamp01(v);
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
            NotifyPlayerShot(magAmmoRemaining, false);
        }

        public void NotifyPlayerShot(int magAmmoRemaining, bool isMachineGun)
        {
            float now = Time.time;
            ConsecutiveShots = (now - lastShotTime <= 0.45f) ? ConsecutiveShots + 1 : 1;
            lastShotTime = now;
            BarrelHeat01 = Sanitize01(Sanitize01(BarrelHeat01) + 0.012f);
            ThermalMirage01 = Sanitize01(WeaponReliabilityModel.ComputeThermalMirage01(BarrelHeat01));
            BurstThermalStress01 = Sanitize01(WeaponReliabilityModel.ComputeBurstThermalStress01(BarrelHeat01, ConsecutiveShots, isMachineGun));
            SuppressorState = AdvancedBallisticsModel.StepSuppressorHeat(Sanitize01(SuppressorState.Heat01), true, 0.02f);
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
            BarrelHeat01 = Sanitize01(Sanitize01(BarrelHeat01) - 0.016f * dt);
            if (ConsecutiveShots > 0 && Time.time - lastShotTime > 0.65f) ConsecutiveShots = 0;
            ThermalMirage01 = Sanitize01(WeaponReliabilityModel.ComputeThermalMirage01(BarrelHeat01));
            BurstThermalStress01 = Sanitize01(WeaponReliabilityModel.ComputeBurstThermalStress01(BarrelHeat01, ConsecutiveShots, false));
            SuppressorState = AdvancedBallisticsModel.StepSuppressorHeat(Sanitize01(SuppressorState.Heat01), false, dt);
            if (float.IsNaN(jamCooldownSec) || float.IsInfinity(jamCooldownSec) || jamCooldownSec < 0f)
                jamCooldownSec = 0f;
            else if (jamCooldownSec > 0f)
                jamCooldownSec = Mathf.Max(0f, jamCooldownSec - dt);

            if (!TestLabConfig.IsHeadless && BarrelHeat01 > 0.36f && Time.time - lastShotTime > 0.22f
                && Time.time >= nextBarrelWispAt && ShotEffects.Instance != null)
            {
                float wispHz = Mathf.Lerp(1.8f, 6.0f, Mathf.Clamp01((BarrelHeat01 - 0.36f) / 0.64f));
                nextBarrelWispAt = Time.time + (1f / wispHz);
                CombatBrain player = BattleDirector.Instance != null ? BattleDirector.Instance.Possessed : null;
                if (player != null && player.Alive && player.Body != null && player.Body.Rifle != null && player.Body.Rifle.Held)
                {
                    ShotEffects.Instance.Wisp(player.Body.Rifle.Muzzle, BarrelHeat01);
                }
            }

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
            if (TestLabConfig.IsHeadless || GameMenu.Blocking || UI.ModUI.IsAnyWindowOpen || UI.OperatorLoadoutUI.IsOpen) return;
            if (FpvDroneSystem.Instance != null && FpvDroneSystem.Instance.IsPilotingFpv) return;
            if (TacticalEquipmentSystem.Instance == null || !TacticalEquipmentSystem.Instance.BinocularsActive)
            {
                if (CurrentZeroMeters <= 100.5f && CurrentAmmoKind == LiveAmmoKind.FMJ && BarrelHeat01 < 0.55f)
                    return;
            }

            float now = Time.unscaledTime;
            if (now >= nextDopeRefreshAt || string.IsNullOrEmpty(cachedDopeLine))
            {
                nextDopeRefreshAt = now + 0.20f;
                float drift100 = AdvancedBallisticsModel.ComputeCrosswindDriftMeters(100f, 820f, CurrentWind.SpeedMps);
                string mirage = ThermalMirage01 > 0.05f ? " | МАРЕВО" : string.Empty;
                string stress = BurstThermalStress01 >= 0.65f ? " | ПЕРЕГРЕВ" : string.Empty;
                cachedDopeLine = $"БК: {AdvancedBallisticsModel.GetAmmoLabel(CurrentAmmoKind)} · Zero {CurrentZeroMeters:0}м · Ветер {CurrentWind.SpeedMps:0.0} м/с ({drift100 * 100f:0.0} см/100м){mirage}{stress}";
            }

            Color acc = BarrelHeat01 >= 0.72f ? UI.TacticalTheme.AccentOrange : UI.TacticalTheme.AccentBrass;
            UI.TacticalTheme.DrawHudChip(
                new Rect(16f, Screen.height - 54f, 480f, 24f),
                cachedDopeLine,
                UI.TacticalTheme.TextPrimary,
                acc,
                TextAnchor.MiddleLeft,
                11);
        }
    }
}
