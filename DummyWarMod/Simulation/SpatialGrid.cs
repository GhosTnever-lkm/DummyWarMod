using System;
using System.Collections.Generic;

namespace DummyWarMod.Simulation
{
    /// <summary>
    /// High-performance 2D XZ uniform spatial hash grid.
    /// Replaces O(N^2) linear scans in Avoidance, Cover Crowding, Perception, and Shot Hearing.
    /// Zero per-query allocations when caller passes a reusable results list.
    /// </summary>
    public sealed class SpatialGrid<T>
    {
        private struct Entry
        {
            public T Item;
            public float X;
            public float Z;
        }

        private readonly float cellSize;
        private readonly float invCellSize;
        private readonly Dictionary<long, List<Entry>> buckets = new Dictionary<long, List<Entry>>(256);
        private readonly Stack<List<Entry>> pool = new Stack<List<Entry>>(256);
        private readonly List<long> activeKeys = new List<long>(256);

        public int Count { get; private set; }

        public SpatialGrid(float cellSize = 14f)
        {
            this.cellSize = cellSize < 1f ? 1f : cellSize;
            this.invCellSize = 1f / this.cellSize;
        }

        private static long CellKey(int cx, int cz)
        {
            return ((long)cx << 32) ^ (uint)cz;
        }

        private int Coord(float v) => (int)Math.Floor(v * invCellSize);

        public void Clear()
        {
            for (int i = 0; i < activeKeys.Count; i++)
            {
                long k = activeKeys[i];
                if (buckets.TryGetValue(k, out List<Entry> list))
                {
                    list.Clear();
                    pool.Push(list);
                    buckets.Remove(k);
                }
            }
            activeKeys.Clear();
            Count = 0;
        }

        public void Insert(T item, float x, float z)
        {
            int cx = Coord(x);
            int cz = Coord(z);
            long key = CellKey(cx, cz);
            if (!buckets.TryGetValue(key, out List<Entry> list))
            {
                list = pool.Count > 0 ? pool.Pop() : new List<Entry>(8);
                buckets[key] = list;
                activeKeys.Add(key);
            }
            list.Add(new Entry { Item = item, X = x, Z = z });
            Count++;
        }

        public void QueryRadius(float x, float z, float radius, List<T> results)
        {
            results.Clear();
            if (Count == 0 || radius <= 0f) return;

            int minX = Coord(x - radius);
            int maxX = Coord(x + radius);
            int minZ = Coord(z - radius);
            int maxZ = Coord(z + radius);
            float r2 = radius * radius;

            for (int cx = minX; cx <= maxX; cx++)
            {
                for (int cz = minZ; cz <= maxZ; cz++)
                {
                    if (!buckets.TryGetValue(CellKey(cx, cz), out List<Entry> list)) continue;
                    for (int i = 0; i < list.Count; i++)
                    {
                        Entry e = list[i];
                        float dx = e.X - x;
                        float dz = e.Z - z;
                        if (dx * dx + dz * dz <= r2)
                        {
                            results.Add(e.Item);
                        }
                    }
                }
            }
        }

        public bool AnyWithin(float x, float z, float radius, Predicate<T> filter)
        {
            if (Count == 0 || radius <= 0f) return false;
            int minX = Coord(x - radius);
            int maxX = Coord(x + radius);
            int minZ = Coord(z - radius);
            int maxZ = Coord(z + radius);
            float r2 = radius * radius;

            for (int cx = minX; cx <= maxX; cx++)
            {
                for (int cz = minZ; cz <= maxZ; cz++)
                {
                    if (!buckets.TryGetValue(CellKey(cx, cz), out List<Entry> list)) continue;
                    for (int i = 0; i < list.Count; i++)
                    {
                        Entry e = list[i];
                        float dx = e.X - x;
                        float dz = e.Z - z;
                        if (dx * dx + dz * dz <= r2 && (filter == null || filter(e.Item)))
                        {
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        public bool AnyWithin<TState>(float x, float z, float radius, TState state, Func<T, TState, bool> filter)
        {
            if (Count == 0 || radius <= 0f) return false;
            int minX = Coord(x - radius);
            int maxX = Coord(x + radius);
            int minZ = Coord(z - radius);
            int maxZ = Coord(z + radius);
            float r2 = radius * radius;

            for (int cx = minX; cx <= maxX; cx++)
            {
                for (int cz = minZ; cz <= maxZ; cz++)
                {
                    if (!buckets.TryGetValue(CellKey(cx, cz), out List<Entry> list)) continue;
                    for (int i = 0; i < list.Count; i++)
                    {
                        Entry e = list[i];
                        float dx = e.X - x;
                        float dz = e.Z - z;
                        if (dx * dx + dz * dz <= r2 && (filter == null || filter(e.Item, state)))
                        {
                            return true;
                        }
                    }
                }
            }
            return false;
        }
    }
}
