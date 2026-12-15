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
    /// Runtime system for Player-Piloted FPV Kamikaze Drone ([Alt+K] / [O]):
    /// analog FPV camera HUD (4S LiPo voltage, RSSI, static snow, diving reticle),
    /// responsive WASD + Mouse + Shift boost flight, contact shaped-charge detonation
    /// (PG-7VL top-attack armor kill + Rust v280 fragmentation + fire ignition).
    /// </summary>
    public sealed class FpvDroneSystem : MonoBehaviour
    {
        public static FpvDroneSystem Instance { get; private set; }

        public bool IsPilotingFpv => activeDroneGo != null;
        public FpvLinkTelemetry Telemetry { get; private set; }

        private GameObject activeDroneGo;
        private Camera fpvCam;
        private Camera savedMainCam;
        private Vector3 operatorOrigin;
        private Vector3 dronePos;
        private float droneYaw;
        private float dronePitch;
        private float launchTime;
        private float currentSpeed;

        private Mesh meshCube;
        private Material matFrame;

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
            if (matFrame != null) Destroy(matFrame);
            if (Instance == this) Instance = null;
        }

        public void ClearAll()
        {
            AbortFpvFlight(false);
        }

        private void EnsureAssets()
        {
            if (meshCube != null) return;
            GameObject c = GameObject.CreatePrimitive(PrimitiveType.Cube);
            meshCube = Instantiate(c.GetComponent<MeshFilter>().sharedMesh);
            meshCube.hideFlags = HideFlags.HideAndDontSave;
            Destroy(c);
            Shader sh = Shader.Find("Standard") ?? Shader.Find("Diffuse");
            if (sh != null)
                matFrame = new Material(sh) { color = new Color(0.14f, 0.15f, 0.16f), hideFlags = HideFlags.HideAndDontSave };
        }

        public void ToggleLaunchOrAbortFpv()
        {
            if (IsPilotingFpv)
            {
                AbortFpvFlight(true);
                return;
            }
            LaunchFpvDrone();
        }

        public bool LaunchFpvDrone()
        {
            if (TestLabConfig.IsHeadless || IsPilotingFpv) return false;
            AtgmSystem.Instance?.UnequipAtgm(false);
            TacticalEquipmentSystem.Instance?.SetBinoculars(false);
            Camera mainCam = ModCameraUtil.GetActiveCamera();
            if (mainCam == null) return false;

            EnsureAssets();
            savedMainCam = mainCam;
            operatorOrigin = mainCam.transform.position;
            dronePos = operatorOrigin + mainCam.transform.forward * 2.2f + Vector3.up * 1.4f;
            Vector3 euler = mainCam.transform.eulerAngles;
            droneYaw = euler.y;
            dronePitch = 8f;
            launchTime = Time.time;
            currentSpeed = FpvDroneModel.CruiseSpeedMps * 0.5f;

            activeDroneGo = new GameObject("DW_FPV_Kamikaze");
            activeDroneGo.transform.position = dronePos;
            activeDroneGo.transform.rotation = Quaternion.Euler(dronePitch, droneYaw, 0f);

            var frame = new GameObject("Frame");
            frame.transform.SetParent(activeDroneGo.transform, false);
            frame.transform.localScale = new Vector3(0.38f, 0.10f, 0.38f);
            frame.AddComponent<MeshFilter>().sharedMesh = meshCube;
            frame.AddComponent<MeshRenderer>().sharedMaterial = matFrame;

            var camGo = new GameObject("FpvCam");
            camGo.transform.SetParent(activeDroneGo.transform, false);
            camGo.transform.localPosition = new Vector3(0f, 0.06f, 0.22f);
            fpvCam = camGo.AddComponent<Camera>();
            fpvCam.fieldOfView = 92f;
            fpvCam.nearClipPlane = 0.08f;
            fpvCam.farClipPlane = 450f;
            fpvCam.depth = savedMainCam.depth + 5f;

            CombatImmersionSystem.Instance?.PushRadioSitrep("FPV-дрон запущен! WASD+Мышь, Shift — форсаж, ЛКМ — подрыв, [Alt+K] — выход");
            return true;
        }

        public void AbortFpvFlight(bool notify)
        {
            if (activeDroneGo != null)
            {
                Destroy(activeDroneGo);
                activeDroneGo = null;
            }
            fpvCam = null;
            Telemetry = default;
            if (notify)
                CombatImmersionSystem.Instance?.PushRadioSitrep("Связь с FPV-дроном завершена");
        }

        private void DetonateFpvAt(Vector3 impactPos)
        {
            AbortFpvFlight(false);
            ReconstructionDemo.Instance?.Detonate(impactPos, null, FpvDroneModel.WarheadBlastPower, 28f);
            TacticalVehicleSystem.Instance?.ApplyExplosionDamage(impactPos, FpvDroneModel.WarheadBlastRadius, FpvDroneModel.WarheadBlastPower * 1.4f);
            FireSpreadSystem.Instance?.SpawnFireZone(impactPos, 14f, 2.8f);
            CombatImmersionSystem.Instance?.PushRadioSitrep("FPV-дрон поразил цель (кумулятивный заряд ПГ-7ВЛ)!");
        }

        private void Update()
        {
            if (TestLabConfig.IsHeadless) return;

            if (!GameMenu.Blocking && !UI.ModUI.IsAnyWindowOpen && !SandboxEditor.Typing)
            {
                bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
                if (alt && Input.GetKeyDown(KeyCode.K))
                {
                    ToggleLaunchOrAbortFpv();
                    return;
                }
            }

            if (!IsPilotingFpv) return;

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                UI.ModUI.ConsumeEscapeThisFrame();
                AbortFpvFlight(true);
                return;
            }

            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            float elapsed = Time.time - launchTime;
            float distFromOp = Vector3.Distance(operatorOrigin, dronePos);
            Telemetry = FpvDroneModel.EvaluateLinkAndBattery(elapsed, distFromOp, false);

            if (Telemetry.LinkLost || Telemetry.BatteryDepleted)
            {
                DetonateFpvAt(dronePos);
                return;
            }

            // Mouse look steering
            droneYaw += Input.GetAxis("Mouse X") * 3.2f;
            dronePitch = Mathf.Clamp(dronePitch - Input.GetAxis("Mouse Y") * 2.6f, -65f, 75f);

            float targetSpd = Input.GetKey(KeyCode.LeftShift) ? FpvDroneModel.BoostSpeedMps : FpvDroneModel.CruiseSpeedMps;
            if (Input.GetKey(KeyCode.S)) targetSpd *= 0.35f;
            else if (Input.GetKey(KeyCode.W)) targetSpd *= 1.15f;
            currentSpeed = Mathf.Lerp(currentSpeed, targetSpd, Mathf.Clamp01(dt * 4.5f));

            Quaternion rot = Quaternion.Euler(dronePitch, droneYaw, 0f);
            Vector3 moveDir = rot * Vector3.forward;
            if (Input.GetKey(KeyCode.A)) moveDir -= (rot * Vector3.right) * 0.45f;
            if (Input.GetKey(KeyCode.D)) moveDir += (rot * Vector3.right) * 0.45f;
            if (Input.GetKey(KeyCode.Space)) moveDir += Vector3.up * 0.55f;
            if (Input.GetKey(KeyCode.LeftControl)) moveDir += Vector3.down * 0.55f;
            moveDir.Normalize();

            float stepDist = currentSpeed * dt;
            if (Input.GetMouseButtonDown(0))
            {
                DetonateFpvAt(dronePos);
                return;
            }

            if (Physics.Raycast(dronePos, moveDir, out RaycastHit hit, stepDist + 0.85f))
            {
                if (FpvDroneModel.ShouldDetonateOnImpact(currentSpeed, hit.distance))
                {
                    DetonateFpvAt(hit.point);
                    return;
                }
            }

            dronePos += moveDir * stepDist;
            if (dronePos.y < 0.25f)
            {
                DetonateFpvAt(dronePos);
                return;
            }

            activeDroneGo.transform.position = dronePos;
            activeDroneGo.transform.rotation = rot;

            // Nearby soldiers hearing the buzzing FPV overhead shout "Дрон!"
            if (Time.time >= nextDroneShoutAt)
            {
                nextDroneShoutAt = Time.time + 1.2f;
                var brains = CombatBrain.All;
                for (int i = 0; i < brains.Count; i++)
                {
                    CombatBrain b = brains[i];
                    if (b == null || !b.Alive || b.PlayerControlled || b.Captive != CombatBrain.Captivity.None) continue;
                    if (Vector3.Distance(TacticalCombatManager.SafePos(b), dronePos) <= 26f)
                    {
                        VoiceSoundManager.Instance?.TryPlaySoldierVoice(b, VoiceCategory.ThreatDrone);
                        break;
                    }
                }
            }
        }

        private float nextDroneShoutAt;

        private float nextOsdRefreshAt;
        private string cachedOsdBat = string.Empty;
        private string cachedOsdLink = string.Empty;
        private string cachedOsdSpd = string.Empty;

        private void OnGUI()
        {
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            if (TestLabConfig.IsHeadless || !IsPilotingFpv || CombatSandbox.Demo.GameMenu.Blocking || UI.ModUI.IsAnyWindowOpen || UI.OperatorLoadoutUI.IsOpen) return;

            Texture2D p = UI.TacticalTheme.ImGuiPixel;
            float w = Screen.width;
            float h = Screen.height;

            // Analog static snow overlay near max range / EW
            if (Telemetry.StaticNoise01 > 0.05f)
            {
                GUI.color = new Color(0.75f, 0.78f, 0.80f, Telemetry.StaticNoise01 * 0.35f);
                GUI.DrawTexture(new Rect(0, 0, w, h), p);
                GUI.color = Color.white;
            }

            // Center diving crosshair
            GUI.color = UI.TacticalTheme.TextPrimary;
            GUI.DrawTexture(new Rect(w * 0.5f - 22f, h * 0.5f - 1f, 44f, 2f), p);
            GUI.DrawTexture(new Rect(w * 0.5f - 1f, h * 0.5f - 22f, 2f, 44f), p);
            GUI.color = Color.white;

            float now = Time.unscaledTime;
            if (now >= nextOsdRefreshAt || string.IsNullOrEmpty(cachedOsdBat))
            {
                nextOsdRefreshAt = now + 0.15f;
                float dist = Vector3.Distance(operatorOrigin, dronePos);
                cachedOsdBat = $"FPV OSD · BAT {Telemetry.BatteryVolts:0.0}V ({Telemetry.BatteryPercent:0}%)";
                cachedOsdLink = $"RSSI {Telemetry.RssiPercent:0}% · DIST {dist:0}m · ALT {dronePos.y:0.0}m";
                cachedOsdSpd = $"SPD {currentSpeed:0} м/с · ЛКМ ПОДРЫВ · Shift ФОРСАЖ · [Alt+K]/Esc ВЫХОД";
            }

            UI.TacticalTheme.DrawHudPanel(new Rect(16f, 16f, 300f, 48f), UI.TacticalTheme.AccentOrange, 0.84f);
            GUIStyle st = UI.TacticalTheme.GetHudStyle(TextAnchor.MiddleLeft, 11, true);
            st.normal.textColor = UI.TacticalTheme.TextPrimary;
            GUI.Label(new Rect(26f, 20f, 282f, 20f), cachedOsdBat, st);
            st.normal.textColor = Telemetry.RssiPercent < 35f ? UI.TacticalTheme.AccentNegative : UI.TacticalTheme.AccentSteel;
            GUI.Label(new Rect(26f, 40f, 282f, 20f), cachedOsdLink, st);

            UI.TacticalTheme.DrawHudChip(new Rect(16f, h - 42f, 520f, 24f), cachedOsdSpd, UI.TacticalTheme.TextPrimary, UI.TacticalTheme.AccentOrange, TextAnchor.MiddleLeft, 11);
        }
    }
}
