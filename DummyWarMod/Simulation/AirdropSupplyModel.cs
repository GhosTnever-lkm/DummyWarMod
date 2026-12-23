using System;

namespace DummyWarMod.Simulation
{
    public enum AirdropPhase
    {
        Descending = 0,
        Landed = 1,
        Depleted = 2
    }

    public struct AirdropStepResult
    {
        public SimVec3 Position;
        public float SwayRollDeg;
        public float SwayPitchDeg;
        public AirdropPhase Phase;
        public bool JustLanded;
    }

    public struct ResupplyOutcome
    {
        public int MagazinesAdded;
        public int AtgmMissilesAdded;
        public bool HealedPlayer;
    }

    public enum AirdropLandingZoneStatus { Safe = 0, MarginalWindDrift = 1, UnsafeWater = 2, UnsafeFire = 3, UnsafeEnemyOccupied = 4 }

    public struct AirdropLandingAssessment
    {
        public SimVec3 PredictedLandingPos;
        public float TotalDriftMeters;
        public float FlightTimeSec;
        public AirdropLandingZoneStatus Status;
        public bool IsSafeToDrop;
    }

    /// <summary>
    /// Pure simulation model for Parachute Tactical Supply Airdrops:
    /// - 5.8 m/s terminal descent with live wind drift &amp; sinusoidal canopy sway
    /// - Ground touchdown detection and deterministic ammo/ATGM/medical resupply
    /// </summary>
    public static class AirdropSupplyModel
    {
        public const float DropAltitudeMeters = 52f;
        public const float DescentSpeedMps = 5.8f;
        public const float WindDriftFactor = 0.32f;
        public const float CooldownSec = 40f;
        public const float InteractRadiusM = 3.2f;
        public const int UsesPerCrate = 3;

        public static AirdropStepResult StepParachuteDescent(
            SimVec3 currentPos,
            float groundY,
            float windX,
            float windZ,
            float elapsedSec,
            float dt)
        {
            if (float.IsNaN(dt) || float.IsInfinity(dt) || dt < 0f) dt = 0f;
            if (dt > 0.1f) dt = 0.1f;
            float curX = SimMath.Sanitize(currentPos.X);
            float curY = SimMath.Sanitize(currentPos.Y);
            float curZ = SimMath.Sanitize(currentPos.Z);
            groundY = SimMath.Sanitize(groundY);
            windX = SimMath.Sanitize(windX);
            windZ = SimMath.Sanitize(windZ);
            elapsedSec = SimMath.Sanitize(elapsedSec);

            float nextX = curX + windX * WindDriftFactor * dt;
            float nextZ = curZ + windZ * WindDriftFactor * dt;
            float nextY = curY - DescentSpeedMps * dt;
            if (float.IsNaN(nextX) || float.IsInfinity(nextX)) nextX = curX;
            if (float.IsNaN(nextZ) || float.IsInfinity(nextZ)) nextZ = curZ;
            if (float.IsNaN(nextY) || float.IsInfinity(nextY)) nextY = curY;
            float restY = groundY + 0.55f;

            if (nextY <= restY)
            {
                return new AirdropStepResult
                {
                    Position = new SimVec3(nextX, restY, nextZ),
                    SwayRollDeg = 0f,
                    SwayPitchDeg = 0f,
                    Phase = AirdropPhase.Landed,
                    JustLanded = true
                };
            }

            float roll = (float)Math.Sin(elapsedSec * 1.85f) * 9.5f;
            float pitch = (float)Math.Cos(elapsedSec * 1.45f) * 5.5f;
            return new AirdropStepResult
            {
                Position = new SimVec3(nextX, nextY, nextZ),
                SwayRollDeg = roll,
                SwayPitchDeg = pitch,
                Phase = AirdropPhase.Descending,
                JustLanded = false
            };
        }

        public static ResupplyOutcome ComputeResupply(
            int currentSpareMags,
            int targetSpareMags,
            int currentAtgm,
            int maxAtgm,
            bool needsMedical)
        {
            int addMags = currentSpareMags < targetSpareMags ? (targetSpareMags - currentSpareMags) : 0;
            int addAtgm = currentAtgm < maxAtgm ? (maxAtgm - currentAtgm) : 0;
            return new ResupplyOutcome
            {
                MagazinesAdded = addMags,
                AtgmMissilesAdded = addAtgm,
                HealedPlayer = needsMedical
            };
        }

        public static SimVec3 PredictLandingPoint(SimVec3 dropPos, float groundY, float windX, float windZ, out float flightTimeSec, out float totalDriftMeters)
        {
            float x = SimMath.Sanitize(dropPos.X); float y = SimMath.Sanitize(dropPos.Y); float z = SimMath.Sanitize(dropPos.Z);
            float gy = SimMath.Sanitize(groundY); float wx = SimMath.Sanitize(windX); float wz = SimMath.Sanitize(windZ);
            float restY = gy + 0.55f;
            float height = y > restY ? (y - restY) : 0f;
            flightTimeSec = height / DescentSpeedMps;
            float dx = wx * WindDriftFactor * flightTimeSec;
            float dz = wz * WindDriftFactor * flightTimeSec;
            totalDriftMeters = (float)Math.Sqrt(dx * dx + dz * dz);
            if (float.IsNaN(totalDriftMeters) || float.IsInfinity(totalDriftMeters)) totalDriftMeters = 0f;
            float landX = x + dx;
            float landZ = z + dz;
            if (float.IsNaN(landX) || float.IsInfinity(landX)) landX = x;
            if (float.IsNaN(landZ) || float.IsInfinity(landZ)) landZ = z;
            return new SimVec3(landX, restY, landZ);
        }

        public static AirdropLandingAssessment EvaluateLandingZoneSafety(SimVec3 dropPos, float groundY, float windX, float windZ, bool landsInWater, bool landsInFireOrHazard, float nearestEnemyDistM, float minEnemyClearanceM = 16f)
        {
            SimVec3 landing = PredictLandingPoint(dropPos, groundY, windX, windZ, out float ft, out float drift);
            float enemyD = (float.IsNaN(nearestEnemyDistM) || float.IsInfinity(nearestEnemyDistM) || nearestEnemyDistM < 0f) ? 999f : nearestEnemyDistM;
            float minClear = (float.IsNaN(minEnemyClearanceM) || float.IsInfinity(minEnemyClearanceM) || minEnemyClearanceM < 0f) ? 16f : minEnemyClearanceM;
            AirdropLandingZoneStatus st = landsInWater ? AirdropLandingZoneStatus.UnsafeWater : (landsInFireOrHazard ? AirdropLandingZoneStatus.UnsafeFire : (enemyD < minClear ? AirdropLandingZoneStatus.UnsafeEnemyOccupied : (drift > 14f ? AirdropLandingZoneStatus.MarginalWindDrift : AirdropLandingZoneStatus.Safe)));
            return new AirdropLandingAssessment { PredictedLandingPos = landing, TotalDriftMeters = drift, FlightTimeSec = ft, Status = st, IsSafeToDrop = st == AirdropLandingZoneStatus.Safe || st == AirdropLandingZoneStatus.MarginalWindDrift };
        }
    }
}
