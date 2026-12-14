using System;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Audio;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using DummyWarMod.TestLab;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DummyWarMod.UI
{
    /// <summary>
    /// Runtime Tactical Minimap / ATAK Commander Tablet ([F6] / [O]):
    /// - Cycles Off -> Compact Radar (184x184, 60m) -> Expanded ATAK Tablet (300x300, 120m)
    /// - Displays player heading cone, friendlies, fog-of-war enemies, armored vehicles &amp; supply airdrops
    /// - Zero-GC cached blips refreshed at 6 Hz so Intel UHD / i3-1315U keeps peak FPS!
    /// </summary>
    public sealed class TacticalMinimapSystem : MonoBehaviour
    {
        public static TacticalMinimapSystem Instance { get; private set; }

        public MinimapDisplayMode DisplayMode { get; private set; } = MinimapDisplayMode.Off;
        public bool HeadingUp { get; set; } = true;

        private enum BlipKind : byte
        {
            Friendly = 0,
            Enemy = 1,
            VehicleFriendly = 2,
            VehicleEnemy = 3,
            Airdrop = 4,
            Ping = 5
        }

        private struct CachedBlip
        {
            public float WorldX;
            public float WorldZ;
            public BlipKind Kind;
        }

        private const int MaxBlips = 96;
        private readonly CachedBlip[] blips = new CachedBlip[MaxBlips];
        private int blipCount;
        private float nextScanAt;

        private Texture2D px;
        private GUIStyle headerStyle;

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
            if (px != null) Destroy(px);
            if (Instance == this) Instance = null;
        }

        public void ClearAll()
        {
            blipCount = 0;
        }

        public void CycleMinimapMode()
        {
            DisplayMode = TacticalMinimapModel.CycleMode(DisplayMode);
            string label = DisplayMode == MinimapDisplayMode.Off
                ? "Тактический планшет ATAK: ВЫКЛ"
                : (DisplayMode == MinimapDisplayMode.Compact ? "Мини-карта ATAK: КОМПАКТ (60 м)" : "Планшет ATAK: РАСШИРЕННЫЙ (120 м)");
            CombatImmersionSystem.Instance?.PushRadioSitrep(label);
        }

        private void Update()
        {
            if (TestLabConfig.IsHeadless) return;

            if (!GameMenu.Blocking && !ModUI.IsAnyWindowOpen && !SandboxEditor.Typing && Input.GetKeyDown(KeyCode.F6))
            {
                CycleMinimapMode();
            }

            if (DisplayMode == MinimapDisplayMode.Off) return;
            if (Time.time < nextScanAt) return;
            nextScanAt = Time.time + 0.16f; // ~6 Hz zero-GC refresh

            RefreshBlips();
        }

        private void RefreshBlips()
        {
            blipCount = 0;
            Camera cam = ModCameraUtil.GetActiveCamera();
            if (cam == null) return;

            BattleDirector dir = BattleDirector.Instance;
            CombatBrain playerBrain = dir != null ? dir.Possessed : null;
            int playerTeam = playerBrain != null ? playerBrain.Team : 0;
            Vector3 pPos = cam.transform.position;
            float maxRange = TacticalMinimapModel.GetRangeMeters(DisplayMode);

            // 1. Soldiers (friendlies + fog-of-war enemies)
            var brains = CombatBrain.All;
            for (int i = 0; i < brains.Count && blipCount < MaxBlips; i++)
            {
                CombatBrain b = brains[i];
                if (b == null || !b.Alive || b == playerBrain) continue;
                if (b.Body == null || b.Body.Body == null || b.Body.Body.Pelvis == null || b.Body.Body.Pelvis.Body == null) continue;

                Vector3 bp = b.Body.Body.Pelvis.Body.position;
                bool isFriendly = b.Team == playerTeam;
                if (!isFriendly)
                {
                    float dist = Vector3.Distance(pPos, bp);
                    if (dist > maxRange * 1.15f) continue;
                    bool hasLos = dist < 42f && !Physics.Raycast(pPos, (bp + Vector3.up * 0.9f - pPos).normalized, dist - 0.8f, ~((1 << 2) | (1 << 8) | (1 << 29)));
                    if (!TacticalMinimapModel.ShouldShowEnemyBlip(dist, hasLos, false))
                        continue;
                }

                blips[blipCount++] = new CachedBlip
                {
                    WorldX = bp.x,
                    WorldZ = bp.z,
                    Kind = isFriendly ? BlipKind.Friendly : BlipKind.Enemy
                };
            }

            // 2. Military Vehicles
            var vehSys = TacticalVehicleSystem.Instance;
            if (vehSys != null)
            {
                var vList = vehSys.Vehicles;
                for (int i = 0; i < vList.Count && blipCount < MaxBlips; i++)
                {
                    TacticalVehicle v = vList[i];
                    if (v == null || v.IsDestroyed) continue;
                    Vector3 vp = v.transform.position;
                    bool friendlyVeh = v.Faction == VehicleFaction.Neutral
                        || (v.Faction == VehicleFaction.Alpha && playerTeam == 0)
                        || (v.Faction == VehicleFaction.Bravo && playerTeam == 1);
                    blips[blipCount++] = new CachedBlip
                    {
                        WorldX = vp.x,
                        WorldZ = vp.z,
                        Kind = friendlyVeh ? BlipKind.VehicleFriendly : BlipKind.VehicleEnemy
                    };
                }
            }

            // 3. Active Supply Airdrops
            var airSys = AirdropSupplySystem.Instance;
            if (airSys != null)
            {
                int dropCount = airSys.GetActiveDropPositions(dropScratch);
                for (int i = 0; i < dropCount && blipCount < MaxBlips; i++)
                {
                    blips[blipCount++] = new CachedBlip
                    {
                        WorldX = dropScratch[i].x,
                        WorldZ = dropScratch[i].z,
                        Kind = BlipKind.Airdrop
                    };
                }
            }

            // 4. Active 3D Squad Pings
            var pingSys = TacticalPingSystem.Instance;
            if (pingSys != null)
            {
                int pingCount = pingSys.GetActivePingPositions(dropScratch);
                for (int i = 0; i < pingCount && blipCount < MaxBlips; i++)
                {
                    blips[blipCount++] = new CachedBlip
                    {
                        WorldX = dropScratch[i].x,
                        WorldZ = dropScratch[i].z,
                        Kind = BlipKind.Ping
                    };
                }
            }
        }

        private readonly Vector3[] dropScratch = new Vector3[6];

        private void OnGUI()
        {
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            if (TestLabConfig.IsHeadless || DisplayMode == MinimapDisplayMode.Off || GameMenu.Blocking || ModUI.IsAnyWindowOpen) return;
            if (FpvDroneSystem.Instance != null && FpvDroneSystem.Instance.IsPilotingFpv) return;

            Camera cam = ModCameraUtil.GetActiveCamera();
            if (cam == null) return;

            if (px == null)
            {
                px = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
                px.SetPixel(0, 0, Color.white);
                px.Apply();
                px.hideFlags = HideFlags.HideAndDontSave;
            }
            if (headerStyle == null)
            {
                headerStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 11,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleCenter
                };
            }

            float size = DisplayMode == MinimapDisplayMode.Expanded ? 300f : 184f;
            float rangeM = TacticalMinimapModel.GetRangeMeters(DisplayMode);
            float pad = 16f;
            float x = Screen.width - size - pad;
            float y = 52f;
            float cx = x + size * 0.5f;
            float cy = y + size * 0.5f;
            float half = size * 0.45f;

            // Tablet background & frame
            GUI.color = new Color(0.05f, 0.08f, 0.07f, 0.80f);
            GUI.DrawTexture(new Rect(x, y, size, size), px);
            GUI.color = new Color(0.24f, 0.72f, 0.42f, 0.75f);
            GUI.DrawTexture(new Rect(x, y, size, 2f), px);
            GUI.DrawTexture(new Rect(x, y + size - 2f, size, 2f), px);
            GUI.DrawTexture(new Rect(x, y, 2f, size), px);
            GUI.DrawTexture(new Rect(x + size - 2f, y, 2f, size), px);

            // Crosshair grid lines
            GUI.color = new Color(0.22f, 0.55f, 0.35f, 0.25f);
            GUI.DrawTexture(new Rect(x + 4f, cy, size - 8f, 1f), px);
            GUI.DrawTexture(new Rect(cx, y + 4f, 1f, size - 8f), px);

            Vector3 pPos = cam.transform.position;
            float yaw = cam.transform.eulerAngles.y;

            // Draw projected blips
            for (int i = 0; i < blipCount; i++)
            {
                CachedBlip b = blips[i];
                var proj = TacticalMinimapModel.ProjectWorldToMinimap(pPos.x, pPos.z, yaw, b.WorldX, b.WorldZ, rangeM, HeadingUp);
                float bx = cx + proj.NormX * half;
                float by = cy - proj.NormY * half;

                float dot = 5f;
                switch (b.Kind)
                {
                    case BlipKind.Friendly:
                        GUI.color = new Color(0.25f, 0.78f, 1f, proj.ClampedToEdge ? 0.55f : 0.95f);
                        dot = 5f;
                        break;
                    case BlipKind.Enemy:
                        GUI.color = new Color(1f, 0.25f, 0.22f, proj.ClampedToEdge ? 0.60f : 0.98f);
                        dot = 6f;
                        break;
                    case BlipKind.VehicleFriendly:
                        GUI.color = new Color(0.28f, 0.95f, 0.52f, 0.98f);
                        dot = 8f;
                        break;
                    case BlipKind.VehicleEnemy:
                        GUI.color = new Color(1f, 0.58f, 0.14f, 0.98f);
                        dot = 8f;
                        break;
                    case BlipKind.Ping:
                        GUI.color = new Color(1f, 0.88f, 0.22f, 1f);
                        dot = 7f;
                        break;
                    default:
                        GUI.color = new Color(0.75f, 1f, 0.22f, 0.98f);
                        dot = 7f;
                        break;
                }
                GUI.DrawTexture(new Rect(bx - dot * 0.5f, by - dot * 0.5f, dot, dot), px);
            }

            // Player center marker
            GUI.color = Color.white;
            GUI.DrawTexture(new Rect(cx - 3.5f, cy - 3.5f, 7f, 7f), px);
            GUI.color = new Color(0.35f, 1f, 0.55f, 0.75f);
            GUI.DrawTexture(new Rect(cx - 1f, cy - 13f, 2f, 10f), px);

            GUI.color = Color.white;
            headerStyle.normal.textColor = new Color(0.45f, 0.96f, 0.62f);
            int rangeInt = Mathf.RoundToInt(rangeM);
            if (rangeInt != cachedRangeHeaderInt)
            {
                cachedRangeHeaderInt = rangeInt;
                cachedRangeHeader = $"ATAK [{rangeInt}м] • [F6] вид";
            }
            GUI.Label(new Rect(x, y - 18f, size, 18f), cachedRangeHeader, headerStyle);
        }

        private int cachedRangeHeaderInt = -1;
        private string cachedRangeHeader = string.Empty;
    }
}
