using System;
using System.Collections.Generic;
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
            Ping = 5,
            IntelEnemy = 6
        }

        private struct CachedBlip
        {
            public float WorldX;
            public float WorldZ;
            public BlipKind Kind;
        }

        private struct InterrogationBlip
        {
            public float WorldX;
            public float WorldZ;
            public float ExpiresAt;
        }

        private const int MaxBlips = 96;
        private const int MaxIntelBlips = 16;
        private readonly CachedBlip[] blips = new CachedBlip[MaxBlips];
        private readonly InterrogationBlip[] intelBlips = new InterrogationBlip[MaxIntelBlips];
        private readonly List<MinimapContact> rawContactsScratch = new List<MinimapContact>(MaxBlips);
        private readonly List<MinimapContact> filteredContactsScratch = new List<MinimapContact>(MaxBlips);
        private int intelBlipCount;
        private int blipCount;
        private float nextScanAt;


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
            if (Instance == this)
            {
                ClearAll();
                TacticalTheme.ClearCaches();
                Instance = null;
            }
        }

        public void ClearAll()
        {
            blipCount = 0;
            intelBlipCount = 0;
            rawContactsScratch.Clear();
            filteredContactsScratch.Clear();
        }

        /// <summary>
        /// Injects enemy positions extracted from prisoner interrogation directly onto the ATAK minimap
        /// (visible even through fog of war until duration expires!).
        /// </summary>
        public void AddInterrogationIntel(System.Collections.Generic.IList<Vector3> enemyPositions, float durationSec)
        {
            if (enemyPositions == null || enemyPositions.Count == 0) return;
            float exp = Time.time + Mathf.Clamp(durationSec, 10f, 60f);
            for (int i = 0; i < enemyPositions.Count; i++)
            {
                Vector3 pos = enemyPositions[i];
                if (intelBlipCount < MaxIntelBlips)
                {
                    intelBlips[intelBlipCount++] = new InterrogationBlip { WorldX = pos.x, WorldZ = pos.z, ExpiresAt = exp };
                }
                else
                {
                    // Replace oldest
                    for (int k = 1; k < MaxIntelBlips; k++) intelBlips[k - 1] = intelBlips[k];
                    intelBlips[MaxIntelBlips - 1] = new InterrogationBlip { WorldX = pos.x, WorldZ = pos.z, ExpiresAt = exp };
                }
            }
            if (DisplayMode == MinimapDisplayMode.Off && !TestLabConfig.IsHeadless)
            {
                DisplayMode = MinimapDisplayMode.Compact;
            }
            nextScanAt = 0f;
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

            // 1. Soldiers (friendlies + fog-of-war enemies) deduplicated & freshness-filtered via T16 model
            float scanNow = Time.time;
            rawContactsScratch.Clear();
            var brains = CombatBrain.All;
            for (int i = 0; i < brains.Count && rawContactsScratch.Count < MaxBlips; i++)
            {
                CombatBrain b = brains[i];
                if (b == null || !b.Alive || b == playerBrain) continue;
                if (b.Body == null || b.Body.Body == null || b.Body.Body.Pelvis == null || b.Body.Body.Pelvis.Body == null) continue;

                Vector3 bp = b.Body.Body.Pelvis.Body.position;
                bool isFriendly = b.Team == playerTeam;
                bool hasLos = true;
                float confidence = 1.0f;
                if (!isFriendly)
                {
                    float cullRange = maxRange * 1.15f;
                    Vector3 delta = bp - pPos;
                    float distSq = delta.sqrMagnitude;
                    if (distSq > cullRange * cullRange) continue;
                    float dist = Mathf.Sqrt(distSq);
                    if (dist < 42f)
                    {
                        if (dist <= 0.85f)
                        {
                            hasLos = true;
                        }
                        else
                        {
                            Vector3 losDir = bp + Vector3.up * 0.9f - pPos;
                            float losLenSq = losDir.sqrMagnitude;
                            hasLos = losLenSq <= 0.0001f || !Physics.Raycast(pPos, losDir / Mathf.Sqrt(losLenSq), dist - 0.8f, ~((1 << 2) | (1 << 8) | (1 << 29)));
                        }
                    }
                    else
                    {
                        hasLos = false;
                    }
                    if (!TacticalMinimapModel.ShouldShowEnemyBlip(dist, hasLos, false))
                        continue;
                    confidence = hasLos ? 1.0f : 0.65f;
                }

                rawContactsScratch.Add(new MinimapContact
                {
                    Id = b.GetInstanceID(),
                    WorldX = bp.x,
                    WorldZ = bp.z,
                    LastSeenSec = scanNow,
                    Confidence01 = confidence,
                    IsHostile = !isFriendly,
                    HasLineOfSight = hasLos
                });
            }

            int keptContacts = TacticalMinimapModel.FilterAndDeduplicateContacts(
                rawContactsScratch,
                scanNow,
                filteredContactsScratch,
                TacticalMinimapModel.DefaultStaleContactSec,
                TacticalMinimapModel.DefaultDedupRadiusM);
            for (int i = 0; i < keptContacts && blipCount < MaxBlips; i++)
            {
                MinimapContact c = filteredContactsScratch[i];
                blips[blipCount++] = new CachedBlip
                {
                    WorldX = c.WorldX,
                    WorldZ = c.WorldZ,
                    Kind = c.IsHostile ? BlipKind.Enemy : BlipKind.Friendly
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

            // 5. Prisoner Interrogation Intel Blips (fog-of-war bypass!)
            float now = Time.time;
            for (int i = intelBlipCount - 1; i >= 0; i--)
            {
                if (now >= intelBlips[i].ExpiresAt)
                {
                    intelBlips[i] = intelBlips[intelBlipCount - 1];
                    intelBlipCount--;
                    continue;
                }
                if (blipCount < MaxBlips)
                {
                    blips[blipCount++] = new CachedBlip
                    {
                        WorldX = intelBlips[i].WorldX,
                        WorldZ = intelBlips[i].WorldZ,
                        Kind = BlipKind.IntelEnemy
                    };
                }
            }
        }

        private readonly Vector3[] dropScratch = new Vector3[6];

        private void OnGUI()
        {
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            if (TestLabConfig.IsHeadless || DisplayMode == MinimapDisplayMode.Off || GameMenu.Blocking || ModUI.IsAnyWindowOpen || OperatorLoadoutUI.IsOpen) return;
            if (FpvDroneSystem.Instance != null && FpvDroneSystem.Instance.IsPilotingFpv) return;

            Camera cam = ModCameraUtil.GetActiveCamera();
            if (cam == null) return;

            Texture2D p = TacticalTheme.ImGuiPixel;
            if (p == null) return;
            Color previousInk = GUI.color;

            float size = DisplayMode == MinimapDisplayMode.Expanded ? 300f : 184f;
            float rangeM = TacticalMinimapModel.GetRangeMeters(DisplayMode);
            float pad = 16f;
            float x = Screen.width - size - pad;
            float y = 112f;
            float cx = x + size * 0.5f;
            float cy = y + size * 0.5f;
            float half = size * 0.45f;

            // Inset field grid, with quiet quarter divisions and stronger central axes.
            TacticalTheme.DrawHudPanel(new Rect(x, y, size, size), null, 0.88f);
            float left = cx - half, top = cy - half;
            for (int grid = 0; grid <= 4; grid++)
            {
                Color line = grid == 2 ? TacticalTheme.TextSecondary : TacticalTheme.TextMuted;
                line.a = grid == 2 ? 0.30f : 0.19f;
                GUI.color = line;
                float offset = grid * half * 0.5f;
                GUI.DrawTexture(new Rect(left + offset, top, 1f, half * 2f), p);
                GUI.DrawTexture(new Rect(left, top + offset, half * 2f, 1f), p);
            }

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
                        GUI.color = new Color(TacticalTheme.AccentPositive.r, TacticalTheme.AccentPositive.g, TacticalTheme.AccentPositive.b, proj.ClampedToEdge ? 0.55f : 0.95f);
                        dot = 5f;
                        break;
                    case BlipKind.Enemy:
                        GUI.color = new Color(TacticalTheme.AccentNegative.r, TacticalTheme.AccentNegative.g, TacticalTheme.AccentNegative.b, proj.ClampedToEdge ? 0.60f : 0.98f);
                        dot = 6f;
                        break;
                    case BlipKind.VehicleFriendly:
                        GUI.color = TacticalTheme.AccentPositive;
                        dot = 8f;
                        break;
                    case BlipKind.VehicleEnemy:
                        GUI.color = TacticalTheme.AccentNegative;
                        dot = 8f;
                        break;
                    case BlipKind.Ping:
                        GUI.color = TacticalTheme.AccentBrass;
                        dot = 7f;
                        break;
                    case BlipKind.IntelEnemy:
                    {
                        float pulse = 0.65f + 0.35f * Mathf.Sin(Time.time * 6.5f);
                        Color warning = TacticalTheme.AccentNegative;
                        warning.a = pulse;
                        GUI.color = warning;
                        dot = 8f;
                        break;
                    }
                    default:
                        GUI.color = TacticalTheme.TextPrimary;
                        dot = 7f;
                        break;
                }
                // A distinct vehicle silhouette, a plus for pings and a hollow supply crate:
                // gameplay categories remain legible even without relying on colour.
                if (b.Kind == BlipKind.Ping)
                {
                    GUI.DrawTexture(new Rect(bx - 1f, by - dot * 0.5f, 2f, dot), p);
                    GUI.DrawTexture(new Rect(bx - dot * 0.5f, by - 1f, dot, 2f), p);
                }
                else if (b.Kind == BlipKind.VehicleFriendly || b.Kind == BlipKind.VehicleEnemy)
                    GUI.DrawTexture(new Rect(bx - 5f, by - 2.5f, 10f, 5f), p);
                else
                {
                    GUI.DrawTexture(new Rect(bx - dot * 0.5f, by - dot * 0.5f, dot, dot), p);
                    if (b.Kind == BlipKind.Airdrop)
                    {
                        GUI.color = TacticalTheme.BgPanelOpaque;
                        GUI.DrawTexture(new Rect(bx - 1.5f, by - 1.5f, 3f, 3f), p);
                    }
                }
            }

            // Player center marker
            GUI.color = TacticalTheme.TextPrimary;
            GUI.DrawTexture(new Rect(cx - 3.5f, cy - 3.5f, 7f, 7f), p);
            GUI.color = TacticalTheme.AccentOrange;
            GUI.DrawTexture(new Rect(cx - 1f, cy - 13f, 2f, 10f), p);
            GUI.color = Color.white;

            int rangeInt = Mathf.RoundToInt(rangeM);
            if (rangeInt != cachedRangeHeaderInt)
            {
                cachedRangeHeaderInt = rangeInt;
                cachedRangeHeader = $"КАРТА   /   {rangeInt} м";
            }
            TacticalTheme.DrawHudChip(new Rect(x, y - 24f, size - 36f, 22f), cachedRangeHeader, TacticalTheme.TextPrimary, TacticalTheme.AccentGold, TextAnchor.MiddleLeft, 11);
            TacticalTheme.DrawHudChip(new Rect(x + size - 34f, y - 24f, 34f, 22f), "F6", TacticalTheme.TextSecondary, null, TextAnchor.MiddleCenter, 10);
            GUI.color = previousInk;
        }

        private int cachedRangeHeaderInt = -1;
        private string cachedRangeHeader = string.Empty;
    }
}
