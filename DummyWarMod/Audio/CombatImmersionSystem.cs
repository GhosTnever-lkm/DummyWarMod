using System;
using System.Collections.Generic;
using CombatSandbox.Demo;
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
            public int Priority;
        }

        private readonly List<SitrepLine> radioFeed = new List<SitrepLine>(8);

        public TinnitusState Tinnitus { get; private set; }
        public int VehicleOpticsMode { get; private set; } // 0=Normal, 1=NVG Green, 2=White-Hot Thermal
        public bool IsThermalOpticsActive => VehicleOpticsMode == 2;

        private float threatArcAlpha;
        private float threatArcAngleDeg;
        private float dropletAlpha;
        private struct VisorDrop
        {
            public float X, Y, Size, Alpha, Speed;
            public bool Mud;
        }
        private readonly VisorDrop[] visorDrops = new VisorDrop[18];
        private Texture2D visorWaterTexture, visorMudTexture;
        private int nextDropSlot;
        private float nextVisorSpawnAt, nextRoofProbeAt, pendingVisorSplash;
        private bool visorUnderRoof;
        private float nextHeartbeatTime;
        private float lastRadioEmitSec = -100f;

        private AudioSource tinnitusSource;
        private AudioSource heartbeatSource;
        private AudioClip tinnitusClip;
        private AudioClip heartbeatClip;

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
            if (visorWaterTexture != null) Destroy(visorWaterTexture);
            if (visorMudTexture != null) Destroy(visorMudTexture);
            if (Instance == this) Instance = null;
        }

        public void ClearAll()
        {
            radioFeed.Clear();
            Tinnitus = default;
            threatArcAlpha = 0f;
            dropletAlpha = 0f;
            System.Array.Clear(visorDrops, 0, visorDrops.Length);
            nextDropSlot = 0; nextVisorSpawnAt = nextRoofProbeAt = pendingVisorSplash = 0f;
            lastRadioEmitSec = -100f;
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
            PushRadioSitrep(text, isUrgent: false, underHeavySuppression: false, escortingPow: false);
        }

        public void PushRadioSitrep(string text, bool isUrgent, bool underHeavySuppression = false, bool escortingPow = false)
        {
            if (string.IsNullOrEmpty(text)) return;
            float now = Time.time;
            if (!CombatImmersionModel.ShouldEmitRadioCallout(now, lastRadioEmitSec, isUrgent, underHeavySuppression, escortingPow))
                return;
            int basePriority = isUrgent ? 65 : 40;
            int priority = CombatImmersionModel.ComputeTacticalRadioPriority(isUrgent, underHeavySuppression, escortingPow, basePriority);
            lastRadioEmitSec = now;
            if (radioFeed.Count >= 5)
            {
                int evictIdx = 0;
                int lowestPrio = radioFeed[0].Priority;
                for (int i = 1; i < radioFeed.Count; i++)
                {
                    if (radioFeed[i].Priority < lowestPrio)
                    {
                        lowestPrio = radioFeed[i].Priority;
                        evictIdx = i;
                    }
                }
                if (priority < lowestPrio)
                    return;
                radioFeed.RemoveAt(evictIdx);
            }
            radioFeed.Add(new SitrepLine { Text = text, ExpireAt = now + 6.5f, Priority = priority });
        }

        public void NotifyBlast(Vector3 blastPos, float blastPower)
        {
            Camera cam = ModCameraUtil.GetActiveCamera();
            if (cam == null) return;
            float distSq = (cam.transform.position - blastPos).sqrMagnitude;
            if (float.IsNaN(distSq) || float.IsInfinity(distSq)) return;
            float dist = Mathf.Sqrt(distSq);
            Tinnitus = CombatImmersionModel.TriggerBlastTinnitus(Tinnitus.Intensity01, dist, blastPower);
            if (distSq < 196f && ModConfig.EnableFirstPersonPolish.Value && !TestLabConfig.IsHeadless)
            {
                pendingVisorSplash = Mathf.Clamp01(1f - dist / 14f);
                SpawnVisorDrops(6, true);
            }
            if (distSq < 576f)
            {
                DummyWarMod.Tactics.NightVisionSystem.Instance?.NotifyBrightFlash(Mathf.Clamp01(1f - dist / 24f));
                DummyWarMod.Tactics.CombatStaminaSystem.Instance?.NotifyCombatAdrenaline(6f);
            }
            if (distSq < 81f)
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

            float effects = SimMath.Clamp01(SimMath.Sanitize(GameSettings.EffectsVolume));
            if (Tinnitus.Intensity01 > 0.001f)
            {
                Tinnitus = CombatImmersionModel.DecayTinnitus(Tinnitus.Intensity01, dt);
                if (!TestLabConfig.IsHeadless && tinnitusSource != null)
                {
                    if (!tinnitusSource.isPlaying && Tinnitus.Intensity01 > 0.05f) tinnitusSource.Play();
                    tinnitusSource.volume = Tinnitus.Intensity01 * 0.16f * effects;
                    if (Tinnitus.Intensity01 <= 0.02f && tinnitusSource.isPlaying) tinnitusSource.Stop();
                }
            }

            if (threatArcAlpha > 0f) threatArcAlpha = Mathf.Max(0f, threatArcAlpha - dt * 0.9f);

            bool raining = DynamicWeatherAndAcousticsSystem.Instance != null && (int)DynamicWeatherAndAcousticsSystem.Instance.CurrentWeather == 2;
            UpdateVisorDrops(raining, dt, now);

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
                    heartbeatSource.PlayOneShot(heartbeatClip, Mathf.Clamp(0.16f * shock, 0.16f, 0.54f) * effects);
                }
            }
        }

        public void WarmupVisualAssets()
        {
            if (TestLabConfig.IsHeadless || !ModConfig.EnableFirstPersonPolish.Value || visorWaterTexture != null) return;
            visorWaterTexture = BuildVisorTexture(false);
            visorMudTexture = BuildVisorTexture(true);
        }

        private static Texture2D BuildVisorTexture(bool mud)
        {
            var texture = new Texture2D(64, 64, TextureFormat.RGBA32, false)
                { name = mud ? "DW_VisorMud64" : "DW_VisorWater64", hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[64 * 64];
            for (int y = 0; y < 64; y++) for (int x = 0; x < 64; x++)
            {
                float dx = (x - 31.5f) / 27f, dy = (y - 31.5f) / 29f;
                float radius = Mathf.Sqrt(dx * dx + dy * dy);
                float edge = Mathf.Clamp01((1f - radius) * 9f);
                float highlight = Mathf.Clamp01(1f - Mathf.Abs(radius - 0.78f) * 12f) * Mathf.Clamp01((dy - dx + 0.2f) * 0.7f);
                float a = edge * (mud ? 0.36f + 0.15f * Mathf.Sin(x * 1.7f + y * 2.4f) : 0.06f + highlight * 0.58f);
                pixels[y * 64 + x] = mud ? new Color32(91,72,48,(byte)(Mathf.Clamp01(a)*255f))
                    : new Color32((byte)(175+highlight*65f),(byte)(196+highlight*48f),240,(byte)(Mathf.Clamp01(a)*255f));
            }
            texture.SetPixels32(pixels); texture.Apply(false, true);
            return texture;
        }
        private void SpawnVisorDrops(int count, bool mud)
        {
            if (!ModConfig.EnableFirstPersonPolish.Value || TestLabConfig.IsHeadless) return;
            WarmupVisualAssets();
            for (int i = 0; i < count; i++)
            {
                int slot = nextDropSlot++ % visorDrops.Length;
                // x + full drop width <= .25 or x >= .76: no drift into the .32..68 aiming area.
                bool left = (slot & 1) == 0;
                visorDrops[slot] = new VisorDrop { X = left ? UnityEngine.Random.Range(0.015f,0.21f) : UnityEngine.Random.Range(0.76f,0.95f),
                    Y = UnityEngine.Random.Range(0.02f,0.90f), Size = UnityEngine.Random.Range(0.014f,0.032f),
                    Alpha = mud ? 0.85f : 0.72f, Speed = UnityEngine.Random.Range(0.007f,0.028f), Mud = mud };
            }
        }
        private void UpdateVisorDrops(bool raining, float dt, float now)
        {
            if (TestLabConfig.IsHeadless || !ModConfig.EnableFirstPersonPolish.Value) return;
            Camera camera = ModCameraUtil.GetActiveCamera();
            if (camera == null) return;
            if (now >= nextRoofProbeAt)
            {
                nextRoofProbeAt = now + 0.5f;
                visorUnderRoof = Physics.Raycast(camera.transform.position, Vector3.up, 12f,
                    ~((1 << 2) | (1 << 8) | (1 << 29) | (1 << 30)), QueryTriggerInteraction.Ignore);
            }
            VisorDropletSpec spec = GraphicsVfxModel.EvaluateVisorDroplets(dropletAlpha, raining, visorUnderRoof,
                pendingVisorSplash, ScopeSight.Current != null && ScopeSight.Current.Live, dt);
            pendingVisorSplash = 0f;
            dropletAlpha = spec.Wetness;
            if (spec.SpawnRateHz > 0f && now >= nextVisorSpawnAt)
            {
                nextVisorSpawnAt = now + 1f / spec.SpawnRateHz;
                SpawnVisorDrops(1, false);
            }
            for (int i = 0; i < visorDrops.Length; i++)
            {
                VisorDrop drop = visorDrops[i];
                if (drop.Alpha <= 0f) continue;
                drop.Y += drop.Speed * dt;
                drop.Alpha = Mathf.Max(0f, drop.Alpha - spec.DryRateHz * dt);
                if (drop.Y >= 1f) drop.Alpha = 0f;
                visorDrops[i] = drop;
            }
        }

        private void OnGUI()
        {
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            if (TestLabConfig.IsHeadless) return;
            if (CombatSandbox.Demo.GameMenu.Blocking || DummyWarMod.UI.ModUI.IsAnyWindowOpen || DummyWarMod.UI.OperatorLoadoutUI.IsOpen) return;

            Texture2D px = DummyWarMod.UI.TacticalTheme.ImGuiPixel;
            float w = Screen.width;
            float h = Screen.height;

            // 1. Vehicle NVG / Thermal overlay
            if (VehicleOpticsMode > 0 && TacticalVehicleSystem.Instance != null && TacticalVehicleSystem.Instance.IsPlayerInVehicle)
            {
                GUI.color = VehicleOpticsMode == 1 ? new Color(0.08f, 0.45f, 0.14f, 0.26f) : new Color(0.75f, 0.78f, 0.82f, 0.22f);
                GUI.DrawTexture(new Rect(0, 0, w, h), px);
                GUI.color = Color.white;
            }

            // 2. ATLS Shock Vignette
            if (DeepPhysiologyRuntime.Instance != null && DeepPhysiologyRuntime.Instance.TryGetPlayerState(out HemodynamicsState st2, out PhysiologyOutput po2) && (int)po2.Shock >= 1)
            {
                int shock = (int)po2.Shock;
                var vig = CombatImmersionModel.ComputeShockVignette(shock, st2.HeartRateBpm, Time.time);
                float edge = 36f + shock * 18f;
                GUI.color = new Color(0.22f, 0f, 0f, vig.RedPulseAlpha + vig.DarkEdgeAlpha * 0.45f);
                GUI.DrawTexture(new Rect(0, 0, w, edge), px);
                GUI.DrawTexture(new Rect(0, h - edge, w, edge), px);
                GUI.DrawTexture(new Rect(0, 0, edge, h), px);
                GUI.DrawTexture(new Rect(w - edge, 0, edge, h), px);
                GUI.color = Color.white;
            }

            // 3. Directional threat arc indicator
            if (threatArcAlpha > 0.02f)
            {
                GUI.color = new Color(0.855f, 0.314f, 0.290f, threatArcAlpha * 0.78f);
                if (Mathf.Abs(threatArcAngleDeg) < 45f)
                    GUI.DrawTexture(new Rect(w * 0.42f, h * 0.22f, w * 0.16f, 5f), px);
                else if (Mathf.Abs(threatArcAngleDeg) > 135f)
                    GUI.DrawTexture(new Rect(w * 0.42f, h * 0.78f, w * 0.16f, 5f), px);
                else if (threatArcAngleDeg > 0f)
                    GUI.DrawTexture(new Rect(w * 0.74f, h * 0.42f, 5f, h * 0.16f), px);
                else
                    GUI.DrawTexture(new Rect(w * 0.26f, h * 0.42f, 5f, h * 0.16f), px);
                GUI.color = Color.white;
            }

            // 4. Fixed pool of peripheral droplets; the central 36% sight rectangle is never touched.
            if (ModConfig.EnableFirstPersonPolish.Value && visorWaterTexture != null
                && !(ScopeSight.Current != null && ScopeSight.Current.Live))
            {
                for (int i = 0; i < visorDrops.Length; i++)
                {
                    VisorDrop drop = visorDrops[i];
                    if (drop.Alpha <= 0.001f) continue;
                    GUI.color = new Color(1f, 1f, 1f, drop.Alpha);
                    GUI.DrawTexture(new Rect(drop.X * w, drop.Y * h, drop.Size * w, drop.Size * h * 1.8f),
                        drop.Mud ? visorMudTexture : visorWaterTexture);
                }
                GUI.color = Color.white;
            }

            // 5. Unified TacticalTheme Radio Sitrep Feed (bottom-left)
            if (radioFeed.Count > 0)
            {
                float rowH = 20f;
                float boxH = radioFeed.Count * rowH + 8f;
                float y = h - 118f - boxH;
                DummyWarMod.UI.TacticalTheme.DrawHudPanel(new Rect(16f, y, 444f, boxH), DummyWarMod.UI.TacticalTheme.AccentOrange, 0.80f);
                GUIStyle st = DummyWarMod.UI.TacticalTheme.GetHudStyle(TextAnchor.MiddleLeft, 11, false);
                st.normal.textColor = DummyWarMod.UI.TacticalTheme.TextPrimary;
                for (int i = 0; i < radioFeed.Count; i++)
                {
                    GUI.Label(new Rect(26f, y + 4f + i * rowH, 426f, rowH), "▸ " + radioFeed[i].Text, st);
                }
            }
        }
    }
}
