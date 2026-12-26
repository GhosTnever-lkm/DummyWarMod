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
    public enum PendingArenaKind
    {
        None = 0,
        CqbRoom = 1,
        TrenchRedoubt = 2,
        AssaultHouse = 3,
        HighwayCheckpoint = 4,
        UrbanCrossroads = 5,
        WarehouseDepot = 6,
        WarfaceNeon = 7,
        BattlefieldArena = 8,
        MirageCs2 = 9,
        Labyrinth = 10
    }

    /// <summary>
    /// Procedural lightweight matte arenas on CombatZone (y=80, town hidden for max FPS):
    /// 1. "Комната CQB (Тест)" (44x32m Multi-Room CQB Killhouse)
    /// 2. "Окопный редут (Тест)" (56x36m Full-Profile 2.08m Trench Redoubt)
    /// 3. "2-этажный особняк" (54x40m Assault/Defense 2-Story House)
    /// 4. "Блокпост на шоссе" (64x36m Highway Checkpoint, Pillbox & Depot)
    /// 5. "Городской перекрёсток" (62x44m 4 City Blocks & 2-Story NE HQ)
    /// 6. "Склад / Промзона" (58x40m Industrial Hangar, Catwalk & 3 Sectors)
    /// </summary>
    public sealed partial class TestRoomBuilder : MonoBehaviour
    {
        public static TestRoomBuilder Instance { get; private set; }

        public const string MapSceneId = "TestRoom";
        public const string TrenchMapSceneId = "TrenchRedoubt";
        public const float MapWidth = 44f;       // X: -22 .. +22
        public const float MapDepth = 32f;       // Z: -16 .. +16
        public const float WallHeight = 3.8f;
        public const float SpawnXOffset = 18.0f; // West Alpha: -18, East Bravo: +18
        public const int DefaultSkirmishPerTeam = 7;

        public const float TrenchMapWidth = 56f;       // X: -28 .. +28
        public const float TrenchMapDepth = 36f;       // Z: -18 .. +18
        public const float TrenchSpawnXOffset = 22.5f; // West Alpha: -22.5, East Bravo: +22.5
        public const int TrenchDefaultSkirmishPerTeam = 10;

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

        private static readonly Vector3[] TrenchAlphaSpawnLocalOffsets =
        {
            new Vector3(-22.8f, 0.05f, 16.3f),   // 0: Commander -> North Flanking Trench
            new Vector3(-22.5f, 0.05f, 10.5f),   // 1: Rifleman  -> North Comm Trench
            new Vector3(-22.5f, 0.05f, 6.2f),    // 2: Gunner    -> North Frontline Firing Step
            new Vector3(-22.5f, 0.05f, 2.4f),    // 3: Rifleman  -> Central North Push
            new Vector3(-22.5f, 0.05f, 0.0f),    // 4: Sniper    -> Central Ramp / Hill Redoubt
            new Vector3(-22.5f, 0.05f, -2.4f),   // 5: Rifleman  -> Central South Push
            new Vector3(-22.5f, 0.05f, -6.2f),   // 6: Rifleman  -> South Frontline Firing Step
            new Vector3(-22.5f, 0.05f, -10.5f),  // 7: Rifleman  -> South Comm Trench
            new Vector3(-22.8f, 0.05f, -16.3f),  // 8: Rifleman  -> South Flanking Trench
            new Vector3(-24.2f, 0.05f, -4.2f)    // 9: Medic     -> Rear Trench Support
        };

        private static readonly Vector3[] TrenchAlphaLaneObjectiveOffsets =
        {
            new Vector3(8.0f, 0.05f, 16.3f),
            new Vector3(4.0f, 0.05f, 10.5f),
            new Vector3(-2.0f, 1.50f, 3.0f),
            new Vector3(0.0f, 1.50f, 1.5f),
            new Vector3(-1.4f, 1.50f, 0.0f),
            new Vector3(0.0f, 1.50f, -1.5f),
            new Vector3(-2.0f, 1.50f, -3.0f),
            new Vector3(4.0f, 0.05f, -10.5f),
            new Vector3(8.0f, 0.05f, -16.3f),
            new Vector3(-14.4f, 0.05f, -2.5f)
        };

        public static void GetTrenchSpawnSlot(
            int team,
            int index,
            out Vector3 worldPos,
            out float yawDeg,
            out CombatBrain.Role role,
            out Vector3 laneObjective)
        {
            int idx = index % TrenchAlphaSpawnLocalOffsets.Length;
            if (idx < 0) idx += TrenchAlphaSpawnLocalOffsets.Length;

            Vector3 localPos = TrenchAlphaSpawnLocalOffsets[idx];
            Vector3 localObj = TrenchAlphaLaneObjectiveOffsets[idx];
            if (team == 1)
            {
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
                : (idx == 9 ? CombatBrain.Role.Medic
                : (idx == 2 ? CombatBrain.Role.Gunner
                : (idx == 4 ? CombatBrain.Role.Sniper : CombatBrain.Role.Rifleman)));
        }

        public static PendingArenaKind PendingArena { get; set; } = PendingArenaKind.None;
        public static bool SuppressNextDefaultSquads { get; set; }
        public static event Action<PendingArenaKind> OnArenaReady;
        public static bool PendingTestRoom
        {
            get => PendingArena == PendingArenaKind.CqbRoom;
            set => PendingArena = value ? PendingArenaKind.CqbRoom : PendingArenaKind.None;
        }
        public static PendingArenaKind ActiveArenaKind { get; private set; } = PendingArenaKind.None;
        public static bool IsTestRoomActive { get; private set; }
        public static bool NavMeshReady { get; private set; }
        public Transform RoomRootTransform => roomRoot != null ? roomRoot.transform : null;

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
        private Material matTrenchEarth;
        private Material matTrenchBerm;
        private Material matSandbag;
        private Material matDarkWood;
        private readonly List<Light> arenaLights = new List<Light>(4);
        private readonly List<Collider> navIgnoredColliders = new List<Collider>(8);
        private ExternalMapLoader.LoadedMapInfo activeExternalMap;

        private static readonly Color DayFloorColor = new Color(0.42f, 0.44f, 0.47f);
        private static readonly Color DayOuterWallColor = new Color(0.64f, 0.67f, 0.70f);
        private static readonly Color DayInnerWallColor = new Color(0.73f, 0.71f, 0.66f);
        private static readonly Color DayBarricadeColor = new Color(0.54f, 0.56f, 0.59f);
        private static readonly Color DayWoodColor = new Color(0.56f, 0.40f, 0.26f);
        private static readonly Color DayDrywallColor = new Color(0.83f, 0.81f, 0.76f);
        private static readonly Color DayCrateColor = new Color(0.45f, 0.36f, 0.25f);
        private static readonly Color DayTrenchEarthColor = new Color(0.30f, 0.25f, 0.19f);
        private static readonly Color DayTrenchBermColor = new Color(0.34f, 0.37f, 0.24f);
        private static readonly Color DaySandbagColor = new Color(0.60f, 0.54f, 0.41f);
        private static readonly Color DayDarkWoodColor = new Color(0.31f, 0.22f, 0.14f);

        public static void RegisterInSceneFlowMaps()
        {
            if (mapsRegistered) return;
            try
            {
                FieldInfo fi = AccessTools.Field(typeof(SceneFlow), "Maps");
                if (fi == null) return;
                var existing = fi.GetValue(null) as (string Scene, string Name, string Blurb)[];
                if (existing == null) return;

                var existingSet = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < existing.Length; i++) existingSet.Add(existing[i].Scene);

                var customEntries = new (string Scene, string Name, string Blurb)[]
                {
                    (
                        LabyrinthSceneId,
                        "Лабиринт",
                        "Лабиринт 60x36 м, который строится заново при каждом запуске. Маршруты зеркальны для обеих сторон, часть стен простреливается, в центре открытая площадь."
                    ),
                    (
                        MapSceneId,
                        "Комната CQB (Тест)",
                        "Тактический CQB-комплекс 44x32 м без тяжёлых текстур (макс. FPS): 13 связанных комнат, пробитые окна, простреливаемые стены и чистый NavMesh."
                    ),
                    (
                        TrenchMapSceneId,
                        "Окопный редут (Тест)",
                        "Окопная арена 56x36 м полного профиля (2.08 м): глубокие траншеи с настилами, перекрытые блиндажные бойницы, центральный холм 1.45 м и 66 укрытий."
                    ),
                    (
                        AssaultHouseSceneId,
                        "2-этажный особняк",
                        "Укреплённый двухэтажный дом 54x40 м с двором, простреливаемыми комнатами, двумя пологими лестницами на 2-й этаж и командным штабом (для штурма и обороны дома)."
                    ),
                    (
                        HighwayCheckpointSceneId,
                        "Блокпост на шоссе",
                        "Дорожный блокпост 64x36 м: шоссе со змейкой бетонных блоков и грузовиками, караулка, пулемётный ДОТ, смотровая вышка и южный контейнерный двор (отлично для ночных рейдов)."
                    ),
                    (
                        UrbanCrossroadsSceneId,
                        "Городской перекрёсток",
                        "Городской квартал 62x44 м: пересечение двух проспектов, центральные баррикады и 4 угловых здания, включая 2-этажный штаб с балконом для снайперов и охоты на HVT."
                    ),
                    (
                        WarehouseDepotSceneId,
                        "Склад / Промзона",
                        "Промышленный комплекс 58x40 м: большой ангар с 6 воротами, ряды контейнеров и стеллажей, северная эстакада 1.4 м и 3 сектора для диверсий и встречного боя."
                    ),
                    (
                        WarfaceNeonSceneId,
                        "Warface: Неон (PvP/PvE)",
                        "Динамичная CQB-арена Warface 60x37 м с многоуровневыми проходами, тактическими укрытиями и высоким FPS. Оптимизирована для ближнего боя и штурма."
                    ),
                    (
                        BattlefieldArenaSceneId,
                        "Арена Battlefield (Voxel)",
                        "Укреплённая арена 69x47 м с детализированным воксельным ландшафтом, башнями и позициями для позиционной перестрелки и фланговых обходов."
                    ),
                    (
                        MirageCs2SceneId,
                        "Mirage (CS2)",
                        "Классическая тактическая карта Mirage из CS2 в масштабе 1:1 (песчаная архитектура, мид, плэнты A/B, прострелы и автоматическая сетка укрытий + NavMesh)."
                    )
                };

                var list = new List<(string Scene, string Name, string Blurb)>(existing.Length + customEntries.Length);
                list.AddRange(existing);
                int added = 0;
                for (int i = 0; i < customEntries.Length; i++)
                {
                    if (existingSet.Add(customEntries[i].Scene))
                    {
                        list.Add(customEntries[i]);
                        added++;
                    }
                }
                if (added > 0)
                {
                    fi.SetValue(null, list.ToArray());
                }
                mapsRegistered = true;
                Plugin.Log?.LogInfo($"[TestRoom] Registered {customEntries.Length} custom tactical maps in SceneFlow.Maps (added={added})!");
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[TestRoom] Could not register map in SceneFlow.Maps: {ex.Message}");
            }
        }

        public static void LaunchTestRoom()
        {
            PendingArena = PendingArenaKind.CqbRoom;
            SceneFlow.ToBattle(MapSceneId);
        }

        public static void LaunchTrenchRedoubt()
        {
            PendingArena = PendingArenaKind.TrenchRedoubt;
            SceneFlow.ToBattle(TrenchMapSceneId);
        }

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;
            ModConfig.OnOptimizationChanged += ApplyArenaLighting;
        }

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        private static bool IsFinite(Vector3 v) => IsFinite(v.x) && IsFinite(v.y) && IsFinite(v.z);

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            ModConfig.OnOptimizationChanged -= ApplyArenaLighting;
            CleanupRoom();
            DestroyMaterials();
            if (Instance == this)
            {
                ExternalMapLoader.ClearCaches();
                Instance = null;
            }
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            CleanupRoom();

            if (PendingArena != PendingArenaKind.None && scene.name == "CombatZone")
            {
                PendingArenaKind kind = PendingArena;
                PendingArena = PendingArenaKind.None;
                bool suppress = SuppressNextDefaultSquads;
                SuppressNextDefaultSquads = false;
                bool spawnDefault = !suppress && !DummyWarMod.TestLab.TestLabConfig.AutoRunEnabled;
                StartCoroutine(BuildArenaRoutine(kind, spawnDefaultSquads: spawnDefault));
            }
            else if (scene.name != "CombatZone" && scene.name.IndexOf("Load", StringComparison.OrdinalIgnoreCase) < 0)
            {
                PendingArena = PendingArenaKind.None;
                SuppressNextDefaultSquads = false;
            }
        }

        public IEnumerator BuildRoomForTestLab()
        {
            CleanupRoom();
            yield return BuildArenaRoutine(PendingArenaKind.CqbRoom, spawnDefaultSquads: false);
        }

        public IEnumerator BuildTrenchRoomForTestLab()
        {
            CleanupRoom();
            yield return BuildArenaRoutine(PendingArenaKind.TrenchRedoubt, spawnDefaultSquads: false);
        }

        public void CleanupRoomForTestLab()
        {
            CleanupRoom();
        }

        private void CleanupRoom()
        {
            buildGeneration++;
            ActiveArenaKind = PendingArenaKind.None;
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
            if (activeExternalMap != null)
            {
                ExternalMapLoader.Dispose(activeExternalMap);
                activeExternalMap = null;
            }
            arenaLights.Clear();
            navIgnoredColliders.Clear();
            contactAoMatrices.Clear();
            contactAoBucket?.Clear();
            DestroyWorldUvMeshes();
        }

        public void RefreshWeatherAndLighting()
        {
            if (matFloor != null) ApplyArenaLighting();
        }

        public void WarmupMaterialsStep()
        {
            if (DummyWarMod.TestLab.TestLabConfig.IsHeadless || Application.isBatchMode) return;
            EnsureMaterials();
        }

        private void LateUpdate()
        {
            if (!IsTestRoomActive || DummyWarMod.TestLab.TestLabConfig.IsHeadless || contactAoBucket == null || contactAoMatrices.Count == 0)
                return;
            if (ModConfig.EnablePbrArenaMaterials != null && !ModConfig.EnablePbrArenaMaterials.Value)
                return;
            contactAoBucket.BeginFrame();
            Color col = Color.white;
            for (int i = 0; i < contactAoMatrices.Count; i++)
            {
                contactAoBucket.Submit(contactAoMatrices[i], col);
            }
            contactAoBucket.Render();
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
            DestroyMaterial(ref matTrenchEarth);
            DestroyMaterial(ref matTrenchBerm);
            DestroyMaterial(ref matSandbag);
            DestroyMaterial(ref matDarkWood);
            DestroyExtraMissionMaterials();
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
                Material m = new Material(std) { name = name, color = c, enableInstancing = true, hideFlags = HideFlags.HideAndDontSave };
                if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", gloss);
                if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metal);
                return m;
            }

            if (matFloor == null) matFloor = Make("TestRoom_ConcreteFloor", DayFloorColor, 0.12f);
            if (matOuterWall == null) matOuterWall = Make("TestRoom_ConcreteOuter", DayOuterWallColor, 0.06f);
            if (matInnerWall == null) matInnerWall = Make("TestRoom_ConcreteInner", DayInnerWallColor, 0.06f);
            if (matBarricade == null) matBarricade = Make("TestRoom_ConcreteBarricade", DayBarricadeColor, 0.08f);
            if (matWood == null) matWood = Make("TestRoom_WoodPartition", DayWoodColor, 0.10f);
            if (matDrywall == null) matDrywall = Make("TestRoom_DrywallPartition", DayDrywallColor, 0.05f);
            if (matCrate == null) matCrate = Make("TestRoom_WoodCrate", DayCrateColor, 0.12f);
            if (matAccentAlpha == null) matAccentAlpha = Make("TestRoom_AlphaMarker", new Color(0.22f, 0.48f, 0.82f), 0.10f);
            if (matAccentBravo == null) matAccentBravo = Make("TestRoom_BravoMarker", new Color(0.80f, 0.26f, 0.24f), 0.10f);
            if (matTrenchEarth == null) matTrenchEarth = Make("TestRoom_TrenchEarth", DayTrenchEarthColor, 0.05f);
            if (matTrenchBerm == null) matTrenchBerm = Make("TestRoom_TrenchBerm", DayTrenchBermColor, 0.04f);
            if (matSandbag == null) matSandbag = Make("TestRoom_Sandbag", DaySandbagColor, 0.05f);
            if (matDarkWood == null) matDarkWood = Make("TestRoom_TrenchTimber", DayDarkWoodColor, 0.08f);
            EnsureExtraMissionMaterials(std);
        }

        private void ApplyArenaLighting()
        {
            int mode = ModConfig.LightingMode != null ? Mathf.Clamp(ModConfig.LightingMode.Value, 0, 2) : 0;
            float scale = mode == 2 ? 0.78f : (mode == 1 ? 0.90f : 1.0f);

            static void ScaleMat(Material mat, Color baseCol, float s)
            {
                if (mat != null) mat.color = new Color(baseCol.r * s, baseCol.g * s, baseCol.b * s, 1f);
            }

            ScaleMat(matFloor, DayFloorColor, scale);
            ScaleMat(matOuterWall, DayOuterWallColor, scale);
            ScaleMat(matInnerWall, DayInnerWallColor, scale);
            ScaleMat(matBarricade, DayBarricadeColor, scale);
            ScaleMat(matWood, DayWoodColor, scale);
            ScaleMat(matDrywall, DayDrywallColor, scale);
            ScaleMat(matCrate, DayCrateColor, scale);
            ScaleMat(matTrenchEarth, DayTrenchEarthColor, scale);
            ScaleMat(matTrenchBerm, DayTrenchBermColor, scale);
            ScaleMat(matSandbag, DaySandbagColor, scale);
            ScaleMat(matDarkWood, DayDarkWoodColor, scale);
            ApplyExtraMissionLighting(scale);

            bool wantLights = IsTestRoomActive
                && roomRoot != null
                && mode > 0
                && !DummyWarMod.TestLab.TestLabConfig.IsHeadless
                && (ModConfig.DisableDynamicLights == null || !ModConfig.DisableDynamicLights.Value);

            if (!wantLights)
            {
                for (int i = 0; i < arenaLights.Count; i++)
                {
                    if (arenaLights[i] != null) arenaLights[i].enabled = false;
                }
                return;
            }

            if (arenaLights.Count == 0)
            {
                Vector3[] offsets = GetArenaLightOffsets(ActiveArenaKind);
                if (offsets != null)
                {
                    for (int i = 0; i < offsets.Length; i++)
                    {
                        if (!IsFinite(offsets[i])) continue;
                        var go = new GameObject("TestRoom_ArenaLight_" + i);
                        go.transform.SetParent(roomRoot.transform, false);
                        go.transform.localPosition = offsets[i];
                        Light l = go.AddComponent<Light>();
                        l.type = LightType.Point;
                        l.shadows = LightShadows.None;
                        arenaLights.Add(l);
                    }
                }
            }

            Color lightCol = mode == 2 ? new Color(1.00f, 0.80f, 0.52f) : new Color(1.00f, 0.86f, 0.66f);
            float range = ActiveArenaKind == PendingArenaKind.TrenchRedoubt ? 22f : 18f;
            float intensity = mode == 2 ? 1.55f : 0.90f;
            for (int i = 0; i < arenaLights.Count; i++)
            {
                Light l = arenaLights[i];
                if (l == null) continue;
                l.color = lightCol;
                l.range = range;
                l.intensity = intensity;
                l.enabled = true;
            }
        }

        private IEnumerator BuildArenaRoutine(PendingArenaKind kind, bool spawnDefaultSquads)
        {
            int gen = ++buildGeneration;
            ActiveArenaKind = kind;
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

            // Hide distant town renderers below y = 35 to keep GPU/CPU ultra-light inside the procedural arena!
            MeshRenderer[] allRends = FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None);
            for (int i = 0; i < allRends.Length; i++)
            {
                MeshRenderer mr = allRends[i];
                if (mr == null || mr.transform.position.y >= 35f) continue;
                if (mr.GetComponentInParent<ArenaTarget>() != null) continue;
                if (mr.GetComponentInParent<Vehicle>() != null) continue;
                mr.enabled = false;
            }

            switch (kind)
            {
                case PendingArenaKind.TrenchRedoubt:
                    BuildTrenchRedoubtGeometry();
                    break;
                case PendingArenaKind.AssaultHouse:
                    BuildAssaultHouseGeometry();
                    break;
                case PendingArenaKind.HighwayCheckpoint:
                    BuildHighwayCheckpointGeometry();
                    break;
                case PendingArenaKind.UrbanCrossroads:
                    BuildUrbanCrossroadsGeometry();
                    break;
                case PendingArenaKind.WarehouseDepot:
                    BuildWarehouseDepotGeometry();
                    break;
                case PendingArenaKind.Labyrinth:
                    BuildLabyrinthGeometry();
                    break;
                case PendingArenaKind.WarfaceNeon:
                case PendingArenaKind.BattlefieldArena:
                case PendingArenaKind.MirageCs2:
                    BuildExternalArenaGeometry(kind);
                    break;
                default:
                    BuildCqbKillhouseGeometry();
                    break;
            }

            // Let PhysX register all new BoxColliders cleanly
            Physics.SyncTransforms();
            yield return null;
            if (gen != buildGeneration) yield break;
            yield return null;
            if (gen != buildGeneration) yield break;

            // 4. Bake crisp real-time NavMesh directly over the procedural arena!
            yield return BakeRoomNavMeshRoutine(gen, kind);
            if (gen != buildGeneration) yield break;

            if (!IsExternalArena(kind) && roomRoot != null)
            {
                int propSeed = kind == PendingArenaKind.Labyrinth ? LastLabyrinthSeed : 100 + (int)kind;
                LoosePropSystem.Scatter(roomRoot.transform, RoomOrigin, GetArenaNavBounds(kind), GetArenaSpawnX(kind), propSeed, matCrate, matContainerRed, matContainerBlue);
            }

            // For imported external 3D maps, auto-generate tactical CoverPoints on the baked NavMesh!
            if (activeExternalMap != null && roomRoot != null)
            {
                int cov = ExternalMapLoader.GenerateTacticalCovers(roomRoot.transform, RoomOrigin, activeExternalMap.LocalBounds, maxCovers: 48);
                Plugin.Log?.LogInfo($"[TestRoom] Auto-generated {cov} tactical CoverPoints for '{kind}'");
            }

            // 5. Point BattleDirector team bases & camera directly into the arena!
            float spawnX = GetArenaSpawnX(kind);
            BattleDirector dir = BattleDirector.Instance;
            if (dir != null)
            {
                if (dir.Teams != null && dir.Teams.Length >= 2)
                {
                    if (dir.Teams[0].Base != null) dir.Teams[0].Base.position = RoomOrigin + new Vector3(-spawnX, 0.05f, 0f);
                    if (dir.Teams[1].Base != null) dir.Teams[1].Base.position = RoomOrigin + new Vector3(spawnX, 0.05f, 0f);
                }

                // Relocate BattleDirector Prisons & cached prisonPoint[] into the y=80 staging wings so AI POW escorts stay on the arena NavMesh!
                Vector3 westPrison = RoomOrigin + new Vector3(-(spawnX + 1.5f), 0.05f, 0f);
                Vector3 eastPrison = RoomOrigin + new Vector3(spawnX + 1.5f, 0.05f, 0f);
                if (NavMesh.SamplePosition(westPrison, out NavMeshHit wpHit, 3f, -1)) westPrison = wpHit.position;
                if (NavMesh.SamplePosition(eastPrison, out NavMeshHit epHit, 3f, -1)) eastPrison = epHit.position;
                if (dir.Prisons != null && dir.Prisons.Length >= 2)
                {
                    if (dir.Prisons[0] != null) dir.Prisons[0].position = westPrison;
                    if (dir.Prisons[1] != null) dir.Prisons[1].position = eastPrison;
                }
                if (TacticalReflectionCache.DirectorPrisonPointRef != null)
                {
                    Vector3[] pp = TacticalReflectionCache.DirectorPrisonPointRef(dir);
                    if (pp != null && pp.Length >= 2)
                    {
                        pp[0] = westPrison;
                        pp[1] = eastPrison;
                    }
                }

                // Clear any old town soldiers so the room starts completely clean & lag-free
                ClearAllSoldiers();
                yield return null;
                if (gen != buildGeneration) yield break;

                if (spawnDefaultSquads)
                {
                    Vector3 westBase = RoomOrigin + new Vector3(-spawnX, 0.05f, 0f);
                    Vector3 eastBase = RoomOrigin + new Vector3(spawnX, 0.05f, 0f);
                    int perTeam = kind == PendingArenaKind.TrenchRedoubt ? TrenchDefaultSkirmishPerTeam
                        : (kind == PendingArenaKind.CqbRoom ? DefaultSkirmishPerTeam : 8);
                    int spawnBatch = DummyWarMod.Simulation.FrameWarmupModel.ComputeSpawnBatchSize(
                        perTeam * 2,
                        ModConfig.RagdollSolverPreset != null ? ModConfig.RagdollSolverPreset.Value : 1,
                        DummyWarMod.TestLab.TestLabConfig.IsHeadless);
                    int spawnedInFrame = 0;

                    for (int i = 0; i < perTeam; i++)
                    {
                        bool spawnAFirst = (i & 1) == 0;
                        for (int step = 0; step < 2; step++)
                        {
                            int team = ((step == 0) == spawnAFirst) ? 0 : 1;
                            Vector3 p, laneObj;
                            float yaw;
                            CombatBrain.Role role;
                            if (kind == PendingArenaKind.TrenchRedoubt)
                                GetTrenchSpawnSlot(team, i, out p, out yaw, out role, out laneObj);
                            else if (kind == PendingArenaKind.CqbRoom)
                                GetDefaultSpawnSlot(team, i, out p, out yaw, out role, out laneObj);
                            else
                                GetExtraArenaSkirmishSpawn(kind, team, i, out p, out yaw, out role, out laneObj);

                            if (NavMesh.SamplePosition(p, out NavMeshHit hit, IsExternalArena(kind) ? 14f : 3f, -1)) p = hit.position;
                            if (NavMesh.SamplePosition(laneObj, out NavMeshHit objHit, IsExternalArena(kind) ? 16f : 4f, -1)) laneObj = objHit.position;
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
                            spawnedInFrame++;
                            if (spawnedInFrame >= spawnBatch)
                            {
                                spawnedInFrame = 0;
                                yield return null;
                                if (gen != buildGeneration) yield break;
                            }
                        }
                    }
                    Optimization.FrameWarmupSystem.Instance?.TriggerWarmup(perTeam * 2);
                }

                if (spawnDefaultSquads)
                {
                    if (kind == PendingArenaKind.TrenchRedoubt)
                    {
                        dir.LookFrom(RoomOrigin + new Vector3(0f, 26f, -32f), RoomOrigin + new Vector3(0f, 1.0f, -1.0f));
                        dir.Notice?.Invoke($"Окопный редут 56x36м готов! F — вселиться, {ModConfig.WorkbenchKey.Value} — арсенал, {ModConfig.MenuKey.Value} — миссии/меню");
                    }
                    else if (kind == PendingArenaKind.CqbRoom)
                    {
                        dir.LookFrom(RoomOrigin + new Vector3(0f, 24f, -28f), RoomOrigin + new Vector3(0f, 1.0f, -1.0f));
                        dir.Notice?.Invoke($"CQB-комплекс 44x32м готов! F — вселиться, {ModConfig.WorkbenchKey.Value} — арсенал, {ModConfig.MenuKey.Value} — миссии/меню");
                    }
                    else if (kind == PendingArenaKind.Labyrinth)
                    {
                        dir.LookFrom(RoomOrigin + new Vector3(0f, 34f, -26f), RoomOrigin + new Vector3(0f, 0f, -1f));
                        dir.Notice?.Invoke($"Лабиринт №{LastLabyrinthSeed} готов! F: вселиться, {ModConfig.WorkbenchKey.Value}: арсенал, {ModConfig.MenuKey.Value}: меню");
                    }
                    else
                    {
                        dir.LookFrom(RoomOrigin + new Vector3(0f, 28f, -34f), RoomOrigin + new Vector3(0f, 1.4f, 0f));
                        dir.Notice?.Invoke($"Арена «{kind}» готова! F — вселиться, {ModConfig.WorkbenchKey.Value} — арсенал, {ModConfig.MenuKey.Value} — миссии/меню");
                    }
                }
            }

            TacticalCombatManager.Instance?.RebuildSpatialGrids();
            ApplyArenaLighting();
            Plugin.Log?.LogInfo($"[TestRoom] Arena '{kind}' built at {RoomOrigin} | NavMeshReady={NavMeshReady} | Covers={CoverPoint.All.Count}");
            OnArenaReady?.Invoke(kind);
        }

        private void BuildCqbKillhouseGeometry()
        {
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
        }

        /// <summary>
        /// Full-profile 56x36m Mirrored Trench Redoubt ("Окопный редут"):
        /// - Authentic full-depth 2.08m earth+timber trench walls (fully conceals standing 1.88m soldiers)
        /// - 1.24m sandbag firing bays with 2.08m traverses & covered 2.24m overhead log bunker embrasures
        /// - Wide >= 3.4m communication & flanking trenches with wooden duckboards + 1.45m central hill redoubt (19.9 deg ramps)
        /// - Lightweight untextured matte primitives for max FPS on Intel UHD + ~48 CoverPoints
        /// </summary>
        private void BuildTrenchRedoubtGeometry()
        {
            roomRoot = new GameObject("DummyWarMod_TrenchRedoubt");
            roomRoot.transform.position = RoomOrigin;

            const float W = TrenchMapWidth;  // 56m (X: -28 .. +28)
            const float D = TrenchMapDepth;  // 36m (Z: -18 .. +18)
            const float H = 4.6f;            // Tall earthen outer valley perimeter
            const float T = 0.55f;           // Perimeter thickness
            const float TrenchWallH = 2.08f; // Full-profile trench depth (above 1.88m standing helmet!)
            const float ParapetH = 1.24f;    // Chest/waist firing parapet (100% crouch cover, clean stand fire over top)
            const float BunkerClearH = 2.24f;// Overhead timber roof clearance (above 1.88m soldier & 1.80m NavMesh agent)
            const float RoofThick = 0.34f;   // Log + earth bunker roof thickness
            const float PlateauH = 1.45f;    // Elevated central redoubt hill height

            // Solid continuous damp earth floor (top at y = 0 local / 80 world)
            AddBox("TrenchFloor", new Vector3(0f, -0.35f, 0f), new Vector3(W + 2f, 0.7f, D + 2f), matTrenchEarth);

            // Outer Earthen Perimeter Hills / Berms
            AddBox("PerimeterWall_North", new Vector3(0f, H * 0.5f, D * 0.5f + T * 0.5f), new Vector3(W + T * 2f, H, T), matTrenchBerm);
            AddBox("PerimeterWall_South", new Vector3(0f, H * 0.5f, -D * 0.5f - T * 0.5f), new Vector3(W + T * 2f, H, T), matTrenchBerm);
            AddBox("PerimeterWall_West", new Vector3(-W * 0.5f - T * 0.5f, H * 0.5f, 0f), new Vector3(T, H, D), matTrenchBerm);
            AddBox("PerimeterWall_East", new Vector3(W * 0.5f + T * 0.5f, H * 0.5f, 0f), new Vector3(T, H, D), matTrenchBerm);
            // Lower timber skirt along North/South flanking trench outer walls (visual trench depth)
            AddBox("PerimeterTimber_North", new Vector3(0f, TrenchWallH * 0.5f, D * 0.5f - 0.04f), new Vector3(W, TrenchWallH, 0.08f), matDarkWood, withCollider: false);
            AddBox("PerimeterTimber_South", new Vector3(0f, TrenchWallH * 0.5f, -D * 0.5f + 0.04f), new Vector3(W, TrenchWallH, 0.08f), matDarkWood, withCollider: false);

            // Subtle spawn markers at X = +-25.0
            AddBox("FloorStripe_Alpha", new Vector3(-25.0f, 0.01f, 0f), new Vector3(0.45f, 0.02f, 28f), matAccentAlpha, withCollider: false);
            AddBox("FloorStripe_Bravo", new Vector3(25.0f, 0.01f, 0f), new Vector3(0.45f, 0.02f, 28f), matAccentBravo, withCollider: false);

            // Staging yard supply crates & rear corner earth berms (keeps X = +-22.5..+-24.2 spawn strip clear)
            AddBox("WoodCrate_AlphaStageN", new Vector3(-25.6f, 0.62f, 7.2f), new Vector3(1.1f, 1.24f, 2.2f), matCrate);
            AddBox("WoodCrate_AlphaStageS", new Vector3(-25.6f, 0.62f, -7.2f), new Vector3(1.1f, 1.24f, 2.2f), matCrate);
            AddBox("WoodCrate_BravoStageN", new Vector3(25.6f, 0.62f, 7.2f), new Vector3(1.1f, 1.24f, 2.2f), matCrate);
            AddBox("WoodCrate_BravoStageS", new Vector3(25.6f, 0.62f, -7.2f), new Vector3(1.1f, 1.24f, 2.2f), matCrate);
            AddBox("RearStagingBerm_NW", new Vector3(-26.8f, TrenchWallH * 0.5f, 13.0f), new Vector3(2.2f, TrenchWallH, 4.2f), matTrenchBerm);
            AddBox("RearStagingBerm_SW", new Vector3(-26.8f, TrenchWallH * 0.5f, -13.0f), new Vector3(2.2f, TrenchWallH, 4.2f), matTrenchBerm);
            AddBox("RearStagingBerm_NE", new Vector3(26.8f, TrenchWallH * 0.5f, 13.0f), new Vector3(2.2f, TrenchWallH, 4.2f), matTrenchBerm);
            AddBox("RearStagingBerm_SE", new Vector3(26.8f, TrenchWallH * 0.5f, -13.0f), new Vector3(2.2f, TrenchWallH, 4.2f), matTrenchBerm);

            // ------------------------------------------------------------------
            // A. MIRRORED FULL-PROFILE TRENCH COMPLEXES (West Alpha: X=-20.2..-11.2, East Bravo: +11.2..+20.2)
            //    - 2.08m full-depth rear earth banks + timber revetment + wooden duckboard flooring
            //    - Front firing trench: 2.08m corner traverses + 1.24m sandbag firing bays + 2.24m covered bunker roofs
            //    - 3 wide 3.4m deep communication trenches at Z = -10.5, 0.0, +10.5
            // ------------------------------------------------------------------
            float[] bankCentersZ = { -13.4f, -5.25f, 5.25f, 13.4f };
            float[] bankLengthsZ = { 2.4f, 7.1f, 7.1f, 2.4f };
            for (int side = -1; side <= 1; side += 2)
            {
                string tag = side < 0 ? "Alpha" : "Bravo";
                float rearBankX = side * 18.2f;     // X: +-16.2 .. +-20.2 (4.0m thick full-depth earth wall)
                float revetInX = side * 16.15f;     // Inner trench timber wall
                float revetOutX = side * 20.25f;    // Outer staging timber wall
                float parapetX = side * 11.9f;      // X: +-11.2 .. +-12.6 (1.4m breastwork & traverses)
                float parapetInX = side * 12.64f;   // Inner firing-bay timber face
                Vector3 faceOut = new Vector3(-side, 0f, 0f);
                Vector3 faceIn = new Vector3(side, 0f, 0f);

                // Continuous wooden duckboard walkway along the 3.6m main trench floor (no collider -> zero tripping)
                AddBox($"TrenchDuckboard_{tag}", new Vector3(side * 14.4f, 0.015f, 0f), new Vector3(2.3f, 0.03f, 34.4f), matDarkWood, withCollider: false);

                for (int bi = 0; bi < bankCentersZ.Length; bi++)
                {
                    float zc = bankCentersZ[bi];
                    float lz = bankLengthsZ[bi];

                    // Full-depth 2.08m rear earth bank + timber shoring on inner/outer faces + top log lip
                    AddBox($"EarthBank_{tag}_{bi}", new Vector3(rearBankX, TrenchWallH * 0.5f, zc), new Vector3(4.0f, TrenchWallH, lz), matTrenchBerm);
                    AddBox($"TimberRevetIn_{tag}_{bi}", new Vector3(revetInX, TrenchWallH * 0.5f, zc), new Vector3(0.10f, TrenchWallH + 0.02f, lz), matDarkWood, withCollider: false);
                    AddBox($"TimberRevetOut_{tag}_{bi}", new Vector3(revetOutX, TrenchWallH * 0.5f, zc), new Vector3(0.10f, TrenchWallH + 0.02f, lz), matDarkWood, withCollider: false);
                    AddBox($"TimberCap_{tag}_{bi}", new Vector3(side * 16.25f, TrenchWallH + 0.05f, zc), new Vector3(0.32f, 0.10f, lz + 0.06f), matWood, withCollider: false);

                    if (lz > 4f)
                    {
                        // Wide frontline trench bay (lz = 7.1m):
                        // - Two 2.08m full-height end traverses (1.35m each) protecting communication trench exits
                        // - Center 4.40m sandbag firing parapet (1.24m tall) with timber revetment inside
                        // - Overhead timber + earth bunker roof at y = 2.24m..2.58m creating a fortified embrasure!
                        const float travLen = 1.35f;
                        float bayLen = lz - travLen * 2f; // 4.40m firing bay
                        float travOff = (bayLen + travLen) * 0.5f; // 2.875m

                        AddBox($"FrontTraverse_{tag}_{bi}_S", new Vector3(parapetX, TrenchWallH * 0.5f, zc - travOff), new Vector3(1.42f, TrenchWallH, travLen), matTrenchBerm);
                        AddBox($"FrontTraverse_{tag}_{bi}_N", new Vector3(parapetX, TrenchWallH * 0.5f, zc + travOff), new Vector3(1.42f, TrenchWallH, travLen), matTrenchBerm);
                        AddBox($"SandbagParapet_{tag}_{bi}", new Vector3(parapetX, ParapetH * 0.5f, zc), new Vector3(1.40f, ParapetH, bayLen), matSandbag);
                        AddBox($"ParapetTimber_{tag}_{bi}", new Vector3(parapetInX, ParapetH * 0.5f, zc), new Vector3(0.08f, ParapetH, bayLen), matDarkWood, withCollider: false);

                        // Overhead covered firing bunker roof spanning from front wall (+-11.2) to rear bank (+-16.2)
                        float roofY = BunkerClearH + RoofThick * 0.5f;
                        GameObject dugoutRoof = AddBox($"DugoutRoof_{tag}_{bi}", new Vector3(side * 13.7f, roofY, zc), new Vector3(5.0f, RoofThick, 3.8f), matDarkWood);
                        if (dugoutRoof != null)
                        {
                            Collider roofCol = dugoutRoof.GetComponent<Collider>();
                            if (roofCol != null) navIgnoredColliders.Add(roofCol);
                        }
                        AddBox($"DugoutRoofEarth_{tag}_{bi}", new Vector3(side * 13.7f, BunkerClearH + RoofThick + 0.11f, zc), new Vector3(4.6f, 0.22f, 3.5f), matTrenchBerm, withCollider: false);
                        // Corner timber support posts framing the embrasure (visual, inset into traverses)
                        AddBox($"BunkerPost_{tag}_{bi}_S", new Vector3(side * 12.55f, BunkerClearH * 0.5f, zc - 1.95f), new Vector3(0.18f, BunkerClearH, 0.18f), matWood, withCollider: false);
                        AddBox($"BunkerPost_{tag}_{bi}_N", new Vector3(side * 12.55f, BunkerClearH * 0.5f, zc + 1.95f), new Vector3(0.18f, BunkerClearH, 0.18f), matWood, withCollider: false);

                        // Firing-bay covers (low: true behind 1.24m parapet) + high-cover traverses & rear bank
                        AddCover(new Vector3(side * 13.25f, 0f, zc), faceOut, low: true);
                        AddCover(new Vector3(side * 13.25f, 0f, zc - 1.45f), faceOut, low: true);
                        AddCover(new Vector3(side * 13.25f, 0f, zc + 1.45f), faceOut, low: true);
                        AddCover(new Vector3(side * 13.25f, 0f, zc - travOff), faceOut, low: false);
                        AddCover(new Vector3(side * 13.25f, 0f, zc + travOff), faceOut, low: false);
                        AddCover(new Vector3(side * 20.95f, 0f, zc), faceOut, low: false);
                    }
                    else
                    {
                        // Outer corner bastion (lz = 2.4m at Z = +-13.4):
                        // 1.45m sandbag firing parapet + 0.95m full-height 2.08m corner pillar guarding flank trench entry
                        float dirOuter = zc > 0f ? 1f : -1f;
                        AddBox($"SandbagParapet_{tag}_{bi}", new Vector3(parapetX, ParapetH * 0.5f, zc - dirOuter * 0.475f), new Vector3(1.40f, ParapetH, 1.45f), matSandbag);
                        AddBox($"CornerBastion_{tag}_{bi}", new Vector3(parapetX, TrenchWallH * 0.5f, zc + dirOuter * 0.725f), new Vector3(1.42f, TrenchWallH, 0.95f), matTrenchBerm);
                        AddCover(new Vector3(side * 13.25f, 0f, zc - dirOuter * 0.35f), faceOut, low: true);
                        AddCover(new Vector3(side * 16.95f, 0f, zc + dirOuter * 1.85f), faceOut, low: false);
                    }
                }

                // Exit jamb covers at the 3 deep communication trenches (Z = +-10.5, 0), clear of FrontTraverse colliders
                AddCover(new Vector3(side * 11.9f, 0f, 1.15f), faceOut, low: false);
                AddCover(new Vector3(side * 11.9f, 0f, -1.15f), faceOut, low: false);
                AddCover(new Vector3(side * 11.9f, 0f, 9.35f), faceOut, low: false);
                AddCover(new Vector3(side * 11.9f, 0f, -9.35f), faceOut, low: false);
                AddCover(new Vector3(side * 10.65f, 0f, 4.8f), faceIn, low: true);   // Reverse-side cover for attackers
                AddCover(new Vector3(side * 10.65f, 0f, -4.8f), faceIn, low: true);
            }

            // ------------------------------------------------------------------
            // B. CENTRAL ELEVATED HILL REDOUBT (Plateau X: -4.0..+4.0, Z: -4.8..+4.8, top y = 1.45m)
            //    4 monotonic 19.9 deg ramps (run = 4.00m, rise = 1.45m, width = 3.40m) with zero seams!
            // ------------------------------------------------------------------
            AddBox("CentralRedoubt_Plateau", new Vector3(0f, PlateauH * 0.5f, 0f), new Vector3(8.0f, PlateauH, 9.6f), matTrenchBerm);
            // Timber retaining logs lining the sides of the hill plateau (visual)
            AddBox("PlateauTimber_W", new Vector3(-4.04f, PlateauH * 0.5f, 3.3f), new Vector3(0.08f, PlateauH, 3.0f), matDarkWood, withCollider: false);
            AddBox("PlateauTimber_WS", new Vector3(-4.04f, PlateauH * 0.5f, -3.3f), new Vector3(0.08f, PlateauH, 3.0f), matDarkWood, withCollider: false);
            AddBox("PlateauTimber_E", new Vector3(4.04f, PlateauH * 0.5f, 3.3f), new Vector3(0.08f, PlateauH, 3.0f), matDarkWood, withCollider: false);
            AddBox("PlateauTimber_ES", new Vector3(4.04f, PlateauH * 0.5f, -3.3f), new Vector3(0.08f, PlateauH, 3.0f), matDarkWood, withCollider: false);

            AddRamp("RedoubtRamp_West", new Vector3(-8.0f, 0f, 0f), new Vector3(-4.0f, PlateauH, 0f), 3.4f, 0.36f, matTrenchEarth);
            AddRamp("RedoubtRamp_East", new Vector3(8.0f, 0f, 0f), new Vector3(4.0f, PlateauH, 0f), 3.4f, 0.36f, matTrenchEarth);
            AddRamp("RedoubtRamp_North", new Vector3(0f, 0f, 8.8f), new Vector3(0f, PlateauH, 4.8f), 3.4f, 0.36f, matTrenchEarth);
            AddRamp("RedoubtRamp_South", new Vector3(0f, 0f, -8.8f), new Vector3(0f, PlateauH, -4.8f), 3.4f, 0.36f, matTrenchEarth);

            // Fortified corner bastions (2.05m tall), 1.24m sandbag L-parapets & central bunker crate on plateau (y = 1.45m)
            float pTop = PlateauH;
            const float BastionH = 2.05f;
            AddBox("RedoubtBastion_NW", new Vector3(-3.60f, pTop + BastionH * 0.5f, 4.30f), new Vector3(0.80f, BastionH, 0.80f), matTrenchBerm);
            AddBox("RedoubtBastion_NE", new Vector3(3.60f, pTop + BastionH * 0.5f, 4.30f), new Vector3(0.80f, BastionH, 0.80f), matTrenchBerm);
            AddBox("RedoubtBastion_SW", new Vector3(-3.60f, pTop + BastionH * 0.5f, -4.30f), new Vector3(0.80f, BastionH, 0.80f), matTrenchBerm);
            AddBox("RedoubtBastion_SE", new Vector3(3.60f, pTop + BastionH * 0.5f, -4.30f), new Vector3(0.80f, BastionH, 0.80f), matTrenchBerm);

            AddBox("RedoubtParapet_NW_X", new Vector3(-2.60f, pTop + ParapetH * 0.5f, 4.30f), new Vector3(1.40f, ParapetH, 0.65f), matSandbag);
            AddBox("RedoubtParapet_NW_Z", new Vector3(-3.60f, pTop + ParapetH * 0.5f, 3.05f), new Vector3(0.65f, ParapetH, 1.70f), matSandbag);
            AddBox("RedoubtParapet_NE_X", new Vector3(2.60f, pTop + ParapetH * 0.5f, 4.30f), new Vector3(1.40f, ParapetH, 0.65f), matSandbag);
            AddBox("RedoubtParapet_NE_Z", new Vector3(3.60f, pTop + ParapetH * 0.5f, 3.05f), new Vector3(0.65f, ParapetH, 1.70f), matSandbag);
            AddBox("RedoubtParapet_SW_X", new Vector3(-2.60f, pTop + ParapetH * 0.5f, -4.30f), new Vector3(1.40f, ParapetH, 0.65f), matSandbag);
            AddBox("RedoubtParapet_SW_Z", new Vector3(-3.60f, pTop + ParapetH * 0.5f, -3.05f), new Vector3(0.65f, ParapetH, 1.70f), matSandbag);
            AddBox("RedoubtParapet_SE_X", new Vector3(2.60f, pTop + ParapetH * 0.5f, -4.30f), new Vector3(1.40f, ParapetH, 0.65f), matSandbag);
            AddBox("RedoubtParapet_SE_Z", new Vector3(3.60f, pTop + ParapetH * 0.5f, -3.05f), new Vector3(0.65f, ParapetH, 1.70f), matSandbag);
            AddBox("RedoubtCenter_Crate", new Vector3(0f, pTop + ParapetH * 0.5f, 0f), new Vector3(1.3f, ParapetH, 1.3f), matCrate);

            // Plateau elevated CoverPoints (y = 1.45m)
            AddCover(new Vector3(-2.75f, pTop, 2.85f), Vector3.left, low: true);
            AddCover(new Vector3(-2.75f, pTop, -2.85f), Vector3.left, low: true);
            AddCover(new Vector3(2.75f, pTop, 2.85f), Vector3.right, low: true);
            AddCover(new Vector3(2.75f, pTop, -2.85f), Vector3.right, low: true);
            AddCover(new Vector3(-1.15f, pTop, 0f), Vector3.left, low: true);
            AddCover(new Vector3(1.15f, pTop, 0f), Vector3.right, low: true);

            // ------------------------------------------------------------------
            // C. DEEP NORTH & SOUTH FLANKING TRENCHES (Z: +14.6..+18.0 & -18.0..-14.6, depth 2.08m!)
            //    Full-depth 2.08m earth+timber berms with 1.24m sandbag firing bays, two 3.4m breaches & center dugout tunnel
            // ------------------------------------------------------------------
            for (int zSign = -1; zSign <= 1; zSign += 2)
            {
                string ns = zSign > 0 ? "North" : "South";
                float bermZ = zSign * 14.0f;
                float innerRevetZ = zSign * 14.64f;
                Vector3 faceMid = new Vector3(0f, 0f, -zSign);

                // Duckboards along the flanking trench
                AddBox($"FlankDuckboard_{ns}", new Vector3(0f, 0.015f, zSign * 16.3f), new Vector3(34.0f, 0.03f, 1.9f), matDarkWood, withCollider: false);

                // West flank berm (X: -11.2 .. -5.5): 2.08m walls flanking a 2.4m sandbag firing notch
                AddBox($"FlankBerm_{ns}_W1", new Vector3(-10.375f, TrenchWallH * 0.5f, bermZ), new Vector3(1.65f, TrenchWallH, 1.25f), matTrenchBerm);
                AddBox($"FlankNotch_{ns}_W", new Vector3(-8.35f, ParapetH * 0.5f, bermZ), new Vector3(2.40f, ParapetH, 1.20f), matSandbag);
                AddBox($"FlankBerm_{ns}_W2", new Vector3(-6.325f, TrenchWallH * 0.5f, bermZ), new Vector3(1.65f, TrenchWallH, 1.25f), matTrenchBerm);

                // Center flank berm (X: -2.1 .. +2.1): full 2.08m earth wall + covered timber dugout tunnel roof (2.24m headroom)
                AddBox($"FlankBerm_{ns}_Mid", new Vector3(0f, TrenchWallH * 0.5f, bermZ), new Vector3(4.2f, TrenchWallH, 1.25f), matTrenchBerm);
                AddBox($"FlankTimber_{ns}_Mid", new Vector3(0f, TrenchWallH * 0.5f, innerRevetZ), new Vector3(4.2f, TrenchWallH, 0.08f), matDarkWood, withCollider: false);
                GameObject flankRoof = AddBox($"FlankDugoutRoof_{ns}", new Vector3(0f, BunkerClearH + RoofThick * 0.5f, zSign * 16.0f), new Vector3(3.6f, RoofThick, 4.1f), matDarkWood);
                if (flankRoof != null)
                {
                    Collider roofCol = flankRoof.GetComponent<Collider>();
                    if (roofCol != null) navIgnoredColliders.Add(roofCol);
                }
                AddBox($"FlankDugoutEarth_{ns}", new Vector3(0f, BunkerClearH + RoofThick + 0.10f, zSign * 16.0f), new Vector3(3.3f, 0.20f, 3.8f), matTrenchBerm, withCollider: false);

                // East flank berm (X: +5.5 .. +11.2): mirrored 2.08m walls + 2.4m sandbag firing notch
                AddBox($"FlankBerm_{ns}_E1", new Vector3(6.325f, TrenchWallH * 0.5f, bermZ), new Vector3(1.65f, TrenchWallH, 1.25f), matTrenchBerm);
                AddBox($"FlankNotch_{ns}_E", new Vector3(8.35f, ParapetH * 0.5f, bermZ), new Vector3(2.40f, ParapetH, 1.20f), matSandbag);
                AddBox($"FlankBerm_{ns}_E2", new Vector3(10.375f, TrenchWallH * 0.5f, bermZ), new Vector3(1.65f, TrenchWallH, 1.25f), matTrenchBerm);

                // Staggered sandbag baffles inside the 3.4m lane (always leaving >= 2.2m walkway around them)
                AddBox($"FlankBaffle_{ns}_W", new Vector3(-6.2f, ParapetH * 0.5f, zSign * 15.2f), new Vector3(0.75f, ParapetH, 1.2f), matSandbag);
                AddBox($"FlankBaffle_{ns}_Mid", new Vector3(0f, ParapetH * 0.5f, zSign * 17.3f), new Vector3(0.75f, ParapetH, 1.2f), matSandbag);
                AddBox($"FlankBaffle_{ns}_E", new Vector3(6.2f, ParapetH * 0.5f, zSign * 15.2f), new Vector3(0.75f, ParapetH, 1.2f), matSandbag);

                AddCover(new Vector3(-8.35f, 0f, zSign * 15.25f), faceMid, low: true);
                AddCover(new Vector3(8.35f, 0f, zSign * 15.25f), faceMid, low: true);
                AddCover(new Vector3(-7.05f, 0f, zSign * 15.2f), Vector3.right, low: true);
                AddCover(new Vector3(7.05f, 0f, zSign * 15.2f), Vector3.left, low: true);
                AddCover(new Vector3(-0.85f, 0f, zSign * 17.2f), Vector3.right, low: true);
                AddCover(new Vector3(0.85f, 0f, zSign * 17.2f), Vector3.left, low: true);
            }

            // ------------------------------------------------------------------
            // D. NO-MAN'S-LAND FORWARD SANDBAG POSITIONS & CRATES (1.24m breastworks)
            // ------------------------------------------------------------------
            AddBox("NoMansSandbag_NW", new Vector3(-6.8f, ParapetH * 0.5f, 9.6f), new Vector3(0.80f, ParapetH, 2.2f), matSandbag, withCollider: true, yawDeg: -26f);
            AddBox("NoMansSandbag_SW", new Vector3(-6.8f, ParapetH * 0.5f, -9.6f), new Vector3(0.80f, ParapetH, 2.2f), matSandbag, withCollider: true, yawDeg: 26f);
            AddBox("NoMansSandbag_NE", new Vector3(6.8f, ParapetH * 0.5f, 9.6f), new Vector3(0.80f, ParapetH, 2.2f), matSandbag, withCollider: true, yawDeg: 26f);
            AddBox("NoMansSandbag_SE", new Vector3(6.8f, ParapetH * 0.5f, -9.6f), new Vector3(0.80f, ParapetH, 2.2f), matSandbag, withCollider: true, yawDeg: -26f);

            AddCover(new Vector3(-7.65f, 0f, 9.6f), Vector3.right, low: true);
            AddCover(new Vector3(-7.65f, 0f, -9.6f), Vector3.right, low: true);
            AddCover(new Vector3(7.65f, 0f, 9.6f), Vector3.left, low: true);
            AddCover(new Vector3(7.65f, 0f, -9.6f), Vector3.left, low: true);

            AddBox("NoMansCrate_N", new Vector3(-4.2f, 0.60f, 10.6f), new Vector3(1.3f, 1.20f, 1.1f), matCrate);
            AddBox("NoMansCrate_NE", new Vector3(4.2f, 0.60f, 10.6f), new Vector3(1.3f, 1.20f, 1.1f), matCrate);
            AddBox("NoMansCrate_S", new Vector3(-4.2f, 0.60f, -10.6f), new Vector3(1.3f, 1.20f, 1.1f), matCrate);
            AddBox("NoMansCrate_SE", new Vector3(4.2f, 0.60f, -10.6f), new Vector3(1.3f, 1.20f, 1.1f), matCrate);
        }

        private GameObject AddRamp(string name, Vector3 pBot, Vector3 pTop, float width, float thickness, Material mat)
        {
            if (roomRoot == null || !IsFinite(pBot) || !IsFinite(pTop) || !IsFinite(width) || !IsFinite(thickness) || width <= 0f || thickness <= 0f)
                return null;
            Vector3 delta = pTop - pBot;
            float slopeLen = delta.magnitude;
            if (!IsFinite(slopeLen) || slopeLen < 0.05f) return null;

            Vector3 fwd = delta / slopeLen;
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            right = right.sqrMagnitude < 1e-6f ? Vector3.right : right.normalized;
            Vector3 up = Vector3.Cross(fwd, right).normalized;
            Vector3 topMid = (pBot + pTop) * 0.5f;

            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.layer = 0;
            go.transform.SetParent(roomRoot.transform, false);
            go.transform.localPosition = topMid - up * (thickness * 0.5f);
            go.transform.localRotation = ModCameraUtil.SafeLookRotation(fwd, up);
            go.transform.localScale = new Vector3(width, thickness, slopeLen + 0.45f);

            Renderer r = go.GetComponent<Renderer>();
            if (r != null && mat != null) r.sharedMaterial = mat;
            return go;
        }

        private IEnumerator BakeRoomNavMeshRoutine(int gen, PendingArenaKind kind)
        {
            if (gen != buildGeneration || roomRoot == null) yield break;

            List<NavMeshBuildMarkup> markups = new List<NavMeshBuildMarkup>();
            List<NavMeshBuildSource> sources = new List<NavMeshBuildSource>(160);
            Vector3 boundsSize = GetArenaNavBounds(kind);
            Bounds worldBounds = new Bounds(RoomOrigin + new Vector3(0f, 2.5f, 0f), boundsSize);

            for (int i = 0; i < navIgnoredColliders.Count; i++)
                if (navIgnoredColliders[i] != null) navIgnoredColliders[i].enabled = false;
            NavMeshBuilder.CollectSources(worldBounds, 1 << 0, NavMeshCollectGeometry.PhysicsColliders, 0, markups, sources);
            for (int i = 0; i < navIgnoredColliders.Count; i++)
                if (navIgnoredColliders[i] != null) navIgnoredColliders[i].enabled = true;

            NavMeshBuildSettings settings = NavMesh.GetSettingsByID(0);
            settings.agentRadius = 0.36f;
            settings.agentHeight = 1.8f;
            settings.agentClimb = kind == PendingArenaKind.CqbRoom ? 0.16f : 0.24f;
            settings.agentSlope = 35f;
            settings.minRegionArea = 0.5f;

            roomNavData = new NavMeshData(0);
            roomNavInstance = NavMesh.AddNavMeshData(roomNavData, Vector3.zero, Quaternion.identity);

            AsyncOperation op = NavMeshBuilder.UpdateNavMeshDataAsync(roomNavData, settings, sources, worldBounds);
            float waited = 0f;
            while (op != null && !op.isDone && waited < 4f)
            {
                float dt = Time.unscaledDeltaTime;
                waited += (IsFinite(dt) && dt >= 0f) ? dt : 0.016f;
                yield return null;
                if (gen != buildGeneration || roomRoot == null) yield break;
            }

            if (op != null && !op.isDone)
            {
                Plugin.Log?.LogWarning($"[TestRoom] Runtime NavMesh bake timed out after {waited:0.00}s (sources={sources.Count})");
            }

            bool westOk, eastOk, centerOk, northOk, southOk;
            NavMeshHit westHit, eastHit, centerHit;
            bool pathWE = false;
            bool pathHill = true;

            if (kind == PendingArenaKind.TrenchRedoubt)
            {
                // Sample clear walkable plateau floor beside RedoubtCenter_Crate (plateau top y=1.45m)
                centerOk = NavMesh.SamplePosition(RoomOrigin + new Vector3(-2.0f, 1.50f, 0f), out centerHit, 2.0f, -1);
                westOk = NavMesh.SamplePosition(RoomOrigin + new Vector3(-TrenchSpawnXOffset, 0.2f, 0f), out westHit, 3f, -1);
                eastOk = NavMesh.SamplePosition(RoomOrigin + new Vector3(TrenchSpawnXOffset, 0.2f, 0f), out eastHit, 3f, -1);
                northOk = NavMesh.SamplePosition(RoomOrigin + new Vector3(0f, 0.2f, 16.0f), out _, 3f, -1);
                southOk = NavMesh.SamplePosition(RoomOrigin + new Vector3(0f, 0.2f, -16.0f), out _, 3f, -1);
                if (westOk && eastOk)
                {
                    NavMeshPath p1 = new NavMeshPath();
                    pathWE = NavMesh.CalculatePath(westHit.position, eastHit.position, -1, p1)
                        && p1.status == NavMeshPathStatus.PathComplete;
                }
                if (westOk && centerOk)
                {
                    NavMeshPath p2 = new NavMeshPath();
                    pathHill = NavMesh.CalculatePath(westHit.position, centerHit.position, -1, p2)
                        && p2.status == NavMeshPathStatus.PathComplete;
                }
            }
            else if (ValidateExtraArenaNavMesh(kind, out centerOk, out westOk, out eastOk, out northOk, out southOk, out pathWE, out pathHill))
            {
                // Validated via TestRoomBuilder.MissionMaps.cs
            }
            else
            {
                centerOk = NavMesh.SamplePosition(RoomOrigin + new Vector3(0f, 0.2f, 2.2f), out _, 3f, -1);
                westOk = NavMesh.SamplePosition(RoomOrigin + new Vector3(-SpawnXOffset, 0.2f, 5.7f), out westHit, 3f, -1);
                eastOk = NavMesh.SamplePosition(RoomOrigin + new Vector3(SpawnXOffset, 0.2f, 5.7f), out eastHit, 3f, -1);
                northOk = NavMesh.SamplePosition(RoomOrigin + new Vector3(-1.8f, 0.2f, 12.0f), out _, 3f, -1);
                southOk = NavMesh.SamplePosition(RoomOrigin + new Vector3(-1.8f, 0.2f, -10.5f), out _, 3f, -1);
                if (westOk && eastOk)
                {
                    NavMeshPath p1 = new NavMeshPath();
                    pathWE = NavMesh.CalculatePath(westHit.position, eastHit.position, -1, p1)
                        && p1.status == NavMeshPathStatus.PathComplete;
                }
            }

            NavMeshReady = centerOk && westOk && eastOk && northOk && southOk && pathWE && pathHill;
            Plugin.Log?.LogInfo($"[TestRoom] Runtime NavMesh baked ({kind}): sources={sources.Count}, ready={NavMeshReady} (C={centerOk}, W={westOk}, E={eastOk}, N={northOk}, S={southOk}, PathWE={pathWE}, PathHill={pathHill})");
        }

        public static void GetArenaSpawnSlot(
            PendingArenaKind kind,
            int team,
            int index,
            out Vector3 worldPos,
            out float yawDeg,
            out CombatBrain.Role role,
            out Vector3 laneObjective)
        {
            if (kind == PendingArenaKind.TrenchRedoubt)
                GetTrenchSpawnSlot(team, index, out worldPos, out yawDeg, out role, out laneObjective);
            else if (kind == PendingArenaKind.CqbRoom)
                GetDefaultSpawnSlot(team, index, out worldPos, out yawDeg, out role, out laneObjective);
            else
                GetExtraArenaSkirmishSpawn(kind, team, index, out worldPos, out yawDeg, out role, out laneObjective);
        }

        public static void ClearAllSoldiers()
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
            if (roomRoot == null || !IsFinite(localPos) || !IsFinite(size) || !IsFinite(yawDeg))
                return null;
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
                ApplyWorldUv(go, size, mat);
            }

            if (!withCollider)
            {
                Collider c = go.GetComponent<Collider>();
                if (c != null) Destroy(c);
            }
            if (mat != matGlassTint && mat != matFoliage && mat != matAccentAlpha && mat != matAccentBravo)
            {
                RecordContactAoForBox(localPos, size, yawDeg);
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
            if (roomRoot == null || !IsFinite(localPos) || !IsFinite(facing))
                return;
            GameObject go = new GameObject("RoomCover");
            go.transform.SetParent(roomRoot.transform, false);
            go.transform.localPosition = localPos;
            go.transform.rotation = ModCameraUtil.SafeLookRotation(facing, Vector3.up);
            CoverPoint cp = go.AddComponent<CoverPoint>();
            cp.Low = low;
            cp.Arc = 70f;
        }
    }

    /// <summary>
    /// Redirects SceneFlow.ToBattle("TestRoom" / "TrenchRedoubt") / LoadingScreen.Load(...) to CombatZone + TestRoomBuilder.
    /// </summary>
    public static class MapPatches
    {
        [HarmonyPatch(typeof(SceneFlow), nameof(SceneFlow.ToBattle))]
        private static class Patch_SceneFlow_ToBattle
        {
            private static void Prefix(ref string scene)
            {
                if (TestRoomBuilder.TryResolveSceneId(scene, out PendingArenaKind kind))
                {
                    TestRoomBuilder.PendingArena = kind;
                    scene = "CombatZone";
                }
                else
                {
                    TestRoomBuilder.PendingArena = PendingArenaKind.None;
                }
            }
        }

        [HarmonyPatch(typeof(LoadingScreen), nameof(LoadingScreen.Load))]
        private static class Patch_LoadingScreen_Load
        {
            private static void Prefix(ref string scene)
            {
                if (TestRoomBuilder.TryResolveSceneId(scene, out PendingArenaKind kind))
                {
                    TestRoomBuilder.PendingArena = kind;
                    scene = "CombatZone";
                }
                else if (scene != "CombatZone")
                {
                    TestRoomBuilder.PendingArena = PendingArenaKind.None;
                }
            }
        }
    }
}
