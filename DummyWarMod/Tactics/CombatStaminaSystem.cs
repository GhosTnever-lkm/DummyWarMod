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

        private Texture2D hudPixel;
        private GUIStyle labelStyle;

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
            if (hudPixel != null) Destroy(hudPixel);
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
            if (TestLabConfig.IsHeadless || GameMenu.Blocking || UI.ModUI.IsAnyWindowOpen) return;
            if (State.Stamina01 >= 0.98f && !State.IsHoldingBreath && State.BreathHold01 >= 0.98f) return;
            if (FpvDroneSystem.Instance != null && FpvDroneSystem.Instance.IsPilotingFpv) return;

            if (hudPixel == null)
            {
                hudPixel = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
                hudPixel.SetPixel(0, 0, Color.white);
                hudPixel.Apply();
                hudPixel.hideFlags = HideFlags.HideAndDontSave;
            }
            if (labelStyle == null)
            {
                labelStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 11,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleLeft
                };
            }

            float x = 18f;
            float y = Screen.height - 64f;
            float w = 164f;

            // Stamina bar
            GUI.color = new Color(0f, 0f, 0f, 0.58f);
            GUI.DrawTexture(new Rect(x, y, w, 10f), hudPixel);
            GUI.color = State.IsExhausted
                ? new Color(0.92f, 0.26f, 0.22f, 0.92f)
                : new Color(0.28f, 0.82f, 0.52f, 0.90f);
            GUI.DrawTexture(new Rect(x + 1f, y + 1f, (w - 2f) * State.Stamina01, 8f), hudPixel);

            // Breath hold bar (when aiming / recovering breath)
            if (State.IsHoldingBreath || State.BreathHold01 < 0.98f)
            {
                GUI.color = new Color(0f, 0f, 0f, 0.58f);
                GUI.DrawTexture(new Rect(x, y + 13f, w, 7f), hudPixel);
                GUI.color = State.IsHoldingBreath
                    ? new Color(0.32f, 0.78f, 1f, 0.95f)
                    : new Color(0.45f, 0.65f, 0.85f, 0.75f);
                GUI.DrawTexture(new Rect(x + 1f, y + 14f, (w - 2f) * State.BreathHold01, 5f), hudPixel);
            }

            GUI.color = Color.white;
            labelStyle.normal.textColor = State.IsHoldingBreath ? new Color(0.45f, 0.88f, 1f) : new Color(0.88f, 0.92f, 0.90f);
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
                    cachedStaminaTag = $"ВЫНОСЛИВОСТЬ {pct}%";
                }
                tag = cachedStaminaTag;
            }
            GUI.Label(new Rect(x, y - 16f, 230f, 16f), tag, labelStyle);
        }
    }
}
