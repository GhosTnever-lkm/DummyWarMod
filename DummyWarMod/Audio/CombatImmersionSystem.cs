using System;
using System.Collections.Generic;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using DummyWarMod.TestLab;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Audio
{
    /// <summary>
    /// Runtime system for Pillar D (#31-#40):
    /// Procedural Tinnitus & Muffled Hearing, Dynamic Heartbeat Audio, ATLS Shock Vignette,
    /// Directional Threat Arcs, Screen Rain/Blood Droplets, Vehicle Thermal/NVG Overlay,
    /// Tactical Radio Sitrep Feed.
    /// </summary>
    public sealed class CombatImmersionSystem : MonoBehaviour
    {
        public static CombatImmersionSystem Instance { get; private set; }

        private struct SitrepLine
        {
            public string Text;
            public float ExpireAt;
        }

        private readonly List<SitrepLine> radioFeed = new List<SitrepLine>(8);

        public TinnitusState Tinnitus { get; private set; }
        public int VehicleOpticsMode { get; private set; } // 0=Normal, 1=NVG Green, 2=White-Hot Thermal
        public bool IsThermalOpticsActive => VehicleOpticsMode == 2;

        private float threatArcAlpha;
        private float threatArcAngleDeg;
        private float dropletAlpha;
        private float nextHeartbeatTime;

        private AudioSource tinnitusSource;
        private AudioSource heartbeatSource;
        private AudioClip tinnitusClip;
        private AudioClip heartbeatClip;
        private Texture2D pixelTex;
        private GUIStyle radioStyle;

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

        private void Start()
        {
            if (!TestLabConfig.IsHeadless)
            {
                BuildProceduralClips();
            }
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (tinnitusClip != null) Destroy(tinnitusClip);
            if (heartbeatClip != null) Destroy(heartbeatClip);
            if (pixelTex != null) Destroy(pixelTex);
            if (Instance == this) Instance = null;
        }

        public void ClearAll()
        {
            radioFeed.Clear();
            Tinnitus = default;
            threatArcAlpha = 0f;
            dropletAlpha = 0f;
            VehicleOpticsMode = 0;
            if (tinnitusSource != null) tinnitusSource.volume = 0f;
        }

        public void CycleVehicleOptics()
        {
            VehicleOpticsMode = (VehicleOpticsMode + 1) % 3;
            string name = VehicleOpticsMode == 0 ? "Обычная оптика" : (VehicleOpticsMode == 1 ? "ПНВ (Зелёный)" : "Тепловизор (Б-Г)");
            PushRadioSitrep("Прицел техники: " + name);
        }

        public void PushRadioSitrep(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (radioFeed.Count >= 5) radioFeed.RemoveAt(0);
            radioFeed.Add(new SitrepLine { Text = text, ExpireAt = Time.time + 6.5f });
        }

        public void NotifyBlast(Vector3 blastPos, float blastPower)
        {
            Camera cam = ModCameraUtil.GetActiveCamera();
            if (cam == null) return;
            float dist = Vector3.Distance(cam.transform.position, blastPos);
            Tinnitus = CombatImmersionModel.TriggerBlastTinnitus(Tinnitus.Intensity01, dist, blastPower);
            if (dist < 14f) dropletAlpha = Mathf.Clamp01(dropletAlpha + 0.45f);
            if (dist < 24f)
            {
                DummyWarMod.Tactics.NightVisionSystem.Instance?.NotifyBrightFlash(Mathf.Clamp01(1f - dist / 24f));
                DummyWarMod.Tactics.CombatStaminaSystem.Instance?.NotifyCombatAdrenaline(6f);
            }
            if (dist < 9f)
            {
                DummyWarMod.Tactics.BallisticShieldSystem.Instance?.RegisterShieldImpact(blastPower * 1.4f, true);
            }
            NotifyThreatDirection(blastPos);
        }

        public void NotifyThreatDirection(Vector3 sourcePos)
        {
            Camera cam = ModCameraUtil.GetActiveCamera();
            if (cam == null) return;
            Vector3 d = sourcePos - cam.transform.position;
            threatArcAngleDeg = CombatImmersionModel.ComputeRelativeThreatAngleDeg(cam.transform.eulerAngles.y, d.x, d.z);
            threatArcAlpha = 0.85f;
        }

        private void BuildProceduralClips()
        {
            int sr = 22050;
            // 1. Tinnitus 4.1 kHz pure sine (~24 KB)
            int tLen = sr / 2;
            float[] tData = new float[tLen];
            for (int i = 0; i < tLen; i++)
            {
                float t = i / (float)sr;
                tData[i] = Mathf.Sin(t * 2f * 3.14159265f * 4100f) * 0.28f;
            }
            tinnitusClip = AudioClip.Create("DW_Tinnitus", tLen, 1, sr, false);
            tinnitusClip.SetData(tData, 0);
            tinnitusSource = gameObject.AddComponent<AudioSource>();
            tinnitusSource.clip = tinnitusClip;
            tinnitusSource.loop = true;
            tinnitusSource.spatialBlend = 0f;
            tinnitusSource.volume = 0f;

            // 2. Heartbeat lub-dub (~16 KB)
            int hLen = 8000;
            float[] hData = new float[hLen];
            for (int i = 0; i < hLen; i++)
            {
                float t = i / (float)sr;
                float lub = Mathf.Exp(-t * 32f) * Mathf.Sin(t * 2f * 3.14159265f * 58f);
                float t2 = t - 0.14f;
                float dub = t2 > 0f ? Mathf.Exp(-t2 * 38f) * Mathf.Sin(t2 * 2f * 3.14159265f * 48f) * 0.75f : 0f;
                hData[i] = (lub + dub) * 0.65f;
            }
            heartbeatClip = AudioClip.Create("DW_Heartbeat", hLen, 1, sr, false);
            heartbeatClip.SetData(hData, 0);
            heartbeatSource = gameObject.AddComponent<AudioSource>();
            heartbeatSource.spatialBlend = 0f;
            heartbeatSource.playOnAwake = false;
        }

        private void Update()
        {
            float dt = ModCameraUtil.SafeClampDt(Time.deltaTime);
            float now = Time.time;

            if (Tinnitus.Intensity01 > 0.001f)
            {
                Tinnitus = CombatImmersionModel.DecayTinnitus(Tinnitus.Intensity01, dt);
                if (!TestLabConfig.IsHeadless && tinnitusSource != null)
                {
                    if (!tinnitusSource.isPlaying && Tinnitus.Intensity01 > 0.05f) tinnitusSource.Play();
                    tinnitusSource.volume = Tinnitus.Intensity01 * 0.25f;
                    if (Tinnitus.Intensity01 <= 0.02f && tinnitusSource.isPlaying) tinnitusSource.Stop();
                }
            }

            if (threatArcAlpha > 0f) threatArcAlpha = Mathf.Max(0f, threatArcAlpha - dt * 0.9f);

            bool raining = DynamicWeatherAndAcousticsSystem.Instance != null && (int)DynamicWeatherAndAcousticsSystem.Instance.CurrentWeather == 2;
            if (raining) dropletAlpha = Mathf.Clamp(dropletAlpha + dt * 0.12f, 0f, 0.35f);
            else if (dropletAlpha > 0f) dropletAlpha = Mathf.Max(0f, dropletAlpha - dt * 0.14f);

            for (int i = radioFeed.Count - 1; i >= 0; i--)
            {
                if (now >= radioFeed[i].ExpireAt) radioFeed.RemoveAt(i);
            }

            if (!TestLabConfig.IsHeadless && heartbeatSource != null && heartbeatClip != null)
            {
                // Sync heartbeat with ATLS shock if player is wounded
                float hr = 72f;
                int shock = 0;
                if (DeepPhysiologyRuntime.Instance != null && DeepPhysiologyRuntime.Instance.TryGetPlayerState(out HemodynamicsState st, out PhysiologyOutput po))
                {
                    hr = st.HeartRateBpm;
                    shock = (int)po.Shock;
                }
                if (shock >= 2 && now >= nextHeartbeatTime)
                {
                    nextHeartbeatTime = now + (60f / Mathf.Clamp(hr, 50f, 180f));
                    heartbeatSource.PlayOneShot(heartbeatClip, Mathf.Clamp(0.25f * shock, 0.25f, 0.85f));
                }
            }
        }

        private void OnGUI()
        {
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            if (TestLabConfig.IsHeadless) return;
            if (CombatSandbox.Demo.GameMenu.Blocking || DummyWarMod.UI.ModUI.IsAnyWindowOpen) return;
            if (pixelTex == null)
            {
                pixelTex = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
                pixelTex.SetPixel(0, 0, Color.white);
                pixelTex.Apply();
            }

            float w = Screen.width;
            float h = Screen.height;

            // 1. Vehicle NVG / Thermal overlay
            if (VehicleOpticsMode > 0 && TacticalVehicleSystem.Instance != null && TacticalVehicleSystem.Instance.IsPlayerInVehicle)
            {
                GUI.color = VehicleOpticsMode == 1 ? new Color(0.08f, 0.45f, 0.14f, 0.26f) : new Color(0.75f, 0.78f, 0.82f, 0.22f);
                GUI.DrawTexture(new Rect(0, 0, w, h), pixelTex);
                GUI.color = Color.white;
            }

            // 2. ATLS Shock Vignette
            if (DeepPhysiologyRuntime.Instance != null && DeepPhysiologyRuntime.Instance.TryGetPlayerState(out HemodynamicsState st2, out PhysiologyOutput po2) && (int)po2.Shock >= 1)
            {
                int shock = (int)po2.Shock;
                var vig = CombatImmersionModel.ComputeShockVignette(shock, st2.HeartRateBpm, Time.time);
                float edge = 36f + shock * 18f;
                GUI.color = new Color(0.22f, 0f, 0f, vig.RedPulseAlpha + vig.DarkEdgeAlpha * 0.45f);
                GUI.DrawTexture(new Rect(0, 0, w, edge), pixelTex);
                GUI.DrawTexture(new Rect(0, h - edge, w, edge), pixelTex);
                GUI.DrawTexture(new Rect(0, 0, edge, h), pixelTex);
                GUI.DrawTexture(new Rect(w - edge, 0, edge, h), pixelTex);
                GUI.color = Color.white;
            }

            // 3. Directional threat arc indicator
            if (threatArcAlpha > 0.02f)
            {
                GUI.color = new Color(1f, 0.22f, 0.18f, threatArcAlpha * 0.75f);
                if (Mathf.Abs(threatArcAngleDeg) < 45f)
                    GUI.DrawTexture(new Rect(w * 0.42f, h * 0.22f, w * 0.16f, 6f), pixelTex);
                else if (Mathf.Abs(threatArcAngleDeg) > 135f)
                    GUI.DrawTexture(new Rect(w * 0.42f, h * 0.78f, w * 0.16f, 6f), pixelTex);
                else if (threatArcAngleDeg > 0f)
                    GUI.DrawTexture(new Rect(w * 0.74f, h * 0.42f, 6f, h * 0.16f), pixelTex);
                else
                    GUI.DrawTexture(new Rect(w * 0.26f, h * 0.42f, 6f, h * 0.16f), pixelTex);
                GUI.color = Color.white;
            }

            // 4. Screen droplets subtle tint
            if (dropletAlpha > 0.05f)
            {
                GUI.color = new Color(0.55f, 0.65f, 0.75f, dropletAlpha * 0.12f);
                GUI.DrawTexture(new Rect(0, 0, w, 18), pixelTex);
                GUI.color = Color.white;
            }

            // 5. Radio Sitrep Feed (bottom-left)
            if (radioFeed.Count > 0)
            {
                if (radioStyle == null)
                {
                    radioStyle = new GUIStyle(GUI.skin.label) { fontSize = 11, fontStyle = FontStyle.Bold };
                    radioStyle.normal.textColor = new Color(0.84f, 0.96f, 0.86f);
                }
                float y = h - 115f - radioFeed.Count * 18f;
                for (int i = 0; i < radioFeed.Count; i++)
                {
                    GUI.Label(new Rect(14, y + i * 18f, 440f, 18f), "▸ " + radioFeed[i].Text, radioStyle);
                }
            }
        }
    }
}
