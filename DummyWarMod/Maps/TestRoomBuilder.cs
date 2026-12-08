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
    /// Procedural lightweight CQB House / Test Room map ("Комната CQB (Тест)"):
    /// - Clean untextured matte primitives (maximum FPS, minimal RAM, zero visual clutter)
    /// - West room (Alpha), Central hall with concrete & penetrable wood/drywall cover,
    ///   North flanking corridor, East room (Bravo), doorways & windows for grenades/CQB
    /// - Real runtime-baked NavMesh via NavMeshBuilder.UpdateNavMeshDataAsync + CoverPoints
    /// - Registered directly into SceneFlow.Maps AND launchable in 1 click from F8 / Л (K) menus!
    /// </summary>
    public sealed class TestRoomBuilder : MonoBehaviour
    {
        public static TestRoomBuilder Instance { get; private set; }

        public const string MapSceneId = "TestRoom";
        public static readonly Vector3 RoomOrigin = new Vector3(0f, 80f, 0f);

        public static bool PendingTestRoom;
        public static bool IsTestRoomActive { get; private set; }
        public static bool NavMeshReady { get; private set; }

        private static bool mapsRegistered;
        private GameObject roomRoot;
        private NavMeshData roomNavData;
        private NavMeshDataInstance roomNavInstance;

        private Material matFloor;
        private Material matOuterWall;
        private Material matInnerWall;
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
                    "Компактный тестовый дом без сложных текстур: комнаты, коридор, окна, бетонные и простреливаемые стены, укрытия и чистый NavMesh для тестов ИИ, пленных, ранений и оружия."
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
            if (Instance == this) Instance = null;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            CleanupRoom();
            IsTestRoomActive = false;
            NavMeshReady = false;

            if (PendingTestRoom && scene.name == "CombatZone")
            {
                PendingTestRoom = false;
                StartCoroutine(BuildRoomRoutine(spawnDefaultSquads: !DummyWarMod.TestLab.TestLabConfig.AutoRunEnabled));
            }
            else if (scene.name != "CombatZone")
            {
                PendingTestRoom = false;
            }
        }

        public IEnumerator BuildRoomForTestLab()
        {
            CleanupRoom();
            yield return BuildRoomRoutine(spawnDefaultSquads: false);
        }

        private void CleanupRoom()
        {
            if (roomNavInstance.valid)
            {
                roomNavInstance.Remove();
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

        private void EnsureMaterials()
        {
            Shader std = Shader.Find("Standard");
            if (std == null) std = Shader.Find("Diffuse");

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
            if (matWood == null) matWood = Make("TestRoom_WoodPartition", new Color(0.56f, 0.40f, 0.26f), 0.10f);
            if (matDrywall == null) matDrywall = Make("TestRoom_DrywallPartition", new Color(0.83f, 0.81f, 0.76f), 0.05f);
            if (matCrate == null) matCrate = Make("TestRoom_WoodCrate", new Color(0.45f, 0.36f, 0.25f), 0.12f);
            if (matAccentAlpha == null) matAccentAlpha = Make("TestRoom_AlphaMarker", new Color(0.22f, 0.48f, 0.82f), 0.10f);
            if (matAccentBravo == null) matAccentBravo = Make("TestRoom_BravoMarker", new Color(0.80f, 0.26f, 0.24f), 0.10f);
        }

        private IEnumerator BuildRoomRoutine(bool spawnDefaultSquads)
        {
            IsTestRoomActive = true;
            NavMeshReady = false;

            // Let scene Initialize its BattleDirector first
            yield return null;
            yield return null;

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

            // 2. Build clean 26m x 20m CQB Killhouse geometry at RoomOrigin (0, 80, 0)
            roomRoot = new GameObject("DummyWarMod_CQBTestRoom");
            roomRoot.transform.position = RoomOrigin;

            const float W = 26f;   // X: -13 .. +13
            const float D = 20f;   // Z: -10 .. +10
            const float H = 3.8f;  // Wall height
            const float T = 0.45f; // Outer wall thickness

            // Solid Floor (top face at y = 80.0)
            AddBox("ConcreteFloor", new Vector3(0f, -0.35f, 0f), new Vector3(W + 2f, 0.7f, D + 2f), matFloor);

            // Outer Perimeter Concrete Walls (unpenetrable)
            AddBox("ConcreteWall_North", new Vector3(0f, H * 0.5f, D * 0.5f + T * 0.5f), new Vector3(W + T * 2f, H, T), matOuterWall);
            AddBox("ConcreteWall_South", new Vector3(0f, H * 0.5f, -D * 0.5f - T * 0.5f), new Vector3(W + T * 2f, H, T), matOuterWall);
            AddBox("ConcreteWall_West", new Vector3(-W * 0.5f - T * 0.5f, H * 0.5f, 0f), new Vector3(T, H, D), matOuterWall);
            AddBox("ConcreteWall_East", new Vector3(W * 0.5f + T * 0.5f, H * 0.5f, 0f), new Vector3(T, H, D), matOuterWall);

            // Subtle floor team stripes in spawn rooms
            AddBox("FloorStripe_Alpha", new Vector3(-11.2f, 0.01f, 0f), new Vector3(0.4f, 0.02f, 14f), matAccentAlpha, withCollider: false);
            AddBox("FloorStripe_Bravo", new Vector3(11.2f, 0.01f, 0f), new Vector3(0.4f, 0.02f, 14f), matAccentBravo, withCollider: false);

            // West Room Divider (x = -5.5): two wide 2.6m doors (z = -5.2, z = +5.2) + central window (z = -1.6..+1.6)
            AddBox("ConcreteWall_WestDiv_S", new Vector3(-5.5f, H * 0.5f, -8.25f), new Vector3(0.32f, H, 3.5f), matInnerWall);
            AddBox("ConcreteWall_WestDiv_MidS", new Vector3(-5.5f, H * 0.5f, -2.75f), new Vector3(0.32f, H, 2.3f), matInnerWall);
            // Window sill + lintel
            AddBox("ConcreteWall_WestWin_Sill", new Vector3(-5.5f, 0.52f, 0f), new Vector3(0.32f, 1.04f, 3.2f), matInnerWall);
            AddBox("ConcreteWall_WestWin_Top", new Vector3(-5.5f, 3.15f, 0f), new Vector3(0.32f, 1.3f, 3.2f), matInnerWall);
            AddBox("ConcreteWall_WestDiv_MidN", new Vector3(-5.5f, H * 0.5f, 2.75f), new Vector3(0.32f, H, 2.3f), matInnerWall);
            AddBox("ConcreteWall_WestDiv_N", new Vector3(-5.5f, H * 0.5f, 8.25f), new Vector3(0.32f, H, 3.5f), matInnerWall);

            // East Room Divider (x = +5.5): mirrored doors & window
            AddBox("ConcreteWall_EastDiv_S", new Vector3(5.5f, H * 0.5f, -8.25f), new Vector3(0.32f, H, 3.5f), matInnerWall);
            AddBox("ConcreteWall_EastDiv_MidS", new Vector3(5.5f, H * 0.5f, -2.75f), new Vector3(0.32f, H, 2.3f), matInnerWall);
            AddBox("ConcreteWall_EastWin_Sill", new Vector3(5.5f, 0.52f, 0f), new Vector3(0.32f, 1.04f, 3.2f), matInnerWall);
            AddBox("ConcreteWall_EastWin_Top", new Vector3(5.5f, 3.15f, 0f), new Vector3(0.32f, 1.3f, 3.2f), matInnerWall);
            AddBox("ConcreteWall_EastDiv_MidN", new Vector3(5.5f, H * 0.5f, 2.75f), new Vector3(0.32f, H, 2.3f), matInnerWall);
            AddBox("ConcreteWall_EastDiv_N", new Vector3(5.5f, H * 0.5f, 8.25f), new Vector3(0.32f, H, 3.5f), matInnerWall);

            // North Flanking Corridor Divider (z = +4.4) with wide central doorway (x = -1.3..+1.3)
            AddBox("DrywallWall_Corridor_W", new Vector3(-3.35f, H * 0.5f, 4.4f), new Vector3(4.0f, H, 0.12f), matDrywall);
            AddBox("DrywallWall_Corridor_E", new Vector3(3.35f, H * 0.5f, 4.4f), new Vector3(4.0f, H, 0.12f), matDrywall);

            // Central Hall Tactical Cover:
            // 1) Central concrete pillar (hard cover)
            AddBox("ConcretePillar_Center", new Vector3(0f, H * 0.5f, -2.5f), new Vector3(1.4f, H, 1.4f), matInnerWall);
            // 2) Penetrable wooden partitions (0.07m thick -> rifle rounds shoot straight through with splinters!)
            AddBox("WoodPartition_W", new Vector3(-2.6f, 1.15f, -5.8f), new Vector3(0.07f, 2.3f, 2.6f), matWood);
            AddBox("WoodPartition_E", new Vector3(2.6f, 1.15f, -5.8f), new Vector3(0.07f, 2.3f, 2.6f), matWood);
            // 3) Low waist-high crates / tables for crouching cover in hall & rooms
            AddBox("WoodCrate_CenterN", new Vector3(0f, 0.58f, 1.4f), new Vector3(2.2f, 1.16f, 0.9f), matCrate);
            AddBox("WoodCrate_West1", new Vector3(-8.5f, 0.58f, -2.6f), new Vector3(1.1f, 1.16f, 2.0f), matCrate);
            AddBox("WoodCrate_West2", new Vector3(-8.5f, 0.58f, 3.2f), new Vector3(1.1f, 1.16f, 2.0f), matCrate);
            AddBox("WoodCrate_East1", new Vector3(8.5f, 0.58f, -2.6f), new Vector3(1.1f, 1.16f, 2.0f), matCrate);
            AddBox("WoodCrate_East2", new Vector3(8.5f, 0.58f, 3.2f), new Vector3(1.1f, 1.16f, 2.0f), matCrate);
            AddBox("WoodCrate_Corridor", new Vector3(0f, 0.55f, 7.2f), new Vector3(1.6f, 1.1f, 0.9f), matCrate);

            // Overhead decorative ceiling beams (non-blocking light, gives genuine indoor house feel)
            for (float bx = -10f; bx <= 10.1f; bx += 5f)
            {
                AddBox("CeilingBeam", new Vector3(bx, H + 0.12f, 0f), new Vector3(0.24f, 0.24f, D), matOuterWall, withCollider: false);
            }

            // 3. Add Tactical CoverPoints inside the house facing the combat lanes!
            AddCover(new Vector3(-6.4f, 0f, 0f), Vector3.right, low: true);      // West window cover
            AddCover(new Vector3(-6.4f, 0f, -3.2f), Vector3.right, low: false);  // West south doorway corner
            AddCover(new Vector3(-6.4f, 0f, 3.2f), Vector3.right, low: false);   // West north doorway corner
            AddCover(new Vector3(-9.5f, 0f, -2.6f), Vector3.right, low: true);   // West crate S
            AddCover(new Vector3(-9.5f, 0f, 3.2f), Vector3.right, low: true);    // West crate N

            AddCover(new Vector3(6.4f, 0f, 0f), Vector3.left, low: true);        // East window cover
            AddCover(new Vector3(6.4f, 0f, -3.2f), Vector3.left, low: false);    // East south doorway corner
            AddCover(new Vector3(6.4f, 0f, 3.2f), Vector3.left, low: false);     // East north doorway corner
            AddCover(new Vector3(9.5f, 0f, -2.6f), Vector3.left, low: true);     // East crate S
            AddCover(new Vector3(9.5f, 0f, 3.2f), Vector3.left, low: true);      // East crate N

            AddCover(new Vector3(-1.35f, 0f, -2.5f), Vector3.right, low: false); // Pillar W side
            AddCover(new Vector3(1.35f, 0f, -2.5f), Vector3.left, low: false);   // Pillar E side
            AddCover(new Vector3(0f, 0f, 0.45f), Vector3.forward, low: true);    // Center crate S side
            AddCover(new Vector3(0f, 0f, 2.35f), Vector3.back, low: true);       // Center crate N side
            AddCover(new Vector3(-1.4f, 0f, 7.2f), Vector3.right, low: true);    // Corridor W cover
            AddCover(new Vector3(1.4f, 0f, 7.2f), Vector3.left, low: true);      // Corridor E cover

            // Let PhysX register all new BoxColliders cleanly
            Physics.SyncTransforms();
            yield return null;
            yield return null;

            // 4. Bake crisp real-time NavMesh directly over the CQB House!
            yield return BakeRoomNavMeshRoutine();

            // 5. Point BattleDirector team bases & camera directly into the CQB House!
            BattleDirector dir = BattleDirector.Instance;
            if (dir != null)
            {
                if (dir.Teams != null && dir.Teams.Length >= 2)
                {
                    if (dir.Teams[0].Base != null) dir.Teams[0].Base.position = RoomOrigin + new Vector3(-10.2f, 0.05f, 0f);
                    if (dir.Teams[1].Base != null) dir.Teams[1].Base.position = RoomOrigin + new Vector3(10.2f, 0.05f, 0f);
                }

                // Clear any old town soldiers so the room starts completely clean & lag-free
                ClearAllSoldiers();
                yield return null;

                if (spawnDefaultSquads)
                {
                    // Spawn a tidy 5v5 CQB skirmish ready for testing!
                    for (int i = 0; i < 5; i++)
                    {
                        float zOff = (i - 2) * 2.2f;
                        Vector3 pA = RoomOrigin + new Vector3(-10.2f, 0.05f, zOff);
                        Vector3 pB = RoomOrigin + new Vector3(10.2f, 0.05f, zOff);
                        if (NavMesh.SamplePosition(pA, out NavMeshHit ha, 3f, -1)) pA = ha.position;
                        if (NavMesh.SamplePosition(pB, out NavMeshHit hb, 3f, -1)) pB = hb.position;
                        dir.Spawn(0, pA, i == 4 ? CombatBrain.Role.Medic : CombatBrain.Role.Rifleman, 90f);
                        dir.Spawn(1, pB, i == 4 ? CombatBrain.Role.Medic : CombatBrain.Role.Rifleman, -90f);
                    }
                }

                dir.LookFrom(RoomOrigin + new Vector3(0f, 15.5f, -18.5f), RoomOrigin + new Vector3(0f, 1.0f, -1.0f));
                dir.Notice?.Invoke("Комната CQB (Тест) готова! F — вселиться, Л (K) — арсенал/лечение/спавн, Y — команды пленным");
            }

            TacticalCombatManager.Instance?.RebuildSpatialGrids();
            Plugin.Log?.LogInfo($"[TestRoom] CQB House built at {RoomOrigin} | NavMeshReady={NavMeshReady} | Covers={CoverPoint.All.Count}");
        }

        private IEnumerator BakeRoomNavMeshRoutine()
        {
            List<NavMeshBuildMarkup> markups = new List<NavMeshBuildMarkup>();
            List<NavMeshBuildSource> sources = new List<NavMeshBuildSource>(64);
            Bounds worldBounds = new Bounds(RoomOrigin + new Vector3(0f, 2f, 0f), new Vector3(32f, 10f, 26f));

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
            }

            NavMeshReady = NavMesh.SamplePosition(RoomOrigin + new Vector3(0f, 0.2f, 0f), out _, 3f, -1);
            Plugin.Log?.LogInfo($"[TestRoom] Runtime NavMesh baked: sources={sources.Count}, ready={NavMeshReady}");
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
            CombatBrain.All.Clear();
        }

        private GameObject AddBox(string name, Vector3 localPos, Vector3 size, Material mat, bool withCollider = true)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.layer = 0; // Default layer -> bullets, physics ragdolls, blood drops, and NavMesh all hit it cleanly!
            go.transform.SetParent(roomRoot.transform, false);
            go.transform.localPosition = localPos;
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
            }
        }
    }
}
