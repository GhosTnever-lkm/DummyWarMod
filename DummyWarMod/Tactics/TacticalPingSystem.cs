using System;
using System.Collections.Generic;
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
    /// Runtime Squad 3D Tactical Ping System ([F5] or Middle Mouse Button / [O]):
    /// - Context-aware 3D markers (Enemy / Armor / Medic / Move-Rally) projected onto screen with distance
    /// - Procedural short radio chirp (~14 KB RAM), pool of 4 pings (18s lifetime)
    /// - Syncs automatically with ATAK Minimap (TacticalMinimapSystem)
    /// </summary>
    public sealed class TacticalPingSystem : MonoBehaviour
    {
        public static TacticalPingSystem Instance { get; private set; }

        public struct ActivePing
        {
            public Vector3 WorldPos;
            public TacticalPingKind Kind;
            public float RemainingSec;
            public float Alpha01;
            public string CustomLabel;
        }

        private const int MaxPings = 8;
        private readonly List<ActivePing> pings = new List<ActivePing>(MaxPings);
        public int ActivePingCount => pings.Count;
        private readonly int[] cachedPingKey = new int[MaxPings];
        private readonly string[] cachedPingLabel = new string[MaxPings];

        private AudioSource chirpAudio;
        private AudioClip chirpClip;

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
            if (chirpClip != null) Destroy(chirpClip);
            if (Instance == this) Instance = null;
        }

        public void ClearAll()
        {
            pings.Clear();
        }

        public int GetActivePingPositions(Vector3[] buffer)
        {
            if (buffer == null) return 0;
            int n = 0;
            for (int i = 0; i < pings.Count && n < buffer.Length; i++)
                buffer[n++] = pings[i].WorldPos;
            return n;
        }

        private void EnsureAudio()
        {
            if (chirpAudio != null || TestLabConfig.IsHeadless) return;
            chirpAudio = gameObject.AddComponent<AudioSource>();
            chirpAudio.playOnAwake = false;
            chirpAudio.spatialBlend = 0f;

            int rate = 16000;
            int samples = rate / 16; // ~62 ms crisp radio blip
            var data = new float[samples];
            for (int i = 0; i < samples; i++)
            {
                float t = (float)i / rate;
                float env = Mathf.Sin(3.14159265f * i / samples);
                data[i] = Mathf.Sin(2f * 3.14159265f * (1150f + 420f * t * 12f) * t) * 0.24f * env;
            }
            chirpClip = AudioClip.Create("DW_PingChirp", samples, 1, rate, false);
            chirpClip.SetData(data, 0);
        }

        public void PlacePingAtWorld(Vector3 worldPos, TacticalPingKind kind, string customLabel = null, float durationSec = -1f, bool playSound = true)
        {
            if (TestLabConfig.IsHeadless) return;
            if (pings.Count >= MaxPings) pings.RemoveAt(0);
            float dur = durationSec > 0.5f ? durationSec : TacticalPingModel.DefaultLifetimeSec;
            pings.Add(new ActivePing
            {
                WorldPos = worldPos,
                Kind = kind,
                RemainingSec = dur,
                Alpha01 = 1f,
                CustomLabel = customLabel
            });

            if (playSound)
            {
                EnsureAudio();
                if (chirpAudio != null && chirpClip != null)
                {
                    chirpAudio.pitch = kind == TacticalPingKind.ArmorThreat ? 0.85f : (kind == TacticalPingKind.EnemyContact ? 1.18f : 1.0f);
                    chirpAudio.PlayOneShot(chirpClip, 0.50f);
                }
            }
        }

        public bool PlacePingAtAim()
        {
            if (TestLabConfig.IsHeadless) return false;
            Camera cam = ModCameraUtil.GetActiveCamera();
            if (cam == null) return false;

            Vector3 targetPos = cam.transform.position + cam.transform.forward * 35f;
            if (Physics.Raycast(cam.transform.position + cam.transform.forward * 1.1f, cam.transform.forward, out RaycastHit hit, TacticalPingModel.MaxPingRangeMeters))
            {
                targetPos = hit.point;
            }

            BattleDirector dir = BattleDirector.Instance;
            int playerTeam = dir != null && dir.Possessed != null ? dir.Possessed.Team : 0;

            bool nearEnemyVeh = false;
            var vehSys = TacticalVehicleSystem.Instance;
            if (vehSys != null)
            {
                var vList = vehSys.Vehicles;
                for (int i = 0; i < vList.Count; i++)
                {
                    TacticalVehicle v = vList[i];
                    if (v == null || v.IsDestroyed) continue;
                    bool isEnemy = (v.Faction == VehicleFaction.Bravo && playerTeam == 0)
                        || (v.Faction == VehicleFaction.Alpha && playerTeam == 1);
                    if (isEnemy && Vector3.Distance(targetPos, v.transform.position) <= TacticalPingModel.ContextSnapRadiusM + 2.2f)
                    {
                        targetPos = v.transform.position + Vector3.up * 2.2f;
                        nearEnemyVeh = true;
                        break;
                    }
                }
            }

            bool nearEnemySoldier = false;
            bool nearWoundedFriendly = false;
            if (!nearEnemyVeh)
            {
                var brains = CombatBrain.All;
                for (int i = 0; i < brains.Count; i++)
                {
                    CombatBrain b = brains[i];
                    if (b == null || !b.Alive || b.Body == null || b.Body.Body == null || b.Body.Body.Pelvis == null || b.Body.Body.Pelvis.Body == null) continue;
                    Vector3 bp = b.Body.Body.Pelvis.Body.position;
                    if (Vector3.Distance(targetPos, bp) > TacticalPingModel.ContextSnapRadiusM) continue;

                    if (b.Team != playerTeam)
                    {
                        targetPos = bp + Vector3.up * 1.3f;
                        nearEnemySoldier = true;
                        break;
                    }
                    else if (b.Body.Health < 70f)
                    {
                        targetPos = bp + Vector3.up * 1.3f;
                        nearWoundedFriendly = true;
                    }
                }
            }

            TacticalPingKind kind = TacticalPingModel.ClassifyPingTarget(nearEnemyVeh, nearEnemySoldier, nearWoundedFriendly);
            if (pings.Count >= MaxPings) pings.RemoveAt(0);
            pings.Add(new ActivePing
            {
                WorldPos = targetPos,
                Kind = kind,
                RemainingSec = TacticalPingModel.DefaultLifetimeSec,
                Alpha01 = 1f
            });

            EnsureAudio();
            if (chirpAudio != null && chirpClip != null)
            {
                chirpAudio.pitch = kind == TacticalPingKind.ArmorThreat ? 0.85f : (kind == TacticalPingKind.EnemyContact ? 1.18f : 1.0f);
                chirpAudio.PlayOneShot(chirpClip, 0.55f);
            }

            float dist = Vector3.Distance(cam.transform.position, targetPos);
            CombatImmersionSystem.Instance?.PushRadioSitrep($"Метка [{TacticalPingModel.GetShortTag(kind)}] — {dist:0} м");
            return true;
        }

        private void Update()
        {
            if (TestLabConfig.IsHeadless) return;
            float dt = Mathf.Min(Time.deltaTime, 0.05f);

            bool blocked = GameMenu.Blocking || UI.ModUI.IsAnyWindowOpen || SandboxEditor.Typing
                || (FpvDroneSystem.Instance != null && FpvDroneSystem.Instance.IsPilotingFpv);

            if (!blocked && (Input.GetKeyDown(KeyCode.F5) || Input.GetMouseButtonDown(2)))
            {
                PlacePingAtAim();
            }

            for (int i = pings.Count - 1; i >= 0; i--)
            {
                ActivePing p = pings[i];
                var eval = TacticalPingModel.StepPing(p.RemainingSec, dt);
                if (eval.Expired)
                {
                    pings.RemoveAt(i);
                    continue;
                }
                p.RemainingSec = eval.RemainingSec;
                p.Alpha01 = eval.Alpha01;
                pings[i] = p;
            }
        }

        private void OnGUI()
        {
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            if (TestLabConfig.IsHeadless || pings.Count == 0 || CombatSandbox.Demo.GameMenu.Blocking || UI.ModUI.IsAnyWindowOpen || UI.OperatorLoadoutUI.IsOpen) return;
            Camera cam = ModCameraUtil.GetActiveCamera();
            if (cam == null) return;

            Texture2D pTex = UI.TacticalTheme.ImGuiPixel;

            for (int i = 0; i < pings.Count; i++)
            {
                ActivePing p = pings[i];
                Vector3 sp = cam.WorldToScreenPoint(p.WorldPos);
                if (sp.z <= 0.5f) continue;

                float sx = sp.x;
                float sy = Screen.height - sp.y;
                if (sx < 10f || sx > Screen.width - 10f || sy < 10f || sy > Screen.height - 10f) continue;

                Color baseCol;
                switch (p.Kind)
                {
                    case TacticalPingKind.EnemyContact: baseCol = UI.TacticalTheme.AccentNegative; break;
                    case TacticalPingKind.ArmorThreat: baseCol = UI.TacticalTheme.AccentOrange; break;
                    case TacticalPingKind.MedicNeeded: baseCol = UI.TacticalTheme.AccentPositive; break;
                    default: baseCol = UI.TacticalTheme.AccentSteel; break;
                }
                Color col = new Color(baseCol.r, baseCol.g, baseCol.b, p.Alpha01);

                GUI.color = col;
                GUI.DrawTexture(new Rect(sx - 6f, sy - 6f, 12f, 2f), pTex);
                GUI.DrawTexture(new Rect(sx - 6f, sy + 4f, 12f, 2f), pTex);
                GUI.DrawTexture(new Rect(sx - 6f, sy - 6f, 2f, 12f), pTex);
                GUI.DrawTexture(new Rect(sx + 4f, sy - 6f, 2f, 12f), pTex);
                GUI.color = Color.white;

                int distInt = Mathf.RoundToInt(Vector3.Distance(cam.transform.position, p.WorldPos));
                int pKey = (distInt << 4) | ((int)p.Kind & 0xF);
                string label;
                if (!string.IsNullOrEmpty(p.CustomLabel))
                {
                    label = $"{p.CustomLabel} {distInt}м";
                }
                else if (i < MaxPings)
                {
                    if (cachedPingKey[i] != pKey || string.IsNullOrEmpty(cachedPingLabel[i]))
                    {
                        cachedPingKey[i] = pKey;
                        cachedPingLabel[i] = $"{TacticalPingModel.GetShortTag(p.Kind)} {distInt}м";
                    }
                    label = cachedPingLabel[i];
                }
                else
                {
                    label = $"{TacticalPingModel.GetShortTag(p.Kind)} {distInt}м";
                }
                UI.TacticalTheme.DrawHudChip(new Rect(sx - 52f, sy - 28f, 104f, 19f), label, col, col, TextAnchor.MiddleCenter, 10);
            }
        }
    }
}
