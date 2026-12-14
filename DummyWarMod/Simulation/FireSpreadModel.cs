using System;

namespace DummyWarMod.Simulation
{
    public struct FireZoneStep
    {
        public float Intensity01;
        public float RemainingSec;
        public float DpsAtCenter;
        public bool Extinguished;
    }

    /// <summary>
    /// Pure-logic model for Dynamic Fire Patches (Molotov / Thermite incendiary):
    /// bloom/burn/decay curve, rain suppression multiplier, infantry burn DPS &amp; morale panic.
    /// </summary>
    public static class FireSpreadModel
    {
        public const int MaxFireZones = 12;
        public const float DefaultDurationSec = 18f;
        public const float DefaultRadiusMeters = 3.2f;
        public const float RainExtinguishMultiplier = 2.8f;

        public static FireZoneStep StepFireZone(
            float ageSec, float remainingSec, bool isRaining, float dt)
        {
            ageSec = SimMath.Sanitize(ageSec); remainingSec = SimMath.Sanitize(remainingSec); dt = SimMath.SafeDt(dt);
            float drain = isRaining ? RainExtinguishMultiplier : 1.0f;
            float nextRem = Math.Max(0f, remainingSec - SimMath.Clamp(dt, 0f, 1f) * drain);
            if (nextRem <= 0.01f)
            {
                return new FireZoneStep { Intensity01 = 0f, RemainingSec = 0f, DpsAtCenter = 0f, Extinguished = true };
            }

            float bloom = SimMath.Clamp(ageSec / 1.2f, 0.25f, 1f);
            float fade = SimMath.Clamp(nextRem / 3.5f, 0f, 1f);
            float intensity = bloom * fade * (isRaining ? 0.65f : 1.0f);

            return new FireZoneStep
            {
                Intensity01 = intensity,
                RemainingSec = nextRem,
                DpsAtCenter = 24f * intensity,
                Extinguished = false
            };
        }

        public static float ComputeBurnDamageAtDistance(float distMeters, float radiusMeters, float dpsAtCenter, float dt)
        {
            distMeters = SimMath.Sanitize(distMeters); radiusMeters = SimMath.Sanitize(radiusMeters); dpsAtCenter = SimMath.Sanitize(dpsAtCenter); dt = SimMath.SafeDt(dt);
            if (distMeters >= radiusMeters || radiusMeters <= 0.1f || dpsAtCenter <= 0f) return 0f;
            float falloff = 1f - SimMath.Clamp(distMeters / radiusMeters, 0f, 1f);
            return dpsAtCenter * (0.35f + 0.65f * falloff) * SimMath.Clamp(dt, 0f, 1f);
        }
    }
}
