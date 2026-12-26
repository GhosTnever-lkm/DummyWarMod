using System;

namespace DummyWarMod.Simulation
{
    public struct FrameWarmupPlan
    {
        public int PrewarmDecals;
        public int PrewarmDrips;
        public int PrewarmDeathPools;
        public int PrewarmFootprints;
        public int PrewarmScorchDecals;
        public int PbrTexturesPerFrame;
        public int DecalsPerFrame;
        public int DripsPerFrame;
        public int DeathPoolsPerFrame;
        public int FootprintsPerFrame;
        public int SoldierSpawnBatchPerFrame;
        public int EstimatedWarmupFrames;
    }

    /// <summary>
    /// Pure simulation budget planner for multi-frame pool prewarming and staggered soldier spawning.
    /// Eliminates first-gunshot texture/material upload spikes and 1-frame mass-spawn micro-stutters
    /// on Intel UHD integrated GPUs and 8 GB RAM systems.
    /// </summary>
    public static class FrameWarmupModel
    {
        public static FrameWarmupPlan ComputePlan(int ragdollSolverPreset, int expectedSoldiers, bool isHeadless)
        {
            int soldiers = Math.Max(0, expectedSoldiers);
            int preset = SimMath.Clamp(ragdollSolverPreset, 0, 4);

            if (isHeadless)
            {
                return new FrameWarmupPlan
                {
                    PrewarmDecals = 0,
                    PrewarmDrips = 0,
                    PrewarmDeathPools = 0,
                    PrewarmFootprints = 0,
                    PrewarmScorchDecals = 0,
                    PbrTexturesPerFrame = 0,
                    DecalsPerFrame = 0,
                    DripsPerFrame = 0,
                    DeathPoolsPerFrame = 0,
                    FootprintsPerFrame = 0,
                    SoldierSpawnBatchPerFrame = 16,
                    EstimatedWarmupFrames = 0
                };
            }

            // Conservative memory/frame budget on Low/Ultra-Low Intel UHD presets or massive 60+ soldier battles
            bool lowEndOrMassive = preset >= 3 || soldiers >= 60;
            int preDecals = lowEndOrMassive ? 36 : 64;
            int preDrips = lowEndOrMassive ? 16 : 28;
            int prePools = lowEndOrMassive ? 8 : 14;
            int prePrints = lowEndOrMassive ? 12 : 20;
            int preScorch = lowEndOrMassive ? 32 : 64;
            int pbrPerF = lowEndOrMassive ? 2 : 3;

            int decalsPerF = lowEndOrMassive ? 9 : 16;
            int dripsPerF = lowEndOrMassive ? 4 : 7;
            int poolsPerF = lowEndOrMassive ? 2 : 4;
            int printsPerF = lowEndOrMassive ? 3 : 5;

            int spawnBatch = ComputeSpawnBatchSize(soldiers, preset, isHeadless: false);

            int f1 = (preDecals + decalsPerF - 1) / decalsPerF;
            int f2 = (preDrips + dripsPerF - 1) / dripsPerF;
            int f3 = (prePools + poolsPerF - 1) / poolsPerF;
            int f4 = (prePrints + printsPerF - 1) / printsPerF;
            int maxF = Math.Max(Math.Max(f1, f2), Math.Max(f3, f4));

            return new FrameWarmupPlan
            {
                PrewarmDecals = preDecals,
                PrewarmDrips = preDrips,
                PrewarmDeathPools = prePools,
                PrewarmFootprints = prePrints,
                PrewarmScorchDecals = preScorch,
                PbrTexturesPerFrame = pbrPerF,
                DecalsPerFrame = decalsPerF,
                DripsPerFrame = dripsPerF,
                DeathPoolsPerFrame = poolsPerF,
                FootprintsPerFrame = printsPerF,
                SoldierSpawnBatchPerFrame = spawnBatch,
                EstimatedWarmupFrames = maxF + 2 // +1 texture/material pass, +1 smoke/audio pass
            };
        }

        public static int ComputeSpawnBatchSize(int totalSoldiers, int ragdollSolverPreset, bool isHeadless)
        {
            if (isHeadless) return 16;
            int s = Math.Max(0, totalSoldiers);
            int preset = SimMath.Clamp(ragdollSolverPreset, 0, 4);
            if (preset >= 3) return 3;
            if (s >= 40) return 4;
            if (s >= 16) return 4;
            return 5;
        }

        public static float ComputeProgress01(int completed, int target)
        {
            if (target <= 0) return 1f;
            if (completed <= 0) return 0f;
            return SimMath.Clamp01(completed / (float)target);
        }
    }
}
