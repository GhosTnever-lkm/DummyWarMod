using System;
using System.Collections.Generic;
using DummyWarMod.Simulation;
using UnityEngine;

namespace DummyWarMod.Maps
{
    public sealed partial class TestRoomBuilder
    {
        public const string LabyrinthSceneId = "Labyrinth";

        public static int LastLabyrinthSeed { get; private set; }

        private static int PickLabyrinthSeed()
        {
            if (TestLab.TestLabConfig.AutoRunEnabled) return TestLab.TestLabConfig.Seed;
            int fixedSeed = ModConfig.LabyrinthSeed != null ? ModConfig.LabyrinthSeed.Value : 0;
            if (fixedSeed != 0) return fixedSeed;
            return (Environment.TickCount & 0x7FFFFFFF) % 99999 + 1;
        }

        // =========================================================================
        //  LABYRINTH (60x36m): new layout every launch, mirrored for both teams.
        //  Wall colour tells the player where he is: blue west, brick centre, sand east.
        // =========================================================================
        private void BuildLabyrinthGeometry()
        {
            const float H = 3.0f;
            const float LowH = 1.15f;
            const float T = 0.5f;
            const float W = LabyrinthLayout.Width;
            const float D = LabyrinthLayout.Depth;
            const float WT = LabyrinthLayout.WallThickness;

            LastLabyrinthSeed = PickLabyrinthSeed();
            var maze = new LabyrinthLayout(LastLabyrinthSeed);

            roomRoot = new GameObject("DummyWarMod_Labyrinth");
            roomRoot.transform.position = RoomOrigin;

            AddBox("LabFloor", new Vector3(0f, -0.35f, 0f), new Vector3(W + 2f, 0.7f, D + 2f), matConcreteTile);
            AddBox("LabPerim_N", new Vector3(0f, H * 0.5f, D * 0.5f + T * 0.5f), new Vector3(W + T * 2f, H, T), matOuterWall);
            AddBox("LabPerim_S", new Vector3(0f, H * 0.5f, -D * 0.5f - T * 0.5f), new Vector3(W + T * 2f, H, T), matOuterWall);
            AddBox("LabPerim_W", new Vector3(-W * 0.5f - T * 0.5f, H * 0.5f, 0f), new Vector3(T, H, D), matOuterWall);
            AddBox("LabPerim_E", new Vector3(W * 0.5f + T * 0.5f, H * 0.5f, 0f), new Vector3(T, H, D), matOuterWall);

            // Team lanes and painted plaza
            AddBox("LabLane_W", new Vector3(-LabyrinthLayout.SpawnX, 0.012f, 0f), new Vector3(3.2f, 0.02f, D - 1f), matAccentAlpha, withCollider: false);
            AddBox("LabLane_E", new Vector3(LabyrinthLayout.SpawnX, 0.012f, 0f), new Vector3(3.2f, 0.02f, D - 1f), matAccentBravo, withCollider: false);
            AddBox("LabPlaza", new Vector3(0f, 0.012f, 0f), new Vector3(10.6f, 0.02f, 10.6f), matTileFloor, withCollider: false);
            for (int s = -1; s <= 1; s += 2)
            {
                AddBox("LabPlazaLineX_" + s, new Vector3(0f, 0.020f, s * 5.2f), new Vector3(10.6f, 0.02f, 0.22f), matDangerStripe, withCollider: false);
                AddBox("LabPlazaLineZ_" + s, new Vector3(s * 5.2f, 0.024f, 0f), new Vector3(0.22f, 0.02f, 10.2f), matDangerStripe, withCollider: false);
            }

            List<LabyrinthWall> walls = maze.BuildWalls();
            for (int i = 0; i < walls.Count; i++)
            {
                LabyrinthWall w = walls[i];
                bool low = w.Kind == LabyrinthWallKind.Low;
                bool wood = w.Kind == LabyrinthWallKind.Wood;
                float h = low ? LowH : H;
                float thick = wood ? 0.09f : (low ? 0.42f : WT);
                Material mat = low ? matBarricade : (wood ? matWoodPlank : ZoneMaterial(w.CenterX));
                string prefix = low ? "ConcreteLow_Lab_" : (wood ? "WoodPartition_Lab_" : "ConcreteWall_Lab_");
                Vector3 size = w.AlongX ? new Vector3(w.Length, h, thick) : new Vector3(thick, h, w.Length);
                AddBox(prefix + i, new Vector3(w.CenterX, h * 0.5f, w.CenterZ), size, mat);
                if (low)
                {
                    Vector3 cap = w.AlongX ? new Vector3(w.Length, 0.05f, thick + 0.06f) : new Vector3(thick + 0.06f, 0.05f, w.Length);
                    AddBox("LabLowCap_" + i, new Vector3(w.CenterX, LowH + 0.025f, w.CenterZ), cap, matDangerStripe, withCollider: false);
                }
            }

            List<LabyrinthPost> posts = maze.BuildPosts();
            for (int i = 0; i < posts.Count; i++)
                AddBox("ConcretePost_Lab_" + i, new Vector3(posts[i].X, (H + 0.08f) * 0.5f, posts[i].Z), new Vector3(0.48f, H + 0.08f, 0.48f), matDarkMetal);

            // Plaza cover: one solid block and four crates, mirrored
            AddBox("ConcreteLow_LabCore", new Vector3(0f, 0.6f, 0f), new Vector3(2.2f, 1.2f, 2.2f), matBarricade);
            AddBox("LabCore_Beacon", new Vector3(0f, 1.9f, 0f), new Vector3(0.36f, 1.4f, 0.36f), matDangerStripe);
            for (int s = -1; s <= 1; s += 2)
            {
                AddBox("WoodCrate_LabA_" + s, new Vector3(3.6f * s, 0.55f, 3.6f * s), new Vector3(1.2f, 1.1f, 1.2f), matCrate, yawDeg: 14f);
                AddBox("WoodCrate_LabB_" + s, new Vector3(-3.6f * s, 0.55f, 3.6f * s), new Vector3(1.2f, 1.1f, 1.2f), matCrate, yawDeg: -11f);
                AddCover(new Vector3(-2.0f * s, 0f, 0f), new Vector3(s, 0f, 0f), low: true);
                AddCover(new Vector3(0f, 0f, -2.0f * s), new Vector3(0f, 0f, s), low: true);
            }

            List<LabyrinthCover> covers = maze.BuildCovers();
            for (int i = 0; i < covers.Count; i++)
                AddCover(new Vector3(covers[i].X, 0f, covers[i].Z), new Vector3(covers[i].FacingX, 0f, covers[i].FacingZ), covers[i].Low);

            Plugin.Log?.LogInfo($"[Labyrinth] seed={LastLabyrinthSeed} walls={walls.Count} posts={posts.Count} covers={covers.Count}");
        }

        private Material ZoneMaterial(float x)
        {
            if (x < -9f) return matPlasterBlue;
            return x > 9f ? matPlasterSand : matBrick;
        }
    }
}
