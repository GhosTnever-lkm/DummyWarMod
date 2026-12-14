using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Simulation;
using UnityEngine;

namespace DummyWarMod.Optimization
{
    /// <summary>
    /// Single-pass per-frame Transform &amp; Threat snapshot cache for all active soldiers.
    /// Eliminates redundant C# -> C++ Transform.position marshalling across mod systems
    /// and leverages Rust multi-threaded BatchNearestThreats in large battles (50v50 / 100v100).
    /// </summary>
    public static class FrameTransformCache
    {
        public struct CachedSoldier
        {
            public CombatBrain Brain;
            public ArenaTarget Target;
            public int InstanceId;
            public int Team;
            public bool Alive;
            public Vector3 Position;
            public Vector3 ChestPosition;
            public float CameraDistSq;
            public int NearestEnemyCacheIdx;
            public float NearestEnemyDistSq;
            public int NearbyAlliesCount;
        }

        private const int MaxCapacity = 256;
        private static readonly CachedSoldier[] entries = new CachedSoldier[MaxCapacity];
        private static readonly Dictionary<int, int> idToIndex = new Dictionary<int, int>(MaxCapacity);

        // Flat SoA scratch buffers for zero-copy Rust FFI
        private static readonly float[] posXzBuf = new float[MaxCapacity * 2];
        private static readonly int[] teamBuf = new int[MaxCapacity];
        private static readonly byte[] aliveBuf = new byte[MaxCapacity];
        private static readonly int[] nearestEnemyIdxBuf = new int[MaxCapacity];
        private static readonly float[] nearestEnemyDistSqBuf = new float[MaxCapacity];
        private static readonly int[] nearbyAlliesBuf = new int[MaxCapacity];

        private static int lastFrame = -1;
        private static float lastThreatEvalTime = -10f;
        public static int Count { get; private set; }

        public static void RefreshIfNeeded()
        {
            int frame = Time.frameCount;
            if (frame == lastFrame) return;
            lastFrame = frame;

            idToIndex.Clear();
            var all = CombatBrain.All;
            if (all == null || all.Count == 0)
            {
                Count = 0;
                return;
            }

            Camera cam = ModCameraUtil.GetActiveCamera();
            Vector3 camPos = cam != null ? cam.transform.position : Vector3.zero;
            int n = 0;

            for (int i = 0; i < all.Count && n < MaxCapacity; i++)
            {
                CombatBrain b = all[i];
                if (b == null || b.Body == null) continue;

                ArenaTarget t = b.Body;
                int id = b.GetInstanceID();
                bool alive = b.Alive && t.DeadFor <= 0f;

                Vector3 pos;
                Vector3 chest;
                if (t.Body != null && t.Body.Pelvis != null)
                {
                    pos = t.Body.Pelvis.transform.position;
                    chest = t.Body.Chest != null ? t.Body.Chest.transform.position : pos + new Vector3(0f, 0.45f, 0f);
                }
                else
                {
                    pos = t.transform.position;
                    chest = pos + new Vector3(0f, 1.2f, 0f);
                }

                float cdx = pos.x - camPos.x;
                float cdy = pos.y - camPos.y;
                float cdz = pos.z - camPos.z;

                entries[n] = new CachedSoldier
                {
                    Brain = b,
                    Target = t,
                    InstanceId = id,
                    Team = (int)b.Team,
                    Alive = alive,
                    Position = pos,
                    ChestPosition = chest,
                    CameraDistSq = cdx * cdx + cdy * cdy + cdz * cdz,
                    NearestEnemyCacheIdx = -1,
                    NearestEnemyDistSq = 1e9f,
                    NearbyAlliesCount = 0
                };
                idToIndex[id] = n;

                posXzBuf[n * 2] = pos.x;
                posXzBuf[n * 2 + 1] = pos.z;
                teamBuf[n] = (int)b.Team;
                aliveBuf[n] = alive ? (byte)1 : (byte)0;
                n++;
            }

            Count = n;

            // Run native Rust multi-threaded threat & ally neighbor batch at 5 Hz
            float now = Time.time;
            if (n >= 2 && now - lastThreatEvalTime >= 0.20f)
            {
                lastThreatEvalTime = now;
                NativeRustBridge.BatchNearestThreats(
                    posXzBuf, teamBuf, aliveBuf, n, 18f * 18f,
                    nearestEnemyIdxBuf, nearestEnemyDistSqBuf, nearbyAlliesBuf);

                for (int i = 0; i < n; i++)
                {
                    entries[i].NearestEnemyCacheIdx = nearestEnemyIdxBuf[i];
                    entries[i].NearestEnemyDistSq = nearestEnemyDistSqBuf[i];
                    entries[i].NearbyAlliesCount = nearbyAlliesBuf[i];
                }
            }
        }

        public static ref readonly CachedSoldier GetAt(int index) => ref entries[index];

        public static bool TryGet(CombatBrain brain, out CachedSoldier soldier)
        {
            RefreshIfNeeded();
            if (brain != null && idToIndex.TryGetValue(brain.GetInstanceID(), out int idx) && idx < Count)
            {
                soldier = entries[idx];
                return true;
            }
            soldier = default;
            return false;
        }

        public static void Clear()
        {
            idToIndex.Clear();
            Count = 0;
            lastFrame = -1;
            lastThreatEvalTime = -10f;
        }
    }
}
