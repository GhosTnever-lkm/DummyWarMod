using System;

namespace DummyWarMod.Simulation
{
    public enum GovernorTier
    {
        Ultra = 0,
        Balanced = 1,
        Performance = 2,
        EmergencyLow = 3
    }

    public struct GovernorDecision
    {
        public GovernorTier Tier;
        public float ScanRateMultiplier;
        public float ShadowDistanceMeters;
        public bool TriggerRamCleanup;
        public float CorpseSleepDistMeters;
    }

    /// <summary>
    /// Pure-logic model for Pillar E (#41-#48, #50):
    /// Adaptive FPS Governor (i3-1315U / Intel UHD / 8 GB RAM), 8 GB RAM Guard,
    /// Distance Physics Sleep threshold, and Compact Telemetry formatting.
    /// </summary>
    public static class PerformanceGovernorModel
    {
        public const float LowFpsThreshold = 45f;
        public const float RecoverFpsThreshold = 58f;
        public const float RamGuardTriggerMb = 2100f;
        public const float DefaultCorpseSleepDist = 42f;

        public static GovernorDecision Evaluate(float emaFps, float workingSetMb, GovernorTier currentTier, float ramCooldownSec)
        {
            if (float.IsNaN(emaFps) || float.IsInfinity(emaFps)) emaFps = 0f;
            if (float.IsNaN(workingSetMb) || float.IsInfinity(workingSetMb)) workingSetMb = 0f;
            if (float.IsNaN(ramCooldownSec) || float.IsInfinity(ramCooldownSec)) ramCooldownSec = 0f;
            emaFps = SimMath.Sanitize(emaFps); workingSetMb = SimMath.Sanitize(workingSetMb); ramCooldownSec = SimMath.Sanitize(ramCooldownSec);
            GovernorTier next = currentTier;

            if (emaFps < 30f)
                next = GovernorTier.EmergencyLow;
            else if (emaFps < LowFpsThreshold && currentTier < GovernorTier.Performance)
                next = GovernorTier.Performance;
            else if (emaFps > RecoverFpsThreshold && currentTier > GovernorTier.Balanced)
                next = GovernorTier.Balanced;
            else if (emaFps > 75f && currentTier == GovernorTier.Balanced)
                next = GovernorTier.Ultra;

            bool needRamCleanup = workingSetMb >= RamGuardTriggerMb && ramCooldownSec <= 0f;

            float scanMult = next == GovernorTier.EmergencyLow ? 0.50f
                : (next == GovernorTier.Performance ? 0.72f : 1.0f);
            float shadowDist = next == GovernorTier.EmergencyLow ? 22f
                : (next == GovernorTier.Performance ? 38f : (next == GovernorTier.Balanced ? 55f : 75f));
            float sleepDist = next >= GovernorTier.Performance ? 32f : DefaultCorpseSleepDist;

            return new GovernorDecision
            {
                Tier = next,
                ScanRateMultiplier = scanMult,
                ShadowDistanceMeters = shadowDist,
                TriggerRamCleanup = needRamCleanup,
                CorpseSleepDistMeters = sleepDist
            };
        }

        public static float StepEmaFps(float prevEma, float instantFps)
        {
            prevEma = SimMath.Sanitize(prevEma); instantFps = SimMath.Sanitize(instantFps);
            float clamped = SimMath.Clamp(instantFps, 1f, 300f);
            if (prevEma <= 0f) return clamped;
            return prevEma * 0.90f + clamped * 0.10f;
        }
    }
}
