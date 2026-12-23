using System;

namespace DummyWarMod.Simulation
{
    public enum FieldEquipmentKind
    {
        SandbagBarricade = 0,
        BarbedWire = 1,
        AmmoCrate = 2,
        MedkitStation = 3,
        Floodlight = 4,
        EwDroneJammer = 5,
        MotionRadar = 6,
        SentryTurret = 7
    }

    public struct RangefinderSolution
    {
        public float DistanceMeters;
        public float ElevationDeg;
        public float DropMeters;
        public float ElevationMrad;
        public float ElevationMoa;
    }

    public struct SentryAimDecision
    {
        public bool HasTarget;
        public bool ShouldFire;
        public float YawStepDeg;
    }

    /// <summary>
    /// Pure-logic model for Pillar A (#1-#10):
    /// Binoculars/Laser Rangefinder, JTAC Laser Designator, Sandbag Barricade, Barbed Wire,
    /// Field Ammo Crate, Medkit Station, Floodlight, EW Drone Jammer, SBR-3 Radar, Sentry Turret.
    /// </summary>
    public static class TacticalEquipmentModel
    {
        public const float BinocularsFovDeg = 22f;
        public const float LaserArtilleryDelaySec = 3.5f;
        public const float BarbedWireSpeedMult = 0.35f;
        public const float BarbedWireBleedPerSec = 1.8f;
        public const float AmmoCrateRadius = 3.5f;
        public const int AmmoCrateMaxUses = 6;
        public const float MedkitStationRadius = 4.0f;
        public const float FloodlightRange = 38f;
        public const float EwJammerRadius = 35f;
        public const float MotionRadarRange = 65f;
        public const float SentryRange = 45f;
        public const int SentryInitialAmmo = 120;

        public static RangefinderSolution ComputeRangefinderSolution(
            float distanceMeters, float elevationDeg, float muzzleVelocityMps, float zeroDistanceMeters)
        {
            distanceMeters = SimMath.Sanitize(distanceMeters); elevationDeg = SimMath.Sanitize(elevationDeg); muzzleVelocityMps = SimMath.Sanitize(muzzleVelocityMps); zeroDistanceMeters = SimMath.Sanitize(zeroDistanceMeters);
            float d = SimMath.Clamp(distanceMeters, 1f, 1500f);
            float v = SimMath.Clamp(muzzleVelocityMps, 120f, 1500f);
            float z = SimMath.Clamp(zeroDistanceMeters, 25f, 600f);

            float cosEl = (float)Math.Cos(SimMath.Clamp(elevationDeg, -75f, 75f) * (Math.PI / 180.0));
            float horizDist = d * cosEl;
            float tTarget = horizDist / v;
            float tZero = z / v;

            // Ballistic drop relative to zeroed line of sight
            float dropAtTarget = 0.5f * 9.81f * tTarget * tTarget;
            float dropAtZero = 0.5f * 9.81f * tZero * tZero;
            float relDrop = dropAtTarget - dropAtZero * (horizDist / z);

            float mrad = (relDrop / d) * 1000f;
            float moa = mrad * 3.43775f;

            return new RangefinderSolution
            {
                DistanceMeters = d,
                ElevationDeg = elevationDeg,
                DropMeters = relDrop,
                ElevationMrad = mrad,
                ElevationMoa = moa
            };
        }

        public static bool IsDroneJammed(float jammerX, float jammerZ, float droneX, float droneZ, float radius = EwJammerRadius)
        {
            if (float.IsNaN(jammerX) || float.IsInfinity(jammerX)) jammerX = 0f;
            if (float.IsNaN(jammerZ) || float.IsInfinity(jammerZ)) jammerZ = 0f;
            if (float.IsNaN(droneX) || float.IsInfinity(droneX)) droneX = 0f;
            if (float.IsNaN(droneZ) || float.IsInfinity(droneZ)) droneZ = 0f;
            if (float.IsNaN(radius) || float.IsInfinity(radius) || radius <= 0f) return false;
            jammerX = SimMath.Sanitize(jammerX); jammerZ = SimMath.Sanitize(jammerZ); droneX = SimMath.Sanitize(droneX); droneZ = SimMath.Sanitize(droneZ); radius = SimMath.Sanitize(radius);
            if (radius <= 0f) return false;
            double dx = (double)droneX - jammerX;
            double dz = (double)droneZ - jammerZ;
            return (dx * dx + dz * dz) <= (double)radius * radius;
        }

        public static bool IsMovingTargetDetectedByRadar(
            float radarX, float radarZ, float targetX, float targetZ, float targetSpeedMps, float range = MotionRadarRange)
        {
            if (float.IsNaN(radarX) || float.IsInfinity(radarX)) radarX = 0f;
            if (float.IsNaN(radarZ) || float.IsInfinity(radarZ)) radarZ = 0f;
            if (float.IsNaN(targetX) || float.IsInfinity(targetX)) targetX = 0f;
            if (float.IsNaN(targetZ) || float.IsInfinity(targetZ)) targetZ = 0f;
            if (float.IsNaN(targetSpeedMps) || float.IsInfinity(targetSpeedMps)) targetSpeedMps = 0f;
            if (float.IsNaN(range) || float.IsInfinity(range)) range = 0f;
            radarX = SimMath.Sanitize(radarX); radarZ = SimMath.Sanitize(radarZ); targetX = SimMath.Sanitize(targetX); targetZ = SimMath.Sanitize(targetZ); targetSpeedMps = SimMath.Sanitize(targetSpeedMps); range = SimMath.Sanitize(range);
            if (targetSpeedMps < 0.45f || range < 0f) return false;
            double dx = (double)targetX - radarX;
            double dz = (double)targetZ - radarZ;
            return (dx * dx + dz * dz) <= (double)range * range;
        }

        public static bool IsInBarbedWire(float wireX, float wireZ, float unitX, float unitZ, float halfLen = 2.1f, float halfWidth = 0.95f)
        {
            if (float.IsNaN(wireX) || float.IsInfinity(wireX)) wireX = 0f;
            if (float.IsNaN(wireZ) || float.IsInfinity(wireZ)) wireZ = 0f;
            if (float.IsNaN(unitX) || float.IsInfinity(unitX)) unitX = 0f;
            if (float.IsNaN(unitZ) || float.IsInfinity(unitZ)) unitZ = 0f;
            if (float.IsNaN(halfLen) || float.IsInfinity(halfLen)) halfLen = 0f;
            if (float.IsNaN(halfWidth) || float.IsInfinity(halfWidth)) halfWidth = 0f;
            wireX = SimMath.Sanitize(wireX); wireZ = SimMath.Sanitize(wireZ); unitX = SimMath.Sanitize(unitX); unitZ = SimMath.Sanitize(unitZ); halfLen = SimMath.Sanitize(halfLen); halfWidth = SimMath.Sanitize(halfWidth);
            if (halfLen < 0f || halfWidth < 0f) return false;
            float dx = Math.Abs(unitX - wireX);
            float dz = Math.Abs(unitZ - wireZ);
            return dx <= halfLen && dz <= halfWidth;
        }

        public static SentryAimDecision EvaluateSentryTurret(
            float currentYawDeg, float desiredYawDeg, float targetDist, int ammoRemaining, bool smokeBlocked, float dt)
        {
            if (float.IsNaN(currentYawDeg) || float.IsInfinity(currentYawDeg)) currentYawDeg = 0f;
            if (float.IsNaN(desiredYawDeg) || float.IsInfinity(desiredYawDeg)) desiredYawDeg = 0f;
            if (float.IsNaN(targetDist) || float.IsInfinity(targetDist)) targetDist = 0f;
            if (float.IsNaN(dt) || float.IsInfinity(dt)) dt = 0f;
            currentYawDeg = SimMath.Sanitize(currentYawDeg); desiredYawDeg = SimMath.Sanitize(desiredYawDeg); targetDist = SimMath.Sanitize(targetDist); dt = SimMath.SafeDt(dt);
            if (ammoRemaining <= 0 || smokeBlocked || targetDist > SentryRange || targetDist < 1.2f)
            {
                return new SentryAimDecision { HasTarget = false, ShouldFire = false, YawStepDeg = 0f };
            }

            float diff = NormalizeAngleDeg(desiredYawDeg - currentYawDeg);
            float maxStep = 140f * SimMath.Clamp(dt, 0.005f, 0.25f);
            float step = SimMath.Clamp(diff, -maxStep, maxStep);
            bool aligned = Math.Abs(diff) <= 8.5f;

            return new SentryAimDecision
            {
                HasTarget = true,
                ShouldFire = aligned,
                YawStepDeg = step
            };
        }

        public static int GetPoolLimit(FieldEquipmentKind kind)
        {
            switch (kind)
            {
                case FieldEquipmentKind.SandbagBarricade: return 16;
                case FieldEquipmentKind.BarbedWire: return 12;
                case FieldEquipmentKind.AmmoCrate: return 8;
                case FieldEquipmentKind.MedkitStation: return 8;
                case FieldEquipmentKind.Floodlight: return 6;
                case FieldEquipmentKind.EwDroneJammer: return 4;
                case FieldEquipmentKind.MotionRadar: return 4;
                case FieldEquipmentKind.SentryTurret: return 4;
                default: return 8;
            }
        }

        public static float NormalizeAngleDeg(float deg)
        {
            if (float.IsNaN(deg) || float.IsInfinity(deg)) deg = 0f;
            deg = SimMath.Sanitize(deg);
            double d = (((double)deg + 180.0) % 360.0 + 360.0) % 360.0 - 180.0;
            return (float)d;
        }
    }
}
