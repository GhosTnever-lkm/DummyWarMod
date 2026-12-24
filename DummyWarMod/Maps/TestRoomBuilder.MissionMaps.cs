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
        public const string WarfaceNeonSceneId = "WarfaceNeon";
        public const string BattlefieldArenaSceneId = "BattlefieldArena";
        public const string MirageCs2SceneId = "MirageCs2";

        public static bool IsExternalArena(PendingArenaKind kind) =>
            kind == PendingArenaKind.WarfaceNeon
            || kind == PendingArenaKind.BattlefieldArena
            || kind == PendingArenaKind.MirageCs2;

        public static PendingArenaKind ToArenaKind(MissionMapKind map)
        {
            switch (map)
            {
                case MissionMapKind.TrenchRedoubt: return PendingArenaKind.TrenchRedoubt;
                case MissionMapKind.AssaultHouse: return PendingArenaKind.AssaultHouse;
                case MissionMapKind.HighwayCheckpoint: return PendingArenaKind.HighwayCheckpoint;
                case MissionMapKind.UrbanCrossroads: return PendingArenaKind.UrbanCrossroads;
                case MissionMapKind.WarehouseDepot: return PendingArenaKind.WarehouseDepot;
                case MissionMapKind.Labyrinth: return PendingArenaKind.Labyrinth;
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
                case PendingArenaKind.Labyrinth: return LabyrinthSceneId;
                case PendingArenaKind.WarfaceNeon: return WarfaceNeonSceneId;
                case PendingArenaKind.BattlefieldArena: return BattlefieldArenaSceneId;
                case PendingArenaKind.MirageCs2: return MirageCs2SceneId;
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
            if (scene == LabyrinthSceneId) { kind = PendingArenaKind.Labyrinth; return true; }
            if (scene == WarfaceNeonSceneId) { kind = PendingArenaKind.WarfaceNeon; return true; }
            if (scene == BattlefieldArenaSceneId) { kind = PendingArenaKind.BattlefieldArena; return true; }
            if (scene == MirageCs2SceneId) { kind = PendingArenaKind.MirageCs2; return true; }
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

        public static float GetArenaSpawnX(PendingArenaKind kind)
        {
            switch (kind)
            {
                case PendingArenaKind.TrenchRedoubt: return TrenchSpawnXOffset;
                case PendingArenaKind.AssaultHouse: return 25.0f;
                case PendingArenaKind.HighwayCheckpoint: return 28.5f;
                case PendingArenaKind.UrbanCrossroads: return 28.5f;
                case PendingArenaKind.WarehouseDepot: return 26.5f;
                case PendingArenaKind.Labyrinth: return LabyrinthLayout.SpawnX;
                case PendingArenaKind.WarfaceNeon: return 22.0f;
                case PendingArenaKind.BattlefieldArena: return 20.0f;
                case PendingArenaKind.MirageCs2: return 28.0f;
                default: return SpawnXOffset;
            }
        }

        private static Vector3 GetArenaNavBounds(PendingArenaKind kind)
        {
            switch (kind)
            {
                case PendingArenaKind.TrenchRedoubt: return new Vector3(68f, 16f, 48f);
                case PendingArenaKind.AssaultHouse: return new Vector3(70f, 18f, 56f);
                case PendingArenaKind.HighwayCheckpoint: return new Vector3(78f, 16f, 52f);
                case PendingArenaKind.UrbanCrossroads: return new Vector3(78f, 18f, 58f);
                case PendingArenaKind.WarehouseDepot: return new Vector3(74f, 16f, 56f);
                case PendingArenaKind.Labyrinth: return new Vector3(72f, 12f, 48f);
                case PendingArenaKind.WarfaceNeon: return new Vector3(72f, 20f, 50f);
                case PendingArenaKind.BattlefieldArena: return new Vector3(84f, 34f, 60f);
                case PendingArenaKind.MirageCs2: return new Vector3(136f, 38f, 136f);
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
                    return new[] { new Vector3(-18f, 3.8f, 0f), new Vector3(0f, 4.6f, 0f), new Vector3(18f, 3.8f, 0f) };
                case PendingArenaKind.HighwayCheckpoint:
                    return new[] { new Vector3(-18f, 4.2f, 0f), new Vector3(2f, 3.8f, 12f), new Vector3(18f, 4.2f, 0f) };
                case PendingArenaKind.UrbanCrossroads:
                    return new[] { new Vector3(-16f, 4.2f, 0f), new Vector3(0f, 4.6f, 0f), new Vector3(16f, 4.6f, 13f) };
                case PendingArenaKind.WarehouseDepot:
                    return new[] { new Vector3(-20f, 4.0f, 0f), new Vector3(0f, 4.4f, 0f), new Vector3(20f, 4.0f, 0f) };
                case PendingArenaKind.Labyrinth:
                    return new[] { new Vector3(-20f, 4.6f, 0f), new Vector3(0f, 5.0f, 0f), new Vector3(20f, 4.6f, 0f) };
                case PendingArenaKind.WarfaceNeon:
                    return new[] { new Vector3(-18f, 6.0f, 0f), new Vector3(0f, 6.5f, 0f), new Vector3(18f, 6.0f, 0f) };
                case PendingArenaKind.BattlefieldArena:
                    return new[] { new Vector3(-18f, 8.0f, 0f), new Vector3(0f, 9.0f, 0f), new Vector3(18f, 8.0f, 0f) };
                case PendingArenaKind.MirageCs2:
                    return new[] { new Vector3(-22f, 8.0f, 0f), new Vector3(0f, 9.0f, 0f), new Vector3(22f, 8.0f, 0f) };
                default:
                    return new[] { new Vector3(-11f, 3.45f, 0f), new Vector3(0f, 3.45f, 0f), new Vector3(11f, 3.45f, 0f) };
            }
        }

        // =========================================================================
        //  MAP 3: ASSAULT HOUSE (58x44m — 2-Story Fortified Mansion Estate, 16+ Rooms!)
        //  - 1st Floor (24x22m, y=0..2.35m): 9 interconnected furnished rooms!
        //    Hallway, Living Room, Study, Atrium, Kitchen, Dining, Comms, East Hall, Armory
        //  - 2nd Floor (y=2.60m): 2 stepped 18.9 deg staircases -> Command HQ + NW/SW Posts + Balconies
        //  - Estate Yard: Green lawns, paved driveway & walkways, Gatehouse (2 rooms), Garage (2 bays),
        //    2 detailed military trucks, sandbag emplacements, street lamps & perimeter trees!
        // =========================================================================
        private void BuildAssaultHouseGeometry()
        {
            roomRoot = new GameObject("DummyWarMod_AssaultHouse");
            roomRoot.transform.position = RoomOrigin;

            const float W = 58f;       // X: -29..+29
            const float D = 44f;       // Z: -22..+22
            const float PerimH = 3.8f;
            const float T = 0.45f;
            const float Floor2H = 2.60f; // Slab top; bottom = 2.35m (> 1.80m NavMesh agentHeight!)
            const float SlabT = 0.25f;
            const float GfH = 2.35f;
            const float ParapetH = 1.20f;
            const float WT = 0.34f;

            // --- TERRAIN & LANDSCAPING (Grass lawns, stone patio, paved driveway + curbs) ---
            AddBox("EstateLawn", new Vector3(0f, -0.35f, 0f), new Vector3(W + 2f, 0.7f, D + 2f), matGrass);
            AddBox("HousePatio", new Vector3(0f, 0.01f, 0f), new Vector3(27.0f, 0.02f, 25.0f), matConcreteTile, withCollider: false);
            AddBox("MainFloor_TileHall", new Vector3(0f, 0.016f, 0f), new Vector3(23.6f, 0.02f, 7.6f), matTileFloor, withCollider: false);
            AddBox("MainFloor_WoodNorth", new Vector3(0f, 0.016f, 7.3f), new Vector3(23.6f, 0.02f, 7.0f), matWoodPlank, withCollider: false);
            AddBox("MainFloor_WoodSouth", new Vector3(0f, 0.016f, -7.3f), new Vector3(23.6f, 0.02f, 7.0f), matWoodPlank, withCollider: false);

            // West paved asphalt driveway with curbs & dashed center line
            AddBox("Driveway_W", new Vector3(-20.8f, 0.014f, 0f), new Vector3(16.4f, 0.02f, 7.4f), matAsphalt, withCollider: false);
            AddBox("Driveway_CurbN", new Vector3(-20.8f, 0.06f, 3.85f), new Vector3(16.4f, 0.12f, 0.28f), matCurb, withCollider: false);
            AddBox("Driveway_CurbS", new Vector3(-20.8f, 0.06f, -3.85f), new Vector3(16.4f, 0.12f, 0.28f), matCurb, withCollider: false);
            // East stone garden path
            AddBox("GardenPath_E", new Vector3(20.8f, 0.014f, 0f), new Vector3(16.4f, 0.02f, 5.2f), matConcreteTile, withCollider: false);

            // Outer estate brick/stone compound perimeter walls with decorative pillars
            AddBox("Perim_N", new Vector3(0f, PerimH * 0.5f, D * 0.5f + T * 0.5f), new Vector3(W + T * 2f, PerimH, T), matOuterWall);
            AddBox("Perim_S", new Vector3(0f, PerimH * 0.5f, -D * 0.5f - T * 0.5f), new Vector3(W + T * 2f, PerimH, T), matOuterWall);
            AddBox("Perim_W", new Vector3(-W * 0.5f - T * 0.5f, PerimH * 0.5f, 0f), new Vector3(T, PerimH, D), matOuterWall);
            AddBox("Perim_E", new Vector3(W * 0.5f + T * 0.5f, PerimH * 0.5f, 0f), new Vector3(T, PerimH, D), matOuterWall);
            for (int px = -24; px <= 24; px += 12)
            {
                AddBox($"PerimCap_N_{px}", new Vector3(px, PerimH * 0.5f, D * 0.5f), new Vector3(0.7f, PerimH + 0.25f, 0.7f), matCurb, withCollider: false);
                AddBox($"PerimCap_S_{px}", new Vector3(px, PerimH * 0.5f, -D * 0.5f), new Vector3(0.7f, PerimH + 0.25f, 0.7f), matCurb, withCollider: false);
            }

            // =========================================================================
            //  GROUND FLOOR OF 2-STORY MANSION (X: -12..+12, Z: -11..+11) — 9 ROOMS!
            // =========================================================================
            // Exterior West Facade (X = -12): Grand 3.2m front door at Z=0 + framed windows at Z=+-7.2
            AddBox("GF_W_N1", new Vector3(-12f, GfH * 0.5f, 9.8f), new Vector3(WT, GfH, 2.4f), matBrick);
            AddLowWindowX("GF_W_WinN", -12f, 7.2f, 2.8f, WT, 0f, GfH, matBrick);
            AddBox("GF_W_N2", new Vector3(-12f, GfH * 0.5f, 3.7f), new Vector3(WT, GfH, 4.2f), matBrick);
            AddRoofBox("GF_W_DoorLintel", new Vector3(-12f, GfH - 0.12f, 0f), new Vector3(WT, 0.24f, 3.2f), matCurb);
            AddBox("GF_W_S2", new Vector3(-12f, GfH * 0.5f, -3.7f), new Vector3(WT, GfH, 4.2f), matBrick);
            AddLowWindowX("GF_W_WinS", -12f, -7.2f, 2.8f, WT, 0f, GfH, matBrick);
            AddBox("GF_W_S1", new Vector3(-12f, GfH * 0.5f, -9.8f), new Vector3(WT, GfH, 2.4f), matBrick);
            // West front entrance portico columns (decorative)
            AddBox("PorchCol_N", new Vector3(-13.4f, GfH * 0.5f, 2.1f), new Vector3(0.36f, GfH, 0.36f), matCurb, withCollider: false);
            AddBox("PorchCol_S", new Vector3(-13.4f, GfH * 0.5f, -2.1f), new Vector3(0.36f, GfH, 0.36f), matCurb, withCollider: false);
            AddRoofBox("PorchCanopy", new Vector3(-12.8f, GfH + 0.08f, 0f), new Vector3(1.8f, 0.22f, 5.2f), matRoof);

            // Exterior East Facade (X = +12): 3.2m rear door at Z=0 + framed windows at Z=+-7.2
            AddBox("GF_E_N1", new Vector3(12f, GfH * 0.5f, 9.8f), new Vector3(WT, GfH, 2.4f), matBrick);
            AddLowWindowX("GF_E_WinN", 12f, 7.2f, 2.8f, WT, 0f, GfH, matBrick);
            AddBox("GF_E_N2", new Vector3(12f, GfH * 0.5f, 3.7f), new Vector3(WT, GfH, 4.2f), matBrick);
            AddRoofBox("GF_E_DoorLintel", new Vector3(12f, GfH - 0.12f, 0f), new Vector3(WT, 0.24f, 3.2f), matCurb);
            AddBox("GF_E_S2", new Vector3(12f, GfH * 0.5f, -3.7f), new Vector3(WT, GfH, 4.2f), matBrick);
            AddLowWindowX("GF_E_WinS", 12f, -7.2f, 2.8f, WT, 0f, GfH, matBrick);
            AddBox("GF_E_S1", new Vector3(12f, GfH * 0.5f, -9.8f), new Vector3(WT, GfH, 2.4f), matBrick);

            // Exterior North & South Facades (Z = +-11): Side doors at X=-6.8 (3.0m) + windows at X=0 and X=+7.8
            for (int zs = -1; zs <= 1; zs += 2)
            {
                string ns = zs > 0 ? "N" : "S";
                float z = zs * 11.0f;
                AddBox($"GF_{ns}_W1", new Vector3(-10.15f, GfH * 0.5f, z), new Vector3(3.7f, GfH, WT), matBrick);
                // Side 3.0m door X=-8.3..-5.3
                AddRoofBox($"GF_{ns}_DoorLintel", new Vector3(-6.8f, GfH - 0.12f, z), new Vector3(3.0f, 0.24f, WT), matCurb);
                AddBox($"GF_{ns}_M1", new Vector3(-3.35f, GfH * 0.5f, z), new Vector3(3.9f, GfH, WT), matBrick);
                AddLowWindowZ($"GF_{ns}_WinC", 0f, z, 2.8f, WT, 0f, GfH, matBrick);
                AddBox($"GF_{ns}_M2", new Vector3(3.9f, GfH * 0.5f, z), new Vector3(5.0f, GfH, WT), matBrick);
                AddLowWindowZ($"GF_{ns}_WinE", 7.8f, z, 2.8f, WT, 0f, GfH, matBrick);
                AddBox($"GF_{ns}_E1", new Vector3(10.6f, GfH * 0.5f, z), new Vector3(2.8f, GfH, WT), matBrick);
            }

            // INTERIOR 3x3 ROOM GRID (9 distinct interconnected rooms! All doors 3.0m wide!)
            // Vertical interior partitions at X = -4.2 and X = +4.2
            AddWallWithDoorX("DrywallPartition_W_N", -4.2f, 3.8f, 10.8f, 7.3f, 3.0f, 0f, GfH, 0.22f, matPlaster);
            AddWallWithDoorX("DrywallPartition_W_C", -4.2f, -3.8f, 3.8f, 0.0f, 3.2f, 0f, GfH, 0.22f, matPlaster);
            AddWallWithDoorX("DrywallPartition_W_S", -4.2f, -10.8f, -3.8f, -7.3f, 3.0f, 0f, GfH, 0.22f, matPlaster);

            AddWallWithDoorX("WoodPartition_E_N", 4.2f, 3.8f, 10.8f, 7.3f, 3.0f, 0f, GfH, 0.22f, matPlaster);
            AddWallWithDoorX("WoodPartition_E_C", 4.2f, -3.8f, 3.8f, 0.0f, 3.2f, 0f, GfH, 0.22f, matPlaster);
            AddWallWithDoorX("WoodPartition_E_S", 4.2f, -10.8f, -3.8f, -7.3f, 3.0f, 0f, GfH, 0.22f, matPlaster);

            // Horizontal interior partitions at Z = +3.8 and Z = -3.8
            AddWallWithDoorZ("DrywallPartition_N_W", 3.8f, -11.8f, -4.3f, -8.0f, 3.0f, 0f, GfH, 0.22f, matPlaster);
            AddWallWithDoorZ("DrywallPartition_N_C", 3.8f, -4.1f, 4.1f, 0.0f, 3.0f, 0f, GfH, 0.22f, matPlaster);
            AddWallWithDoorZ("DrywallPartition_N_E", 3.8f, 4.3f, 11.8f, 8.0f, 3.0f, 0f, GfH, 0.22f, matPlaster);

            AddWallWithDoorZ("DrywallPartition_S_W", -3.8f, -11.8f, -4.3f, -8.0f, 3.0f, 0f, GfH, 0.22f, matPlaster);
            AddWallWithDoorZ("DrywallPartition_S_C", -3.8f, -4.1f, 4.1f, 0.0f, 3.0f, 0f, GfH, 0.22f, matPlaster);
            AddWallWithDoorZ("DrywallPartition_S_E", -3.8f, 4.3f, 11.8f, 8.0f, 3.0f, 0f, GfH, 0.22f, matPlaster);

            // --- GROUND FLOOR ROOM FURNISHINGS (Tactical cover + real room identity!) ---
            // Room 1 (West Foyer): reception counter
            AddDesk("GF_FoyerCounter", new Vector3(-7.6f, 0f, 1.8f), 1.2f, 2.2f, matWoodPlank);
            // Room 2 (NW Living Room): sofa + coffee table
            AddSofa("GF_LivingSofa", new Vector3(-8.4f, 0f, 8.8f), 0f);
            AddDesk("GF_LivingTable", new Vector3(-8.4f, 0f, 6.2f), 1.6f, 0.9f, matWoodPlank);
            // Room 3 (SW Study/Library): desk + bookcase
            AddDesk("GF_StudyDesk", new Vector3(-8.2f, 0f, -7.4f), 1.8f, 1.0f, matWoodPlank);
            AddShelfRack("GF_StudyShelf", new Vector3(-10.8f, 0f, -9.2f), 1.6f, 0.9f);
            // Room 4 (Central Atrium): fortified sandbag & crate barricade
            AddSandbagEmplacement("GF_AtriumBarricade", new Vector3(0.4f, 0f, 0f), 1.1f, 2.6f);
            // Room 5 (North Kitchen): kitchen island counter
            AddDesk("GF_KitchenIsland", new Vector3(0f, 0f, 7.5f), 3.0f, 1.1f, matTileFloor);
            // Room 6 (South Dining): long dining table
            AddDesk("GF_DiningTable", new Vector3(0f, 0f, -7.5f), 3.2f, 1.2f, matWoodPlank);
            // Room 7 (NE Comms/Server): server racks + radio desk
            AddServerRack("GF_Server1", new Vector3(10.6f, 0f, 9.2f), 1.2f, 1.0f);
            AddDesk("GF_CommsDesk", new Vector3(7.6f, 0f, 7.6f), 1.8f, 1.0f, matDarkMetal);
            // Room 8 (East Corridor): ammo crate cover
            AddBox("GF_EastCrate", new Vector3(8.0f, 0.56f, -1.6f), new Vector3(1.6f, 1.12f, 1.2f), matCrate);
            // Room 9 (SE Armory): weapons rack + crates
            AddShelfRack("GF_ArmoryRack", new Vector3(8.5f, 0f, -7.6f), 2.8f, 1.0f);

            // =========================================================================
            //  2ND FLOOR (y = 2.60m) + 2 STEPPED ARCHITECTURAL STAIRCASES (18.9 deg!)
            // =========================================================================
            AddBox("Floor2_MainSlab", new Vector3(0f, Floor2H - SlabT * 0.5f, 0f), new Vector3(24.6f, SlabT, 22.6f), matConcreteTile);
            AddBox("Floor2_WoodDeck", new Vector3(0f, Floor2H + 0.01f, 0f), new Vector3(23.6f, 0.02f, 21.6f), matWoodPlank, withCollider: false);
            // North & South landing terraces (X: +5.4..+12.2, Z: +-11.2..+-14.6)
            AddBox("Floor2_TerraceN", new Vector3(8.8f, Floor2H - SlabT * 0.5f, 12.8f), new Vector3(6.8f, SlabT, 3.6f), matConcreteTile);
            AddBox("Floor2_TerraceS", new Vector3(8.8f, Floor2H - SlabT * 0.5f, -12.8f), new Vector3(6.8f, SlabT, 3.6f), matConcreteTile);
            AddBox("TerracePillar_N", new Vector3(11.8f, Floor2H * 0.5f, 14.2f), new Vector3(0.42f, Floor2H, 0.42f), matCurb, withCollider: false);
            AddBox("TerracePillar_S", new Vector3(11.8f, Floor2H * 0.5f, -14.2f), new Vector3(0.42f, Floor2H, 0.42f), matCurb, withCollider: false);

            // TWO wide 3.0m architectural staircases (run = 7.6m, rise = 2.60m -> 18.9 deg!)
            AddStaircaseRamp("HouseStairs_North", new Vector3(-2.2f, 0f, 12.8f), new Vector3(5.4f, Floor2H, 12.8f), 3.0f, matCurb);
            AddStaircaseRamp("HouseStairs_South", new Vector3(-2.2f, 0f, -12.8f), new Vector3(5.4f, Floor2H, -12.8f), 3.0f, matCurb);

            // 2nd Floor Perimeter Parapets & Balcony Railings (wide 5.0m entry from terraces at X=+6.5..+11.5)
            AddBox("F2_Parapet_W", new Vector3(-11.9f, Floor2H + ParapetH * 0.5f, 0f), new Vector3(0.38f, ParapetH, 21.4f), matBrick);
            AddBox("F2_Parapet_E", new Vector3(11.9f, Floor2H + ParapetH * 0.5f, 0f), new Vector3(0.38f, ParapetH, 21.4f), matBrick);
            AddBox("F2_Parapet_N", new Vector3(-2.8f, Floor2H + ParapetH * 0.5f, 10.9f), new Vector3(18.2f, ParapetH, 0.38f), matBrick);
            AddBox("F2_Parapet_S", new Vector3(-2.8f, Floor2H + ParapetH * 0.5f, -10.9f), new Vector3(18.2f, ParapetH, 0.38f), matBrick);
            AddBox("F2_TerraceRail_N", new Vector3(8.8f, Floor2H + ParapetH * 0.5f, 14.4f), new Vector3(6.6f, ParapetH, 0.32f), matSandbag);
            AddBox("F2_TerraceRail_S", new Vector3(8.8f, Floor2H + ParapetH * 0.5f, -14.4f), new Vector3(6.6f, ParapetH, 0.32f), matSandbag);
            // Architectural corner towers
            AddPillar("F2_Tower_NW", new Vector3(-11.7f, Floor2H, 10.7f), 2.35f, 0.85f, matBrick);
            AddPillar("F2_Tower_SW", new Vector3(-11.7f, Floor2H, -10.7f), 2.35f, 0.85f, matBrick);
            AddPillar("F2_Tower_NE", new Vector3(11.7f, Floor2H, 10.7f), 2.35f, 0.85f, matBrick);
            AddPillar("F2_Tower_SE", new Vector3(11.7f, Floor2H, -10.7f), 2.35f, 0.85f, matBrick);

            // Room 10 (2nd Floor Central Command HQ, X: -4.4..+4.4, Z: -4.4..+4.4)
            const float HqH = 2.35f;
            AddBox("F2_HQ_WN", new Vector3(-4.4f, Floor2H + HqH * 0.5f, 3.0f), new Vector3(0.32f, HqH, 2.8f), matPlaster);
            AddLowWindowX("F2_HQ_WinW", -4.4f, 0f, 3.2f, 0.32f, Floor2H, HqH, matPlaster);
            AddBox("F2_HQ_WS", new Vector3(-4.4f, Floor2H + HqH * 0.5f, -3.0f), new Vector3(0.32f, HqH, 2.8f), matPlaster);
            AddBox("F2_HQ_EN", new Vector3(4.4f, Floor2H + HqH * 0.5f, 3.0f), new Vector3(0.32f, HqH, 2.8f), matPlaster);
            AddLowWindowX("F2_HQ_WinE", 4.4f, 0f, 3.2f, 0.32f, Floor2H, HqH, matPlaster);
            AddBox("F2_HQ_ES", new Vector3(4.4f, Floor2H + HqH * 0.5f, -3.0f), new Vector3(0.32f, HqH, 2.8f), matPlaster);
            AddWallWithDoorZ("F2_HQ_N", 4.4f, -4.4f, 4.4f, 0f, 3.2f, Floor2H, HqH, 0.32f, matPlaster);
            AddWallWithDoorZ("F2_HQ_S", -4.4f, -4.4f, 4.4f, 0f, 3.2f, Floor2H, HqH, 0.32f, matPlaster);
            AddRoofBox("F2_HQ_Roof", new Vector3(0f, Floor2H + HqH + 0.16f, 0f), new Vector3(9.6f, 0.32f, 9.6f), matRoof);
            AddDesk("F2_HQ_MapTable", new Vector3(0.8f, Floor2H, 0f), 1.4f, 2.4f, matWoodPlank);

            // Room 11 (2nd Floor NW Bedroom Post, X: -11.7..-5.8, Z: +4.6..+10.7)
            AddWallWithDoorX("F2_NW_E", -5.8f, 4.6f, 10.7f, 7.6f, 3.0f, Floor2H, HqH, 0.24f, matPlaster);
            AddWallWithDoorZ("F2_NW_S", 4.6f, -11.7f, -5.8f, -8.7f, 3.0f, Floor2H, HqH, 0.24f, matPlaster);
            AddRoofBox("F2_NW_Roof", new Vector3(-8.8f, Floor2H + HqH + 0.14f, 7.7f), new Vector3(6.4f, 0.28f, 6.4f), matRoof);
            AddBed("F2_NW_Bed", new Vector3(-9.8f, Floor2H, 8.8f), 90f);

            // Room 12 (2nd Floor SW Watch Office, X: -11.7..-5.8, Z: -10.7..-4.6)
            AddWallWithDoorX("F2_SW_E", -5.8f, -10.7f, -4.6f, -7.6f, 3.0f, Floor2H, HqH, 0.24f, matPlaster);
            AddWallWithDoorZ("F2_SW_N", -4.6f, -11.7f, -5.8f, -8.7f, 3.0f, Floor2H, HqH, 0.24f, matPlaster);
            AddRoofBox("F2_SW_Roof", new Vector3(-8.8f, Floor2H + HqH + 0.14f, -7.7f), new Vector3(6.4f, 0.28f, 6.4f), matRoof);
            AddDesk("F2_SW_Desk", new Vector3(-9.4f, Floor2H, -7.8f), 1.4f, 2.0f, matWoodPlank);

            // 2nd floor west balcony sandbags + east cover
            AddSandbagEmplacement("F2_WestSandbag", new Vector3(-10.8f, Floor2H, 0f), 0.85f, 3.4f);
            AddSandbagEmplacement("F2_EastSandbag", new Vector3(10.8f, Floor2H, 0f), 0.85f, 3.4f);

            // =========================================================================
            //  EXTERIOR ESTATE BUILDINGS & DETAILED VEHICLES
            // =========================================================================
            // Gatehouse (NW Yard, X: -24..-16.5, Z: +10.5..+17.5 — 2 rooms!)
            const float OutH = 2.45f;
            AddBox("Gatehouse_Floor", new Vector3(-20.25f, 0.015f, 14.0f), new Vector3(7.4f, 0.02f, 7.0f), matTileFloor, withCollider: false);
            AddBox("Gatehouse_N", new Vector3(-20.25f, OutH * 0.5f, 17.5f), new Vector3(7.5f, OutH, 0.32f), matPlasterSand);
            AddWallWithDoorZ("Gatehouse_S", 10.5f, -24.0f, -16.5f, -20.2f, 3.0f, 0f, OutH, 0.32f, matPlasterSand);
            AddWallWithDoorX("Gatehouse_E", -16.5f, 10.5f, 17.5f, 14.0f, 3.0f, 0f, OutH, 0.32f, matPlasterSand);
            AddLowWindowX("Gatehouse_WinW", -24.0f, 14.0f, 3.0f, 0.32f, 0f, OutH, matPlasterSand);
            AddBox("Gatehouse_WN", new Vector3(-24.0f, OutH * 0.5f, 16.5f), new Vector3(0.32f, OutH, 2.0f), matPlasterSand);
            AddBox("Gatehouse_WS", new Vector3(-24.0f, OutH * 0.5f, 11.5f), new Vector3(0.32f, OutH, 2.0f), matPlasterSand);
            AddWallWithDoorX("Gatehouse_Div", -20.2f, 10.6f, 17.4f, 15.2f, 2.8f, 0f, OutH, 0.20f, matPlaster);
            AddRoofBox("Gatehouse_Roof", new Vector3(-20.25f, OutH + 0.14f, 14.0f), new Vector3(8.0f, 0.28f, 7.6f), matRoof);
            AddDesk("Gatehouse_Desk", new Vector3(-22.2f, 0f, 13.0f), 1.4f, 1.0f, matWoodPlank);

            // Garage / Tool Shed (SW Yard, X: -23.5..-16, Z: -17.5..-10.5 — 2 bays!)
            AddBox("Garage_Floor", new Vector3(-19.75f, 0.015f, -14.0f), new Vector3(7.5f, 0.02f, 7.0f), matConcreteTile, withCollider: false);
            AddBox("Garage_S", new Vector3(-19.75f, OutH * 0.5f, -17.5f), new Vector3(7.5f, OutH, 0.32f), matPlasterSand);
            AddWallWithDoorZ("Garage_N", -10.5f, -23.5f, -16.0f, -19.8f, 3.2f, 0f, OutH, 0.32f, matPlasterSand);
            AddWallWithDoorX("Garage_E", -16.0f, -17.5f, -10.5f, -14.0f, 3.2f, 0f, OutH, 0.32f, matPlasterSand);
            AddBox("Garage_W", new Vector3(-23.5f, OutH * 0.5f, -14.0f), new Vector3(0.32f, OutH, 7.0f), matPlasterSand);
            AddRoofBox("Garage_Roof", new Vector3(-19.75f, OutH + 0.14f, -14.0f), new Vector3(8.0f, 0.28f, 7.6f), matRoof);
            AddShelfRack("Garage_Rack", new Vector3(-22.2f, 0f, -15.6f), 2.2f, 1.0f);

            // Detailed Military Assault Trucks in West Yard (replaces plain green boxes!)
            AddDetailedTruck("AssaultTruck_NW", new Vector3(-19.5f, 0f, 5.8f), 12f, matContainer);
            AddDetailedTruck("AssaultTruck_SW", new Vector3(-19.5f, 0f, -5.8f), -12f, matContainer);
            AddSandbagEmplacement("YardSandbag_W", new Vector3(-15.6f, 0f, 0f), 0.9f, 3.6f);

            // East Garden: Guard gazebo, pickup truck & sandbags
            AddDetailedPickup("GardenPickup_E", new Vector3(20.5f, 0f, 7.2f), 165f, matContainerBlue);
            AddSandbagEmplacement("YardSandbag_E", new Vector3(16.6f, 0f, 0f), 0.9f, 3.6f);
            AddDetailedContainer("EastSupplyContainer", new Vector3(21.0f, 0f, -9.2f), 5.4f, 2.4f, matContainerRed);

            // Street lamps & decorative courtyard trees (zero NavMesh impact!)
            AddStreetLamp("Lamp_WN", new Vector3(-15.5f, 0f, 4.4f), 0f, -1f);
            AddStreetLamp("Lamp_WS", new Vector3(-24.5f, 0f, -4.4f), 0f, 1f);
            AddStreetLamp("Lamp_EN", new Vector3(16.5f, 0f, 4.0f), 0f, -1f);
            AddTreeProp("Tree_NW", new Vector3(-26.2f, 0f, 19.2f), 1.15f);
            AddTreeProp("Tree_SW", new Vector3(-26.2f, 0f, -19.2f), 1.10f);
            AddTreeProp("Tree_NE", new Vector3(25.5f, 0f, 17.5f), 1.25f);
            AddTreeProp("Tree_SE", new Vector3(25.5f, 0f, -17.5f), 1.20f);
            AddTreeProp("Tree_NMid", new Vector3(-12.5f, 0f, 19.4f), 1.05f);
            AddTreeProp("Tree_SMid", new Vector3(-12.5f, 0f, -19.4f), 1.05f);
            // Courtyard tactical grass patches & concealment shrubs
            AddGrassPatch("Grass_NW", new Vector3(-22.0f, 0f, 15.0f), 3.4f, 7);
            AddGrassPatch("Grass_SW", new Vector3(-22.0f, 0f, -15.0f), 3.4f, 7);
            AddGrassPatch("Grass_NE", new Vector3(21.0f, 0f, 14.0f), 3.2f, 6);
            AddGrassPatch("Grass_SE", new Vector3(21.0f, 0f, -14.0f), 3.2f, 6);
            AddBushCluster("Bush_N1", new Vector3(-18.5f, 0f, 18.2f), 1.05f);
            AddBushCluster("Bush_S1", new Vector3(-18.5f, 0f, -18.2f), 1.05f);
            AddBushCluster("Bush_NE1", new Vector3(17.5f, 0f, 16.5f), 0.95f);
            AddBushCluster("Bush_SE1", new Vector3(17.5f, 0f, -16.5f), 0.95f);

            // --- 56 TACTICAL COVER POINTS (Yard + 9 GF Rooms + 2nd Floor HQ & Posts) ---
            AddCover(new Vector3(-16.6f, 0f, 0f), Vector3.right, low: true);
            AddCover(new Vector3(-14.6f, 0f, 0f), Vector3.left, low: true);
            AddCover(new Vector3(-16.2f, 0f, 5.8f), Vector3.right, low: false);
            AddCover(new Vector3(-16.2f, 0f, -5.8f), Vector3.right, low: false);
            AddCover(new Vector3(-15.2f, 0f, 14.0f), Vector3.right, low: false);
            AddCover(new Vector3(-15.0f, 0f, -14.0f), Vector3.right, low: false);
            AddCover(new Vector3(-12.9f, 0f, 3.2f), Vector3.right, low: false);
            AddCover(new Vector3(-12.9f, 0f, -3.2f), Vector3.right, low: false);
            // Ground floor rooms
            AddCover(new Vector3(-11.0f, 0f, 7.2f), Vector3.left, low: true);
            AddCover(new Vector3(-11.0f, 0f, -7.2f), Vector3.left, low: true);
            AddCover(new Vector3(-8.4f, 0f, 7.6f), Vector3.back, low: true);
            AddCover(new Vector3(-8.2f, 0f, -6.2f), Vector3.forward, low: true);
            AddCover(new Vector3(-6.4f, 0f, 1.8f), Vector3.left, low: true);
            AddCover(new Vector3(-0.7f, 0f, 0f), Vector3.left, low: true);
            AddCover(new Vector3(1.5f, 0f, 0f), Vector3.right, low: true);
            AddCover(new Vector3(0f, 0f, 6.2f), Vector3.back, low: true);
            AddCover(new Vector3(0f, 0f, -6.2f), Vector3.forward, low: true);
            AddCover(new Vector3(7.6f, 0f, 6.4f), Vector3.left, low: true);
            AddCover(new Vector3(8.5f, 0f, -6.3f), Vector3.left, low: true);
            AddCover(new Vector3(11.0f, 0f, 7.2f), Vector3.right, low: true);
            AddCover(new Vector3(11.0f, 0f, -7.2f), Vector3.right, low: true);
            // East garden
            AddCover(new Vector3(15.6f, 0f, 0f), Vector3.right, low: true);
            AddCover(new Vector3(17.6f, 0f, 0f), Vector3.left, low: true);
            AddCover(new Vector3(17.4f, 0f, 7.2f), Vector3.left, low: false);
            AddCover(new Vector3(17.6f, 0f, -9.2f), Vector3.left, low: false);
            // 2nd Floor CoverPoints (y = Floor2H)
            AddCover(new Vector3(-9.7f, Floor2H, 0f), Vector3.left, low: true);
            AddCover(new Vector3(-10.8f, Floor2H, 6.8f), Vector3.left, low: true);
            AddCover(new Vector3(-10.8f, Floor2H, -6.8f), Vector3.left, low: true);
            AddCover(new Vector3(-3.5f, Floor2H, 0f), Vector3.left, low: true);
            AddCover(new Vector3(3.5f, Floor2H, 0f), Vector3.right, low: true);
            AddCover(new Vector3(-0.3f, Floor2H, 0f), Vector3.left, low: true);
            AddCover(new Vector3(9.7f, Floor2H, 0f), Vector3.right, low: true);
            AddCover(new Vector3(10.8f, Floor2H, 6.2f), Vector3.right, low: true);
            AddCover(new Vector3(10.8f, Floor2H, -6.2f), Vector3.right, low: true);
            AddCover(new Vector3(-2.0f, Floor2H, 9.8f), Vector3.forward, low: true);
            AddCover(new Vector3(-2.0f, Floor2H, -9.8f), Vector3.back, low: true);
        }

        // =========================================================================
        //  MAP 4: HIGHWAY CHECKPOINT (66x40m — 4-Room Guardhouse, Pillbox, Tower,
        //  Roadside Cafe/Garage & Customs Terminal — 10+ Rooms!)
        // =========================================================================
        private void BuildHighwayCheckpointGeometry()
        {
            roomRoot = new GameObject("DummyWarMod_HighwayCheckpoint");
            roomRoot.transform.position = RoomOrigin;

            const float W = 66f; // X: -33..+33
            const float D = 40f; // Z: -20..+20
            const float H = 4.2f;
            const float T = 0.5f;
            const float TowerH = 1.65f;

            // Grassy roadsides + textured asphalt highway + shoulders + road markings
            AddBox("HighwayGround", new Vector3(0f, -0.35f, 0f), new Vector3(W + 2f, 0.7f, D + 2f), matGrass);
            AddBox("RoadShoulder_N", new Vector3(0f, 0.008f, 6.4f), new Vector3(W, 0.02f, 2.2f), matConcreteTile, withCollider: false);
            AddBox("RoadShoulder_S", new Vector3(0f, 0.008f, -6.4f), new Vector3(W, 0.02f, 2.2f), matConcreteTile, withCollider: false);
            AddBox("AsphaltRoad", new Vector3(0f, 0.014f, 0f), new Vector3(W, 0.02f, 10.8f), matAsphalt, withCollider: false);
            AddBox("RoadEdge_N", new Vector3(0f, 0.022f, 5.15f), new Vector3(W, 0.01f, 0.18f), matRoadMark, withCollider: false);
            AddBox("RoadEdge_S", new Vector3(0f, 0.022f, -5.15f), new Vector3(W, 0.01f, 0.18f), matRoadMark, withCollider: false);
            for (int mx = -28; mx <= 28; mx += 7)
            {
                AddBox($"RoadDash_{mx}", new Vector3(mx, 0.024f, 0f), new Vector3(3.2f, 0.01f, 0.22f), matRoadMark, withCollider: false);
            }

            // Perimeter earthen embankments
            AddBox("Perim_N", new Vector3(0f, H * 0.5f, D * 0.5f + T * 0.5f), new Vector3(W + T * 2f, H, T), matTrenchBerm);
            AddBox("Perim_S", new Vector3(0f, H * 0.5f, -D * 0.5f - T * 0.5f), new Vector3(W + T * 2f, H, T), matTrenchBerm);
            AddBox("Perim_W", new Vector3(-W * 0.5f - T * 0.5f, H * 0.5f, 0f), new Vector3(T, H, D), matTrenchBerm);
            AddBox("Perim_E", new Vector3(W * 0.5f + T * 0.5f, H * 0.5f, 0f), new Vector3(T, H, D), matTrenchBerm);

            // Red/White Jersey-Barrier Chicane + Barrier Gates + Detailed Convoy Trucks
            AddJerseyBarrier("Jersey_W1", new Vector3(-15.5f, 0f, 2.4f), 0.90f, 5.0f);
            AddJerseyBarrier("Jersey_W2", new Vector3(-9.5f, 0f, -2.5f), 0.90f, 4.8f);
            AddJerseyBarrier("Jersey_E1", new Vector3(9.5f, 0f, 2.5f), 0.90f, 4.8f);
            AddJerseyBarrier("Jersey_E2", new Vector3(15.5f, 0f, -2.4f), 0.90f, 5.0f);
            // Checkpoint boom-barrier gates (visual overhead arms)
            AddBox("GatePost_W", new Vector3(-9.5f, 0.65f, 5.6f), new Vector3(0.32f, 1.3f, 0.32f), matDangerStripe, withCollider: false);
            AddBox("GateArm_W", new Vector3(-9.5f, 2.5f, 2.8f), new Vector3(0.14f, 0.14f, 5.4f), matDangerStripe, withCollider: false);
            AddBox("GatePost_E", new Vector3(9.5f, 0.65f, -5.6f), new Vector3(0.32f, 1.3f, 0.32f), matDangerStripe, withCollider: false);
            AddBox("GateArm_E", new Vector3(9.5f, 2.5f, -2.8f), new Vector3(0.14f, 0.14f, 5.4f), matDangerStripe, withCollider: false);

            AddDetailedTruck("ConvoyTruck_W", new Vector3(-3.8f, 0f, -2.1f), 4f, matContainer);
            AddDetailedTruck("ConvoyTruck_E", new Vector3(3.8f, 0f, 2.1f), 184f, matContainer);
            AddDetailedPickup("RoadsidePickup", new Vector3(-21.5f, 0f, 4.6f), -10f, matContainerBlue);

            // --- NORTH: 4-ROOM GUARDHOUSE HQ (X: -5.5..+9.5, Z: +8.0..+17.6 — 15x9.6m!) ---
            const float GhH = 2.65f;
            AddBox("GH_Floor", new Vector3(2.0f, 0.015f, 12.8f), new Vector3(15.0f, 0.02f, 9.6f), matTileFloor, withCollider: false);
            AddBox("GH_North", new Vector3(2.0f, GhH * 0.5f, 17.6f), new Vector3(15.2f, GhH, 0.36f), matPlasterSand);
            // West wall: window + door
            AddBox("GH_W_N", new Vector3(-5.5f, GhH * 0.5f, 15.8f), new Vector3(0.36f, GhH, 3.6f), matPlasterSand);
            AddLowWindowX("GH_W_Win", -5.5f, 12.4f, 3.2f, 0.36f, 0f, GhH, matPlasterSand);
            AddBox("GH_W_S", new Vector3(-5.5f, GhH * 0.5f, 9.4f), new Vector3(0.36f, GhH, 2.8f), matPlasterSand);
            // South road-facing wall: 3.2m door at X=-1.5 + wide firing window at X=+4.8
            AddBox("GH_S_W", new Vector3(-4.3f, GhH * 0.5f, 8.0f), new Vector3(2.4f, GhH, 0.36f), matPlasterSand);
            AddRoofBox("GH_S_DoorLintel", new Vector3(-1.5f, GhH - 0.14f, 8.0f), new Vector3(3.2f, 0.28f, 0.36f), matCurb);
            AddBox("GH_S_M", new Vector3(1.6f, GhH * 0.5f, 8.0f), new Vector3(3.0f, GhH, 0.36f), matPlasterSand);
            AddLowWindowZ("GH_S_Win", 4.8f, 8.0f, 3.4f, 0.36f, 0f, GhH, matPlasterSand);
            AddBox("GH_S_E", new Vector3(8.0f, GhH * 0.5f, 8.0f), new Vector3(3.0f, GhH, 0.36f), matPlasterSand);
            // East wall: 3.2m door to overwatch tower at Z=12.4
            AddWallWithDoorX("GH_East", 9.5f, 8.0f, 17.6f, 12.4f, 3.2f, 0f, GhH, 0.36f, matPlasterSand);
            // Interior 4-room dividers (Duty Desk, Inspection Room, Barracks, Radio/Armory!)
            AddWallWithDoorX("DrywallPartition_GH_Mid", 2.0f, 8.1f, 17.5f, 10.6f, 3.0f, 0f, GhH, 0.22f, matPlaster);
            AddWallWithDoorZ("DrywallPartition_GH_W", 13.0f, -5.4f, 1.9f, -1.8f, 3.0f, 0f, GhH, 0.22f, matPlaster);
            AddWallWithDoorZ("DrywallPartition_GH_E", 13.0f, 2.1f, 9.4f, 5.8f, 3.0f, 0f, GhH, 0.22f, matPlaster);
            AddRoofBox("GH_Roof", new Vector3(2.0f, GhH + 0.16f, 12.8f), new Vector3(15.8f, 0.32f, 10.2f), matRoof);
            // Furnishings for the 4 Guardhouse rooms
            AddDesk("GH_DutyDesk", new Vector3(-3.2f, 0f, 10.4f), 1.6f, 1.0f, matWoodPlank);
            AddDesk("GH_RadioDesk", new Vector3(5.6f, 0f, 10.4f), 2.0f, 1.0f, matDarkMetal);
            AddBed("GH_Bunk1", new Vector3(-3.6f, 0f, 15.8f), 90f);
            AddShelfRack("GH_Armory", new Vector3(6.2f, 0f, 15.8f), 2.6f, 1.0f);

            // --- NW: 2-CHAMBER CONCRETE MG PILLBOX (X: -19.5..-11.5, Z: +8.5..+15.0) ---
            AddBox("Pillbox_Floor", new Vector3(-15.5f, 0.015f, 11.75f), new Vector3(8.0f, 0.02f, 6.5f), matConcreteTile, withCollider: false);
            AddSandbagEmplacement("Pillbox_Front", new Vector3(-15.5f, 0f, 8.5f), 7.8f, 0.85f);
            AddBox("Pillbox_West", new Vector3(-19.5f, 1.18f, 11.75f), new Vector3(0.55f, 2.36f, 6.5f), matBarricade);
            AddWallWithDoorX("Pillbox_East", -11.5f, 8.5f, 15.0f, 12.2f, 3.0f, 0f, 2.36f, 0.55f, matBarricade);
            AddBox("Pillbox_North", new Vector3(-15.5f, 1.18f, 15.0f), new Vector3(8.0f, 2.36f, 0.55f), matBarricade);
            AddWallWithDoorX("Pillbox_Div", -15.5f, 8.8f, 14.8f, 12.2f, 2.8f, 0f, 2.20f, 0.30f, matBarricade);
            AddRoofBox("Pillbox_Roof", new Vector3(-15.5f, 2.52f, 11.75f), new Vector3(8.6f, 0.32f, 7.0f), matDarkWood);

            // --- NE: ELEVATED OVERWATCH TOWER (X: +15.5..+22.5, Z: +8.8..+15.8, y=1.65m, 18.6 deg stairs!) ---
            AddBox("Overwatch_Deck", new Vector3(19.0f, TowerH * 0.5f, 12.3f), new Vector3(7.0f, TowerH, 7.0f), matConcreteTile);
            AddStaircaseRamp("Overwatch_Stairs", new Vector3(10.6f, 0f, 12.3f), new Vector3(15.5f, TowerH, 12.3f), 3.0f, matWoodPlank);
            AddSandbagEmplacement("Overwatch_ParaS", new Vector3(19.0f, TowerH, 9.1f), 6.4f, 0.70f);
            AddSandbagEmplacement("Overwatch_ParaE", new Vector3(22.1f, TowerH, 12.3f), 0.70f, 5.8f);
            AddBox("Overwatch_Post1", new Vector3(16.0f, TowerH + 1.25f, 9.2f), new Vector3(0.22f, 2.5f, 0.22f), matDarkMetal, withCollider: false);
            AddBox("Overwatch_Post2", new Vector3(22.0f, TowerH + 1.25f, 9.2f), new Vector3(0.22f, 2.5f, 0.22f), matDarkMetal, withCollider: false);
            AddBox("Overwatch_Post3", new Vector3(16.0f, TowerH + 1.25f, 15.2f), new Vector3(0.22f, 2.5f, 0.22f), matDarkMetal, withCollider: false);
            AddBox("Overwatch_Post4", new Vector3(22.0f, TowerH + 1.25f, 15.2f), new Vector3(0.22f, 2.5f, 0.22f), matDarkMetal, withCollider: false);
            AddRoofBox("Overwatch_Canopy", new Vector3(19.0f, TowerH + 2.56f, 12.2f), new Vector3(6.8f, 0.20f, 6.8f), matRoof);

            // --- SW: 2-ROOM ROADSIDE SERVICE GARAGE / CAFE (X: -23..-9, Z: -17.5..-8.8) ---
            const float SwH = 2.55f;
            AddBox("Cafe_Floor", new Vector3(-16.0f, 0.015f, -13.15f), new Vector3(14.0f, 0.02f, 8.7f), matConcreteTile, withCollider: false);
            AddBox("Cafe_S", new Vector3(-16.0f, SwH * 0.5f, -17.5f), new Vector3(14.0f, SwH, 0.36f), matBrick);
            AddWallWithDoorX("Cafe_W", -23.0f, -17.5f, -8.8f, -13.0f, 3.2f, 0f, SwH, 0.36f, matBrick);
            AddWallWithDoorX("Cafe_E", -9.0f, -17.5f, -8.8f, -13.0f, 3.2f, 0f, SwH, 0.36f, matBrick);
            // Road-facing North wall: wide door + firing window
            AddBox("Cafe_NW", new Vector3(-20.4f, SwH * 0.5f, -8.8f), new Vector3(5.2f, SwH, 0.36f), matBrick);
            AddLowWindowZ("Cafe_WinN", -16.0f, -8.8f, 3.6f, 0.36f, 0f, SwH, matBrick);
            AddRoofBox("Cafe_DoorN", new Vector3(-12.6f, SwH - 0.14f, -8.8f), new Vector3(3.2f, 0.28f, 0.36f), matCurb);
            AddBox("Cafe_NE", new Vector3(-10.0f, SwH * 0.5f, -8.8f), new Vector3(2.0f, SwH, 0.36f), matBrick);
            AddWallWithDoorX("DrywallPartition_Cafe", -16.0f, -17.4f, -8.9f, -13.0f, 3.0f, 0f, SwH, 0.22f, matPlaster);
            AddRoofBox("Cafe_Roof", new Vector3(-16.0f, SwH + 0.16f, -13.15f), new Vector3(14.6f, 0.32f, 9.3f), matRoof);
            AddDesk("Cafe_Counter", new Vector3(-19.2f, 0f, -12.0f), 2.4f, 1.0f, matWoodPlank);
            AddShelfRack("Cafe_Tools", new Vector3(-12.4f, 0f, -15.6f), 2.8f, 1.0f);

            // --- SOUTH CENTER & SE: SANDBAG TRENCH LINE + CUSTOMS CONTAINER TERMINAL ---
            AddSandbagEmplacement("SouthTrench_W", new Vector3(-4.2f, 0f, -8.2f), 5.2f, 0.95f);
            AddSandbagEmplacement("SouthTrench_E", new Vector3(4.2f, 0f, -8.2f), 5.2f, 0.95f);
            AddDetailedContainer("CustomsCont_1", new Vector3(0.0f, 0f, -14.8f), 6.2f, 2.45f, matContainerRed);
            AddDetailedContainer("CustomsCont_2", new Vector3(12.5f, 0f, -12.5f), 6.2f, 2.45f, matContainer);
            AddDetailedContainer("CustomsCont_3", new Vector3(21.5f, 0f, -14.8f), 6.2f, 2.45f, matContainerBlue);

            // Roadside street lamps & pine/oak trees
            for (int lx = -24; lx <= 24; lx += 16)
            {
                AddStreetLamp($"RoadLamp_N_{lx}", new Vector3(lx, 0f, 6.2f), 0f, -1f);
                AddStreetLamp($"RoadLamp_S_{lx}", new Vector3(lx, 0f, -6.2f), 0f, 1f);
            }
            AddTreeProp("RoadTree_NW", new Vector3(-28.5f, 0f, 15.5f), 1.25f);
            AddTreeProp("RoadTree_NE", new Vector3(28.5f, 0f, 15.5f), 1.20f);
            AddTreeProp("RoadTree_SW", new Vector3(-28.5f, 0f, -15.5f), 1.20f);
            AddTreeProp("RoadTree_SE", new Vector3(28.5f, 0f, -15.5f), 1.25f);
            // Roadside grass verges & concealment bushes
            AddGrassPatch("RoadGrass_NW", new Vector3(-20.0f, 0f, 11.5f), 3.8f, 8);
            AddGrassPatch("RoadGrass_NE", new Vector3(20.0f, 0f, 11.5f), 3.8f, 8);
            AddGrassPatch("RoadGrass_SW", new Vector3(-20.0f, 0f, -11.5f), 3.8f, 8);
            AddGrassPatch("RoadGrass_SE", new Vector3(20.0f, 0f, -11.5f), 3.8f, 8);
            AddBushCluster("RoadBush_N1", new Vector3(-12.0f, 0f, 12.8f), 1.15f);
            AddBushCluster("RoadBush_N2", new Vector3(12.0f, 0f, 12.8f), 1.15f);
            AddBushCluster("RoadBush_S1", new Vector3(-12.0f, 0f, -12.8f), 1.15f);
            AddBushCluster("RoadBush_S2", new Vector3(12.0f, 0f, -12.8f), 1.15f);

            // CoverPoints across highway, 4-room guardhouse, pillbox, tower, cafe & container terminal
            AddCover(new Vector3(-16.5f, 0f, 2.4f), Vector3.right, low: true);
            AddCover(new Vector3(-14.5f, 0f, 2.4f), Vector3.left, low: true);
            AddCover(new Vector3(-10.5f, 0f, -2.5f), Vector3.right, low: true);
            AddCover(new Vector3(-8.5f, 0f, -2.5f), Vector3.left, low: true);
            AddCover(new Vector3(8.5f, 0f, 2.5f), Vector3.right, low: true);
            AddCover(new Vector3(10.5f, 0f, 2.5f), Vector3.left, low: true);
            AddCover(new Vector3(14.5f, 0f, -2.4f), Vector3.right, low: true);
            AddCover(new Vector3(16.5f, 0f, -2.4f), Vector3.left, low: true);
            AddCover(new Vector3(-3.8f, 0f, -0.2f), Vector3.right, low: false);
            AddCover(new Vector3(3.8f, 0f, 0.2f), Vector3.left, low: false);
            AddCover(new Vector3(-15.5f, 0f, 9.7f), Vector3.back, low: true);
            AddCover(new Vector3(-4.5f, 0f, 12.4f), Vector3.left, low: true);
            AddCover(new Vector3(4.8f, 0f, 9.1f), Vector3.back, low: true);
            AddCover(new Vector3(5.6f, 0f, 11.6f), Vector3.left, low: true);
            AddCover(new Vector3(19.0f, TowerH, 10.3f), Vector3.back, low: true);
            AddCover(new Vector3(-16.0f, 0f, -9.9f), Vector3.forward, low: true);
            AddCover(new Vector3(-4.2f, 0f, -9.3f), Vector3.forward, low: true);
            AddCover(new Vector3(4.2f, 0f, -9.3f), Vector3.forward, low: true);
            AddCover(new Vector3(12.5f, 0f, -10.5f), Vector3.forward, low: false);
            AddCover(new Vector3(0f, 0f, -12.8f), Vector3.forward, low: false);
        }

        // =========================================================================
        //  MAP 5: URBAN CROSSROADS (66x46m — 4 UNIQUE Multi-Room City Buildings = 18 Rooms!)
        //  - NW: Pharmacy / Market (4 rooms)     | NE: 2-Story HVT Hotel HQ (6 rooms + balcony!)
        //  - SW: Residential Apartments (4 rooms)| SE: Bank / Offices (4 rooms)
        //  - Intersecting asphalt avenues with crosswalk zebras, curbs, monument, wrecked trucks & lamps
        // =========================================================================
        private void BuildUrbanCrossroadsGeometry()
        {
            roomRoot = new GameObject("DummyWarMod_UrbanCrossroads");
            roomRoot.transform.position = RoomOrigin;

            const float W = 66f; // X: -33..+33
            const float D = 46f; // Z: -23..+23
            const float H = 4.4f;
            const float T = 0.5f;
            const float ParapetH = 1.22f;

            // Tiled sidewalks + intersecting asphalt avenues + curbs + crosswalk zebras
            AddBox("UrbanSidewalks", new Vector3(0f, -0.35f, 0f), new Vector3(W + 2f, 0.7f, D + 2f), matConcreteTile);
            AddBox("Avenue_WE", new Vector3(0f, 0.012f, 0f), new Vector3(W, 0.02f, 11.4f), matAsphalt, withCollider: false);
            AddBox("Avenue_NS", new Vector3(0f, 0.014f, 0f), new Vector3(11.4f, 0.02f, D), matAsphalt, withCollider: false);

            // Crosswalk zebra stripes on all 4 arms of the intersection
            for (int k = -4; k <= 4; k += 2)
            {
                AddBox($"Zebra_N_{k}", new Vector3(k, 0.022f, 7.2f), new Vector3(0.85f, 0.01f, 2.4f), matRoadMark, withCollider: false);
                AddBox($"Zebra_S_{k}", new Vector3(k, 0.022f, -7.2f), new Vector3(0.85f, 0.01f, 2.4f), matRoadMark, withCollider: false);
                AddBox($"Zebra_W_{k}", new Vector3(-7.2f, 0.022f, k), new Vector3(2.4f, 0.01f, 0.85f), matRoadMark, withCollider: false);
                AddBox($"Zebra_E_{k}", new Vector3(7.2f, 0.022f, k), new Vector3(2.4f, 0.01f, 0.85f), matRoadMark, withCollider: false);
            }

            // Outer city perimeter walls
            AddBox("Perim_N", new Vector3(0f, H * 0.5f, D * 0.5f + T * 0.5f), new Vector3(W + T * 2f, H, T), matOuterWall);
            AddBox("Perim_S", new Vector3(0f, H * 0.5f, -D * 0.5f - T * 0.5f), new Vector3(W + T * 2f, H, T), matOuterWall);
            AddBox("Perim_W", new Vector3(-W * 0.5f - T * 0.5f, H * 0.5f, 0f), new Vector3(T, H, D), matOuterWall);
            AddBox("Perim_E", new Vector3(W * 0.5f + T * 0.5f, H * 0.5f, 0f), new Vector3(T, H, D), matOuterWall);

            // Central Intersection Square Monument + Fortified Sandbags + Street Vehicles
            AddBox("MonumentBase", new Vector3(0f, 0.25f, 0f), new Vector3(4.2f, 0.50f, 4.2f), matCurb);
            AddPillar("MonumentObelisk", new Vector3(0f, 0.50f, 0f), 2.8f, 1.5f, matBarricade);
            AddSandbagEmplacement("CenterSand_N", new Vector3(0f, 0f, 3.8f), 3.6f, 0.80f);
            AddSandbagEmplacement("CenterSand_S", new Vector3(0f, 0f, -3.8f), 3.6f, 0.80f);
            AddSandbagEmplacement("CenterSand_W", new Vector3(-3.8f, 0f, 0f), 0.80f, 3.6f);
            AddSandbagEmplacement("CenterSand_E", new Vector3(3.8f, 0f, 0f), 0.80f, 3.6f);

            AddDetailedTruck("StreetTruck_W", new Vector3(-17.5f, 0f, -2.0f), 8f, matContainer);
            AddDetailedPickup("StreetPickup_E", new Vector3(17.5f, 0f, 2.2f), 172f, matContainerRed);
            AddDetailedPickup("StreetPickup_S", new Vector3(-2.0f, 0f, -15.5f), 84f, matContainerBlue);

            // Modular 4-Room Corner Building Builder (18m x 12m, 2x2 room layout + unique furniture per block!)
            void BuildCityBlock4Rooms(string tag, float cx, float cz, Material wallMat, Material floorMat, bool has2ndFloor, int styleId)
            {
                const float bw = 18.0f; // +-9m
                const float bd = 12.0f; // +-6m
                float xMin = cx - bw * 0.5f, xMax = cx + bw * 0.5f;
                float zMin = cz - bd * 0.5f, zMax = cz + bd * 0.5f;
                float wallH = has2ndFloor ? 2.28f : 2.55f;
                const float wt = 0.34f;

                AddBox($"{tag}_Floor", new Vector3(cx, 0.015f, cz), new Vector3(bw - 0.2f, 0.02f, bd - 0.2f), floorMat, withCollider: false);

                // West & East exterior walls: 3.0m doors on each side
                AddWallWithDoorX($"{tag}_W", xMin, zMin, zMax, cz, 3.0f, 0f, wallH, wt, wallMat);
                AddWallWithDoorX($"{tag}_E", xMax, zMin, zMax, cz, 3.0f, 0f, wallH, wt, wallMat);

                // Street-facing wall: 3.0m main entrance + 2 framed shop/apartment windows
                float streetZ = cz > 0f ? zMin : zMax;
                float outerZ = cz > 0f ? zMax : zMin;
                AddBox($"{tag}_Str1", new Vector3(cx - 7.3f, wallH * 0.5f, streetZ), new Vector3(3.4f, wallH, wt), wallMat);
                AddLowWindowZ($"{tag}_StrWinW", cx - 4.0f, streetZ, 3.2f, wt, 0f, wallH, wallMat);
                AddBox($"{tag}_Str2", new Vector3(cx - 1.9f, wallH * 0.5f, streetZ), new Vector3(1.0f, wallH, wt), wallMat);
                AddRoofBox($"{tag}_StrDoor", new Vector3(cx + 0.1f, wallH - 0.14f, streetZ), new Vector3(3.0f, 0.28f, wt), matCurb);
                AddBox($"{tag}_Str3", new Vector3(cx + 2.3f, wallH * 0.5f, streetZ), new Vector3(1.4f, wallH, wt), wallMat);
                AddLowWindowZ($"{tag}_StrWinE", cx + 4.8f, streetZ, 3.6f, wt, 0f, wallH, wallMat);
                AddBox($"{tag}_Str4", new Vector3(cx + 7.8f, wallH * 0.5f, streetZ), new Vector3(2.4f, wallH, wt), wallMat);

                // Outer wall: 2 windows + rear door
                AddWallWithDoorZ($"{tag}_Out", outerZ, xMin, xMax, cx, 3.0f, 0f, wallH, wt, wallMat);

                // 2x2 INTERIOR ROOM PARTITIONS -> 4 connected rooms per building (3.0m doorways!)
                AddWallWithDoorX($"DrywallPartition_{tag}_MidN", cx, cz, zMax - 0.15f, cz + 3.0f, 2.8f, 0f, wallH, 0.20f, matPlaster);
                AddWallWithDoorX($"DrywallPartition_{tag}_MidS", cx, zMin + 0.15f, cz, cz - 3.0f, 2.8f, 0f, wallH, 0.20f, matPlaster);
                AddWallWithDoorZ($"DrywallPartition_{tag}_HorW", cz, xMin + 0.15f, cx, cx - 4.5f, 3.0f, 0f, wallH, 0.20f, matPlaster);
                AddWallWithDoorZ($"DrywallPartition_{tag}_HorE", cz, cx, xMax - 0.15f, cx + 4.5f, 3.0f, 0f, wallH, 0.20f, matPlaster);

                // Distinct room furnishings per building identity
                if (styleId == 0) // NW Pharmacy / Market
                {
                    AddShelfRack($"{tag}_Aisle1", new Vector3(cx - 5.2f, 0f, cz - 3.0f), 2.8f, 0.9f);
                    AddDesk($"{tag}_Checkout", new Vector3(cx + 4.6f, 0f, cz - 3.0f), 2.4f, 0.95f, matTileFloor);
                    AddShelfRack($"{tag}_Stock", new Vector3(cx - 5.4f, 0f, cz + 3.4f), 2.8f, 0.9f);
                    AddDesk($"{tag}_MgrDesk", new Vector3(cx + 5.2f, 0f, cz + 3.4f), 1.8f, 1.0f, matWoodPlank);
                }
                else if (styleId == 1) // SW Apartments
                {
                    AddSofa($"{tag}_Sofa", new Vector3(cx - 5.2f, 0f, cz + 3.2f), 0f);
                    AddDesk($"{tag}_Kitchen", new Vector3(cx + 4.8f, 0f, cz + 3.2f), 2.4f, 1.0f, matTileFloor);
                    AddBed($"{tag}_Bed1", new Vector3(cx - 5.6f, 0f, cz - 3.2f), 90f);
                    AddDesk($"{tag}_Table", new Vector3(cx + 5.0f, 0f, cz - 3.2f), 2.0f, 1.1f, matWoodPlank);
                }
                else if (styleId == 2) // SE Bank / Office
                {
                    AddDesk($"{tag}_Teller1", new Vector3(cx - 4.8f, 0f, cz + 3.0f), 3.0f, 0.95f, matDarkMetal);
                    AddDesk($"{tag}_ConfTable", new Vector3(cx + 4.8f, 0f, cz + 3.0f), 2.6f, 1.2f, matWoodPlank);
                    AddServerRack($"{tag}_Server", new Vector3(cx - 6.6f, 0f, cz - 3.4f), 1.4f, 1.0f);
                    AddDesk($"{tag}_SecDesk", new Vector3(cx + 5.0f, 0f, cz - 3.2f), 1.8f, 1.0f, matDarkMetal);
                }
                else // NE 2-Story Hotel / HVT HQ (Ground floor)
                {
                    AddDesk($"{tag}_Reception", new Vector3(cx - 4.8f, 0f, cz - 3.0f), 2.8f, 1.0f, matWoodPlank);
                    AddSofa($"{tag}_LobbySofa", new Vector3(cx + 4.8f, 0f, cz - 3.0f), 180f);
                    AddDesk($"{tag}_BriefTable", new Vector3(cx - 4.8f, 0f, cz + 3.2f), 2.6f, 1.2f, matWoodPlank);
                    AddServerRack($"{tag}_HQComms", new Vector3(cx + 6.4f, 0f, cz + 3.4f), 1.4f, 1.0f);
                }

                if (has2ndFloor)
                {
                    const float f2 = 2.50f; // Slab bottom = 2.28m (>1.80m!)
                    AddBox($"{tag}_Floor2Slab", new Vector3(cx, f2 - 0.11f, cz), new Vector3(bw + 0.4f, 0.22f, bd + 0.4f), matConcreteTile);
                    AddBox($"{tag}_F2Wood", new Vector3(cx, f2 + 0.01f, cz), new Vector3(bw - 0.4f, 0.02f, bd - 0.4f), matWoodPlank, withCollider: false);

                    // Wide East exterior terrace + 18.8 deg stepped staircase along East alley (X = xMax + 1.8 = 27.8)
                    AddBox($"{tag}_TerraceE", new Vector3(xMax + 1.8f, f2 - 0.11f, zMax - 1.7f), new Vector3(3.6f, 0.22f, 3.6f), matConcreteTile);
                    AddStaircaseRamp($"{tag}_StairsE", new Vector3(xMax + 1.8f, 0f, zMin - 0.5f), new Vector3(xMax + 1.8f, f2, zMax - 3.5f), 3.0f, matCurb);

                    // 2nd Floor Parapets + 2 enclosed upper rooms (HVT Command Suite + Guard Room + Sniper Balcony!)
                    AddBox($"{tag}_F2_W", new Vector3(xMin + 0.2f, f2 + ParapetH * 0.5f, cz), new Vector3(0.36f, ParapetH, bd - 0.4f), wallMat);
                    AddBox($"{tag}_F2_S", new Vector3(cx, f2 + ParapetH * 0.5f, zMin + 0.2f), new Vector3(bw - 0.4f, ParapetH, 0.36f), wallMat);
                    AddBox($"{tag}_F2_N", new Vector3(cx, f2 + ParapetH * 0.5f, zMax - 0.2f), new Vector3(bw - 0.4f, ParapetH, 0.36f), wallMat);
                    AddBox($"{tag}_F2_E", new Vector3(xMax - 0.2f, f2 + ParapetH * 0.5f, zMin + 3.6f), new Vector3(0.36f, ParapetH, 7.2f), wallMat);

                    // HVT Upper Command Office (West half of 2nd floor, X: cx-4.5..cx+4.5, Z: cz-2.5..zMax-0.4)
                    const float uh = 2.30f;
                    AddWallWithDoorZ($"{tag}_F2_OffS", cz - 1.6f, cx - 4.6f, cx + 4.6f, cx, 3.0f, f2, uh, 0.26f, matPlaster);
                    AddLowWindowX($"{tag}_F2_OffW", cx - 4.6f, cz + 2.0f, 3.2f, 0.26f, f2, uh, matPlaster);
                    AddWallWithDoorX($"{tag}_F2_OffE", cx + 4.6f, cz - 1.6f, zMax - 0.3f, cz + 2.2f, 3.0f, f2, uh, 0.26f, matPlaster);
                    AddRoofBox($"{tag}_F2_OffRoof", new Vector3(cx, f2 + uh + 0.14f, cz + 2.1f), new Vector3(9.8f, 0.28f, 7.8f), matRoof);
                    AddDesk($"{tag}_F2_HvtDesk", new Vector3(cx, f2, cz + 2.2f), 2.2f, 1.2f, matWoodPlank);
                    AddSandbagEmplacement($"{tag}_F2_BalcSand", new Vector3(cx - 7.4f, f2, cz - 2.6f), 0.85f, 3.4f);

                    AddCover(new Vector3(xMin + 1.1f, f2, cz), Vector3.left, low: true);
                    AddCover(new Vector3(cx - 2.2f, f2, zMin + 1.1f), Vector3.back, low: true);
                    AddCover(new Vector3(cx + 2.8f, f2, zMin + 1.1f), Vector3.back, low: true);
                    AddCover(new Vector3(cx, f2, cz + 0.8f), Vector3.back, low: true);
                }
                else
                {
                    AddRoofBox($"{tag}_Roof", new Vector3(cx, wallH + 0.16f, cz), new Vector3(bw + 0.6f, 0.32f, bd + 0.6f), matRoof);
                }

                AddCover(new Vector3(cx - 4.0f, 0f, streetZ + (cz > 0f ? 1.0f : -1.0f)), cz > 0f ? Vector3.back : Vector3.forward, low: true);
                AddCover(new Vector3(cx + 4.8f, 0f, streetZ + (cz > 0f ? 1.0f : -1.0f)), cz > 0f ? Vector3.back : Vector3.forward, low: true);
                AddCover(new Vector3(cx - 3.6f, 0f, cz - 2.6f), Vector3.right, low: true);
                AddCover(new Vector3(cx + 3.6f, 0f, cz + 2.6f), Vector3.left, low: true);
            }

            BuildCityBlock4Rooms("Block_NW_Market", -17f, 13.5f, matBrick, matTileFloor, has2ndFloor: false, styleId: 0);
            BuildCityBlock4Rooms("Block_SW_Apartments", -17f, -13.5f, matPlasterSand, matWoodPlank, has2ndFloor: false, styleId: 1);
            BuildCityBlock4Rooms("Block_SE_Bank", 17f, -13.5f, matPlasterBlue, matTileFloor, has2ndFloor: false, styleId: 2);
            BuildCityBlock4Rooms("Block_NE_HotelHQ", 17f, 13.5f, matBrick, matWoodPlank, has2ndFloor: true, styleId: 3);

            // Urban street lamps at corners & avenue
            AddStreetLamp("CityLamp_NW", new Vector3(-6.4f, 0f, 6.4f), 1f, -1f);
            AddStreetLamp("CityLamp_NE", new Vector3(6.4f, 0f, 6.4f), -1f, -1f);
            AddStreetLamp("CityLamp_SW", new Vector3(-6.4f, 0f, -6.4f), 1f, 1f);
            AddStreetLamp("CityLamp_SE", new Vector3(6.4f, 0f, -6.4f), -1f, 1f);
            AddStreetLamp("CityLamp_W", new Vector3(-24f, 0f, 6.2f), 0f, -1f);
            AddStreetLamp("CityLamp_E", new Vector3(24f, 0f, -6.2f), 0f, 1f);

            // Intersection CoverPoints
            AddCover(new Vector3(0f, 0f, 4.9f), Vector3.back, low: true);
            AddCover(new Vector3(0f, 0f, -4.9f), Vector3.forward, low: true);
            AddCover(new Vector3(-4.9f, 0f, 0f), Vector3.right, low: true);
            AddCover(new Vector3(4.9f, 0f, 0f), Vector3.left, low: true);
            AddCover(new Vector3(-17.5f, 0f, 0.1f), Vector3.right, low: false);
            AddCover(new Vector3(17.5f, 0f, -0.1f), Vector3.left, low: false);
        }

        // =========================================================================
        //  MAP 6: WAREHOUSE DEPOT (62x44m — Industrial Logistics Complex, 12+ Rooms/Bays!)
        //  - Sector A (West Dock): 2-Room Gatehouse KPP, Cargo Truck, 2 Containers, Sandbags
        //  - Sector B (Main Hangar): 6 Truck Bay Doors, 2-Room Dispatch Office inside Hall,
        //    Rack & Container Bays (ammo caches!), North Catwalk (y=1.45m) with 2 stepped stairs & Control Cabin
        //  - Sector C (East Yard): 3-Room Workshop/Office Building, 2 Containers, Pickup, Floodlight Poles
        // =========================================================================
        private void BuildWarehouseDepotGeometry()
        {
            roomRoot = new GameObject("DummyWarMod_WarehouseDepot");
            roomRoot.transform.position = RoomOrigin;

            const float W = 62f; // X: -31..+31
            const float D = 44f; // Z: -22..+22
            const float H = 4.4f;
            const float T = 0.5f;
            const float HallH = 3.8f;
            const float CatwalkH = 1.45f;

            // Industrial asphalt yard + paneled hangar concrete slab + safety lane markings
            AddBox("DepotGround", new Vector3(0f, -0.35f, 0f), new Vector3(W + 2f, 0.7f, D + 2f), matAsphalt);
            AddBox("HangarFloor", new Vector3(0f, 0.012f, 0f), new Vector3(30.4f, 0.02f, 28.4f), matConcreteTile, withCollider: false);
            AddBox("HangarLane_W", new Vector3(-15.5f, 0.020f, 0f), new Vector3(0.25f, 0.01f, 26.0f), matRoadMark, withCollider: false);
            AddBox("HangarLane_E", new Vector3(15.5f, 0.020f, 0f), new Vector3(0.25f, 0.01f, 26.0f), matRoadMark, withCollider: false);

            // Outer industrial concrete perimeter
            AddBox("Perim_N", new Vector3(0f, H * 0.5f, D * 0.5f + T * 0.5f), new Vector3(W + T * 2f, H, T), matOuterWall);
            AddBox("Perim_S", new Vector3(0f, H * 0.5f, -D * 0.5f - T * 0.5f), new Vector3(W + T * 2f, H, T), matOuterWall);
            AddBox("Perim_W", new Vector3(-W * 0.5f - T * 0.5f, H * 0.5f, 0f), new Vector3(T, H, D), matOuterWall);
            AddBox("Perim_E", new Vector3(W * 0.5f + T * 0.5f, H * 0.5f, 0f), new Vector3(T, H, D), matOuterWall);

            // --- MAIN WAREHOUSE HALL (X: -15..+15, Z: -14..+14) — 6 Wide 4.0m Bay Doors! ---
            const float wt = 0.40f;
            for (int xs = -1; xs <= 1; xs += 2)
            {
                string ew = xs < 0 ? "W" : "E";
                float x = xs * 15.0f;
                AddBox($"Hall_{ew}_N", new Vector3(x, HallH * 0.5f, 10.75f), new Vector3(wt, HallH, 6.5f), matPlasterBlue);
                AddRoofBox($"Hall_{ew}_DoorN", new Vector3(x, HallH - 0.45f, 5.5f), new Vector3(wt, 0.90f, 4.0f), matDarkMetal);
                AddBox($"Hall_{ew}_Mid", new Vector3(x, HallH * 0.5f, 0f), new Vector3(wt, HallH, 7.0f), matPlasterBlue);
                AddRoofBox($"Hall_{ew}_DoorS", new Vector3(x, HallH - 0.45f, -5.5f), new Vector3(wt, 0.90f, 4.0f), matDarkMetal);
                AddBox($"Hall_{ew}_S", new Vector3(x, HallH * 0.5f, -10.75f), new Vector3(wt, HallH, 6.5f), matPlasterBlue);
            }
            for (int zs = -1; zs <= 1; zs += 2)
            {
                string ns = zs > 0 ? "N" : "S";
                float z = zs * 14.0f;
                AddBox($"Hall_{ns}_W", new Vector3(-8.5f, HallH * 0.5f, z), new Vector3(13.0f, HallH, wt), matPlasterBlue);
                AddRoofBox($"Hall_{ns}_Door", new Vector3(0f, HallH - 0.45f, z), new Vector3(4.0f, 0.90f, wt), matDarkMetal);
                AddBox($"Hall_{ns}_E", new Vector3(8.5f, HallH * 0.5f, z), new Vector3(13.0f, HallH, wt), matPlasterBlue);
            }

            // Elevated North Catwalk & Control Platform (X: -6..+6, Z: +9.4..+13.6, y=1.45m) with 2 stepped stairs!
            AddBox("Catwalk_Deck", new Vector3(0f, CatwalkH * 0.5f, 11.5f), new Vector3(12.0f, CatwalkH, 4.2f), matConcreteTile);
            AddStaircaseRamp("Catwalk_StairsW", new Vector3(-10.2f, 0f, 11.5f), new Vector3(-6.0f, CatwalkH, 11.5f), 3.0f, matDarkMetal);
            AddStaircaseRamp("Catwalk_StairsE", new Vector3(10.2f, 0f, 11.5f), new Vector3(6.0f, CatwalkH, 11.5f), 3.0f, matDarkMetal);
            AddSandbagEmplacement("Catwalk_Rail", new Vector3(0f, CatwalkH, 9.6f), 11.2f, 0.55f);
            AddDesk("Catwalk_ControlDesk", new Vector3(0f, CatwalkH, 12.2f), 2.8f, 0.95f, matDarkMetal);

            // Built-in 2-Room South Dispatch Office inside the Hangar (X: -6.5..+6.5, Z: -13.6..-8.4)!
            const float OffH = 2.45f;
            AddBox("Dispatch_Floor", new Vector3(0f, 0.018f, -11.0f), new Vector3(13.0f, 0.02f, 5.2f), matTileFloor, withCollider: false);
            AddWallWithDoorX("Dispatch_W", -6.5f, -13.6f, -8.4f, -11.0f, 3.0f, 0f, OffH, 0.26f, matPlaster);
            AddWallWithDoorX("Dispatch_E", 6.5f, -13.6f, -8.4f, -11.0f, 3.0f, 0f, OffH, 0.26f, matPlaster);
            AddLowWindowZ("Dispatch_WinW", -3.4f, -8.4f, 3.4f, 0.26f, 0f, OffH, matPlaster);
            AddBox("Dispatch_MidPillar", new Vector3(0f, OffH * 0.5f, -8.4f), new Vector3(1.2f, OffH, 0.26f), matPlaster);
            AddLowWindowZ("Dispatch_WinE", 3.4f, -8.4f, 3.4f, 0.26f, 0f, OffH, matPlaster);
            AddBox("Dispatch_NCornerW", new Vector3(-5.8f, OffH * 0.5f, -8.4f), new Vector3(1.4f, OffH, 0.26f), matPlaster);
            AddBox("Dispatch_NCornerE", new Vector3(5.8f, OffH * 0.5f, -8.4f), new Vector3(1.4f, OffH, 0.26f), matPlaster);
            AddWallWithDoorX("DrywallPartition_Dispatch", 0f, -13.5f, -8.5f, -11.4f, 2.8f, 0f, OffH, 0.20f, matPlaster);
            AddRoofBox("Dispatch_Roof", new Vector3(0f, OffH + 0.14f, -11.0f), new Vector3(13.4f, 0.28f, 5.6f), matRoof);
            AddDesk("Dispatch_DeskW", new Vector3(-3.2f, 0f, -10.8f), 2.2f, 1.0f, matWoodPlank);
            AddServerRack("Dispatch_ServerE", new Vector3(3.6f, 0f, -12.4f), 1.4f, 1.0f);

            // Hangar Detailed Cargo Containers & Industrial Shelving Racks (clear >=3.4m aisles + ammo dump bays!)
            AddDetailedContainer("HangarCont_NW", new Vector3(-9.8f, 0f, 1.2f), 4.8f, 2.3f, matContainer);
            AddDetailedContainer("HangarCont_SE", new Vector3(9.8f, 0f, -1.2f), 4.8f, 2.3f, matContainerBlue);
            AddDetailedContainer("HangarCont_SW", new Vector3(-10.2f, 0f, -9.2f), 4.6f, 2.3f, matContainerRed);
            AddDetailedContainer("HangarCont_NE", new Vector3(10.2f, 0f, 5.2f), 4.6f, 2.3f, matContainerRed);

            AddShelfRack("HangarRack_N", new Vector3(0f, 0f, 3.4f), 3.8f, 1.1f);
            AddShelfRack("HangarRack_S", new Vector3(0f, 0f, -3.4f), 3.8f, 1.1f);

            // --- SECTOR A (WEST DOCK): 2-Room Security KPP + Unloading Truck + Containers ---
            const float KppH = 2.45f;
            AddBox("WestKPP_Floor", new Vector3(-23.0f, 0.015f, 14.5f), new Vector3(9.0f, 0.02f, 6.6f), matTileFloor, withCollider: false);
            AddBox("WestKPP_N", new Vector3(-23.0f, KppH * 0.5f, 17.8f), new Vector3(9.0f, KppH, 0.32f), matPlasterSand);
            AddWallWithDoorZ("WestKPP_S", 11.2f, -27.5f, -18.5f, -21.0f, 3.0f, 0f, KppH, 0.32f, matPlasterSand);
            AddWallWithDoorX("WestKPP_E", -18.5f, 11.2f, 17.8f, 14.5f, 3.0f, 0f, KppH, 0.32f, matPlasterSand);
            AddBox("WestKPP_W", new Vector3(-27.5f, KppH * 0.5f, 14.5f), new Vector3(0.32f, KppH, 6.6f), matPlasterSand);
            AddWallWithDoorX("DrywallPartition_WestKPP", -23.2f, 11.3f, 17.7f, 14.8f, 2.8f, 0f, KppH, 0.20f, matPlaster);
            AddRoofBox("WestKPP_Roof", new Vector3(-23.0f, KppH + 0.14f, 14.5f), new Vector3(9.5f, 0.28f, 7.2f), matRoof);
            AddDesk("WestKPP_Desk", new Vector3(-25.4f, 0f, 13.8f), 1.6f, 1.0f, matWoodPlank);

            AddDetailedTruck("WestDock_Truck", new Vector3(-23.0f, 0f, -11.5f), 0f, matContainer);
            AddSandbagEmplacement("WestDock_SandN", new Vector3(-21.2f, 0f, 4.4f), 0.85f, 3.8f);
            AddSandbagEmplacement("WestDock_SandS", new Vector3(-21.2f, 0f, -4.4f), 0.85f, 3.8f);

            // --- SECTOR C (EAST YARD): 3-Room Workshop / Office Block + Containers + Pickup ---
            AddBox("EastShop_Floor", new Vector3(23.5f, 0.015f, -12.5f), new Vector3(9.6f, 0.02f, 11.0f), matConcreteTile, withCollider: false);
            AddBox("EastShop_E", new Vector3(28.3f, KppH * 0.5f, -12.5f), new Vector3(0.32f, KppH, 11.0f), matBrick);
            AddBox("EastShop_S", new Vector3(23.5f, KppH * 0.5f, -18.0f), new Vector3(9.6f, KppH, 0.32f), matBrick);
            AddWallWithDoorZ("EastShop_N", -7.0f, 18.7f, 28.3f, 23.5f, 3.2f, 0f, KppH, 0.32f, matBrick);
            AddWallWithDoorX("EastShop_W", 18.7f, -18.0f, -7.0f, -12.5f, 3.2f, 0f, KppH, 0.32f, matBrick);
            AddWallWithDoorZ("DrywallPartition_EastShop1", -12.5f, 18.8f, 28.2f, 21.8f, 2.8f, 0f, KppH, 0.20f, matPlaster);
            AddWallWithDoorX("DrywallPartition_EastShop2", 24.0f, -17.9f, -12.6f, -15.2f, 2.8f, 0f, KppH, 0.20f, matPlaster);
            AddRoofBox("EastShop_Roof", new Vector3(23.5f, KppH + 0.14f, -12.5f), new Vector3(10.2f, 0.28f, 11.6f), matRoof);
            AddDesk("EastShop_Office", new Vector3(26.0f, 0f, -15.4f), 1.6f, 1.0f, matWoodPlank);
            AddShelfRack("EastShop_Parts", new Vector3(26.0f, 0f, -9.6f), 2.4f, 1.0f);

            AddDetailedContainer("EastYard_Cont1", new Vector3(23.2f, 0f, 13.5f), 5.8f, 2.4f, matContainerBlue);
            AddDetailedPickup("EastYard_Pickup", new Vector3(23.5f, 0f, 5.2f), 180f, matContainerRed);
            AddSandbagEmplacement("EastYard_SandN", new Vector3(20.6f, 0f, 0.5f), 0.85f, 3.6f);
            AddSandbagEmplacement("EastYard_SandS", new Vector3(20.6f, 0f, -4.5f), 0.85f, 3.0f);

            // Industrial floodlight poles
            AddStreetLamp("DepotLamp_NW", new Vector3(-17.2f, 0f, 10.0f), 1f, 0f);
            AddStreetLamp("DepotLamp_SW", new Vector3(-17.2f, 0f, -10.0f), 1f, 0f);
            AddStreetLamp("DepotLamp_NE", new Vector3(17.2f, 0f, 10.0f), -1f, 0f);
            AddStreetLamp("DepotLamp_SE", new Vector3(17.2f, 0f, -10.0f), -1f, 0f);

            // CoverPoints across West Dock, Hangar, Dispatch, Catwalk & East Workshop
            AddCover(new Vector3(-22.2f, 0f, 4.4f), Vector3.right, low: true);
            AddCover(new Vector3(-22.2f, 0f, -4.4f), Vector3.right, low: true);
            AddCover(new Vector3(-20.1f, 0f, 4.4f), Vector3.left, low: true);
            AddCover(new Vector3(-20.1f, 0f, -4.4f), Vector3.left, low: true);
            AddCover(new Vector3(21.6f, 0f, 0.5f), Vector3.left, low: true);
            AddCover(new Vector3(19.5f, 0f, 0.5f), Vector3.right, low: true);
            AddCover(new Vector3(21.6f, 0f, -4.5f), Vector3.left, low: true);
            AddCover(new Vector3(19.5f, 0f, -4.5f), Vector3.right, low: true);
            AddCover(new Vector3(0f, 0f, 2.2f), Vector3.forward, low: true);
            AddCover(new Vector3(0f, 0f, -2.2f), Vector3.back, low: true);
            AddCover(new Vector3(-3.4f, 0f, -9.5f), Vector3.forward, low: true);
            AddCover(new Vector3(3.4f, 0f, -9.5f), Vector3.forward, low: true);
            AddCover(new Vector3(-6.4f, 0f, 1.2f), Vector3.right, low: false);
            AddCover(new Vector3(6.4f, 0f, -1.2f), Vector3.left, low: false);
            AddCover(new Vector3(-3.0f, CatwalkH, 10.6f), Vector3.back, low: true);
            AddCover(new Vector3(3.0f, CatwalkH, 10.6f), Vector3.back, low: true);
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
                    westPt = RoomOrigin + new Vector3(-25.0f, 0.2f, 0f);
                    eastPt = RoomOrigin + new Vector3(25.0f, 0.2f, 0f);
                    elevPt = RoomOrigin + new Vector3(-1.5f, 2.65f, 0f); // 2nd-floor Command HQ!
                    northPt = RoomOrigin + new Vector3(0f, 0.2f, 18.0f);
                    southPt = RoomOrigin + new Vector3(0f, 0.2f, -18.0f);
                    break;
                case PendingArenaKind.HighwayCheckpoint:
                    westPt = RoomOrigin + new Vector3(-28.5f, 0.2f, 0f);
                    eastPt = RoomOrigin + new Vector3(28.5f, 0.2f, 0f);
                    elevPt = RoomOrigin + new Vector3(19.0f, 1.70f, 12.3f); // Overwatch tower deck!
                    northPt = RoomOrigin + new Vector3(2.0f, 0.2f, 10.5f);  // Inside 4-room Guardhouse!
                    southPt = RoomOrigin + new Vector3(0f, 0.2f, -10.5f);
                    break;
                case PendingArenaKind.UrbanCrossroads:
                    westPt = RoomOrigin + new Vector3(-28.5f, 0.2f, 0f);
                    eastPt = RoomOrigin + new Vector3(28.5f, 0.2f, 0f);
                    elevPt = RoomOrigin + new Vector3(17.0f, 2.55f, 13.0f); // NE 2nd-floor Hotel HVT HQ!
                    northPt = RoomOrigin + new Vector3(0f, 0.2f, 18.0f);
                    southPt = RoomOrigin + new Vector3(0f, 0.2f, -18.0f);
                    break;
                case PendingArenaKind.WarehouseDepot:
                    westPt = RoomOrigin + new Vector3(-26.5f, 0.2f, 0f);
                    eastPt = RoomOrigin + new Vector3(26.5f, 0.2f, 0f);
                    elevPt = RoomOrigin + new Vector3(0f, 1.50f, 11.5f); // North Catwalk!
                    northPt = RoomOrigin + new Vector3(0f, 0.2f, 18.0f);
                    southPt = RoomOrigin + new Vector3(0f, 0.2f, -18.0f);
                    break;
                case PendingArenaKind.Labyrinth:
                    westPt = RoomOrigin + new Vector3(-LabyrinthLayout.SpawnX, 0.2f, 0f);
                    eastPt = RoomOrigin + new Vector3(LabyrinthLayout.SpawnX, 0.2f, 0f);
                    elevPt = RoomOrigin + new Vector3(0f, 0.2f, 2.4f);
                    northPt = RoomOrigin + new Vector3(0f, 0.2f, LabyrinthLayout.CellZ(LabyrinthLayout.Rows - 1));
                    southPt = RoomOrigin + new Vector3(0f, 0.2f, LabyrinthLayout.CellZ(0));
                    break;
                case PendingArenaKind.WarfaceNeon:
                case PendingArenaKind.BattlefieldArena:
                case PendingArenaKind.MirageCs2:
                    float sx = GetArenaSpawnX(kind);
                    westOk = NavMesh.SamplePosition(RoomOrigin + new Vector3(-sx, 1.5f, 0f), out westHit, 14f, -1);
                    eastOk = NavMesh.SamplePosition(RoomOrigin + new Vector3(sx, 1.5f, 0f), out eastHit, 14f, -1);
                    centerOk = NavMesh.SamplePosition(RoomOrigin + new Vector3(0f, 1.5f, 0f), out elevHit, 14f, -1);
                    northOk = NavMesh.SamplePosition(RoomOrigin + new Vector3(0f, 1.5f, 14f), out _, 14f, -1);
                    southOk = NavMesh.SamplePosition(RoomOrigin + new Vector3(0f, 1.5f, -14f), out _, 14f, -1);
                    if (westOk && eastOk)
                    {
                        NavMeshPath pExt = new NavMeshPath();
                        pathWE = NavMesh.CalculatePath(westHit.position, eastHit.position, -1, pExt)
                            && pExt.status != NavMeshPathStatus.PathInvalid;
                    }
                    pathElev = centerOk;
                    return true;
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

            float objY = kind == PendingArenaKind.AssaultHouse && (index % 3 == 0) ? 2.65f : 0.05f;
            laneObj = RoomOrigin + new Vector3(team == 0 ? 2f : -2f, objY, zOff * 0.45f);
            if (kind == PendingArenaKind.Labyrinth)
            {
                LabyrinthLayout.GetSpawn(team, index, out float lx, out float lz, out float ox, out float oz);
                worldPos = RoomOrigin + new Vector3(lx, 0.05f, lz);
                laneObj = RoomOrigin + new Vector3(ox, 0.05f, oz);
            }
        }

        private void BuildExternalArenaGeometry(PendingArenaKind kind)
        {
            string fileName;
            bool pointFilter = false;
            switch (kind)
            {
                case PendingArenaKind.WarfaceNeon:
                    fileName = "map_warface_neon.dwmap";
                    break;
                case PendingArenaKind.BattlefieldArena:
                    fileName = "map_battlefield_arena.dwmap";
                    pointFilter = true;
                    break;
                case PendingArenaKind.MirageCs2:
                    fileName = "map_mirage_cs2.dwmap";
                    break;
                default:
                    BuildCqbKillhouseGeometry();
                    return;
            }

            roomRoot = new GameObject("DummyWarMod_ExtMap_" + kind);
            roomRoot.transform.position = RoomOrigin;

            activeExternalMap = ExternalMapLoader.BuildMapIntoRoot(roomRoot.transform, fileName, pointFilter);
            if (activeExternalMap == null)
            {
                Plugin.Log?.LogWarning($"[TestRoom] Failed to load external map '{fileName}', falling back to CQB Killhouse.");
                Destroy(roomRoot);
                roomRoot = null;
                BuildCqbKillhouseGeometry();
            }
        }
    }
}
