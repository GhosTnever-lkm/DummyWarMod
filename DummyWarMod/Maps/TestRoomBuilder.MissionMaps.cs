using System.Collections;
using System.Collections.Generic;
using CombatSandbox.Demo;
using DummyWarMod.Simulation;
using UnityEngine;
using UnityEngine.AI;

namespace DummyWarMod.Maps
{
    public sealed partial class TestRoomBuilder
    {
        public const string AssaultHouseSceneId = "AssaultHouse";
        public const string HighwayCheckpointSceneId = "HighwayCheckpoint";
        public const string UrbanCrossroadsSceneId = "UrbanCrossroads";
        public const string WarehouseDepotSceneId = "WarehouseDepot";

        private Material matAsphalt;
        private Material matBrick;
        private Material matContainer;
        private Material matRoof;

        private static readonly Color DayAsphaltColor = new Color(0.24f, 0.25f, 0.27f);
        private static readonly Color DayBrickColor = new Color(0.58f, 0.41f, 0.34f);
        private static readonly Color DayContainerColor = new Color(0.28f, 0.36f, 0.33f);
        private static readonly Color DayRoofColor = new Color(0.36f, 0.38f, 0.41f);

        public static PendingArenaKind ToArenaKind(MissionMapKind map)
        {
            switch (map)
            {
                case MissionMapKind.TrenchRedoubt: return PendingArenaKind.TrenchRedoubt;
                case MissionMapKind.AssaultHouse: return PendingArenaKind.AssaultHouse;
                case MissionMapKind.HighwayCheckpoint: return PendingArenaKind.HighwayCheckpoint;
                case MissionMapKind.UrbanCrossroads: return PendingArenaKind.UrbanCrossroads;
                case MissionMapKind.WarehouseDepot: return PendingArenaKind.WarehouseDepot;
                default: return PendingArenaKind.CqbRoom;
            }
        }

        public static string GetSceneIdForArena(PendingArenaKind kind)
        {
            switch (kind)
            {
                case PendingArenaKind.TrenchRedoubt: return TrenchMapSceneId;
                case PendingArenaKind.AssaultHouse: return AssaultHouseSceneId;
                case PendingArenaKind.HighwayCheckpoint: return HighwayCheckpointSceneId;
                case PendingArenaKind.UrbanCrossroads: return UrbanCrossroadsSceneId;
                case PendingArenaKind.WarehouseDepot: return WarehouseDepotSceneId;
                default: return MapSceneId;
            }
        }

        public static bool TryResolveSceneId(string scene, out PendingArenaKind kind)
        {
            if (scene == MapSceneId) { kind = PendingArenaKind.CqbRoom; return true; }
            if (scene == TrenchMapSceneId) { kind = PendingArenaKind.TrenchRedoubt; return true; }
            if (scene == AssaultHouseSceneId) { kind = PendingArenaKind.AssaultHouse; return true; }
            if (scene == HighwayCheckpointSceneId) { kind = PendingArenaKind.HighwayCheckpoint; return true; }
            if (scene == UrbanCrossroadsSceneId) { kind = PendingArenaKind.UrbanCrossroads; return true; }
            if (scene == WarehouseDepotSceneId) { kind = PendingArenaKind.WarehouseDepot; return true; }
            kind = PendingArenaKind.None;
            return false;
        }

        public static void LaunchArena(PendingArenaKind kind, bool suppressDefaultSquads = false)
        {
            SuppressNextDefaultSquads = suppressDefaultSquads;
            PendingArena = kind;
            SceneFlow.ToBattle(GetSceneIdForArena(kind));
        }

        public IEnumerator BuildArenaForTestLab(PendingArenaKind kind)
        {
            CleanupRoom();
            yield return BuildArenaRoutine(kind, spawnDefaultSquads: false);
        }

        private void EnsureExtraMissionMaterials(Shader std)
        {
            if (std == null) return;
            Material Make(string name, Color c, float gloss = 0.06f)
            {
                Material m = new Material(std) { name = name, color = c, hideFlags = HideFlags.HideAndDontSave };
                if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", gloss);
                if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);
                return m;
            }
            if (matAsphalt == null) matAsphalt = Make("TestRoom_Asphalt", DayAsphaltColor, 0.08f);
            if (matBrick == null) matBrick = Make("TestRoom_Brick", DayBrickColor, 0.05f);
            if (matContainer == null) matContainer = Make("TestRoom_Container", DayContainerColor, 0.14f);
            if (matRoof == null) matRoof = Make("TestRoom_Roof", DayRoofColor, 0.06f);
        }

        private void DestroyExtraMissionMaterials()
        {
            DestroyMaterial(ref matAsphalt);
            DestroyMaterial(ref matBrick);
            DestroyMaterial(ref matContainer);
            DestroyMaterial(ref matRoof);
        }

        private void ApplyExtraMissionLighting(float scale)
        {
            if (matAsphalt != null) matAsphalt.color = new Color(DayAsphaltColor.r * scale, DayAsphaltColor.g * scale, DayAsphaltColor.b * scale, 1f);
            if (matBrick != null) matBrick.color = new Color(DayBrickColor.r * scale, DayBrickColor.g * scale, DayBrickColor.b * scale, 1f);
            if (matContainer != null) matContainer.color = new Color(DayContainerColor.r * scale, DayContainerColor.g * scale, DayContainerColor.b * scale, 1f);
            if (matRoof != null) matRoof.color = new Color(DayRoofColor.r * scale, DayRoofColor.g * scale, DayRoofColor.b * scale, 1f);
        }

        private GameObject AddRoofBox(string name, Vector3 localPos, Vector3 size, Material mat)
        {
            GameObject go = AddBox(name, localPos, size, mat, withCollider: true);
            Collider col = go.GetComponent<Collider>();
            if (col != null) navIgnoredColliders.Add(col);
            return go;
        }

        private void AddLowWindowX(string prefix, float x, float zCenter, float width, float thickness, float floorY, float wallH, Material mat)
        {
            const float sillH = 1.12f;
            AddBox(prefix + "_Sill", new Vector3(x, floorY + sillH * 0.5f, zCenter), new Vector3(thickness, sillH, width), mat);
            float topH = wallH - 2.10f;
            if (topH > 0.15f)
            {
                AddBox(prefix + "_Top", new Vector3(x, floorY + wallH - topH * 0.5f, zCenter), new Vector3(thickness, topH, width), mat);
            }
        }

        private void AddLowWindowZ(string prefix, float xCenter, float z, float width, float thickness, float floorY, float wallH, Material mat)
        {
            const float sillH = 1.12f;
            AddBox(prefix + "_Sill", new Vector3(xCenter, floorY + sillH * 0.5f, z), new Vector3(width, sillH, thickness), mat);
            float topH = wallH - 2.10f;
            if (topH > 0.15f)
            {
                AddBox(prefix + "_Top", new Vector3(xCenter, floorY + wallH - topH * 0.5f, z), new Vector3(width, topH, thickness), mat);
            }
        }

        private static float GetArenaSpawnX(PendingArenaKind kind)
        {
            switch (kind)
            {
                case PendingArenaKind.TrenchRedoubt: return TrenchSpawnXOffset;
                case PendingArenaKind.AssaultHouse: return 22.5f;
                case PendingArenaKind.HighwayCheckpoint: return 27.0f;
                case PendingArenaKind.UrbanCrossroads: return 26.5f;
                case PendingArenaKind.WarehouseDepot: return 24.5f;
                default: return SpawnXOffset;
            }
        }

        private static Vector3 GetArenaNavBounds(PendingArenaKind kind)
        {
            switch (kind)
            {
                case PendingArenaKind.TrenchRedoubt: return new Vector3(68f, 16f, 48f);
                case PendingArenaKind.AssaultHouse: return new Vector3(64f, 18f, 50f);
                case PendingArenaKind.HighwayCheckpoint: return new Vector3(74f, 16f, 46f);
                case PendingArenaKind.UrbanCrossroads: return new Vector3(72f, 18f, 54f);
                case PendingArenaKind.WarehouseDepot: return new Vector3(68f, 16f, 50f);
                default: return new Vector3(54f, 10f, 42f);
            }
        }

        private static Vector3[] GetArenaLightOffsets(PendingArenaKind kind)
        {
            switch (kind)
            {
                case PendingArenaKind.TrenchRedoubt:
                    return new[] { new Vector3(-16f, 2.8f, 0f), new Vector3(0f, 3.6f, 0f), new Vector3(16f, 2.8f, 0f) };
                case PendingArenaKind.AssaultHouse:
                    return new[] { new Vector3(-16f, 3.2f, 0f), new Vector3(0f, 4.4f, 0f), new Vector3(16f, 3.2f, 0f) };
                case PendingArenaKind.HighwayCheckpoint:
                    return new[] { new Vector3(-16f, 3.5f, 0f), new Vector3(2f, 3.4f, 11f), new Vector3(16f, 3.5f, 0f) };
                case PendingArenaKind.UrbanCrossroads:
                    return new[] { new Vector3(-15f, 3.5f, 0f), new Vector3(0f, 4.2f, 0f), new Vector3(16f, 4.3f, 12f) };
                case PendingArenaKind.WarehouseDepot:
                    return new[] { new Vector3(-18f, 3.6f, 0f), new Vector3(0f, 4.2f, 0f), new Vector3(18f, 3.6f, 0f) };
                default:
                    return new[] { new Vector3(-11f, 3.45f, 0f), new Vector3(0f, 3.45f, 0f), new Vector3(11f, 3.45f, 0f) };
            }
        }

        // =========================================================================
        //  MAP 3: ASSAULT HOUSE (54x40m — 2-Story Fortified Mansion & Courtyard)
        //  - Ground floor y=0..2.20m (5 rooms, breach doors >=3.2m, windows, drywall)
        //  - 2nd floor y=2.45m reached by TWO wide 3.2m 19.3 deg ramps (North & South!)
        //  - Central 2nd-floor Command HQ room + wrap-around firing balconies + yards
        // =========================================================================
        private void BuildAssaultHouseGeometry()
        {
            roomRoot = new GameObject("DummyWarMod_AssaultHouse");
            roomRoot.transform.position = RoomOrigin;

            const float W = 54f; // X: -27..+27
            const float D = 40f; // Z: -20..+20
            const float PerimH = 3.9f;
            const float T = 0.45f;
            const float Floor2H = 2.45f; // Slab top; bottom = 2.20m (> 1.80m NavMesh agentHeight!)
            const float SlabT = 0.25f;
            const float GfWallH = 2.20f;
            const float ParapetH = 1.22f;

            // Continuous compound ground + stone patio under house
            AddBox("HouseGround", new Vector3(0f, -0.35f, 0f), new Vector3(W + 2f, 0.7f, D + 2f), matTrenchEarth);
            AddBox("HouseFloor1", new Vector3(0f, 0.01f, 0f), new Vector3(21.2f, 0.02f, 20.0f), matFloor, withCollider: false);
            AddBox("DrivewayWest", new Vector3(-18.5f, 0.012f, 0f), new Vector3(16.0f, 0.02f, 7.6f), matAsphalt, withCollider: false);

            // Outer compound walls
            AddBox("Perim_N", new Vector3(0f, PerimH * 0.5f, D * 0.5f + T * 0.5f), new Vector3(W + T * 2f, PerimH, T), matOuterWall);
            AddBox("Perim_S", new Vector3(0f, PerimH * 0.5f, -D * 0.5f - T * 0.5f), new Vector3(W + T * 2f, PerimH, T), matOuterWall);
            AddBox("Perim_W", new Vector3(-W * 0.5f - T * 0.5f, PerimH * 0.5f, 0f), new Vector3(T, PerimH, D), matOuterWall);
            AddBox("Perim_E", new Vector3(W * 0.5f + T * 0.5f, PerimH * 0.5f, 0f), new Vector3(T, PerimH, D), matOuterWall);

            // --- GROUND FLOOR OF 2-STORY HOUSE (X: -10..+10, Z: -9.5..+9.5) ---
            const float WT = 0.36f;
            // West front wall (X = -10): 3.4m center doorway Z=-1.7..+1.7, breached windows at Z=+-5.6
            AddBox("GF_West_N1", new Vector3(-10f, GfWallH * 0.5f, 8.2f), new Vector3(WT, GfWallH, 2.6f), matBrick);
            AddLowWindowX("GF_West_WinN", -10f, 5.6f, 2.6f, WT, 0f, GfWallH, matBrick);
            AddBox("GF_West_N2", new Vector3(-10f, GfWallH * 0.5f, 3.0f), new Vector3(WT, GfWallH, 2.6f), matBrick);
            AddBox("GF_West_S2", new Vector3(-10f, GfWallH * 0.5f, -3.0f), new Vector3(WT, GfWallH, 2.6f), matBrick);
            AddLowWindowX("GF_West_WinS", -10f, -5.6f, 2.6f, WT, 0f, GfWallH, matBrick);
            AddBox("GF_West_S1", new Vector3(-10f, GfWallH * 0.5f, -8.2f), new Vector3(WT, GfWallH, 2.6f), matBrick);

            // East rear wall (X = +10): 3.4m rear entrance Z=-1.7..+1.7, windows at Z=+-5.6
            AddBox("GF_East_N1", new Vector3(10f, GfWallH * 0.5f, 8.2f), new Vector3(WT, GfWallH, 2.6f), matBrick);
            AddLowWindowX("GF_East_WinN", 10f, 5.6f, 2.6f, WT, 0f, GfWallH, matBrick);
            AddBox("GF_East_N2", new Vector3(10f, GfWallH * 0.5f, 3.0f), new Vector3(WT, GfWallH, 2.6f), matBrick);
            AddBox("GF_East_S2", new Vector3(10f, GfWallH * 0.5f, -3.0f), new Vector3(WT, GfWallH, 2.6f), matBrick);
            AddLowWindowX("GF_East_WinS", 10f, -5.6f, 2.6f, WT, 0f, GfWallH, matBrick);
            AddBox("GF_East_S1", new Vector3(10f, GfWallH * 0.5f, -8.2f), new Vector3(WT, GfWallH, 2.6f), matBrick);

            // North & South ground-floor walls (Z = +-9.5): wide 3.2m doors at X=-3.5 (-5.1..-1.9), windows at X=+4.5
            for (int zs = -1; zs <= 1; zs += 2)
            {
                string ns = zs > 0 ? "N" : "S";
                float z = zs * 9.5f;
                AddBox($"GF_{ns}_W", new Vector3(-7.55f, GfWallH * 0.5f, z), new Vector3(4.9f, GfWallH, WT), matBrick);
                AddBox($"GF_{ns}_Mid", new Vector3(0.65f, GfWallH * 0.5f, z), new Vector3(5.1f, GfWallH, WT), matBrick);
                AddLowWindowZ($"GF_{ns}_Win", 4.5f, z, 2.6f, WT, 0f, GfWallH, matBrick);
                AddBox($"GF_{ns}_E", new Vector3(7.9f, GfWallH * 0.5f, z), new Vector3(4.2f, GfWallH, WT), matBrick);
            }

            // Interior ground-floor penetrable drywall/wood partitions (wide >=3.2m archways!)
            AddBox("DrywallPartition_GF_N", new Vector3(-2.0f, GfWallH * 0.5f, 5.75f), new Vector3(0.22f, GfWallH, 7.3f), matDrywall);
            AddBox("DrywallPartition_GF_S", new Vector3(-2.0f, GfWallH * 0.5f, -5.75f), new Vector3(0.22f, GfWallH, 7.3f), matDrywall);
            AddBox("WoodPartition_GF_EN", new Vector3(4.0f, GfWallH * 0.5f, 6.2f), new Vector3(0.22f, GfWallH, 6.2f), matWood);
            AddBox("WoodPartition_GF_ES", new Vector3(4.0f, GfWallH * 0.5f, -6.2f), new Vector3(0.22f, GfWallH, 6.2f), matWood);

            // Interior ground-floor crate/table cover
            AddBox("GF_Crate_W", new Vector3(-6.2f, 0.58f, 0f), new Vector3(1.1f, 1.16f, 2.4f), matCrate);
            AddBox("GF_Crate_Center", new Vector3(1.0f, 0.58f, 0f), new Vector3(1.3f, 1.16f, 2.2f), matCrate);
            AddBox("GF_Crate_NW", new Vector3(-6.2f, 0.58f, 5.6f), new Vector3(1.8f, 1.16f, 1.0f), matCrate);
            AddBox("GF_Crate_SW", new Vector3(-6.2f, 0.58f, -5.6f), new Vector3(1.8f, 1.16f, 1.0f), matCrate);

            // --- 2ND FLOOR SLAB (top at y=2.45m, bottom at y=2.20m) & DUAL 19.3 DEG RAMPS ---
            AddBox("Floor2_MainSlab", new Vector3(0f, Floor2H - SlabT * 0.5f, 0f), new Vector3(20.6f, SlabT, 19.6f), matInnerWall);
            // North & South landing terraces (X: +5.2..+10.3, Z: +-9.8..+-13.3)
            AddBox("Floor2_TerraceN", new Vector3(7.75f, Floor2H - SlabT * 0.5f, 11.55f), new Vector3(5.1f, SlabT, 3.6f), matBarricade);
            AddBox("Floor2_TerraceS", new Vector3(7.75f, Floor2H - SlabT * 0.5f, -11.55f), new Vector3(5.1f, SlabT, 3.6f), matBarricade);
            // Terrace support pillars (visual, clear of walkways)
            AddBox("TerracePillar_N", new Vector3(9.9f, Floor2H * 0.5f, 12.9f), new Vector3(0.45f, Floor2H, 0.45f), matBarricade, withCollider: false);
            AddBox("TerracePillar_S", new Vector3(9.9f, Floor2H * 0.5f, -12.9f), new Vector3(0.45f, Floor2H, 0.45f), matBarricade, withCollider: false);

            // TWO wide 3.2m monotonic stair-ramps (run=7.0m, rise=2.45m -> 19.3 deg!)
            AddRamp("HouseRamp_North", new Vector3(-1.8f, 0f, 11.5f), new Vector3(5.2f, Floor2H, 11.5f), 3.2f, 0.34f, matBarricade);
            AddRamp("HouseRamp_South", new Vector3(-1.8f, 0f, -11.5f), new Vector3(5.2f, Floor2H, -11.5f), 3.2f, 0.34f, matBarricade);

            // 2nd Floor Perimeter Parapets (1.22m waist-high cover + 2.05m corner piers)
            AddBox("F2_Parapet_W", new Vector3(-9.9f, Floor2H + ParapetH * 0.5f, 0f), new Vector3(0.42f, ParapetH, 18.2f), matBrick);
            AddBox("F2_Parapet_E", new Vector3(9.9f, Floor2H + ParapetH * 0.5f, 0f), new Vector3(0.42f, ParapetH, 18.2f), matBrick);
            // North/South balcony walls leave wide 4.2m entry at X=+5.6..+9.8 from terraces!
            AddBox("F2_Parapet_N", new Vector3(-2.2f, Floor2H + ParapetH * 0.5f, 9.45f), new Vector3(15.2f, ParapetH, 0.42f), matBrick);
            AddBox("F2_Parapet_S", new Vector3(-2.2f, Floor2H + ParapetH * 0.5f, -9.45f), new Vector3(15.2f, ParapetH, 0.42f), matBrick);
            // Terrace outer railings
            AddBox("F2_TerraceRail_N", new Vector3(7.75f, Floor2H + ParapetH * 0.5f, 13.15f), new Vector3(5.0f, ParapetH, 0.32f), matSandbag);
            AddBox("F2_TerraceRail_S", new Vector3(7.75f, Floor2H + ParapetH * 0.5f, -13.15f), new Vector3(5.0f, ParapetH, 0.32f), matSandbag);

            // 2nd Floor Corner High-Cover Bastion Pillars
            AddBox("F2_Corner_NW", new Vector3(-9.75f, Floor2H + 1.05f, 9.3f), new Vector3(0.85f, 2.10f, 0.85f), matBrick);
            AddBox("F2_Corner_SW", new Vector3(-9.75f, Floor2H + 1.05f, -9.3f), new Vector3(0.85f, 2.10f, 0.85f), matBrick);
            AddBox("F2_Corner_NE", new Vector3(9.75f, Floor2H + 1.05f, 9.3f), new Vector3(0.85f, 2.10f, 0.85f), matBrick);
            AddBox("F2_Corner_SE", new Vector3(9.75f, Floor2H + 1.05f, -9.3f), new Vector3(0.85f, 2.10f, 0.85f), matBrick);

            // Central 2nd-Floor Command HQ Room (X: -4.5..+4.5, Z: -4.5..+4.5) with wide N/S doors & W/E firing windows
            const float HqH = 2.25f;
            AddBox("F2_HQ_WN", new Vector3(-4.5f, Floor2H + HqH * 0.5f, 3.1f), new Vector3(0.32f, HqH, 2.8f), matInnerWall);
            AddLowWindowX("F2_HQ_WinW", -4.5f, 0f, 3.4f, 0.32f, Floor2H, HqH, matInnerWall);
            AddBox("F2_HQ_WS", new Vector3(-4.5f, Floor2H + HqH * 0.5f, -3.1f), new Vector3(0.32f, HqH, 2.8f), matInnerWall);

            AddBox("F2_HQ_EN", new Vector3(4.5f, Floor2H + HqH * 0.5f, 3.1f), new Vector3(0.32f, HqH, 2.8f), matInnerWall);
            AddLowWindowX("F2_HQ_WinE", 4.5f, 0f, 3.4f, 0.32f, Floor2H, HqH, matInnerWall);
            AddBox("F2_HQ_ES", new Vector3(4.5f, Floor2H + HqH * 0.5f, -3.1f), new Vector3(0.32f, HqH, 2.8f), matInnerWall);

            // N/S HQ walls with 3.4m wide center doorways (X=-1.7..+1.7)
            AddBox("F2_HQ_NW", new Vector3(-3.1f, Floor2H + HqH * 0.5f, 4.5f), new Vector3(2.8f, HqH, 0.32f), matInnerWall);
            AddBox("F2_HQ_NE", new Vector3(3.1f, Floor2H + HqH * 0.5f, 4.5f), new Vector3(2.8f, HqH, 0.32f), matInnerWall);
            AddBox("F2_HQ_SW", new Vector3(-3.1f, Floor2H + HqH * 0.5f, -4.5f), new Vector3(2.8f, HqH, 0.32f), matInnerWall);
            AddBox("F2_HQ_SE", new Vector3(3.1f, Floor2H + HqH * 0.5f, -4.5f), new Vector3(2.8f, HqH, 0.32f), matInnerWall);
            AddRoofBox("F2_HQ_Roof", new Vector3(0f, Floor2H + HqH + 0.16f, 0f), new Vector3(9.6f, 0.32f, 9.6f), matRoof);
            AddBox("F2_HQ_Desk", new Vector3(1.2f, Floor2H + 0.54f, 0f), new Vector3(1.2f, 1.08f, 2.2f), matCrate);

            // --- EXTERIOR COURTYARDS (West Assault Yard & East Garden) ---
            // Parked armored transport trucks / vans as realistic assault cover in West Yard
            AddRoofBox("YardTruck_NW", new Vector3(-18.0f, 1.15f, 6.8f), new Vector3(5.2f, 2.3f, 2.3f), matContainer);
            AddRoofBox("YardTruck_SW", new Vector3(-18.0f, 1.15f, -6.8f), new Vector3(5.2f, 2.3f, 2.3f), matContainer);
            AddBox("YardSandbag_W1", new Vector3(-14.6f, 0.62f, 0f), new Vector3(0.9f, 1.24f, 3.6f), matSandbag);
            AddBox("YardWall_NW", new Vector3(-15.5f, 0.95f, 13.8f), new Vector3(4.5f, 1.9f, 0.55f), matBarricade);
            AddBox("YardWall_SW", new Vector3(-15.5f, 0.95f, -13.8f), new Vector3(4.5f, 1.9f, 0.55f), matBarricade);

            // East Yard cover & flanking sheds
            AddBox("YardSandbag_E1", new Vector3(15.0f, 0.62f, 0f), new Vector3(0.9f, 1.24f, 3.6f), matSandbag);
            AddBox("YardCrate_NE", new Vector3(18.0f, 0.64f, 7.5f), new Vector3(2.4f, 1.28f, 1.4f), matCrate);
            AddBox("YardCrate_SE", new Vector3(18.0f, 0.64f, -7.5f), new Vector3(2.4f, 1.28f, 1.4f), matCrate);
            AddBox("YardWall_NE", new Vector3(16.0f, 0.95f, 14.5f), new Vector3(4.5f, 1.9f, 0.55f), matBarricade);
            AddBox("YardWall_SE", new Vector3(16.0f, 0.95f, -14.5f), new Vector3(4.5f, 1.9f, 0.55f), matBarricade);

            // CoverPoints (Yard + Ground Floor + 2nd Floor HQ & Balconies = 52 covers!)
            AddCover(new Vector3(-15.6f, 0f, 0f), Vector3.right, low: true);
            AddCover(new Vector3(-13.6f, 0f, 0f), Vector3.left, low: true);
            AddCover(new Vector3(-14.8f, 0f, 6.8f), Vector3.right, low: false);
            AddCover(new Vector3(-14.8f, 0f, -6.8f), Vector3.right, low: false);
            AddCover(new Vector3(-15.5f, 0f, 12.8f), Vector3.right, low: false);
            AddCover(new Vector3(-15.5f, 0f, -12.8f), Vector3.right, low: false);
            AddCover(new Vector3(-10.8f, 0f, 2.8f), Vector3.right, low: false);
            AddCover(new Vector3(-10.8f, 0f, -2.8f), Vector3.right, low: false);
            AddCover(new Vector3(-9.1f, 0f, 5.6f), Vector3.left, low: true);
            AddCover(new Vector3(-9.1f, 0f, -5.6f), Vector3.left, low: true);
            AddCover(new Vector3(-5.2f, 0f, 0f), Vector3.left, low: true);
            AddCover(new Vector3(-7.2f, 0f, 0f), Vector3.right, low: true);
            AddCover(new Vector3(0.0f, 0f, 0f), Vector3.left, low: true);
            AddCover(new Vector3(2.0f, 0f, 0f), Vector3.right, low: true);
            AddCover(new Vector3(9.1f, 0f, 5.6f), Vector3.right, low: true);
            AddCover(new Vector3(9.1f, 0f, -5.6f), Vector3.right, low: true);
            AddCover(new Vector3(14.0f, 0f, 0f), Vector3.right, low: true);
            AddCover(new Vector3(16.0f, 0f, 0f), Vector3.left, low: true);
            AddCover(new Vector3(16.5f, 0f, 7.5f), Vector3.left, low: true);
            AddCover(new Vector3(16.5f, 0f, -7.5f), Vector3.left, low: true);

            // 2nd Floor CoverPoints (y = 2.45m!)
            AddCover(new Vector3(-8.9f, Floor2H, 5.5f), Vector3.left, low: true);
            AddCover(new Vector3(-8.9f, Floor2H, 0f), Vector3.left, low: true);
            AddCover(new Vector3(-8.9f, Floor2H, -5.5f), Vector3.left, low: true);
            AddCover(new Vector3(8.9f, Floor2H, 5.5f), Vector3.right, low: true);
            AddCover(new Vector3(8.9f, Floor2H, 0f), Vector3.right, low: true);
            AddCover(new Vector3(8.9f, Floor2H, -5.5f), Vector3.right, low: true);
            AddCover(new Vector3(-3.6f, Floor2H, 0f), Vector3.left, low: true);
            AddCover(new Vector3(3.6f, Floor2H, 0f), Vector3.right, low: true);
            AddCover(new Vector3(0.0f, Floor2H, 0f), Vector3.left, low: true);
            AddCover(new Vector3(-2.5f, Floor2H, 8.4f), Vector3.forward, low: true);
            AddCover(new Vector3(-2.5f, Floor2H, -8.4f), Vector3.back, low: true);
        }

        // =========================================================================
        //  MAP 4: HIGHWAY CHECKPOINT (64x36m — Roadblock, Guardhouse, Pillbox & Depot)
        //  - Ideal for Night Raid (04) & Convoy Ambush CASEVAC (08)
        // =========================================================================
        private void BuildHighwayCheckpointGeometry()
        {
            roomRoot = new GameObject("DummyWarMod_HighwayCheckpoint");
            roomRoot.transform.position = RoomOrigin;

            const float W = 64f; // X: -32..+32
            const float D = 36f; // Z: -18..+18
            const float H = 4.2f;
            const float T = 0.5f;
            const float ParapetH = 1.24f;

            // Earthen road shoulders + dark asphalt central highway
            AddBox("HighwayGround", new Vector3(0f, -0.35f, 0f), new Vector3(W + 2f, 0.7f, D + 2f), matTrenchEarth);
            AddBox("AsphaltRoad", new Vector3(0f, 0.012f, 0f), new Vector3(W, 0.02f, 11.0f), matAsphalt, withCollider: false);
            for (int mx = -26; mx <= 26; mx += 8)
            {
                AddBox($"RoadDash_{mx}", new Vector3(mx, 0.024f, 0f), new Vector3(3.4f, 0.01f, 0.25f), matSandbag, withCollider: false);
            }

            // Perimeter earthen berms
            AddBox("Perim_N", new Vector3(0f, H * 0.5f, D * 0.5f + T * 0.5f), new Vector3(W + T * 2f, H, T), matTrenchBerm);
            AddBox("Perim_S", new Vector3(0f, H * 0.5f, -D * 0.5f - T * 0.5f), new Vector3(W + T * 2f, H, T), matTrenchBerm);
            AddBox("Perim_W", new Vector3(-W * 0.5f - T * 0.5f, H * 0.5f, 0f), new Vector3(T, H, D), matTrenchBerm);
            AddBox("Perim_E", new Vector3(W * 0.5f + T * 0.5f, H * 0.5f, 0f), new Vector3(T, H, D), matTrenchBerm);

            // Highway Jersey-Barrier Chicane & Stalled Convoy Trucks
            AddBox("Jersey_W1", new Vector3(-14.5f, ParapetH * 0.5f, 2.2f), new Vector3(0.85f, ParapetH, 5.2f), matBarricade);
            AddBox("Jersey_W2", new Vector3(-8.5f, ParapetH * 0.5f, -2.5f), new Vector3(0.85f, ParapetH, 5.0f), matBarricade);
            AddBox("Jersey_E1", new Vector3(8.5f, ParapetH * 0.5f, 2.5f), new Vector3(0.85f, ParapetH, 5.0f), matBarricade);
            AddBox("Jersey_E2", new Vector3(14.5f, ParapetH * 0.5f, -2.2f), new Vector3(0.85f, ParapetH, 5.2f), matBarricade);
            AddRoofBox("ConvoyTruck_W", new Vector3(-3.6f, 1.15f, -2.1f), new Vector3(5.4f, 2.3f, 2.3f), matContainer);
            AddRoofBox("ConvoyTruck_E", new Vector3(3.6f, 1.15f, 2.1f), new Vector3(5.4f, 2.3f, 2.3f), matContainer);

            // NORTH SIDE: Guardhouse Building (X: -4.5..+8.5, Z: +8.0..+15.0)
            const float GhH = 2.65f;
            AddBox("GH_North", new Vector3(2.0f, GhH * 0.5f, 15.0f), new Vector3(13.0f, GhH, 0.38f), matOuterWall);
            AddBox("GH_West_N", new Vector3(-4.5f, GhH * 0.5f, 13.5f), new Vector3(0.38f, GhH, 3.0f), matOuterWall);
            AddLowWindowX("GH_West_Win", -4.5f, 10.6f, 2.8f, 0.38f, 0f, GhH, matOuterWall);
            AddBox("GH_West_S", new Vector3(-4.5f, GhH * 0.5f, 8.6f), new Vector3(0.38f, GhH, 1.2f), matOuterWall);
            // South road-facing wall: 3.2m door at X=-1.2 (-2.8..+0.4) + breached window at X=+4.2
            AddBox("GH_South_W", new Vector3(-3.65f, GhH * 0.5f, 8.0f), new Vector3(1.7f, GhH, 0.38f), matOuterWall);
            AddBox("GH_South_M", new Vector3(1.5f, GhH * 0.5f, 8.0f), new Vector3(2.2f, GhH, 0.38f), matOuterWall);
            AddLowWindowZ("GH_South_Win", 4.2f, 8.0f, 3.2f, 0.38f, 0f, GhH, matOuterWall);
            AddBox("GH_South_E", new Vector3(7.15f, GhH * 0.5f, 8.0f), new Vector3(2.7f, GhH, 0.38f), matOuterWall);
            // East wall: 3.2m wide door at Z=11.5 (9.9..13.1)
            AddBox("GH_East_N", new Vector3(8.5f, GhH * 0.5f, 14.05f), new Vector3(0.38f, GhH, 1.9f), matOuterWall);
            AddBox("GH_East_S", new Vector3(8.5f, GhH * 0.5f, 8.95f), new Vector3(0.38f, GhH, 1.9f), matOuterWall);
            AddRoofBox("GH_Roof", new Vector3(2.0f, GhH + 0.16f, 11.5f), new Vector3(13.6f, 0.32f, 7.6f), matRoof);
            AddBox("GH_Desk", new Vector3(4.5f, 0.56f, 11.8f), new Vector3(1.6f, 1.12f, 1.2f), matCrate);

            // Concrete MG Pillbox (NW of guardhouse: X: -15.5..-10.5, Z: +8.5..+13.5)
            AddBox("Pillbox_Front", new Vector3(-13.0f, ParapetH * 0.5f, 8.5f), new Vector3(5.0f, ParapetH, 0.55f), matSandbag);
            AddBox("Pillbox_West", new Vector3(-15.5f, 1.12f, 11.0f), new Vector3(0.55f, 2.24f, 5.0f), matBarricade);
            AddBox("Pillbox_East", new Vector3(-10.5f, 1.12f, 11.0f), new Vector3(0.55f, 2.24f, 5.0f), matBarricade);
            AddRoofBox("Pillbox_Roof", new Vector3(-13.0f, 2.40f, 11.0f), new Vector3(5.6f, 0.32f, 5.4f), matDarkWood);

            // Elevated Overwatch Platform (NE: X: +14.5..+20.5, Z: +8.5..+14.5, y=1.55m, smooth 19 deg ramp!)
            const float TowerH = 1.55f;
            AddBox("Overwatch_Deck", new Vector3(17.5f, TowerH * 0.5f, 11.5f), new Vector3(6.0f, TowerH, 6.0f), matTrenchBerm);
            AddRamp("Overwatch_Ramp", new Vector3(10.0f, 0f, 11.5f), new Vector3(14.5f, TowerH, 11.5f), 3.0f, 0.34f, matTrenchEarth);
            AddBox("Overwatch_ParaS", new Vector3(17.5f, TowerH + ParapetH * 0.5f, 8.8f), new Vector3(5.6f, ParapetH, 0.55f), matSandbag);
            AddBox("Overwatch_ParaW", new Vector3(14.8f, TowerH + ParapetH * 0.5f, 13.7f), new Vector3(0.55f, ParapetH, 1.4f), matSandbag);

            // SOUTH SIDE: Shipping Container Depot & Sandbag Trench Wall
            AddRoofBox("DepotContainer_W", new Vector3(-15.5f, 1.25f, -11.5f), new Vector3(6.2f, 2.5f, 2.5f), matContainer);
            AddRoofBox("DepotContainer_M", new Vector3(0.0f, 1.25f, -13.2f), new Vector3(6.2f, 2.5f, 2.5f), matBrick);
            AddRoofBox("DepotContainer_E", new Vector3(15.5f, 1.25f, -11.5f), new Vector3(6.2f, 2.5f, 2.5f), matContainer);
            // Fortified south trench parapet along Z = -7.6 (3.4m breach at X=-1.7..+1.7)
            AddBox("SouthTrench_W", new Vector3(-6.2f, ParapetH * 0.5f, -7.6f), new Vector3(9.0f, ParapetH, 1.1f), matSandbag);
            AddBox("SouthTrench_E", new Vector3(6.2f, ParapetH * 0.5f, -7.6f), new Vector3(9.0f, ParapetH, 1.1f), matSandbag);
            AddBox("SouthBerm_W", new Vector3(-21.5f, 1.04f, -7.6f), new Vector3(4.5f, 2.08f, 1.4f), matTrenchBerm);
            AddBox("SouthBerm_E", new Vector3(21.5f, 1.04f, -7.6f), new Vector3(4.5f, 2.08f, 1.4f), matTrenchBerm);

            // CoverPoints across highway, guardhouse, pillbox, tower & depot
            AddCover(new Vector3(-15.5f, 0f, 2.2f), Vector3.right, low: true);
            AddCover(new Vector3(-13.5f, 0f, 2.2f), Vector3.left, low: true);
            AddCover(new Vector3(-9.5f, 0f, -2.5f), Vector3.right, low: true);
            AddCover(new Vector3(-7.5f, 0f, -2.5f), Vector3.left, low: true);
            AddCover(new Vector3(7.5f, 0f, 2.5f), Vector3.right, low: true);
            AddCover(new Vector3(9.5f, 0f, 2.5f), Vector3.left, low: true);
            AddCover(new Vector3(13.5f, 0f, -2.2f), Vector3.right, low: true);
            AddCover(new Vector3(15.5f, 0f, -2.2f), Vector3.left, low: true);
            AddCover(new Vector3(-3.6f, 0f, -0.2f), Vector3.right, low: false);
            AddCover(new Vector3(3.6f, 0f, 0.2f), Vector3.left, low: false);
            AddCover(new Vector3(-13.0f, 0f, 9.6f), Vector3.back, low: true);
            AddCover(new Vector3(-3.5f, 0f, 10.6f), Vector3.left, low: true);
            AddCover(new Vector3(4.2f, 0f, 9.0f), Vector3.back, low: true);
            AddCover(new Vector3(17.5f, TowerH, 9.8f), Vector3.back, low: true);
            AddCover(new Vector3(-6.2f, 0f, -8.8f), Vector3.forward, low: true);
            AddCover(new Vector3(6.2f, 0f, -8.8f), Vector3.forward, low: true);
            AddCover(new Vector3(-15.5f, 0f, -9.6f), Vector3.forward, low: false);
            AddCover(new Vector3(15.5f, 0f, -9.6f), Vector3.forward, low: false);
            AddCover(new Vector3(0f, 0f, -11.3f), Vector3.forward, low: false);
        }

        // =========================================================================
        //  MAP 5: URBAN CROSSROADS (62x44m — 4 City Blocks, Streets & 2-Story NE HQ)
        //  - Ideal for HVT Hunt (05) & Urban Skirmish
        // =========================================================================
        private void BuildUrbanCrossroadsGeometry()
        {
            roomRoot = new GameObject("DummyWarMod_UrbanCrossroads");
            roomRoot.transform.position = RoomOrigin;

            const float W = 62f; // X: -31..+31
            const float D = 44f; // Z: -22..+22
            const float H = 4.4f;
            const float T = 0.5f;
            const float BldgH = 2.40f;
            const float ParapetH = 1.24f;

            // Concrete sidewalks + intersecting asphalt streets
            AddBox("UrbanBase", new Vector3(0f, -0.35f, 0f), new Vector3(W + 2f, 0.7f, D + 2f), matFloor);
            AddBox("Street_WE", new Vector3(0f, 0.012f, 0f), new Vector3(W, 0.02f, 11.0f), matAsphalt, withCollider: false);
            AddBox("Street_NS", new Vector3(0f, 0.014f, 0f), new Vector3(11.0f, 0.02f, D), matAsphalt, withCollider: false);

            // Outer city perimeter walls
            AddBox("Perim_N", new Vector3(0f, H * 0.5f, D * 0.5f + T * 0.5f), new Vector3(W + T * 2f, H, T), matOuterWall);
            AddBox("Perim_S", new Vector3(0f, H * 0.5f, -D * 0.5f - T * 0.5f), new Vector3(W + T * 2f, H, T), matOuterWall);
            AddBox("Perim_W", new Vector3(-W * 0.5f - T * 0.5f, H * 0.5f, 0f), new Vector3(T, H, D), matOuterWall);
            AddBox("Perim_E", new Vector3(W * 0.5f + T * 0.5f, H * 0.5f, 0f), new Vector3(T, H, D), matOuterWall);

            // Central Intersection Roundabout Barricade & Wrecked Vehicles
            AddBox("CenterMonument", new Vector3(0f, 1.05f, 0f), new Vector3(2.8f, 2.1f, 2.8f), matBarricade);
            AddBox("CenterSandbag_N", new Vector3(0f, ParapetH * 0.5f, 3.8f), new Vector3(3.4f, ParapetH, 0.75f), matSandbag);
            AddBox("CenterSandbag_S", new Vector3(0f, ParapetH * 0.5f, -3.8f), new Vector3(3.4f, ParapetH, 0.75f), matSandbag);
            AddBox("CenterSandbag_W", new Vector3(-3.8f, ParapetH * 0.5f, 0f), new Vector3(0.75f, ParapetH, 3.4f), matSandbag);
            AddBox("CenterSandbag_E", new Vector3(3.8f, ParapetH * 0.5f, 0f), new Vector3(0.75f, ParapetH, 3.4f), matSandbag);
            AddRoofBox("StreetWreck_W", new Vector3(-16.0f, 0.95f, -1.8f), new Vector3(4.6f, 1.9f, 2.2f), matContainer);
            AddRoofBox("StreetWreck_E", new Vector3(16.0f, 0.95f, 1.8f), new Vector3(4.6f, 1.9f, 2.2f), matContainer);

            // Helper to build a modular corner city building (16m x 10m) with 3 wide 3.2m doors, windows & interior drywall
            void BuildCornerBlock(string tag, float cx, float cz, Material wallMat, bool has2ndFloor)
            {
                float xMin = cx - 8f, xMax = cx + 8f;
                float zMin = cz - 5f, zMax = cz + 5f;
                float wallH = has2ndFloor ? 2.20f : BldgH;
                const float wt = 0.36f;

                // West wall: 3.2m doorway at cz
                AddBox($"{tag}_WN", new Vector3(xMin, wallH * 0.5f, cz + 3.3f), new Vector3(wt, wallH, 3.4f), wallMat);
                AddBox($"{tag}_WS", new Vector3(xMin, wallH * 0.5f, cz - 3.3f), new Vector3(wt, wallH, 3.4f), wallMat);
                // East wall: 3.2m doorway at cz
                AddBox($"{tag}_EN", new Vector3(xMax, wallH * 0.5f, cz + 3.3f), new Vector3(wt, wallH, 3.4f), wallMat);
                AddBox($"{tag}_ES", new Vector3(xMax, wallH * 0.5f, cz - 3.3f), new Vector3(wt, wallH, 3.4f), wallMat);
                // Street-facing horizontal wall: doorway + breached window; outer wall: solid with center window
                float streetZ = cz > 0f ? zMin : zMax;
                float outerZ = cz > 0f ? zMax : zMin;
                AddBox($"{tag}_StrW", new Vector3(cx - 5.8f, wallH * 0.5f, streetZ), new Vector3(4.4f, wallH, wt), wallMat);
                AddBox($"{tag}_StrM", new Vector3(cx + 0.4f, wallH * 0.5f, streetZ), new Vector3(1.6f, wallH, wt), wallMat);
                AddLowWindowZ($"{tag}_StrWin", cx + 3.2f, streetZ, 3.8f, wt, 0f, wallH, wallMat);
                AddBox($"{tag}_StrE", new Vector3(cx + 6.55f, wallH * 0.5f, streetZ), new Vector3(2.9f, wallH, wt), wallMat);

                AddBox($"{tag}_OutW", new Vector3(cx - 4.8f, wallH * 0.5f, outerZ), new Vector3(6.4f, wallH, wt), wallMat);
                AddLowWindowZ($"{tag}_OutWin", cx, outerZ, 3.2f, wt, 0f, wallH, wallMat);
                AddBox($"{tag}_OutE", new Vector3(cx + 4.8f, wallH * 0.5f, outerZ), new Vector3(6.4f, wallH, wt), wallMat);

                // Interior penetrable drywall partition + crate cover (leaves >=3.4m wide pass)
                AddBox($"DrywallPartition_{tag}", new Vector3(cx, wallH * 0.5f, cz + (cz > 0f ? 2.1f : -2.1f)), new Vector3(0.22f, wallH, 5.4f), matDrywall);
                AddBox($"{tag}_Crate", new Vector3(cx - 3.2f, 0.56f, cz), new Vector3(1.4f, 1.12f, 1.8f), matCrate);

                if (has2ndFloor)
                {
                    const float f2 = 2.40f;
                    AddBox($"{tag}_Floor2Slab", new Vector3(cx, f2 - 0.10f, cz), new Vector3(16.4f, 0.20f, 10.4f), matInnerWall);
                    // East exterior landing + smooth 6.8m 19.4 deg stair-ramp along East alley (X=+25.6)
                    AddBox($"{tag}_TerraceE", new Vector3(xMax + 1.8f, f2 - 0.10f, zMax - 1.6f), new Vector3(3.6f, 0.20f, 3.4f), matBarricade);
                    AddRamp($"{tag}_RampE", new Vector3(xMax + 1.8f, 0f, zMin + 0.2f), new Vector3(xMax + 1.8f, f2, zMax - 3.3f), 3.2f, 0.34f, matBarricade);
                    // 2nd floor waist-high parapets (leaves 3.4m wide East entry onto terrace)
                    AddBox($"{tag}_F2_W", new Vector3(xMin + 0.2f, f2 + ParapetH * 0.5f, cz), new Vector3(0.4f, ParapetH, 9.6f), wallMat);
                    AddBox($"{tag}_F2_S", new Vector3(cx, f2 + ParapetH * 0.5f, zMin + 0.2f), new Vector3(15.6f, ParapetH, 0.4f), wallMat);
                    AddBox($"{tag}_F2_N", new Vector3(cx, f2 + ParapetH * 0.5f, zMax - 0.2f), new Vector3(15.6f, ParapetH, 0.4f), wallMat);
                    AddBox($"{tag}_F2_E", new Vector3(xMax - 0.2f, f2 + ParapetH * 0.5f, zMin + 3.0f), new Vector3(0.4f, ParapetH, 6.0f), wallMat);
                    AddBox($"{tag}_F2_Desk", new Vector3(cx, f2 + 0.58f, cz), new Vector3(1.8f, 1.16f, 1.6f), matCrate);
                    AddCover(new Vector3(xMin + 1.1f, f2, cz), Vector3.left, low: true);
                    AddCover(new Vector3(cx - 2.0f, f2, zMin + 1.1f), Vector3.back, low: true);
                    AddCover(new Vector3(cx + 2.5f, f2, zMin + 1.1f), Vector3.back, low: true);
                }
                else
                {
                    AddRoofBox($"{tag}_Roof", new Vector3(cx, wallH + 0.16f, cz), new Vector3(16.6f, 0.32f, 10.6f), matRoof);
                }

                AddCover(new Vector3(cx + 3.2f, 0f, streetZ + (cz > 0f ? 1.0f : -1.0f)), cz > 0f ? Vector3.back : Vector3.forward, low: true);
                AddCover(new Vector3(cx - 2.0f, 0f, cz), Vector3.right, low: true);
                AddCover(new Vector3(cx - 4.4f, 0f, cz), Vector3.left, low: true);
            }

            BuildCornerBlock("Block_NW", -16f, 12f, matBrick, has2ndFloor: false);
            BuildCornerBlock("Block_SW", -16f, -12f, matInnerWall, has2ndFloor: false);
            BuildCornerBlock("Block_SE", 16f, -12f, matOuterWall, has2ndFloor: false);
            BuildCornerBlock("Block_NE_HQ", 16f, 12f, matBrick, has2ndFloor: true);

            // Intersection CoverPoints
            AddCover(new Vector3(0f, 0f, 4.9f), Vector3.back, low: true);
            AddCover(new Vector3(0f, 0f, -4.9f), Vector3.forward, low: true);
            AddCover(new Vector3(-4.9f, 0f, 0f), Vector3.right, low: true);
            AddCover(new Vector3(4.9f, 0f, 0f), Vector3.left, low: true);
            AddCover(new Vector3(-16f, 0f, 0.1f), Vector3.right, low: false);
            AddCover(new Vector3(16f, 0f, -0.1f), Vector3.left, low: false);
        }

        // =========================================================================
        //  MAP 6: WAREHOUSE DEPOT (58x40m — Industrial Hangar, Catwalk & 3 Sectors)
        //  - Ideal for Demolition Raid (07) & 3-Zone Domination (09)
        // =========================================================================
        private void BuildWarehouseDepotGeometry()
        {
            roomRoot = new GameObject("DummyWarMod_WarehouseDepot");
            roomRoot.transform.position = RoomOrigin;

            const float W = 58f; // X: -29..+29
            const float D = 40f; // Z: -20..+20
            const float H = 4.4f;
            const float T = 0.5f;
            const float HallH = 3.8f;
            const float CatwalkH = 1.40f;
            const float ParapetH = 1.22f;

            // Industrial concrete compound floor + hall floor contrast
            AddBox("DepotGround", new Vector3(0f, -0.35f, 0f), new Vector3(W + 2f, 0.7f, D + 2f), matAsphalt);
            AddBox("HangarFloor", new Vector3(0f, 0.012f, 0f), new Vector3(30.0f, 0.02f, 26.0f), matFloor, withCollider: false);

            // Outer industrial compound walls
            AddBox("Perim_N", new Vector3(0f, H * 0.5f, D * 0.5f + T * 0.5f), new Vector3(W + T * 2f, H, T), matOuterWall);
            AddBox("Perim_S", new Vector3(0f, H * 0.5f, -D * 0.5f - T * 0.5f), new Vector3(W + T * 2f, H, T), matOuterWall);
            AddBox("Perim_W", new Vector3(-W * 0.5f - T * 0.5f, H * 0.5f, 0f), new Vector3(T, H, D), matOuterWall);
            AddBox("Perim_E", new Vector3(W * 0.5f + T * 0.5f, H * 0.5f, 0f), new Vector3(T, H, D), matOuterWall);

            // MAIN WAREHOUSE HALL (X: -15..+15, Z: -13..+13) — 6 wide 4.0m truck bay doors!
            const float wt = 0.40f;
            for (int xs = -1; xs <= 1; xs += 2)
            {
                string ew = xs < 0 ? "W" : "E";
                float x = xs * 15.0f;
                // Wide truck bay doors at Z = +5.5 (3.5..7.5) and Z = -5.5 (-7.5..-3.5)
                AddBox($"Hall_{ew}_N", new Vector3(x, HallH * 0.5f, 10.25f), new Vector3(wt, HallH, 5.5f), matBarricade);
                AddBox($"Hall_{ew}_Mid", new Vector3(x, HallH * 0.5f, 0f), new Vector3(wt, HallH, 7.0f), matBarricade);
                AddBox($"Hall_{ew}_S", new Vector3(x, HallH * 0.5f, -10.25f), new Vector3(wt, HallH, 5.5f), matBarricade);
            }
            for (int zs = -1; zs <= 1; zs += 2)
            {
                string ns = zs > 0 ? "N" : "S";
                float z = zs * 13.0f;
                // Wide 4.0m center door at X = -2.0..+2.0
                AddBox($"Hall_{ns}_W", new Vector3(-8.5f, HallH * 0.5f, z), new Vector3(13.0f, HallH, wt), matBarricade);
                AddBox($"Hall_{ns}_E", new Vector3(8.5f, HallH * 0.5f, z), new Vector3(13.0f, HallH, wt), matBarricade);
            }

            // Elevated North Catwalk & Loading Platform (X: -6..+6, Z: +8.5..+12.6, y=1.40m) with dual 4.0m 19.3 deg ramps
            AddBox("Catwalk_Deck", new Vector3(0f, CatwalkH * 0.5f, 10.55f), new Vector3(12.0f, CatwalkH, 4.1f), matBarricade);
            AddRamp("Catwalk_RampW", new Vector3(-10.0f, 0f, 10.55f), new Vector3(-6.0f, CatwalkH, 10.55f), 3.0f, 0.34f, matDarkWood);
            AddRamp("Catwalk_RampE", new Vector3(10.0f, 0f, 10.55f), new Vector3(6.0f, CatwalkH, 10.55f), 3.0f, 0.34f, matDarkWood);
            AddBox("Catwalk_Rail", new Vector3(0f, CatwalkH + ParapetH * 0.5f, 8.7f), new Vector3(11.4f, ParapetH, 0.40f), matSandbag);

            // Interior Industrial Cargo Containers & Shelving Racks (clear >=3.4m aisles + ammo dump bays at (-6.5,+4.5) & (+6.5,-4.5)!)
            AddRoofBox("HangarContainer_NW", new Vector3(-9.5f, 1.25f, 1.2f), new Vector3(4.6f, 2.5f, 2.2f), matContainer);
            AddRoofBox("HangarContainer_SE", new Vector3(9.5f, 1.25f, -1.2f), new Vector3(4.6f, 2.5f, 2.2f), matContainer);
            AddRoofBox("HangarContainer_SW", new Vector3(-8.0f, 1.25f, -8.5f), new Vector3(5.2f, 2.5f, 2.2f), matBrick);
            AddRoofBox("HangarContainer_NE", new Vector3(8.0f, 1.25f, 4.5f), new Vector3(5.2f, 2.5f, 2.2f), matBrick);

            // Center tactical crate stacks & forklift blocks (keep (0,0) clear around crates)
            AddBox("HangarRack_N", new Vector3(0f, 0.65f, 3.2f), new Vector3(3.6f, 1.30f, 1.2f), matCrate);
            AddBox("HangarRack_S", new Vector3(0f, 0.65f, -3.2f), new Vector3(3.6f, 1.30f, 1.2f), matCrate);
            AddBox("HangarRack_SouthMid", new Vector3(0f, 0.65f, -9.0f), new Vector3(4.2f, 1.30f, 1.4f), matCrate);

            // West Dock Yard (Zone A) & East Dispatch Yard (Zone C) cover
            AddBox("WestDock_SandbagN", new Vector3(-21.0f, ParapetH * 0.5f, 4.5f), new Vector3(0.85f, ParapetH, 3.8f), matSandbag);
            AddBox("WestDock_SandbagS", new Vector3(-21.0f, ParapetH * 0.5f, -4.5f), new Vector3(0.85f, ParapetH, 3.8f), matSandbag);
            AddRoofBox("WestDock_Container", new Vector3(-22.5f, 1.25f, 12.5f), new Vector3(5.6f, 2.5f, 2.4f), matContainer);
            AddBox("WestDock_Crate", new Vector3(-22.5f, 0.64f, -12.5f), new Vector3(3.2f, 1.28f, 1.8f), matCrate);

            AddBox("EastYard_SandbagN", new Vector3(21.0f, ParapetH * 0.5f, 4.5f), new Vector3(0.85f, ParapetH, 3.8f), matSandbag);
            AddBox("EastYard_SandbagS", new Vector3(21.0f, ParapetH * 0.5f, -4.5f), new Vector3(0.85f, ParapetH, 3.8f), matSandbag);
            AddRoofBox("EastYard_Container", new Vector3(22.5f, 1.25f, -12.5f), new Vector3(5.6f, 2.5f, 2.4f), matContainer);
            AddBox("EastYard_Crate", new Vector3(22.5f, 0.64f, 12.5f), new Vector3(3.2f, 1.28f, 1.8f), matCrate);

            // CoverPoints across West Dock, Hangar, Catwalk & East Yard
            AddCover(new Vector3(-22.0f, 0f, 4.5f), Vector3.right, low: true);
            AddCover(new Vector3(-22.0f, 0f, -4.5f), Vector3.right, low: true);
            AddCover(new Vector3(-19.9f, 0f, 4.5f), Vector3.left, low: true);
            AddCover(new Vector3(-19.9f, 0f, -4.5f), Vector3.left, low: true);
            AddCover(new Vector3(22.0f, 0f, 4.5f), Vector3.left, low: true);
            AddCover(new Vector3(22.0f, 0f, -4.5f), Vector3.left, low: true);
            AddCover(new Vector3(19.9f, 0f, 4.5f), Vector3.right, low: true);
            AddCover(new Vector3(19.9f, 0f, -4.5f), Vector3.right, low: true);
            AddCover(new Vector3(0f, 0f, 2.0f), Vector3.forward, low: true);
            AddCover(new Vector3(0f, 0f, -2.0f), Vector3.back, low: true);
            AddCover(new Vector3(-1.4f, 0f, 3.2f), Vector3.right, low: true);
            AddCover(new Vector3(1.4f, 0f, -3.2f), Vector3.left, low: true);
            AddCover(new Vector3(-6.2f, 0f, 1.2f), Vector3.right, low: false);
            AddCover(new Vector3(6.2f, 0f, -1.2f), Vector3.left, low: false);
            AddCover(new Vector3(-3.0f, CatwalkH, 9.8f), Vector3.back, low: true);
            AddCover(new Vector3(3.0f, CatwalkH, 9.8f), Vector3.back, low: true);
            AddCover(new Vector3(0f, 0f, -7.8f), Vector3.forward, low: true);
        }

        private bool ValidateExtraArenaNavMesh(PendingArenaKind kind, out bool centerOk, out bool westOk, out bool eastOk, out bool northOk, out bool southOk, out bool pathWE, out bool pathElev)
        {
            centerOk = westOk = eastOk = northOk = southOk = pathWE = false;
            pathElev = true;
            NavMeshHit westHit, eastHit, elevHit;

            Vector3 westPt, eastPt, elevPt, northPt, southPt;
            switch (kind)
            {
                case PendingArenaKind.AssaultHouse:
                    westPt = RoomOrigin + new Vector3(-22.5f, 0.2f, 0f);
                    eastPt = RoomOrigin + new Vector3(22.5f, 0.2f, 0f);
                    elevPt = RoomOrigin + new Vector3(-1.8f, 2.50f, 0f); // 2nd-floor Command HQ!
                    northPt = RoomOrigin + new Vector3(0f, 0.2f, 16.5f);
                    southPt = RoomOrigin + new Vector3(0f, 0.2f, -16.5f);
                    break;
                case PendingArenaKind.HighwayCheckpoint:
                    westPt = RoomOrigin + new Vector3(-27.0f, 0.2f, 0f);
                    eastPt = RoomOrigin + new Vector3(27.0f, 0.2f, 0f);
                    elevPt = RoomOrigin + new Vector3(17.5f, 1.60f, 11.5f); // Overwatch tower deck!
                    northPt = RoomOrigin + new Vector3(2.0f, 0.2f, 11.5f);  // Inside guardhouse!
                    southPt = RoomOrigin + new Vector3(0f, 0.2f, -9.8f);
                    break;
                case PendingArenaKind.UrbanCrossroads:
                    westPt = RoomOrigin + new Vector3(-26.5f, 0.2f, 0f);
                    eastPt = RoomOrigin + new Vector3(26.5f, 0.2f, 0f);
                    elevPt = RoomOrigin + new Vector3(13.5f, 2.45f, 12.0f); // NE 2nd-floor HQ!
                    northPt = RoomOrigin + new Vector3(0f, 0.2f, 16.0f);
                    southPt = RoomOrigin + new Vector3(0f, 0.2f, -16.0f);
                    break;
                case PendingArenaKind.WarehouseDepot:
                    westPt = RoomOrigin + new Vector3(-24.5f, 0.2f, 0f);
                    eastPt = RoomOrigin + new Vector3(24.5f, 0.2f, 0f);
                    elevPt = RoomOrigin + new Vector3(0f, 1.45f, 10.55f); // North Catwalk!
                    northPt = RoomOrigin + new Vector3(0f, 0.2f, 16.5f);
                    southPt = RoomOrigin + new Vector3(0f, 0.2f, -16.5f);
                    break;
                default:
                    return false;
            }

            westOk = NavMesh.SamplePosition(westPt, out westHit, 3f, -1);
            eastOk = NavMesh.SamplePosition(eastPt, out eastHit, 3f, -1);
            centerOk = NavMesh.SamplePosition(elevPt, out elevHit, 2.5f, -1);
            northOk = NavMesh.SamplePosition(northPt, out _, 3f, -1);
            southOk = NavMesh.SamplePosition(southPt, out _, 3f, -1);

            if (westOk && eastOk)
            {
                NavMeshPath p1 = new NavMeshPath();
                pathWE = NavMesh.CalculatePath(westHit.position, eastHit.position, -1, p1)
                    && p1.status == NavMeshPathStatus.PathComplete;
            }
            if (westOk && centerOk)
            {
                NavMeshPath p2 = new NavMeshPath();
                pathElev = NavMesh.CalculatePath(westHit.position, elevHit.position, -1, p2)
                    && p2.status == NavMeshPathStatus.PathComplete;
            }
            return true;
        }

        private static void GetExtraArenaSkirmishSpawn(
            PendingArenaKind kind, int team, int index,
            out Vector3 worldPos, out float yawDeg, out CombatBrain.Role role, out Vector3 laneObj)
        {
            float sx = GetArenaSpawnX(kind);
            float zSpan = kind == PendingArenaKind.UrbanCrossroads ? 15f : 12f;
            int row = index % 8;
            float zOff = ((row / 7f) * 2f - 1f) * zSpan;
            float xOff = (team == 0 ? -sx : sx) + (index >= 8 ? (team == 0 ? -2.0f : 2.0f) : 0f);
            worldPos = RoomOrigin + new Vector3(xOff, 0.05f, zOff);
            yawDeg = team == 0 ? 90f : -90f;
            role = index == 0 ? CombatBrain.Role.Commander
                : (index % 6 == 5 ? CombatBrain.Role.Medic
                : (index % 4 == 2 ? CombatBrain.Role.Gunner : CombatBrain.Role.Rifleman));

            float objY = kind == PendingArenaKind.AssaultHouse && (index % 3 == 0) ? 2.50f : 0.05f;
            laneObj = RoomOrigin + new Vector3(team == 0 ? 2f : -2f, objY, zOff * 0.45f);
        }
    }
}
