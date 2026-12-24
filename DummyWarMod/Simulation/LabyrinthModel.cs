using System;
using System.Collections.Generic;

namespace DummyWarMod.Simulation
{
    public enum LabyrinthWallKind
    {
        Solid = 0,      // Full-height concrete, stops bullets
        Wood = 1,       // Full-height plank wall, bullets go through
        Low = 2         // Chest-high barrier, can be fired over
    }

    public struct LabyrinthWall
    {
        public float CenterX;
        public float CenterZ;
        public float Length;
        public bool AlongX;
        public LabyrinthWallKind Kind;
    }

    public struct LabyrinthPost
    {
        public float X;
        public float Z;
    }

    public struct LabyrinthCover
    {
        public float X;
        public float Z;
        public float FacingX;
        public float FacingZ;
        public bool Low;
    }

    /// <summary>
    /// Seeded labyrinth layout. Every edge is opened together with its mirror image around the centre,
    /// so both teams always get the same routes. Most dead ends are opened into loops, so there is
    /// more than one way through and a single defender cannot lock the map.
    /// </summary>
    public sealed class LabyrinthLayout
    {
        public const int Cols = 15;
        public const int Rows = 9;
        public const float CellSize = 4.0f;
        public const float Width = Cols * CellSize;   // 60 m
        public const float Depth = Rows * CellSize;   // 36 m
        public const float WallThickness = 0.34f;
        public const float SpawnX = 28.0f;
        public const int MaxCovers = 64;

        private const int PlazaMinCol = 6, PlazaMaxCol = 8, PlazaMinRow = 3, PlazaMaxRow = 5;

        private readonly bool[,] openEast = new bool[Cols - 1, Rows];
        private readonly bool[,] openNorth = new bool[Cols, Rows - 1];
        private readonly LabyrinthWallKind[,] kindEast = new LabyrinthWallKind[Cols - 1, Rows];
        private readonly LabyrinthWallKind[,] kindNorth = new LabyrinthWallKind[Cols, Rows - 1];
        private readonly int[] parent = new int[Cols * Rows];

        public int Seed { get; }

        public LabyrinthLayout(int seed)
        {
            Seed = seed;
            Generate(new SimRng(seed));
        }

        public static float CellX(int col) => (col - (Cols - 1) * 0.5f) * CellSize;
        public static float CellZ(int row) => (row - (Rows - 1) * 0.5f) * CellSize;

        public bool IsOpenEast(int col, int row) => col >= 0 && col < Cols - 1 && row >= 0 && row < Rows && openEast[col, row];
        public bool IsOpenNorth(int col, int row) => col >= 0 && col < Cols && row >= 0 && row < Rows - 1 && openNorth[col, row];

        public int OpenSides(int col, int row)
        {
            int n = 0;
            if (IsOpenEast(col, row)) n++;
            if (IsOpenEast(col - 1, row)) n++;
            if (IsOpenNorth(col, row)) n++;
            if (IsOpenNorth(col, row - 1)) n++;
            return n;
        }

        private static int Id(int col, int row) => row * Cols + col;

        private int Find(int i)
        {
            while (parent[i] != i)
            {
                parent[i] = parent[parent[i]];
                i = parent[i];
            }
            return i;
        }

        private bool Join(int a, int b)
        {
            int ra = Find(a), rb = Find(b);
            if (ra == rb) return false;
            parent[ra] = rb;
            return true;
        }

        private void OpenEast(int c, int r)
        {
            int mc = Cols - 2 - c, mr = Rows - 1 - r;
            openEast[c, r] = true;
            openEast[mc, mr] = true;
            Join(Id(c, r), Id(c + 1, r));
            Join(Id(mc, mr), Id(mc + 1, mr));
        }

        private void OpenNorth(int c, int r)
        {
            int mc = Cols - 1 - c, mr = Rows - 2 - r;
            openNorth[c, r] = true;
            openNorth[mc, mr] = true;
            Join(Id(c, r), Id(c, r + 1));
            Join(Id(mc, mr), Id(mc, mr + 1));
        }

        private void Generate(SimRng rng)
        {
            for (int i = 0; i < parent.Length; i++) parent[i] = i;

            // Open staging lane along each spawn side and three guaranteed exits from it
            for (int r = 0; r < Rows - 1; r++) OpenNorth(0, r);
            OpenEast(0, 1);
            OpenEast(0, Rows / 2);
            OpenEast(0, Rows - 2);

            // Central plaza
            for (int c = PlazaMinCol; c <= PlazaMaxCol; c++)
                for (int r = PlazaMinRow; r <= PlazaMaxRow; r++)
                {
                    if (c < PlazaMaxCol) OpenEast(c, r);
                    if (r < PlazaMaxRow) OpenNorth(c, r);
                }

            // Random spanning labyrinth. Edge index: even = east, odd = north
            var edges = new List<int>(Cols * Rows * 2);
            for (int r = 0; r < Rows; r++)
                for (int c = 0; c < Cols; c++)
                {
                    if (c < Cols - 1) edges.Add(Id(c, r) * 2);
                    if (r < Rows - 1) edges.Add(Id(c, r) * 2 + 1);
                }
            for (int i = edges.Count - 1; i > 0; i--)
            {
                int j = rng.RangeInt(0, i + 1);
                int t = edges[i];
                edges[i] = edges[j];
                edges[j] = t;
            }
            for (int i = 0; i < edges.Count; i++)
            {
                int cell = edges[i] / 2;
                int c = cell % Cols, r = cell / Cols;
                if ((edges[i] & 1) == 0)
                {
                    if (Find(Id(c, r)) != Find(Id(c + 1, r))) OpenEast(c, r);
                }
                else if (Find(Id(c, r)) != Find(Id(c, r + 1))) OpenNorth(c, r);
            }

            // Turn most dead ends into loops
            var options = new List<int>(4);
            for (int r = 0; r < Rows; r++)
                for (int c = 0; c < Cols; c++)
                {
                    if (OpenSides(c, r) > 1 || rng.NextFloat() > 0.85f) continue;
                    options.Clear();
                    if (c < Cols - 1 && !openEast[c, r]) options.Add(0);
                    if (c > 0 && !openEast[c - 1, r]) options.Add(1);
                    if (r < Rows - 1 && !openNorth[c, r]) options.Add(2);
                    if (r > 0 && !openNorth[c, r - 1]) options.Add(3);
                    if (options.Count == 0) continue;
                    switch (options[rng.RangeInt(0, options.Count)])
                    {
                        case 0: OpenEast(c, r); break;
                        case 1: OpenEast(c - 1, r); break;
                        case 2: OpenNorth(c, r); break;
                        default: OpenNorth(c, r - 1); break;
                    }
                }

            // Wall material, mirrored as well so cover quality is equal
            for (int r = 0; r < Rows; r++)
                for (int c = 0; c < Cols - 1; c++)
                {
                    LabyrinthWallKind k = RollKind(rng);
                    kindEast[c, r] = k;
                    kindEast[Cols - 2 - c, Rows - 1 - r] = k;
                }
            for (int r = 0; r < Rows - 1; r++)
                for (int c = 0; c < Cols; c++)
                {
                    LabyrinthWallKind k = RollKind(rng);
                    kindNorth[c, r] = k;
                    kindNorth[Cols - 1 - c, Rows - 2 - r] = k;
                }
        }

        private static LabyrinthWallKind RollKind(SimRng rng)
        {
            float v = rng.NextFloat();
            return v < 0.70f ? LabyrinthWallKind.Solid : (v < 0.86f ? LabyrinthWallKind.Wood : LabyrinthWallKind.Low);
        }

        // Wall lines run between lattice nodes. Node (i, j) sits at the corner between cells i-1 / i and j-1 / j.
        private static float NodeX(int i) => (i - Cols * 0.5f) * CellSize;
        private static float NodeZ(int j) => (j - Rows * 0.5f) * CellSize;

        private bool WallAlongX(int col, int nodeRow, out LabyrinthWallKind kind)
        {
            kind = LabyrinthWallKind.Solid;
            if (col < 0 || col >= Cols || nodeRow < 1 || nodeRow >= Rows || openNorth[col, nodeRow - 1]) return false;
            kind = kindNorth[col, nodeRow - 1];
            return true;
        }

        private bool WallAlongZ(int nodeCol, int row, out LabyrinthWallKind kind)
        {
            kind = LabyrinthWallKind.Solid;
            if (row < 0 || row >= Rows || nodeCol < 1 || nodeCol >= Cols || openEast[nodeCol - 1, row]) return false;
            kind = kindEast[nodeCol - 1, row];
            return true;
        }

        /// <summary>Interior walls with collinear neighbours of the same kind merged into one box.</summary>
        public List<LabyrinthWall> BuildWalls()
        {
            var walls = new List<LabyrinthWall>(120);
            for (int j = 1; j < Rows; j++)
                for (int c = 0; c < Cols; c++)
                {
                    if (!WallAlongX(c, j, out LabyrinthWallKind k)) continue;
                    int start = c;
                    while (c + 1 < Cols && WallAlongX(c + 1, j, out LabyrinthWallKind n) && n == k) c++;
                    walls.Add(new LabyrinthWall
                    {
                        CenterX = (NodeX(start) + NodeX(c + 1)) * 0.5f,
                        CenterZ = NodeZ(j),
                        Length = (c + 1 - start) * CellSize,
                        AlongX = true,
                        Kind = k
                    });
                }
            for (int i = 1; i < Cols; i++)
                for (int r = 0; r < Rows; r++)
                {
                    if (!WallAlongZ(i, r, out LabyrinthWallKind k)) continue;
                    int start = r;
                    while (r + 1 < Rows && WallAlongZ(i, r + 1, out LabyrinthWallKind n) && n == k) r++;
                    walls.Add(new LabyrinthWall
                    {
                        CenterX = NodeX(i),
                        CenterZ = (NodeZ(start) + NodeZ(r + 1)) * 0.5f,
                        Length = (r + 1 - start) * CellSize,
                        AlongX = false,
                        Kind = k
                    });
                }
            return walls;
        }

        /// <summary>Pillars on corners, junctions and wall ends. Straight runs do not need one.</summary>
        public List<LabyrinthPost> BuildPosts()
        {
            var posts = new List<LabyrinthPost>(112);
            for (int i = 1; i < Cols; i++)
                for (int j = 1; j < Rows; j++)
                {
                    bool w = WallAlongX(i - 1, j, out LabyrinthWallKind kw);
                    bool e = WallAlongX(i, j, out LabyrinthWallKind ke);
                    bool s = WallAlongZ(i, j - 1, out LabyrinthWallKind ks);
                    bool n = WallAlongZ(i, j, out LabyrinthWallKind kn);
                    if (!w && !e && !s && !n) continue;
                    bool straight = (w && e && !s && !n && kw == ke) || (s && n && !w && !e && ks == kn);
                    if (!straight) posts.Add(new LabyrinthPost { X = NodeX(i), Z = NodeZ(j) });
                }
            return posts;
        }

        /// <summary>Cover on both sides of low barriers and beside the free ends of full-height walls.</summary>
        public List<LabyrinthCover> BuildCovers()
        {
            const float Off = 0.85f;
            var covers = new List<LabyrinthCover>(MaxCovers);
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 1; i < Cols; i++)
                    for (int r = 0; r < Rows; r++)
                    {
                        if (!WallAlongZ(i, r, out LabyrinthWallKind k) || (k == LabyrinthWallKind.Low) != (pass == 0)) continue;
                        if (pass == 1 && !IsFreeEndZ(i, r)) continue;
                        AddPair(covers, NodeX(i), CellZ(r), Off, 0f, pass == 0);
                    }
                for (int j = 1; j < Rows; j++)
                    for (int c = 0; c < Cols; c++)
                    {
                        if (!WallAlongX(c, j, out LabyrinthWallKind k) || (k == LabyrinthWallKind.Low) != (pass == 0)) continue;
                        if (pass == 1 && !IsFreeEndX(c, j)) continue;
                        AddPair(covers, CellX(c), NodeZ(j), 0f, Off, pass == 0);
                    }
            }

            // Thin out evenly when a layout produces too many, keeping pairs together
            if (covers.Count <= MaxCovers) return covers;
            var kept = new List<LabyrinthCover>(MaxCovers);
            int pairs = covers.Count / 2, keepPairs = MaxCovers / 2;
            for (int p = 0; p < keepPairs; p++)
            {
                int src = p * pairs / keepPairs;
                kept.Add(covers[src * 2]);
                kept.Add(covers[src * 2 + 1]);
            }
            return kept;
        }

        private static void AddPair(List<LabyrinthCover> list, float x, float z, float ox, float oz, bool low)
        {
            float fx = ox > 0f ? 1f : 0f, fz = oz > 0f ? 1f : 0f;
            list.Add(new LabyrinthCover { X = x + ox, Z = z + oz, FacingX = -fx, FacingZ = -fz, Low = low });
            list.Add(new LabyrinthCover { X = x - ox, Z = z - oz, FacingX = fx, FacingZ = fz, Low = low });
        }

        private bool IsFreeEndZ(int i, int r)
        {
            return NodeDegree(i, r) == 1 || NodeDegree(i, r + 1) == 1;
        }

        private bool IsFreeEndX(int c, int j)
        {
            return NodeDegree(c, j) == 1 || NodeDegree(c + 1, j) == 1;
        }

        private int NodeDegree(int i, int j)
        {
            if (i <= 0 || i >= Cols || j <= 0 || j >= Rows) return 4; // touches the perimeter
            int d = 0;
            if (WallAlongX(i - 1, j, out _)) d++;
            if (WallAlongX(i, j, out _)) d++;
            if (WallAlongZ(i, j - 1, out _)) d++;
            if (WallAlongZ(i, j, out _)) d++;
            return d;
        }

        /// <summary>Spawn point in the staging lane plus a first objective: centre, north route or south route.</summary>
        public static void GetSpawn(int team, int index, out float x, out float z, out float objX, out float objZ)
        {
            int i = Math.Max(0, index);
            int layer = (i / 8) % 3;
            float back = layer == 0 ? 0f : (layer == 1 ? -1.1f : 1.1f);
            x = -SpawnX + back;
            z = -14f + (i % 8) * CellSize;
            int route = i % 3;
            objX = route == 0 ? 0f : CellX(9);
            objZ = route == 0 ? 0f : (route == 1 ? CellZ(Rows - 2) : CellZ(1));
            if (team != 0)
            {
                x = -x;
                z = -z;
                objX = -objX;
                objZ = -objZ;
            }
        }
    }
}
