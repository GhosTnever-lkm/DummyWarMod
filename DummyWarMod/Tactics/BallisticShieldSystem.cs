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
    /// Runtime CQB Ballistic Assault Shield "Vant-VM" (BR-5, [F3] / [O]):
    /// - Real physical armor plate collider in front of camera blocking incoming enemy fire
    /// - Armored viewport HUD with progressive cracks, 14 Hz tactical strobe light ([X]), &amp; integrity bar
    /// </summary>
    public sealed class BallisticShieldSystem : MonoBehaviour
    {
        public static BallisticShieldSystem Instance { get; private set; }

        public BallisticShieldState State { get; private set; } = BallisticShieldState.CreateFresh();
        public bool IsShieldDeployed => State.Deployed;
        public float ShieldFatigue01 => shieldFatigue01;
        public float EffectiveMoveSpeedMultiplier { get; private set; } = 1f;
        private const float ShieldWeightKg = 24f;
        private float shieldHoldDurationSec;
        private float shieldFatigue01;

        private GameObject shieldGo;
        private Light strobeLight;
        private Mesh meshCube;
        private Material matSteel;
        private Material matGlass;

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
            if (meshCube != null) { Destroy(meshCube); meshCube = null; }
            if (matSteel != null) { Destroy(matSteel); matSteel = null; }
            if (matGlass != null) { Destroy(matGlass); matGlass = null; }
            if (Instance == this) Instance = null;
        }

        public void ClearAll()
        {
            DestroyShieldVisual();
            State = BallisticShieldState.CreateFresh();
            shieldHoldDurationSec = 0f;
            shieldFatigue01 = 0f;
            EffectiveMoveSpeedMultiplier = 1f;
        }

        public void ToggleShield()
        {
            if (TestLabConfig.IsHeadless) return;
            var s = State;
            if (!s.Deployed && s.Durability01 <= 0.02f)
            {
                CombatImmersionSystem.Instance?.PushRadioSitrep("Щит «Вант-ВМ» разрушен (восстановите у ящика снабжения)");
                return;
            }
            s.Deployed = !s.Deployed;
            if (!s.Deployed)
            {
                s.StrobeActive = false;
                shieldHoldDurationSec = 0f;
                EffectiveMoveSpeedMultiplier = 1f;
            }
            State = s;

            if (s.Deployed) EnsureShieldVisual();
            else DestroyShieldVisual();

            CombatImmersionSystem.Instance?.PushRadioSitrep(
                s.Deployed ? "Штурмовой щит «Вант-ВМ» ПОДНЯТ | [X] стробоскоп, [F3] убрать" : "Штурмовой щит «Вант-ВМ» убран");
        }

        public void RegisterShieldImpact(float energyKj, bool isExplosive)
        {
            if (!State.Deployed || float.IsNaN(energyKj) || float.IsInfinity(energyKj) || energyKj < 0f) return;
            State = BallisticShieldModel.ApplyImpact(State, energyKj, isExplosive);
            if (!State.Deployed)
            {
                DestroyShieldVisual();
                CombatImmersionSystem.Instance?.PushRadioSitrep("Штурмовой щит «Вант-ВМ» пробит!");
            }
        }

        private void EnsureShieldVisual()
        {
            if (shieldGo != null || TestLabConfig.IsHeadless) return;

            if (meshCube == null)
            {
                GameObject c = GameObject.CreatePrimitive(PrimitiveType.Cube);
                meshCube = Instantiate(c.GetComponent<MeshFilter>().sharedMesh);
                meshCube.hideFlags = HideFlags.HideAndDontSave;
                Destroy(c);

                Shader sh = Shader.Find("Standard") ?? Shader.Find("Diffuse");
                if (sh != null)
                {
                    matSteel = new Material(sh) { color = new Color(0.18f, 0.20f, 0.22f), hideFlags = HideFlags.HideAndDontSave };
                    if (matSteel.HasProperty("_Metallic")) matSteel.SetFloat("_Metallic", 0.65f);
                    if (matSteel.HasProperty("_Glossiness")) matSteel.SetFloat("_Glossiness", 0.28f);
                    matGlass = new Material(sh) { color = new Color(0.28f, 0.42f, 0.46f), hideFlags = HideFlags.HideAndDontSave };
                    if (matGlass.HasProperty("_Metallic")) matGlass.SetFloat("_Metallic", 0.10f);
                    if (matGlass.HasProperty("_Glossiness")) matGlass.SetFloat("_Glossiness", 0.85f);
                }
            }

            shieldGo = new GameObject("DW_BallisticShield_VantVM");
            shieldGo.layer = 0;

            // Lower & upper steel armor plates (leaving clear viewport slit in the center)
            var lowerPlate = new GameObject("LowerArmorPlate");
            lowerPlate.transform.SetParent(shieldGo.transform, false);
            lowerPlate.transform.localPosition = new Vector3(0f, -0.34f, 0f);
            lowerPlate.transform.localScale = new Vector3(0.68f, 0.62f, 0.045f);
            lowerPlate.AddComponent<MeshFilter>().sharedMesh = meshCube;
            lowerPlate.AddComponent<MeshRenderer>().sharedMaterial = matSteel;
            lowerPlate.AddComponent<BoxCollider>();

            var upperPlate = new GameObject("UpperArmorPlate");
            upperPlate.transform.SetParent(shieldGo.transform, false);
            upperPlate.transform.localPosition = new Vector3(0f, 0.24f, 0f);
            upperPlate.transform.localScale = new Vector3(0.68f, 0.22f, 0.045f);
            upperPlate.AddComponent<MeshFilter>().sharedMesh = meshCube;
            upperPlate.AddComponent<MeshRenderer>().sharedMaterial = matSteel;
            upperPlate.AddComponent<BoxCollider>();

            var strobeGo = new GameObject("StrobeLight");
            strobeGo.transform.SetParent(shieldGo.transform, false);
            strobeGo.transform.localPosition = new Vector3(0.22f, 0.24f, 0.08f);
            strobeLight = strobeGo.AddComponent<Light>();
            strobeLight.type = LightType.Spot;
            strobeLight.color = new Color(0.95f, 0.98f, 1f);
            strobeLight.range = 20f;
            strobeLight.spotAngle = 62f;
            strobeLight.intensity = 4.2f;
            strobeLight.enabled = false;
        }

        private void DestroyShieldVisual()
        {
            if (shieldGo != null)
            {
                Destroy(shieldGo);
                shieldGo = null;
            }
            strobeLight = null;
        }

        private void Update()
        {
            if (TestLabConfig.IsHeadless) return;

            bool inOtherMode = (FpvDroneSystem.Instance != null && FpvDroneSystem.Instance.IsPilotingFpv)
                || (TacticalVehicleSystem.Instance != null && TacticalVehicleSystem.Instance.IsPlayerInVehicle)
                || (AtgmSystem.Instance != null && AtgmSystem.Instance.IsAtgmEquipped);

            if (inOtherMode && State.Deployed)
            {
                ToggleShield();
                return;
            }

            if (!GameMenu.Blocking && !UI.ModUI.IsAnyWindowOpen && !SandboxEditor.Typing && !inOtherMode)
            {
                if (Input.GetKeyDown(KeyCode.F3))
                {
                    ToggleShield();
                }
                else if (State.Deployed && Input.GetKeyDown(KeyCode.X))
                {
                    var s = State;
                    s.StrobeActive = !s.StrobeActive;
                    State = s;
                    CombatImmersionSystem.Instance?.PushRadioSitrep(s.StrobeActive ? "Щит: стробоскоп ВКЛ (14 Гц)" : "Щит: стробоскоп ВЫКЛ");
                }
            }

            float rawDt = Time.deltaTime;
            float dt = (float.IsNaN(rawDt) || float.IsInfinity(rawDt) || rawDt < 0f) ? 0f : Mathf.Min(rawDt, 0.05f);
            if (!State.Deployed)
            {
                shieldFatigue01 = Mathf.Max(0f, shieldFatigue01 - dt * 0.035f);
                EffectiveMoveSpeedMultiplier = 1f;
                return;
            }
            bool isSprinting = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            shieldHoldDurationSec += dt;
            float fatigueRate = BallisticShieldModel.ComputeShieldHoldFatigueRate(ShieldWeightKg, isSprinting, State.StrobeActive);
            shieldFatigue01 = Mathf.Clamp01(shieldFatigue01 + fatigueRate * dt);
            EffectiveMoveSpeedMultiplier = BallisticShieldModel.EvaluateEffectiveMoveSpeed(BallisticShieldModel.ShieldMoveSpeedMultiplier, shieldHoldDurationSec, shieldFatigue01);

            Camera cam = ModCameraUtil.GetActiveCamera();
            if (cam == null) return;
            EnsureShieldVisual();

            if (shieldGo != null)
            {
                shieldGo.transform.position = cam.transform.position + cam.transform.forward * 0.72f - cam.transform.up * 0.14f;
                shieldGo.transform.rotation = ModCameraUtil.SafeLookRotation(cam.transform.forward, Vector3.up);
            }

            if (strobeLight != null)
            {
                strobeLight.enabled = BallisticShieldModel.EvaluateStrobePulseOn(Time.time, State.StrobeActive);
            }
        }

        private int cachedShieldKey = int.MinValue;
        private string cachedShieldHud = string.Empty;

        private void OnGUI()
        {
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            if (TestLabConfig.IsHeadless || !State.Deployed || GameMenu.Blocking || UI.ModUI.IsAnyWindowOpen || UI.OperatorLoadoutUI.IsOpen) return;

            Texture2D p = UI.TacticalTheme.ImGuiPixel;

            // Armored viewport bezel overlay
            float sideW = Screen.width * 0.12f;
            float topH = Screen.height * 0.14f;
            float botH = Screen.height * 0.22f;
            GUI.color = new Color(0.045f, 0.052f, 0.064f, 0.88f);
            GUI.DrawTexture(new Rect(0f, 0f, sideW, Screen.height), p);
            GUI.DrawTexture(new Rect(Screen.width - sideW, 0f, sideW, Screen.height), p);
            GUI.DrawTexture(new Rect(sideW, 0f, Screen.width - sideW * 2f, topH), p);
            GUI.DrawTexture(new Rect(sideW, Screen.height - botH, Screen.width - sideW * 2f, botH), p);

            // Slight armored glass tint
            GUI.color = new Color(0.22f, 0.34f, 0.38f, 0.08f + (int)State.CrackTier * 0.05f);
            GUI.DrawTexture(new Rect(sideW, topH, Screen.width - sideW * 2f, Screen.height - topH - botH), p);
            GUI.color = Color.white;

            // Unified TacticalTheme shield durability panel
            float cx = Screen.width * 0.5f;
            float y = Screen.height - botH + 14f;
            Color barCol = State.Durability01 > 0.4f ? UI.TacticalTheme.AccentPositive : UI.TacticalTheme.AccentNegative;
            UI.TacticalTheme.DrawHudPanel(new Rect(cx - 196f, y, 392f, 40f), barCol, 0.88f);
            UI.TacticalTheme.DrawHudBar(new Rect(cx - 184f, y + 8f, 368f, 6f), State.Durability01, barCol);

            int durPct = Mathf.RoundToInt(State.Durability01 * 100f);
            int spdPct = Mathf.RoundToInt(EffectiveMoveSpeedMultiplier * 100f);
            int key = (durPct << 9) | (spdPct << 1) | (State.StrobeActive ? 1 : 0);
            if (key != cachedShieldKey)
            {
                cachedShieldKey = key;
                cachedShieldHud = $"ЩИТ «ВАНТ-ВМ» БР-5: {durPct}% · СКОР: {spdPct}% · СТРОБ: {(State.StrobeActive ? "ВКЛ" : "ВЫКЛ")} [X] · [F3]";
            }
            GUIStyle st = UI.TacticalTheme.GetHudStyle(TextAnchor.MiddleCenter, 11, true);
            st.normal.textColor = UI.TacticalTheme.TextPrimary;
            GUI.Label(new Rect(cx - 188f, y + 18f, 376f, 18f), cachedShieldHud, st);
        }
    }
}
