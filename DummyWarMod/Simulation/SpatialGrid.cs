using System;
using System.Collections.Generic;

namespace DummyWarMod.Simulation
{
    /// <summary>
    /// High-performance 2D XZ uniform spatial hash grid backed by flat contiguous arrays
    /// and a generation-stamped open-addressed hash table.
    /// - O(1) Clear() with zero Dictionary/List churn
    /// - Preserves exact FIFO per-cell insertion order for deterministic combat outcomes
    /// - Zero per-query allocations when caller passes a reusable results list
    /// - Contiguous L1 linear fast-path for huge radii (e.g. HearShot 140m) and boolean AnyWithin queries
    /// </summary>
    public sealed class SpatialGrid<T>
    {
        private struct Entry
        {
            public T Item;
            public float X;
            public float Z;
        }

        private const int InitialEntryCapacity = 128;
        private const int InitialTableCapacity = 512; // Must be power of two

        private readonly float cellSize;
        private readonly float invCellSize;

        private Entry[] entries = new Entry[InitialEntryCapacity];
        private int[] nextEntry = new int[InitialEntryCapacity];

        private long[] cellKeys = new long[InitialTableCapacity];
        private int[] cellHeads = new int[InitialTableCapacity];
        private int[] cellTails = new int[InitialTableCapacity];
        private int[] cellStamps = new int[InitialTableCapacity];
        private int tableMask = InitialTableCapacity - 1;
        private int generation = 1;
        private int activeCellCount;

        public int Count { get; private set; }

        private static bool IsFinite(float v)
        {
            return !float.IsNaN(v) && !float.IsInfinity(v);
        }

        public SpatialGrid(float cellSize = 14f)
        {
            this.cellSize = (!IsFinite(cellSize) || cellSize < 1f) ? 1f : cellSize;
            this.invCellSize = 1f / this.cellSize;
        }

        private static long CellKey(int cx, int cz)
        {
            return ((long)cx << 32) | (uint)cz;
        }

        private static int HashCell(int cx, int cz)
        {
            unchecked
            {
                uint h = (uint)cx * 73856093u ^ (uint)cz * 19349663u;
                h ^= h >> 16;
                return (int)h;
            }
        }

        private int Coord(float v)
        {
            if (!IsFinite(v)) return 0;
            float s = v * invCellSize;
            if (!IsFinite(s)) return 0;
            if (s < -1e7f) s = -1e7f;
            else if (s > 1e7f) s = 1e7f;
            int i = (int)s;
            return s < i ? i - 1 : i;
        }

        public void Clear()
        {
            if (Count > 0)
            {
                Array.Clear(entries, 0, Count);
                Count = 0;
            }
            activeCellCount = 0;
            generation++;
            if (generation == int.MaxValue)
            {
                Array.Clear(cellStamps, 0, cellStamps.Length);
                generation = 1;
            }
        }

        private void GrowTable()
        {
            int oldCap = cellKeys.Length;
            int newCap = oldCap * 2;
            int newMask = newCap - 1;

            long[] newKeys = new long[newCap];
            int[] newHeads = new int[newCap];
            int[] newTails = new int[newCap];
            int[] newStamps = new int[newCap];
            int oldGen = generation;

            for (int i = 0; i < oldCap; i++)
            {
                if (cellStamps[i] != oldGen) continue;
                long key = cellKeys[i];
                int cx = (int)(key >> 32);
                int cz = (int)(uint)key;
                int slot = HashCell(cx, cz) & newMask;
                while (newStamps[slot] == 1)
                {
                    slot = (slot + 1) & newMask;
                }
                newStamps[slot] = 1;
                newKeys[slot] = key;
                newHeads[slot] = cellHeads[i];
                newTails[slot] = cellTails[i];
            }

            cellKeys = newKeys;
            cellHeads = newHeads;
            cellTails = newTails;
            cellStamps = newStamps;
            tableMask = newMask;
            generation = 1;
        }

        public void Insert(T item, float x, float z)
        {
            if (float.IsNaN(x) || float.IsNaN(z) || float.IsInfinity(x) || float.IsInfinity(z))
                return;

            int idx = Count;
            if (idx == entries.Length)
            {
                int newLen = entries.Length * 2;
                Array.Resize(ref entries, newLen);
                Array.Resize(ref nextEntry, newLen);
            }

            entries[idx] = new Entry { Item = item, X = x, Z = z };
            nextEntry[idx] = -1;
            Count = idx + 1;

            if ((activeCellCount + 1) * 2 > cellKeys.Length)
            {
                GrowTable();
            }

            int cx = Coord(x);
            int cz = Coord(z);
            long key = CellKey(cx, cz);
            int mask = tableMask;
            int gen = generation;
            int slot = HashCell(cx, cz) & mask;

            while (cellStamps[slot] == gen)
            {
                if (cellKeys[slot] == key)
                {
                    nextEntry[cellTails[slot]] = idx;
                    cellTails[slot] = idx;
                    return;
                }
                slot = (slot + 1) & mask;
            }

            cellStamps[slot] = gen;
            cellKeys[slot] = key;
            cellHeads[slot] = idx;
            cellTails[slot] = idx;
            activeCellCount++;
        }

        private int FindCellHead(int cx, int cz)
        {
            long key = CellKey(cx, cz);
            int mask = tableMask;
            int gen = generation;
            int slot = HashCell(cx, cz) & mask;

            while (cellStamps[slot] == gen)
            {
                if (cellKeys[slot] == key)
                {
                    return cellHeads[slot];
                }
                slot = (slot + 1) & mask;
            }
            return -1;
        }

        private bool ShouldUseLinearForQuery(float x, float z, float radius, out int minX, out int maxX, out int minZ, out int maxZ)
        {
            if (!IsFinite(x) || !IsFinite(z) || !IsFinite(radius) || radius * invCellSize >= 256f || Math.Abs(x) > 1e7f || Math.Abs(z) > 1e7f)
            {
                minX = maxX = minZ = maxZ = 0;
                return true;
            }

            minX = Coord(x - radius);
            maxX = Coord(x + radius);
            minZ = Coord(z - radius);
            maxZ = Coord(z + radius);

            long spanX = (long)maxX - minX + 1L;
            long spanZ = (long)maxZ - minZ + 1L;
            if (spanX <= 0L || spanZ <= 0L || spanX > 256L || spanZ > 256L) return true;
            long cellSpan = spanX * spanZ;
            return cellSpan > 64L && cellSpan > Count;
        }

        private bool ShouldUseLinearForAny(float x, float z, float radius, out int minX, out int maxX, out int minZ, out int maxZ)
        {
            if (Count <= 24 || !IsFinite(x) || !IsFinite(z) || !IsFinite(radius) || radius * invCellSize >= 256f || Math.Abs(x) > 1e7f || Math.Abs(z) > 1e7f)
            {
                minX = maxX = minZ = maxZ = 0;
                return true;
            }

            minX = Coord(x - radius);
            maxX = Coord(x + radius);
            minZ = Coord(z - radius);
            maxZ = Coord(z + radius);

            long spanX = (long)maxX - minX + 1L;
            long spanZ = (long)maxZ - minZ + 1L;
            if (spanX <= 0L || spanZ <= 0L || spanX > 256L || spanZ > 256L) return true;
            return spanX * spanZ * 3L > Count;
        }

        public void QueryRadius(float x, float z, float radius, List<T> results)
        {
            if (results == null) return;
            results.Clear();
            if (Count == 0 || !IsFinite(x) || !IsFinite(z) || !IsFinite(radius) || radius <= 0f)
                return;

            float r2 = radius * radius;
            Entry[] arr = entries;

            if (ShouldUseLinearForQuery(x, z, radius, out int minX, out int maxX, out int minZ, out int maxZ))
            {
                int n = Count;
                for (int i = 0; i < n; i++)
                {
                    float dx = arr[i].X - x;
                    float dz = arr[i].Z - z;
                    if (dx * dx + dz * dz <= r2)
                    {
                        results.Add(arr[i].Item);
                    }
                }
                return;
            }

            int[] next = nextEntry;
            for (int cx = minX; cx <= maxX; cx++)
            {
                for (int cz = minZ; cz <= maxZ; cz++)
                {
                    for (int i = FindCellHead(cx, cz); i >= 0; i = next[i])
                    {
                        float dx = arr[i].X - x;
                        float dz = arr[i].Z - z;
                        if (dx * dx + dz * dz <= r2)
                        {
                            results.Add(arr[i].Item);
                        }
                    }
                }
            }
        }

        public bool AnyWithin(float x, float z, float radius, Predicate<T> filter)
        {
            if (Count == 0 || !IsFinite(x) || !IsFinite(z) || !IsFinite(radius) || radius <= 0f)
                return false;

            float r2 = radius * radius;
            Entry[] arr = entries;

            if (ShouldUseLinearForAny(x, z, radius, out int minX, out int maxX, out int minZ, out int maxZ))
            {
                int n = Count;
                for (int i = 0; i < n; i++)
                {
                    float dx = arr[i].X - x;
                    float dz = arr[i].Z - z;
                    if (dx * dx + dz * dz <= r2 && (filter == null || filter(arr[i].Item)))
                    {
                        return true;
                    }
                }
                return false;
            }

            int[] next = nextEntry;
            for (int cx = minX; cx <= maxX; cx++)
            {
                for (int cz = minZ; cz <= maxZ; cz++)
                {
                    for (int i = FindCellHead(cx, cz); i >= 0; i = next[i])
                    {
                        float dx = arr[i].X - x;
                        float dz = arr[i].Z - z;
                        if (dx * dx + dz * dz <= r2 && (filter == null || filter(arr[i].Item)))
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
            if (Count == 0 || !IsFinite(x) || !IsFinite(z) || !IsFinite(radius) || radius <= 0f)
                return false;

            float r2 = radius * radius;
            Entry[] arr = entries;

            if (ShouldUseLinearForAny(x, z, radius, out int minX, out int maxX, out int minZ, out int maxZ))
            {
                int n = Count;
                for (int i = 0; i < n; i++)
                {
                    float dx = arr[i].X - x;
                    float dz = arr[i].Z - z;
                    if (dx * dx + dz * dz <= r2 && (filter == null || filter(arr[i].Item, state)))
                    {
                        return true;
                    }
                }
                return false;
            }

            int[] next = nextEntry;
            for (int cx = minX; cx <= maxX; cx++)
            {
                for (int cz = minZ; cz <= maxZ; cz++)
                {
                    for (int i = FindCellHead(cx, cz); i >= 0; i = next[i])
                    {
                        float dx = arr[i].X - x;
                        float dz = arr[i].Z - z;
                        if (dx * dx + dz * dz <= r2 && (filter == null || filter(arr[i].Item, state)))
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
