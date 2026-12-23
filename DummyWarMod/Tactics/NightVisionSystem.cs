using System;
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
    /// Runtime Helmet-Mounted Night Vision Goggles ([F4] / [O]):
    /// - Cycles Off -> Gen-3 Green Phosphor (P43) -> White Phosphor (WP45)
    /// - Camera-mounted IR illuminator spotlight (28m range), binocular vignette, battery &amp; auto-gating bloom protection
    /// </summary>
    public sealed class NightVisionSystem : MonoBehaviour
    {
        public static NightVisionSystem Instance { get; private set; }

        public NvgRuntimeState State { get; private set; } = NvgRuntimeState.CreateFresh();
        public bool IsNvgActive => State.Mode != NvgTubeMode.Off;

        private Light irLight;
        private float pendingFlash01;
        private float pendingMuzzleFlash01;
        private float pendingFireAmbient01;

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
            if (irLight != null) { Destroy(irLight.gameObject); irLight = null; }
            if (Instance == this) Instance = null;
        }

        public void ClearAll()
        {
            State = NvgRuntimeState.CreateFresh();
            pendingFlash01 = 0f;
            pendingMuzzleFlash01 = 0f;
            pendingFireAmbient01 = 0f;
            if (irLight != null) irLight.enabled = false;
        }

        public void NotifyBrightFlash(float intensity01)
        {
            if (float.IsNaN(intensity01) || float.IsInfinity(intensity01)) return;
            if (intensity01 > pendingFlash01) pendingFlash01 = Mathf.Clamp01(intensity01);
        }

        public void NotifyFlashSource(float rawBrightness01, float distanceM, float falloffRangeM, bool isMuzzleFlash = false, bool isContinuousFire = false)
        {
            float intensity = NightVisionModel.ComputeFlashSourceIntensity01(rawBrightness01, distanceM, falloffRangeM, isContinuousFire);
            if (intensity <= 0f) return;
            if (isContinuousFire)
            {
                if (intensity > pendingFireAmbient01) pendingFireAmbient01 = intensity;
            }
            else if (isMuzzleFlash)
            {
                if (intensity > pendingMuzzleFlash01) pendingMuzzleFlash01 = intensity;
            }
            else
            {
                if (intensity > pendingFlash01) pendingFlash01 = intensity;
            }
        }

        public void CycleNvgMode()
        {
            if (TestLabConfig.IsHeadless) return;
            var s = State;
            if (s.Battery01 <= 0.01f)
            {
                CombatImmersionSystem.Instance?.PushRadioSitrep("ПНВ: батарея разряжена (пополните у ящика снабжения)");
                return;
            }

            s.Mode = NightVisionModel.CycleMode(s.Mode);
            State = s;
            string label = s.Mode == NvgTubeMode.Off
                ? "Шлемный ПНВ: ВЫКЛ"
                : (s.Mode == NvgTubeMode.GreenP43 ? "ПНВ Gen-3 (Зелёный P43) ВКЛ" : "ПНВ Gen-3 (Белый фосфор) ВКЛ");
            CombatImmersionSystem.Instance?.PushRadioSitrep(label);
        }

        private void EnsureIrLight()
        {
            if (irLight != null || TestLabConfig.IsHeadless) return;
            var go = new GameObject("DW_HelmetNvg_IRLight");
            go.hideFlags = HideFlags.HideAndDontSave;
            irLight = go.AddComponent<Light>();
            irLight.type = LightType.Spot;
            irLight.range = 32f;
            irLight.spotAngle = 82f;
            irLight.intensity = 2.1f;
            irLight.enabled = false;
        }

        private void Update()
        {
            if (TestLabConfig.IsHeadless) return;

            if (!GameMenu.Blocking && !UI.ModUI.IsAnyWindowOpen && !SandboxEditor.Typing && Input.GetKeyDown(KeyCode.F4))
            {
                CycleNvgMode();
            }

            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            State = NightVisionModel.StepWithSources(State, pendingFlash01, pendingMuzzleFlash01, pendingFireAmbient01, dt);
            pendingFlash01 = 0f;
            pendingMuzzleFlash01 = 0f;
            pendingFireAmbient01 = 0f;

            bool showLight = IsNvgActive && (FpvDroneSystem.Instance == null || !FpvDroneSystem.Instance.IsPilotingFpv);
            if (showLight)
            {
                EnsureIrLight();
                Camera cam = ModCameraUtil.GetActiveCamera();
                if (cam != null && irLight != null)
                {
                    irLight.enabled = true;
                    irLight.transform.position = cam.transform.position;
                    irLight.transform.rotation = cam.transform.rotation;
                    irLight.color = State.Mode == NvgTubeMode.WhitePhosphor
                        ? new Color(0.76f, 0.90f, 1f)
                        : new Color(0.55f, 1f, 0.62f);
                    irLight.intensity = 2.0f * State.EffectiveGain;
                }
                else if (irLight != null)
                {
                    irLight.enabled = false;
                }
            }
            else if (irLight != null)
            {
                irLight.enabled = false;
            }
        }

        private int cachedNvgKey = int.MinValue;
        private string cachedNvgLabel = string.Empty;

        private void OnGUI()
        {
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            if (TestLabConfig.IsHeadless || !IsNvgActive || GameMenu.Blocking || UI.ModUI.IsAnyWindowOpen || UI.OperatorLoadoutUI.IsOpen) return;
            if (FpvDroneSystem.Instance != null && FpvDroneSystem.Instance.IsPilotingFpv) return;

            Texture2D p = UI.TacticalTheme.ImGuiPixel;
            bool wp = State.Mode == NvgTubeMode.WhitePhosphor;
            Color tint = wp
                ? new Color(0.42f, 0.68f, 0.88f, 0.19f + State.AutoGateBloom01 * 0.42f)
                : new Color(0.14f, 0.78f, 0.24f, 0.21f + State.AutoGateBloom01 * 0.42f);

            // Phosphor screen wash
            GUI.color = tint;
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), p);

            // Subtle binocular edge frame
            float sideW = Screen.width * 0.06f;
            float topH = Screen.height * 0.05f;
            GUI.color = new Color(0.03f, 0.035f, 0.042f, 0.64f);
            GUI.DrawTexture(new Rect(0f, 0f, sideW, Screen.height), p);
            GUI.DrawTexture(new Rect(Screen.width - sideW, 0f, sideW, Screen.height), p);
            GUI.DrawTexture(new Rect(sideW, 0f, Screen.width - sideW * 2f, topH), p);
            GUI.DrawTexture(new Rect(sideW, Screen.height - topH, Screen.width - sideW * 2f, topH), p);
            GUI.color = Color.white;

            int batPct = Mathf.RoundToInt(State.Battery01 * 100f);
            int nvgKey = (batPct << 1) | (wp ? 1 : 0);
            if (nvgKey != cachedNvgKey)
            {
                cachedNvgKey = nvgKey;
                string modeLabel = wp ? "NVG GEN-3 WP45" : "NVG GEN-3 P43";
                cachedNvgLabel = $"{modeLabel} · BAT {batPct}% · [F4]";
            }
            Color chipCol = wp ? UI.TacticalTheme.AccentSteel : UI.TacticalTheme.AccentPositive;
            UI.TacticalTheme.DrawHudChip(new Rect(Screen.width * 0.5f - 140f, 32f, 280f, 22f), cachedNvgLabel, chipCol, chipCol, TextAnchor.MiddleCenter, 11);
        }
    }
}
