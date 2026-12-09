using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Tactics;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Maps
{
    /// <summary>
    /// Procedural lightweight 44x32m Multi-Room CQB Killhouse ("Комната CQB (Тест)"):
    /// - Clean untextured matte primitives (maximum FPS, minimal RAM, zero visual clutter)
    /// - 13 interconnected rooms across 5 wings: West Alpha (NW Briefing + SW Armory),
    ///   East Bravo (NE Barracks + SE Storage), North Flanking Wing (3 rooms, staggered L-doorways),
    ///   Central Atrium (West/East Vestibules + Courtyard with L-pillars, low barricade island, wood cubicles, alcoves),
    ///   South Flanking Wing (SW Workshop, South Cross-Hallway with diagonal barrier, SE Warehouse)
    /// - Real runtime-baked NavMesh via NavMeshBuilder.UpdateNavMeshDataAsync + 44 CoverPoints
    /// - Registered directly into SceneFlow.Maps AND launchable in 1 click from F8 / Л (K) menus!
    /// </summary>
    public sealed class TestRoomBuilder : MonoBehaviour
    {
        public static TestRoomBuilder Instance { get; private set; }

        public const string MapSceneId = "TestRoom";
        public const float MapWidth = 44f;       // X: -22 .. +22
        public const float MapDepth = 32f;       // Z: -16 .. +16
        public const float WallHeight = 3.8f;
        public const float SpawnXOffset = 18.0f; // West Alpha: -18, East Bravo: +18
        public const int DefaultSkirmishPerTeam = 7;
        public static readonly Vector3 RoomOrigin = new Vector3(0f, 80f, 0f);

        // 7 clean obstacle-free staging slots in West Alpha wing (Bravo mirrors point-symmetrically (-x, -z)),
        // leaving the Z=0 internal archway open for wedge-free movement between North and South rooms.
        private static readonly Vector3[] AlphaSpawnLocalOffsets =
        {
            new Vector3(-18.4f, 0.05f, 13.6f),  // 0: Commander -> North Flanking Wing
            new Vector3(-18.2f, 0.05f, 5.7f),   // 1: Rifleman  -> Atrium North door
            new Vector3(-17.8f, 0.05f, 2.3f),   // 2: Gunner    -> NW breached window / Atrium N
            new Vector3(-17.8f, 0.05f, -2.3f),  // 3: Rifleman  -> SW breached window / Atrium S
            new Vector3(-18.2f, 0.05f, -5.7f),  // 4: Rifleman  -> Atrium South door
            new Vector3(-18.4f, 0.05f, -13.6f), // 5: Rifleman  -> South Flanking Wing
            new Vector3(-19.2f, 0.05f, 9.6f)    // 6: Medic     -> Rear support behind briefing crate
        };

        private static readonly Vector3[] AlphaLaneObjectiveOffsets =
        {
            new Vector3(10.0f, 0.05f, 12.0f),
            new Vector3(6.0f, 0.05f, 4.2f),
            new Vector3(4.0f, 0.05f, 2.0f),
            new Vector3(4.0f, 0.05f, -2.0f),
            new Vector3(6.0f, 0.05f, -4.2f),
            new Vector3(10.0f, 0.05f, -12.0f),
            new Vector3(-4.0f, 0.05f, 5.5f)
        };

        public static void GetDefaultSpawnSlot(
            int team,
            int index,
            out Vector3 worldPos,
            out float yawDeg,
            out CombatBrain.Role role,
            out Vector3 laneObjective)
        {
            int idx = index % AlphaSpawnLocalOffsets.Length;
            if (idx < 0) idx += AlphaSpawnLocalOffsets.Length;

            Vector3 localPos = AlphaSpawnLocalOffsets[idx];
            Vector3 localObj = AlphaLaneObjectiveOffsets[idx];
            if (team == 1)
            {
                // Point-symmetric mirror matching the killhouse's staggered North/South wings & L-pillars
                localPos = new Vector3(-localPos.x, localPos.y, -localPos.z);
                localObj = new Vector3(-localObj.x, localObj.y, -localObj.z);
                yawDeg = -90f;
            }
            else
            {
                yawDeg = 90f;
            }

            worldPos = RoomOrigin + localPos;
            laneObjective = RoomOrigin + localObj;
            role = idx == 0 ? CombatBrain.Role.Commander
                : (idx == 6 ? CombatBrain.Role.Medic
                : (idx == 2 ? CombatBrain.Role.Gunner : CombatBrain.Role.Rifleman));
        }

        public static bool PendingTestRoom;
        public static bool IsTestRoomActive { get; private set; }
        public static bool NavMeshReady { get; private set; }

        private static bool mapsRegistered;
        private int buildGeneration;
        private GameObject roomRoot;
        private NavMeshData roomNavData;
        private NavMeshDataInstance roomNavInstance;

        private Material matFloor;
        private Material matOuterWall;
        private Material matInnerWall;
        private Material matBarricade;
        private Material matWood;
        private Material matDrywall;
        private Material matCrate;
        private Material matAccentAlpha;
        private Material matAccentBravo;

        public static void RegisterInSceneFlowMaps()
        {
            if (mapsRegistered) return;
            try
            {
                FieldInfo fi = AccessTools.Field(typeof(SceneFlow), "Maps");
                if (fi == null) return;
                var existing = fi.GetValue(null) as (string Scene, string Name, string Blurb)[];
                if (existing == null) return;

                for (int i = 0; i < existing.Length; i++)
                {
                    if (existing[i].Scene == MapSceneId)
                    {
                        mapsRegistered = true;
                        return;
                    }
                }

                var updated = new (string Scene, string Name, string Blurb)[existing.Length + 1];
                Array.Copy(existing, updated, existing.Length);
                updated[existing.Length] = (
                    MapSceneId,
                    "Комната CQB (Тест)",
                    "Тактический CQB-комплекс 44x32 м без тяжёлых текстур (макс. FPS): 13 связанных комнат, фланговые коридоры с L-углами, пробитые окна, бетонные колонны, простреливаемые стены (дерево/гипсокартон), укрытия и чистый NavMesh для тестов ИИ, пленных, ранений и оружия."
                );
                fi.SetValue(null, updated);
                mapsRegistered = true;
                Plugin.Log?.LogInfo("[TestRoom] Registered 'Комната CQB (Тест)' in SceneFlow.Maps!");
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[TestRoom] Could not register map in SceneFlow.Maps: {ex.Message}");
            }
        }

        public static void LaunchTestRoom()
        {
            PendingTestRoom = true;
            SceneFlow.ToBattle(MapSceneId);
        }

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            CleanupRoom();
            DestroyMaterials();
            if (Instance == this) Instance = null;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            CleanupRoom();

            if (PendingTestRoom && scene.name == "CombatZone")
            {
                PendingTestRoom = false;
                StartCoroutine(BuildRoomRoutine(spawnDefaultSquads: !DummyWarMod.TestLab.TestLabConfig.AutoRunEnabled));
            }
            else if (scene.name != "CombatZone" && scene.name.IndexOf("Load", StringComparison.OrdinalIgnoreCase) < 0)
            {
                PendingTestRoom = false;
            }
        }

        public IEnumerator BuildRoomForTestLab()
        {
            CleanupRoom();
            yield return BuildRoomRoutine(spawnDefaultSquads: false);
        }

        public void CleanupRoomForTestLab()
        {
            CleanupRoom();
        }

        private void CleanupRoom()
        {
            buildGeneration++;
            IsTestRoomActive = false;
            NavMeshReady = false;

            if (roomNavInstance.valid)
            {
                roomNavInstance.Remove();
                roomNavInstance = default;
            }
            if (roomNavData != null)
            {
                Destroy(roomNavData);
                roomNavData = null;
            }
            if (roomRoot != null)
            {
                Destroy(roomRoot);
                roomRoot = null;
            }
        }

        private void DestroyMaterials()
        {
            DestroyMaterial(ref matFloor);
            DestroyMaterial(ref matOuterWall);
            DestroyMaterial(ref matInnerWall);
            DestroyMaterial(ref matBarricade);
            DestroyMaterial(ref matWood);
            DestroyMaterial(ref matDrywall);
            DestroyMaterial(ref matCrate);
            DestroyMaterial(ref matAccentAlpha);
            DestroyMaterial(ref matAccentBravo);
        }

        private static void DestroyMaterial(ref Material mat)
        {
            if (mat != null)
            {
                Destroy(mat);
                mat = null;
            }
        }

        private void EnsureMaterials()
        {
            Shader std = Shader.Find("Standard");
            if (std == null) std = Shader.Find("Diffuse");
            if (std == null) std = Shader.Find("Unlit/Color");
            if (std == null) std = Shader.Find("Sprites/Default");
            if (std == null)
            {
                Plugin.Log?.LogWarning("[TestRoom] No compatible shader found; skipping procedural room materials.");
                return;
            }

            Material Make(string name, Color c, float gloss = 0.08f, float metal = 0f)
            {
                Material m = new Material(std) { name = name, color = c, hideFlags = HideFlags.HideAndDontSave };
                if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", gloss);
                if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metal);
                return m;
            }

            if (matFloor == null) matFloor = Make("TestRoom_ConcreteFloor", new Color(0.42f, 0.44f, 0.47f), 0.12f);
            if (matOuterWall == null) matOuterWall = Make("TestRoom_ConcreteOuter", new Color(0.64f, 0.67f, 0.70f), 0.06f);
            if (matInnerWall == null) matInnerWall = Make("TestRoom_ConcreteInner", new Color(0.73f, 0.71f, 0.66f), 0.06f);
            if (matBarricade == null) matBarricade = Make("TestRoom_ConcreteBarricade", new Color(0.54f, 0.56f, 0.59f), 0.08f);
            if (matWood == null) matWood = Make("TestRoom_WoodPartition", new Color(0.56f, 0.40f, 0.26f), 0.10f);
            if (matDrywall == null) matDrywall = Make("TestRoom_DrywallPartition", new Color(0.83f, 0.81f, 0.76f), 0.05f);
            if (matCrate == null) matCrate = Make("TestRoom_WoodCrate", new Color(0.45f, 0.36f, 0.25f), 0.12f);
            if (matAccentAlpha == null) matAccentAlpha = Make("TestRoom_AlphaMarker", new Color(0.22f, 0.48f, 0.82f), 0.10f);
            if (matAccentBravo == null) matAccentBravo = Make("TestRoom_BravoMarker", new Color(0.80f, 0.26f, 0.24f), 0.10f);
        }

        private IEnumerator BuildRoomRoutine(bool spawnDefaultSquads)
        {
            int gen = ++buildGeneration;
            IsTestRoomActive = true;
            NavMeshReady = false;

            // Let scene Initialize its BattleDirector first
            yield return null;
            if (gen != buildGeneration) yield break;
            yield return null;
            if (gen != buildGeneration) yield break;

            EnsureMaterials();

            // 1. Disable old town's NavMesh & far CoverPoints + hide heavy town meshes below y=40 for ultra-high FPS!
            foreach (CombatNavMesh cnm in FindObjectsByType<CombatNavMesh>(FindObjectsSortMode.None))
            {
                if (cnm != null) cnm.enabled = false;
            }
            var oldCovers = new List<CoverPoint>(CoverPoint.All);
            for (int i = 0; i < oldCovers.Count; i++)
            {
                if (oldCovers[i] != null) oldCovers[i].gameObject.SetActive(false);
            }

            // Hide distant town renderers below y = 35 to keep GPU/CPU ultra-light inside the Test Room!
            MeshRenderer[] allRends = FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None);
            for (int i = 0; i < allRends.Length; i++)
            {
                MeshRenderer mr = allRends[i];
                if (mr == null || mr.transform.position.y >= 35f) continue;
                if (mr.GetComponentInParent<ArenaTarget>() != null) continue;
                if (mr.GetComponentInParent<Vehicle>() != null) continue;
                mr.enabled = false;
            }

            // 2. Build 44m x 32m multi-room CQB Killhouse geometry at RoomOrigin (0, 80, 0)
            //    X: -22..+22, Z: -16..+16, wall height H=3.8m, all doorways >= 2.6m wide for wedge-free NavMesh flow.
            roomRoot = new GameObject("DummyWarMod_CQBTestRoom");
            roomRoot.transform.position = RoomOrigin;

            const float W = MapWidth;    // 44m (X: -22 .. +22)
            const float D = MapDepth;    // 32m (Z: -16 .. +16)
            const float H = WallHeight;  // 3.8m
            const float T = 0.45f;       // Outer concrete wall thickness
            const float TW = 0.32f;      // Inner concrete wall thickness
            const float TD = 0.12f;      // Penetrable drywall thickness
            const float TP = 0.07f;      // Penetrable wood partition thickness

            // Solid Floor (top face at y = 80.0)
            AddBox("ConcreteFloor", new Vector3(0f, -0.35f, 0f), new Vector3(W + 2f, 0.7f, D + 2f), matFloor);

            // Outer Perimeter Concrete Walls (unpenetrable)
            AddBox("ConcreteWall_North", new Vector3(0f, H * 0.5f, D * 0.5f + T * 0.5f), new Vector3(W + T * 2f, H, T), matOuterWall);
            AddBox("ConcreteWall_South", new Vector3(0f, H * 0.5f, -D * 0.5f - T * 0.5f), new Vector3(W + T * 2f, H, T), matOuterWall);
            AddBox("ConcreteWall_West", new Vector3(-W * 0.5f - T * 0.5f, H * 0.5f, 0f), new Vector3(T, H, D), matOuterWall);
            AddBox("ConcreteWall_East", new Vector3(W * 0.5f + T * 0.5f, H * 0.5f, 0f), new Vector3(T, H, D), matOuterWall);

            // Subtle floor team stripes in spawn wings
            AddBox("FloorStripe_Alpha", new Vector3(-19.5f, 0.01f, 0f), new Vector3(0.45f, 0.02f, 24f), matAccentAlpha, withCollider: false);
            AddBox("FloorStripe_Bravo", new Vector3(19.5f, 0.01f, 0f), new Vector3(0.45f, 0.02f, 24f), matAccentBravo, withCollider: false);

            // ------------------------------------------------------------------
            // A. WEST ALPHA WING (X: -22..-13) -> NW Briefing + SW Armory
            //    & EAST BRAVO WING (X: +13..+22) -> NE Barracks + SE Storage
            //    Internal Z=0 partition leaves a wide 4.2m central archway (X: +-15.8..+-20.0)!
            // ------------------------------------------------------------------
            AddBox("DrywallWall_AlphaDiv_W", new Vector3(-21.0f, H * 0.5f, 0f), new Vector3(2.0f, H, TD), matDrywall);
            AddBox("ConcreteWall_AlphaDiv_E", new Vector3(-14.4f, H * 0.5f, 0f), new Vector3(2.8f, H, TW), matInnerWall);
            AddBox("DrywallWall_BravoDiv_E", new Vector3(21.0f, H * 0.5f, 0f), new Vector3(2.0f, H, TD), matDrywall);
            AddBox("ConcreteWall_BravoDiv_W", new Vector3(14.4f, H * 0.5f, 0f), new Vector3(2.8f, H, TW), matInnerWall);

            // West Wing Divider (X = -13.0):
            // Exits: South Wing (-15.2..-12.4), Atrium S (-7.0..-4.4), SW Win (-3.6..-1.0), NW Win (+1.0..+3.6), Atrium N (+4.4..+7.0), North Wing (+12.6..+15.2)
            AddBox("ConcreteWall_WestDiv_S0", new Vector3(-13.0f, H * 0.5f, -15.6f), new Vector3(TW, H, 0.8f), matInnerWall);
            AddBox("ConcreteWall_WestDiv_S1", new Vector3(-13.0f, H * 0.5f, -9.7f), new Vector3(TW, H, 5.4f), matInnerWall);
            AddBox("ConcreteWall_WestDiv_S2", new Vector3(-13.0f, H * 0.5f, -4.0f), new Vector3(TW, H, 0.8f), matInnerWall);
            AddBreachedWindowX("ConcreteWall_WestSWWin", -13.0f, -2.3f, 2.6f, TW, matInnerWall);
            AddBox("ConcreteWall_WestDiv_Center", new Vector3(-13.0f, H * 0.5f, 0f), new Vector3(TW, H, 2.0f), matInnerWall);
            AddBreachedWindowX("ConcreteWall_WestNWWin", -13.0f, 2.3f, 2.6f, TW, matInnerWall);
            AddBox("ConcreteWall_WestDiv_N2", new Vector3(-13.0f, H * 0.5f, 4.0f), new Vector3(TW, H, 0.8f), matInnerWall);
            AddBox("ConcreteWall_WestDiv_N1", new Vector3(-13.0f, H * 0.5f, 9.8f), new Vector3(TW, H, 5.6f), matInnerWall);
            AddBox("ConcreteWall_WestDiv_N0", new Vector3(-13.0f, H * 0.5f, 15.6f), new Vector3(TW, H, 0.8f), matInnerWall);

            // East Wing Divider (X = +13.0):
            // Exits: South Wing staggered (-11.1..-8.3), Atrium S (-7.0..-4.4), SE Win (-3.6..-1.0), NE Win (+1.0..+3.6), Atrium N (+4.4..+7.0), North Wing staggered (+8.3..+11.1)
            AddBox("ConcreteWall_EastDiv_S0", new Vector3(13.0f, H * 0.5f, -13.55f), new Vector3(TW, H, 4.9f), matInnerWall);
            AddBox("ConcreteWall_EastDiv_S1", new Vector3(13.0f, H * 0.5f, -7.65f), new Vector3(TW, H, 1.3f), matInnerWall);
            AddBox("ConcreteWall_EastDiv_S2", new Vector3(13.0f, H * 0.5f, -4.0f), new Vector3(TW, H, 0.8f), matInnerWall);
            AddBreachedWindowX("ConcreteWall_EastSEWin", 13.0f, -2.3f, 2.6f, TW, matInnerWall);
            AddBox("ConcreteWall_EastDiv_Center", new Vector3(13.0f, H * 0.5f, 0f), new Vector3(TW, H, 2.0f), matInnerWall);
            AddBreachedWindowX("ConcreteWall_EastNEWin", 13.0f, 2.3f, 2.6f, TW, matInnerWall);
            AddBox("ConcreteWall_EastDiv_N2", new Vector3(13.0f, H * 0.5f, 4.0f), new Vector3(TW, H, 0.8f), matInnerWall);
            AddBox("ConcreteWall_EastDiv_N1", new Vector3(13.0f, H * 0.5f, 7.65f), new Vector3(TW, H, 1.3f), matInnerWall);
            AddBox("ConcreteWall_EastDiv_N0", new Vector3(13.0f, H * 0.5f, 13.55f), new Vector3(TW, H, 4.9f), matInnerWall);

            // Staging Wing Tactical Crates (keeps X = +-18.0 spawn strip completely obstacle-free!)
            AddBox("WoodCrate_AlphaNW_Fwd", new Vector3(-16.1f, 0.58f, 9.8f), new Vector3(0.95f, 1.16f, 2.2f), matCrate);
            AddBox("WoodCrate_AlphaNW_Back", new Vector3(-20.6f, 0.58f, 5.2f), new Vector3(1.2f, 1.16f, 2.2f), matCrate);
            AddBox("WoodCrate_AlphaSW_Fwd", new Vector3(-16.1f, 0.58f, -9.8f), new Vector3(0.95f, 1.16f, 2.2f), matCrate);
            AddBox("WoodCrate_AlphaSW_Back", new Vector3(-20.6f, 0.58f, -5.2f), new Vector3(1.2f, 1.16f, 2.2f), matCrate);

            AddBox("WoodCrate_BravoNE_Fwd", new Vector3(16.1f, 0.58f, 12.8f), new Vector3(0.95f, 1.16f, 2.0f), matCrate);
            AddBox("WoodCrate_BravoNE_Back", new Vector3(20.6f, 0.58f, 5.2f), new Vector3(1.2f, 1.16f, 2.2f), matCrate);
            AddBox("WoodCrate_BravoSE_Fwd", new Vector3(16.1f, 0.58f, -12.8f), new Vector3(0.95f, 1.16f, 2.0f), matCrate);
            AddBox("WoodCrate_BravoSE_Back", new Vector3(20.6f, 0.58f, -5.2f), new Vector3(1.2f, 1.16f, 2.2f), matCrate);

            // ------------------------------------------------------------------
            // B. NORTH FLANKING WING (Z: +7.5..+16, X: -13..+13)
            //    3 connected rooms (NW Office, North Central, NE Office) with
            //    staggered L-doorways (zero spawn-to-spawn snipe tube!) + penetrable drywall/wood.
            // ------------------------------------------------------------------
            // Atrium-North dividing wall (Z = +7.5): NW door (-10.2..-7.6), North-Center breached window (-1.8..+1.8), NE door (+7.6..+10.2)
            AddBox("ConcreteWall_NAtrium_W", new Vector3(-11.6f, H * 0.5f, 7.5f), new Vector3(2.8f, H, TW), matInnerWall);
            AddBox("DrywallWall_NAtrium_W", new Vector3(-6.05f, H * 0.5f, 7.5f), new Vector3(3.1f, H, TD), matDrywall);
            AddBox("ConcreteWall_NAtrium_WinW", new Vector3(-3.15f, H * 0.5f, 7.5f), new Vector3(2.7f, H, TW), matInnerWall);
            AddBreachedWindowZ("ConcreteWall_NorthWin", 0f, 7.5f, 3.6f, TW, matInnerWall);
            AddBox("ConcreteWall_NAtrium_WinE", new Vector3(3.15f, H * 0.5f, 7.5f), new Vector3(2.7f, H, TW), matInnerWall);
            AddBox("DrywallWall_NAtrium_E", new Vector3(6.05f, H * 0.5f, 7.5f), new Vector3(3.1f, H, TD), matDrywall);
            AddBox("ConcreteWall_NAtrium_E", new Vector3(11.6f, H * 0.5f, 7.5f), new Vector3(2.8f, H, TW), matInnerWall);

            // North Wing room divider W (X = -4.5): staggered south doorway (+8.3..+11.1) + concrete jamb + penetrable drywall
            AddBox("ConcreteWall_NWDiv_S", new Vector3(-4.5f, H * 0.5f, 7.9f), new Vector3(TW, H, 0.8f), matInnerWall);
            AddBox("ConcreteWall_NWDiv_JambN", new Vector3(-4.5f, H * 0.5f, 11.8f), new Vector3(TW, H, 1.4f), matInnerWall);
            AddBox("DrywallWall_NWDiv_N", new Vector3(-4.5f, H * 0.5f, 14.25f), new Vector3(TD, H, 3.5f), matDrywall);

            // North Wing room divider E (X = +4.5): staggered north doorway (+12.6..+15.2) + concrete jamb + penetrable drywall
            AddBox("DrywallWall_NEDiv_S", new Vector3(4.5f, H * 0.5f, 9.35f), new Vector3(TD, H, 3.7f), matDrywall);
            AddBox("ConcreteWall_NEDiv_JambS", new Vector3(4.5f, H * 0.5f, 11.9f), new Vector3(TW, H, 1.4f), matInnerWall);
            AddBox("ConcreteWall_NEDiv_N", new Vector3(4.5f, H * 0.5f, 15.6f), new Vector3(TW, H, 0.8f), matInnerWall);

            // North Wing interior penetrable partitions & low crates
            AddBox("WoodPartition_NWOffice", new Vector3(-12.0f, 1.15f, 10.3f), new Vector3(2.0f, 2.3f, TP), matWood);
            AddBox("WoodCrate_NWOffice", new Vector3(-8.1f, 0.58f, 12.6f), new Vector3(1.9f, 1.16f, 0.95f), matCrate);
            AddBox("WoodPartition_NorthCenter", new Vector3(0f, 1.15f, 12.1f), new Vector3(TP, 2.3f, 2.6f), matWood);
            AddBox("WoodCrate_NorthCenterNW", new Vector3(-3.2f, 0.56f, 14.8f), new Vector3(1.3f, 1.12f, 0.9f), matCrate);
            AddBox("WoodCrate_NorthCenterSE", new Vector3(3.2f, 0.56f, 8.7f), new Vector3(1.3f, 1.12f, 0.9f), matCrate);
            AddBox("WoodPartition_NEOffice", new Vector3(8.8f, 1.15f, 15.0f), new Vector3(TP, 2.3f, 2.0f), matWood);
            AddBox("WoodCrate_NEOffice", new Vector3(8.6f, 0.58f, 10.8f), new Vector3(1.9f, 1.16f, 0.95f), matCrate);

            // ------------------------------------------------------------------
            // C. CENTRAL ATRIUM (Z: -7.5..+7.5, X: -13..+13)
            //    West & East Vestibules + Central Courtyard with staggered L-pillars,
            //    low barricade island, penetrable wood cubicles & recessed N/S alcoves.
            // ------------------------------------------------------------------
            // West Vestibule divider (X = -7.2): staggered courtyard archways (+1.9..+4.5 and -4.5..-1.9, 2.6m wide)
            AddBox("ConcreteWall_WestVest_N", new Vector3(-7.2f, H * 0.5f, 6.0f), new Vector3(TW, H, 3.0f), matInnerWall);
            AddBox("ConcreteWall_WestVest_Mid", new Vector3(-7.2f, H * 0.5f, 0f), new Vector3(TW, H, 3.8f), matInnerWall);
            AddBox("ConcreteWall_WestVest_S", new Vector3(-7.2f, H * 0.5f, -6.0f), new Vector3(TW, H, 3.0f), matInnerWall);

            // East Vestibule divider (X = +7.2): mirrored courtyard archways
            AddBox("ConcreteWall_EastVest_N", new Vector3(7.2f, H * 0.5f, 6.0f), new Vector3(TW, H, 3.0f), matInnerWall);
            AddBox("ConcreteWall_EastVest_Mid", new Vector3(7.2f, H * 0.5f, 0f), new Vector3(TW, H, 3.8f), matInnerWall);
            AddBox("ConcreteWall_EastVest_S", new Vector3(7.2f, H * 0.5f, -6.0f), new Vector3(TW, H, 3.0f), matInnerWall);

            // Recessed North & South Courtyard side alcoves (flanking North Window & South-Central Atrium Door)
            AddBox("ConcreteWall_NAlcove_W", new Vector3(-2.1f, H * 0.5f, 6.95f), new Vector3(TW, H, 0.95f), matInnerWall);
            AddBox("ConcreteWall_NAlcove_E", new Vector3(2.1f, H * 0.5f, 6.95f), new Vector3(TW, H, 0.95f), matInnerWall);
            AddBox("ConcreteWall_SAlcove_W", new Vector3(-1.75f, H * 0.5f, -6.95f), new Vector3(TW, H, 0.95f), matInnerWall);
            AddBox("ConcreteWall_SAlcove_E", new Vector3(1.75f, H * 0.5f, -6.95f), new Vector3(TW, H, 0.95f), matInnerWall);

            // Central Courtyard: Low Barricade Island (Z-stepped waist-high concrete + flanking crates)
            AddBox("ConcreteBarricade_CenterCore", new Vector3(0f, 0.58f, 0f), new Vector3(2.2f, 1.16f, 0.70f), matBarricade);
            AddBox("WoodCrate_CenterSW", new Vector3(-0.95f, 0.55f, -0.80f), new Vector3(0.85f, 1.10f, 0.90f), matCrate);
            AddBox("WoodCrate_CenterNE", new Vector3(0.95f, 0.55f, 0.80f), new Vector3(0.85f, 1.10f, 0.90f), matCrate);

            // Central Courtyard: Staggered Concrete L-Pillars (NW & SE quadrants)
            AddBox("ConcretePillar_NW_X", new Vector3(-3.6f, H * 0.5f, 3.85f), new Vector3(1.8f, H, 0.50f), matInnerWall);
            AddBox("ConcretePillar_NW_Z", new Vector3(-4.25f, H * 0.5f, 2.625f), new Vector3(0.50f, H, 1.95f), matInnerWall);
            AddBox("ConcretePillar_SE_X", new Vector3(3.6f, H * 0.5f, -3.85f), new Vector3(1.8f, H, 0.50f), matInnerWall);
            AddBox("ConcretePillar_SE_Z", new Vector3(4.25f, H * 0.5f, -2.625f), new Vector3(0.50f, H, 1.95f), matInnerWall);

            // Central Courtyard: Penetrable Wood Cubicles (SW & NE quadrants, 0.07m thick -> rifle wallbangs!)
            AddBox("WoodPartition_CubicleSW_X", new Vector3(-3.55f, 1.15f, -4.15f), new Vector3(1.9f, 2.3f, TP), matWood);
            AddBox("WoodPartition_CubicleSW_Z", new Vector3(-4.465f, 1.15f, -2.885f), new Vector3(TP, 2.3f, 2.46f), matWood);
            AddBox("WoodPartition_CubicleNE_X", new Vector3(3.55f, 1.15f, 4.15f), new Vector3(1.9f, 2.3f, TP), matWood);
            AddBox("WoodPartition_CubicleNE_Z", new Vector3(4.465f, 1.15f, 2.885f), new Vector3(TP, 2.3f, 2.46f), matWood);

            // ------------------------------------------------------------------
            // D. SOUTH FLANKING WING (Z: -16..-7.5, X: -13..+13)
            //    3 connected rooms: SW Workshop, South Cross-Hallway (diagonal barrier/crates),
            //    SE Warehouse + 3 doors into Central Atrium.
            // ------------------------------------------------------------------
            // Atrium-South dividing wall (Z = -7.5): SW door (-10.2..-7.6), South-Central door (-1.4..+1.4), SE door (+7.6..+10.2)
            AddBox("ConcreteWall_SAtrium_W", new Vector3(-11.6f, H * 0.5f, -7.5f), new Vector3(2.8f, H, TW), matInnerWall);
            AddBox("DrywallWall_SAtrium_W", new Vector3(-6.05f, H * 0.5f, -7.5f), new Vector3(3.1f, H, TD), matDrywall);
            AddBox("ConcreteWall_SAtrium_MidW", new Vector3(-2.95f, H * 0.5f, -7.5f), new Vector3(3.1f, H, TW), matInnerWall);
            AddBox("ConcreteWall_SAtrium_MidE", new Vector3(2.95f, H * 0.5f, -7.5f), new Vector3(3.1f, H, TW), matInnerWall);
            AddBox("DrywallWall_SAtrium_E", new Vector3(6.05f, H * 0.5f, -7.5f), new Vector3(3.1f, H, TD), matDrywall);
            AddBox("ConcreteWall_SAtrium_E", new Vector3(11.6f, H * 0.5f, -7.5f), new Vector3(2.8f, H, TW), matInnerWall);

            // South Wing room divider W (X = -4.5): staggered north doorway (-11.1..-8.3) + concrete jamb + penetrable drywall
            AddBox("DrywallWall_SWDiv_S", new Vector3(-4.5f, H * 0.5f, -14.25f), new Vector3(TD, H, 3.5f), matDrywall);
            AddBox("ConcreteWall_SWDiv_JambS", new Vector3(-4.5f, H * 0.5f, -11.8f), new Vector3(TW, H, 1.4f), matInnerWall);
            AddBox("ConcreteWall_SWDiv_N", new Vector3(-4.5f, H * 0.5f, -7.9f), new Vector3(TW, H, 0.8f), matInnerWall);

            // South Wing room divider E (X = +4.5): staggered south doorway (-15.2..-12.4) + concrete jamb + penetrable drywall
            AddBox("ConcreteWall_SEDiv_S", new Vector3(4.5f, H * 0.5f, -15.6f), new Vector3(TW, H, 0.8f), matInnerWall);
            AddBox("ConcreteWall_SEDiv_JambN", new Vector3(4.5f, H * 0.5f, -11.7f), new Vector3(TW, H, 1.4f), matInnerWall);
            AddBox("DrywallWall_SEDiv_N", new Vector3(4.5f, H * 0.5f, -9.25f), new Vector3(TD, H, 3.5f), matDrywall);

            // South Wing interior cover: SW Workshop, South Cross-Hallway (diagonal barrier + corner crates), SE Warehouse
            AddBox("WoodPartition_SWWorkshop", new Vector3(-12.0f, 1.15f, -10.4f), new Vector3(2.0f, 2.3f, TP), matWood);
            AddBox("WoodCrate_SWWorkshop", new Vector3(-8.2f, 0.58f, -12.8f), new Vector3(2.0f, 1.16f, 0.95f), matCrate);

            AddBox("ConcreteBarricade_SouthDiag", new Vector3(0f, 0.58f, -12.1f), new Vector3(2.8f, 1.16f, 0.65f), matBarricade, withCollider: true, yawDeg: -35f);
            AddBox("WoodCrate_SouthCrossSW", new Vector3(-3.6f, 0.55f, -15.1f), new Vector3(1.0f, 1.10f, 0.9f), matCrate);
            AddBox("WoodCrate_SouthCrossNE", new Vector3(3.6f, 0.55f, -8.4f), new Vector3(1.0f, 1.10f, 0.9f), matCrate);

            AddBox("WoodPartition_SEWarehouse", new Vector3(8.8f, 1.15f, -15.0f), new Vector3(TP, 2.3f, 2.0f), matWood);
            AddBox("WoodCrate_SEWarehouse", new Vector3(9.2f, 0.58f, -11.0f), new Vector3(2.0f, 1.16f, 1.0f), matCrate);

            // Overhead decorative ceiling beams (non-blocking light, gives genuine indoor killhouse feel)
            for (float bx = -18f; bx <= 18.1f; bx += 6f)
            {
                AddBox("CeilingBeam_Z", new Vector3(bx, H + 0.12f, 0f), new Vector3(0.24f, 0.24f, D), matOuterWall, withCollider: false);
            }
            AddBox("CeilingBeam_X_N", new Vector3(0f, H + 0.12f, 7.5f), new Vector3(W, 0.24f, 0.24f), matOuterWall, withCollider: false);
            AddBox("CeilingBeam_X_S", new Vector3(0f, H + 0.12f, -7.5f), new Vector3(W, 0.24f, 0.24f), matOuterWall, withCollider: false);

            // ------------------------------------------------------------------
            // 3. Add 44 Tactical CoverPoints covering doorways, corners, windows,
            //    L-pillars, barricades, cubicles & flanking corridors!
            // ------------------------------------------------------------------
            // West Alpha Wing (6)
            AddCover(new Vector3(-13.85f, 0f, 2.3f), Vector3.right, low: true);     // NW breached window
            AddCover(new Vector3(-13.85f, 0f, -2.3f), Vector3.right, low: true);    // SW breached window
            AddCover(new Vector3(-13.85f, 0f, 11.9f), Vector3.right, low: false);   // NW North-wing exit corner
            AddCover(new Vector3(-13.85f, 0f, -11.7f), Vector3.right, low: false);  // SW South-wing exit corner
            AddCover(new Vector3(-17.25f, 0f, 9.8f), Vector3.right, low: true);     // NW briefing crate
            AddCover(new Vector3(-17.25f, 0f, -9.8f), Vector3.right, low: true);    // SW armory crate

            // East Bravo Wing (6)
            AddCover(new Vector3(13.85f, 0f, 2.3f), Vector3.left, low: true);       // NE breached window
            AddCover(new Vector3(13.85f, 0f, -2.3f), Vector3.left, low: true);      // SE breached window
            AddCover(new Vector3(13.85f, 0f, 11.8f), Vector3.left, low: false);     // NE North-wing exit corner
            AddCover(new Vector3(13.85f, 0f, -11.8f), Vector3.left, low: false);    // SE South-wing exit corner
            AddCover(new Vector3(17.25f, 0f, 12.8f), Vector3.left, low: true);      // NE barracks crate
            AddCover(new Vector3(17.25f, 0f, -12.8f), Vector3.left, low: true);     // SE storage crate

            // West & East Vestibules (8)
            AddCover(new Vector3(-8.05f, 0f, 5.1f), Vector3.right, low: false);     // West Vestibule N wall (Alpha peek East)
            AddCover(new Vector3(-8.05f, 0f, -5.1f), Vector3.right, low: false);    // West Vestibule S wall (Alpha peek East)
            AddCover(new Vector3(-6.35f, 0f, 0.9f), Vector3.left, low: false);      // West Vestibule center baffle N (Bravo push West)
            AddCover(new Vector3(-6.35f, 0f, -0.9f), Vector3.left, low: false);     // West Vestibule center baffle S (Bravo push West)
            AddCover(new Vector3(8.05f, 0f, 5.1f), Vector3.left, low: false);       // East Vestibule N wall (Bravo peek West)
            AddCover(new Vector3(8.05f, 0f, -5.1f), Vector3.left, low: false);      // East Vestibule S wall (Bravo peek West)
            AddCover(new Vector3(6.35f, 0f, 0.9f), Vector3.right, low: false);      // East Vestibule center baffle N (Alpha push East)
            AddCover(new Vector3(6.35f, 0f, -0.9f), Vector3.right, low: false);     // East Vestibule center baffle S (Alpha push East)

            // Central Courtyard: Island, L-Pillars & Wood Cubicles (10)
            AddCover(new Vector3(0.45f, 0f, -1.05f), Vector3.forward, low: true);   // Island core S side (facing North)
            AddCover(new Vector3(-0.45f, 0f, 1.05f), Vector3.back, low: true);      // Island core N side (facing South)
            AddCover(new Vector3(-2.05f, 0f, -0.80f), Vector3.right, low: true);    // Island SW wing (facing East)
            AddCover(new Vector3(2.05f, 0f, 0.80f), Vector3.left, low: true);       // Island NE wing (facing West)
            AddCover(new Vector3(-3.30f, 0f, 2.85f), Vector3.left, low: false);     // NW L-pillar inner pocket (facing West)
            AddCover(new Vector3(-5.20f, 0f, 2.85f), Vector3.right, low: false);    // NW L-pillar outer face (facing East)
            AddCover(new Vector3(3.30f, 0f, -2.85f), Vector3.right, low: false);    // SE L-pillar inner pocket (facing East)
            AddCover(new Vector3(5.20f, 0f, -2.85f), Vector3.left, low: false);     // SE L-pillar outer face (facing West)
            AddCover(new Vector3(-3.65f, 0f, -3.35f), new Vector3(-1f, 0f, -1f).normalized, low: false); // SW wood cubicle
            AddCover(new Vector3(3.65f, 0f, 3.35f), new Vector3(1f, 0f, 1f).normalized, low: false);     // NE wood cubicle

            // North Flanking Wing (7)
            AddCover(new Vector3(-9.75f, 0f, 12.6f), Vector3.right, low: true);     // NW Office desk
            AddCover(new Vector3(-5.35f, 0f, 11.8f), Vector3.right, low: false);    // NW->NorthCenter doorway corner
            AddCover(new Vector3(0f, 0f, 8.35f), Vector3.back, low: true);          // North-Central breached window sill
            AddCover(new Vector3(-0.70f, 0f, 12.1f), Vector3.right, low: false);    // North-Central wood partition W
            AddCover(new Vector3(0.70f, 0f, 12.1f), Vector3.left, low: false);      // North-Central wood partition E
            AddCover(new Vector3(5.35f, 0f, 11.9f), Vector3.left, low: false);      // NE->NorthCenter doorway corner
            AddCover(new Vector3(10.25f, 0f, 10.8f), Vector3.left, low: true);      // NE Office desk

            // South Flanking Wing (7)
            AddCover(new Vector3(-9.90f, 0f, -12.8f), Vector3.right, low: true);    // SW Workshop crate
            AddCover(new Vector3(-5.35f, 0f, -11.8f), Vector3.right, low: false);   // SW->SouthCross doorway corner
            AddCover(new Vector3(-0.62f, 0f, -11.22f), new Vector3(0.574f, 0f, -0.819f).normalized, low: true); // Diagonal barrier NW side
            AddCover(new Vector3(0.62f, 0f, -12.98f), new Vector3(-0.574f, 0f, 0.819f).normalized, low: true);  // Diagonal barrier SE side
            AddCover(new Vector3(-2.15f, 0f, -8.35f), Vector3.forward, low: false); // SouthCross->Atrium doorway corner W
            AddCover(new Vector3(2.15f, 0f, -8.35f), Vector3.forward, low: false);  // SouthCross->Atrium doorway corner E
            AddCover(new Vector3(5.35f, 0f, -11.7f), Vector3.left, low: false);     // SE->SouthCross doorway corner
            AddCover(new Vector3(10.90f, 0f, -11.0f), Vector3.left, low: true);     // SE Warehouse crate

            // Let PhysX register all new BoxColliders cleanly
            Physics.SyncTransforms();
            yield return null;
            if (gen != buildGeneration) yield break;
            yield return null;
            if (gen != buildGeneration) yield break;

            // 4. Bake crisp real-time NavMesh directly over the 44x32m CQB Complex!
            yield return BakeRoomNavMeshRoutine(gen);
            if (gen != buildGeneration) yield break;

            // 5. Point BattleDirector team bases & camera directly into the CQB Complex!
            BattleDirector dir = BattleDirector.Instance;
            if (dir != null)
            {
                if (dir.Teams != null && dir.Teams.Length >= 2)
                {
                    if (dir.Teams[0].Base != null) dir.Teams[0].Base.position = RoomOrigin + new Vector3(-SpawnXOffset, 0.05f, 0f);
                    if (dir.Teams[1].Base != null) dir.Teams[1].Base.position = RoomOrigin + new Vector3(SpawnXOffset, 0.05f, 0f);
                }

                // Clear any old town soldiers so the room starts completely clean & lag-free
                ClearAllSoldiers();
                yield return null;
                if (gen != buildGeneration) yield break;

                if (spawnDefaultSquads)
                {
                    // Spawn an interleaved, wedge-free 7v7 CQB skirmish across West (NW/SW) and East (NE/SE) wings!
                    Vector3 westBase = RoomOrigin + new Vector3(-SpawnXOffset, 0.05f, 0f);
                    Vector3 eastBase = RoomOrigin + new Vector3(SpawnXOffset, 0.05f, 0f);
                    for (int i = 0; i < DefaultSkirmishPerTeam; i++)
                    {
                        bool spawnAFirst = (i & 1) == 0;
                        for (int step = 0; step < 2; step++)
                        {
                            int team = ((step == 0) == spawnAFirst) ? 0 : 1;
                            GetDefaultSpawnSlot(team, i, out Vector3 p, out float yaw, out CombatBrain.Role role, out Vector3 laneObj);
                            if (NavMesh.SamplePosition(p, out NavMeshHit hit, 3f, -1)) p = hit.position;
                            if (NavMesh.SamplePosition(laneObj, out NavMeshHit objHit, 4f, -1)) laneObj = objHit.position;
                            CombatBrain b = dir.Spawn(team, p, role, yaw);
                            if (b != null)
                            {
                                if (dir.RosterOf(team) != null && i < dir.RosterOf(team).Units.Count)
                                    b.RosterIndex = i;
                                b.Objective = laneObj;
                                b.HasObjective = true;
                                b.HomeBase = team == 0 ? westBase : eastBase;
                                b.HasHome = true;
                                b.Attack = true;
                            }
                        }
                    }
                }

                dir.LookFrom(RoomOrigin + new Vector3(0f, 24f, -28f), RoomOrigin + new Vector3(0f, 1.0f, -1.0f));
                dir.Notice?.Invoke("CQB-комплекс 44x32м готов! F — вселиться, Л (K) — арсенал/лечение/спавн, Y — команды пленным");
            }

            TacticalCombatManager.Instance?.RebuildSpatialGrids();
            Plugin.Log?.LogInfo($"[TestRoom] 44x32m CQB Complex built at {RoomOrigin} | NavMeshReady={NavMeshReady} | Covers={CoverPoint.All.Count}");
        }

        private IEnumerator BakeRoomNavMeshRoutine(int gen)
        {
            if (gen != buildGeneration || roomRoot == null) yield break;

            List<NavMeshBuildMarkup> markups = new List<NavMeshBuildMarkup>();
            List<NavMeshBuildSource> sources = new List<NavMeshBuildSource>(160);
            Bounds worldBounds = new Bounds(RoomOrigin + new Vector3(0f, 2f, 0f), new Vector3(54f, 10f, 42f));

            NavMeshBuilder.CollectSources(worldBounds, 1 << 0, NavMeshCollectGeometry.PhysicsColliders, 0, markups, sources);

            NavMeshBuildSettings settings = NavMesh.GetSettingsByID(0);
            settings.agentRadius = 0.36f;
            settings.agentHeight = 1.8f;
            settings.agentClimb = 0.16f;
            settings.agentSlope = 35f;
            settings.minRegionArea = 0.5f;

            roomNavData = new NavMeshData(0);
            roomNavInstance = NavMesh.AddNavMeshData(roomNavData, Vector3.zero, Quaternion.identity);

            AsyncOperation op = NavMeshBuilder.UpdateNavMeshDataAsync(roomNavData, settings, sources, worldBounds);
            float waited = 0f;
            while (op != null && !op.isDone && waited < 4f)
            {
                waited += Time.unscaledDeltaTime;
                yield return null;
                if (gen != buildGeneration || roomRoot == null) yield break;
            }

            if (op != null && !op.isDone)
            {
                Plugin.Log?.LogWarning($"[TestRoom] Runtime NavMesh bake timed out after {waited:0.00}s (sources={sources.Count})");
            }

            bool centerOk = NavMesh.SamplePosition(RoomOrigin + new Vector3(0f, 0.2f, 2.2f), out _, 3f, -1);
            bool westOk = NavMesh.SamplePosition(RoomOrigin + new Vector3(-SpawnXOffset, 0.2f, 5.7f), out NavMeshHit westHit, 3f, -1);
            bool eastOk = NavMesh.SamplePosition(RoomOrigin + new Vector3(SpawnXOffset, 0.2f, 5.7f), out NavMeshHit eastHit, 3f, -1);
            bool northOk = NavMesh.SamplePosition(RoomOrigin + new Vector3(-1.8f, 0.2f, 12.0f), out _, 3f, -1);
            bool southOk = NavMesh.SamplePosition(RoomOrigin + new Vector3(-1.8f, 0.2f, -10.5f), out _, 3f, -1);

            bool pathComplete = false;
            if (westOk && eastOk)
            {
                NavMeshPath testPath = new NavMeshPath();
                pathComplete = NavMesh.CalculatePath(westHit.position, eastHit.position, -1, testPath)
                    && testPath.status == NavMeshPathStatus.PathComplete;
            }

            NavMeshReady = centerOk && westOk && eastOk && northOk && southOk && pathComplete;
            Plugin.Log?.LogInfo($"[TestRoom] Runtime NavMesh baked: sources={sources.Count}, ready={NavMeshReady} (C={centerOk}, W={westOk}, E={eastOk}, N={northOk}, S={southOk}, PathWE={pathComplete})");
        }

        private static void ClearAllSoldiers()
        {
            ReconstructionDemo demo = ReconstructionDemo.Instance;
            if (demo != null && demo.Targets != null)
            {
                var copy = new List<ArenaTarget>(demo.Targets);
                for (int i = 0; i < copy.Count; i++)
                {
                    ArenaTarget t = copy[i];
                    if (t == null) continue;
                    if (t.Brain != null) CombatBrain.All.Remove(t.Brain);
                    demo.Unregister(t);
                    Destroy(t.gameObject);
                }
            }
            if (CombatBrain.All.Count > 0)
            {
                var remaining = new List<CombatBrain>(CombatBrain.All);
                for (int i = 0; i < remaining.Count; i++)
                {
                    if (remaining[i] != null) Destroy(remaining[i].gameObject);
                }
            }
            CombatBrain.All.Clear();

            CarriedRifle[] looseGuns = FindObjectsByType<CarriedRifle>(FindObjectsSortMode.None);
            for (int i = 0; i < looseGuns.Length; i++)
            {
                if (looseGuns[i] != null && looseGuns[i].Owner == null)
                {
                    Destroy(looseGuns[i].gameObject);
                }
            }
            Ballistics.Instance?.Clear();
            ShotEffects.Instance?.Clear();
        }

        private GameObject AddBox(string name, Vector3 localPos, Vector3 size, Material mat, bool withCollider = true, float yawDeg = 0f)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.layer = 0; // Default layer -> bullets, physics ragdolls, blood drops, and NavMesh all hit it cleanly!
            go.transform.SetParent(roomRoot.transform, false);
            go.transform.localPosition = localPos;
            if (yawDeg != 0f) go.transform.localRotation = Quaternion.Euler(0f, yawDeg, 0f);
            go.transform.localScale = size;

            Renderer r = go.GetComponent<Renderer>();
            if (r != null && mat != null)
            {
                r.sharedMaterial = mat;
            }

            if (!withCollider)
            {
                Collider c = go.GetComponent<Collider>();
                if (c != null) Destroy(c);
            }
            return go;
        }

        private void AddBreachedWindowX(string prefix, float x, float zCenter, float width, float thickness, Material mat)
        {
            AddBox(prefix + "_Sill", new Vector3(x, 0.52f, zCenter), new Vector3(thickness, 1.04f, width), mat);
            AddBox(prefix + "_Top", new Vector3(x, 3.15f, zCenter), new Vector3(thickness, 1.30f, width), mat);
        }

        private void AddBreachedWindowZ(string prefix, float xCenter, float z, float width, float thickness, Material mat)
        {
            AddBox(prefix + "_Sill", new Vector3(xCenter, 0.52f, z), new Vector3(width, 1.04f, thickness), mat);
            AddBox(prefix + "_Top", new Vector3(xCenter, 3.15f, z), new Vector3(width, 1.30f, thickness), mat);
        }

        private void AddCover(Vector3 localPos, Vector3 facing, bool low)
        {
            GameObject go = new GameObject("RoomCover");
            go.transform.SetParent(roomRoot.transform, false);
            go.transform.localPosition = localPos;
            go.transform.rotation = Quaternion.LookRotation(facing, Vector3.up);
            CoverPoint cp = go.AddComponent<CoverPoint>();
            cp.Low = low;
            cp.Arc = 70f;
        }
    }

    /// <summary>
    /// Redirects SceneFlow.ToBattle("TestRoom") / LoadingScreen.Load("TestRoom") to CombatZone + TestRoomBuilder.
    /// </summary>
    public static class MapPatches
    {
        [HarmonyPatch(typeof(SceneFlow), nameof(SceneFlow.ToBattle))]
        private static class Patch_SceneFlow_ToBattle
        {
            private static void Prefix(ref string scene)
            {
                if (scene == TestRoomBuilder.MapSceneId)
                {
                    TestRoomBuilder.PendingTestRoom = true;
                    scene = "CombatZone";
                }
                else
                {
                    TestRoomBuilder.PendingTestRoom = false;
                }
            }
        }

        [HarmonyPatch(typeof(LoadingScreen), nameof(LoadingScreen.Load))]
        private static class Patch_LoadingScreen_Load
        {
            private static void Prefix(ref string scene)
            {
                if (scene == TestRoomBuilder.MapSceneId)
                {
                    TestRoomBuilder.PendingTestRoom = true;
                    scene = "CombatZone";
                }
                else if (scene != "CombatZone")
                {
                    TestRoomBuilder.PendingTestRoom = false;
                }
            }
        }
    }
}
