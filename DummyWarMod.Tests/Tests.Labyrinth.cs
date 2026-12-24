using System;
using System.Collections.Generic;
using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
        private static void TestLabyrinthConnectedMirroredAndLooped()
        {
            const int C = LabyrinthLayout.Cols, R = LabyrinthLayout.Rows;
            for (int seed = 1; seed <= 300; seed++)
            {
                var m = new LabyrinthLayout(seed);

                // Every cell must be reachable
                var seen = new bool[C, R];
                var queue = new Queue<(int c, int r)>();
                queue.Enqueue((0, 0));
                seen[0, 0] = true;
                int count = 0, openEdges = 0, deadEnds = 0;
                void Visit(int c, int r)
                {
                    if (seen[c, r]) return;
                    seen[c, r] = true;
                    queue.Enqueue((c, r));
                }
                while (queue.Count > 0)
                {
                    var (c, r) = queue.Dequeue();
                    count++;
                    if (m.IsOpenEast(c, r)) { openEdges++; Visit(c + 1, r); }
                    if (m.IsOpenNorth(c, r)) { openEdges++; Visit(c, r + 1); }
                    if (m.IsOpenEast(c - 1, r)) Visit(c - 1, r);
                    if (m.IsOpenNorth(c, r - 1)) Visit(c, r - 1);
                    if (m.OpenSides(c, r) == 1) deadEnds++;
                }
                Assert(count == C * R, $"Labyrinth seed {seed}: only {count}/{C * R} cells reachable");
                Assert(openEdges > C * R + 6, $"Labyrinth seed {seed}: too few loops ({openEdges} open edges)");
                Assert(deadEnds <= 14, $"Labyrinth seed {seed}: {deadEnds} dead ends");

                // Both teams must get the same map
                for (int c = 0; c < C; c++)
                    for (int r = 0; r < R; r++)
                    {
                        if (c < C - 1) Assert(m.IsOpenEast(c, r) == m.IsOpenEast(C - 2 - c, R - 1 - r), $"Seed {seed}: east edge not mirrored");
                        if (r < R - 1) Assert(m.IsOpenNorth(c, r) == m.IsOpenNorth(C - 1 - c, R - 2 - r), $"Seed {seed}: north edge not mirrored");
                    }
            }

            var a = new LabyrinthLayout(77).BuildWalls();
            var b = new LabyrinthLayout(77).BuildWalls();
            var other = new LabyrinthLayout(78).BuildWalls();
            Assert(a.Count == b.Count && a[0].CenterX == b[0].CenterX, "Same seed must give the same labyrinth");
            bool differs = a.Count != other.Count;
            for (int i = 0; !differs && i < a.Count; i++)
                differs = a[i].CenterX != other[i].CenterX || a[i].CenterZ != other[i].CenterZ || a[i].Length != other[i].Length;
            Assert(differs, "Different seeds must give different labyrinths");
        }

        private static void TestHitDirectionAngles()
        {
            // Camera looks north (+Z). A bullet flying south came from the front, one flying west came from the right.
            Assert(Math.Abs(HitDirectionModel.ScreenAngleDeg(0f, -1f, 0f)) < 0.01f, "Front hit must be at the top");
            Assert(Math.Abs(HitDirectionModel.ScreenAngleDeg(-1f, 0f, 0f) - 90f) < 0.01f, "Right hit must be at +90");
            Assert(Math.Abs(HitDirectionModel.ScreenAngleDeg(1f, 0f, 0f) + 90f) < 0.01f, "Left hit must be at -90");
            Assert(Math.Abs(Math.Abs(HitDirectionModel.ScreenAngleDeg(0f, 1f, 0f)) - 180f) < 0.01f, "Rear hit must be at the bottom");
            Assert(Math.Abs(HitDirectionModel.ScreenAngleDeg(-1f, 0f, 90f)) < 0.01f, "Turning towards the source must centre the marker");
            Assert(HitDirectionModel.Alpha(0f) == 1f && HitDirectionModel.Alpha(HitDirectionModel.ShowSeconds) == 0f && HitDirectionModel.Alpha(float.NaN) == 0f, "Fade bounds");
        }

        private static void TestLoosePropPushesBounded()
        {
            for (int i = 0; i <= 100; i++)
            {
                LoosePropSpec s = LoosePropModel.Pick(i / 100f);
                float dv = LoosePropModel.BulletImpulse(s.MassKg) / s.MassKg;
                Assert(dv > 0.4f && dv < 3f, $"{s.Kind}: bullet speed {dv:0.00} m/s is out of range");
            }
            Assert(LoosePropModel.BlastDeltaV(1f, 1f) > LoosePropModel.BlastDeltaV(4f, 1f), "Blast push must fall with distance");
            Assert(LoosePropModel.BlastDeltaV(LoosePropModel.BlastRadiusM, 1f) == 0f, "No push outside the blast radius");
            Assert(LoosePropModel.BlastDeltaV(0f, 100f) <= LoosePropModel.MaxBlastDeltaV, "Blast push must be capped");
            Assert(LoosePropModel.BlastDeltaV(float.NaN, 1f) == 0f && LoosePropModel.BlastDeltaV(1f, float.NaN) == 0f, "NaN must give no push");
        }

        private static void TestLabyrinthSpawnsAndCoversStayClearOfWalls()
        {
            for (int seed = 1; seed <= 60; seed++)
            {
                var m = new LabyrinthLayout(seed);
                List<LabyrinthWall> walls = m.BuildWalls();
                List<LabyrinthCover> covers = m.BuildCovers();
                Assert(walls.Count > 20 && walls.Count < 150, $"Seed {seed}: wall count {walls.Count}");
                Assert(covers.Count >= 12 && covers.Count <= LabyrinthLayout.MaxCovers, $"Seed {seed}: cover count {covers.Count}");

                void Clear(float x, float z, string what)
                {
                    Assert(Math.Abs(x) < LabyrinthLayout.Width * 0.5f - 0.4f && Math.Abs(z) < LabyrinthLayout.Depth * 0.5f - 0.4f, $"Seed {seed}: {what} outside the map");
                    for (int i = 0; i < walls.Count; i++)
                    {
                        float hx = walls[i].AlongX ? walls[i].Length * 0.5f : 0.21f;
                        float hz = walls[i].AlongX ? 0.21f : walls[i].Length * 0.5f;
                        float dx = Math.Max(0f, Math.Abs(x - walls[i].CenterX) - hx);
                        float dz = Math.Max(0f, Math.Abs(z - walls[i].CenterZ) - hz);
                        Assert(dx * dx + dz * dz > 0.36f * 0.36f, $"Seed {seed}: {what} is inside a wall at {x:0.0},{z:0.0}");
                    }
                }

                for (int i = 0; i < covers.Count; i++) Clear(covers[i].X, covers[i].Z, "cover");
                for (int i = 0; i < 24; i++)
                {
                    LabyrinthLayout.GetSpawn(0, i, out float ax, out float az, out float aox, out float aoz);
                    LabyrinthLayout.GetSpawn(1, i, out float bx, out float bz, out float box, out float boz);
                    Assert(ax == -bx && az == -bz && aox == -box && aoz == -boz, "Spawns must be mirrored");
                    Clear(ax, az, "spawn");
                    if (aox != 0f) Clear(aox, aoz, "objective");
                }
            }
        }
    }
}
