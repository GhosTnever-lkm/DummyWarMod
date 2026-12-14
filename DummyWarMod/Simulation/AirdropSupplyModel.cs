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
            if (float.IsNaN(dt) || dt < 0f) dt = 0f;
            if (dt > 0.1f) dt = 0.1f;

            float nextX = currentPos.X + windX * WindDriftFactor * dt;
            float nextZ = currentPos.Z + windZ * WindDriftFactor * dt;
            float nextY = currentPos.Y - DescentSpeedMps * dt;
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
    }
}
