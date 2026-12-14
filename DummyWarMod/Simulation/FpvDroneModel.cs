using System;

namespace DummyWarMod.Simulation
{
    public struct FpvLinkTelemetry
    {
        public float BatteryVolts;
        public float BatteryPercent;
        public float RssiPercent;
        public float StaticNoise01;
        public bool LinkLost;
        public bool BatteryDepleted;
    }

    /// <summary>
    /// Pure-logic model for FPV Loitering Munition (Kamikaze Drone):
    /// 4S LiPo battery drain, analog video RSSI / EW jamming static interference,
    /// flight speed bounds, and PG-7VL shaped-charge top-attack armor penetration.
    /// </summary>
    public static class FpvDroneModel
    {
        public const float MaxFlightTimeSec = 38f;
        public const float MaxRangeMeters = 165f;
        public const float StaticStartRangeMeters = 95f;
        public const float CruiseSpeedMps = 26f;
        public const float BoostSpeedMps = 38f;
        public const float WarheadBlastRadius = 6.5f;
        public const float WarheadBlastPower = 7.2f;
        public const float WarheadTopAttackDamage = 480f;

        public static FpvLinkTelemetry EvaluateLinkAndBattery(
            float elapsedSec, float distFromOperatorMeters, bool insideEwJammer)
        {
            elapsedSec = SimMath.Sanitize(elapsedSec); distFromOperatorMeters = SimMath.Sanitize(distFromOperatorMeters);
            float frac = SimMath.Clamp(1f - (elapsedSec / MaxFlightTimeSec), 0f, 1f);
            float volts = 13.2f + frac * 3.6f; // 4S LiPo 16.8V -> 13.2V

            float rangeNoise = distFromOperatorMeters <= StaticStartRangeMeters
                ? 0f
                : SimMath.Clamp((distFromOperatorMeters - StaticStartRangeMeters) / (MaxRangeMeters - StaticStartRangeMeters), 0f, 1f);

            float noise = insideEwJammer ? Math.Max(rangeNoise, 0.82f) : rangeNoise;
            float rssi = SimMath.Clamp((1f - noise) * 100f, 0f, 100f);

            return new FpvLinkTelemetry
            {
                BatteryVolts = volts,
                BatteryPercent = frac * 100f,
                RssiPercent = rssi,
                StaticNoise01 = noise,
                LinkLost = distFromOperatorMeters >= MaxRangeMeters || (insideEwJammer && noise >= 0.95f),
                BatteryDepleted = frac <= 0.001f
            };
        }

        public static bool ShouldDetonateOnImpact(float forwardSpeedMps, float distToObstacleMeters)
        {
            if (float.IsNaN(forwardSpeedMps) || float.IsInfinity(forwardSpeedMps)) forwardSpeedMps = 0f;
            if (float.IsNaN(distToObstacleMeters) || float.IsInfinity(distToObstacleMeters)) distToObstacleMeters = 0f;
            forwardSpeedMps = SimMath.Sanitize(forwardSpeedMps); distToObstacleMeters = SimMath.Sanitize(distToObstacleMeters);
            return distToObstacleMeters <= 1.15f && forwardSpeedMps >= 3.0f;
        }
    }
}
