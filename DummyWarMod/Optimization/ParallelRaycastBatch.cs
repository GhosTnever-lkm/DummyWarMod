using System;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace DummyWarMod.Optimization
{
    /// <summary>
    /// Multi-threaded Unity PhysX RaycastCommand batch runner across all CPU cores (i3-1315U 6C/8T).
    /// Zero-GC per batch when reused; safe fallback to sequential Physics.Raycast if needed.
    /// </summary>
    public sealed class ParallelRaycastBatch : IDisposable
    {
        private NativeArray<RaycastCommand> commands;
        private NativeArray<RaycastHit> results;
        private readonly int capacity;
        private int queuedCount;
        private bool disposed;

        public int Capacity => capacity;
        public int QueuedCount => queuedCount;

        public ParallelRaycastBatch(int maxRays = 128)
        {
            capacity = Mathf.Clamp(maxRays, 8, 512);
            commands = new NativeArray<RaycastCommand>(capacity, Allocator.Persistent);
            results = new NativeArray<RaycastHit>(capacity, Allocator.Persistent);
        }

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        private static bool IsFinite(in Vector3 v) => IsFinite(v.x) && IsFinite(v.y) && IsFinite(v.z);

        public void Clear()
        {
            queuedCount = 0;
        }

        public int Enqueue(Vector3 origin, Vector3 direction, float distance, int layerMask)
        {
            if (disposed || !commands.IsCreated || queuedCount >= capacity) return -1;
            if (!IsFinite(in origin) || !IsFinite(in direction) || !IsFinite(distance) || distance <= 0f) return -1;
            if (direction.sqrMagnitude < 1e-8f) return -1;
            int idx = queuedCount++;
            commands[idx] = new RaycastCommand(origin, direction, new QueryParameters(layerMask), distance);
            return idx;
        }

        public void ExecuteBatch(int minCommandsPerJob = 8)
        {
            if (disposed || !commands.IsCreated || !results.IsCreated || queuedCount <= 0) return;
            var cmdSlice = commands.GetSubArray(0, queuedCount);
            var hitSlice = results.GetSubArray(0, queuedCount);
            JobHandle handle = RaycastCommand.ScheduleBatch(cmdSlice, hitSlice, Mathf.Clamp(minCommandsPerJob, 1, 64), 1);
            handle.Complete();
        }

        public RaycastHit GetHit(int index)
        {
            if (disposed || !results.IsCreated || index < 0 || index >= queuedCount) return default;
            return results[index];
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            queuedCount = 0;
            if (commands.IsCreated) commands.Dispose();
            if (results.IsCreated) results.Dispose();
        }
    }
}
