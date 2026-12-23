using System;

namespace DummyWarMod.Simulation
{
    public enum PhysicsLodTier
    {
        NearFull = 0,       // Full solver & interpolation
        MidReduced = 1,     // Reduced solver, no interpolation
        FarSimplified = 2,  // Low solver, discrete collision, skip cosmetic updates
        UltraFarMinimal = 3,// Minimal solver, aggressive sleep & heavy AI throttle
        FrozenCorpse = 4,   // Kinematic rigidbodies
        StaticCorpse = 5    // Colliders & bleeding disabled
    }

    public struct LodAssignment
    {
        public PhysicsLodTier Tier;
        public int SolverIterations;
        public int SolverVelocityIterations;
        public bool EnableInterpolation;
        public float SleepThreshold;
        public int AiTickDivisor;       // 1 = every vanilla think, 2/4/8 = throttled
        public bool SimplifiedVision;   // Single chest raycast instead of 3-bone sweep
        public bool SkipCosmeticDetails;// Disable facial eyes/kit swing/wound decals
    }

    public struct ActiveObjectBudget
    {
        public int MaxActiveRagdolls;
        public int MaxDynamicCorpses;
        public int MaxTotalCorpses;
        public float CorpseFreezeAfterSec;
        public float CorpseStaticAfterSec;
        public int MaxPathsPerFrame;
        public float CasingRateMult;
        public float DropletRateMult;
        public bool DisableWoundDecals;
        public int FleshTickDivisor;
        public int FootprintDivisorMult;
        public float DetailDistMult;
    }

    /// <summary>
    /// Pure deterministic PhysX & AI LOD scheduler and Active Physical Object Budget controller.
    /// Automatically adapts budgets for 10v10, 50v50, and 100v100 battles and RAM pressure!
    /// </summary>
    public static class PhysicsAiLodModel
    {
        /// <summary>
        /// Computes dynamic caps for active physics objects based on alive soldier count, preset (0..3), and RAM pressure (0..1).
        /// </summary>
        public static ActiveObjectBudget ComputeBudget(int aliveSoldiers, int optimizationPreset, float ramPressure01)
        {
            float pressure = float.IsNaN(ramPressure01) ? 0f : SimMath.Clamp01(ramPressure01);
            int preset = SimMath.Clamp(optimizationPreset, 0, 3);
            int alive = aliveSoldiers < 0 ? 0 : aliveSoldiers;

            // Base dynamic ragdoll cap before scaling by preset & pressure
            int maxRagdolls = preset == 0 ? 120 : (preset == 1 ? 64 : (preset == 2 ? 44 : 28));
            int maxDynCorpses = preset == 0 ? 14 : (preset == 1 ? 8 : (preset == 2 ? 5 : 3));
            int maxTotalCorpses = preset == 0 ? 28 : (preset == 1 ? 16 : (preset == 2 ? 10 : 6));
            float freezeAfter = preset == 0 ? 30f : (preset == 1 ? 12f : (preset == 2 ? 6f : 3f));
            float staticAfter = preset == 0 ? 45f : (preset == 1 ? 16f : (preset == 2 ? 8f : 4f));

            // Scale down under high soldier count (50v50 / 100v100) or high RAM pressure
            if (alive >= 120 || pressure > 0.78f)
            {
                maxRagdolls = Math.Min(maxRagdolls, 36);
                maxDynCorpses = Math.Min(maxDynCorpses, 3);
                maxTotalCorpses = Math.Min(maxTotalCorpses, 8);
                freezeAfter = Math.Min(freezeAfter, 4f);
                staticAfter = Math.Min(staticAfter, 6f);
            }
            else if (alive >= 60 || pressure > 0.55f)
            {
                maxRagdolls = Math.Min(maxRagdolls, 52);
                maxDynCorpses = Math.Min(maxDynCorpses, 5);
                maxTotalCorpses = Math.Min(maxTotalCorpses, 12);
                freezeAfter = Math.Min(freezeAfter, 8f);
                staticAfter = Math.Min(staticAfter, 11f);
            }

            // Dynamic pathfinding budget: vanilla was hardcoded to 2 paths/frame which starves 200 bots,
            // while capping at 10/step prevents 100v100 NavMesh CPU spikes at high timescale!
            int maxPaths = Math.Max(4, Math.Min(10, alive / 10 + 3));

            bool heavyCrowd = alive >= 120 || pressure > 0.78f;
            bool mediumCrowd = alive >= 60 || pressure > 0.55f;

            float vfxScale = alive >= 120 ? 0.25f : (alive >= 60 ? 0.55f : 1.0f);
            if (pressure > 0.75f) vfxScale *= 0.5f;

            int fleshDiv = heavyCrowd ? 4 : (mediumCrowd ? 2 : 1);
            int footprintMult = heavyCrowd ? 3 : (mediumCrowd ? 2 : 1);
            float detailMult = heavyCrowd ? 0.55f : (mediumCrowd ? 0.78f : 1.0f);

            return new ActiveObjectBudget
            {
                MaxActiveRagdolls = maxRagdolls,
                MaxDynamicCorpses = maxDynCorpses,
                MaxTotalCorpses = maxTotalCorpses,
                CorpseFreezeAfterSec = freezeAfter,
                CorpseStaticAfterSec = staticAfter,
                MaxPathsPerFrame = maxPaths,
                CasingRateMult = vfxScale,
                DropletRateMult = vfxScale,
                DisableWoundDecals = alive >= 55 || pressure > 0.65f || preset >= 2,
                FleshTickDivisor = fleshDiv,
                FootprintDivisorMult = footprintMult,
                DetailDistMult = detailMult
            };
        }

        /// <summary>
        /// Applies a 3.5m distance deadband hysteresis between living LOD tiers (NearFull..UltraFarMinimal)
        /// so soldiers near tier boundaries do not thrash solver iterations or interpolation every frame.
        /// </summary>
        public static PhysicsLodTier ApplyTierHysteresis(
            PhysicsLodTier currentTier,
            PhysicsLodTier candidateTier,
            float distanceToCamera,
            float nearBoundaryM,
            float midBoundaryM,
            float farBoundaryM)
        {
            if (currentTier == candidateTier) return candidateTier;
            if (currentTier >= PhysicsLodTier.FrozenCorpse || candidateTier >= PhysicsLodTier.FrozenCorpse)
                return candidateTier;
            if (float.IsNaN(distanceToCamera) || float.IsInfinity(distanceToCamera) || distanceToCamera < 0f)
                return candidateTier;

            const float DeadbandM = 3.5f;
            int cur = (int)currentTier;
            int cand = (int)candidateTier;
            if (Math.Abs(cand - cur) > 1) return candidateTier;

            float boundary = Math.Min(cur, cand) == 0 ? nearBoundaryM
                : (Math.Min(cur, cand) == 1 ? midBoundaryM : farBoundaryM);
            if (float.IsNaN(boundary) || float.IsInfinity(boundary) || boundary <= 0f)
                return candidateTier;

            if (cand > cur && distanceToCamera < boundary + DeadbandM * 0.5f)
                return currentTier;
            if (cand < cur && distanceToCamera > boundary - DeadbandM * 0.5f)
                return currentTier;
            return candidateTier;
        }

        /// <summary>
        /// Assigns exact PhysX solver + AI tick LOD tier to a single soldier.
        /// rankByDistance = 0 for nearest soldier to camera, increasing with distance.
        /// </summary>
        public static LodAssignment EvaluateSoldier(
            float distanceToCamera,
            int rankByDistance,
            int totalAliveSoldiers,
            bool isPlayer,
            bool isDead,
            float deadSeconds,
            bool inActiveCombat,
            int solverPreset,
            int aiThrottleLevel,
            in ActiveObjectBudget budget)
        {
            if (float.IsNaN(distanceToCamera) || float.IsInfinity(distanceToCamera)) distanceToCamera = 0f;
            if (float.IsNaN(deadSeconds) || float.IsInfinity(deadSeconds)) deadSeconds = 0f;
            distanceToCamera = SimMath.Sanitize(distanceToCamera); deadSeconds = SimMath.Sanitize(deadSeconds);
            return EvaluateSoldier(
                distanceToCamera, rankByDistance, totalAliveSoldiers, isPlayer, isDead,
                deadSeconds, corpseSettledOnGround: true, inActiveCombat, solverPreset, aiThrottleLevel, in budget);
        }

        public static LodAssignment EvaluateSoldier(
            float distanceToCamera,
            int rankByDistance,
            int totalAliveSoldiers,
            bool isPlayer,
            bool isDead,
            float deadSeconds,
            bool corpseSettledOnGround,
            bool inActiveCombat,
            int solverPreset,
            int aiThrottleLevel,
            in ActiveObjectBudget budget)
        {
            if (float.IsNaN(distanceToCamera) || float.IsInfinity(distanceToCamera)) distanceToCamera = 0f;
            if (float.IsNaN(deadSeconds) || float.IsInfinity(deadSeconds)) deadSeconds = 0f;
            distanceToCamera = SimMath.Sanitize(distanceToCamera); deadSeconds = SimMath.Sanitize(deadSeconds);
            if (isDead)
            {
                // NEVER freeze or disable colliders on a corpse that hasn't finished falling and lying flat on the ground!
                if (!corpseSettledOnGround || deadSeconds < 3.5f)
                {
                    return new LodAssignment
                    {
                        Tier = PhysicsLodTier.FarSimplified,
                        SolverIterations = 8,
                        SolverVelocityIterations = 2,
                        EnableInterpolation = distanceToCamera < 22f,
                        SleepThreshold = 0.01f,
                        AiTickDivisor = 16,
                        SimplifiedVision = true,
                        SkipCosmeticDetails = true
                    };
                }

                // Keep settled corpses tangible for 180 seconds (3 minutes) before allowing collider-less StaticCorpse!
                if (deadSeconds >= Math.Max(180.0f, budget.CorpseStaticAfterSec) && distanceToCamera >= 8f)
                {
                    return new LodAssignment
                    {
                        Tier = PhysicsLodTier.StaticCorpse,
                        SolverIterations = 4,
                        SolverVelocityIterations = 1,
                        EnableInterpolation = false,
                        SleepThreshold = 0.08f,
                        AiTickDivisor = 16,
                        SimplifiedVision = true,
                        SkipCosmeticDetails = true
                    };
                }
                if (deadSeconds >= Math.Max(3.5f, budget.CorpseFreezeAfterSec) || rankByDistance >= budget.MaxDynamicCorpses)
                {
                    return new LodAssignment
                    {
                        Tier = PhysicsLodTier.FrozenCorpse,
                        SolverIterations = 4,
                        SolverVelocityIterations = 1,
                        EnableInterpolation = false,
                        SleepThreshold = 0.06f,
                        AiTickDivisor = 16,
                        SimplifiedVision = true,
                        SkipCosmeticDetails = true
                    };
                }
                return new LodAssignment
                {
                    Tier = PhysicsLodTier.FarSimplified,
                    SolverIterations = 6,
                    SolverVelocityIterations = 1,
                    EnableInterpolation = false,
                    SleepThreshold = 0.03f,
                    AiTickDivisor = 8,
                    SimplifiedVision = true,
                    SkipCosmeticDetails = true
                };
            }

            if (isPlayer)
            {
                return new LodAssignment
                {
                    Tier = PhysicsLodTier.NearFull,
                    SolverIterations = solverPreset == 0 ? 48 : 26,
                    SolverVelocityIterations = solverPreset == 0 ? 12 : 6,
                    EnableInterpolation = true,
                    SleepThreshold = 0.005f,
                    AiTickDivisor = 1,
                    SimplifiedVision = false,
                    SkipCosmeticDetails = false
                };
            }

            // Crowd scale tightens distance rings automatically at 50v50 and 100v100
            float crowdTighten = totalAliveSoldiers >= 140 ? 0.55f : (totalAliveSoldiers >= 70 ? 0.72f : 1.0f);
            float nearDist = 24f * crowdTighten;
            float midDist = 58f * crowdTighten;
            float farDist = 110f * crowdTighten;

            PhysicsLodTier tier;
            if (rankByDistance >= budget.MaxActiveRagdolls)
                tier = PhysicsLodTier.UltraFarMinimal;
            else if (distanceToCamera <= nearDist)
                tier = PhysicsLodTier.NearFull;
            else if (distanceToCamera <= midDist)
                tier = PhysicsLodTier.MidReduced;
            else if (distanceToCamera <= farDist)
                tier = PhysicsLodTier.FarSimplified;
            else
                tier = PhysicsLodTier.UltraFarMinimal;

            // Solver iterations by preset & tier
            int iter, vel;
            if (solverPreset == 0) // Vanilla
            {
                iter = tier == PhysicsLodTier.NearFull ? 48 : (tier == PhysicsLodTier.MidReduced ? 32 : (tier == PhysicsLodTier.FarSimplified ? 16 : 8));
                vel = Math.Max(2, iter / 4);
            }
            else if (solverPreset == 1) // Balanced
            {
                iter = tier == PhysicsLodTier.NearFull ? 24 : (tier == PhysicsLodTier.MidReduced ? 14 : (tier == PhysicsLodTier.FarSimplified ? 8 : 4));
                vel = tier == PhysicsLodTier.NearFull ? 6 : (tier == PhysicsLodTier.MidReduced ? 3 : (tier == PhysicsLodTier.FarSimplified ? 2 : 1));
            }
            else if (solverPreset == 2) // Performance
            {
                iter = tier == PhysicsLodTier.NearFull ? 16 : (tier == PhysicsLodTier.MidReduced ? 10 : (tier == PhysicsLodTier.FarSimplified ? 6 : 4));
                vel = tier == PhysicsLodTier.NearFull ? 4 : (tier == PhysicsLodTier.MidReduced ? 2 : 1);
            }
            else // UltraFPS
            {
                iter = tier == PhysicsLodTier.NearFull ? 12 : (tier == PhysicsLodTier.MidReduced ? 7 : (tier == PhysicsLodTier.FarSimplified ? 5 : 4));
                vel = tier == PhysicsLodTier.NearFull ? 3 : 1;
            }

            // AI tick divisor (scaled by tier, active combat, throttle setting, and total count)
            int aiDiv = 1;
            if (aiThrottleLevel > 0 || totalAliveSoldiers >= 60)
            {
                int crowdExtra = totalAliveSoldiers >= 140 ? 2 : (totalAliveSoldiers >= 70 ? 1 : 0);
                switch (tier)
                {
                    case PhysicsLodTier.NearFull:
                        aiDiv = 1;
                        break;
                    case PhysicsLodTier.MidReduced:
                        aiDiv = inActiveCombat ? 1 : (1 + crowdExtra);
                        break;
                    case PhysicsLodTier.FarSimplified:
                        aiDiv = (aiThrottleLevel >= 2 ? 4 : 2) + crowdExtra;
                        break;
                    default:
                        aiDiv = (aiThrottleLevel >= 2 ? 8 : 4) + crowdExtra * 2;
                        break;
                }
            }

            return new LodAssignment
            {
                Tier = tier,
                SolverIterations = iter,
                SolverVelocityIterations = vel,
                EnableInterpolation = tier == PhysicsLodTier.NearFull,
                SleepThreshold = tier == PhysicsLodTier.NearFull ? 0.005f : (tier == PhysicsLodTier.MidReduced ? 0.015f : (tier == PhysicsLodTier.FarSimplified ? 0.04f : 0.06f)),
                AiTickDivisor = aiDiv,
                SimplifiedVision = tier >= PhysicsLodTier.FarSimplified,
                SkipCosmeticDetails = tier >= PhysicsLodTier.FarSimplified
            };
        }
    }
}
