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

        private GameObject shieldGo;
        private Light strobeLight;
        private Mesh meshCube;
        private Material matSteel;
        private Material matGlass;
        private Texture2D px;
        private GUIStyle hudStyle;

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
            if (meshCube != null) Destroy(meshCube);
            if (matSteel != null) Destroy(matSteel);
            if (matGlass != null) Destroy(matGlass);
            if (px != null) Destroy(px);
            if (Instance == this) Instance = null;
        }

        public void ClearAll()
        {
            DestroyShieldVisual();
            State = BallisticShieldState.CreateFresh();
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
            if (!s.Deployed) s.StrobeActive = false;
            State = s;

            if (s.Deployed) EnsureShieldVisual();
            else DestroyShieldVisual();

            CombatImmersionSystem.Instance?.PushRadioSitrep(
                s.Deployed ? "Штурмовой щит «Вант-ВМ» ПОДНЯТ | [X] стробоскоп, [F3] убрать" : "Штурмовой щит «Вант-ВМ» убран");
        }

        public void RegisterShieldImpact(float energyKj, bool isExplosive)
        {
            if (!State.Deployed) return;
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
                    matSteel = new Material(sh) { color = new Color(0.16f, 0.18f, 0.20f), hideFlags = HideFlags.HideAndDontSave };
                    matGlass = new Material(sh) { color = new Color(0.28f, 0.42f, 0.46f), hideFlags = HideFlags.HideAndDontSave };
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

            if (!State.Deployed) return;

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
            if (TestLabConfig.IsHeadless || !State.Deployed || GameMenu.Blocking || UI.ModUI.IsAnyWindowOpen) return;

            if (px == null)
            {
                px = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
                px.SetPixel(0, 0, Color.white);
                px.Apply();
                px.hideFlags = HideFlags.HideAndDontSave;
            }
            if (hudStyle == null)
            {
                hudStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 11,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleCenter
                };
            }

            // Armored viewport bezel overlay
            float sideW = Screen.width * 0.12f;
            float topH = Screen.height * 0.14f;
            float botH = Screen.height * 0.22f;
            GUI.color = new Color(0.06f, 0.07f, 0.08f, 0.86f);
            GUI.DrawTexture(new Rect(0f, 0f, sideW, Screen.height), px);
            GUI.DrawTexture(new Rect(Screen.width - sideW, 0f, sideW, Screen.height), px);
            GUI.DrawTexture(new Rect(sideW, 0f, Screen.width - sideW * 2f, topH), px);
            GUI.DrawTexture(new Rect(sideW, Screen.height - botH, Screen.width - sideW * 2f, botH), px);

            // Slight armored glass tint
            GUI.color = new Color(0.22f, 0.36f, 0.38f, 0.08f + (int)State.CrackTier * 0.05f);
            GUI.DrawTexture(new Rect(sideW, topH, Screen.width - sideW * 2f, Screen.height - topH - botH), px);

            // Shield durability HUD
            float cx = Screen.width * 0.5f;
            float y = Screen.height - botH + 14f;
            GUI.color = new Color(0f, 0f, 0f, 0.65f);
            GUI.DrawTexture(new Rect(cx - 100f, y, 200f, 10f), px);
            GUI.color = State.Durability01 > 0.4f ? new Color(0.32f, 0.85f, 0.55f, 0.95f) : new Color(0.95f, 0.35f, 0.20f, 0.95f);
            GUI.DrawTexture(new Rect(cx - 98f, y + 2f, 196f * State.Durability01, 6f), px);

            GUI.color = Color.white;
            hudStyle.normal.textColor = new Color(0.85f, 0.94f, 0.92f);
            int durPct = Mathf.RoundToInt(State.Durability01 * 100f);
            int key = (durPct << 1) | (State.StrobeActive ? 1 : 0);
            if (key != cachedShieldKey)
            {
                cachedShieldKey = key;
                cachedShieldHud = $"ЩИТ «ВАНТ-ВМ» БР-5: {durPct}% | СТРОБ: {(State.StrobeActive ? "ВКЛ" : "ВЫКЛ")} [X] | [F3] убрать";
            }
            GUI.Label(new Rect(cx - 180f, y + 14f, 360f, 18f), cachedShieldHud, hudStyle);
        }
    }
}
