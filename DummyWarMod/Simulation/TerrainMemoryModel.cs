using System;

namespace DummyWarMod.Simulation
{
    /// <summary>
    /// What one soldier knows about the ground: only cells he has seen or walked. Unknown ground is assumed open, so he
    /// sets off towards the goal, meets walls, remembers them and re-plans, the way a man does in an unfamiliar place.
    /// No UnityEngine dependency.
    /// </summary>
    public sealed class TerrainMemory
    {
        public const float Cell = 1f;
        private const int Capacity = 8192;          // power of two
        private const int ForgetAbove = 5600;
        private const int Offset = 16384;
        private const sbyte Wall = -8;              // bumped into it: stays until he walks through
        private const float SameFloorM = 1.9f;

        private readonly int[] keys = new int[Capacity]; // 0 = empty
        private readonly sbyte[] score = new sbyte[Capacity];
        private readonly short[] height = new short[Capacity];
        private int count;

        private readonly float[] dangerX = new float[6], dangerZ = new float[6], dangerUntil = new float[6];
        private int nextDanger;

        public int KnownCells => count;

        private static int C(float v) => (int)Math.Floor(SimMath.Clamp(SimMath.Sanitize(v), -16000f, 16000f) / Cell);
        private static int Key(int x, int z) => (((x + Offset) & 0x7FFF) << 15 | ((z + Offset) & 0x7FFF)) + 1;

        private int Slot(int key)
        {
            int i = (int)((uint)key * 2654435769u >> 19) & (Capacity - 1);
            while (keys[i] != 0 && keys[i] != key) i = (i + 1) & (Capacity - 1);
            return i;
        }

        public void Clear()
        {
            Array.Clear(keys, 0, Capacity);
            count = 0;
            Array.Clear(dangerUntil, 0, dangerUntil.Length);
        }

        private void Note(int x, int z, float y, int delta, bool wall)
        {
            int key = Key(x, z), i = Slot(key);
            short h = (short)SimMath.Clamp(SimMath.Sanitize(y) * 4f, -32000f, 32000f);
            if (keys[i] == 0)
            {
                if (count >= Capacity - 64) return;
                keys[i] = key; score[i] = 0; count++;
            }
            else if (Math.Abs(h - height[i]) > SameFloorM * 4f) score[i] = 0; // another storey: the latest one is remembered
            height[i] = h;
            if (wall) { score[i] = Wall; return; }
            if (score[i] == Wall && delta < 4) return;
            int s = (score[i] == Wall ? 0 : score[i]) + delta;
            score[i] = (sbyte)(s > 4 ? 4 : s < -4 ? -4 : s);
        }

        /// <summary>A clear line of ground from a to b.</summary>
        public void SeeOpen(float ax, float az, float bx, float bz, float ay, float by)
        {
            float dx = bx - ax, dz = bz - az, len = SimMath.Sqrt(dx * dx + dz * dz);
            int n = (int)(Math.Min(len, 60f) / (Cell * 0.9f));
            for (int i = 0; i <= n; i++)
            {
                float t = n == 0 ? 0f : i / (float)(n + 1);
                Note(C(ax + dx * t), C(az + dz * t), ay + (by - ay) * t, 1, false);
            }
        }

        public void SeeEdge(float x, float z, float y) => Note(C(x), C(z), y, -2, false);
        public void Bump(float x, float z, float y) => Note(C(x), C(z), y, 0, true);
        public void Stand(float x, float z, float y) => Note(C(x), C(z), y, 4, false);

        public void NoteDanger(float x, float z, float until)
        {
            for (int i = 0; i < dangerX.Length; i++)
            {
                float dx = dangerX[i] - x, dz = dangerZ[i] - z;
                if (dangerUntil[i] > 0f && dx * dx + dz * dz < 25f) { dangerUntil[i] = Math.Max(dangerUntil[i], until); return; }
            }
            dangerX[nextDanger] = x; dangerZ[nextDanger] = z; dangerUntil[nextDanger] = until;
            nextDanger = (nextDanger + 1) % dangerX.Length;
        }

        /// <summary>-1 known obstacle, 0 never seen, 1 known open.</summary>
        public int Look(float x, float z, float y) => Look(C(x), C(z), y);

        private int Look(int x, int z, float y)
        {
            int i = Slot(Key(x, z));
            if (keys[i] == 0 || Math.Abs(height[i] * 0.25f - y) > SameFloorM + 2.6f) return 0;
            int s = score[i];
            if (s < 0) return Math.Abs(height[i] * 0.25f - y) <= SameFloorM ? -1 : 0;
            return s > 0 ? 1 : 0;
        }

        public bool KnowsPlace(float x, float z, float y)
        {
            int cx = C(x), cz = C(z);
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                    if (Look(cx + dx, cz + dz, y) != 0) return true;
            return false;
        }

        /// <summary>Memory is finite: what lies far away fades first.</summary>
        public void ForgetFar(float x, float z)
        {
            if (count < ForgetAbove) return;
            float r = 70f;
            while (count >= ForgetAbove * 3 / 4 && r > 20f)
            {
                Compact(x, z, r);
                r -= 12f;
            }
        }

        private static readonly int[] tmpKeys = new int[Capacity];
        private static readonly sbyte[] tmpScore = new sbyte[Capacity];
        private static readonly short[] tmpHeight = new short[Capacity];

        private void Compact(float x, float z, float radius)
        {
            Array.Copy(keys, tmpKeys, Capacity); Array.Copy(score, tmpScore, Capacity); Array.Copy(height, tmpHeight, Capacity);
            Array.Clear(keys, 0, Capacity);
            count = 0;
            for (int i = 0; i < Capacity; i++)
            {
                int k = tmpKeys[i];
                if (k == 0) continue;
                float dx = (((k - 1) >> 15) - Offset) * Cell - x, dz = (((k - 1) & 0x7FFF) - Offset) * Cell - z;
                if (dx * dx + dz * dz > radius * radius) continue;
                int s = Slot(k);
                keys[s] = k; score[s] = tmpScore[i]; height[s] = tmpHeight[i]; count++;
            }
        }

        // ---- route search over the memory (one thread: buffers are shared)
        private const int MaxNodes = 4096;
        private const int NodeHash = 16384;
        private static readonly int[] nx = new int[MaxNodes], nz = new int[MaxNodes], parent = new int[MaxNodes], heap = new int[MaxNodes * 4];
        private static readonly float[] g = new float[MaxNodes], f = new float[MaxNodes], heapF = new float[MaxNodes * 4];
        private static readonly bool[] closed = new bool[MaxNodes];
        private static readonly int[] hashKey = new int[NodeHash], hashNode = new int[NodeHash], hashStamp = new int[NodeHash];
        private static int stamp, nodes, heapCount;

        private static int FindNode(int x, int z, bool create)
        {
            int key = Key(x, z), i = (int)((uint)key * 2654435769u >> 18) & (NodeHash - 1);
            while (hashStamp[i] == stamp)
            {
                if (hashKey[i] == key) return hashNode[i];
                i = (i + 1) & (NodeHash - 1);
            }
            if (!create || nodes >= MaxNodes) return -1;
            hashStamp[i] = stamp; hashKey[i] = key; hashNode[i] = nodes;
            nx[nodes] = x; nz[nodes] = z; g[nodes] = float.MaxValue; closed[nodes] = false; parent[nodes] = -1;
            return nodes++;
        }

        private static void Push(int node, float cost)
        {
            if (heapCount >= heap.Length) return;
            int i = heapCount++;
            while (i > 0)
            {
                int p = (i - 1) >> 1;
                if (heapF[p] <= cost) break;
                heap[i] = heap[p]; heapF[i] = heapF[p]; i = p;
            }
            heap[i] = node; heapF[i] = cost;
        }

        private static int Pop()
        {
            int top = heap[0];
            int last = heap[--heapCount]; float cost = heapF[heapCount];
            int i = 0;
            while (true)
            {
                int c = i * 2 + 1;
                if (c >= heapCount) break;
                if (c + 1 < heapCount && heapF[c + 1] < heapF[c]) c++;
                if (heapF[c] >= cost) break;
                heap[i] = heap[c]; heapF[i] = heapF[c]; i = c;
            }
            heap[i] = last; heapF[i] = cost;
            return top;
        }

        private static float Taste(int x, int z, int seed)
        {
            // Two men asked to reach the same place do not pick the same line.
            uint h = (uint)((x >> 3) * 73856093 ^ (z >> 3) * 19349663 ^ seed * 83492791);
            h ^= h >> 13; h *= 1274126177u; h ^= h >> 16;
            return (h & 1023) / 1023f;
        }

        /// <summary>
        /// Route from start to goal as cell centres, start excluded. When the search budget ends first, the route leads to
        /// the most promising place found. Returns the number of points; reached tells whether the goal cell is the last.
        /// </summary>
        public int Plan(float sx, float sz, float y, float gx, float gz, int seed, float caution, float now, int budget,
            float[] outX, float[] outZ, out bool reached)
        {
            reached = false;
            int x0 = C(sx), z0 = C(sz), x1 = C(gx), z1 = C(gz);
            if (x0 == x1 && z0 == z1) { reached = true; return 0; }
            stamp++; nodes = 0; heapCount = 0;
            caution = SimMath.Clamp01(SimMath.Sanitize(caution));
            float H(int x, int z)
            {
                int dx = Math.Abs(x - x1), dz = Math.Abs(z - z1);
                return (Math.Max(dx, dz) + 0.414f * Math.Min(dx, dz)) * 1.03f;
            }
            int start = FindNode(x0, z0, true);
            g[start] = 0f; f[start] = H(x0, z0);
            Push(start, f[start]);
            int best = start; float bestH = f[start];
            int goal = -1;
            bool wary = false;
            for (int k = 0; k < dangerX.Length; k++) wary |= dangerUntil[k] > now;
            budget = Math.Min(budget, MaxNodes - 16);
            for (int step = 0; step < budget && heapCount > 0; step++)
            {
                int n = Pop();
                if (closed[n]) { step--; continue; }
                closed[n] = true;
                int x = nx[n], z = nz[n];
                if (x == x1 && z == z1) { goal = n; break; }
                float h = H(x, z);
                if (h < bestH - 0.01f) { bestH = h; best = n; }
                for (int d = 0; d < 8; d++)
                {
                    int ax = d == 0 || d == 4 || d == 5 ? 1 : d == 1 || d == 6 || d == 7 ? -1 : 0;
                    int az = d == 2 || d == 4 || d == 6 ? 1 : d == 3 || d == 5 || d == 7 ? -1 : 0;
                    int tx = x + ax, tz = z + az;
                    int look = Look(tx, tz, y);
                    bool isGoal = tx == x1 && tz == z1;
                    if (look < 0 && !isGoal) continue;
                    if (d >= 4 && (Look(x + ax, z, y) < 0 || Look(x, z + az, y) < 0)) continue;
                    float cost = 1f + (look == 0 ? 0.10f + 0.45f * caution : 0f) + 0.30f * Taste(tx, tz, seed);
                    if (Look(tx + 1, tz, y) < 0 || Look(tx - 1, tz, y) < 0 || Look(tx, tz + 1, y) < 0 || Look(tx, tz - 1, y) < 0) cost += 0.22f;
                    for (int k = 0; wary && k < dangerX.Length; k++)
                    {
                        if (dangerUntil[k] <= now) continue;
                        float ddx = tx * Cell - dangerX[k], ddz = tz * Cell - dangerZ[k], dd = ddx * ddx + ddz * ddz;
                        if (dd < 64f) cost += (0.6f + 2.2f * caution) * (1f - dd / 64f);
                    }
                    int m = FindNode(tx, tz, true);
                    if (m < 0 || closed[m]) continue;
                    float ng = g[n] + cost * (d >= 4 ? 1.414f : 1f);
                    if (ng >= g[m]) continue;
                    g[m] = ng; parent[m] = n; f[m] = ng + H(tx, tz);
                    Push(m, f[m]);
                }
            }
            reached = goal >= 0;
            int end = reached ? goal : best, length = 0;
            for (int n = end; n != start && n >= 0; n = parent[n]) length++;
            int skip = Math.Max(0, length - outX.Length), write = Math.Min(length, outX.Length);
            int at = write - 1;
            if (skip > 0) reached = false;
            for (int n = end; n != start && n >= 0; n = parent[n])
            {
                if (skip > 0) { skip--; continue; }
                outX[at] = (nx[n] + 0.5f) * Cell; outZ[at] = (nz[n] + 0.5f) * Cell; at--;
            }
            return write;
        }
    }
}
