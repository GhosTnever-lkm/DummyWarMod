using System;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Audio;
using DummyWarMod.Simulation;
using DummyWarMod.TestLab;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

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
        private Texture2D binocularMask, tubeGrain;
        private GameObject nvgOverlay;
        private RawImage grainImage, maskImage;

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
            if (binocularMask != null) Destroy(binocularMask);
            if (tubeGrain != null) Destroy(tubeGrain);
            if (nvgOverlay != null) Destroy(nvgOverlay);
            if (Instance == this) Instance = null;
        }

        public void ClearAll()
        {
            State = NvgRuntimeState.CreateFresh();
            pendingFlash01 = 0f;
            pendingMuzzleFlash01 = 0f;
            pendingFireAmbient01 = 0f;
            if (irLight != null) irLight.enabled = false;
            if (nvgOverlay != null) nvgOverlay.SetActive(false);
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
            bool overlayVisible = IsNvgActive && ModConfig.EnableFirstPersonPolish.Value && !GameMenu.Blocking
                && !UI.ModUI.IsAnyWindowOpen && !UI.OperatorLoadoutUI.IsOpen
                && (FpvDroneSystem.Instance == null || !FpvDroneSystem.Instance.IsPilotingFpv);
            if (overlayVisible) WarmupVisualAssets();
            if (nvgOverlay != null) nvgOverlay.SetActive(overlayVisible);
            if (overlayVisible && grainImage != null)
            {
                int phase = (int)(Time.unscaledTime * 24f);
                grainImage.uvRect = new Rect((phase * 37 % 128) / 128f, (phase * 53 % 128) / 128f,
                    Screen.width / 128f, Screen.height / 128f);
                float width = Mathf.Max(Screen.width, Screen.height * 2f);
                maskImage.rectTransform.sizeDelta = new Vector2(width, width * 0.5f);
            }
        }

        private int cachedNvgKey = int.MinValue;
        public void WarmupVisualAssets()
        {
            if (TestLabConfig.IsHeadless || !ModConfig.EnableFirstPersonPolish.Value || binocularMask != null) return;
            binocularMask = new Texture2D(512, 256, TextureFormat.RGBA32, false)
                { name = "DW_Gen3Binocular512x256", hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            var mask = new Color32[512 * 256];
            for (int y = 0; y < 256; y++) for (int x = 0; x < 512; x++)
            {
                float dy = (y - 127.5f) / 119f;
                float left = (x - 205f) / 119f, right = (x - 307f) / 119f;
                float radius = Mathf.Min(Mathf.Sqrt(left * left + dy * dy), Mathf.Sqrt(right * right + dy * dy));
                float alpha = Mathf.Clamp01((radius - 0.90f) / 0.10f);
                mask[y * 512 + x] = new Color32(2,3,3,(byte)(alpha * 255f));
            }
            binocularMask.SetPixels32(mask); binocularMask.Apply(false, true);
            tubeGrain = new Texture2D(128, 128, TextureFormat.RGBA32, false)
                { name = "DW_Gen3TubeGrain128", hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Point };
            var grain = new Color32[128 * 128];
            uint rng = 89123;
            for (int i = 0; i < grain.Length; i++)
            {
                rng = rng * 1664525u + 1013904223u;
                byte value = (byte)(rng >> 24);
                grain[i] = new Color32(value,value,value,180);
            }
            tubeGrain.SetPixels32(grain); tubeGrain.Apply(false, true);
            nvgOverlay = new GameObject("DW_Gen3Overlay", typeof(RectTransform), typeof(Canvas)) { hideFlags = HideFlags.HideAndDontSave };
            nvgOverlay.transform.SetParent(transform, false);
            Canvas canvas = nvgOverlay.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 800;
            var grainGo = new GameObject("TubeGrain", typeof(RectTransform), typeof(RawImage)) { hideFlags = HideFlags.HideAndDontSave };
            grainGo.transform.SetParent(nvgOverlay.transform, false);
            grainImage = grainGo.GetComponent<RawImage>();
            grainImage.texture = tubeGrain; grainImage.color = new Color(1f,1f,1f,0.045f); grainImage.raycastTarget = false;
            UI.TacticalTheme.Fill(grainImage.rectTransform);
            var maskGo = new GameObject("BinocularMask", typeof(RectTransform), typeof(RawImage)) { hideFlags = HideFlags.HideAndDontSave };
            maskGo.transform.SetParent(nvgOverlay.transform, false);
            maskImage = maskGo.GetComponent<RawImage>();
            maskImage.texture = binocularMask; maskImage.raycastTarget = false;
            maskImage.rectTransform.anchorMin = maskImage.rectTransform.anchorMax = new Vector2(0.5f,0.5f);
            maskImage.rectTransform.pivot = new Vector2(0.5f,0.5f);
            maskImage.rectTransform.anchoredPosition = Vector2.zero;
            nvgOverlay.SetActive(false);
        }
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

            // Gen-3 mask/grain are two non-interactive RawImages (DrawTextureWithTexCoords is stripped).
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
