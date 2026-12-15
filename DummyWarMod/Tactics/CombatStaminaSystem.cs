using System;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Simulation;
using DummyWarMod.TestLab;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Tactics
{
    /// <summary>
    /// Runtime system for Combat Stamina, Weapon Encumbrance, Aim Hold-Breath Stabilization
    /// ([LeftShift] while holding RMB), ATLS Blood-Loss Fatigue, and procedural breathing audio.
    /// Integrates seamlessly with TacticalWeaponFeelSystem to steady/heave weapon sway!
    /// </summary>
    public sealed class CombatStaminaSystem : MonoBehaviour
    {
        public static CombatStaminaSystem Instance { get; private set; }

        public CombatStaminaState State { get; private set; } = CombatStaminaState.CreateFresh();
        public float CurrentSwayMultiplier => State.SwayMultiplier > 0.05f ? State.SwayMultiplier : 1f;
        public bool IsHoldingBreath => State.IsHoldingBreath;

        private AudioSource breathAudio;
        private AudioClip heavyBreathClip;
        private AudioClip holdInhaleClip;
        private float nextBreathSoundAt;
        private bool wasHoldingBreath;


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
            if (heavyBreathClip != null) Destroy(heavyBreathClip);
            if (holdInhaleClip != null) Destroy(holdInhaleClip);
            if (Instance == this) Instance = null;
        }

        public void ClearAll()
        {
            State = CombatStaminaState.CreateFresh();
            wasHoldingBreath = false;
        }

        public void NotifyCombatAdrenaline(float seconds)
        {
            if (seconds <= 0f) return;
            var s = State;
            if (seconds > s.AdrenalineSec) s.AdrenalineSec = seconds;
            State = s;
        }

        private void EnsureAudio()
        {
            if (breathAudio != null || TestLabConfig.IsHeadless) return;
            breathAudio = gameObject.AddComponent<AudioSource>();
            breathAudio.playOnAwake = false;
            breathAudio.spatialBlend = 0f;

            // Procedural filtered soft breath-noise clips (~32 KB total, zero external assets)
            heavyBreathClip = CreateBreathClip("DW_HeavyBreath", 0.55f, 0.14f);
            holdInhaleClip = CreateBreathClip("DW_HoldInhale", 0.28f, 0.09f);
        }

        private static AudioClip CreateBreathClip(string name, float durationSec, float amp)
        {
            int rate = 16000;
            int samples = Mathf.Max(256, (int)(rate * durationSec));
            var data = new float[samples];
            uint seed = 0x51A7F3u;
            float lp = 0f;
            for (int i = 0; i < samples; i++)
            {
                seed = seed * 1664525u + 1013904223u;
                float white = ((seed >> 8) & 0xFFFF) / 32768f - 1f;
                lp = lp * 0.88f + white * 0.12f;
                float env = Mathf.Sin(3.14159265f * i / samples);
                data[i] = lp * env * amp;
            }
            AudioClip clip = AudioClip.Create(name, samples, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private void Update()
        {
            if (TestLabConfig.IsHeadless) return;

            BattleDirector dir = BattleDirector.Instance;
            ArenaTarget player = dir != null && dir.Possessed != null ? dir.Possessed.Body : null;
            if (player == null || player.DeadFor > 0f || (TacticalVehicleSystem.Instance != null && TacticalVehicleSystem.Instance.IsPlayerInVehicle))
            {
                State = CombatStaminaState.CreateFresh();
                wasHoldingBreath = false;
                return;
            }

            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            float speed = player.Body != null && player.Body.Pelvis != null && player.Body.Pelvis.Body != null
                ? player.Body.Pelvis.Body.velocity.magnitude
                : 0f;

            bool blocked = UI.ModUI.IsAnyWindowOpen || SandboxEditor.Typing
                || (FpvDroneSystem.Instance != null && FpvDroneSystem.Instance.IsPilotingFpv);

            bool isAiming = !blocked && Input.GetMouseButton(1);
            bool shiftHeld = !blocked && Input.GetKey(KeyCode.LeftShift);
            bool isSprinting = shiftHeld && !isAiming && speed > 2.0f;
            bool holdBreathInput = isAiming && shiftHeld;

            string weaponName = player.Rifle != null && player.Rifle.Def != null ? player.Rifle.Def.Name : null;
            float weightKg = CombatStaminaModel.EstimateWeaponWeightKg(weaponName);

            float bloodLoss01 = 0f;
            if (DeepPhysiologyRuntime.Instance != null &&
                DeepPhysiologyRuntime.Instance.TryGetPlayerState(out HemodynamicsState hemo, out _))
            {
                bloodLoss01 = Mathf.Clamp01((5000f - hemo.BloodVolumeMl) / 2500f);
            }

            State = CombatStaminaModel.Step(State, speed, isSprinting, isAiming, holdBreathInput, weightKg, bloodLoss01, dt);

            EnsureAudio();
            float now = Time.time;
            if (State.IsHoldingBreath && !wasHoldingBreath && breathAudio != null && holdInhaleClip != null)
            {
                breathAudio.pitch = 1.05f;
                breathAudio.PlayOneShot(holdInhaleClip, 0.5f);
            }
            else if (State.HeavyBreathing01 > 0.25f && !State.IsHoldingBreath && breathAudio != null && heavyBreathClip != null && now >= nextBreathSoundAt)
            {
                nextBreathSoundAt = now + Mathf.Lerp(1.35f, 0.78f, State.HeavyBreathing01);
                breathAudio.pitch = Mathf.Lerp(0.92f, 1.12f, State.HeavyBreathing01);
                breathAudio.PlayOneShot(heavyBreathClip, 0.35f + State.HeavyBreathing01 * 0.45f);
            }
            wasHoldingBreath = State.IsHoldingBreath;
        }

        private int cachedStaminaPct = -1;
        private string cachedStaminaTag = string.Empty;

        private void OnGUI()
        {
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            if (TestLabConfig.IsHeadless || GameMenu.Blocking || UI.ModUI.IsAnyWindowOpen || UI.OperatorLoadoutUI.IsOpen) return;
            if (State.Stamina01 >= 0.98f && !State.IsHoldingBreath && State.BreathHold01 >= 0.98f) return;
            if (FpvDroneSystem.Instance != null && FpvDroneSystem.Instance.IsPilotingFpv) return;

            bool showBreath = State.IsHoldingBreath || State.BreathHold01 < 0.98f;
            float x = 16f;
            float boxH = showBreath ? 46f : 34f;
            float y = Screen.height - 62f - boxH;
            float w = 224f;

            Color accent = State.IsExhausted
                ? UI.TacticalTheme.AccentNegative
                : (State.IsHoldingBreath ? UI.TacticalTheme.AccentSteel : UI.TacticalTheme.AccentPositive);
            UI.TacticalTheme.DrawHudPanel(new Rect(x, y, w, boxH), accent, 0.84f);

            string tag;
            if (State.IsHoldingBreath)
                tag = "ЗАДЕРЖКА ДЫХАНИЯ (-78% качка)";
            else if (State.IsExhausted)
                tag = "ОДЫШКА (низкая выносливость)";
            else
            {
                int pct = Mathf.RoundToInt(State.Stamina01 * 100f);
                if (pct != cachedStaminaPct)
                {
                    cachedStaminaPct = pct;
                    cachedStaminaTag = $"ВЫНОСЛИВОСТЬ  {pct}%";
                }
                tag = cachedStaminaTag;
            }

            GUIStyle st = UI.TacticalTheme.GetHudStyle(TextAnchor.MiddleLeft, 10, true);
            st.normal.textColor = State.IsHoldingBreath ? UI.TacticalTheme.AccentSteel : UI.TacticalTheme.TextPrimary;
            GUI.Label(new Rect(x + 9f, y + 3f, w - 16f, 15f), tag, st);

            UI.TacticalTheme.DrawHudBar(
                new Rect(x + 9f, y + 21f, w - 18f, 6f),
                State.Stamina01,
                State.IsExhausted ? UI.TacticalTheme.AccentNegative : UI.TacticalTheme.AccentPositive);

            if (showBreath)
            {
                UI.TacticalTheme.DrawHudBar(
                    new Rect(x + 9f, y + 31f, w - 18f, 5f),
                    State.BreathHold01,
                    UI.TacticalTheme.AccentSteel);
            }
        }
    }
}
